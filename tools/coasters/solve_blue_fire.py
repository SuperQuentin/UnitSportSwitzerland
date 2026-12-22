#!/usr/bin/env python3
"""Solves Blue Fire's 3D heartline from its real plan (#2585, docs/notes/world/coasters.md).

OpenStreetMap has the circuit in plan only. The heights are found by least squares: the rails stay on the
mapped plan, the two published heights and the length are met, and the force a rider feels changes as slowly as
it can and stays under the published maximum, at the speeds the train really has there. The bank then follows
that force, so what is left sideways is small. Heights between the published ones are therefore a reconstruction.

  python tools/coasters/solve_blue_fire.py [out.tsv] [out.png --plot]      (numpy; ~20 s)
"""
import os, sys
os.environ.setdefault('OPENBLAS_NUM_THREADS', '1')   # many small systems
import numpy as np
np.seterr(all='raise', under='ignore')
HERE = os.path.dirname(os.path.abspath(__file__))
G = 9.81
HEART = 1.15          # rails' centre to the rider's chest, m
LENGTH = 1056.0
MU, DRAG = 0.006, 1.8e-4   # rolling friction per load, air drag per metre (as CoasterTrain)
TOP, LOOP = 38.0, 32.0
TRAIN = 14.0
CORKS = ((453.0, 15.0), (543.0, 14.0))     # the twisted horseshoe's two inversions: plan distance, rail height
ROLL = (706.0, 730.0)                       # the heartline roll, one whole turn on purpose
HANG = 0.5                                  # what is felt through it, g: a low arch, half way to weightless

plan = np.loadtxt(os.path.join(HERE, 'blue_fire_plan.csv'), delimiter=',', comments='#', skiprows=3)
Q = np.vstack([plan, plan[:1]])
qs = np.r_[0, np.cumsum(np.hypot(*np.diff(Q, axis=0).T))]
PLAN = qs[-1]
# the plan rounded: OSM's corners are drawn with a few points
_f = np.linspace(0, PLAN, int(PLAN * 2), endpoint=False)
def _smooth(a, sigma):
    k = np.arange(-20, 21); w = np.exp(-.5 * (k * .5 / sigma) ** 2); w /= w.sum()
    return sum(w[j] * np.roll(a, k[j]) for j in range(len(k)))
QX, QY = (np.interp(_f, qs, Q[:, i]) for i in (0, 1))
_loop = (_f > 200) & (_f < 262)
QX, QY = np.where(_loop, QX, _smooth(QX, 2.5)), np.where(_loop, QY, _smooth(QY, 2.5))

# plan distance -> rail height, first guess (the elements in order; the loop is laid on its own)
KNOTS = [(0, 2.5), (77, 2.5), (92, 9), (127, 38), (158, 11), (176, 3), (212, 2.2), (244, 3), (285, 17), (318, 9), (350, 15.5), (363, 17),
         (414, 17), (434, 5), (453, 15), (475, 9), (497, 7.5), (520, 9.5), (543, 14), (562, 5.5), (573, 4), (590, 5), (608, 10.5),
         (628, 3), (655, 5), (690, 4), (716, 7), (738, 6), (760, 8), (785, 4.5), (851, 4.5), (884, 2.5), (957.2, 2.5)]
L0, L1 = 212.0, 249.0   # the loop's bottom, in and out, in plan metres

