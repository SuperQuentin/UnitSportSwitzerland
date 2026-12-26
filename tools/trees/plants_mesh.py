"""The meshes of plants.py (#2885): the vine row's modules in three levels, and the hedge's pieces. See plants.py for the frame."""
import math
import numpy as np
from trees import glb

S = 2048.0
LENGTH = 6.0            # VineyardPlan.ModuleM; six vines (ModulePlants)
SHOOT = [(i * 512, 0, i * 512 + 512, 704) for i in range(4)]
ROW = (704, 1344); HEDGE = (1344, 1856); LAST = (1856, 2048)
SPRIG = [(i * 192, 1856, i * 192 + 192, 2048) for i in range(6)]
VINEWOOD, POST = (1152, 1856, 1408, 2048), (1408, 1856, 1664, 2048)
UP = np.array([0., 1, 0])


def norm(v): v = np.asarray(v, float); return v / max(np.linalg.norm(v), 1e-9)


class Part:
    def __init__(self, seed): self.p, self.n, self.t, self.o, self.i = [], [], [], [], []; self.rng = np.random.default_rng(seed)
    def add(self, p, n, t, o, tris):
        b = len(self.p)
        self.p += [np.asarray(q, float) for q in p]; self.n += [norm(q) for q in n]; self.t += t; self.o += o
        self.i += [a + b for f in tris for a in f]
    def quad(self, p, n, t, o): self.add(p, n, t, o, ((0, 1, 2), (0, 2, 3)))
    def write(self, path, name, x_scale):
        p = np.array(self.p, np.float32); p[:, 0] /= x_scale
        prim = ("plant", p, np.array(self.n, np.float32), np.array(self.t, np.float32), np.array(self.o, np.float32), np.array(self.i, np.uint32))
        open(f"{path}/{name}.glb", "wb").write(glb(name, [prim]))
        print(f"{name}: {len(self.i) // 3} triangles, {len(p)} vertices, y {p[:, 1].min():.2f} to {p[:, 1].max():.2f}, z {p[:, 2].min():.2f} to {p[:, 2].max():.2f}")


def bent(p, own, share):
    """a leaf's normal in a row: away from the row's middle and up, a little its card's own"""
    out = norm((0, (p[1] - .62) * 1.25, p[2] * 2.6))
    return norm(out * (1 - share) + norm(own) * share)


def open_sky(y, z=0.3): return float(np.clip(.20 + .80 * ((y - .35) / 1.0) ** 1.2 if y > .35 else .20, 0, 1) * (.72 + .28 * min(abs(z) / .25, 1) if y < 1.2 else 1))


def card(part, foot, along, up, w, h, cell, share=.30, inset=6, flip=False):
    """a card standing on its foot's middle: `along` its width, `up` its height"""
    foot, along, up = np.asarray(foot, float), norm(along), norm(up); own = np.cross(along, up)
    if own[2] * foot[2] < 0: own = -own
    x0, y0, x1, y1 = cell; x0 += inset; x1 -= inset; y0 += inset; y1 -= 2
    if flip: x0, x1 = x1, x0
    P = [foot - along * w / 2, foot + along * w / 2, foot + along * w / 2 + up * h, foot - along * w / 2 + up * h]
    k = float(part.rng.random())
    part.quad(P, [bent(q, own, share) for q in P], [(x0 / S, y1 / S), (x1 / S, y1 / S), (x1 / S, y0 / S), (x0 / S, y0 / S)],
              [(open_sky(q[1], q[2]), k) for q in P])


def strip(part, line, u0, repeats, band, k, dim=1.0, inset=4):
    """a strip along the row; line: [(x, y, z, v)...] pairs bottom, top per station; v 0 at the band's foot, 1 at its top"""
    y0, y1 = band[0] + inset, band[1] - inset; P, N, T, O, F = [], [], [], [], []
    for x, (yb, zb, vb), (yt, zt, vt) in line:
        own = np.cross((1, 0, 0), (0, yt - yb, zt - zb))
        if own[2] * (zb + zt) < 0: own = -own
        for y, z, v in ((yb, zb, vb), (yt, zt, vt)):
            q = np.array([x, y, z]); P.append(q); N.append(bent(q, own, .25)); T.append((u0 + x / LENGTH * repeats, (y1 - (y1 - y0) * v) / S))
            O.append((open_sky(y, z) * dim, k))
    for i in range(len(line) - 1): a = i * 2; F += [(a, a + 2, a + 3), (a, a + 3, a + 1)]
    part.add(P, N, T, O, F)


