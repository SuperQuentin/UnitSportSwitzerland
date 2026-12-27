"""Shared by the parts: the rate, failing with one line, progress, ffmpeg (from tools/video-look.py), small signal helpers."""
import importlib.util
import json
import subprocess
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parent.parent.parent
FPS = 25
BRIDGE = 5             # frames: a hole this short inside one shot is filled
LEAST = 18             # frames: a shorter stretch is not worth showing (0.72 s)
PIECE = 10             # frames: the least of it in one shot, when it goes on over a cut

_spec = importlib.util.spec_from_file_location("video_look", Path(__file__).resolve().parent.parent / "video-look.py")
look = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(look)
ffmpeg, spans, clock, seconds = look.ffmpeg, look.spans, look.clock, look.seconds


class Fail(Exception):
    """Ends the run with this one line."""


def progress(share, what):
    print(f"[track] {min(100, max(0, round(share * 100)))}% {what}", flush=True)


def probe(path):
    """(width, height, seconds, has sound); a picture is optional (width 0)."""
    run = subprocess.run(["ffprobe", "-v", "error", "-print_format", "json", "-show_format", "-show_streams", str(path)],
                         capture_output=True)
    if run.returncode:
        raise Fail(f"{path}: not a file ffmpeg can read")
    info = json.loads(run.stdout)
    w = h = 0
    for v in info["streams"]:
        if v["codec_type"] == "video" and not v.get("disposition", {}).get("attached_pic"):
            w, h = v["width"], v["height"]
            if any(abs(int(s.get("rotation", 0))) % 180 == 90 for s in v.get("side_data_list", [])):
                w, h = h, w
            break
    sound = any(s["codec_type"] == "audio" for s in info["streams"])
    if "duration" not in info["format"]:
        raise Fail(f"{path}: its length is unknown")
    return w, h, float(info["format"]["duration"]), sound


def wrap(a):
    return (np.asarray(a) + np.pi) % (2 * np.pi) - np.pi


def one_euro(x, least=1.7, beta=2.0, dcut=2.0):
    """Zero-lag One-Euro over axis 0: run both ways and averaged, so a sharp hit keeps its time and most of its height."""
    x = np.asarray(x, float)
    if len(x) < 3:
        return x.copy()
    alpha = lambda cut: 1 / (1 + FPS / (2 * np.pi * cut))

    def run(v):
        out, dv, ad = v.copy(), np.zeros_like(v[0]), alpha(dcut)
        for i in range(1, len(v)):
            dv = dv + ad * ((v[i] - v[i - 1]) * FPS - dv)
            out[i] = out[i - 1] + alpha(least + beta * np.abs(dv)) * (v[i] - out[i - 1])
        return out
    return (run(x) + run(x[::-1])[::-1]) / 2


def median3(x):
    y = x.copy()
    if len(x) > 2:
        y[1:-1] = np.median(np.stack([x[:-2], x[1:-1], x[2:]]), 0)
    return y


def stretches(good, shot, least=LEAST, bridge=BRIDGE):
    """[a, b) of each run worth keeping: inside one shot, holes up to `bridge` closed, at least `least` long."""
    out = []
    for a, b in spans(good, 1):
        cuts = [a, *(a + 1 + np.flatnonzero(np.diff(shot[a:b]))), b]
        for s, e in zip(cuts[:-1], cuts[1:]):
            if out and s - out[-1][1] <= bridge and shot[out[-1][0]] == shot[s]:
                out[-1] = (out[-1][0], int(e))
            else:
                out.append((int(s), int(e)))
    return [(a, b) for a, b in out if b - a >= least]


def fill(x, good, a, b):
    """x[a:b] with the frames that are not good drawn as straight lines between good ones."""
    idx, ok = np.arange(a, b), np.flatnonzero(good[a:b]) + a
    y = x[ok].reshape(len(ok), -1).astype(float)
    y = np.stack([np.interp(idx, ok, y[:, k]) for k in range(y.shape[1])], 1)
    return y.reshape(x[a:b].shape)
