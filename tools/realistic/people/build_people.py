"""
Builds assets/realistic/people/people.bin (#309): the realistic styles' human body, hair and shoes from MakeHuman's CC0 assets.

  python tools/realistic/people/build_people.py <folder of the downloads> <people.bin> [part ...]

Its parts (body, each hair, each shoe, faces) are made side by side and kept beside the downloads (cache/part_*); naming parts
remakes those ('all' remakes every one); without a name only the missing ones are made.

The downloads (docs/notes/avatar/realistic-people.md lists them) are read as text and pictures only; nothing in them is run.
The file is a JSON head (name -> type, shape, offset) and raw little-endian arrays, read by src/Avatar/RealBody.cs.
"""
import concurrent.futures
import io
import json
import os
import struct
import sys
import time

import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import fit
import mh
from simplify import simplify

# the triangles of the whole body without its feet, near to far
BODY_LODS = (8200, 2700, 1150)
MORPHS = ['blink_l', 'blink_r', 'jaw', 'smile', 'frown', 'wide', 'pucker', 'brow_up', 'brow_down']
X = 'expression/units/caucasian/'
# what tells one head from another: rows the game mixes from a face's own seed (offsets in metres, +1 the whole target)
IDENT = ['african', 'asian', 'caucasian', 'nose_volume', 'nose_long', 'nose_hump', 'chin_width', 'chin_height', 'cheeks', 'fat',
         'mouth_wide', 'lips', 'eyes_big', 'narrow', 'age',
         # (from here on: what a face is remembered by, and what years do to it)
         'old', 'round', 'square', 'oval', 'jaw_long', 'jaw_bones', 'chin_out', 'cheekbones', 'nose_wide', 'nose_tip_up', 'nose_curve', 'nose_out',
         'eyes_tilt', 'eyes_fold', 'eyes_apart', 'eye_bags', 'laugh_lines', 'philtrum', 'lip_corners', 'head_long']
# the brows' shapes, a woman's four and a man's four: painted into the skin, not cards
BROWS = ['001', '008', '002', '007', '004', '005', '012', '010']
# where they are on the face's picture (FACE_BOX's share, rows from the top): real_person.gdshaderinc's RP_BROWS
BROW_BOX = (0.492, 0.405, 0.556, 0.617)
# the sole's thickness each shoe is brought to: the sheet's shoes stand their sole under the ground, ours on it
SOLES = {'platform': 0.048, 'combat': 0.024, 'leather': 0.012}
# (file of the asset under the downloads, name in the game, triangles near to far)
HAIR = [
    ('sys/hair/short03/short03', 'short03'), ('sys/hair/short02/short02', 'short02'), ('sys/hair/short01/short01', 'short01'),
    ('sys/hair/short04/short04', 'short04'), ('sys/hair/bob01/bob01', 'bob01'), ('sys/hair/bob02/bob02', 'bob02'),
    ('sys/hair/long01/long01', 'long01'), ('sys/hair/ponytail01/ponytail01', 'ponytail01'), ('sys/hair/braid01/braid01', 'braid01'),
    ('sys/hair/afro01/afro01', 'afro01'),
    ('hair01/hair/toigo_blunt_bob_with_bangs/toigo_blunt_bob_with_bangs', 'blunt'),
    ('hair01/hair/cortu_straight_bangs/cortu_straight_bangs', 'bangs'),
    ('hair01/hair/cortu_short_messy_hair/cortu_short_messy_hair', 'messy'),
    ('hair01/hair/cortu_shaggy_green_hair/cortu_shaggy_green_hair', 'shaggy'),
    ('sys/hair/ponytail01/ponytail01', 'bun'),   # its tail taken off, a knot of our own in its place (knot())
]
HAIR_LODS = (1900, 520, 220)
SHOES = [('sys/clothes/shoes05/shoes05', 'sneaker'), ('sys/clothes/shoes04/shoes04', 'leather'),
         ('shoes01/clothes/toigo_mj_cloth_shoes/toigo_mj_cloth_shoes', 'maryjane'),
         ('shoes01/clothes/toigo_ankle_boots_male/toigo_ankle_boots_male', 'combat'),
         ('shoes01/clothes/toigo_ankle_boots_female/toigo_ankle_boots_female', 'platform')]
