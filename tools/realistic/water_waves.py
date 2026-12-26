"""Makes assets/realistic/water/waves.png (#2792): the realistic water's wind waves, 32 pictures of 128 x 128 in 8 x 4,
a tile that repeats in space and in time without a jump.
A patch of a wind sea with the slopes the same at every scale (k^-4), so one tile serves ripples of centimetres and waves
of tens of metres: a tile L metres wide runs through once in 2 sqrt(2 pi L / g) seconds (deep-water dispersion).
Wind along +x. Red, green: slope / 8 + 0.5 (rms 1); blue: slope squared / 8 (clipped), so a mipmap still knows how rough
what it averaged was; alpha: height / 8 + 0.5 (rms 1).
  python tools/realistic/water_waves.py assets/realistic/water/waves.png"""
import sys
import numpy as np
from PIL import Image

N, FRAMES, LOOPS, LAST = 128, 32, 2, 13
rng = np.random.default_rng(2792)
n = np.fft.fftfreq(N, 1 / N)
kx, ky = np.meshgrid(n, n)
k = np.hypot(kx, ky)
k1 = np.maximum(k, 1e-6)
band = np.clip((k - 1.0) / 1.5, 0, 1) * np.clip((LAST + 1 - k) / 3, 0, 1)
turn = np.arctan2(ky, kx)
spread = np.maximum(np.cos(turn / 2), 0) ** 5 + 0.04
amp = band * spread / k1 ** 2 * np.sqrt(-2 * np.log(rng.random((N, N)))) * np.exp(2j * np.pi * rng.random((N, N)))
cycles = np.maximum(np.round(LOOPS * np.sqrt(k1)), 1)

height, sx, sy = [], [], []
for f in range(FRAMES):
    h = amp * np.exp(-2j * np.pi * cycles * f / FRAMES)
    back = lambda a: np.real(np.fft.ifft2(a)) * N * N
    height.append(back(h)); sx.append(back(h * 1j * kx)); sy.append(back(h * 1j * ky))
height, sx, sy = map(np.array, (height, sx, sy))
s = height.std()
height /= s
# crests narrower than troughs (Stokes' second order)
c = 0.16
sx, sy = sx * (1 + 2 * c * height), sy * (1 + 2 * c * height)
height = height + c * (height ** 2 - 1)
r = np.sqrt((sx ** 2 + sy ** 2).mean() / 2)
sx /= r; sy /= r; height /= height.std()
print("slope max %.2f, along/across %.2f" % (np.abs(sx).max(), sx.std() / sy.std()))
out = np.stack([sx / 8 + 0.5, sy / 8 + 0.5, (sx ** 2 + sy ** 2) / 8, height / 8 + 0.5], -1)
out = (np.clip(out, 0, 1) * 255 + 0.5).astype(np.uint8)
sheet = np.concatenate([np.concatenate(list(out[r * 8:r * 8 + 8]), 1) for r in range(FRAMES // 8)], 0)
Image.fromarray(sheet, "RGBA").save(sys.argv[1], optimize=True)
