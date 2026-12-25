"""Fewer triangles on a subset of the same vertices (#309): quadric half-edge collapses in rounds of independent edges."""
import numpy as np


def simplify(v, tri, targets, importance=None, locked=None, even=0.0, extra=()):
    """
    tri at each of the falling `targets` (triangle counts), all on v's own vertices. importance: a weight a vertex (more: kept
    longer); locked: vertices never moved; even: how much long edges cost (keeps the triangles alike in size, for cloth);
    extra: other positions of the same vertices (the other builds), which a collapse must not fold either.
    """
    n = len(v)
    imp = np.ones(n) if importance is None else importance
    lock = np.zeros(n, bool) if locked is None else locked
    tri = tri[(tri[:, 0] != tri[:, 1]) & (tri[:, 1] != tri[:, 2]) & (tri[:, 0] != tri[:, 2])]
    e1, e2 = v[tri[:, 1]] - v[tri[:, 0]], v[tri[:, 2]] - v[tri[:, 0]]
    fn = np.cross(e1, e2)
    area = np.linalg.norm(fn, axis=1)
    fn = fn / np.maximum(area, 1e-15)[:, None]
    pl = np.concatenate([fn, -(fn * v[tri[:, 0]]).sum(1, keepdims=True)], 1)
    Q = np.zeros((n, 4, 4))
    K = pl[:, :, None] * pl[:, None, :] * area[:, None, None]
    for c in range(3):
        np.add.at(Q, tri[:, c], K)
    # an open edge holds its place: a plane through it, square to its face
    ed = np.concatenate([tri[:, [0, 1]], tri[:, [1, 2]], tri[:, [2, 0]]])
    face = np.tile(np.arange(len(tri)), 3)
    key = np.sort(ed, 1) @ np.array([n, 1])
    u, inv, cnt = np.unique(key, return_inverse=True, return_counts=True)
    open_ = cnt[inv] == 1
    d = v[ed[open_, 1]] - v[ed[open_, 0]]
    m = np.cross(d, fn[face[open_]])
    ln = np.linalg.norm(m, axis=1, keepdims=True)
    m = m / np.maximum(ln, 1e-12)
    bp = np.concatenate([m, -(m * v[ed[open_, 0]]).sum(1, keepdims=True)], 1)
    B = bp[:, :, None] * bp[:, None, :] * (ln[:, 0] ** 2 * 6)[:, None, None]
    for c in range(2):
        np.add.at(Q, ed[open_, c], B)
    border = np.zeros(n, bool); border[ed[open_].ravel()] = True
    out = []
    poses = [v, *extra]
    for goal in targets:
        while len(tri) > goal:
            ed = np.concatenate([tri[:, [0, 1]], tri[:, [1, 2]], tri[:, [2, 0]]])
            ed = np.unique(np.concatenate([ed, ed[:, ::-1]]), axis=0)   # from -> to
            ed = ed[~lock[ed[:, 0]] & ~(border[ed[:, 0]] & ~border[ed[:, 1]])]
            q = Q[ed[:, 0]] + Q[ed[:, 1]]
            p = np.concatenate([v[ed[:, 1]], np.ones((len(ed), 1))], 1)
            L2 = ((v[ed[:, 0]] - v[ed[:, 1]]) ** 2).sum(1)
            cost = (np.einsum('ni,nij,nj->n', p, q, p) + even * L2 * L2) * imp[ed[:, 0]] + 1e-12 * L2
            order = np.argsort(cost)
            faces_of = [[] for _ in range(n)]
            for i, t in enumerate(tri.tolist()):
                for c in t:
                    faces_of[c].append(i)
            T = tri.tolist()
            busy = np.zeros(n, bool)
            want = max(1, min((len(tri) - goal) // 2 + 1, len(order) // 24 + 1))
            done = 0
            moved = {}
            for i in order[:max(want * 6, 200)]:
                a, b = int(ed[i, 0]), int(ed[i, 1])
                if busy[a] or busy[b]:
                    continue
                ring = {c for f in faces_of[a] for c in T[f]}
                ring_b = {c for f in faces_of[b] for c in T[f]}
                shared = [f for f in faces_of[a] if b in T[f]]
                if len((ring & ring_b) - {a, b}) != len(shared):
                    continue   # would pinch the surface
                keep = [T[f] for f in faces_of[a] if b not in T[f]]
                ok = bool(keep)
                if ok:
                    k0 = np.array(keep); k1 = np.where(k0 == a, b, k0)
                    for x in poses:
                        n0 = np.cross(x[k0[:, 1]] - x[k0[:, 0]], x[k0[:, 2]] - x[k0[:, 0]])
                        n1 = np.cross(x[k1[:, 1]] - x[k1[:, 0]], x[k1[:, 2]] - x[k1[:, 0]])
                        l0, l1 = np.linalg.norm(n0, axis=1), np.linalg.norm(n1, axis=1)
                        if ((n0 * n1).sum(1) < 0.35 * l0 * l1).any() or (l1 < 1e-10).any():
                            ok = False
                            break
                if not ok:
                    continue
                busy[list(ring | ring_b)] = True
                moved[a] = b
                Q[b] += Q[a]
                done += 1
                if done >= want:
                    break
            if not moved:
                break
            remap = np.arange(n)
            for a, b in moved.items():
                remap[a] = b
            tri = remap[tri]
            tri = tri[(tri[:, 0] != tri[:, 1]) & (tri[:, 1] != tri[:, 2]) & (tri[:, 0] != tri[:, 2])]
        out.append(tri.copy())
    return out
