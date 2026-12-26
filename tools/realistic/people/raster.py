"""A small software renderer to look at a mesh without the game (#309): flat numpy, one light and a sky fill."""
import numpy as np


def render(meshes, eye, to, fov=30, size=(480, 800), sun=(0.5, 0.7, 0.6)):
    """meshes: (vertices, triangles, vertex normals, vertex colours 0-1 linear). A PIL-ready uint8 picture."""
    W, H = size[0], size[1]
    eye, to = np.array(eye, float), np.array(to, float)
    f = to - eye; f /= np.linalg.norm(f)
    r = np.cross(f, [0, 1, 0]); r /= np.linalg.norm(r)
    u = np.cross(r, f)
    sun = np.array(sun, float); sun /= np.linalg.norm(sun)
    z = np.full((H, W), 1e9); img = np.zeros((H, W, 3)); img[:] = (0.55, 0.62, 0.68)
    s = H / 2 / np.tan(np.radians(fov / 2))
    for v, t, n, c in meshes:
        d = v - eye
        cx, cy, cz = d @ r, d @ u, d @ f
        px, py = W / 2 + cx / cz * s, H / 2 - cy / cz * s
        lit = np.clip(n @ sun, 0, 1)[:, None] * np.array([2.2, 2.05, 1.85]) + (0.55 + 0.35 * n[:, 1:2]) * np.array([0.62, 0.72, 0.9])
        col = c * lit
        X, Y = px[t], py[t]
        area = (X[:, 1] - X[:, 0]) * (Y[:, 2] - Y[:, 0]) - (X[:, 2] - X[:, 0]) * (Y[:, 1] - Y[:, 0])
        x0, x1 = np.floor(X.min(1)).astype(int), np.ceil(X.max(1)).astype(int)
        y0, y1 = np.floor(Y.min(1)).astype(int), np.ceil(Y.max(1)).astype(int)
        keep = (area < -1e-6) & (x1 >= 0) & (y1 >= 0) & (x0 < W) & (y0 < H) & (cz[t].min(1) > 0.01)
        big = np.maximum(x1 - x0, y1 - y0) + 1
        lo = 0
        for n_px in (3, 6, 12, 24, 64, 200, 1200):   # triangles of one size at a time, all their pixels at once
            for part in np.array_split(ids := np.nonzero(keep & (big > lo) & (big <= n_px))[0], max(1, len(ids) * n_px * n_px // 4_000_000)):
                if len(part) == 0:
                    continue
                o = np.arange(n_px)
                gx = (x0[part][:, None, None] + o[None, None, :]) + 0.5
                gy = (y0[part][:, None, None] + o[None, :, None]) + 0.5
                X_, Y_, a_ = X[part], Y[part], area[part][:, None, None]
                e = lambda q: q[:, None, None]
                w1 = ((gx - e(X_[:, 0])) * e(Y_[:, 2] - Y_[:, 0]) - e(X_[:, 2] - X_[:, 0]) * (gy - e(Y_[:, 0]))) / a_
                w2 = (e(X_[:, 1] - X_[:, 0]) * (gy - e(Y_[:, 0])) - (gx - e(X_[:, 0])) * e(Y_[:, 1] - Y_[:, 0])) / a_
                w0 = 1 - w1 - w2
                q = (w0 >= 0) & (w1 >= 0) & (w2 >= 0) & (gx > 0) & (gx < W) & (gy > 0) & (gy < H)
                k, iy, ix = np.nonzero(q)
                if len(k) == 0:
                    continue
                w = np.stack([w0[q], w1[q], w2[q]], 1)
                T = t[part][k]
                zz = (w * cz[T]).sum(1)
                at = (y0[part][k] + iy) * W + x0[part][k] + ix
                order = np.lexsort((zz, at))
                at, zz, w, T = at[order], zz[order], w[order], T[order]
                first = np.r_[True, at[1:] != at[:-1]]
                at, zz, w, T = at[first], zz[first], w[first], T[first]
                near = zz < z.ravel()[at]
                at = at[near]
                z.reshape(-1)[at] = zz[near]
                img.reshape(-1, 3)[at] = (w[near][:, :, None] * col[T[near]]).sum(1)
            lo = n_px
    img = np.clip(img / (1 + img * 0.35), 0, 1) ** (1 / 2.2)
    return (img * 255).astype(np.uint8)
