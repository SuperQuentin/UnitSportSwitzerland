#!/usr/bin/env python3
"""A rendered view as an old print (#2639): soft lens, black and white film, sepia, grain, a white border.

    tools/oldphoto/print.py VIEW.png OUT.jpg [--height 768] [--seed 1957]

The border is OldPhoto.Border of the print's height on all four sides, the picture inside it 4:3 (OldPhoto.Aspect): the
ghost and then/now find the picture by those two numbers. The same view and seed give the same print.
"""
import argparse

import numpy as np
from PIL import Image, ImageFilter

BORDER = 0.045
ASPECT = 4 / 3


def noise(rng, w, h, size):
    small = rng.normal(0, 1, (int(h / size) + 2, int(w / size) + 2)).astype(np.float32)
    n = np.asarray(Image.fromarray(small).resize((w, h), Image.BICUBIC))
    return n / n.std()


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("view")
    ap.add_argument("out")
    ap.add_argument("--height", type=int, default=768, help="px of the whole print")
    ap.add_argument("--seed", type=int, default=1957)
    a = ap.parse_args()
    rng = np.random.default_rng(a.seed)
    b = round(a.height * BORDER)
    h = a.height - 2 * b
    w = round(h * ASPECT)

    im = Image.open(a.view).convert("RGB")
    iw, ih = im.size
    cw = min(iw, round(ih * ASPECT))
    ch = min(ih, round(cw / ASPECT))
    im = im.crop(((iw - cw) // 2, (ih - ch) // 2, (iw + cw) // 2, (ih + ch) // 2)).resize((w, h), Image.LANCZOS)
    c = np.asarray(im, np.float32) / 255
    # film of the time: blind to little, but slow in the red, so a blue sky comes out light
    g = c @ np.array([0.24, 0.46, 0.30], np.float32)
    soft = lambda x, r: np.asarray(Image.fromarray((x * 255).clip(0, 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(r)), np.float32) / 255
    y, x = np.mgrid[0:h, 0:w].astype(np.float32)
    r = np.hypot((x - w / 2) / (w / 2), (y - h / 2) / (h / 2)) / np.sqrt(2)
    edge = np.clip((r - 0.35) / 0.65, 0, 1) ** 1.5
    g = soft(g, 0.7) * (1 - edge) + soft(g, 2.4) * edge        # the lens: sharp in the middle only
    g = 0.86 * g + 0.14 * soft(np.clip(g - 0.55, 0, 1) * 2, 14)  # the ice blooms
    lo, hi = np.percentile(g, (0.5, 99.5))
    g = np.clip((g - lo) / (hi - lo), 0, 1)
    g = g * g * (3 - 2 * g) * 0.45 + g * 0.55
    g *= 1 - 0.30 * r ** 2.4
    grain = noise(rng, w, h, 1.3) * 0.7 + noise(rng, w, h, 2.6) * 0.5
    g += grain * 0.040 * (0.4 + 1.2 * np.sqrt(np.clip(g * (1 - g), 0, 1)))
    g += noise(rng, w, h, 170) * 0.012                          # uneven development
    g = np.clip(g, 0, 1)
    dark, light = np.array([0.150, 0.105, 0.070]), np.array([0.945, 0.890, 0.770])
    pic = dark + (light - dark) * (g[..., None] ** np.array([0.96, 1.02, 1.12]))

    paper = np.array([0.935, 0.905, 0.835])
    out = np.ones((a.height, w + 2 * b, 3)) * paper
    out += noise(rng, w + 2 * b, a.height, 60)[..., None] * 0.006 + noise(rng, w + 2 * b, a.height, 1.5)[..., None] * 0.005
    out[b:b + h, b:b + w] = pic
    im = Image.fromarray((out.clip(0, 1) * 255).astype(np.uint8))
    im.save(a.out, quality=84, optimize=True)
    print(f"[print] {a.out}: {im.size[0]} x {im.size[1]}")


if __name__ == "__main__":
    main()
