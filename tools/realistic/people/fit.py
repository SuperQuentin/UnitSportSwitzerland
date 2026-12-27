"""The five builds of MakeHuman's base (#309), fitted to the game's standing rest rig (HumanMeshBuilder.RigFor's standing row).

Author space: metres, +Z forward, +X the rig's R side (the viewer's right when it faces away), feet on y = 0.
MakeHuman's +X side is its left ("l"); it is our +X ("R") side: only the names differ, the figure is symmetric.
"""
import numpy as np

# HumanMeshBuilder.RigFor(Standing), the +X side
RIG = dict(head_top=(0, 1.780, 0), head_base=(0, 1.590, 0), neck=(0, 1.525, 0), chest=(0, 1.345, 0), waist=(0, 1.090, 0), hip=(0, 0.965, 0),
           shoulder=(0.180, 1.445, 0), elbow=(0.205, 1.175, 0.015), wrist=(0.215, 0.930, 0.030),
           hipj=(0.090, 0.935, 0), knee=(0.095, 0.500, 0.010), ankle=(0.098, 0.085, 0), toe=(0.098, 0.040, 0.145))
RIG = {k: np.array(v, float) for k, v in RIG.items()}

ETHNIC = ('african', 'asian', 'caucasian')
U = 'macrodetails/universal-{g}-young-{m}muscle-{w}weight'


def build_shapes(b):
    """BodyBuild's order: Slim, Curvy, Broad, Lean, Stocky. All adults (MakeHuman's 'young' is 25 years old)."""
    def of(g, mix):
        s = b.v + sum(b.target(f'macrodetails/{e}-{g}-young') for e in ETHNIC) / 3
        for (m, w), k in mix.items():
            s = s + k * b.target(U.format(g=g, m=m, w=w))
        return s
    a = 'average'
    return [
        of('female', {(a, a): 0.30, (a, 'min'): 0.70}),
        of('female', {(a, a): 0.45, (a, 'max'): 0.55}),
        of('male', {(a, a): 0.20, ('max', a): 0.80}),
        of('male', {(a, a): 0.30, (a, 'min'): 0.70}),
        of('male', {(a, a): 0.15, (a, 'max'): 0.85}),
    ]


def rot_between(a, b):
    a, b = a / np.linalg.norm(a), b / np.linalg.norm(b)
    v, c = np.cross(a, b), float(a @ b)
    k = np.array([[0, -v[2], v[1]], [v[2], 0, -v[0]], [-v[1], v[0], 0]])
    return np.eye(3) + k + k @ k / (1 + c)


def half(r):
    """Half of a rotation."""
    ang = np.arccos(np.clip((np.trace(r) - 1) / 2, -1, 1))
    if ang < 1e-5:
        return np.eye(3)
    ax = np.array([r[2, 1] - r[1, 2], r[0, 2] - r[2, 0], r[1, 0] - r[0, 1]]) / (2 * np.sin(ang))
    k = np.array([[0, -ax[2], ax[1]], [ax[2], 0, -ax[0]], [-ax[1], ax[0], 0]])
    a = ang / 2
    return np.eye(3) + np.sin(a) * k + (1 - np.cos(a)) * k @ k


def segment(a, b, A, B, k, r=None):
    """The map taking the bone a-b to A-B: turned, k times as thick, as long as A-B. As (matrix, offset)."""
    if r is None:
        r = rot_between(b - a, B - A)
    d = (B - A) / np.linalg.norm(B - A)
    along = np.linalg.norm(B - A) / np.linalg.norm(b - a) / k
    m = (np.eye(3) + (along - 1) * np.outer(d, d)) @ r * k
    return m, A - m @ a


