"""Composes the realistic trees' leaf and needle cards from CC0 pictures of real twigs and leaves (#2734).

    python cards.py <raw folder> [species ...]

Raw folder: `ph/` with Poly Haven's fir_tree_01 and pine_tree_01 twig maps (2k: _twig_diff, _twig_alpha, _twig_nor_gl) and
`ls/<number>/` with ambientCG's LeafSets (2K-JPG: Color, Opacity, NormalGL). `--fetch` downloads what is missing.

A branch of a spruce is some hundred twigs: one card shows a whole spray of them, so a tree of 4000 triangles still reads as
needles. Each atlas in assets/realistic/trees is `cards_<species>.webp` (colour, alpha) and `cards_<species>_n.webp`
(normal x, y; blue: how open to the light the spot is). The branch's foot is at the bottom of its cell, its tip at the top.
"""
import json, math, os, sys, urllib.request, zipfile, io
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, "..", "..", "assets", "realistic", "trees")
RAW = ""
AGENT = {"User-Agent": "asset-fetch/1.0"}


def fetch():
    def get(url):
        return urllib.request.urlopen(urllib.request.Request(url, headers=AGENT), timeout=120).read()
    os.makedirs(f"{RAW}/ph", exist_ok=True)
    for model in ("fir_tree_01", "pine_tree_01"):
        files = None
        for kind, ext in (("twig_diff", "jpg"), ("twig_alpha", "png"), ("twig_nor_gl", "jpg")):
            path = f"{RAW}/ph/{model}_{kind}.{ext}"
            if os.path.exists(path): continue
            files = files or json.loads(get(f"https://api.polyhaven.com/files/{model}"))
            open(path, "wb").write(get(files[kind]["2k"][ext]["url"]))
    for n in ("024", "010", "004", "001"):
        if os.path.exists(f"{RAW}/ls/{n}/Color.jpg"): continue
        os.makedirs(f"{RAW}/ls/{n}", exist_ok=True)
        z = zipfile.ZipFile(io.BytesIO(get(f"https://ambientcg.com/get?file=LeafSet{n}_2K-JPG.zip")))
        for name in z.namelist():
            if name.endswith(("Color.jpg", "NormalGL.jpg", "Opacity.jpg")):
                open(f"{RAW}/ls/{n}/{name.rsplit('_', 1)[1]}", "wb").write(z.read(name))


def lin(c): c = np.asarray(c, float); return np.where(c <= .04045, c / 12.92, ((c + .055) / 1.055) ** 2.4)
def srgb(c): c = np.clip(c, 0, 1); return np.where(c <= .0031308, c * 12.92, 1.055 * c ** (1 / 2.4) - .055)


class Sprite:
    """A cut-out twig or leaf, premultiplied linear colour, alpha, normal; `foot` is where it grows from."""

    def __init__(self, colour, alpha, normal, foot, up=0.0):
        a = np.asarray(alpha, np.float32) / 255
        c = lin(np.asarray(colour, np.float32) / 255).astype(np.float32)
        n = np.asarray(normal, np.float32) / 127.5 - 1
        self.planes = [Image.fromarray(p.astype(np.float32), "F") for p in
                       (c[..., 0] * a, c[..., 1] * a, c[..., 2] * a, a, n[..., 0] * a, n[..., 1] * a)]
        self.foot, self.up = foot, up
        self.h = a.shape[0]


_maps = {}
def cut(kind, box, foot=None, up=0.0):
    """box and foot in the 2048 picture's pixels"""
    if kind not in _maps:
        if kind in ("fir_tree_01", "pine_tree_01"):
            f = [f"{RAW}/ph/{kind}_twig_{k}" for k in ("diff.jpg", "alpha.png", "nor_gl.jpg")]
        else:
            f = [f"{RAW}/ls/{kind}/{k}.jpg" for k in ("Color", "Opacity", "NormalGL")]
        a = Image.open(f[1])
        if a.mode.startswith("I"): a = a.point(lambda v: v / 256)
        _maps[kind] = (Image.open(f[0]).convert("RGB"), a.convert("L"), Image.open(f[2]).convert("RGB"))
    c, a, n = (m.crop(box) for m in _maps[kind])
    w, h = c.size
    foot = (foot[0] - box[0], foot[1] - box[1]) if foot else None
    if foot is None:   # the lowest opaque pixel: a stem's end
        ys, xs = np.nonzero(np.asarray(a) > 128); foot = (xs[ys >= ys.max() - 3].mean(), ys.max())
    return Sprite(c, a, n, foot, up)


