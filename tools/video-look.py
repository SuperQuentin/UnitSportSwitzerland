#!/usr/bin/env python3
"""Turn a video into a few small images and a short report, so Claude can study it for few tokens.

    python tools/video-look.py <video>                      whole video -> report.md, timeline, overview, bursts
    python tools/video-look.py <video> --budget 6000        spend fewer image tokens (default 12000)
    python tools/video-look.py <video> --from 1:20 --to 4:00
    python tools/video-look.py <video> --at 1:20-1:22       one sheet of 16 frames over that span
    python tools/video-look.py <video> --frame 1:21.4       one large frame

Everything runs here: ffmpeg, numpy, Pillow, and the game's own music analyser (tools/VideoLook). The sound says
where the drops, builds and sections are; the picture (64x36 at 25 fps) says where the light hits, strobes,
blackouts, colour changes and camera cuts are. Pictures are taken close together only round those moments.
Output: test_output/video-look/<video name>/. Notes: docs/notes/concert/video-look.md
"""
import argparse
import json
import re
import subprocess
import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parent.parent
FPS = 25               # of the scan: a strobe up to 12 flashes a second is seen
SW, SH = 64, 36        # size of the scan's frames
RATE = 22050
PATCH = 28             # an image costs ceil(w/28) * ceil(h/28) tokens
SHEET_W = 52 * PATCH   # 1456: four 16:9 frames across, never downscaled by the model
CELL_AREA = 364 * 205

# seconds from the moment at which its burst takes pictures
BURSTS = {
    "drop": [-2, -1, -.5, -.2, -.08, 0, .08, .16, .24, .32, .48, .64, 1, 1.5, 2.5, 4],
    "lift": [-2, -1, -.4, -.12, 0, .12, .24, .36, .5, 1, 2, 4],
    "strobe": [i * .04 for i in range(12)],
    "light hit": [-.4, -.12, -.04, 0, .04, .08, .16, .24, .4, .6, 1, 1.6],
    "colour": [-.6, -.2, 0, .12, .24, .36, .5, 1],
    "blackout": [-1, -.3, -.08, 0, .2, .4, .8, 1.4],
    "movement": [i * .12 for i in range(-4, 8)],
    "section": [-3, -1, -.2, .2, 1, 3, 5, 8],
}


def clock(t):
    sign, t = "-" if t < 0 else "", abs(t)
    return f"{sign}{int(t // 60)}:{t % 60:05.2f}"


def seconds(s):
    total = 0.0
    for part in s.split(":"):
        total = total * 60 + float(part)
    return total


