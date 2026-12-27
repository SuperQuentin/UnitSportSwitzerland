"""The realistic styles' vines and garden hedges: their leaf atlas and the vine row modules (#2885).

    python plants.py <raw folder> [--fetch] [atlas] [vines]

`atlas` composes assets/realistic/plants/plants.webp (colour, alpha) and plants_n.webp (normal x, y; blue: how open to the light
the spot is) from ambientCG's LeafSets (CC0), with cards.py's canvas. One 2048 picture for everything, so a row is one material:

    y    0- 704  four vine shoots, foot down, 512 px wide (0.8 x 1.1 m)
    y  704-1344  a vine row from the side, 3.2 m long and 1 m tall, repeating along the row; its top edge uneven
    y 1344-1856  a clipped hedge from the side, 2.4 x 0.6 m, repeating; closed, its inside dark
    y 1856-2048  six hedge sprigs of 192 px (0.24 m), then old vine wood (256), grey post wood (256), dark leaves (384)

`vines` writes the row modules assets/realistic/plants/vine_<near|mid|far>.glb: six vines trained on wires along X, 0 to 1 (the
instance stretches it to its row's module, about LENGTH metres), y and z in metres, as VineyardPieces.ModuleData has them. What the
shader (shaders/real_plant.gdshader) reads beside position, normal and texture: uv2.x how much sky the spot sees, uv2.y a number
of its card's own, colour alpha 1 for leaves and 0 for wood.
"""
import math, os, sys, urllib.request, zipfile, io
import numpy as np
from PIL import Image, ImageFilter
import cards
from cards import Canvas, Sprite, cut, grid, finish, curve, along, lin, srgb

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "assets", "realistic", "plants")
S = 2048
SHOOT = (0, 704); ROW = (704, 1344); HEDGE = (1344, 1856); LAST = (1856, 2048)
ROW_M, HEDGE_M = 3.2, 2.4          # metres a repeat
VINE = (.060, .112, .020)          # the mean albedo of a row in July (the ground's far vineyard: 0.060, 0.115, 0.018)
LEAF_HEDGE = (.046, .080, .022)


def fetch(raw):
    for n in ("017", "014"):
        if os.path.exists(f"{raw}/ls/{n}/Color.jpg"): continue
        os.makedirs(f"{raw}/ls/{n}", exist_ok=True)
        req = urllib.request.Request(f"https://ambientcg.com/get?file=LeafSet{n}_2K-JPG.zip", headers=cards.AGENT)
        z = zipfile.ZipFile(io.BytesIO(urllib.request.urlopen(req, timeout=120).read()))
        for name in z.namelist():
            if name.endswith(("Color.jpg", "NormalGL.jpg", "Opacity.jpg")):
                open(f"{raw}/ls/{n}/{name.rsplit('_', 1)[1]}", "wb").write(z.read(name))


# --- the leaves --------------------------------------------------------------------------------------------------------