class Canvas:
    def __init__(self, w, h, seed):
        self.w, self.h = w, h
        self.c = np.zeros((h, w, 3), np.float32); self.a = np.zeros((h, w), np.float32)
        self.n = np.zeros((h, w, 2), np.float32); self.open = np.ones((h, w), np.float32)
        self.rng = np.random.default_rng(seed)

    def stamp(self, s, x, y, angle, scale, tint=(1, 1, 1), shadow=0.35, squash=1.0, flip=False):
        """the sprite's foot at x, y (pixels, y down), its tip `angle` radians clockwise from straight up"""
        t = angle - s.up
        ca, sa = math.cos(t), math.sin(t)
        fx, fy = s.foot; sw, sh = s.planes[0].size
        sx = scale * squash * (-1 if flip else 1); sy = scale
        cs = [(ca * (px - fx) * sx - sa * (py - fy) * sy + x, sa * (px - fx) * sx + ca * (py - fy) * sy + y)
              for px, py in ((0, 0), (sw, 0), (0, sh), (sw, sh))]
        x0 = max(0, int(min(p[0] for p in cs)) - 1); x1 = min(self.w, int(max(p[0] for p in cs)) + 2)
        y0 = max(0, int(min(p[1] for p in cs)) - 1); y1 = min(self.h, int(max(p[1] for p in cs)) + 2)
        if x1 - x0 < 2 or y1 - y0 < 2: return
        ox, oy = x0 - x, y0 - y
        k = (ca / sx, sa / sx, (ca * ox + sa * oy) / sx + fx, -sa / sy, ca / sy, (-sa * ox + ca * oy) / sy + fy)
        # a strong reduction first, or the needles alias away
        red = max(1, int(1 / scale))
        planes = s.planes
        if red > 1:
            if not hasattr(s, "small"): s.small = {}
            if red not in s.small:
                s.small[red] = [p.resize((max(1, sw // red), max(1, sh // red)), Image.BOX) for p in planes]
            planes = s.small[red]; rx, ry = sw / planes[0].size[0], sh / planes[0].size[1]
            k = tuple(v / rx for v in k[:3]) + tuple(v / ry for v in k[3:])
        p = [np.asarray(q.transform((x1 - x0, y1 - y0), Image.AFFINE, k, Image.BILINEAR)) for q in planes]
        a = np.clip(p[3], 0, 1); keep = 1 - a
        here = np.s_[y0:y1, x0:x1]
        if shadow > 0:   # what lies under a twig is in its shade
            r = max(2, scale * s.h * 0.03)
            soft = np.asarray(Image.fromarray((a * 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(r)), np.float32) / 255
            self.open[here] *= 1 - shadow * soft
        fl = -1 if flip else 1
        nx, ny = p[4] * fl, p[5]
        for i in range(3): self.c[here][..., i] = p[i] * tint[i] + self.c[here][..., i] * keep
        self.n[here][..., 0] = nx * ca + ny * sa + self.n[here][..., 0] * keep
        self.n[here][..., 1] = -nx * sa + ny * ca + self.n[here][..., 1] * keep
        self.open[here] = self.open[here] * keep + a
        self.a[here] = a + self.a[here] * keep

    def wood(self, points, w0, w1, colour):
        """a twig along points, w0 px wide at its foot"""
        m = Image.new("L", (self.w * 2, self.h * 2)); d = ImageDraw.Draw(m); n = len(points) - 1
        for i in range(n):
            w = (w0 + (w1 - w0) * i / n) * 2
            (ax, ay), (bx, by) = points[i], points[i + 1]
            d.line((ax * 2, ay * 2, bx * 2, by * 2), 255, max(1, round(w)))
        a = np.asarray(m.resize((self.w, self.h), Image.BOX), np.float32) / 255
        for i in range(3): self.c[..., i] = colour[i] * a + self.c[..., i] * (1 - a)
        self.n *= (1 - a)[..., None]; self.open = self.open * (1 - a) + a; self.a = a + self.a * (1 - a)


def box(x, r):
    """mean over a square of side 2r + 1"""
    for axis in (0, 1):
        pad = [(0, 0), (0, 0)]; pad[axis] = (r + 1, r)
        s = np.cumsum(np.pad(x, pad), axis, dtype=np.float64); n = s.shape[axis]
        x = np.take(s, range(2 * r + 1, n), axis) - np.take(s, range(0, n - 2 * r - 1), axis)
        x = (x / (2 * r + 1)).astype(np.float32)
    return x


def finish(cv, target, contrast=1.0, occlusion=0.7):
    """colour (linear, un-premultiplied, meeting the target mean), alpha, normal, openness; colour spread under the edges"""
    a = np.clip(cv.a, 0, 1); c = cv.c / np.maximum(a, 1e-3)[..., None]
    o = np.clip(cv.open, 0, 1)
    c = c * (1 - occlusion + occlusion * o)[..., None]
    w = (a > .5)
    mean = c[w].mean(0)
    c = mean * (np.maximum(c, 1e-6) / mean) ** contrast
    c *= np.asarray(target) / c[w].mean(0)
    n = cv.n / np.maximum(a, 1e-3)[..., None]
    # push the edge colours outward: what the mipmaps mix in must be leaf, not black
    for arr, fill in ((c, np.asarray(target)), (n, np.zeros(2)), (o[..., None], np.full(1, .6))):
        acc = arr * w[..., None].astype(np.float32); den = w.astype(np.float32); out = arr.copy(); todo = ~w
        for r in (2, 5, 12, 30):
            bl = lambda x: box(x, r)
            d = bl(den)
            hit = todo & (d > 1e-3)
            for i in range(arr.shape[-1]): out[..., i][hit] = (bl(acc[..., i]) / np.maximum(d, 1e-6))[hit]
            todo &= ~hit
        out[todo] = fill; arr[...] = out
    return c, a, n, o


def save(name, cells, cols, target, contrast=1.0, occlusion=0.7):
    done = [finish(cv, target, contrast, occlusion) for cv in cells]
    h, w = done[0][1].shape; rows = (len(cells) + cols - 1) // cols
    A = np.zeros((h * rows, w * cols, 4), np.float32); N = np.zeros((h * rows, w * cols, 3), np.float32)
    for i, (c, a, n, o) in enumerate(done):
        at = np.s_[i // cols * h:(i // cols + 1) * h, i % cols * w:(i % cols + 1) * w]
        A[at] = np.concatenate([srgb(c), a[..., None]], -1); N[at] = np.concatenate([n * .5 + .5, o[..., None]], -1)
    to8 = lambda x: (np.clip(x, 0, 1) * 255 + .5).astype(np.uint8)
    Image.fromarray(to8(A)).save(f"{OUT}/cards_{name}.webp", quality=90, alpha_quality=95, method=6, exact=True)
    Image.fromarray(to8(N)).save(f"{OUT}/cards_{name}_n.webp", quality=88, method=6)
    print(name, A.shape[1], "x", A.shape[0], "cover", [round(float((d[1] > .5).mean()), 2) for d in done])


def curve(x0, y0, angle, length, bend, steps=24):
    pts = [(x0, y0)]; a = angle
    for i in range(steps):
        a += bend / steps; x0 += math.sin(a) * length / steps; y0 -= math.cos(a) * length / steps; pts.append((x0, y0))
    return pts


def along(points, t):
    f = min(max(t, 0), 1) * (len(points) - 1); i = min(int(f), len(points) - 2); f -= i
    (ax, ay), (bx, by) = points[i], points[i + 1]
    return ax + (bx - ax) * f, ay + (by - ay) * f, math.atan2(bx - ax, -(by - ay))


# --- conifers: cell 0 the branch's flat spray, cell 1 what hangs or stands along it ----------------------------------

FIR = lambda: [cut("fir_tree_01", b) for b in
               ((640, 820, 1312, 1600), (1304, 920, 1948, 1705), (380, 85, 876, 645), (1336, 85, 1920, 760), (1018, 530, 1284, 822))]
BARK = (.055, .040, .028)


def spruce():
    twigs = FIR(); cells = []
    W, H = 1024, 2048
    # the spray from above: side branches at 55 degrees, long in the lower third, each feathered with twigs
    cv = Canvas(W, H, 1); r = cv.rng
    spine = curve(W / 2, H - 4, 0, H * .93, .06)
    limbs = []
    for i in range(34):
        t = .05 + .93 * (i / 34) ** .92; side = 1 if i % 2 else -1
        x, y, a = along(spine, t)
        reach = W * .56 * min(1, (t + .10) / .30) ** .7 * (1 - t) ** .62 + 40
        limbs.append((curve(x, y, a + side * r.uniform(.80, 1.05), reach * r.uniform(.82, 1.1), -side * .42), t, side))
    for limb, t, side in limbs:
        cv.wood(limb, 5, 2, BARK)
    cv.wood(spine, 15, 3, BARK)
    for limb, t, side in sorted(limbs, key=lambda l: l[1]):
        length = math.dist(limb[0], limb[-1]); n = max(3, int(length / 30))
        for k in range(n):
            u = (k + .6) / n; x, y, a = along(limb, u)
            s = twigs[r.integers(0, 4)]
            young = .72 + .55 * u + r.uniform(-.1, .12)
            cv.stamp(s, x, y, a + r.uniform(-.55, .55), r.uniform(.20, .27), (young * 1.02, young, young * .92), flip=r.random() < .5)
    for k in range(26):
        x, y, a = along(spine, .25 + .75 * k / 26)
        cv.stamp(twigs[r.integers(0, 4)], x, y, a + r.uniform(-.5, .5), .24, (1, 1, .92), flip=r.random() < .5)
    cells.append(cv)
    # the curtain: the branch along the cell, twigs hanging from it (to the right: the card stands on edge, right is down)
    cv = Canvas(W, H, 2); r = cv.rng
    spine = curve(70, H - 4, 0, H * .95, .03)
    hang = []
    for i in range(58):
        t = .02 + .96 * i / 58
        x, y, a = along(spine, t)
        reach = (W - 130) * (.35 + .65 * r.random()) * min(1, .45 + 2.2 * t) * (1 - t) ** .55 + 70
        hang.append((curve(x, y, math.pi / 2 - .28 + r.uniform(-.14, .14), reach, .26), t))
    for limb, t in hang: cv.wood(limb, 4, 2, BARK)
    cv.wood(spine, 15, 4, BARK)
    for i in r.permutation(len(hang)):
        limb, t = hang[i]; n = max(2, int(math.dist(limb[0], limb[-1]) / 34))
        for k in range(n):
            x, y, a = along(limb, (k + .5) / n)
            young = .70 + .5 * (k + .5) / n + r.uniform(-.1, .1)
            cv.stamp(twigs[r.integers(0, 5)], x, y, a + r.uniform(-.4, .4), r.uniform(.17, .23), (young, young, young * .92),
                     squash=r.uniform(.55, .9), flip=r.random() < .5)
    cells.append(cv)
    save("spruce", cells, 2, (.036, .056, .021), 1.0)


def tufts(rng, colour, n_sprites=10, size=220, needles=44):
    """larch short shoots: a rosette of soft needles, drawn"""
    out = []
    for i in range(n_sprites):
        k = 3; S = size * k
        c = Image.new("RGB", (S, S), tuple(int(v * 255) for v in srgb(colour))); a = Image.new("L", (S, S)); n = Image.new("RGB", (S, S), (128, 128, 255))
        dc, da, dn = ImageDraw.Draw(c), ImageDraw.Draw(a), ImageDraw.Draw(n)
        lean = rng.uniform(.3, 1.0)
        for j in range(needles):
            th = rng.uniform(0, 2 * math.pi); rad = S * .48 * rng.uniform(.55, 1)
            ex, ey = S / 2 + math.sin(th) * rad, S / 2 - math.cos(th) * rad * lean - S * .1 * (1 - lean)
            col = tuple(int(v * 255) for v in srgb(np.asarray(colour) * rng.uniform(.65, 1.35)))
            w = int(k * rng.uniform(4.5, 6.5))
            dc.line((S / 2, S / 2, ex, ey), col, w + 4); da.line((S / 2, S / 2, ex, ey), 255, w)
            dn.line((S / 2, S / 2, ex, ey), (int(128 + 80 * math.sin(th)), int(128 + 80 * math.cos(th)), 200), w + 4)
        c, a, n = (m.resize((size, size), Image.BOX) for m in (c, a, n))
        out.append(Sprite(c, a, n, (size / 2, size / 2)))
    return out


def larch():
    W, H = 1024, 2048; cells = []
    TW = (.12, .085, .045)
    # thin side twigs beaded with tufts, light between them; then the long hanging strings
    for cell in (0, 1):
        cv = Canvas(W, H, 11 + cell); r = cv.rng; tuft = tufts(r, (.085, .135, .035))
        if cell == 0:
            spine = curve(W / 2, H - 4, 0, H * .94, -.05); limbs = []
            for i in range(30):
                t = .06 + .92 * i / 30; side = 1 if i % 2 else -1
                x, y, a = along(spine, t)
                reach = W * .50 * min(1, (t + .12) / .3) * (1 - t) ** .5 * r.uniform(.6, 1.1) + 50
                limbs.append((curve(x, y, a + side * r.uniform(.75, 1.2), reach, -side * r.uniform(.1, .7)), 1))
                if r.random() < .6 and reach > 180:
                    x, y, a = along(limbs[-1][0], r.uniform(.3, .6))
                    limbs.append((curve(x, y, a + r.choice([-1, 1]) * .8, reach * .5, r.uniform(-.4, .4)), 1))
        else:
            spine = curve(60, H - 4, 0, H * .95, .02); limbs = []
            for i in range(40):
                t = .02 + .96 * i / 40; x, y, a = along(spine, t)
                reach = (W - 110) * r.uniform(.3, 1) * min(1, .5 + 2 * t) * (1 - t) ** .45 + 50
                limbs.append((curve(x, y, math.pi / 2 - .30 + r.uniform(-.15, .15), reach, .30), 1))
        for limb, _ in limbs: cv.wood(limb, 4, 1.6, TW)
        cv.wood(spine, 13, 3, (.075, .055, .038))
        for limb, _ in limbs + [(spine, 1)]:
            n = max(2, int(math.dist(limb[0], limb[-1]) / 21))
            for k in range(n):
                x, y, a = along(limb, (k + .7) / n); s = r.uniform(.75, 1.2)
                cv.stamp(tuft[r.integers(0, len(tuft))], x + r.normal(0, 3), y + r.normal(0, 3), a, .27 * r.uniform(.8, 1.2), (s * 1.05, s, s * .9), shadow=.22)
        cells.append(cv)
    save("larch", cells, 2, (.072, .108, .028), 1.0, .5)


def arolla():
    # thick brushes that point up: the pine twig, five-needle bundles close along every shoot's last hand
    twig = [cut("pine_tree_01", (70, 90, 455, 690), (290, 660)), cut("pine_tree_01", (1325, 690, 1925, 1060), (1370, 955), up=1.30)]
    W, H = 1024, 2048; cells = []
    for cell in (0, 1):
        cv = Canvas(W, H, 21 + cell); r = cv.rng
        spine = curve(W / 2, H - 4, 0, H * .84, .1); limbs = []
        for i in range(20):
            t = .12 + .85 * i / 20; side = 1 if i % 2 else -1
            x, y, a = along(spine, t)
            reach = W * .50 * min(1, (t + .1) / .35) * (1 - t) ** .35 * r.uniform(.8, 1.1) + 60
            limbs.append(curve(x, y, a + side * r.uniform(.7, 1.0), reach, -side * .75))
        for limb in limbs: cv.wood(limb, 9, 5, BARK)
        cv.wood(spine, 20, 7, BARK)
        for limb in limbs + [spine[len(spine) // 3:]]:
            n = max(3, int(math.dist(limb[0], limb[-1]) / 36))
            for k in range(n):
                u = (k + .8) / n; x, y, a = along(limb, u)
                for j in range(3):
                    s = r.uniform(.75, 1.25) * (.7 + .5 * u)
                    cv.stamp(twig[r.integers(0, 2)], x, y, a + r.uniform(-.75, .75), r.uniform(.28, .36), (s * .8, s, s * 1.0), flip=r.random() < .5)
        cells.append(cv)
    save("arolla", cells, 2, (.034, .052, .027), .8)


# --- broadleaves: four sprays of leaves ------------------------------------------------------------------------------

def grid(kind, xs, ys):
    return [cut(kind, (xs[i], ys[j], xs[i + 1], ys[j + 1])) for j in range(len(ys) - 1) for i in range(len(xs) - 1)]


def broadleaf(name, leaves, target, size, droop, count, seed, spread=.95, contrast=.85):
    W = 1024; cells = []
    for cell in range(4):
        cv = Canvas(W, W, seed + cell); r = cv.rng
        spine = curve(W / 2, W - 4, r.uniform(-.1, .1), W * .80, r.uniform(-.25, .25)); limbs = [spine]
        for i in range(9):
            t = .10 + .8 * i / 9; side = 1 if (i + cell) % 2 else -1
            x, y, a = along(spine, t)
            limbs.append(curve(x, y, a + side * r.uniform(.65, 1.05) * spread, W * .46 * (1 - .55 * t) * r.uniform(.75, 1.1), -side * r.uniform(0, .5)))
        for l in limbs[1:]: cv.wood(l, 5, 2, (.06, .05, .03))
        cv.wood(spine, 9, 3, (.06, .05, .035))
        spots = []
        for l in limbs:
            n = max(4, int(math.dist(l[0], l[-1]) / (count)))
            for k in range(n):
                spots.append((l, (k + 1) / n, 1 if k % 2 else -1))
        for i in r.permutation(len(spots)):
            l, u, side = spots[i]
            x, y, a = along(l, u)
            s = r.uniform(.70, 1.30); warm = r.uniform(.9, 1.12)
            cv.stamp(leaves[r.integers(0, len(leaves))], x, y, a + side * r.uniform(.35, 1.25) + r.normal(0, droop),
                     size / 560 * r.uniform(.7, 1.12), (s * warm, s, s * .9), shadow=.45, squash=r.uniform(.45, 1), flip=r.random() < .5)
        cells.append(cv)
    save(name, cells, 2, target, contrast)


def beech():
    broadleaf("beech", grid("024", (70, 760, 1430, 2040), (0, 675, 1365, 2040)), (.050, .092, .020), 118, .25, 24, 31)


def lime():
    broadleaf("lime", grid("004", (190, 770, 1330, 1900), (60, 1010, 2030)), (.062, .105, .022), 112, .35, 25, 41)


def maple():
    broadleaf("maple", [cut("010", b) for b in ((115, 70, 965, 960), (1160, 70, 1870, 960), (130, 1000, 920, 2030), (1180, 1000, 1870, 2030))],
              (.056, .092, .019), 140, .4, 33, 51)


def shrub():
    broadleaf("shrub", grid("001", (130, 760, 1330, 1850), (60, 960, 2030)), (.058, .088, .026), 92, .3, 20, 61, 1.1)


ALL = dict(spruce=spruce, larch=larch, arolla=arolla, beech=beech, lime=lime, maple=maple, shrub=shrub)
if __name__ == "__main__":
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    RAW = args[0]
    if "--fetch" in sys.argv: fetch()
    os.makedirs(OUT, exist_ok=True)
    for name in args[1:] or ALL: ALL[name]()
