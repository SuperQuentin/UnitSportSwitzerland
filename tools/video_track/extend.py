"""
Moves for the parts of the song the video did not show: the performer's own, from where the song sounds the same.

A chorus comes back and so do its moves; and where nothing comes back, the likest sound is still on the same beat of a bar.
So each gap is played from the kept stretch whose sound fits best there, evened out into what is before and after it.
Marked GUESS, never BODY: the game and the desk can tell it from what was seen, and switch it off.
"""
import numpy as np

from . import sound
from .common import FPS, spans

GUESS = 8
WINDOW = 4.0            # seconds of sound compared
LONGEST = 8.0           # then another place is looked for, so nothing goes round and round
SHORTEST = 1.2
EASE = 10               # frames a join is evened out over
PER = round(1 / (FPS * sound.STEP))    # sound steps in a frame


def likeness(feat, at, n):
    """How alike the song sounds from frame `at` on and from every other frame on, -1..1."""
    w = int(WINDOW * FPS) * PER
    a = max(0, min(at * PER, len(feat) - w))
    c, lag = sound.slide(feat[a:a + w], feat)
    first = np.searchsorted(lag, 0) + np.arange(n) * PER - (at * PER - a)
    near = np.stack([c[np.clip(first + k, 0, len(c) - 1)] for k in range(-PER + 1, PER)])
    out = near.max(0)
    out[(first < 0) | (first >= len(c))] = 0
    return out


def run_from(good):
    """For each frame, how many good ones follow it without a break."""
    left = np.zeros(len(good) + 1, int)
    for i in range(len(good) - 1, -1, -1):
        left[i] = left[i + 1] + 1 if good[i] else 0
    return left[:-1]


def loud(x, n):
    """Frames in which something plays: not the silence before and after."""
    step = sound.RATE // FPS
    x = np.pad(x[:n * step], (0, max(0, n * step - len(x)))).reshape(n, step)
    e = np.convolve((x * x).mean(1), np.ones(FPS) / FPS, "same")
    return e > .01 * np.median(e[e > 0]) if (e > 0).any() else np.zeros(n, bool)


def fill_gaps(joints, good, feat, plays, longest=LONGEST, source=None):
    """(joints with the gaps played, likeness of the sound where they were, else 0). `good` frames are not touched. source: filled with the frame each came from."""
    n, out, sure = len(good), joints.copy(), np.zeros(len(good))
    left = run_from(good)
    least = int(SHORTEST * FPS)
    if left.max(initial=0) < least:
        return out, sure
    used = np.zeros(n)                         # how often a frame was played already
    for a, b in spans(~good & plays, 1):
        p = a
        while p < b:
            sim = likeness(feat, p, n)
            length = np.minimum(np.minimum(left, int(longest * FPS)), b - p)
            can = length >= min(least, b - p)
            before = out[p - 1] if p and (good[p - 1] or sure[p - 1]) else None
            score = sim + .1 * length / (longest * FPS) - .04 * np.minimum(used, 3)
            if before is not None:
                score = score - .15 * np.linalg.norm(joints[:, 3:9] - before[3:9], axis=2).mean(1)
            score[~can] = -9
            d = int(score.argmax())
            if score[d] <= -9:
                break
            k = int(length[d])
            if 0 < b - p - k < least and left[d] >= b - p:    # no crumb at the end
                k = b - p
            piece = joints[d:d + k].copy()
            fall = lambda m: (.5 + .5 * np.cos(np.pi * np.minimum(np.arange(m) + 1, EASE + 1) / (EASE + 1)))[:, None, None]
            if before is not None:
                piece += (before - piece[0]) * fall(k)
            if p + k == b and b < n and good[b]:
                piece += ((joints[b] - piece[-1]) * fall(k))[::-1]
            out[p:p + k], sure[p:p + k] = piece, max(.05, sim[d])
            used[d:d + k] += 1
            if source is not None:
                source[p:p + k] = np.arange(d, d + k)
            p += k
    return out, sure


def extend(t, audio):
    """Fills the track's body gaps in place; returns lines for the report."""
    n, good = len(t["has"]), (t["has"] & 1) > 0
    x = sound.load(audio)
    source = np.arange(n)
    t["joints"], sure = fill_gaps(np.nan_to_num(np.asarray(t["joints"], float)), good, sound.features(x), loud(x, n), source=source)
    new = (sure > 0) & ~good
    t["hands"] = np.where(new[:, None], t["hands"][source], t["hands"])      # the hands go with the arms they are on
    t["has"] = np.where(new, t["has"] | GUESS, t["has"]).astype(np.uint8)
    t["conf"] = np.where(new, np.clip(sure, 0, 1) * .5, t["conf"])
    same = new & (sure > .5)
    return [f"moves made up from the performer's own: {100 * new.mean():.0f}% of the song, {100 * same.mean():.0f}% where the sound clearly repeats"]


def hidden(t, audio):
    """Hides each kept stretch in turn and guesses it: [(start, frames, likeness, error, error of any other stretch, of the usual pose)]."""
    good, x = (t["has"] & 1) > 0, sound.load(audio)
    feat, joints, rng, rows = sound.features(x), np.asarray(t["joints"], float), np.random.default_rng(1), []
    left = run_from(good)
    hands = lambda a, b: np.linalg.norm(a[:, 5:9] - b[:, 5:9], axis=2).mean() * 100
    for a, b in spans(good, 3 * FPS):
        for p in range(a, b - 2 * FPS, 3 * FPS):
            q = min(b, p + 3 * FPS)
            rest = good.copy()
            rest[max(0, p - FPS):q + FPS] = False
            guess, sure = fill_gaps(joints, rest, feat, np.isin(np.arange(len(good)), np.arange(p, q)))
            others = np.flatnonzero(run_from(rest) >= q - p)
            if not (sure[p:q] > 0).all() or not len(others):
                continue
            some = np.mean([hands(joints[d:d + q - p], joints[p:q]) for d in rng.choice(others, 20)])
            rows.append((p / FPS, q - p, sure[p:q].mean(), hands(guess[p:q], joints[p:q]), some, hands(np.repeat(joints[rest].mean(0)[None], q - p, 0), joints[p:q])))
    return rows
