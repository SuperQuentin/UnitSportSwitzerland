"""Makes assets/realistic/sky/cloud_noise.png (#2731): 64 x 64 x 64 tiling noise as 8 x 8 slices for the clouds of
shaders/real_sky.gdshaderinc. Red: billowy shape (Perlin cut by Worley cells), green: finer Worley. Ours, no source.

  python tools/realistic/cloud_noise.py assets/realistic/sky/cloud_noise.png"""
import sys
import numpy as np
from PIL import Image

N = 64
rng = np.random.default_rng(2731)
g = (np.arange(N) + 0.5) / N
Z, Y, X = np.meshgrid(g, g, g, indexing="ij")


def worley(cells):
    pts = rng.random((cells, cells, cells, 3))
    P = np.stack([Z, Y, X], -1) * cells
    I = np.floor(P).astype(int)
    best = np.full(X.shape, 9.0)
    for a in (-1, 0, 1):
        for b in (-1, 0, 1):
            for c in (-1, 0, 1):
                J = I + (a, b, c)
                q = pts[J[..., 0] % cells, J[..., 1] % cells, J[..., 2] % cells] + J
                best = np.minimum(best, ((q - P) ** 2).sum(-1))
    return 1 - np.clip(np.sqrt(best), 0, 1)


def perlin(cells):
    v = rng.normal(size=(cells, cells, cells, 3))
    v /= np.linalg.norm(v, axis=-1, keepdims=True)
    P = np.stack([Z, Y, X], -1) * cells
    I = np.floor(P).astype(int)
    F = P - I
    S = F ** 3 * (F * (F * 6 - 15) + 10)
    out = 0
    for a in (0, 1):
        for b in (0, 1):
            for c in (0, 1):
                J = (I + (a, b, c)) % cells
                d = (v[J[..., 0], J[..., 1], J[..., 2]] * (F - (a, b, c))).sum(-1)
                w = np.prod(np.where(np.array((a, b, c)) == 1, S, 1 - S), -1)
                out = out + w * d
    return out


def unit(a, lo=0.5, hi=99.5):
    l, h = np.percentile(a, [lo, hi])
    return np.clip((a - l) / (h - l), 0, 1)


p = unit(perlin(4) + perlin(8) * 0.5 + perlin(16) * 0.25)
w = worley(4) * 0.625 + worley(8) * 0.25 + worley(16) * 0.125
shape = unit(p * 0.55 + unit(w) * 0.6)
fine = unit(worley(6) * 0.6 + worley(12) * 0.3 + worley(20) * 0.1)
rgb = (np.stack([shape, fine, np.zeros_like(fine)], -1) * 255 + 0.5).astype(np.uint8)
sheet = np.zeros((N * 8, N * 8, 3), np.uint8)
for i in range(N):
    y, x = divmod(i, 8)
    sheet[y * N:(y + 1) * N, x * N:(x + 1) * N] = rgb[i]
Image.fromarray(sheet).save(sys.argv[1], optimize=True)