def tokens(w, h):
    return -(-w // PATCH) * -(-h // PATCH)


def font(size):
    try:
        return ImageFont.load_default(size)
    except TypeError:    # Pillow before 10.1
        return ImageFont.load_default()


def ffmpeg(*args):
    return ["ffmpeg", "-hide_banner", "-loglevel", "error", "-nostdin", *map(str, args)]


def probe(video):
    out = subprocess.run(["ffprobe", "-v", "error", "-print_format", "json", "-show_format", "-show_streams", str(video)],
                         check=True, capture_output=True).stdout
    info = json.loads(out)
    pics = [s for s in info["streams"] if s["codec_type"] == "video" and not s.get("disposition", {}).get("attached_pic")]
    if not pics:
        sys.exit(f"{video}: no picture in this file")
    v = pics[0]
    w, h = v["width"], v["height"]
    for side in v.get("side_data_list", []):
        if abs(int(side.get("rotation", 0))) % 180 == 90:    # a phone held upright
            w, h = h, w
    sound = any(s["codec_type"] == "audio" for s in info["streams"])
    return w, h, float(info["format"]["duration"]), sound


# ---------------------------------------------------------------- sound

def listen(video, t0, dur):
    """The game's analysis of the sound, plus its loudness in dB ten times a second."""
    pcm = subprocess.run(ffmpeg("-ss", t0, "-t", dur, "-i", video, "-vn", "-af", "aresample=async=1:first_pts=0",
                                "-ac", 1, "-ar", RATE, "-f", "s16le", "-"), check=True, capture_output=True).stdout
    run = subprocess.run(["dotnet", "run", "-c", "Release", "--project", str(ROOT / "tools" / "VideoLook")],
                         input=pcm, capture_output=True)
    if run.returncode:
        sys.exit("tools/VideoLook failed:\n" + (run.stdout + run.stderr).decode(errors="replace")[-3000:])
    music = json.loads(run.stdout.decode().strip().splitlines()[-1])
    x = np.frombuffer(pcm[:len(pcm) & ~1], np.int16)
    n = len(x) // (RATE // 10)
    x = x[:n * (RATE // 10)].reshape(n, -1).astype(np.float32) / 32768
    music["db"] = 20 * np.log10(np.sqrt((x * x).mean(1)) + 1e-5)
    music["lifts"] = lifts(music["db"])
    onto_the_bass(music, pcm)
    return music


def onto_the_bass(music, pcm):
    """The analyser puts a drop on its bar grid, up to half a bar off: move each to where the bass really comes back."""
    hop, box = RATE // 50, RATE // 170    # 20 ms steps; a running mean that keeps what is below ~75 Hz
    x = np.frombuffer(pcm[:len(pcm) & ~1], np.int16)
    for w in music["windows"]:
        for drop in w["drops"]:
            reach = min(2.0, 120 / w["bpm"])
            s0 = max(0, int((drop[1] - reach - 1) * RATE))
            part = x[s0:int((drop[1] + reach + 1) * RATE)].astype(np.float64) / 32768
            sums = np.cumsum(np.concatenate([[0], part]))
            low = (sums[box:] - sums[:-box]) / box
            e = np.concatenate([[0], np.cumsum((low[:len(low) // hop * hop].reshape(-1, hop) ** 2).mean(1))])
            i = np.arange(50, len(e) - 20)    # a second before against the 0.4 s after
            if len(i):
                rise = (e[i + 20] - e[i]) / 20 - (e[i] - e[i - 50]) / 50
                drop[1] = round((s0 + int(i[rise.argmax()]) * hop) / RATE, 2)


def lifts(db):
    """Where the band comes (back) in: much louder than the 4 s before, and it stays. A live song has these more than drops."""
    if len(db) < 100:
        return []
    jump = np.zeros(len(db))
    for i in range(40, len(db) - 40):
        jump[i] = np.percentile(db[i:i + 40], 25) - np.percentile(db[i - 40:i], 60)
    found = []
    for i in peaks(jump, 5, 80):
        near = range(max(5, i - 15), min(len(db) - 5, i + 15))    # the step itself
        found.append((max(near, key=lambda k: db[k:k + 3].mean() - db[k - 5:k].mean()) / 10, min(1, jump[i] / 12)))
    return found


# ---------------------------------------------------------------- picture

def watch(video, t0, dur, cache=None):
    """Every scan frame's light colour, brightness and layout: read in four parts side by side, and kept in `cache` for the next run."""
    at = Path(video).stat()
    key = np.array([at.st_size, at.st_mtime, t0, dur, FPS])
    if cache and cache.is_file():
        with np.load(cache) as old:
            if np.array_equal(old["key"], key):
                return old["rgb"], old["luma"], old["small"].astype(np.float32)
    part = max(20, int(dur / 4) + 1)
    starts = np.arange(0, dur, part)
    with ThreadPoolExecutor(4) as pool:
        got = list(pool.map(lambda a: scan(video, t0 + a, min(part, dur - a)), starts))
    for i, g in enumerate(got[:-1]):    # each part exactly its length, so the times after it stay right
        keep = np.minimum(np.arange(part * FPS), len(g[0]) - 1)
        got[i] = [x[keep] for x in g]
    rgb, luma, small = (np.concatenate(x) for x in zip(*got))
    if cache:
        np.savez(cache, key=key, rgb=rgb, luma=luma, small=small)
    return rgb, luma, small.astype(np.float32)


def scan(video, t0, dur):
    p = subprocess.Popen(ffmpeg("-ss", t0, "-t", dur, "-i", video, "-an", "-vf",
                                f"fps={FPS}:start_time=0,scale={SW}:{SH}:flags=area", "-f", "rawvideo", "-pix_fmt", "rgb24", "-"),
                         stdout=subprocess.PIPE)
    size, block = SW * SH * 3, 500
    rgb, luma, small = [], [], []
    while data := p.stdout.read(size * block):
        f = np.frombuffer(data[:len(data) // size * size], np.uint8).reshape(-1, SH * SW, 3).astype(np.float32) / 255
        y = f @ np.array([.299, .587, .114], np.float32)
        # colour of the light: the mean weighted by how saturated each pixel is, so grey crowds do not wash it out
        sat = f.max(2) - f.min(2)
        rgb.append((f * sat[..., None]).sum(1) / (sat.sum(1, keepdims=True) + 1e-3))
        luma.append(y.mean(1))
        small.append(y.astype(np.float16))
    if p.wait() or not luma:
        sys.exit("ffmpeg could not read the picture")
    return np.concatenate(rgb), np.concatenate(luma), np.concatenate(small)


def alike(small, gap):
    """Correlation of each frame's layout with the one `gap` later: brightness changes keep it, a camera cut does not."""
    a = small - small.mean(1, keepdims=True)
    s = np.sqrt((a * a).sum(1))
    c = np.ones(len(a))
    c[:-gap] = (a[:-gap] * a[gap:]).sum(1) / (s[:-gap] * s[gap:] + 1e-6)
    flat = s < 0.02 * np.sqrt(a.shape[1])    # (nearly) one tone: black or white-out, no layout to compare
    c[:-gap][flat[:-gap] | flat[gap:]] = 1
    return c


def spans(mask, least):
    """[start, end) of each run of True at least `least` frames long."""
    edge = np.flatnonzero(np.diff(np.concatenate([[0], mask.astype(np.int8), [0]])))
    return [(a, b) for a, b in zip(edge[::2], edge[1::2]) if b - a >= least]


def peaks(x, floor, apart):
    """Indices of the highest values above floor, at least `apart` frames from each other."""
    found, free = [], x > floor
    for i in np.argsort(-x):
        if x[i] <= floor:
            break
        if free[i]:
            found.append(int(i))
            free[max(0, i - apart):i + apart + 1] = False
    return sorted(found)


def see(rgb, luma, small):
    """What happens in the picture: {kind: [(time, strength 0..1, end)]}, the camera cuts, and movement per frame."""
    n = len(luma)
    # a cut: unlike the frame before, and still unlike it three frames on (a flash comes back)
    c1, c4 = alike(small, 1), alike(small, 4)
    cut = np.zeros(n, bool)
    cut[1:] = (c1[:-1] < .6) & (c4[:-1] < .6)
    cuts = [a for a, _ in spans(cut, 1)]
    cuts = [c for i, c in enumerate(cuts) if i == 0 or c - cuts[i - 1] > 5]
    near = np.zeros(n, bool)
    for c in cuts:
        near[max(0, c - 2):c + 4] = True

    out = {}
    d = np.diff(luma, prepend=luma[0])
    # strobe: the brightness turns round at least 8 times in a second
    flash = np.where(near, 0, d)    # a cut to a brighter shot is not a flash
    big = np.flatnonzero(np.abs(flash) > .035)
    turn = np.zeros(n)
    turn[big[1:][np.sign(d[big[1:]]) != np.sign(d[big[:-1]])]] = 1    # up then down, or down then up
    rate = np.convolve(turn, np.ones(FPS), "same")
    strobes = []
    for a, b in spans(rate >= 8, FPS // 4):    # one strobe goes on through the camera cuts
        if strobes and a - strobes[-1][1] < FPS:
            strobes[-1] = (strobes[-1][0], b)
        else:
            strobes.append((a, b))
    out["strobe"] = [(a / FPS, min(1, rate[a:b].max() / 20), b / FPS) for a, b in strobes]
    strobing = np.zeros(n, bool)
    for a, b in strobes:
        strobing[a:b] = True

    rise = np.zeros(n)
    rise[2:] = luma[2:] - luma[:-2]
    rise[near | strobing] = 0
    out["light hit"] = [(i / FPS, min(1, rise[i] / .4), i / FPS) for i in peaks(rise, max(.07, 5 * np.median(np.abs(rise))), FPS // 5)]

    k = FPS // 5
    turn = np.zeros(n)
    turn[k:] = np.linalg.norm(rgb[k:] - rgb[:-k], axis=1)
    turn[np.convolve(near | strobing, np.ones(2 * k + 1), "same") > 0] = 0
    turn[luma < .04] = 0
    out["colour"] = [(max(0, i - k) / FPS, min(1, turn[i] / .8), i / FPS) for i in peaks(turn, .25, FPS)]

    out["blackout"] = [(a / FPS, .6, b / FPS) for a, b in spans(luma < .025, FPS // 4) if a > FPS and b < n - FPS]

    move = np.zeros(n)
    move[1:] = np.abs(np.diff(small - small.mean(1, keepdims=True), axis=0)).mean(1)
    move[near | strobing] = 0
    slow = np.convolve(move, np.ones(FPS) / FPS, "same")
    out["movement"] = [(i / FPS, min(1, slow[i] / .06), i / FPS)
                       for i in peaks(slow, max(.012, 2.5 * np.median(slow)), 8 * FPS)]
    return out, np.array(cuts) / FPS, slow


# ---------------------------------------------------------------- choosing

WEIGHT = {"drop": 10, "lift": 9, "strobe": 6, "light hit": 5, "colour": 4.5, "blackout": 4, "movement": 4, "section": 3}


def moments(seen, music, dur):
    """Every moment worth close pictures, best first; those within 1.5 s are one, a kind seen often counts less."""
    all_ = [(t, k, WEIGHT[k] * (.4 + .6 * s), e) for k, v in seen.items() for t, s, e in v]
    if music:
        for w in music["windows"]:
            all_ += [(t, "drop", WEIGHT["drop"], t) for _, t in w["drops"]]
        all_ += [(t, "lift", WEIGHT["lift"] * (.4 + .6 * s), t) for t, s in music["lifts"]]
        for w in music["windows"]:
            all_ += [(s["start"], "section", WEIGHT["section"], s["start"]) for s in w["sections"][1:]]
    left, chosen, count = [m for m in all_ if .2 < m[0] < dur - .2], [], {}
    while left:
        t, kind, _, end = best = max(left, key=lambda m: m[2] * .7 ** count.get(m[1], 0))
        group = [m for m in left if abs(m[0] - t) <= 1.5]
        chosen.append({"t": t, "end": end, "kind": kind, "with": sorted({m[1] for m in group} - {kind})})
        count[kind] = count.get(kind, 0) + 1
        left = [m for m in left if m is not best and abs(m[0] - t) > 1.5]
    return chosen


def overview_times(n, luma, slow, dur):
    """One time in each of n equal parts: a lit, steady frame rather than a flash, a blackout or a blur."""
    times = []
    for i in range(n):
        a, b = int(i * dur / n * FPS), int((i + 1) * dur / n * FPS)
        b = min(max(b, a + 1), len(luma))
        a = min(a, b - 1)
        lit = np.abs(luma[a:b] - np.percentile(luma[a:b], 70)) / .1
        times.append((a + int(np.argmin(lit + slow[a:b] / .02))) / FPS)
    return times


# ---------------------------------------------------------------- drawing

def grab(video, t, w, h):
    raw = subprocess.run(ffmpeg("-ss", f"{max(0, t):.3f}", "-i", video, "-frames:v", 1, "-vf", f"scale={w}:{h}",
                                "-f", "rawvideo", "-pix_fmt", "rgb24", "-"), capture_output=True).stdout
    return Image.frombytes("RGB", (w, h), raw) if len(raw) == w * h * 3 else Image.new("RGB", (w, h), (60, 0, 60))


def grab_near(video, times, w, h):
    """Pictures a few seconds apart at most, read in one pass (each start of ffmpeg decodes from the last key frame)."""
    t0 = max(0, times[0])
    at = [round((t - t0) * 50) for t in times]
    pick = "+".join(f"eq(n,{n})" for n in sorted(set(at)))
    raw = subprocess.run(ffmpeg("-ss", f"{t0:.3f}", "-t", f"{times[-1] - t0 + .2:.3f}", "-i", video, "-an", "-vf",
                                f"fps=50:start_time=0,select='{pick}',scale={w}:{h}", "-fps_mode", "passthrough",
                                "-f", "rawvideo", "-pix_fmt", "rgb24", "-"), capture_output=True).stdout
    size, order = w * h * 3, sorted(set(at))
    if len(raw) != size * len(order):    # the end of the file, or a gap: one by one
        return [grab(video, t, w, h) for t in times]
    return [Image.frombytes("RGB", (w, h), raw[order.index(n) * size:(order.index(n) + 1) * size]) for n in at]


def cell_size(vw, vh):
    cols = max(1, min(8, round(SHEET_W / (CELL_AREA * vw / vh) ** .5)))
    w = SHEET_W // cols
    return cols, w, max(2, round(w * vh / vw))


def sheet(video, times, labels, shape, path):
    cols, w, h = cell_size(*shape)
    if times[-1] - times[0] < 10:
        frames = grab_near(video, list(times), w, h)
    else:
        with ThreadPoolExecutor(4) as pool:
            frames = list(pool.map(lambda t: grab(video, t, w, h), times))
    img = Image.new("RGB", (cols * w, -(-len(times) // cols) * h))
    d, f = ImageDraw.Draw(img), font(20)
    for i, (frame, label) in enumerate(zip(frames, labels)):
        x, y = i % cols * w, i // cols * h
        img.paste(frame, (x, y))
        d.rectangle((x, y, x + d.textlength(label, f) + 8, y + 25), fill=(0, 0, 0))
        d.text((x + 4, y + 1), label, (255, 230, 0), f)
        d.rectangle((x, y, x + w - 1, y + h - 1), outline=(0, 0, 0))
    img.save(path, quality=88)
    return tokens(*img.size)


KIND_COLOUR = {"Calm": (70, 100, 160), "Groove": (70, 150, 90), "Peak": (210, 90, 50), "Chorus": (200, 80, 170)}


def timeline(path, t0, dur, rgb, luma, slow, cuts, music, picked):
    """The whole video as one picture: sections, loudness, brightness, light colour, movement, cuts, moments."""
    W, left = 40 * PATCH, 92
    pw = W - left - 8
    img = Image.new("RGB", (W, 13 * PATCH), (18, 18, 22))
    d, f = ImageDraw.Draw(img), font(15)
    X = lambda t: left + t / dur * pw

    def curve(y, h, v, colour, name):
        d.text((6, y + h / 2 - 9), name, (200, 200, 200), f)
        edge = np.linspace(0, len(v), pw + 1).astype(int)
        for i in range(pw):
            s = v[edge[i]:max(edge[i] + 1, edge[i + 1])]
            if len(s):
                d.line((left + i, y + h, left + i, y + h - h * float(np.clip(s.max(), 0, 1))), tuple(c // 2 for c in colour))
                d.line((left + i, y + h, left + i, y + h - h * float(np.clip(s.mean(), 0, 1))), colour)

    if music:
        d.text((6, 6), "sections", (200, 200, 200), f)
        for w in music["windows"]:
            for s in w["sections"]:
                d.rectangle((X(s["start"]), 6, X(s["end"]) - 1, 24), KIND_COLOUR[s["kind"]])
                if X(s["end"]) - X(s["start"]) > 58:
                    d.text((X(s["start"]) + 4, 6), s["kind"], (255, 255, 255), f)
        db = music["db"]
        lo, hi = np.percentile(db, 2) - 3, db.max()
        curve(32, 70, (db - lo) / max(1, hi - lo), (120, 190, 255), "loudness")
    curve(108, 70, luma / max(.05, luma.max()), (255, 220, 120), "brightness")
    d.text((6, 184), "light", (200, 200, 200), f)
    edge = np.linspace(0, len(rgb), pw + 1).astype(int)
    for i in range(pw):
        c = rgb[edge[i]:max(edge[i] + 1, edge[i + 1])].mean(0)
        d.line((left + i, 184, left + i, 204), tuple(int(v) for v in 255 * c / max(.2, c.max())))
    curve(210, 50, slow / max(.02, np.percentile(slow, 99.5)), (140, 230, 140), "movement")
    d.text((6, 264), "cuts", (200, 200, 200), f)
    for c in cuts:
        d.line((X(c), 266, X(c), 280), (170, 170, 170))
    if music:
        for w in music["windows"]:
            for b, t in w["drops"]:
                d.rectangle((X(b), 26, X(t), 30), (255, 200, 0))
                d.line((X(t), 4, X(t), 262), (255, 60, 60), 2)
    for i, m in enumerate(picked):
        d.line((X(m["t"]), 284, X(m["t"]), 292), (255, 230, 0), 2)
        d.text((X(m["t"]) - 5, 292 + 16 * (i % 2)), str(i + 1), (255, 230, 0), f)
    step = next(s for s in (5, 10, 15, 30, 60, 120, 300, 600, 1200, 3600) if dur / s <= 14)
    for t in np.arange(-(-t0 // step) * step, t0 + dur, step):
        d.line((X(t - t0), 328, X(t - t0), 334), (150, 150, 150))
        d.text((X(t - t0) + 3, 328), f"{int(t // 60)}:{int(t % 60):02d}", (200, 200, 200), f)
    img.save(path)
    return tokens(*img.size)


NAMES = [("white", (1, 1, 1)), ("red", (1, 0, 0)), ("amber", (1, .55, .1)), ("yellow", (1, 1, .1)), ("green", (.1, 1, .1)),
         ("cyan", (.1, 1, 1)), ("blue", (.1, .2, 1)), ("purple", (.55, .1, 1)), ("magenta", (1, .1, .8))]


def colour_name(c):
    if c.max() < .05:
        return "dark"
    v = c / c.max()
    return min(NAMES, key=lambda n: np.linalg.norm(v - np.array(n[1])))[0]


def stretches(music, dur):
    """(start, end, what) rows of the report's table: the song's sections, or equal parts when there are none or too many."""
    rows = [(s["start"], s["end"], s["kind"]) for w in (music or {"windows": []})["windows"] for s in w["sections"]]
    if not 1 < len(rows) <= 30:
        n = max(1, min(24, int(dur // 10)))
        kinds = rows
        rows = []
        for i in range(n):
            a, b = i * dur / n, (i + 1) * dur / n
            share = {}
            for s, e, k in kinds:
                share[k] = share.get(k, 0) + max(0, min(e, b) - max(s, a))
            rows.append((a, b, max(share, key=share.get) if share else "-"))
    return rows


def analyse(video, args, shape, dur, sound, out):
    t0 = args.start
    with ThreadPoolExecutor(2) as pool:
        ear = pool.submit(listen, video, t0, dur) if sound else None
        rgb, luma, small = watch(video, t0, dur, out / "scan.npz")
        music = ear.result() if ear else None
    dur = len(luma) / FPS
    seen, cuts, slow = see(rgb, luma, small)
    ranked = moments(seen, music, dur)

    for old in [*out.glob("overview-*.jpg"), *out.glob("burst-*.jpg")]:
        old.unlink()
    cols, _, ch = cell_size(*shape)
    cost = lambda n: tokens(SHEET_W, -(-n // cols) * ch)
    budget = args.budget - 520                    # the timeline
    per_sheet = max(cols, min(20, 1092 // ch * cols))
    sheets = max(1, min(int(budget * .35) // cost(per_sheet), int(dur // 20) + 1))
    budget -= sheets * cost(per_sheet)
    picked = []
    for m in ranked:
        c = cost(len(BURSTS[m["kind"]]))
        if c <= budget:
            picked.append(m)
            budget -= c
        elif budget < cost(8):
            break
    picked.sort(key=lambda m: m["t"])

    files = [("timeline.png", timeline(out / "timeline.png", t0, dur, rgb, luma, slow, cuts, music, picked), "the whole video: read it first")]
    times = overview_times(sheets * per_sheet, luma, slow, dur)
    for i in range(sheets):
        part = times[i * per_sheet:(i + 1) * per_sheet]
        name = f"overview-{i + 1}.jpg"
        cost_ = sheet(video, [t0 + t for t in part], [clock(t0 + t) for t in part], shape, out / name)
        files.append((name, cost_, f"{len(part)} frames, {clock(t0 + part[0])} to {clock(t0 + part[-1])}"))
    for i, m in enumerate(picked):
        at = [m["t"] + o for o in BURSTS[m["kind"]] if 0 <= m["t"] + o < dur]
        name = f"burst-{i + 1:02d}-{m['kind'].replace(' ', '-')}.jpg"
        labels = [f"{clock(t0 + t)} {t - m['t']:+.2f}" for t in at]
        cost_ = sheet(video, [t0 + t for t in at], labels, shape, out / name)
        also = f" with {', '.join(m['with'])}" if m["with"] else ""
        files.append((name, cost_, f"{m['kind']}{also} at {clock(t0 + m['t'])}"))

    r = [f"# {video.name}", "", f"{clock(t0)} to {clock(t0 + dur)}, {shape[0]}x{shape[1]}, {len(cuts)} camera cuts"
         + ("" if music else ", **no sound**: moments come from the picture only"), ""]
    if music:
        songs = [f"{clock(t0 + w['from'])} {w['bpm']:g} bpm ({w['style']})" for w in music["windows"]]
        drops = [f"{clock(t0 + t)} (build from {clock(t0 + b)})" for w in music["windows"] for b, t in w["drops"]]
        r += ["Tempo: " + ", ".join(songs), "", "Drops: " + (", ".join(drops) or "none found"),
              "", "Lifts (the band comes in): " + (", ".join(clock(t0 + t) for t, _ in sorted(music["lifts"])) or "none found"), ""]
    r += ["| from | to | music | loudness dB | brightness 0-100 | light | movement | cuts/min | light hits/min |", "|" + "---|" * 9]
    hits = np.array([h[0] for h in seen["light hit"]])
    for a, b, k in stretches(music, dur):
        s = slice(int(a * FPS), max(int(a * FPS) + 1, int(b * FPS)))
        if not len(luma[s]):
            continue
        db = f"{np.median(music['db'][int(a * 10):max(int(a * 10) + 1, int(b * 10))]):.0f}" if music else "-"
        per = 60 / (b - a)
        r.append(f"| {clock(t0 + a)} | {clock(t0 + b)} | {k} | {db} | {100 * luma[s].mean():.0f} | {colour_name(rgb[s].mean(0))} | "
                 f"{1000 * slow[s].mean():.0f} | {((cuts >= a) & (cuts < b)).sum() * per:.0f} | {((hits >= a) & (hits < b)).sum() * per:.0f} |")
    r += ["", "| image | tokens | what |", "|---|---|---|"] + [f"| {n} | {c} | {w} |" for n, c, w in files]
    r += [f"| all | {sum(f[1] for f in files)} | |", ""]
    rest = [m for m in ranked if m not in picked][:15]
    if rest:
        r += ["Not pictured (use --at): " + ", ".join(f"{clock(t0 + m['t'])} {m['kind']}" for m in rest), ""]
    for kind in ("strobe", "blackout"):
        if seen[kind]:
            r += [f"{kind.capitalize()}s: " + ", ".join(f"{clock(t0 + a)}-{clock(t0 + e)}" for a, _, e in seen[kind][:12])
                  + (f" and {len(seen[kind]) - 12} more" if len(seen[kind]) > 12 else ""), ""]
    text = "\n".join(r)
    (out / "report.md").write_text(text, encoding="utf-8")
    print(text)
    print(f"-> {out}")


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("video", type=Path)
    p.add_argument("--budget", type=int, default=12000, help="image tokens to spend at most")
    p.add_argument("--from", dest="start", type=seconds, default=0)
    p.add_argument("--to", dest="stop", type=seconds)
    p.add_argument("--at", help="A-B: one sheet of frames over that span")
    p.add_argument("--count", type=int, default=16, help="frames in the --at sheet")
    p.add_argument("--frame", type=seconds, help="one large frame")
    p.add_argument("--out", type=Path)
    args = p.parse_args()
    sys.stdout.reconfigure(encoding="utf-8")
    video = args.video.resolve()
    if not video.is_file():
        sys.exit(f"no such file: {video}")
    vw, vh, length, sound = probe(video)
    out = args.out or ROOT / "test_output" / "video-look" / re.sub(r"[^\w.-]+", "_", video.stem)[:60]
    out.mkdir(parents=True, exist_ok=True)

    if args.frame is not None:
        w = min(vw, SHEET_W if vw >= vh else 820)
        path = out / f"frame-{args.frame:.2f}.jpg"
        img = grab(video, args.frame, w, round(w * vh / vw))
        img.save(path, quality=90)
        print(path, tokens(*img.size), "tokens")
    elif args.at:
        if not (m := re.fullmatch(r"([\d:.]+)-([\d:.]+)", args.at)):
            p.error("--at wants A-B, e.g. 1:20-1:22")
        a, b = seconds(m[1]), seconds(m[2])
        times = np.linspace(a, b, max(2, args.count))
        path = out / f"at-{a:.2f}-{b:.2f}.jpg"
        print(path, sheet(video, times, [clock(t) for t in times], (vw, vh), path), "tokens")
    else:
        dur = min(args.stop or length, length) - args.start
        if dur < 1:
            sys.exit("nothing to look at in that span")
        analyse(video, args, (vw, vh), dur, sound, out)


if __name__ == "__main__":
    main()