SHOE_LODS = (1700, 620, 170)   # both feet
FACE_BOX = (0.66, 0.14, 0.98, 0.84)   # u0, v0, u1, v1 of the head on the body's texture sheet
# a woman's and a man's of each: pale, dark, asian, then the same three in middle age (RealBody.Skins)
FACES = ['young_caucasian_female/young_lightskinned_female_diffuse', 'young_caucasian_male2/young_lightskinned_male_diffuse2',
         'young_african_female/young_darkskinned_female_diffuse', 'young_african_male/young_darkskinned_male_diffuse',
         'young_asian_female/young_lightskinned_female_diffuse3', 'young_asian_male/young_lightskinned_male_diffuse3',
         'middleage_caucasian_female/middleage_lightskinned_female_diffuse', 'middleage_caucasian_male/middleage_lightskinned_male_diffuse',
         'middleage_african_female/middleage_darkskinned_female_diffuse', 'middleage_african_male/middleage_darkskinned_male_diffuse',
         'middleage_asian_female/middleage_lightskinned_female_diffuse2', 'middleage_asian_male/middleage_lightskinned_male_diffuse2']
FACE_SIZE = (640, 1408)   # the sheets have 655 x 1434 there


def knot(ps, tt, uv):
    """A bun out of the ponytail: the hair without its tail, and a wound knot where that was tied. What it adds: triangles, positions (a woman's,
    a man's) and picture coordinates, each vertex riding on the hair's nearest one."""
    _, w = np.unique(ps[0].round(4), axis=0, return_inverse=True)
    w = w.ravel()
    lab = np.arange(w.max() + 1)
    while True:   # what hangs together, over the picture's seams
        old = lab.copy()
        np.minimum.at(lab, w[tt].ravel(), np.repeat(lab[w[tt]].min(1), 3))
        if (old == lab).all():
            break
    part = lab[w[tt[:, 0]]]
    tail = [c for c in np.unique(part) if ps[0][tt[part == c]][..., 2].max() < -0.085]
    gone = np.isin(part, tail)
    around, rows = 14, 8
    a = np.arange(around + 1) / around * 2 * np.pi
    f = np.linspace(0.06, 0.94, rows) * np.pi
    dirs = np.stack([np.outer(np.sin(f), np.cos(a)), np.outer(np.sin(f), np.sin(a)), -np.repeat(np.cos(f)[:, None], around + 1, 1)[::-1]], 2).reshape(-1, 3)
    # the strands wind round it: along the one full lock of the sheet and back, so its ends meet
    lock = np.stack([np.repeat(np.linspace(0.474, 0.506, rows), around + 1), np.tile(0.20 + 0.20 * np.abs(np.linspace(-1, 1, around + 1)), rows)], 1)
    swirl = 1 + 0.05 * np.sin(np.tile(a, rows) * 2 + np.repeat(f, around + 1) * 5)
    out = []
    for p in ps:
        top = p[tt[gone]].reshape(-1, 3)
        at = top[top[:, 1] > top[:, 1].max() - 0.012].mean(0) + [0, -0.006, -0.004]
        out.append(at + dirs * [0.043, 0.041, 0.030] * swirl[:, None])
    i = (np.arange(rows - 1)[:, None] * (around + 1) + np.arange(around)).ravel()
    q = np.concatenate([np.stack([i, i + 1, i + around + 1], 1), np.stack([i + 1, i + around + 2, i + around + 1], 1)])
    c = np.cross(out[0][q[:, 1]] - out[0][q[:, 0]], out[0][q[:, 2]] - out[0][q[:, 0]])
    flip = (c * dirs[q].sum(1)).sum(1) < 0
    q[flip] = q[flip][:, ::-1]
    kept = np.unique(tt[~gone])
    near = kept[((ps[0][kept][None] - out[0][:, None]) ** 2).sum(2).argmin(1)]
    return tt[~gone], q + len(ps[0]), out, lock, near, dirs


class Pack:
    def __init__(self):
        self.head, self.blobs, self.at = {}, [], 0

    def add(self, name, a, kind=None):
        if isinstance(a, bytes):
            shape, kind, raw = [len(a)], 'bytes', a
        else:
            a = np.ascontiguousarray(a, dtype=kind)
            shape, kind, raw = list(a.shape), {'<f4': 'f32', '<i4': 'i32', '|u1': 'u8', '<u2': 'u16', '<f2': 'f16'}[a.dtype.str], a.tobytes()
        self.head[name] = [kind, shape, self.at]
        raw += b'\0' * (-len(raw) % 4)
        self.blobs.append(raw)
        self.at += len(raw)

    def write(self, path):
        h = json.dumps(self.head, separators=(',', ':')).encode()
        h += b' ' * (-len(h) % 4)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, 'wb') as f:
            f.write(b'PPL1' + struct.pack('<I', len(h)) + h + b''.join(self.blobs))


