"""Grows the realistic styles' trees and writes them as .glb into assets/realistic/trees (#2734).

    python trees.py [name ...]

Each species has two shapes. A tree is built at height 1 with its real proportions, then its x and z are divided by the
girth Terrain/ChunkNode.Pack scales that kind by (GIRTH), so that the instance's own transform gives the proportions back.
Two primitives, "bark" and "leaves"; the materials are the game's (Styles/StyleKit.TreeSurface).

Conifers: a trunk with whorls of boughs, each a sagging roof-shaped strip carrying a whole spray (cards.py, cell 0) and,
under it, a curtain of hanging twigs (cell 1). Broadleaves: boughs grown toward points scattered in the crown's outline
(space colonisation), leaf sprays at their ends.

What the shader needs beside position and texture coordinates:
  normal  bent to the crown: outward from its bough and from the crown, and toward where the sky is open
  uv2.x   how much of the sky the spot sees past the rest of the crown (1 all of it), traced here
  uv2.y   a number of its spray's own, 0..1: one spray is a little darker than the next
"""
import json, math, os, struct, sys
import numpy as np

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "assets", "realistic", "trees")
UP = np.array([0., 1., 0.])


def norm(v): return v / max(np.linalg.norm(v), 1e-9)


class Part:
    def __init__(self): self.p, self.n, self.t, self.i, self.k, self.cards = [], [], [], [], [], 0
    def add(self, p, n, t, tris):
        b = len(self.p); self.p += list(p); self.n += list(n); self.t += list(t)
        self.i += [[a + b, c + b, d + b] for a, c, d in tris]
        self.k += [self.cards] * len(p); self.cards += 1


def tube(part, pts, radii, sides, vlen, u_turns=1.0):
    """a limb along pts; the bark's v runs along it, vlen of the tree's height a repeat"""
    pts = np.asarray(pts, float); rows = len(pts); P, N, T, F = [], [], [], []
    d0 = norm(pts[1] - pts[0]); side = norm(np.cross(d0, UP if abs(d0[1]) < .9 else np.array([1., 0, 0]))); v = 0.0
    for r in range(rows):
        d = norm(pts[min(r + 1, rows - 1)] - pts[max(r - 1, 0)])
        side = norm(side - d * side.dot(d)); up = np.cross(d, side)
        if r: v += np.linalg.norm(pts[r] - pts[r - 1]) / vlen
        for s in range(sides + 1):
            a = 2 * math.pi * s / sides; q = side * math.cos(a) + up * math.sin(a)
            P.append(pts[r] + q * radii[r]); N.append(q); T.append((u_turns * s / sides, -v))
    for r in range(rows - 1):
        for s in range(sides):
            a = r * (sides + 1) + s; b = a + sides + 1
            F += [(a, b, a + 1), (a + 1, b, b + 1)]
    part.add(P, N, T, F)


# --- conifers --------------------------------------------------------------------------------------------------------