def initial():
    """Dense first guess: the plan with the knots' heights, a teardrop where the loop is."""
    kx, kz = np.array(KNOTS).T
    m = np.gradient(kz, kx); m[1:-1] = np.where((np.diff(kz)[:-1] * np.diff(kz)[1:]) <= 0, 0, m[1:-1])
    def height(s):
        i = np.clip(np.searchsorted(kx, s, 'right') - 1, 0, len(kx) - 2); h = kx[i + 1] - kx[i]; t = (s - kx[i]) / h
        return (2*t**3-3*t**2+1)*kz[i] + (t**3-2*t**2+t)*h*m[i] + (-2*t**3+3*t**2)*kz[i+1] + (t**3-t**2)*h*m[i+1]
    at = lambda s: np.array([np.interp(s, _f, QX), np.interp(s, _f, QY)]).T
    a = np.arange(0, L0, 1.); b = np.arange(L1, PLAN, 1.)
    A = np.c_[at(a), height(a)]; B = np.c_[at(b), height(b)]
    p0, p1 = A[-1], B[0]; d = B[3, :2] - A[-4, :2]; d /= np.hypot(*d)
    # curvature from the heights: tight on top, wide at the foot
    th = np.linspace(0, 2 * np.pi, 400); r = 1 / (0.045 + 0.055 * np.sin(th / 2) ** 2)
    u = np.cumsum(np.cos(th) * r) * (th[1]); z = np.cumsum(np.sin(th) * r) * th[1]
    k = (LOOP - 2.3) / z.max(); u, z, w = u * k, z * k, np.linspace(0, 1, 400)
    base = p0[:2] * (1 - w)[:, None] + p1[:2] * w[:, None]
    C = np.c_[base + np.outer(u - u[-1] * w, d), p0[2] * (1 - w) + p1[2] * w + z]
    return np.vstack([A, C, B]), len(A), len(A) + len(C)

def resample(P, n):
    R = np.vstack([P, P[:1]]); s = np.r_[0, np.cumsum(np.linalg.norm(np.diff(R, axis=0), axis=1))]
    t = np.linspace(0, s[-1], n, endpoint=False)
    return np.c_[[np.interp(t, s, R[:, i]) for i in range(3)]].T

N = 528
HEARTLINE = 1026.0    # the chest's path is shorter than the rails, which go round the outside
ds = HEARTLINE / N
dense, _, _ = initial()
P = resample(dense, N); P[:, 2] += HEART
roll = lambda a, k: np.roll(a, -k, axis=0)

def banded(H, g, b):
    """Solves H x = g, H symmetric with nothing further than b off the diagonal: blocks of b eliminated in order."""
    n = len(g); at = list(range(0, n, b)) + [n]; at = at[:-1] if at[-1] == at[-2] else at; k = len(at) - 1
    D, y = [], []
    for i in range(k):
        A = H[at[i]:at[i+1], at[i]:at[i+1]].copy(); c = g[at[i]:at[i+1]].copy()
        if i:
            L = H[at[i]:at[i+1], at[i-1]:at[i]]; X = np.linalg.solve(D[-1], np.c_[L.T, y[-1]]); A -= L @ X[:, :-1]; c -= L @ X[:, -1]
        D.append(A); y.append(c)
    x = np.zeros(n)
    for i in range(k - 1, -1, -1):
        c = y[i] if i == k - 1 else y[i] - H[at[i]:at[i+1], at[i+1]:at[i+2]] @ x[at[i+1]:at[i+2]]
        x[at[i]:at[i+1]] = np.linalg.solve(D[i], c)
    return x

def correspond(P, up, guess):
    """Each node's plan distance: the nearest mapped point near the last guess, going forward."""
    R = P[:, :2] - HEART * up[:, :2]; out = np.empty(N)
    for i in range(N):
        d = (_f - guess[i] + PLAN / 2) % PLAN - PLAN / 2
        k = np.where(np.abs(d) < 9)[0]
        out[i] = _f[k[np.argmin((QX[k] - R[i, 0]) ** 2 + (QY[k] - R[i, 1]) ** 2 + .01 * d[k] ** 2)]]
    return out

def sections(ps):
    s = lambda a, b: (ps >= a) & (ps < b)
    return dict(launch=s(0, 74), block=s(378, 404), brakes=s(794, 846), station=s(852, 882), slow=s(846, 958), loop=s(203, 252))