def corners(tri):
    """Vertices split where their texture place differs: (vertex, uv) pairs and triangles over them."""
    pairs, inv = np.unique(tri.reshape(-1, 2), axis=0, return_inverse=True)
    return pairs, inv.reshape(-1, 3)


def smooth(v, tri, w, rounds):
    """Laplacian smoothing by the weight w a vertex (0-1)."""
    ed = np.concatenate([tri[:, [0, 1]], tri[:, [1, 2]], tri[:, [2, 0]]])
    ed = np.unique(np.concatenate([ed, ed[:, ::-1]]), axis=0)
    deg = np.maximum(np.bincount(ed[:, 0], minlength=len(v)), 1)[:, None]
    for _ in range(rounds):
        s = np.zeros_like(v)
        np.add.at(s, ed[:, 0], v[ed[:, 1]])
        v = v + (s / deg - v) * w[:, None] * 0.6
    return v


def webp(im, q=88):
    b = io.BytesIO()
    im.save(b, 'WEBP', quality=q, method=6)
    return b.getvalue()


def part(src, only):
    """One part of the pack: 'body', 'faces', 'brows', 'hair.<name>' or 'shoe.<name>'."""
    t0 = time.time()
    b = mh.Base(src)
    pk = Pack()
    pk.log = []
    say = lambda *a: pk.log.append(f'[{time.time() - t0:5.1f}s] ' + ' '.join(str(x) for x in a))
    shapes = fit.build_shapes(b)
    fits = [fit.fit(b, s, i) for i, s in enumerate(shapes)]
    pos = [f[0] for f in fits]

    # ---- the face's moves, as offsets in metres (author space, the head upright)
    two = lambda *n: sum(b.target(X + x) for x in n)
    raw = [two('eye-left-closure'), two('eye-right-closure'), two('mouth-open'), two('mouth-corner-puller'),
           two('mouth-depression'), two('mouth-retraction'), two('mouth-pursing') + 0.6 * two('mouth-protusion'),
           two('eyebrows-left-up', 'eyebrows-right-up'), two('eyebrows-left-down', 'eyebrows-right-down')]
    # (MakeHuman's left is our +X; the game's "L" side is -X: HumanMeshBuilder's ShoulderL)
    raw[0], raw[1] = raw[1], raw[0]
    k = fits[0][1]['k']
    mo = np.stack([r * k for r in raw])

    # ---- who the head is: the same offsets on everything on it
    whole = lambda n: sum(b.target(n.format(e=e)) for e in 'lr') if '{e}' in n else b.target(n)
    eth = [sum(b.target(f'macrodetails/{e}-{g}-young') for g in ('female', 'male')) / 2 for e in ('african', 'asian', 'caucasian')]
    mean3 = sum(eth) / 3
    on_head = np.clip(1 - sum(b.weight(n) for n in ('spine', 'root', 'pelvis', 'clavicle', 'breast', 'neck', 'shoulder01', 'upperarm', 'lowerarm',
                                                    'upperleg', 'lowerleg', 'wrist', 'metacarpal', 'finger', 'foot', 'toe')), 0, 1)
    skull = np.unique(mh.triangles(b.groups['body'])[:, :, 0])
    skull = skull[on_head[skull] > 0.9]
    who = [e - mean3 for e in eth] + [whole('nose/nose-volume-incr'), whole('nose/nose-scale-vert-incr'), whole('nose/nose-hump-incr'),
           whole('chin/chin-width-incr'), whole('chin/chin-height-incr'), whole('cheek/{e}-cheek-volume-incr'), whole('head/head-fat-incr'),
           whole('mouth/mouth-scale-horiz-incr'), whole('mouth/mouth-lowerlip-volume-incr') + whole('mouth/mouth-upperlip-volume-incr'),
           whole('eyes/{e}-eye-scale-incr'), whole('head/head-scale-horiz-decr'), whole('head/head-age-incr')]
    old = sum(b.target(f'macrodetails/{e}-{g}-old') - b.target(f'macrodetails/{e}-{g}-young') for e in ('african', 'asian', 'caucasian') for g in ('female', 'male')) / 6
    who += [old - old[skull].mean(0), whole('head/head-round'), whole('head/head-square'), whole('head/head-oval'), whole('chin/chin-jaw-drop-incr'),
            whole('chin/chin-bones-incr'), whole('chin/chin-prominent-incr'), whole('cheek/{e}-cheek-bones-incr'), whole('nose/nose-nostrils-width-incr') + whole('nose/nose-width3-incr'),
            whole('nose/nose-point-up'), whole('nose/nose-curve-convex'), whole('nose/nose-scale-depth-incr'), whole('eyes/{e}-eye-corner2-up'), whole('eyes/{e}-eye-eyefold-down'),
            whole('eyes/{e}-eye-trans-out'), whole('eyes/{e}-eye-bag-incr'), whole('mouth/mouth-laugh-lines-in'), whole('mouth/mouth-philtrum-volume-incr'), whole('mouth/mouth-angles-down'),
            whole('head/head-scale-vert-incr')]
    assert len(who) == len(IDENT)
    # (a whole-body target also moves the head up or down: only its shape is wanted)
    who = np.stack([(w - w[skull].mean(0) if i < 3 else w) * on_head[:, None] * k for i, w in enumerate(who)])

    if only == 'body':
        # ---- the body: no feet (always shod), the trunk smoothed to a mannequin's, for it is only ever seen as clothes
        tri = mh.triangles(b.groups['body'])
        w = {k: b.weight(*n) for k, n in dict(
            trunk=('spine', 'root', 'pelvis', 'clavicle', 'breast'), neck=('neck',), arm=('shoulder01', 'upperarm', 'lowerarm'),
            leg=('upperleg', 'lowerleg'), hand=('wrist', 'metacarpal', 'finger'), foot=('foot', 'toe')).items()}
        y = np.mean([p[:, 1] for p in pos], 0)
        T = tri[:, :, 0]
        body_ids = np.unique(T)
        plain = np.clip((w['trunk'] + w['leg']) * 1.2 - 0.1, 0, 1) * np.clip((1.40 - y) / 0.05, 0, 1) * np.clip((y - 0.70) / 0.08, 0, 1)
        pos = [smooth(p, T, plain, 22) for p in pos]
        keep = ~((w['foot'][T] > 0.5).all(1) & (y[T] < 0.075).any(1))
        tri = tri[keep]
        pairs, T = corners(tri)
        V, UV = pairs[:, 0], b.vt[pairs[:, 1]]
        P = [p[V] for p in pos]
        W = {k: x[V] for k, x in w.items()}
        face = np.clip(1 - sum(W.values()), 0, 1)
        seam = np.bincount(V, minlength=b.n)[V] > 1
        # what matters most to the eye keeps its triangles: the face's front, then the hands
        yy, zz = y[V], np.mean([p[:, 2] for p in P], 0)
        front = face * np.clip(zz / 0.06, 0, 1)
        imp = 1 + 240 * front + 24 * face + 10 * W['hand'] + 3 * W['neck']
        # the lips and the lids most of all: thinned apart, two that touch leave a slit between them
        fx, fy = (UV[:, 0] - FACE_BOX[0]) / (FACE_BOX[2] - FACE_BOX[0]), 1 - (UV[:, 1] - FACE_BOX[1]) / (FACE_BOX[3] - FACE_BOX[1])
        spot = lambda at, size: np.exp(-((fx - at[0]) / size[0]) ** 2 - ((fy - at[1]) / size[1]) ** 2)
        fine = spot((0.787, 0.512), (0.032, 0.105)) + 0.8 * spot((0.715, 0.512), (0.018, 0.045)) + spot((0.545, 0.445), (0.026, 0.050)) + spot((0.545, 0.579), (0.026, 0.050))
        imp = imp + 1500 * np.clip(fine * 1.6 - 0.3, 0, 1) * (front > 0.2)
        inner = (UV[:, 0] < 0.6) & (face > 0.9)   # the mouth's inside, the eye sockets' backs
        imp[inner] = 0.3
        # where the lips meet: the lower one's points (the jaw takes them along) and the upper one's within 3 mm of each other never go, at any level,
        # or a level's two lips are two different lines with a slit between them
        near_mouth = (np.hypot((fx - 0.787) / 0.05, (fy - 0.512) / 0.13) < 1) & (front > 0.2)
        falls = -mo[2][V][:, 1]
        low, up = (np.nonzero(near_mouth & k)[0] for k in (falls > 0.45 * falls[near_mouth].max(), falls <= 0.45 * falls[near_mouth].max()))
        far = np.linalg.norm(P[0][low][:, None] - P[0][up][None], axis=2)
        meet = np.zeros(len(V), bool)
        # (pairs 4 mm apart are enough, from the middle out and alike on both sides)
        have = []
        for i in sorted(np.nonzero(far.min(1) < 0.003)[0], key=lambda i: (round(abs(P[0][low[i]][0]), 4), -P[0][low[i]][2])):
            x = P[0][low[i]][0]
            if all(abs(x - h) > 0.004 for h in have):
                have.append(x)
                meet[low[i]] = meet[up[far[i].argmin()]] = True
        mean = np.mean(P, 0)
        # an open seam in the pictures' layout is not an open edge of the body: weld for the simplifier, split again after
        first = np.zeros(b.n, int); first[V[::-1]] = np.arange(len(V))[::-1]
        weld = first[V]
        lods = simplify(mean, weld[T], BODY_LODS, imp, np.bincount(weld, meet, len(V)) > 0, even=2.0, extra=(P[0], P[2]))
        # each corner takes the copy whose place on the picture is nearest the triangle's others
        copies = {}
        for i, a in enumerate(weld):
            copies.setdefault(int(a), []).append(i)
        split = {a: c for a, c in copies.items() if len(c) > 1}

        def unweld(t):
            t = t.copy()
            for f in np.nonzero(np.isin(t, list(split)).any(1))[0]:
                fixed = [c for c in t[f] if int(c) not in split]
                ref = UV[fixed].mean(0) if fixed else UV[t[f][0]]
                for k in range(3):
                    if int(t[f, k]) in split:
                        c = split[int(t[f, k])]
                        t[f, k] = c[int(np.argmin(((UV[c] - ref) ** 2).sum(1)))]
            return t
        lods = [unweld(t) for t in lods]
        say('lips', int(meet.sum()), 'points kept')
        used = np.unique(np.concatenate(lods))
        # the far levels' vertices first, so that a level is a run of the arrays from 0
        rank = np.full(len(V), 9)
        for i, t in reversed(list(enumerate(lods))):
            rank[np.unique(t)] = np.minimum(rank[np.unique(t)], 9 - (i + 1))
        used = used[np.argsort(rank[used], kind='stable')]
        new = np.full(len(V), -1); new[used] = np.arange(len(used))
        full_n = [mh.normals(p, mh.triangles(b.groups['body'])[:, :, 0])[V] for p in pos]
        say('body', [len(t) for t in lods], 'vertices', len(used))
        for i, t in enumerate(lods):
            pk.add(f'body.tri{i}', new[t], '<u2')
        pk.add('body.pos', np.stack([p[used] for p in P]), '<f4')
        pk.add('body.nrm', np.stack([x[used] for x in full_n]), '<f2')
        box = np.array(FACE_BOX)
        pk.add('body.uv', (UV[used] - box[:2]) / (box[2:] - box[:2]), '<f4')
        pk.add('body.w', np.stack([W['trunk'], W['neck'], W['arm'], W['leg'], W['hand'], W['foot'], face], 1)[used], '<f2')
        pk.add('body.inner', inner[used], '|u1')

        # ---- fingers: which one, and how far along it (0 its root joint, 1, 2, 3 the tip)
        fing = np.zeros((len(used), 2), np.float32); fing[:, 0] = -1
        joints = np.zeros((5, 2, 5, 4, 3), np.float32)
        for sidx, (s, L) in enumerate((('l', '.L'), ('r', '.R'))):
            for f in range(1, 6):
                fw = sum(b.weight(f'finger{f}-{k}{L}') for k in (1, 2, 3))[V][used]
                for bi in range(5):
                    m = fits[bi][1]['side'][s]['hand']
                    for k in range(4):
                        joints[bi, sidx, f - 1, k] = m[0] @ b.joint(shapes[bi], f'{s}-finger-{f}-{k + 1}') + m[1]
                on = np.nonzero(fw > 0.5)[0]
                j = joints[0, sidx, f - 1].astype(float)
                p = P[0][used][on]
                best, at = np.full(len(on), 1e9), np.zeros(len(on))
                for k in range(3):
                    d = j[k + 1] - j[k]
                    t = (p - j[k]) @ d / (d @ d)
                    tc = np.clip(t, 0 if k else -1, 1 if k < 2 else 1.6)
                    dist = np.linalg.norm(p - j[k] - tc[:, None] * d, axis=1)
                    nearer = dist < best
                    best[nearer], at[nearer] = dist[nearer], k + tc[nearer]
                fing[on, 0], fing[on, 1] = sidx * 5 + f - 1, at
        pk.add('body.finger', fing, '<f4')
        pk.add('hand.joints', joints, '<f4')
        pk.add('body.morph', mo[:, V[used]], '<f2')
        pk.add('body.ident', who[:, V[used]], '<f2')
        pk.add('ident.names', json.dumps(IDENT).encode())
        say('ident', [round(float(np.abs(w).max()) * 1000, 1) for w in who], 'mm')
        # ---- what sits on the head, in a woman's and a man's size: eyes, teeth, brows, lashes, hair
        eye = {}

        def helper(name):
            t = mh.triangles(b.groups[name])
            pr, tt = corners(t)
            return pr, tt
        for bi, tag in ((0, 'f'), (2, 'm')):
            for nm, grp in (('eye_l', 'helper-r-eye'), ('eye_r', 'helper-l-eye'), ('teeth', 'helper-upper-teeth')):
                pr, tt = helper(grp)
                p = fits[bi][1]['head'](shapes[bi])[pr[:, 0]]
                if bi == 0:
                    pk.add(f'{nm}.tri', tt, '<u2')
                    pk.add(f'{nm}.ident', who[:, pr[:, 0]], '<f2')
                    pk.add(f'{nm}.morph', mo[:, pr[:, 0]], '<f2')
                pk.add(f'{nm}.pos.{tag}', p, '<f4')
                pk.add(f'{nm}.nrm.{tag}', mh.normals(p, tt), '<f4')

    folder = src + '/sys/'
    H = lambda bi: fits[bi][1]['head']

    def card(path, name, lods_):
        f = mh.Fitted(src + '/' + os.path.dirname(path), os.path.basename(path))
        pr, tt = corners(mh.triangles(f.faces))
        ps = [H(bi)(f.on(shapes[bi]))[pr[:, 0]] for bi in (0, 2)]
        uv = f.vt[pr[:, 1]]
        ns = [mh.normals(H(bi)(f.on(shapes[bi])), mh.triangles(f.faces)[:, :, 0])[pr[:, 0]] for bi in (0, 2)]
        if name == 'hair.bun':
            tt, bun, add, lock, near, dirs = knot(ps, tt, uv)
            ls = [np.concatenate([x, bun]) for x in simplify(ps[0], tt, [int(x * 0.6) for x in lods_], None, None, extra=(ps[1],))]
            ps, uv, pr = [np.concatenate([p, a]) for p, a in zip(ps, add)], np.concatenate([uv, lock]), np.concatenate([pr, pr[near]])
            ns = [np.concatenate([x, dirs]) for x in ns]
        else:
            ls = simplify(ps[0], tt, [x for x in lods_], None, None, extra=(ps[1],)) if lods_ else [tt]
        us = np.unique(np.concatenate(ls))
        nn = np.full(len(pr), -1); nn[us] = np.arange(len(us))
        for i, t in enumerate(ls):
            pk.add(f'{name}.tri{i}', nn[t], '<u2')
        for tag, p, n in zip('fm', ps, ns):
            pk.add(f'{name}.pos.{tag}', p[us], '<f4')
            pk.add(f'{name}.nrm.{tag}', n[us], '<f2')
        pk.add(f'{name}.uv', uv[us], '<f4')
        # what of the head's moves it follows (brows and lashes ride on the face)
        base = f.idx[pr[us, 0]]
        ride = lambda rows: np.stack([(m[base] * f.w[pr[us, 0]][:, :, None]).sum(1) for m in rows])
        if not name.startswith('hair.'):
            pk.add(f'{name}.morph', ride(mo), '<f2')
        pk.add(f'{name}.ident', ride(who), '<f2')
        return f, [len(t) for t in ls], len(us)

    if only == 'body':
        say('lashes', card('sys/eyelashes/eyelashes01/eyelashes01', 'lash', None)[1:])
        alpha = lambda p, size: Image.open(folder + p).convert('RGBA').resize(size, Image.LANCZOS)
        pk.add('tex.lash', webp(alpha('eyelashes/eyelashes01/eyelashes01.png', (512, 512)), 90))

    if only.startswith('hair.'):
        path, name = next(x for x in HAIR if x[1] == only[5:])
        f, ts, n = card(path, 'hair.' + name, HAIR_LODS)
        im = np.asarray(Image.open(f.picture).convert('RGBA').resize((1024, 1024), Image.LANCZOS)).astype(float)
        a = im[..., 3:] / 255
        lum = im[..., :3].mean(2, keepdims=True)
        m = (lum * a).sum() / max(a.sum(), 1)
        lum = np.clip(lum / m * 110, 0, 255)   # the strands' light and dark round one mean: the game gives the colour
        lum = np.where(a > 0.02, lum, 110)
        im = np.concatenate([lum, lum, lum, a * 255], 2).astype(np.uint8)
        pk.add(f'tex.hair.{name}', webp(Image.fromarray(im, 'RGBA'), 82))
        say('hair', name, ts, n)

    if only.startswith('shoe.'):
        path, name = next(x for x in SHOES if x[1] == only[5:])
        f = mh.Fitted(src + '/' + os.path.dirname(path), os.path.basename(path))
        pr, tt = corners(mh.triangles(f.faces))
        sh = f.on(shapes[2])
        L = fits[2][1]['side']
        right = (sh[:, 0] > 0)[:, None]
        by = lambda m: np.where(right, sh @ L['l'][m][0].T + L['l'][m][1], sh @ L['r'][m][0].T + L['r'][m][1])
        q = by('foot')
        # a boot's shaft goes up the leg
        shaft = np.clip((q[:, 1:2] - fit.RIG['ankle'][1]) / 0.07, 0, 1)
        q = q * (1 - shaft) + by('leg2') * shaft
        # the sole on the ground at its own thickness, the foot in it a little higher
        sole, low, ankle = SOLES.get(name, 0.018), q[:, 1].min(), fit.RIG['ankle'][1]
        q[:, 1] = np.where(q[:, 1] < 0, sole * (q[:, 1] - low) / -low if low < -0.004 else q[:, 1] - low,
                           np.where(q[:, 1] < ankle, sole + q[:, 1] * (ankle + 0.012 - sole) / ankle, q[:, 1] + 0.012 * np.clip((ankle + 0.1 - q[:, 1]) / 0.1, 0, 1)))
        nrm = mh.normals(q, mh.triangles(f.faces)[:, :, 0])[pr[:, 0]]
        # welded for the simplifier, or every seam of its picture would hold its triangles
        fst = np.zeros(len(q), int); fst[pr[::-1, 0]] = np.arange(len(pr))[::-1]
        ls = simplify(q[pr[:, 0]], fst[pr[:, 0]][tt], SHOE_LODS)
        us = np.unique(np.concatenate(ls))
        nn = np.full(len(pr), -1); nn[us] = np.arange(len(us))
        for i, t in enumerate(ls):
            pk.add(f'shoe.{name}.tri{i}', nn[t], '<u2')
        pk.add(f'shoe.{name}.pos', q[pr[us, 0]], '<f4')
        pk.add(f'shoe.{name}.nrm', nrm[us], '<f2')
        im = np.asarray(Image.open(f.picture).convert('L')).astype(float)
        uv = f.vt[pr[us, 1]] % 1
        # its light and dark, a value a vertex: seams, stripes and the sole's edge, without a picture of its own
        px = im[np.clip(((1 - uv[:, 1]) * im.shape[0]).astype(int), 0, im.shape[0] - 1), np.clip((uv[:, 0] * im.shape[1]).astype(int), 0, im.shape[1] - 1)]
        pk.add(f'shoe.{name}.lum', np.clip(px / max(np.median(px), 1), 0, 2), '<f4')
        say('shoe', name, [len(t) for t in ls], len(us), q.min(0).round(3), q.max(0).round(3))

    if only == 'brows':
        # ---- each brow's card laid flat on the face's picture: soft at every distance, and it moves with the skin it grows from
        at = np.full((b.n, 2), np.nan)
        c = np.array([q for f in b.groups['body'] for q in f])
        at[c[:, 0]] = b.vt[c[:, 1]]
        box = np.array(FACE_BOX)
        at = (at - box[:2]) / (box[2:] - box[:2])
        at[:, 1] = 1 - at[:, 1]
        W, H = 256, 1024
        for i, n in enumerate(BROWS):
            f = mh.Fitted(f'{folder}eyebrows/eyebrow{n}', f'eyebrow{n}')
            pic = np.asarray(Image.open(f.picture).convert('RGBA')).astype(float)[..., 3] / 255
            uv = (at[f.idx] * f.w[:, :, None]).sum(1)
            uv = (uv - BROW_BOX[:2]) / (np.array(BROW_BOX[2:]) - BROW_BOX[:2]) * (W * 2, H * 2)
            big = np.zeros((H * 2, W * 2))
            for t in mh.triangles(f.faces):
                q, e = uv[t[:, 0]], f.vt[t[:, 1]] * (1, -1) + (0, 1)
                lo, hi = np.maximum(np.floor(q.min(0)).astype(int), 0), np.minimum(np.ceil(q.max(0)).astype(int) + 1, (W * 2, H * 2))
                if (hi <= lo).any():
                    continue
                gx, gy = np.meshgrid(np.arange(lo[0], hi[0]) + 0.5, np.arange(lo[1], hi[1]) + 0.5)
                m = np.linalg.inv(np.array([[*x, 1] for x in q]).T)
                k = np.einsum('ij,jyx->iyx', m, np.stack([gx, gy, np.ones_like(gx)]))
                inside = (k > -1e-6).all(0)
                x, y = [np.clip((np.tensordot(e[:, a], k, 1) * pic.shape[1 - a]).astype(int), 0, pic.shape[1 - a] - 1) for a in (0, 1)]
                part_ = big[lo[1]:hi[1], lo[0]:hi[0]]
                np.maximum(part_, np.where(inside, pic[y, x], 0), out=part_)
            small = big.reshape(H, 2, W, 2).mean((1, 3))
            ys, xs = np.nonzero(small > 0.1)
            say('brow', n, 'in its box', (xs.min() / W).round(2), (ys.min() / H).round(2), (xs.max() / W).round(2), (ys.max() / H).round(2))
            pk.add(f'tex.brow{i}', webp(Image.fromarray((small * 255).astype(np.uint8)).convert('RGB'), 85))

    if only == 'faces':
        # ---- the faces' pictures: the head's part of the sheet only
        for i, n in enumerate(FACES):
            im = Image.open(f'{folder}skins/{n}.png').convert('RGB')
            S = im.size[0]
            u0, v0, u1, v1 = FACE_BOX
            pk.add(f'tex.face{i}', webp(im.crop((int(u0 * S), int((1 - v1) * S), int(u1 * S), int((1 - v0) * S))).resize(FACE_SIZE, Image.LANCZOS), 88))
    return pk


