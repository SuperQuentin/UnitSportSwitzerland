"""One stage for every camera.

A frame gives, for the lead: q = where the hips are from the picture's middle and scale = how big a metre is there (both in
picture heights, in the camera's reference frame, so its pans and zooms are out), and the yaw as seen. A camera has a turn phi,
a place o and a lens f (picture heights), and puts the lead at
    o + R(phi) (x, -f w),   x = q.x / scale,  w = 1 / scale,   facing  yaw - atan(q.x / f) + phi.
Just before and just after a cut the lead is at one place, facing one way: that, over all cuts, gives every camera.
"""
import cv2
import numpy as np

from .common import FPS, wrap
from .detect import similar

FAR = 12.0             # m: how far a camera usually is, where the cuts leave it open


def compose(a, b):
    """a after b, both 2x3."""
    return np.hstack([a[:, :2] @ b[:, :2], a[:, :2] @ b[:, 2:] + a[:, 2:]])


def inverse(a):
    m = np.linalg.inv(a[:, :2])
    return np.hstack([m, -m @ a[:, 2:]])


def cameras(marks):
    """marks: per shot (points, ORB descriptors) or None. Returns (camera of each shot, the turn-zoom-shift into its reference)."""
    match, refs = cv2.BFMatcher(cv2.NORM_HAMMING, crossCheck=True), []
    cam, into = np.zeros(len(marks), int), [np.eye(2, 3)] * len(marks)
    rich = lambda m: m is not None and m[1] is not None and len(m[1]) >= 20
    for s, m in enumerate(marks):
        best = (0, None, None)
        for c, r in enumerate(refs if rich(m) else []):
            if r is None:
                continue
            got = [g for g in match.match(m[1], r[1]) if g.distance < 48]
            if len(got) < 18:
                continue
            t, share = similar(m[0][[g.queryIdx for g in got]], r[0][[g.trainIdx for g in got]], .008)
            agree = share * len(got)
            if t is not None and agree >= 18 and share > .3 and .25 < np.hypot(t[0, 0], t[1, 0]) < 4 and agree > best[0]:
                best = (agree, c, t)
        if best[1] is None:
            cam[s] = len(refs)
            refs.append(m if rich(m) else None)
        else:
            cam[s], into[s] = best[1], best[2]
    return cam, into