def pole(part, foot, top, r0, r1, sides, cell, sky=(.35, .8), turn=0.0):
    foot, top = np.asarray(foot, float), np.asarray(top, float); d = norm(top - foot)
    a = norm(np.cross(d, (1, 0, 0))); b = np.cross(d, a); P, N, T, O, F = [], [], [], [], []
    x0, y0, x1, y1 = cell; k = 2.0 + float(part.rng.random()) * .9
    for i in range(sides + 1):
        w = turn + 2 * math.pi * i / sides; q = a * math.cos(w) + b * math.sin(w); u = (x0 + 4 + (x1 - x0 - 8) * i / sides) / S
        P += [foot + q * r0, top + q * r1]; N += [q, q]; T += [(u, (y1 - 4) / S), (u, (y0 + 4) / S)]; O += [(sky[0], k), (sky[1], k)]
    for i in range(sides): j = i * 2; F += [(j, j + 2, j + 3), (j, j + 3, j + 1)]
    part.add(P, N, T, O, F)


def profile(r, x, side, big=1.0):
    """the row's side at x: (y, z, v) of its foot, its fullest and its shoulder; repeats with the module"""
    a = 2 * math.pi * x / LENGTH
    girth = big * (1 + .13 * math.sin(3 * a + side) + .08 * math.sin(5 * a + 2 * side)); tall = 1 + .045 * math.sin(2 * a + 1) + .03 * math.sin(7 * a)
    return (.40, side * .13 * girth, 0), (.84, side * .27 * girth, .46), (1.40 * tall, side * .07, 1)


def closed(part, line, k, inset=4):
    """both ends of a row, which else is seen to be hollow; line: (y, half its width, v) from the foot up"""
    y0, y1 = ROW[0] + inset, ROW[1] - inset
    for x, face, u in ((.03, -1, .22), (LENGTH - .03, 1, .71)):
        for (ya, za, va), (yb, zb, vb) in zip(line, line[1:]):
            q = [(x, ya, -za), (x, ya, za), (x, yb, zb), (x, yb, -zb)]
            part.quad(q, [(face, .3, p[2] * 2) for p in q], [(u + p[2] / 3.2, (y1 - (y1 - y0) * v) / S) for p, v in zip(q, (va, va, vb, vb))],
                      [(open_sky(p[1], .2), k) for p in q])


