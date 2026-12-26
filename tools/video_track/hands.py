"""
How open each hand is, 0 a fist .. 1 fingers straight; nan where it was not seen.

Read as how far the fingertips are from the wrist against the knuckles (3D points of MediaPipe's hand model): 0.85 to 1.25 for
a fist, 1.4 to 2 for an open hand. One reading in ten is of something else, so only what several frames say is kept.
Order everywhere: the rig's L (x < 0, the person's own right), then R.
"""
import numpy as np

from .common import FPS, median3, one_euro, spans

FIST, OPEN = 1.05, 1.65
NEAR = 5                # frames to each side that vote
HOLE = 25               # frames: between two readings of one stretch the hand goes evenly from one to the other
HOLD = 12               # frames a hand stays as it was last seen


def openness(points):
    """From the 21 points of a hand, m."""
    far = lambda k: np.linalg.norm(points[k] - points[0], axis=1)
    return float(np.mean(far([8, 12, 16, 20]) / np.maximum(far([5, 9, 13, 17]), 1e-6)))


def judge(ratio, shot):
    """ratio: n x 2 as read, nan for none -> openness, nan where fewer than two frames near agree there is a hand."""
    out = np.full(ratio.shape, np.nan)
    for s in (0, 1):
        got = np.flatnonzero(~np.isnan(ratio[:, s]))
        for i in range(len(ratio)):
            near = got[np.searchsorted(got, i - NEAR):np.searchsorted(got, i + NEAR + 1)]
            near = near[shot[near] == shot[i]]
            if len(near) > 1 and np.abs(near - i).min() <= 2:
                out[i, s] = np.median(ratio[near, s])
    return np.clip((out - FIST) / (OPEN - FIST), 0, 1)


def settle(value, ok):
    """Closes the holes inside the stretches of `ok`, holds the ends a little, takes the trembling out."""
    value = np.where(ok[:, None], value, np.nan)
    for a, b in spans(ok, 1):
        for s in (0, 1):
            v = value[a:b, s]
            seen = np.flatnonzero(~np.isnan(v))
            if not len(seen):
                continue
            at = np.arange(b - a)
            i = np.clip(np.searchsorted(seen, at, "right") - 1, 0, None)
            last, nxt = seen[i], seen[np.minimum(np.searchsorted(seen, at), len(seen) - 1)]
            keep = (np.abs(at - last) <= HOLD) | (np.abs(nxt - at) <= HOLD) | ((nxt > last) & (nxt - last <= HOLE))
            full = np.interp(at, seen, v[seen])
            for p, q in spans(keep, 1):
                full[p:q] = one_euro(median3(full[p:q, None]), 4, 1)[:, 0]
            value[a:b, s] = np.where(keep, np.clip(full, 0, 1), np.nan)
    return value


def report(t):
    ok = (t["has"] & 1) > 0
    v = t["hands"][ok]
    if not len(v) or np.isnan(v).all():
        return ["hands: not seen well enough to tell open from closed"]
    known = ~np.isnan(v)
    flips = sum(int((np.diff((v[known[:, s], s] > .5).astype(int)) != 0).sum()) for s in (0, 1))
    return [f"hands: known in {100 * known.mean():.0f}% of the body kept, open {100 * (v[known] > .5).mean():.0f}% of that, {flips} times opened or closed in {ok.sum() / FPS:.0f} s"]
