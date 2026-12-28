"""What was found, drawn from the .motion file alone on black: never a picture of the video."""
import subprocess

import numpy as np
from PIL import Image, ImageDraw

from .common import clock, ffmpeg, look

BONES = [(0, 1), (1, 3), (1, 4), (3, 5), (5, 7), (4, 6), (6, 8), (1, 2), (2, 9), (2, 10), (9, 11), (11, 13), (13, 15), (10, 12), (12, 14), (14, 16)]
OWN_RIGHT, OWN_LEFT, SPINE = (255, 150, 70), (90, 190, 255), (235, 235, 235)


def skeleton(d, joints, yaw, box, hands=(np.nan, np.nan)):
    """As the audience sees it, turned by the yaw; feet on the box's floor."""
    x0, y0, x1, y1 = box
    k, cx, floor = (y1 - y0) / 2.3, (x0 + x1) / 2, y1 - .04 * (y1 - y0)
    d.line((x0, floor, x1, floor), (50, 50, 55))
    x = np.cos(yaw) * joints[:, 0] + np.sin(yaw) * joints[:, 2]
    at = lambda i: (cx + k * x[i], floor - k * joints[i, 1])
    w = max(2, round(k * .03))
    for a, b in BONES:
        d.line((*at(a), *at(b)), OWN_RIGHT if b % 2 and b > 2 else OWN_LEFT if b > 2 else SPINE, w)
    for s, v in enumerate(hands):             # a disc for a fist, a ring as wide as the hand is open
        if not np.isnan(v):
            (x_, y_), r = at(7 + s), k * (.035 + .05 * v)
            d.ellipse((x_ - r, y_ - r, x_ + r, y_ + r), fill=None if v > .5 else (OWN_RIGHT, OWN_LEFT)[s], outline=(OWN_RIGHT, OWN_LEFT)[s], width=w)
    r = k * .1
    d.ellipse((at(0)[0] - r, at(0)[1] - r, at(0)[0] + r, at(0)[1] + r), outline=SPINE, width=w)


def mouth(d, lips, box):
    x0, y0, x1, y1 = box
    opened, wide, round_, press, smile, brow = lips
    cx, cy, u = (x0 + x1) / 2, (y0 + y1) / 2 + .1 * (y1 - y0), (x1 - x0) / 2
    w, h = u * (.45 + .3 * wide - .22 * round_), u * max(.03, .45 * opened)
    d.ellipse((cx - w, cy - h, cx + w, cy + h), fill=(120, 20, 40), outline=(230, 110, 120), width=max(1, round(u * .08 * (1 - .6 * press))))
    for s in (-1, 1):
        d.line((cx + s * w, cy, cx + s * w * 1.25, cy - smile * u * .22), (230, 110, 120), 2)
        y = y0 + .14 * (y1 - y0) - brow * u * .16
        d.line((cx + s * u * .25, y, cx + s * u * .7, y), (200, 200, 200), 2)


def plan(d, stage, i, has, box, reach):
    """From above, the audience at the bottom; the last three seconds as a trail."""
    x0, y0, x1, y1 = box
    k, cx, cy = min(x1 - x0, y1 - y0) / 2 / reach, (x0 + x1) / 2, (y0 + y1) / 2
    d.rectangle(box, outline=(60, 60, 65))
    at = lambda j: (cx + k * stage[j, 0], cy + k * stage[j, 1])
    for j in range(max(1, i - 75), i + 1):
        if has[j] & has[j - 1] & 4:
            d.line((*at(j - 1), *at(j)), (90, 90, 60), 2)
    if has[i] & 4:
        x, y = at(i)
        yaw = stage[i, 2]
        d.ellipse((x - 5, y - 5, x + 5, y + 5), fill=(255, 220, 80))
        d.line((x, y, x + 22 * np.sin(yaw), y + 22 * np.cos(yaw)), (255, 220, 80), 3)


def reach_of(t):
    some = (t["has"] & 4) > 0
    return max(1.5, 1.1 * np.abs(t["stage"][some, :2]).max()) if some.any() else 2


