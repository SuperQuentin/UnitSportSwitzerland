"""
The lead's place without the walking that is only noise.

How far away somebody is comes from how big they look, so a few per cent of size is a metre of depth, back and forth all the time.
So the lead stands on one spot for as long as every place seen is within what the noise explains, and goes to the next when it is not:
the fewest spots that agree with what was seen. The noise is the track's own, across and in depth apart, so a clean track keeps its walks.
"""
import numpy as np

from .common import FPS, spans

SWAY = .2              # m: moving the weight from foot to foot is no walk
MOST = 1.6             # m: noise over this is not believed to be noise
NOISE = 3.0            # times the jitter within a second
STAND = 1.2            # s: a shorter stay is a place passed on a walk
PACE = .9              # m/s


def smooth(v, half):
    """Running median, then mean, over +- half frames."""
    n = len(v)
    med = np.array([np.median(v[max(0, i - half):i + half + 1]) for i in range(n)])
    pad = np.pad(med, half, "edge")
    return np.convolve(pad, np.ones(2 * half + 1) / (2 * half + 1), "valid")


def spots(xz, reach):
    """[a, b) of the fewest stays that keep all of xz within `reach` of one spot, from the first on."""
    out, a = [], 0
    lo, hi = xz[0], xz[0]
    for i in range(1, len(xz)):
        l, h = np.minimum(lo, xz[i]), np.maximum(hi, xz[i])
        if ((h - l) > 2 * reach).any():
            out.append((a, i))
            a, l, h = i, xz[i], xz[i]
        lo, hi = l, h
    return out + [(a, len(xz))]


def steady(t):
    """Steadies the track's place in place; returns a line for the report."""
    seen = (t["has"] & 4) > 0
    if seen.sum() < FPS:
        return []
    stage = np.array(t["stage"], float)
    raw, runs = stage[:, :2].copy(), spans(seen, 1)
    calm = raw.copy()
    for a, b in runs:
        for k in range(2):
            calm[a:b, k] = smooth(raw[a:b, k], FPS // 2)
    at = np.flatnonzero(seen)
    jitter = np.sqrt(((raw - calm)[at] ** 2).mean(0))
    reach = np.clip(NOISE * jitter, SWAY, MOST)
    when, where = [], []
    stays = [(at[a], at[b - 1], np.median(calm[at[a:b]], 0)) for a, b in spots(calm[at], reach)]
    for k, (a, b, p) in enumerate(stays):
        if b - a < STAND * FPS and 0 < k < len(stays) - 1:
            when.append((a + b) / 2)
            where.append(p)
            continue
        # half of each walk is taken from the stay before it, half from the one after
        need = lambda q: np.linalg.norm(q - p) / PACE * FPS / 2
        s = a + min(need(stays[k - 1][2]), (b - a) * .4) if k else a
        e = b - min(need(stays[k + 1][2]), (b - a) * .4) if k < len(stays) - 1 else b
        when += [s, max(e, s + 1e-3)]
        where += [p, p]
    where = np.array(where)
    path = lambda v: sum(np.linalg.norm(np.diff(v[a:b], axis=0), axis=1).sum() for a, b in runs)
    before = path(calm)
    for k in range(2):
        stage[at, k] = np.interp(at, when, where[:, k])
    t["stage"] = stage
    return [f"place steadied: jitter {100 * jitter[0]:.0f} cm across, {100 * jitter[1]:.0f} cm in depth; {len(stays)} spots, "
            f"walked {path(stage[:, :2]):.0f} m in {len(at) / FPS:.0f} s (was {before:.0f} m)"]