def conifer(rng, spec):
    bark, leaf = Part(), Part()
    lean = np.array([rng.normal(0, .006), 0, rng.normal(0, .006)]) * spec.get("lean", 1)
    axis = lambda y: lean * math.sin(y * math.pi) + UP * y
    ys = [0, .012, .05, .2, .4, .6, .8, .97]; R0 = spec["trunk"]
    tube(bark, [axis(y) for y in ys], [R0 * (1.55 if y == 0 else 1.18 if y == .012 else (1 - y) ** .9 + .03) for y in ys], 7, .055, 2)
    y0, n = spec["from"], spec["boughs"]; turn = 0.0
    for i in range(n):
        f = (i + rng.uniform(-.3, .3)) / n; f = min(max(f, 0), .985)
        # boughs stand in whorls of five or six, a year apart
        w = spec["whorls"]; fw = (math.floor(f * w) + .5 * (f * w % 1)) / w
        y = y0 + (1 - y0) * fw * .985
        turn += 2.399963 + rng.normal(0, .25)
        L = spec["reach"](fw) * rng.uniform(*spec["vary"])
        if L < .008: L = .008
        out = np.array([math.sin(turn), 0, math.cos(turn)]); across = np.array([out[2], 0, -out[0]])
        lift, sag, tip = spec["lift"](fw), spec["sag"](fw), spec["tip"]
        if fw < .2 and rng.random() < spec["bare"] * (1 - fw / .2): continue
        # the card shows its outer `q`: a short young bough has fewer twigs, not smaller ones
        q = min(1, max(.30, (L / spec["full"]) ** .7)); scale = L / q
        rows = 4 if L > .035 else 3
        foot = axis(y); spine, ang = [foot], lift
        for r in range(1, rows):
            s = r / (rows - 1); ang = lift - sag * math.sin(min(s, .75) / .75 * math.pi / 2) + tip * max(0, s - .55)
            spine.append(spine[-1] + (out * math.cos(ang) + UP * math.sin(ang)) * L / (rows - 1))
        half = .25 * scale * spec["wide"] ; fold = spec["fold"]
        P, N, T, F = [], [], [], []
        for r, c in enumerate(spine):
            s = r / (rows - 1); v = q * (1 - s)
            roll = across
            for k in (-1, 0, 1):
                p = c + roll * half * k * math.cos(fold) - UP * half * abs(k) * math.sin(fold)
                P.append(p); T.append((.25 + .25 * k, v))
                N.append(norm(out * (.55 + .5 * s) + UP * .55 + roll * k * .55))
        for r in range(rows - 1):
            for k in (0, 1):
                a = r * 3 + k; b = a + 3; F += [(a, a + 1, b), (a + 1, b + 1, b)]
        leaf.add(P, N, T, F)
        if rng.random() < spec["curtain"] and L > .018:
            # hangs (spruce, larch) or stands (arolla) along the bough; a slight sideways set so two never lie in one plane
            P, N, T, F = [], [], [], []; rs = [0, rows // 2, rows - 1] if rows > 3 else [0, 1, 2]
            swing = norm(-UP + across * rng.uniform(-.45, .45) + out * .12); drop = .5 * scale * spec["drop"]
            if spec["cross"]: swing = norm(UP + across * rng.uniform(-.3, .3))
            for r in rs:
                s = r / (rows - 1); v = q * (1 - s)
                for k in (0, 1):
                    if spec["cross"]: p = spine[r] + swing * half * 1.0 * (2 * k - 1); u = .5 + .5 * k
                    else: p = spine[r] + swing * drop * (k - .06); u = .5 + .5 * k
                    P.append(p); T.append((u, v))
                    N.append(norm(out * (.6 + .5 * s) + UP * (.25 if k else .5) + across * rng.uniform(-.3, .3)))
            for r in range(2): a = r * 2; F += [(a, a + 1, a + 2), (a + 1, a + 3, a + 2)]
            leaf.add(P, N, T, F)
    # the leader: two crossed cards at the very top
    for a in (rng.uniform(0, 3), rng.uniform(0, 3) + 1.6):
        s = np.array([math.sin(a), 0, math.cos(a)]); h = spec["leader"]; w = h * .20
        c0, c1 = axis(1 - h), UP * 1.0
        leaf.add([c0 - s * w, c0 + s * w, c1 - s * w * .15, c1 + s * w * .15], [norm(UP * .6 + s * k) for k in (-1, 1, -1, 1)],
                 [(.10, .30), (.40, .30), (.10, 0), (.40, 0)], [(0, 1, 2), (1, 3, 2)])
    return bark, leaf, (y0 + .35 * (1 - y0)), .55


def cone(R, power, belly=0.0):
    return lambda f: R * (1 - f) ** power * (1 - belly * max(0, .25 - f) / .25) + .016 * (1 - f) ** .5


# --- broadleaves -----------------------------------------------------------------------------------------------------

def broadleaf(rng, spec):
    """space colonisation: the crown's outline is filled with points, the boughs grow toward the nearest until they reach them"""
    inside = spec["outline"]; step = spec.get("step", .030)
    reach = spec.get("half", .55); some = lambda: np.array([rng.uniform(-reach, reach), rng.uniform(spec.get("low", .05), 1), rng.uniform(-reach, reach)])
    # the crown is made of the lobes its boughs carry, with air between them where the sky shows
    lobes = []; tries = 0
    while len(lobes) < spec["lobes"] and tries < 60000:
        p = some(); r = inside(p); tries += 1
        if .30 < r < .92 and all(np.linalg.norm(p - q) > spec["apart"] for q in lobes): lobes.append(p)
    lobes = np.array(lobes); pts = []
    while len(pts) < spec["points"]:
        p = some(); r = inside(p)
        if r < 1.04 and np.linalg.norm(lobes - p, axis=1).min() < spec["apart"] * rng.uniform(.45, .80) and rng.random() < .25 + .75 * r ** 2: pts.append(p)
    pts = np.array(pts)
    nodes = [np.zeros(3)]; parent = [-1]; stems = spec.get("stems", 1)
    lean = np.array([rng.normal(0, .02), 0, rng.normal(0, .02)])
    if stems == 1:
        while nodes[-1][1] < spec["fork"]:
            parent.append(len(nodes) - 1); nodes.append(nodes[-1] + norm(UP + lean + rng.normal(0, .05, 3)) * step)
    else:
        for s in range(stems):
            a = 2 * math.pi * (s + rng.uniform(-.2, .2)) / stems; prev = 0
            for k in range(4):
                parent.append(prev); nodes.append(nodes[prev] + norm(UP * spec.get("steep", 1.2) + np.array([math.sin(a), 0, math.cos(a)])) * step); prev = len(nodes) - 1
    reach, kill = spec.get("sight", .30), spec.get("kill", .055)
    near = np.zeros(len(pts), int); dist = np.full(len(pts), 9.); seen = 0
    for it in range(120):
        N = np.array(nodes); d = np.linalg.norm(pts[:, None] - N[None, seen:], axis=2); m = d.min(1); near = np.where(m < dist, d.argmin(1) + seen, near)
        dist = np.minimum(m, dist); seen = len(nodes)
        live = dist > kill; pts, near, dist = pts[live], near[live], dist[live]
        if len(pts) == 0: break
        pull = {}
        for p, k, l in zip(pts, near, dist):
            if l < reach or it < 6: pull[k] = pull.get(k, 0) + (p - nodes[k]) / l
        if not pull: break
        grew = 0; N = np.vstack([N, np.zeros((len(pull), 3))])
        for k, v in pull.items():
            g = norm(norm(v) + UP * spec["rise"] + rng.normal(0, .12, 3)); q = nodes[k] + g * step
            if np.linalg.norm(N[:len(nodes)] - q, axis=1).min() < step * .45: continue
            N[len(nodes)] = q; parent.append(k); nodes.append(q); grew += 1
        if not grew: break
    N = np.array(nodes); n = len(N); kids = [[] for _ in range(n)]
    for i in range(1, n): kids[parent[i]].append(i)
    load = np.zeros(n)
    for i in range(n - 1, -1, -1): load[i] = max(1, sum(load[k] for k in kids[i]))
    rad = spec["trunk"] * (load / load[0]) ** .46
    bark, leaf = Part(), Part()
    # chains: each follows its thickest child; main bough of every node for the lobed normals
    bough = np.zeros(n, int); start = [(0, -1)]; chains = []
    while start:
        i, frm = start.pop(); chain = [frm, i] if frm >= 0 else [i]
        while kids[i]:
            ks = sorted(kids[i], key=lambda k: -load[k]); start += [(k, i) for k in ks[1:]]; i = ks[0]; chain.append(i)
        chains.append(chain)
    for i in range(1, n):
        p = parent[i]; big = load[p] > load[0] * .22
        bough[i] = i if big else bough[p]
    for c in chains:
        R = rad[c[1] if len(c) > 1 else c[0]]
        if R < spec["thin"] or len(c) < 2: continue
        keep = [0] + [k for k in range(1, len(c) - 1) if k % 3 == 0 or (k == 1 and c[0] == 0)] + [len(c) - 1]
        rr = [min(R, rad[c[k]]) if k else (rad[c[0]] if c[0] == 0 else R) for k in keep]
        if c[0] == 0 and stems == 1: rr[0] *= 1.45
        tube(bark, [N[c[k]] for k in keep], rr, 7 if R > spec["trunk"] * .6 else 5 if R > .006 else 3, .06, 2 if R > .012 else 1)
    # leaf sprays: every thin node bears some, the ends most
    spots = [i for i in range(1, n) if load[i] <= spec["bear"] and N[i][1] > spec.get("clear", 0)]
    w = np.array([1.6 if not kids[i] else 1.0 for i in spots]); w /= w.sum(); size = spec["leaf"]
    mid = np.array([0, spec["middle"], 0])
    centres = {b: N[[i for i in spots if bough[i] == b]].mean(0) for b in {bough[i] for i in spots}}
    for i in rng.choice(spots, spec["cards"], p=w):
        out = norm(N[i] - mid); go = norm(N[i] - N[parent[i]])
        d = norm(go * .7 + out * .7 + rng.normal(0, .55, 3) + UP * spec["up"])
        # the leaves lie across the light: the card's face looks up and outward
        face = norm(UP * spec["flat"] + out * .7 + rng.normal(0, .55, 3)); side = norm(np.cross(d, face)); face = np.cross(side, d)
        s = size * rng.uniform(.75, 1.25); foot = N[i] - d * s * .12
        cell = rng.integers(0, 4); u, v = (cell % 2) * .5, (cell // 2) * .5
        droop = -UP * s * spec["droop"]
        P = [foot - side * s / 2, foot + side * s / 2, foot + d * s - side * s / 2 + droop, foot + d * s + side * s / 2 + droop]
        lobe = norm(N[i] + d * s * .5 - centres[bough[i]])
        M = []
        for p in P: M.append(norm(norm(p - mid) * .75 + lobe * .55 + UP * .25 + face * .15))
        leaf.add(P, M, [(u, v + .5), (u + .5, v + .5), (u, v), (u + .5, v)], [(0, 1, 2), (1, 3, 2)])
    return bark, leaf, spec["middle"], 1.0


def egg(rx, y0, y1, belly, wobble, rng):
    """an egg outline, widest at `belly` of its height, with lobes; returns 0 at the axis .. 1 at the edge"""
    ph = rng.uniform(0, 6.28, 6)
    def f(p):
        t = (p[1] - y0) / (y1 - y0)
        if t <= 0 or t >= 1: return 9
        s = t / belly * .5 if t < belly else .5 + (t - belly) / (1 - belly) * .5
        a = math.atan2(p[0], p[2])
        r = rx * math.sin(math.pi * s) ** .62 * (1 + wobble * (math.sin(2 * a + ph[0]) * .5 + math.sin(3 * a + 7 * t + ph[1]) * .5 + math.sin(9 * t + ph[2]) * .4))
        return math.hypot(p[0], p[2]) / max(r, 1e-4)
    return f


# --- light: how much sky each spot sees, and from where --------------------------------------------------------------

def sky(bark, leaf, cover):
    """traces the crown's own shade: the leaves' area in a grid of cells, and rays from every vertex through it"""
    P = np.array(leaf.p); F = np.array(leaf.i); a, b, c = P[F[:, 0]], P[F[:, 1]], P[F[:, 2]]
    area = np.linalg.norm(np.cross(b - a, c - a), axis=1) / 2; cell = .016; lo = P.min(0) - 2 * cell
    size = np.ceil((P.max(0) - lo) / cell).astype(int) + 3; G = np.zeros(size)
    for u, v in ((.33, .33), (.6, .2), (.2, .6), (.15, .15), (.05, .45), (.45, .05)):
        q = ((a * (1 - u - v) + b * u + c * v - lo) / cell).astype(int)
        np.add.at(G, tuple(q.T), area / 6 * cover * .5 / cell ** 3)
    k = 48; i = np.arange(k) + .5; el = np.arcsin(1 - 1.25 * i / k); az = i * 2.399963
    D = np.stack([np.cos(el) * np.sin(az), np.sin(el), np.cos(el) * np.cos(az)], 1); W = np.clip(D[:, 1] + .35, .05, 1)
    def see(Q):
        T = np.zeros((len(Q), k), np.float32)
        for j, d in enumerate(D):
            tau = 0
            for s in range(1, 34):
                q = ((Q + d * cell * s * 1.15 - lo) / cell).astype(int); ok = ((q >= 0) & (q < size)).all(1); q[~ok] = 0
                tau = tau + G[tuple(q.T)] * ok
            T[:, j] = np.exp(-tau * cell * 1.15)
        return (T * W).sum(1) / W.sum(), ((T * W) @ D) / np.maximum((T * W).sum(1), 1e-6)[:, None]
    lo_, lb = see(P); bo, _ = see(np.array(bark.p) + np.array(bark.n) * .004)
    return lo_, lb, bo


def write(name, bark, leaf, girth, cover, bend):
    top = max(max(p[1] for p in part.p) for part in (bark, leaf))   # the crown's top is the tree's height
    for part in (bark, leaf): part.p = [np.asarray(p) / top for p in part.p]
    lo, lb, bo = sky(bark, leaf, cover)
    shades = np.random.default_rng(7).random(max(leaf.cards, bark.cards))
    LN = np.array(leaf.n) + lb * bend
    LN /= np.linalg.norm(LN, axis=1)[:, None]
    lo = np.clip(lo / np.percentile(lo, 97), 0, 1); prims = []
    for part, n, ao, label in ((bark, np.array(bark.n), np.clip(bo * 1.1, 0, 1), "bark"), (leaf, LN, lo, "leaves")):
        p = np.array(part.p, np.float32); p[:, 0] /= girth; p[:, 2] /= girth
        prims.append((label, p, n.astype(np.float32), np.array(part.t, np.float32), np.stack([ao, shades[part.k]], 1).astype(np.float32),
                      np.array(part.i, np.uint32).reshape(-1)))
    allp = np.concatenate([q[1] for q in prims]); r = float(np.hypot(allp[:, 0], allp[:, 2]).max())
    open(f"{OUT}/{name}.glb", "wb").write(glb(name, prims))
    print(f"{name}: {len(bark.i)} + {len(leaf.i)} triangles, radius {r * girth:.3f} of the height ({r:.2f} units), top {allp[:, 1].max():.3f}, sky {lo.mean():.2f}")


def glb(name, prims):
    views, acc, blob = [], [], b""
    def add(a, target, ctype, kind, box=False):
        nonlocal blob
        raw = a.tobytes(); views.append(dict(buffer=0, byteOffset=len(blob), byteLength=len(raw), target=target)); blob += raw + b"\0" * (-len(raw) % 4)
        x = dict(bufferView=len(views) - 1, componentType=ctype, count=len(a), type=kind)
        if box: x.update(min=[float(v) for v in a.min(0)], max=[float(v) for v in a.max(0)])
        acc.append(x); return len(acc) - 1
    ps = [dict(attributes=dict(POSITION=add(p, 34962, 5126, "VEC3", True), NORMAL=add(n, 34962, 5126, "VEC3"), TEXCOORD_0=add(t, 34962, 5126, "VEC2"),
               TEXCOORD_1=add(o, 34962, 5126, "VEC2")), indices=add(i, 34963, 5125, "SCALAR"), material=k) for k, (_, p, n, t, o, i) in enumerate(prims)]
    js = json.dumps(dict(asset=dict(version="2.0", generator="UnitSportSwitzerland tools/trees"), scene=0, scenes=[dict(nodes=[0])],
         nodes=[dict(name=name, mesh=0)], meshes=[dict(name=name, primitives=ps)], materials=[dict(name=q[0]) for q in prims],
         buffers=[dict(byteLength=len(blob))], bufferViews=views, accessors=acc), separators=(",", ":")).encode()
    js += b" " * (-len(js) % 4)
    return struct.pack("<III", 0x46546C67, 2, 28 + len(js) + len(blob)) + struct.pack("<II", len(js), 0x4E4F534A) + js + struct.pack("<II", len(blob), 0x004E4942) + blob


# --- the species -----------------------------------------------------------------------------------------------------

def spruce(rng, v):
    # narrow, boughs that hang and turn up at the tip, dark curtains under them
    R = (.150, .128)[v]
    return conifer(rng, dict(trunk=.0125, boughs=(255, 265)[v], whorls=(25, 28)[v], reach=cone(R, (.68, .76)[v], .12), vary=(.72, 1.12), full=.125, bare=.35,
        lift=lambda f: -.30 + .95 * f ** 1.3, sag=lambda f: .55 * (1 - f) ** .7, tip=.95, wide=1.0, fold=.55, curtain=.75, drop=.80, cross=False,
        leader=.07, **{"from": (.05, .13)[v]}))


def larch(rng, v):
    # airy, irregular, long loose boughs that sweep up at the ends, thin hanging strings
    R = (.165, .150)[v]
    return conifer(rng, dict(trunk=.0135, boughs=(230, 205)[v], whorls=(33, 30)[v], reach=lambda f: R * (1 - f) ** .72 * (.80 + .20 * math.sin(f * 19 + v * 2)) + .008, vary=(.50, 1.20),
        full=.125, bare=.5, lift=lambda f: -.12 + .75 * f, sag=lambda f: .45 * (1 - f), tip=1.15, wide=1.05, fold=.35, curtain=.85, drop=.85,
        cross=False, leader=.09, lean=2.0, **{"from": (.14, .25)[v]}))


def arolla(rng, v):
    # dense and blunt, a column of upswept brushes
    R = (.205, .180)[v]
    return conifer(rng, dict(trunk=.0170, boughs=(265, 245)[v], whorls=(20, 18)[v], reach=lambda f: R * min(1, (f + .12) / .30) ** .6 * (1 - f ** 1.4) ** .9 + .02 * (1 - f), vary=(.50, 1.15),
        full=.115, bare=.2, lift=lambda f: -.05 + .95 * f, sag=lambda f: .12, tip=1.1, wide=.92, fold=.30, curtain=.75, drop=1, cross=True,
        leader=.10, lean=1.5, **{"from": (.08, .12)[v]}))


def beech(rng, v):
    # a forest tree: a tall crown on a clear stem, leaves in level layers
    return broadleaf(rng, dict(outline=egg((.215, .245)[v], (.24, .18)[v], 1.0, .55, .16, rng), points=(760, 800)[v], fork=(.32, .26)[v], rise=.35, trunk=.0145,
        thin=.0026, bear=5, cards=(2050, 2150)[v], leaf=.058, lobes=34, apart=.135, middle=.58, up=.10, flat=1.1, droop=.10, kill=.045))


def maple(rng, v):
    # wide and lobed: sycamore, and the planes of the quays
    return broadleaf(rng, dict(outline=egg((.330, .350)[v], (.20, .24)[v], 1.0, .50, .22, rng), points=(900, 920)[v], fork=(.24, .28)[v], rise=.18, trunk=.0200,
        thin=.0028, bear=5, cards=(2350, 2400)[v], leaf=.072, lobes=34, apart=.170, middle=.56, up=.05, flat=.7, droop=.16, kill=.050))


def lime(rng, v):
    # the avenue's round, dense, even crown on a clean stem
    return broadleaf(rng, dict(outline=egg((.265, .285)[v], (.19, .21)[v], 1.0, .46, .07, rng), points=(860, 860)[v], fork=(.25, .25)[v], rise=.25, trunk=.0165,
        thin=.0028, bear=5, cards=(2300, 2350)[v], leaf=.062, lobes=44, apart=.130, middle=.54, up=.05, flat=.6, droop=.14, kill=.046))


def fruit(rng, v):
    # an orchard's standard tree: short stem, low, open and round
    return broadleaf(rng, dict(outline=egg((.300, .280)[v], (.22, .24)[v], 1.0, .52, .20, rng), points=(420, 440)[v], fork=(.24, .27)[v], rise=.05, trunk=.0260,
        thin=.0045, bear=4, cards=(1500, 1550)[v], leaf=.088, lobes=24, apart=.170, middle=.56, up=0, flat=.5, droop=.12, kill=.065, step=.036))


def shrub(rng, v):
    # wider than tall, many stems, leaves down to the grass: alder scrub, hazel, a hedge's bush
    return broadleaf(rng, dict(outline=egg((.66, .58)[v], -.55, 1.0, .46, .22, rng), points=(520, 480)[v], fork=0, stems=(9, 8)[v], rise=.10, trunk=.022,
        thin=.0060, bear=4, cards=(1250, 1200)[v], leaf=.135, lobes=30, apart=.24, half=.78, low=.02, middle=.22, up=.15, flat=.4, droop=.10, steep=.6, kill=.08, step=.05))


def constants():
    """what the shader and the impostors' baker know of each species, read back from the files"""
    radii = []
    for name in SPECIES:
        for v in (1, 2):
            raw = open(f"{OUT}/{name}_{v}.glb", "rb").read(); k = struct.unpack("<I", raw[12:16])[0]; js = json.loads(raw[20:20 + k]); r = 0
            for p in js["meshes"][0]["primitives"]:
                a = js["accessors"][p["attributes"]["POSITION"]]; at = js["bufferViews"][a["bufferView"]]["byteOffset"]
                q = np.frombuffer(raw[28 + k:], np.float32, a["count"] * 3, at).reshape(-1, 3); r = max(r, float(np.hypot(q[:, 0], q[:, 2]).max()))
            radii.append(r * SPECIES[name][1])
    row = lambda kind, name, vals: f"const {kind} {name}[{len(vals)}] = {kind}[](" + ", ".join(vals) + ");\n"
    f = lambda k: [f"{LOOK[n][k]:.3f}" for n in SPECIES]
    open(os.path.join(OUT, "..", "..", "..", "shaders", "body", "tree_species.gdshaderinc"), "w", newline="\n").write(
        "// Written by tools/trees/trees.py: the realistic trees in the order of Terrain/TreeKinds.\n// " + ", ".join(SPECIES) + "\n"
        + row("float", "SPECIES_GIRTH", [f"{SPECIES[n][1]:.3f}" for n in SPECIES]) + "// light through a leaf, how much one tree differs from the next, how much its outline does, the bark's and the leaves' colour over their pictures\n"
        + row("float", "SPECIES_THROUGH", f(0)) + row("float", "SPECIES_VARY", f(1)) + row("float", "SPECIES_SHAPE", f(4))
        + row("vec3", "SPECIES_BARK", ["vec3(" + ", ".join(f"{c:.2f}" for c in LOOK[n][2]) + ")" for n in SPECIES])
        + row("vec3", "SPECIES_LEAF", ["vec3(" + ", ".join(f"{c:.2f}" for c in LOOK[n][3]) + ")" for n in SPECIES])
        + "// each shape's reach from its trunk over its height, two a species\n" + row("float", "TREE_RADIUS", [f"{r:.4f}" for r in radii])
        + "// the impostor sheet: trees across and down, pictures round a tree, the air left round each (tools/trees/bake)\n"
        + "const ivec2 TREE_SHEET = ivec2(4, 4);\nconst int TREE_AZIMUTHS = 8;\nconst float TREE_MARGIN = 1.05;\n")


# light through the leaves, colour variation between trees, bark tint, leaf tint (photographed foliage is nearly as red as green), shape variation
LOOK = dict(spruce=(.55, .80, (.85, 1.02, 1.12), (1.11, .93, .76), .5), larch=(1.50, .75, (1.00, 1.10, 1.15), (1.16, .95, .75), .5),
            arolla=(.45, .65, (.95, 1.10, 1.20), (1.13, .93, .73), .6), beech=(1.0, .70, (1.25, 1.28, 1.25), (1.10, .90, .82), .9),
            maple=(.95, .80, (1.05, 1.0, .92), (1.12, .90, .80), 1.0), lime=(1.05, .70, (.85, .82, .78), (1.08, .88, .80), 1.0),
            fruit=(.95, .75, (.80, .74, .68), (1.08, .92, .85), 1.0), shrub=(.95, .80, (.90, .85, .78), (1.10, .90, .82), 1.0))

# name: (builder, girth Pack gives the kind it stands for, share of a card that is leaf, how far the normals turn to the open sky)
SPECIES = dict(spruce=(spruce, .26, .42, .45), larch=(larch, .26, .21, .35), arolla=(arolla, .26, .46, .45), beech=(beech, .26, .37, .5),
               maple=(maple, .40, .45, .5), lime=(lime, .38, .38, .5), fruit=(fruit, .34, .27, .5), shrub=(shrub, .42, .27, .5))
if __name__ == "__main__":
    for name in [a for a in sys.argv[1:] if a != 'constants'] or ([] if len(sys.argv) > 1 else SPECIES):
        build, girth, cover, bend = SPECIES[name]
        for v in (0, 1):
            bark, leaf, _, _ = build(np.random.default_rng(100 + v * 7 + len(name)), v)
            write(f"{name}_{v + 1}", bark, leaf, girth, cover, bend)
    if all(os.path.exists(f"{OUT}/{n}_{v}.glb") for n in SPECIES for v in (1, 2)): constants()