def speeds(P, ps, F):
    """v^2 by energy, the height averaged over the train; pushed or held where the ride is."""
    sec = sections(ps); w = int(round(TRAIN / ds / 2)); zb = np.mean([np.roll(P[:, 2], k) for k in range(-w, w + 1)], axis=0)
    v2 = np.empty(N); e = None; start = int(np.argmin(np.abs(ps - 14)))
    e = 1.0 + G * zb[start]
    load = np.linalg.norm(F, axis=1)
    for j in range(N):
        i = (start + j) % N
        v = 2 * (e - G * zb[i])
        if sec['slow'][i] or (ps[i] < 14): v = 9.0; e = v / 2 + G * zb[i]
        if sec['launch'][i] and 14 <= ps[i] < 62: e += min(11.2 * ds, max(0, (27.78 ** 2 - v) / 2 + (MU * load[i] + DRAG * v) * ds))
        if sec['block'][i] and v > 81: e -= min(7.0 * ds, (v - 81) / 2)
        if sec['brakes'][i] and v > 9: e -= min(9.0 * ds, (v - 9) / 2)
        e -= (MU * load[i] + DRAG * max(v, 0)) * ds
        v2[i] = max(v, 6.0)
    return v2

def felt(P, v2):
    k = (roll(P, 1) - 2 * P + roll(P, -1)) / ds ** 2
    T = roll(P, 1) - roll(P, -1); T = T / np.linalg.norm(T, axis=1)[:, None]
    F = v2[:, None] * k - G * T * T[:, 2:3]; F[:, 2] += G
    return F, T

_i = np.eye(N); _d2 = np.diff(_i, 2, axis=0); _d3 = np.diff(_i, 3, axis=0)
STIFF = 3 * _d2.T @ _d2 + 25 * _d3.T @ _d3

def inverted(ps): return ((ps > 203) & (ps < 252)) | np.any([np.abs(ps - c) < 16 for c, _ in CORKS], axis=0) | ((ps > ROLL[0] - 6) & (ps < ROLL[1] + 6))

SIDE = 3.                  # against sideways force on the rows at the ends
CAP = 3.5                  # the middle row's most, g: the front and back ones get a little more
CORKG, CORKW = .4, 1.6     # the corkscrews: how firmly turned over, how smoothly
ROWS = 3   # nodes from the middle row to the front and the back ones
def ends(v2): return np.roll(v2, ROWS), np.roll(v2, -ROWS)