def motion(move, sure, a, b, into):
    """For frames a..b of a shot: 2x3 into the camera's reference, and whether the camera's movement is known there."""
    n = b - a
    out = np.zeros((n, 2, 3))
    out[0] = here = np.eye(2, 3)
    for i in range(1, n):
        out[i] = here = compose(here, move[a + i])
    mark = compose(into, inverse(out[min(2, n - 1)]))
    out = np.stack([compose(mark, m) for m in out])
    known = sure[a:b] > .3
    known[0] = True
    step = np.abs(move[a:b] - np.eye(2, 3)).max((1, 2)) * known
    ok, i = np.ones(n, bool), 0
    while i < n:                              # a flash over a still camera is nothing; in a pan, or for long, it is lost
        j = i
        while j < n and not known[j]:
            j += 1
        if j > i and (j - i > FPS // 2 or step[max(0, i - 6):j + 6].max() > .0015):
            ok[i:] = False
            break
        i = j + 1
    if known.mean() < .5:
        ok[:] = False
    return out, ok


def reference(q, scale, into):
    """Points and sizes of a shot into the camera's reference frame."""
    return np.einsum("nij,nj->ni", into[:, :, :2], q) + into[:, :, 2], scale * np.hypot(into[:, 0, 0], into[:, 1, 0])


def ends(at, x, w, yaw, good, t0, t1):
    """(x, w, yaw, s from the cut, quality) at the start and the end of a shot, from the frames next to the cut."""
    out = []
    for cut, idx in ((t0, np.flatnonzero(good)[:8]), (t1, np.flatnonzero(good)[-8:])):
        if len(idx) < 2:
            out.append(None)
            continue
        t = (at[idx] - cut) / FPS
        gap = np.abs(t).min()
        near = np.abs(t) < gap + .5
        idx, t = idx[near], t[near]
        vals = [x[idx], w[idx], np.unwrap(yaw[idx])]
        if len(idx) >= 5 and gap < .15:       # a line through them, read at the cut
            vals = [np.polyfit(t, v, 1)[1] for v in vals]
        else:
            vals = [v[np.abs(t).argmin()] for v in vals]
        out.append((*vals, gap, min(1, len(idx) / 5)))
    return out


def place(cam, x, w, yaw, sol):
    """Stage x, z, yaw of observations by a camera."""
    phi, f, o = sol["phi"][cam], sol["f"][cam], sol["o"][cam]
    d, c, s = -f * w, np.cos(phi), np.sin(phi)
    return np.stack([o[..., 0] + c * x + s * d, o[..., 1] - s * x + c * d, wrap(yaw - np.arctan2(x, f * w) + phi)], -1)


def solve(cuts, ncam, depth, front, weight, clips):
    """cuts: [((camera, end), (camera, end))]; depth: usual w of each camera; front, weight: frames seen facing it / in all;
    clips: the cameras of each clip. Returns phi, f, o, and group per camera (-1: not tied in)."""
    prior = FAR / np.maximum(depth, .2)
    sol = {"phi": np.zeros(ncam), "f": prior.copy(), "o": np.zeros((ncam, 2))}
    ties = [(ca, cb, ea, eb) for (ca, ea), (cb, eb) in cuts if ea and eb and ca != cb and ea[3] + eb[3] < 1.0]
    ca, cb = np.array([t[0] for t in ties], int), np.array([t[1] for t in ties], int)
    a, b = np.array([t[2] for t in ties]).reshape(-1, 5), np.array([t[3] for t in ties]).reshape(-1, 5)
    gap, q = a[:, 3] + b[:, 3], a[:, 4] * b[:, 4]
    trust = np.ones(len(ties))
    differ = lambda s: place(ca, *a[:, :3].T, s) - place(cb, *b[:, :3].T, s)       # x, z, yaw left at each cut
    group = np.arange(ncam)
    for _ in range(3 if len(ties) else 0):
        d = differ({**sol, "phi": np.zeros(ncam)})[:, 2]
        group, links = grouped(ca, cb, d, trust * q / (1 + 8 * gap), ncam)
        refs = [some[np.argmax(front[some] + 1e-3 * weight[some])] for g in np.unique(group) for some in [np.flatnonzero(group == g)]]
        for ref in refs:                       # a first idea along the best ties
            sol["phi"][ref], sol["o"][ref], todo, seen = 0, 0, [ref], {ref}
            while todo:
                c = todo.pop()
                for o, turn in links[c]:
                    if o in seen:
                        continue
                    sol["phi"][o], sol["o"][o] = sol["phi"][c] + turn, 0
                    left, here = differ(sol), ((ca == c) & (cb == o)) | ((ca == o) & (cb == c))
                    sol["o"][o] = np.median(left[here, :2] * np.where(ca[here] == c, 1, -1)[:, None], 0)
                    seen.add(o)
                    todo.append(o)
        sol = together(sol, ca, cb, differ, gap, trust * q * (group[ca] == group[cb]), depth, prior, refs)
        d = differ(sol)                        # a tie no placing can meet was not one person
        trust = np.where((np.abs(d[:, 2]) < .5 + gap) & (np.hypot(d[:, 0], d[:, 1]) < .7 + 1.5 * gap), 1, .1)
    main = set()
    for cams in clips:
        cams = np.array(sorted(cams), int)
        if len(cams):
            main.add(max(np.unique(group[cams]), key=lambda g: weight[cams][group[cams] == g].sum()))
    sol["group"] = np.where(np.isin(group, list(main)), group, -1)
    return sol


def together(sol, ca, cb, differ, gap, weight, depth, prior, refs):
    """Every turn, place and lens at once (Levenberg-Marquardt), cuts that are far off counting less and less."""
    n = len(prior)
    unpack = lambda v: {"phi": v[:n], "o": v[n:3 * n].reshape(-1, 2), "f": prior * np.exp(np.clip(v[3 * n:], -2, 2))}
    hold = np.full(4 * n, 1e-3)
    hold[3 * n:] = 1 / .6                      # the lens stays near its usual unless the cuts say otherwise
    hold[refs] = 100

    def left(v):
        s = unpack(v)
        d = differ(s)
        out = np.empty((len(ca), 3))
        out[:, 2] = d[:, 2] / (.17 + 1.2 * gap)
        cov = np.eye(2) * ((.08 + .9 * gap) ** 2)[:, None, None]
        for c in (ca, cb):                     # depth is only as good as the size
            deep = np.stack([np.sin(v0[c]), np.cos(v0[c])], 1)
            cov = cov + deep[:, :, None] * deep[:, None, :] * ((.03 * prior[c] * depth[c]) ** 2)[:, None, None]
        out[:, :2] = np.linalg.solve(np.linalg.cholesky(cov), d[:, :2, None])[..., 0]
        return out
    v = np.concatenate([sol["phi"], sol["o"].ravel(), np.log(sol["f"] / prior)])
    lam = 1e-2
    for _ in range(25):
        v0 = v[:n]
        r = left(v)
        w = np.sqrt(weight[:, None] / (1 + (r / 2.5) ** 2))
        J = np.empty((r.size, 4 * n))
        for k in range(4 * n):
            step = v.copy()
            step[k] += 1e-5
            J[:, k] = ((left(step) - r) * w).ravel() / 1e-5
        A, y = J.T @ J + np.diag(hold ** 2), J.T @ (r * w).ravel() + hold ** 2 * v
        cost = lambda u, res: (np.log1p((res / 2.5) ** 2) * 6.25 * weight[:, None]).sum() + ((hold * u) ** 2).sum()
        new = v - np.linalg.solve(A + lam * np.diag(np.diag(A)), y)
        if cost(new, left(new)) < cost(v, r):
            done = np.abs(new - v).max() < 1e-4
            v, lam = new, lam / 4
            if done:
                break
        else:
            lam *= 8
            if lam > 1e6:
                break
    return unpack(v)


def grouped(ca, cb, turn, weight, ncam):
    """Which cameras hang together, and the turns between them along the strongest ties."""
    pair = {}
    for k in range(len(ca)):
        key, d = ((ca[k], cb[k]), turn[k]) if ca[k] < cb[k] else ((cb[k], ca[k]), -turn[k])
        pair.setdefault(key, []).append((d, weight[k]))
    best = []
    for (i, j), ds in pair.items():
        v, wt = np.array(ds).T
        x = v[int(np.argmin([(np.minimum(np.abs(wrap(v - x)), .6) * wt).sum() for x in v]))]
        close = np.abs(wrap(v - x)) < .4
        strength = wt[close].sum() - .5 * wt[~close].sum()
        if strength > .3:
            best.append((strength, int(i), int(j), float(np.angle((wt[close] * np.exp(1j * v[close])).sum()))))
    group, links = np.arange(ncam), {c: [] for c in range(ncam)}
    for _, i, j, d in sorted(best, reverse=True):
        if group[i] != group[j]:
            group[group == group[j]] = group[i]
            links[i].append((j, d))
            links[j].append((i, -d))
    return group, links