def vine_leaves():
    """ivy leaves have a vine leaf's five shallow lobes and its pale veins: given its teeth and its fresh green"""
    out = []
    for box, foot in (((90, 20, 800, 670), (462, 655)), ((120, 740, 850, 1400), (468, 1305)), ((80, 1405, 890, 2030), (498, 1965)),
                      ((1270, 800, 1880, 1310), (1590, 1235)), ((1200, 1400, 1850, 2010), (1558, 1960))):
        s = cut("017", box, foot)
        a = np.asarray(s.planes[3]); h, w = a.shape
        soft = np.asarray(Image.fromarray((a * 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(w * .022)), np.float32) / 255
        yy, xx = np.mgrid[0:h, 0:w]
        cx, cy = s.foot[0], s.foot[1] - h * .38
        turn = np.arctan2(yy - cy, xx - cx)
        tooth = np.abs((turn * 34 / (2 * math.pi)) % 1 - .5) * 2
        b = np.clip((soft - (.42 + .42 * tooth)) * 9, 0, 1).astype(np.float32)
        c = np.stack([np.asarray(p) for p in s.planes[:3]], -1) / np.maximum(a, 1e-3)[..., None]
        lum = c @ np.array([.2126, .7152, .0722]); solid = a > .9
        rel = np.clip(lum / np.median(lum[solid]), .3, 2.6) ** .42
        vein = np.clip((rel - 1.12) * 1.6, 0, 1)[..., None]
        col = np.asarray(VINE) * rel[..., None] * (1 - vein) + np.array([.15, .19, .055]) * vein
        n = np.stack([np.asarray(p) for p in s.planes[4:]], -1) / np.maximum(a, 1e-3)[..., None]
        s.planes = [Image.fromarray(p.astype(np.float32), "F") for p in
                    (col[..., 0] * b, col[..., 1] * b, col[..., 2] * b, b, n[..., 0] * b, n[..., 1] * b)]
        out.append(s)
    return out


def wrapped(cv, s, x, y, *a, **k):
    """stamped so that the picture repeats in x"""
    r = s.h * a[1] * 1.3
    for off in (-cv.w, 0, cv.w):
        if -r < x + off < cv.w + r: cv.stamp(s, x + off, y, *a, **k)


def shoots():
    """a hand of young shoots each: leaves alternate along the cane, small and pale at its tip"""
    leaves, cells = vine_leaves(), []
    W, H = 512, SHOOT[1] - SHOOT[0]
    for cell in range(4):
        cv = Canvas(W, H, 71 + cell); r = cv.rng; spots = []
        n = (5, 4, 5, 3)[cell]
        for i in range(n):
            x0 = W * (.5 + .46 * ((i + .5) / n - .5)); lean = (i + .5) / n - .5 + r.normal(0, .12)
            cane = curve(x0, H - 2, lean * .30, H * r.uniform(.66, .90) * (1 - .35 * abs(lean)), lean * .3 + r.normal(0, .18))
            cv.wood(cane, 5, 2, (.090, .100, .035))
            m = 16
            for k in range(m): spots.append((cane, (k + .7) / m, 1 if k % 2 else -1))
        for i in sorted(range(len(spots)), key=lambda i: spots[i][1] + r.uniform(-.25, .25)):
            cane, u, side = spots[i]; x, y, a = along(cane, u)
            tip = max(0, (u - .72) / .28); s = r.uniform(.72, 1.22) * (1 + .35 * tip)
            size = r.uniform(74, 104) * (1 - .55 * tip)
            x += side * r.uniform(4, 26) * (1 - tip); x = min(max(x, 54), W - 54); y = min(max(y, 56), H - 40)
            leaf = leaves[r.integers(0, len(leaves))]
            cv.stamp(leaf, x, y, a + side * r.uniform(.3, 1.7) * (1 - .5 * tip), size / 640, (s * r.uniform(.92, 1.14), s, s * .9),
                     shadow=.42, squash=r.uniform(.5, 1.05), flip=r.random() < .5)
        cells.append(cv)
    return cells


def row():
    leaves = vine_leaves(); W, H = S, ROW[1] - ROW[0]
    cv = Canvas(W, H, 91); r = cv.rng
    # its inside first, dark and closed, then leaf over leaf toward the light
    for layer, (count, dim, size) in enumerate(((620, .55, 92), (560, .8, 96), (520, 1.0, 96))):
        for i in range(count):
            x = W * (i + r.random()) / count
            top = 96 + 46 * math.sin(x / W * 2 * math.pi * 3 + 1) + 34 * math.sin(x / W * 2 * math.pi * 7 + 2)
            y = top + (H - 30 - top) * r.random() ** (1.0 if layer else .9) + 26
            v = (y - top) / (H - top); s = dim * r.uniform(.74, 1.24) * (1.08 - .40 * v)
            wrapped(cv, leaves[r.integers(0, len(leaves))], x, y, r.normal(0, 1.0) + (math.pi if r.random() < .25 else 0),
                    size * r.uniform(.72, 1.12) / 640, (s * r.uniform(.92, 1.12), s, s * .9), shadow=.40, squash=r.uniform(.5, 1.05), flip=r.random() < .5)
    # shoots over the top wire
    for i in range(26):
        x0 = W * (i + r.uniform(.1, .9)) / 26; cane = curve(x0, 190, r.normal(0, .25), r.uniform(90, 175), r.normal(0, .5))
        for k in range(7):
            u = (k + .6) / 7; x, y, a = along(cane, u); s = r.uniform(.9, 1.3)
            wrapped(cv, leaves[r.integers(0, len(leaves))], x, max(y, 44), a + (1 if k % 2 else -1) * r.uniform(.3, 1.4), r.uniform(62, 84) * (1 - .4 * u) / 640,
                    (s * 1.06, s, s * .88), shadow=.3, squash=r.uniform(.5, 1), flip=r.random() < .5)
    return cv


def hedge():
    """hornbeam, clipped: small leaves close together, the older ones behind in the shade"""
    leaves = grid("014", (90, 740, 1380, 2000), (30, 1050, 2030)); W, H = S, HEDGE[1] - HEDGE[0]
    cv = Canvas(W, H, 101); r = cv.rng
    cv.c[:] = np.asarray(LEAF_HEDGE) * .22; cv.a[:] = 1; cv.open[:] = .25   # closed: what shows between the leaves is its dark inside
    for layer, (count, dim) in enumerate(((2300, .5), (2000, .78), (1700, 1.0))):
        for i in range(count):
            x = W * r.random(); y = H * r.uniform(-.02, 1.08); s = dim * r.uniform(.72, 1.28)
            wrapped(cv, leaves[r.integers(0, 6)], x, y, r.normal(0, 1.1), r.uniform(44, 66) / 1000, (s * r.uniform(.92, 1.1), s, s * .9),
                    shadow=.42, squash=r.uniform(.45, 1), flip=r.random() < .5)
    sprigs = []
    for cell in range(6):
        c = Canvas(192, 192, 111 + cell); r = c.rng
        for t in range(3):
            twig = curve(96 + (t - 1) * 20, 190, (t - 1) * .5 + r.normal(0, .1), 160 * r.uniform(.7, 1), r.normal(0, .3))
            c.wood(twig, 3, 1.5, (.06, .05, .03))
            for k in range(8):
                x, y, a = along(twig, (k + .8) / 8.5); s = r.uniform(.8, 1.3)
                c.stamp(leaves[r.integers(0, 6)], min(max(x, 24), 168), max(y, 40), a + (1 if k % 2 else -1) * r.uniform(.4, 1.1), r.uniform(46, 62) / 1000,
                        (s, s, s * .9), shadow=.3, squash=r.uniform(.5, 1), flip=r.random() < .5)
        sprigs.append(c)
    return cv, sprigs


def noise(rng, h, w, cells):
    """smooth noise repeating both ways, about 0..1"""
    ch, cw = cells; g = rng.random((ch, cw)).astype(np.float32)
    g = np.tile(g, (3, 3)); im = Image.fromarray(g, "F").resize((w * 3, h * 3), Image.BICUBIC)
    return np.asarray(im)[h:2 * h, w:2 * w]


def woods():
    """old vine wood, shredding along its length, and a weathered post: up the picture is up the wood; both repeat"""
    r = np.random.default_rng(7); h = LAST[1] - LAST[0]; out = []
    for tint, streak, fibre in (((.075, .056, .040), .85, 34), ((.200, .185, .160), .40, 60)):
        g = .55 * noise(r, h, 256, (3, fibre)) + .30 * noise(r, h, 256, (8, fibre * 2)) + .15 * noise(r, h, 256, (24, 64))
        g = (g - g.min()) / (g.max() - g.min()); k = 1 - streak + 2 * streak * g
        col = np.asarray(tint) * k[..., None]
        gy, gx = np.gradient(np.tile(g, (3, 3))); gx, gy = gx[h:2 * h, 256:512], gy[h:2 * h, 256:512]
        n = np.clip(np.stack([-gx * 5, gy * 5], -1), -.8, .8)
        out.append((col, np.ones((h, 256), np.float32), n, .5 + .5 * g))
    return out


def atlas():
    os.makedirs(OUT, exist_ok=True)
    A = np.zeros((S, S, 4), np.float32); N = np.zeros((S, S, 3), np.float32); N[..., :2] = .5; N[..., 2] = .6
    def put(y, x, done):
        c, a, n, o = done; h, w = a.shape
        A[y:y + h, x:x + w] = np.concatenate([srgb(c), a[..., None]], -1); N[y:y + h, x:x + w] = np.concatenate([n * .5 + .5, o[..., None]], -1)
        return round(float((a > .5).mean()), 2)
    say = []
    for i, cv in enumerate(shoots()): say.append(put(SHOOT[0], i * 512, finish(cv, VINE, 1.0, .75)))
    say.append(put(ROW[0], 0, finish(row(), VINE, 1.0, .75)))
    side, sprigs = hedge()
    say.append(put(HEDGE[0], 0, finish(side, LEAF_HEDGE, .9, .75)))
    for i, cv in enumerate(sprigs): say.append(put(LAST[0], i * 192, finish(cv, LEAF_HEDGE, .9, .6)))
    for i, w in enumerate(woods()): put(LAST[0], 1152 + i * 256, w)
    dark = A[ROW[1] - 380:ROW[1] - 188, :384].copy(); dark[..., :3] *= .55; dark[..., 3] = 1
    A[LAST[0]:, 1664:] = dark
    to8 = lambda x: (np.clip(x, 0, 1) * 255 + .5).astype(np.uint8)
    Image.fromarray(to8(A)).save(f"{OUT}/plants.webp", quality=90, alpha_quality=95, method=6, exact=True)
    Image.fromarray(to8(N)).save(f"{OUT}/plants_n.webp", quality=88, method=6)
    print("atlas, share covered:", say)


if __name__ == "__main__":
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    cards.RAW = args[0]; todo = args[1:] or ["atlas", "vines"]
    if "--fetch" in sys.argv: fetch(args[0])
    if "atlas" in todo: atlas()
    if "vines" in todo:
        import plants_mesh
        plants_mesh.write(OUT)