def vine(level, seed):
    m = Part(seed); r = m.rng
    stations = {0: 6, 1: 3, 2: 1}[level]; xs = [LENGTH * i / stations for i in range(stations + 1)]
    for side in (-1, 1):
        rows = [profile(r, x, side, (.80, .95, 1.05)[level]) for x in xs]; k = .35 + .3 * (side > 0)
        if level < 2:
            strip(m, [(x, a, b) for x, (a, b, c) in zip(xs, rows)], .13 * side, 2, ROW, k, .8 if level == 0 else 1)
            strip(m, [(x, b, c) for x, (a, b, c) in zip(xs, rows)], .13 * side, 2, ROW, k, .8 if level == 0 else 1)
        else:
            strip(m, [(x, (.36, side * .24, 0), (1.46, side * .06, 1)) for x in xs], .13 * side, 2, ROW, k)
    closed(m, [(.36, .22, 0), (1.44, .07, 1)] if level == 2 else [(y, abs(z), v) for y, z, v in profile(r, 0, 1, (.80, .95)[level])], .5)
    if level == 2:   # what the two sides leave open from above, and seen along the row
        strip(m, [(x, (1.02, -.20, .30), (1.10, .20, .85)) for x in xs], .4, 2, ROW, .6)
        return m
    count = {0: (11, 12, 12), 1: (5, 5, 5)}[level]; grow = {0: 1.0, 1: 1.45}[level]
    # the sides: shoots hanging a little out of the wires
    for side in (-1, 1):
        for i in range(count[0]):
            x = LENGTH * (i + .5 + r.uniform(-.25, .25)) / count[0]; yaw = r.uniform(-.40, .40); out = r.uniform(.10, .38)
            w = min(r.uniform(.66, .84) * grow, 1.05); h = r.uniform(.84, 1.02)
            x = min(max(x, w * .42), LENGTH - w * .42)
            card(m, (x, r.uniform(.34, .50), side * r.uniform(.13, .20)), (math.cos(yaw), 0, math.sin(yaw)), (r.uniform(-.15, .15), 1, side * out), w, h,
                 SHOOT[r.integers(0, 4)], .30, flip=r.random() < .5)
    # over the top: they fall to both sides, which closes the row from above
    for i in range(count[1]):
        side = 1 if i % 2 else -1; x = LENGTH * (i + .5 + r.uniform(-.3, .3)) / count[1]; x = min(max(x, .35), LENGTH - .35)
        fall = r.uniform(.9, 1.7); yaw = r.uniform(-.5, .5)
        card(m, (x, r.uniform(1.08, 1.22), -side * r.uniform(.05, .16)), (math.cos(yaw), 0, math.sin(yaw)), (r.uniform(-.3, .3), 1, side * fall),
             r.uniform(.60, .80) * min(grow, 1.25), r.uniform(.50, .70), SHOOT[r.integers(0, 4)], .25, flip=r.random() < .5)
    # and the season's shoots past the top wire
    for i in range(count[2]):
        x = LENGTH * (i + .5 + r.uniform(-.35, .35)) / count[2]; yaw = r.uniform(-1.2, 1.2); x = min(max(x, .25), LENGTH - .25)
        card(m, (x, r.uniform(.92, 1.06), r.uniform(-.06, .06)), (math.cos(yaw), 0, math.sin(yaw)), (r.uniform(-.25, .25), 1, r.uniform(-.25, .25)),
             r.uniform(.42, .60) * min(grow, 1.3), r.uniform(.50, .74), SHOOT[r.integers(0, 4)], .30, flip=r.random() < .5)
    for i in range(6):   # the vines' trunks
        x = LENGTH * (i + .5) / 6 + r.uniform(-.06, .06); lean = r.uniform(-.10, .10); dz = r.uniform(-.04, .04)
        if level == 0:
            mid = (x + lean * .4 + r.uniform(-.03, .03), .22, dz + r.uniform(-.02, .02))
            pole(m, (x, -.15, dz), mid, .030, .024, 3, VINEWOOD, (.35, .3), r.uniform(0, 2)); pole(m, mid, (x + lean, .62, 0), .024, .017, 3, VINEWOOD, (.3, .2), r.uniform(0, 2))
        else: plank(m, (x, -.12, dz), (x + lean, .55, 0), .028, VINEWOOD, r.uniform(0, 3))
    for x in (.04, LENGTH / 2):   # a post every three metres
        if level == 0: pole(m, (x, -.2, 0), (x + .015, 1.60, .01), .030, .028, 4, POST, (.4, 1), .8)
        else: plank(m, (x, -.12, 0), (x, 1.58, 0), .030, POST, .5)
    if level == 0:   # the wires
        for y, z in ((.58, 0), (.98, .035), (.98, -.035), (1.38, 0)):
            q = [(0, y, z), (LENGTH, y, z), (LENGTH, y + .005, z), (0, y + .005, z)]; u = (POST[0] + 128) / S
            m.quad(q, [(0, .6, .8)] * 4, [(u, (POST[1] + 90) / S)] * 4, [(.8, 2.95)] * 4)
    return m


def plank(part, foot, top, half, cell, yaw):
    """a post from some way off: one upright quad, lit as a round one"""
    foot, top = np.asarray(foot, float), np.asarray(top, float); a = np.array([math.cos(yaw), 0, math.sin(yaw)]) * half
    x0, y0, x1, y1 = cell; k = 2.3; b = norm(np.cross(a, UP))
    part.quad([foot - a, foot + a, top + a, top - a], [b - a / half * .7, b + a / half * .7] + [b + a / half * .7, b - a / half * .7],
              [((x0 + 8) / S, (y1 - 4) / S), ((x1 - 8) / S, (y1 - 4) / S), ((x1 - 8) / S, (y0 + 4) / S), ((x0 + 8) / S, (y0 + 4) / S)], [(.4, k), (.4, k), (.8, k), (.8, k)])


# --- the hedge: x in metres 0..1.2 (stretched to its length), y 0..1 of its height with the foot at -.25, z in metres ----------------

PIECE = 1.2