def main(src, out, only=()):
    os.makedirs(src + '/cache', exist_ok=True)
    names = ['body', 'faces', 'brows'] + ['hair.' + n for _, n in HAIR] + ['shoe.' + n for _, n in SHOES]
    kept = lambda n: f'{src}/cache/part_{n}.bin'
    todo = [n for n in names if (n in only or 'all' in only) or not os.path.exists(kept(n))]
    with concurrent.futures.ProcessPoolExecutor(4) as pool:
        for log in pool.map(made, [(src, n, kept(n)) for n in todo]):
            print('\n'.join(log), flush=True)
    pk = Pack()
    for n in names:
        with open(kept(n), 'rb') as f:
            head, raw = json.loads(f.readline()), f.read()
        for k, (kind, shape, at) in head.items():
            pk.head[k] = [kind, shape, at + pk.at]
        pk.blobs.append(raw)
        pk.at += len(raw)
    pk.add('hair.names', json.dumps([n for _, n in HAIR]).encode())
    pk.write(out)
    print('written', os.path.getsize(out) >> 10, 'KB')


def made(job):
    src, name, path = job
    pk = part(src, name)
    with open(path + '.new', 'wb') as f:
        f.write(json.dumps(pk.head).encode() + b'\n' + b''.join(pk.blobs))
    os.replace(path + '.new', path)
    return pk.log


if __name__ == '__main__':
    main(sys.argv[1], sys.argv[2], sys.argv[3:])
