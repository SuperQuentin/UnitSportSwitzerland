#!/usr/bin/env python3
"""The Grosser Aletschgletscher's ice as it may have stood in 1957, on a copy of a built region (#2639).

    tools/oldphoto/ice.py REGION OUT [--grid 50] [--preview MAP.png]

REGION is an LV95 build (terrain_chunks) holding the whole glacier; OUT gets every file of it as a hard link, and new
.terr, .terrc and .cover files where the ice is higher or wider. For one picture (tools/oldphoto.sh), never shipped.

It is an ESTIMATE, not a survey. What is measured, and only these figures, comes from GLAMOS:
  volume change 1957-09-01 to 2023-08-23: -4.53 km3 (mean -52.0 m)   GLAMOS (2025), doi:10.18750/volumechange.2025.r2025
  length change over the same years: -2.13 km                       GLAMOS (2025), doi:10.18750/lengthchange.2025.r2025
What is modelled: how the loss is spread. All of it below FIRN (the accumulation area hardly changed), growing towards the
tongue (EXPONENT); its size is solved so that the volume is GLAMOS's. The higher surface is carried over the ground beside it,
falling by SIDE, and down the valley below today's end, falling by a slope solved so that the tongue ends GLAMOS's length
further down.
No data of GLAMOS is in the repo: the figures are cited above, as its terms of use ask.
"""
import argparse
import glob
import os
import re
import struct
import zlib

import numpy as np

VOLUME_M3 = 4.53e9
LENGTH_M = 2130.0
FIRN = 3200.0        # m: no change above (Kropacek et al. 2012: no clear trend in the accumulation area)
EXPONENT = 0.9
SIDE_SLOPE = 0.30     # the old surface across the valley's sides
TAPER = 110.0        # m of height over which the medial moraine comes to its point
CRUMB = 60           # 10 m cells: smaller pieces of rock on the ice are the edge's crumbs
TRUNK = (2649000, 1145500)   # a point on the trunk: what hangs together with it below FIRN is this glacier
GLACIER = 11         # CoverClass.Glacier
SIDE = 1001


def scale(version):
    lo, hi = (0.0, 4700.0) if version == 2 else (-50.0, 4900.0)
    return lo, (hi - lo) / 65535


def read_terr(path):
    b = open(path, "rb").read()
    lo, k = scale(struct.unpack("<H", b[4:6])[0])
    n = (SIDE - 1) // max(1, struct.unpack("<H", b[18:20])[0]) + 1
    return bytearray(b[:32]), np.frombuffer(b, np.uint16, n * n, 32).reshape(n, n).astype(np.float64) * k + lo


def write_terr(path, head, h):
    lo, k = scale(struct.unpack("<H", head[4:6])[0])
    q = np.clip(np.rint((h - lo) / k), 0, 65535).astype("<u2")
    head[20:28] = struct.pack("<ff", h.min(), h.max())
    replace(path, bytes(head) + q.tobytes())


def read_cover(path):
    b = open(path, "rb").read()
    return b[:20], np.frombuffer(zlib.decompress(b[20:], -15), np.uint8).reshape(SIDE, SIDE)


def replace(path, data):
    """A new file in the link's place: writing through a hard link would change REGION."""
    if os.path.exists(path):
        os.remove(path)
    with open(path, "wb") as f:
        f.write(data)


NEAR = [(0, 1, 1.0), (1, 0, 1.0), (0, -1, 1.0), (-1, 0, 1.0), (1, 1, 1.41421), (1, -1, 1.41421), (-1, 1, 1.41421), (-1, -1, 1.41421)]


def shifted(a, dr, dc, fill):
    out = np.full_like(a, fill)
    r0, r1, c0, c1 = max(dr, 0), a.shape[0] + min(dr, 0), max(dc, 0), a.shape[1] + min(dc, 0)
    out[r0:r1, c0:c1] = a[r0 - dr:r1 - dr, c0 - dc:c1 - dc]
    return out


def grown(seed, within):
    m = seed & within
    while True:
        n = m.copy()
        for dr, dc, _ in NEAR:
            n |= shifted(m, dr, dc, False)
        n &= within
        if n.sum() == m.sum():
            return m
        m = n


def closed(m, times):
    """Its narrow gaps filled: the medial moraines lie on the ice, and rise with it."""
    for value in (True, False):
        for _ in range(times):
            n = m == value
            for dr, dc, _d in NEAR:
                n |= shifted(m == value, dr, dc, False)
            m = n == value
    return m


