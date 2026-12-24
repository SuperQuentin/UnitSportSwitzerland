"""raw_<tree>_<pass>.png of bake.gd -> assets/realistic/trees/impostors.webp (colour, alpha) and impostors_n.webp (normal x, y, sky)."""
import os, sys
import numpy as np
from PIL import Image
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
from cards import box, lin, srgb, OUT
S, FW, FH = 3, 192, 256; W, H = 8 * FW, 3 * FH
raw = sys.argv[1]
def old(name, mode):
    p = f"{OUT}/{name}.webp"
    return np.array(Image.open(p).convert(mode)) if os.path.exists(p) else np.zeros((H * 4, W * 4, len(mode)), np.uint8)
A, N = old("impostors", "RGBA"), old("impostors_n", "RGB")
down = lambda x: x.reshape(H, S, W, S, -1).mean((1, 3))
for k in range(16):
    if not os.path.exists(f"{raw}/raw_{k}_0.png"): continue
    c = np.asarray(Image.open(f"{raw}/raw_{k}_0.png").convert("RGBA"), np.float32) / 255; n = np.asarray(Image.open(f"{raw}/raw_{k}_1.png").convert("RGB"), np.float32) / 255
    w = (c[..., 3:] > .5).astype(np.float32)
    a = down(w); col = down(lin(c[..., :3]).astype(np.float32) * w) / np.maximum(a, 1e-4); nr = down(n * w) / np.maximum(a, 1e-4)
    both = np.concatenate([col, nr], -1).astype(np.float32); have = (a[..., 0] > .02)
    # what the mipmaps blend in beyond an outline is the crown's own colour; a picture never reads its neighbour's
    for t in range(3):
        for f in range(8):
            at = np.s_[t * FH:(t + 1) * FH, f * FW:(f + 1) * FW]; q = both[at]; m = have[at]; aw = a[at][..., 0]; todo = ~m; src = q * aw[..., None]
            for r in (1, 3, 8, 24, 80):
                d = box(aw, r); hit = todo & (d > 1e-3)
                for i in range(6): q[..., i][hit] = (box(src[..., i], r) / np.maximum(d, 1e-6))[hit]
                todo &= ~hit
            q[todo] = src.reshape(-1, 6).sum(0) / max(aw.sum(), 1e-3)
    to8 = lambda x: (np.clip(x, 0, 1) * 255 + .5).astype(np.uint8); at = np.s_[k // 4 * H:(k // 4 + 1) * H, k % 4 * W:(k % 4 + 1) * W]
    A[at] = np.concatenate([to8(srgb(both[..., :3])), to8(a)], -1); N[at] = to8(both[..., 3:])
Image.fromarray(A).save(f"{OUT}/impostors.webp", quality=90, alpha_quality=95, method=5, exact=True)
Image.fromarray(N).save(f"{OUT}/impostors_n.webp", quality=88, method=5)
print("impostors", A.shape)
