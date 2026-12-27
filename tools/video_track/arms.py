"""
Hands that jump, taken out of a finished track.

The body model now and then puts an elbow or a wrist somewhere else for a frame or two (a hand before the coat, a depth that flips):
in the game the hand flies a metre in 1/25 s. What goes and comes back is drawn over; what stays there is reached in as many
frames as an arm needs. Every other frame is left as it was, so quick real moves keep their time.
"""
import numpy as np

from .common import FPS, spans

FASTEST = 5.0           # m/s from the shoulder, more than a dancer's arm does but for a hit
BLIP = 7                # frames: gone and back within this is a mistake
WIDEST = 14             # frames a change is spread over at most
UPPER, LOWER = .270, .245


def _unit(v):
    return v / (np.linalg.norm(v, axis=-1, keepdims=True) + 1e-9)


def _between(d, a, b):
    """Directions d (n x 2 x 3) from frame a to frame b drawn as one even turn, a and b kept."""
    k = np.arange(1, b - a) / (b - a)
    k = (k * k * (3 - 2 * k))[:, None, None]
    p, q = d[a], d[b]
    angle = np.arccos(np.clip((p * q).sum(-1), -1, 1))[None, :, None]
    some = np.sin(angle) > .02
    turn = np.where(some, (np.sin((1 - k) * angle) * p + np.sin(k * angle) * q) / np.where(some, np.sin(angle), 1), (1 - k) * p + k * q)
    d[a + 1:b] = _unit(turn)


def _hand(d):
    return UPPER * d[:, 0] + LOWER * d[:, 1]


def calm_arm(d):
    """d: n x 2 x 3, the directions of the upper arm and the forearm, changed in place. Returns how many jumps went."""
    n, most, done = len(d), FASTEST / FPS, 0
    if n < 3:
        return 0
    i = 0
    while i < n - 2:                           # gone and back
        w = _hand(d[i:i + BLIP + 2])
        if np.linalg.norm(w[1] - w[0]) > most:
            step = np.linalg.norm(np.diff(w, axis=0), axis=1)
            for j in range(1, len(step)):
                if step[j] > most and np.linalg.norm(w[j + 1] - w[0]) < .5 * np.linalg.norm(w[1:j + 1] - w[0], axis=1).max():
                    _between(d, i, i + j + 1)
                    done += 1
                    i += j
                    break
        i += 1
    for _ in range(n):                     # there to stay: the way there takes its time
        step = np.linalg.norm(np.diff(_hand(d), axis=0), axis=1)
        k = int(step.argmax())
        if step[k] <= most * 1.02:
            break
        for r in range(1, WIDEST // 2 + 1):
            a, b = max(0, k - r), min(n - 1, k + 1 + r)
            new = d[a:b + 1].copy()
            _between(new, 0, b - a)
            if np.linalg.norm(np.diff(_hand(new), axis=0), axis=1).max() <= most:
                break
        d[a:b + 1] = new
        done += 1
    return done


def speeds(joints, ok):
    """m/s of each hand from its shoulder, between the frames of `ok` that follow each other."""
    w = joints[:, 7:9] - joints[:, 3:5]
    v = np.linalg.norm(np.diff(w, axis=0), axis=2) * FPS
    return v[ok[1:] & ok[:-1]]


def calm(t):
    """Both arms of every stretch with a body, seen or made up, in place. Returns lines for the report."""
    j, ok = np.array(t["joints"], float), (t["has"] & 9) > 0
    before, done = speeds(j, ok), 0
    if not len(before):
        return []
    for a, b in spans(ok, 3):
        for s in (0, 1):
            d = np.stack([_unit(j[a:b, 5 + s] - j[a:b, 3 + s]), _unit(j[a:b, 7 + s] - j[a:b, 5 + s])], 1)
            done += calm_arm(d)
            j[a:b, 5 + s] = j[a:b, 3 + s] + UPPER * d[:, 0]       # a blend of two poses has short bones: whole ones everywhere
            j[a:b, 7 + s] = j[a:b, 5 + s] + LOWER * d[:, 1]
    t["joints"] = j
    return [f"hand jumps taken out: {done}; fastest hand {before.max():.1f} m/s before, {speeds(j, ok).max():.1f} after"]