def hedge_piece():
    m = Part(41); r = m.rng; hb = (HEDGE[0] + 8, HEDGE[1] - 8); n = 3; xs = [PIECE * i / (n - 1) for i in range(n)]
    def band(a, b, va, vb, shift, sky):
        P, N, T, O, F = [], [], [], [], []
        for x in xs:
            for (y, z, nn), v, s in ((a, va, sky[0]), (b, vb, sky[1])):
                bulge = .018 * math.sin(2 * math.pi * x / PIECE + 3 * y + z * 9)
                P.append((x, y + (bulge if abs(z) < .2 else 0), z + (math.copysign(bulge, z) if abs(z) > .2 else 0))); N.append(nn)
                T.append((x / (2 * PIECE) + shift, (hb[1] - (hb[1] - hb[0]) * v) / S)); O.append((s, .5))
        for i in range(n - 1): j = i * 2; F += [(j, j + 2, j + 3), (j, j + 3, j + 1)]
        m.add(P, N, T, O, F)
    for s in (-1, 1):
        low, mid, high, edge = (-.25, s * .33, (0, -.1, s)), (.46, s * .35, (0, .08, s)), (.94, s * .345, (0, .45, s)), (1.0, s * .27, (0, 1.2, s * .7))
        band(low, mid, 0, 1, .11 * s, (.25, .75)); band(mid, high, .02, .90, .43 * s, (.75, .95)); band(high, edge, .3, .52, .3 * s, (.95, 1))
    band((1.0, -.27, (0, 1, -.35)), (1.0, .27, (0, 1, .35)), .05, .95, .45, (1, 1))
    def sprig(p, along, up, size):
        k = r.random(); al, u = norm(along), norm(up); x0, y0, x1, y1 = SPRIG[r.integers(0, 6)]; w = size / 2
        P = [np.asarray(p) - al * w - u * size * .3, np.asarray(p) + al * w - u * size * .3, np.asarray(p) + al * w + u * size * .7, np.asarray(p) - al * w + u * size * .7]
        nn = (0, .9 if p[1] > .9 else .15, p[2] * 3)
        m.quad(P, [nn] * 4, [((x0 + 3) / S, (y1 - 2) / S), ((x1 - 3) / S, (y1 - 2) / S), ((x1 - 3) / S, (y0 + 3) / S), ((x0 + 3) / S, (y0 + 3) / S)],
               [(min(1, .45 + .6 * p[1]), k)] * 4)
    for i in range(16):   # what the shears missed: along both shoulders, on top, and out of the sides
        x = PIECE * (i + .5) / 16; s = 1 if i % 2 else -1
        if i % 4 < 2: sprig((x, .97, s * r.uniform(.24, .33)), (1, 0, r.uniform(-.6, .6)), (r.uniform(-.4, .4), 1, s * r.uniform(.3, 1.0)), r.uniform(.15, .22))
        elif i % 4 == 2: sprig((x, 1.0, r.uniform(-.2, .2)), (1, 0, r.uniform(-1, 1)), (r.uniform(-.4, .4), 1, r.uniform(-.4, .4)), r.uniform(.13, .19))
        else: sprig((x, r.uniform(.2, .85), s * .345), (1, 0, 0), (r.uniform(-.5, .5), 1, s * r.uniform(.5, .9)), r.uniform(.16, .22))
    return m


def hedge_end():
    """closes a hedge at its -X end: its own profile, facing -X"""
    m = Part(43); hb = (HEDGE[0] + 8, HEDGE[1] - 8)
    ring = [(-.25, .35), (.46, .37), (.94, .365), (1.0, .28)]   # as wide as the sides bulge: no slit at the corner
    for (ya, za), (yb, zb), va, vb, sky in ((ring[0], ring[1], 0, 1, (.25, .75)), (ring[1], ring[2], .02, .90, (.75, .95)), (ring[2], ring[3], .3, .45, (.95, 1))):
        P = [(0, ya, -za), (0, ya, za), (0, yb, zb), (0, yb, -zb)]
        v = lambda k: (hb[1] - (hb[1] - hb[0]) * k) / S
        m.quad(P, [(-1, .1, -.3), (-1, .1, .3), (-1, .3, .3), (-1, .3, -.3)], [(.2 - za / 2.4, v(va)), (.2 + za / 2.4, v(va)), (.2 + zb / 2.4, v(vb)), (.2 - zb / 2.4, v(vb))],
               [(sky[0], .5), (sky[0], .5), (sky[1], .5), (sky[1], .5)])
    return m


def write(path):
    for level, (name, seed) in enumerate((("vine_near", 11), ("vine_mid", 12), ("vine_far", 13))): vine(level, seed).write(path, name, LENGTH)
    hedge_piece().write(path, "hedge", 1.0); hedge_end().write(path, "hedge_end", 1.0)
