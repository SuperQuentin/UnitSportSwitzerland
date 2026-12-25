"""Where a clip belongs in the song, by its sound: rises in 24 bands of both, slid over each other."""
import subprocess

import numpy as np

from .common import Fail, ffmpeg

RATE, HOP, WIN, BANDS = 16000, 160, 1024, 24    # 10 ms steps
STEP = HOP / RATE


def load(path):
    run = subprocess.run(ffmpeg("-i", path, "-vn", "-af", "aresample=async=1:first_pts=0", "-ac", 1, "-ar", RATE,
                                "-f", "s16le", "-"), capture_output=True)
    x = np.frombuffer(run.stdout[:len(run.stdout) & ~1], np.int16).astype(np.float32) / 32768
    if run.returncode or len(x) < RATE:
        raise Fail(f"{path}: no sound to place it by")
    return x


def features(x):
    """Rise of each band per 10 ms: the level and tone of the recording fall out, the hits stay."""
    x = np.pad(x, WIN // 2)
    n = 1 + (len(x) - WIN) // HOP
    hz = np.fft.rfftfreq(WIN, 1 / RATE)
    edge = np.geomspace(60, 7000, BANDS + 1)
    bank = np.stack([(hz >= a) & (hz < max(b, a + RATE / WIN)) for a, b in zip(edge[:-1], edge[1:])]).astype(np.float32)
    env, win = np.empty((n, BANDS), np.float32), np.hanning(WIN).astype(np.float32)
    for i in range(0, n, 4000):
        at = np.arange(i, min(n, i + 4000))[:, None] * HOP + np.arange(WIN)
        env[i:i + 4000] = np.abs(np.fft.rfft(x[at] * win, axis=1)) @ bank.T
    env = np.log(env + .02 * env.mean(0) + 1e-6)    # the floor hides hiss, not hits
    rise = np.zeros_like(env)
    rise[2:] = np.maximum(0, env[2:] - env[:-2])
    k = 100                                          # each band against its own last second or so
    pad = np.pad(rise, ((k // 2, k - k // 2 - 1), (0, 0)), "edge")
    sums = np.cumsum(np.concatenate([np.zeros((1, BANDS)), pad]), 0)
    rise = rise - (sums[k:] - sums[:-k]) / k
    return rise / (rise.std(0) + 1e-6)


def slide(clip, song):
    """Likeness at each lag (clip start in the song, in steps, from -len(clip)+1), normalised by what overlaps."""
    n, m = len(clip), len(song)
    size = 1 << int(np.ceil(np.log2(n + m)))
    c = np.fft.irfft((np.fft.rfft(song, size, 0) * np.conj(np.fft.rfft(clip, size, 0))).sum(1), size)
    c = np.concatenate([c[size - n + 1:], c[:m]])
    lag = np.arange(-n + 1, m)
    ec, es = (np.concatenate([[0], np.cumsum((v * v).sum(1))]) for v in (clip, song))
    a, b = np.maximum(0, -lag), np.minimum(n, m - lag)
    c = c / np.sqrt((ec[b] - ec[a]) * (es[b + lag] - es[a + lag]) + 1e-3)
    c[b - a < min(n, max(.4 * n, 3 / STEP))] = 0     # too little in common to mean anything
    return c, lag


def place(clip, song):
    """(offset s, confidence 0..1, note). Confidence under 0.5 means: do not trust it."""
    c, lag = slide(clip, song)
    i = int(c.argmax())
    live = c[c != 0]
    if not len(live) or c[i] <= 0:
        return 0.0, 0.0, "nothing in common"
    z = (c[i] - np.median(live)) / (1.4826 * np.median(np.abs(live - np.median(live))) + 1e-6)
    far = np.abs(lag - lag[i]) > .12 / STEP
    rival = max(0, c[far].max()) / c[i] if far.any() else 0
    p = 0.0
    if 0 < i < len(c) - 1:
        l, m, r = c[i - 1:i + 2]
        p = .5 * (l - r) / (l - 2 * m + r) if l - 2 * m + r < 0 else 0
    note = ""
    if z < 8:
        note = "nothing in the song stands out as its sound"
    elif rival > .85:
        note = f"the song repeats itself: {lag[np.where(far, c, -1).argmax()] * STEP:.2f} s fits almost as well"
    sure = float(np.clip((z - 5) / 6, 0, 1) * np.clip((1 - rival) / .3, 0, 1))
    if sure >= .5 and len(clip) * STEP > 30:         # another tempo, or cut inside: the two halves disagree
        half, at = len(clip) // 2, []
        for part, start in ((clip[:half], 0), (clip[half:], half)):
            cc, ll = slide(part, song)
            near = np.abs(ll - (lag[i] + start)) < 1 / STEP
            at.append((ll[near][cc[near].argmax()] - start) * STEP if near.any() else lag[i] * STEP)
        if abs(at[0] - at[1]) > .08:
            note = f"its halves fit {at[1] - at[0]:+.2f} s apart: another tempo, or cut inside"
            sure *= .6 if abs(at[0] - at[1]) < .2 else .3
    return (lag[i] + p) * STEP, sure, note