def moraines(rock, z):
    """
    The bare rock on the ice, as the older ice shows it (10 m cells). Crumbs along today's edge are gone. The medial moraine,
    the largest piece, is drawn out to a point: today it runs into the bank's rubble, where the older ice covers everything at
    once and would cut it off square. Its sides give way over the last TAPER metres of height.
    """
    left, pieces = set(zip(*(v.tolist() for v in np.nonzero(rock)))), []
    while left:
        piece = [left.pop()]
        for r, c in piece:
            for dr, dc, _ in NEAR:
                q = (r + dr, c + dc)
                if q in left:
                    left.remove(q)
                    piece.append(q)
        pieces.append(piece)
    kept = np.zeros(rock.shape, bool)
    for piece in pieces:
        if len(piece) >= CRUMB:
            kept[tuple(np.array(piece).T)] = True
    if not kept.any():
        return kept
    stripe = np.zeros(rock.shape, bool)
    stripe[tuple(np.array(max(pieces, key=len)).T)] = True
    end = z[stripe].min()
    depth, m = np.zeros(z.shape, int), stripe
    while m.any():
        depth += m
        n = m
        for dr, dc, _ in NEAR[:4]:
            n = n & shifted(m, dr, dc, False)
        m = n
    near = stripe & (z < end + TAPER)
    need = np.clip(1 - (z - end) / TAPER, 0, 1) * (depth[near].max() + 1)
    print(f"[ice] the medial moraine ends at {end:.0f} m, narrowing over its last {near.sum() / 100:.0f} ha; {sum(len(q) < CRUMB for q in pieces)} crumbs gone")
    return kept & ~(near & (depth < need))