def frames(P, rows, T, ps):
    """The rider's up along the track: least sideways force, with the roll rate and its change kept low."""
    # a base frame carried along without twist; the bank is an angle on it
    B = np.empty((N, 3)); b = np.array([0, 0, 1.]) - T[0] * T[0, 2]; B[0] = b / np.linalg.norm(b)
    for i in range(1, N):
        b = B[i-1] - T[i] * (B[i-1] @ T[i]); B[i] = b / np.linalg.norm(b)
    S = np.cross(T, B)          # the base frame's left... of travel is -S? T x B points left for B up
    S = np.cross(B, T)          # right of travel
    # the angle with the least sideways over the front, middle and back rows together (a principal axis: known but for
    # half a turn, which their mean force settles)
    fu, fr = np.array([(F * B).sum(1) for F in rows]) / G, np.array([(F * S).sum(1) for F in rows]) / G
    a, b = 2 * (fu * fr).sum(0), (fu ** 2 - fr ** 2).sum(0); raw = .5 * np.arctan2(a, b); mean = np.arctan2(fr.sum(0), fu.sum(0))
    raw += np.pi * np.round((mean - raw) / np.pi); mag = np.sqrt(np.hypot(a, b) / len(rows))
    flat = np.arctan2(S[:, 2], B[:, 2])   # the angle that is upright
    sec = sections(ps)
    th = np.empty(N); th[0] = flat[0]
    for i in range(1, N):
        d = (raw[i] - th[i-1] + np.pi) % (2 * np.pi) - np.pi
        th[i] = th[i-1] + d * min(1, mag[i] / .5) * .8
    turns = None
    hr0, hr1 = ROLL
    ramp = np.clip((ps - hr0) / (hr1 - hr0), 0, 1); ramp = ramp ** 3 * (10 - 15 * ramp + 6 * ramp ** 2)
    ramp = np.where((ps > hr1) & (np.arange(N) > N // 2), 1, np.where(ps < hr0, 0, ramp))
    over = inverted(ps) | (np.abs(T[:, 2]) > .8)      # where the train may go past 100 degrees
    inroll = (ps > hr0 - 6) & (ps < hr1 + 6)
    th = th + 2 * np.pi * ramp * ROLLWAY
    for it in range(14):
        base = th - 2 * np.pi * ramp * ROLLWAY
        # near weightless the force says nothing: hold on to smoothness; upright on the slow and braking parts
        w = np.where(inroll, 0, np.clip(mag, 0, 1.5)); up = sec['slow'] | (sec['launch'] & (ps < 60)) | ((ps > 386) & (ps < 400)) | sec['brakes']
        c = raw + 2 * np.pi * np.round((base - raw) / (2 * np.pi))
        lean = (c - flat + np.pi) % (2 * np.pi) - np.pi; c = np.where(over, c, c - lean + np.clip(lean, -1.75, 1.75)); neg = mag < .35
        fl = flat + 2 * np.pi * np.round((base - flat) / (2 * np.pi))
        W = np.where(up, 40., np.where(neg, .05, 20 * w ** 2)); W = np.where(inroll, 3., W); C = np.where(up | inroll, fl, c)
        A = np.diag(W) + STIFF
        new = banded(A, W * C, 8) + 2 * np.pi * ramp * ROLLWAY
        done = np.abs(new - th).max() < 1e-3; th = new
        if done: break
    up = B * np.cos(th)[:, None] + S * np.sin(th)[:, None]
    return up, th - flat

ROLLWAY = 1
def solve(rounds=110, log=True):
    global P
    ps = np.linspace(0, PLAN, N, endpoint=False)
    # first correspondence from the dense guess
    dn, a, b = initial(); full = np.r_[np.arange(0, L0, 1.), np.linspace(L0, L1, b - a), np.arange(L1, PLAN, 1.)]
    R = np.vstack([dn, dn[:1]]); s = np.r_[0, np.cumsum(np.linalg.norm(np.diff(R, axis=0), axis=1))]
    ps = np.interp(np.linspace(0, s[-1], N, endpoint=False), s, np.r_[full, PLAN])
    v2 = np.full(N, 200.); F, T = felt(P, v2)
    for _ in range(4): v2 = speeds(P, ps, np.clip(F, -40, 40)); F, T = felt(P, v2)
    up = np.tile([0, 0, 1.], (N, 1)); kx, kz = np.array(KNOTS).T
    for it in range(rounds):
        if it >= 6:
            up, _ = frames(P, [F] + [felt(P, q)[0] for q in ends(v2)], T, ps)
        ps = correspond(P, up, ps) if it % 2 else ps
        sec = sections(ps); straight = sec['launch'] | sec['block'] | sec['brakes'] | sec['station']
        nv2 = speeds(P, ps, np.clip(F, -45, 45)); v2 = .5 * v2 + .5 * nv2
        zlag = P[:, 2].copy(); qx, qy = np.interp(ps, _f, QX), np.interp(ps, _f, QY)
        tq = np.array([np.interp((ps + 1.5) % PLAN, _f, QX) - np.interp((ps - 1.5) % PLAN, _f, QX), np.interp((ps + 1.5) % PLAN, _f, QY) - np.interp((ps - 1.5) % PLAN, _f, QY)])
        tq /= np.maximum(np.hypot(*tq), 1e-6); offx, offy = qx + HEART * up[:, 0], qy + HEART * up[:, 1]
        kn = np.interp(ps, kx, kz); inloop = sec['loop']; rough = max(.0, 1 - it / 45)
        wplan = np.where(inloop | ((ps > 362) & (ps < 418)), .15, .5); wz = np.where(inloop, 0, np.where((ps > 262) & (ps < 330), .12, .03) + .25 * rough); wz = np.where(straight | sec['slow'], 3., wz)
        w3 = np.where(sec['slow'], 6., 1.5)
        crown = (np.argmin(np.abs(ps[:N//2] - 212)) + np.argmin(np.abs(ps[:N//2] - 246))) // 2; crowned = np.exp(-((np.arange(N) - crown) / 5.) ** 2)
        apex = np.zeros(N); goal = np.zeros(N); rail = P[:, 2] - HEART * up[:, 2]
        for lo, hi, want in ((85, 170, TOP), (203, 252, LOOP), *((c - 11, c + 11, z) for c, z in CORKS)):
            k = np.where((ps > lo) & (ps < hi))[0]; j = k[np.argmax(rail[k])] if want != LOOP else crown; apex[j] = 12 if want == LOOP else 3; goal[j] = want + HEART * up[j, 2]
        cork = np.max([np.exp(-((ps - c) / 4.5) ** 2) for c, _ in CORKS], axis=0); twist = np.max([np.abs(ps - c) < 22 for c, _ in CORKS], axis=0) | inloop
        hang = 1.0 * ((ps > ROLL[0]) & (ps < ROLL[1])); wf = np.where(twist, CORKW, 1.6)
        # pairs of track too near each other
        pairs = []
        if it > 10:
            D = np.linalg.norm(P[:, None] - P[None], axis=2); gap = np.abs(np.arange(N)[:, None] - np.arange(N)[None]); gap = np.minimum(gap, N - gap)
            I, J = np.where((D < 5.5) & (gap > 8)); pairs = [(i, j) for i, j in zip(I, J) if i < j]
        cap = 3.6 - (3.6 - CAP) * np.clip((it - 40) / 30, 0, 1)      # lowered once the shape stands
        right = np.cross(T, up) * np.where(it < 12, 0, 1)
        def res(P):
            vv = np.maximum(v2 - 2 * G * (P[:, 2] - zlag), 4.); F, T = felt(P, vv); f = F / G
            rows = [felt(P, np.maximum(q - 2 * G * (P[:, 2] - zlag), 4.))[0] / G for q in ends(v2)]; mag = np.sqrt((f ** 2).sum(1) + 1e-9); d1 = roll(P, 1) - P; curve = roll(P, 1) - 2 * P + roll(P, -1)
            d3 = roll(P, 2) - 3 * roll(P, 1) + 3 * P - roll(P, -1); ddf = roll(f, 1) - 2 * f + roll(f, -1); df = roll(f, 1) - f
            r = P[:, 2] - HEART * up[:, 2]
            return np.c_[8 * (np.linalg.norm(d1, axis=1) - ds), wf[:, None] * ddf, .35 * df, 4 * cork * np.maximum(f[:, 2] + CORKG, 0), 4 * crowned * np.maximum(f[:, 2] + .3, 0), 3 * np.where(inverted(ps), 0, np.maximum(-.02 - f[:, 2], 0)), hang[:, None] * (f - np.array([0, 0, HANG])), 5 * np.maximum(mag - cap, 0), *(SIDE * np.maximum(np.abs((x * right).sum(1)) - .1, 0) for x in rows), *(4 * np.maximum(np.sqrt((x ** 2).sum(1) + 1e-9) - cap - .05, 0) for x in rows), w3[:, None] * d3,
                         (wplan * ((P[:, 0] - offx) * tq[1] - (P[:, 1] - offy) * tq[0])), .03 * ((P[:, 0] - offx) * tq[0] + (P[:, 1] - offy) * tq[1]),
                         wz * (r - kn), apex * (P[:, 2] - goal), 2 * np.maximum(1.6 - r, 0), np.where(straight, 12., 0)[:, None] * curve,
                         1.5 * np.maximum(-.25 - (f * up).sum(1), 0)]
        r0 = res(P); m = r0.shape[1]; H = np.zeros((3 * N, 3 * N)); g = np.zeros(3 * N); eps = 1e-5; span = 7
        J = np.zeros((N, m, span, 3))          # residual row i against node i + (o - 3)
        for c in range(span):
            who = np.arange(N) % span == c; tail = N - N % span
            for ax in range(3):
                X = P.copy(); X[who, ax] += eps; dr = (res(X) - r0) / eps
                for o in range(span):
                    node = (np.arange(N) + o - 3) % N; hit = who[node]
                    J[hit, :, o, ax] = dr[hit]
        # N is not a multiple of the span: the seam (straight launch) would mix two nodes, drop it there
        seam = np.r_[0:4, N-4:N]; J[seam] = 0; r0[seam] = 0
        na = (np.arange(N)[:, None] + np.arange(span) - 3) % N; cols = (3 * na[:, :, None] + np.arange(3)).reshape(N, -1)
        JJ = J.reshape(N, m, -1); g = np.bincount(cols.ravel(), np.einsum('imk,im->ik', JJ, r0).ravel(), 3 * N)
        H = np.bincount((3 * N * cols[:, :, None] + cols[:, None, :]).ravel(), (JJ.transpose(0, 2, 1) @ JJ).ravel(), 9 * N * N).reshape(3 * N, 3 * N)
        for i, j in pairs:
            d = P[i] - P[j]; L = np.linalg.norm(d); n = d / max(L, 1e-3); w = 1.; rr = w * (L - 5.5)
            for x, sx in ((i, 1), (j, -1)): g[3*x:3*x+3] += w * sx * n * rr; H[3*x:3*x+3, 3*x:3*x+3] += 2 * w * w * np.outer(n, n)   # each side on its own: the matrix stays banded
        H[np.diag_indices(3 * N)] += .05 + 3. * rough
        anchor = np.r_[0:4, N-4:N]
        for i in anchor: H[3*i:3*i+3, 3*i:3*i+3] += 100 * np.eye(3); g[3*i:3*i+3] += 100 * (P[i] - np.array([offx[i], offy[i], 2.5 + HEART]))
        step = -banded(H, g, 24).reshape(N, 3); big = np.linalg.norm(step, axis=1).max(); P = P + step * min(1, 1.2 / big) * (1 if it < 60 else max(.1, 1 - (it - 60) / 40))
        F, T = felt(P, v2)
        if log and (it % 10 == 9 or it == rounds - 1):
            print(f'{it+1:3d} cost {(r0**2).sum():9.2f} step {big:6.3f} |F|max {np.linalg.norm(F,axis=1).max()/G:5.2f} len {np.linalg.norm(roll(P,1)-P,axis=1).sum():7.1f} pairs {len(pairs)}', flush=True)
    v2 = speeds(P, ps, F); F, T = felt(P, v2); up, bank = frames(P, [F] + [felt(P, q)[0] for q in ends(v2)], T, ps)
    return P, up, F, T, v2, ps, bank

if __name__ == '__main__':
    P, up, F, T, v2, ps, bank = solve()
    left = np.cross(up, T); fz, fl = (F * up).sum(1) / G, (F * left).sum(1) / G
    rail = P - HEART * up; v = np.sqrt(v2)
    rate = np.degrees((roll(up, 1) * np.cross(T, up)).sum(1) / ds * v); print('roll rate max deg/s', np.abs(rate).round().max(), 'at', ps[np.argmax(np.abs(rate))].round())
    print('rail length', np.linalg.norm(roll(rail, 1) - rail, axis=1).sum())
    for name, a, b in (('horseshoe', 77, 171), ('tunnel', 171, 203), ('loop', 203, 252), ('right turn', 252, 366), ('block', 366, 416), ('corkscrew 1', 416, 470), ('turn', 470, 525), ('corkscrew 2', 525, 575), ('hill', 575, 625), ('left 270', 625, 700), ('roll', 700, 736), ('right 180', 736, 790), ('brakes', 790, 851)):
        k = (ps >= a) & (ps < b)
        print(f'{name:12s} rail z {rail[k,2].min():5.1f}..{rail[k,2].max():5.1f}  v {v[k].min():5.1f}..{v[k].max():5.1f}  Gz {fz[k].min():5.2f}..{fz[k].max():5.2f}  |Gy| {np.abs(fl[k]).max():4.2f}  up.z min {up[k,2].min():5.2f}  roll {np.abs(rate[k]).max():4.0f}/s')
    d = np.linalg.norm(roll(P, 1) - P, axis=1); along = np.r_[0, np.cumsum(d)[:-1]]; z = sections(ps)
    print('metres of heartline: ' + ', '.join(f'{k} {along[z[k]].min():.0f}-{along[z[k]].max():.0f}' for k in ('block', 'brakes', 'station')), 'launch', along[np.argmin(np.abs(ps - 14))].round(), along[np.argmin(np.abs(ps - 62))].round(),
          'top', along[np.argmax(rail[:, 2])].round(), 'loop', along[np.argmin(np.where((ps > 203) & (ps < 252), up[:, 2], 9))].round(), *(f'cork {along[np.argmin(np.where(np.abs(ps - c) < 14, up[:, 2], 9))]:.0f}' for c, _ in CORKS), 'roll', along[np.argmin(np.where(np.abs(ps - sum(ROLL) / 2) < 12, up[:, 2], 9))].round())
    off = np.abs((rail[:, 0] - np.interp(ps, _f, QX)) ** 2 + (rail[:, 1] - np.interp(ps, _f, QY)) ** 2) ** .5; o = (ps < 203) | (ps > 252)
    print('plan error outside the loop: rms', np.sqrt((off[o] ** 2).mean()), 'max', off[o].max())
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    if '--plot' in sys.argv:
        import matplotlib; matplotlib.use('Agg'); import matplotlib.pyplot as plt
        f, a = plt.subplots(4, 1, figsize=(17, 17), sharex=False); s = np.arange(N) * ds
        a[0].plot(s, rail[:, 2]); a[0].plot(s, P[:, 2], lw=.6); a[0].plot(s, 10 * up[:, 2], 'g', lw=.8); a[0].set_ylabel('rail z; 10*up.z'); a[1].plot(s, fz); a[1].plot(s, fl, 'r'); a[1].set_ylabel('Gz, Gy(red)'); a[2].plot(s, v); a[2].set_ylabel('v')
        for x in a[:3]: x.grid(alpha=.3); x.set_xticks(range(0, 1057, 50))
        a[3].plot(QX, QY, 'k', lw=1); sc = a[3].scatter(rail[:, 0], rail[:, 1], c=rail[:, 2], s=9, cmap='turbo'); f.colorbar(sc, ax=a[3]); a[3].set_aspect('equal')
        f.tight_layout(); f.savefig(args.pop(), dpi=62)
    out = args[0] if args else os.path.join(HERE, '..', '..', 'src', 'World', 'Coasters', 'blue_fire.tsv')
    os.makedirs(os.path.dirname(os.path.abspath(out)), exist_ok=True)
    with open(out, 'w', newline='\n') as f:
        f.write('# Blue Fire, the heartline (the rider\'s chest) and the rider\'s up; metres, x east, y up, z south, from the launch start.\n'
                '# Plan (c) OpenStreetMap contributors, ODbL 1.0; heights reconstructed by tools/coasters/solve_blue_fire.py.\n'
                '# The columns are NoLimits 2\'s spline CSV; left and front are worked out on loading, as it does.\n')
        f.write('No.\tPosX\tPosY\tPosZ\tFrontX\tFrontY\tFrontZ\tLeftX\tLeftY\tLeftZ\tUpX\tUpY\tUpZ\n')
        for i in range(N):
            row = [P[i, 0], P[i, 2], -P[i, 1], T[i, 0], T[i, 2], -T[i, 1], left[i, 0], left[i, 2], -left[i, 1], up[i, 0], up[i, 2], -up[i, 1]]
            f.write(f'{i + 1}\t' + '\t'.join(f'{x:.4f}' for x in row) + '\n')