def preview(t, path, sound=None):
    W, H, n = 960, 540, len(t["has"])
    p = subprocess.Popen(ffmpeg("-y", "-f", "rawvideo", "-pix_fmt", "rgb24", "-s", f"{W}x{H}", "-r", t["rate"], "-i", "-", *(["-i", sound] if sound else []),
                                "-map", "0:v", *(["-map", "1:a", "-c:a", "aac"] if sound else []), "-t", n / t["rate"],
                                "-c:v", "libx264", "-preset", "veryfast", "-pix_fmt", "yuv420p", path), stdin=subprocess.PIPE)
    reach, f = reach_of(t), look.font(20)
    for i in range(n):
        img = Image.new("RGB", (W, H))
        d = ImageDraw.Draw(img)
        has = t["has"][i]
        if has & 9:
            skeleton(d, t["joints"][i], t["stage"][i, 2] if has & 4 else 0, (20, 40, 560, 530), t["hands"][i])
        if has & 2:
            mouth(d, t["lips"][i], (650, 40, 850, 240))
        plan(d, t["stage"], i, t["has"], (600, 270, 940, 530), reach)
        d.text((10, 8), f"{clock(i / t['rate'])}  shot {t['shot'][i]}  {parts(has)}", (170, 170, 170), f)
        p.stdin.write(img.tobytes())
    p.stdin.close()
    return p.wait() == 0


def parts(has):
    return " ".join(n for b, n in ((1, "body"), (8, "body made up"), (2, "lips"), (4, "stage"), (16, "microphone L"), (32, "microphone R")) if has & b) or "nothing kept"


def sheet(t, path):
    """1456 x 812, about 1500 tokens: coverage over the song, 24 moments spread over what was kept, the walk on the stage."""
    W, H, n, rate = 1456, 812, len(t["has"]), t["rate"]
    img = Image.new("RGB", (W, H), (8, 8, 10))
    d, f = ImageDraw.Draw(img), look.font(15)
    X = lambda i: 60 + i / n * (W - 70)
    for r, (bit, name, colour) in zip((0, 0, 1, 2), ((1, "body", OWN_LEFT), (8, "body", (50, 80, 110)), (2, "lips", (230, 110, 120)), (4, "stage", (255, 220, 80)))):
        d.text((6, 6 + r * 20), name, (200, 200, 200), f)
        for a, b in look.spans((t["has"] & bit) > 0, 1):
            d.rectangle((X(a), 8 + r * 20, max(X(a) + 1, X(b) - 1), 22 + r * 20), colour)
    for i in np.flatnonzero(np.diff(t["shot"])):
        d.line((X(i + 1), 66, X(i + 1), 72), (150, 150, 150))
    kept = np.flatnonzero(t["has"] & 15)
    if not len(kept):
        img.save(path, quality=88)
        return
    some = np.unique(kept[np.linspace(0, len(kept) - 1, 23).round().astype(int)])
    cw, ch, reach = W // 8, (H - 76) // 3, reach_of(t)
    for k, i in enumerate(some):
        x, y, has = k % 8 * cw, 76 + k // 8 * ch, t["has"][i]
        d.rectangle((x, y, x + cw - 1, y + ch - 1), outline=(45, 45, 50))
        if has & 9:
            skeleton(d, t["joints"][i], t["stage"][i, 2] if has & 4 else 0, (x + 4, y + 20, x + cw - 4, y + ch - 4), t["hands"][i])
        if has & 2:
            mouth(d, t["lips"][i], (x + cw - 62, y + 22, x + cw - 6, y + 78) if has & 9 else (x + 40, y + 60, x + cw - 40, y + 60 + cw - 80))
        if has & 4:
            plan(d, t["stage"], i, t["has"], (x + 3, y + 22, x + 48, y + 67), reach)
        d.text((x + 4, y + 2), clock(i / rate) + (" made up" if has & 8 else ""), (255, 230, 0), f)
    x, y = 7 * cw, 76 + 2 * ch
    for i in range(1, n):
        if t["has"][i] & t["has"][i - 1] & 4:
            c = (cw / 2 / reach)
            at = lambda j: (x + cw / 2 + c * t["stage"][j, 0], y + ch / 2 + c * t["stage"][j, 1])
            d.line((*at(i - 1), *at(i)), (255, 220, 80) if t["shot"][i] == t["shot"][i - 1] else (255, 60, 60), 1)
    d.text((x + 4, y + 2), f"walk, {2 * reach:.1f} m wide", (255, 230, 0), f)
    img.save(path, quality=88)