def spread(z, surface, slope, cell):
    """The surface carried over the ground beside it, falling by the slope there, as long as it stays above the ground."""
    ice = np.isfinite(surface)
    s = surface.copy()
    for _ in range(int(4000 / cell)):
        best = s
        for dr, dc, d in NEAR:
            best = np.maximum(best, shifted(s, dr, dc, -np.inf) - slope * d * cell)
        best = np.where(ice, surface, np.where(best > z + 1.0, best, -np.inf))
        if np.array_equal(best, s):
            break
        s = best
    return s


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("region")
    ap.add_argument("out")
    ap.add_argument("--grid", type=int, default=50, help="m: the model's grid (a divisor of 1000)")
    ap.add_argument("--preview", help="a map of the rise, PNG")
    a = ap.parse_args()
    if os.path.realpath(a.region) == os.path.realpath(a.out):
        raise SystemExit("OUT must be another folder: REGION is never changed")
    cell, per = a.grid, 1000 // a.grid

    tiles = {tuple(map(int, re.findall(r"\d+", os.path.basename(p)))): p for p in glob.glob(os.path.join(a.region, "chunk_*.terr"))}
    e0, e1 = min(t[0] for t in tiles), max(t[0] for t in tiles) + 1
    n0, n1 = min(t[1] for t in tiles), max(t[1] for t in tiles) + 1
    z = np.full(((n1 - n0) * per, (e1 - e0) * per), np.inf)
    ice = np.zeros(z.shape, bool)
    for (e, n), p in tiles.items():
        w = np.s_[(n1 - 1 - n) * per:(n1 - n) * per, (e - e0) * per:(e - e0 + 1) * per]
        z[w] = read_terr(p)[1][:-1:cell, :-1:cell]
        ice[w] = read_cover(os.path.join(a.region, f"cover_{e}_{n}.cover"))[1][:-1:cell, :-1:cell] == GLACIER
    seed = np.zeros(z.shape, bool)
    seed[int((n1 * 1000 - TRUNK[1]) / cell), int((TRUNK[0] - e0 * 1000) / cell)] = True
    trunk = grown(seed, ice & (z < FIRN))
    if not trunk.any():
        raise SystemExit("the trunk point is not on ice: is the glacier in this region?")
    trunk = closed(trunk, round(60 / cell)) & (z < FIRN) | trunk
    foot = z[trunk].min()
    row, col = np.unravel_index(np.where(trunk, z, np.inf).argmin(), z.shape)

    def build(top, down):
        rise = top * np.clip((FIRN - z) / (FIRN - foot), 0, 1) ** EXPONENT
        # what hardly rises is not carried anywhere (the steep upper ice would hang over its rocks)
        own = np.where(trunk & (rise > 5), z + rise, -np.inf)
        return spread(z, own, np.where(z < foot, down, SIDE_SLOPE), cell)

    def volume(s):
        return np.where(np.isfinite(s), s - z, 0).clip(0).sum() * cell * cell

    def reach(s):
        """How far below today's end the ice goes, straight (the valley is)."""
        r, c = np.nonzero(np.isfinite(s) & (z < foot))
        return np.hypot(r - row, c - col).max() * cell if r.size else 0.0

    def solve(low, high, step, enough):
        while high - low > step:
            mid = (low + high) / 2
            low, high = (low, mid) if enough(mid) else (mid, high)
        return high

    down = 0.15
    for _ in range(3):   # the two hardly touch each other
        top = solve(20.0, 700.0, 1, lambda t: volume(build(t, down)) >= VOLUME_M3)
        down = solve(0.02, 0.8, 0.005, lambda d: reach(build(top, d)) <= LENGTH_M)
    s = build(top, down)
    rise = np.where(np.isfinite(s), s - z, 0).clip(0)
    print(f"[ice] today's end at {foot:.0f} m; the 1957 surface {top:.0f} m higher there, none above {FIRN:.0f} m; falling {down:.2f} down the valley")
    print(f"[ice] {volume(s) / 1e9:.2f} km3 more, ending {reach(s):.0f} m further down, {(rise > 0).sum() * cell * cell / 1e6:.1f} km2 higher")
    for lo_z in range(int(foot // 200 * 200), int(FIRN), 200):
        m = trunk & (z >= lo_z) & (z < lo_z + 200)
        if m.any():
            print(f"[ice]   {lo_z}-{lo_z + 200} m today: +{rise[m].mean():.0f} m")

    os.makedirs(a.out, exist_ok=True)
    for p in glob.glob(os.path.join(a.region, "*")):
        q = os.path.join(a.out, os.path.basename(p))
        if os.path.isfile(p):
            if os.path.exists(q):
                os.remove(q)
            os.link(p, q)
    # the rise, smooth between the model's points; the ground under new ice is covered whole (its surface, not a rise)
    pad = np.pad(np.where(np.isfinite(s), s, z), ((0, 1), (0, 1)), mode="edge")
    padz = np.pad(z, ((0, 1), (0, 1)), mode="edge")
    padice = np.pad(trunk, ((0, 1), (0, 1)), mode="edge")
    t = np.arange(SIDE) / cell
    i = np.minimum(t.astype(int), per - 1)
    f = t - i

    def fine(g):
        rows = g[i] * (1 - f)[:, None] + g[i + 1] * f[:, None]
        return rows[:, i] * (1 - f) + rows[:, i + 1] * f

    # the bare rock on today's ice, 10 m cells
    p10 = 100
    rock, z10 = np.zeros(((n1 - n0) * p10, (e1 - e0) * p10), bool), np.full(((n1 - n0) * p10, (e1 - e0) * p10), np.inf)
    where = {}
    for (e, n), p in tiles.items():
        w = np.s_[(n1 - 1 - n) * per:(n1 - n) * per, (e - e0) * per:(e - e0 + 1) * per]
        if not trunk[w].any():
            continue
        t10 = where[e, n] = np.s_[(n1 - 1 - n) * p10:(n1 - n) * p10, (e - e0) * p10:(e - e0 + 1) * p10]
        on = fine(padice[w[0].start:w[0].stop + 1, w[1].start:w[1].stop + 1].astype(float))[5:-1:10, 5:-1:10] > 0.5
        rock[t10] = on & (read_cover(os.path.join(a.region, f"cover_{e}_{n}.cover"))[1][5:-1:10, 5:-1:10] != GLACIER)
        z10[t10] = read_terr(p)[1][5:-1:10, 5:-1:10]
    gone = rock & ~moraines(rock, z10)

    changed = 0
    for (e, n), p in tiles.items():
        w = np.s_[(n1 - 1 - n) * per:(n1 - n) * per + 1, (e - e0) * per:(e - e0 + 1) * per + 1]
        if not (pad[w] > padz[w]).any():
            continue
        head, h = read_terr(p)
        surface = fine(np.where(np.isfinite(pad[w]), pad[w], 0))
        smooth = fine(np.where(np.isfinite(padz[w]), padz[w], 0))
        on = fine(padice[w].astype(float))
        # on today's ice its own small shapes stay (crevasses, moraines); beside it the old surface is smooth
        old = np.where(on > 0.5, h + (surface - smooth), np.where(surface > smooth + 0.5, surface, h))
        old = np.maximum(old, h)
        write_terr(os.path.join(a.out, f"chunk_{e}_{n}.terr"), head, old)
        coarse = os.path.join(a.region, f"chunk_{e}_{n}.terrc")
        if os.path.exists(coarse):
            chead, ch = read_terr(coarse)
            write_terr(os.path.join(a.out, f"chunk_{e}_{n}.terrc"), chead, old[::(SIDE - 1) // (ch.shape[0] - 1), ::(SIDE - 1) // (ch.shape[0] - 1)])
        chead, cover = read_cover(os.path.join(a.region, f"cover_{e}_{n}.cover"))
        cover = np.where((old > h + 1) & (on <= 0.5), GLACIER, cover).astype(np.uint8)
        if (e, n) in where:
            iced = np.repeat(np.repeat(gone[where[e, n]], 10, 0), 10, 1)
            cover[:-1, :-1][iced] = GLACIER
        z1 = zlib.compressobj(6, zlib.DEFLATED, -15)
        replace(os.path.join(a.out, f"cover_{e}_{n}.cover"), chead + z1.compress(cover.tobytes()) + z1.flush())
        changed += 1
    print(f"[ice] {changed} tiles changed of {len(tiles)} -> {a.out}")
    if a.preview:
        from PIL import Image
        im = np.stack([np.where(np.isfinite(z), z, 0) / 4200 * 200] * 3, -1)
        im[ice] = (150, 190, 220)
        im[..., 0] = np.where(rise > 0, np.minimum(80 + rise, 255), im[..., 0])
        Image.fromarray(im.astype(np.uint8)).save(a.preview)


if __name__ == "__main__":
    main()