def fit(b, shape, build):
    """The shape standing as the rest rig stands, and the maps its parts were moved by."""
    j = lambda n: b.joint(shape, n)
    body = np.array(sorted({c[0] for f in b.groups['body'] for c in f}))
    lo, hi = shape[body, 1].min(), shape[body, 1].max()
    male = build >= 2
    tall = 1.822 if male else 1.800
    k = tall / (hi - lo)
    # trunk: heights through the landmarks, widths and depths by k, the spine over the rig's
    neck_y, sh_y = j('neck')[1], j('l-shoulder')[1]
    ys = np.array([lo, j('l-upper-leg')[1], j('spine-3')[1], sh_y, neck_y, hi])
    Y = np.array([0.0, RIG['hipj'][1], 1.120, RIG['shoulder'][1] + 0.006, 1.545, tall])
    z0 = j('l-shoulder')[2] * 0.5 + j('l-upper-leg')[2] * 0.5

    def trunk(p):
        o = np.empty_like(p)
        o[:, 0], o[:, 1], o[:, 2] = p[:, 0] * k, np.interp(p[:, 1], ys, Y), (p[:, 2] - z0) * k
        # the hips: the leg joints are 9 cm from the middle on the rig
        return o
    head_drop = tall - hi * k
    zh = j('head')[2]

    def head(p):
        o = p * k
        o[:, 1] += head_drop
        o[:, 2] = (p[:, 2] - zh) * k + 0.008
        return o

    side = {}
    for s, sx in (('l', 1.0), ('r', -1.0)):
        S = lambda n: RIG[n] * np.array([sx, 1, 1])
        sh, el, wr = j(f'{s}-shoulder'), j(f'{s}-elbow'), j(f'{s}-hand')
        up = segment(sh, el, S('shoulder'), S('elbow'), k)
        lowmin = rot_between(wr - el, S('wrist') - S('elbow'))
        # the hand: palm to the body, thumb forward, straight on from the forearm (HandFrameOf)
        d = (S('wrist') - S('elbow')) / np.linalg.norm(S('wrist') - S('elbow'))
        inward = np.array([-sx, 0, 0]); inward = inward - d * (inward @ d); inward /= np.linalg.norm(inward)
        thumb = np.cross(d, inward) * -sx
        along = j(f'{s}-finger-3-1') - wr; along /= np.linalg.norm(along)
        th = j(f'{s}-finger-2-1') - j(f'{s}-finger-5-1'); th -= along * (th @ along); th /= np.linalg.norm(th)
        A = np.stack([th, along, np.cross(th, along)], 1)
        B = np.stack([thumb, d, np.cross(thumb, d)], 1)
        rh = B @ A.T
        twist = rh @ lowmin.T
        low1 = segment(el, wr, S('elbow'), S('wrist'), k, lowmin)
        low2 = segment(el, wr, S('elbow'), S('wrist'), k, half(twist) @ lowmin)
        hk = 1.0 * k
        hand = (rh * hk, S('wrist') - rh * hk @ wr)
        hp, kn, an = j(f'{s}-upper-leg'), j(f'{s}-knee'), j(f'{s}-ankle')
        leg1 = segment(hp, kn, S('hipj'), S('knee'), k)
        leg2 = segment(kn, an, S('knee'), S('ankle'), k)
        # the foot flat on the ground, straight ahead
        f = j(f'{s}-foot-2') - an; f[1] = 0; f /= np.linalg.norm(f)
        yaw = rot_between(f, np.array([0.02 * sx, 0, 1.0]))
        fm = yaw * k
        fm[1] *= RIG['ankle'][1] / ((an[1] - lo) * k)
        foot = (fm, S('ankle') - fm @ an)
        side[s] = dict(up=up, low1=low1, low2=low2, hand=hand, leg1=leg1, leg2=leg2, foot=foot)

    out = np.zeros_like(shape)
    total = np.zeros(b.n)

    def add(w, p):
        nonlocal out, total
        out += w[:, None] * p
        total += w
    for s, L in (('l', '.L'), ('r', '.R')):
        w = lambda *n: sum(b.weight(x + L) for x in n)
        m = side[s]
        for keys, names in (('up', ('shoulder01', 'upperarm01', 'upperarm02')), ('low1', ('lowerarm01',)), ('low2', ('lowerarm02',)),
                            ('leg1', ('upperleg01', 'upperleg02')), ('leg2', ('lowerleg01', 'lowerleg02'))):
            add(w(*names), shape @ m[keys][0].T + m[keys][1])
        add(sum(b.weight(x) for x in b.weights_names(L, ('wrist', 'metacarpal', 'finger'))), shape @ m['hand'][0].T + m['hand'][1])
        add(sum(b.weight(x) for x in b.weights_names(L, ('foot', 'toe'))), shape @ m['foot'][0].T + m['foot'][1])
    tr = b.weight('spine', 'root', 'pelvis', 'clavicle', 'breast')
    add(tr, trunk(shape))
    nk = b.weight('neck')
    add(nk, 0.5 * trunk(shape) + 0.5 * head(shape))
    rest = np.clip(1 - total, 0, 1)   # the head, the face, and what carries no weight (the helpers: moved with what they sit on by the caller)
    add(rest, head(shape))
    return out / np.maximum(total, 1e-9)[:, None], dict(k=k, side=side, head=head, trunk=trunk)
