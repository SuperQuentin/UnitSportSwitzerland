"""Landmarks -> the game's skeleton, and what of it is good enough to keep.

Camera axes here: x right in the picture, y up, z towards the camera, which is the rig's space of someone facing the camera.
MediaPipe's left (odd numbers) is the person's own left: x > 0 in the rig, its R joints.
"""
import numpy as np

from .common import FPS, fill, median3, one_euro

# bones by landmark pair, with the game's length (docs/notes/avatar/dance-moves.md)
BONES = [((11, 13), .270), ((12, 14), .270), ((13, 15), .245), ((14, 16), .245),
         ((23, 25), .435), ((24, 26), .435), ((25, 27), .415), ((26, 28), .415)]
SHOULDER_UP, NECK_UP, HEAD_UP, SHOULDER_X, HIP_X, TOE = .510, .590, .160, .18, .09, .17
ANKLE_Y, TOE_Y, KNEE_Y = .085, .030, .055
USED = [0, 7, 8, 11, 12, 13, 14, 15, 16, 23, 24, 25, 26, 27, 28, 31, 32]
SWAP = [0, 8, 7, 12, 11, 14, 13, 16, 15, 24, 23, 26, 25, 28, 27, 32, 31]


def unit(v):
    return v / (np.linalg.norm(v, axis=-1, keepdims=True) + 1e-9)


def mid(p, a, b):
    return (p[:, a] + p[:, b]) / 2


def observe(img, world, height):
    """(P nx33x3 in the game's size and camera axes, px per game metre / height, unsteadiness of the bones 0..)."""
    p = world * np.array([1, -1, -1], np.float32)
    ends = [b for b, _ in BONES]
    lens = np.stack([np.linalg.norm(p[:, a] - p[:, b], axis=1) for a, b in ends] + [np.linalg.norm(mid(p, 11, 12) - mid(p, 23, 24), axis=1)], 1)
    clear = img[:, [11, 12, 23, 24, 25, 26], 2].min(1) > .5  # this person's bones, from where most of them is seen
    own = np.median(lens[clear] if clear.sum() >= 15 else lens, 0)
    size = np.median(own / (lens + 1e-6), 1)                # how big the model took them for in this frame
    game = (sum(g for _, g in BONES) + SHOULDER_UP) / own.sum()
    odd = np.abs(np.log(lens * size[:, None] / own + 1e-6)).mean(1)
    p = p * (size * game)[:, None, None]
    pts = [11, 12, 13, 14, 23, 24, 25, 26, 27, 28]
    v = np.clip(img[:, pts, 2], 0, 1)[..., None] ** 2 + 1e-6
    a, b = p[:, pts, :2], img[:, pts, :2] * np.array([1, -1])
    a, b = a - (a * v).sum(1, keepdims=True) / v.sum(1, keepdims=True), b - (b * v).sum(1, keepdims=True) / v.sum(1, keepdims=True)
    scale = (a * b * v).sum((1, 2)) / ((a * a * v).sum((1, 2)) + 1e-9)
    return p, scale / height, odd


def yaw_of(p):
    """The way the body faces, 0 at the camera, positive to +x: from the hips and the shoulders."""
    line = unit((p[:, 23] - p[:, 24])[:, [0, 2]]) + .7 * unit((p[:, 11] - p[:, 12])[:, [0, 2]])
    return np.arctan2(-line[:, 1], line[:, 0])


def turned(p, yaw):
    """p (n x k x 3) turned about the upright by yaw (n)."""
    c, s = np.cos(yaw)[:, None], np.sin(yaw)[:, None]
    return np.stack([c * p[..., 0] + s * p[..., 2], p[..., 1], -s * p[..., 0] + c * p[..., 2]], -1)


def upright(p):
    """The turn that puts someone's usual upright straight: a camera in the pit or on a crane sees everyone lean."""
    up = unit(np.median(unit(mid(p, 11, 12) - mid(p, 27, 28)), 0))
    lean = np.degrees(np.arccos(np.clip(up[1], -1, 1)))
    if not 3 < lean < 45:
        return np.eye(3)
    v, c = np.cross(up, [0, 1, 0]), up[1]
    k = np.array([[0, -v[2], v[1]], [v[2], 0, -v[0]], [-v[1], v[0], 0]])
    return np.eye(3) + k + k @ k / (1 + c)


def judge(img, world, shot, width, height, face_px):
    """Which frames to believe. face_px: height of the face found on its own, nan for none. Returns a dict of arrays; `part` changes where a stretch must end."""
    n = len(img)
    has = ~np.isnan(img[:, 0, 0])
    out = {"p": np.zeros((n, 33, 3)), "scale": np.full(n, np.nan), "upper": np.zeros(n, bool), "whole": np.zeros(n, bool), "arms": np.zeros(n, bool),
           "q": np.zeros(n), "part": shot.astype(int) * 1000, "why": np.where(has, "", "lead not found").astype(object)}
    if has.sum() < 5:
        return out
    p, scale, odd = observe(img[has], world[has], height)
    im = img[has]
    v, at = im[..., 2].copy(), np.flatnonzero(has)          # how well each is seen, over a third of a second: it flickers in the dark
    for i in range(len(at)):
        a, b = max(0, i - 4), i + 5
        near = np.abs(at[a:b] - at[i]) <= 4
        v[i] = im[a:b, :, 2][near & (shot[at[a:b]] == shot[at[i]])].mean(0)
    inside = (im[..., 0] > -.01 * width) & (im[..., 0] < 1.01 * width) & (im[..., 1] > -.02 * height) & (im[..., 1] < 1.02 * height)
    seen = lambda pts, least: ((v[:, pts] > .5 * least) & inside[:, pts]).all(1) & (v[:, pts].mean(1) > least)
    steady = odd < .25
    face = np.nan_to_num(face_px[has])
    fits = (face < .8 * .51 * scale * height) & (unit(mid(p, 11, 12) - mid(p, 23, 24))[:, 1] > .1)    # a close-up gets a small body drawn on the face
    upper = seen([11, 12, 23, 24], .5) & steady & fits & (scale > .02)
    arms = upper & seen([13, 14], .5) & (v[:, 15:17].max(1) > .4)
    whole = upper & seen([25, 26], .5) & (np.minimum(p[:, 27, 1], p[:, 28, 1]) < -.25) & seen([27, 28], .35) & seen([13, 14], .3) & (v[:, 15:17].max(1) > .4)
    q = np.clip(v[:, [11, 12, 13, 14, 15, 16, 23, 24, 25, 26, 27, 28]].mean(1) * (1 - odd), 0, 1)
    why = np.where(~steady, "bones not steady", np.where(~fits, "not a likely figure", np.where(~upper, "hips or shoulders not in the picture",
                                                        np.where(~whole, "legs or arms not in the picture", "")))).astype(object)

    # left and right change places, or the figure jumps to somebody else
    yaw = yaw_of(p)
    states, part = np.zeros(len(at), int), out["part"][has]
    hips = (im[:, 23, :2] + im[:, 24, :2]) / 2 / height
    state, extra, last = 0, 0, None
    for i in range(len(at)):
        new = last is None or shot[at[i]] != shot[at[last]]
        if new:
            state = extra = 0
        elif upper[i]:
            gap = at[i] - at[last]
            a, b = p[last][USED][:, :2], p[i][USED][:, :2]
            same, crossed = np.abs(a - b).mean(), np.abs(a - p[i][SWAP][:, :2]).mean()
            turn = abs((yaw[i] - yaw[last] + np.pi) % (2 * np.pi) - np.pi)
            if gap <= 6 and crossed < .6 * same and turn > 1.6:
                state, extra = 1 - state, extra + 1
            elif np.hypot(*(hips[i] - hips[last])) / scale[i] > .35 + 9 * gap / FPS or same > .22 + 2 * (gap - 1) / FPS:
                extra += 1
        states[i] = state
        part[i] = shot[at[i]] * 1000 + extra
        if new or upper[i]:
            last = i
    for s in np.unique(shot[at]):
        here = shot[at] == s
        if states[here].min() == states[here].max():
            continue
        side = (np.cos(yaw) > .2).astype(int) - (np.cos(yaw) < -.2)
        front = [side[here & (states == k) & (face > 0)].sum() for k in (0, 1)]
        right = int(front[1] > front[0]) if front[0] != front[1] else int((states[here] == 1).sum() > (states[here] == 0).sum())
        wrong = here & (states != right)
        upper[wrong] = whole[wrong] = arms[wrong] = False
        why[wrong] = "left and right mixed up"
        part[here & (states == right)] = s * 1000               # the good side goes on across a short mix-up
    out["p"][has], out["scale"][has], out["upper"][has], out["whole"][has] = p, scale, upper, whole
    out["arms"][has] = arms
    out["q"][has], out["part"][has], out["why"][has] = q, part, why
    return out


def retarget(p, stands=False):
    """The 17 joints with the game's bones, facing +Z, pelvis at (0, its height, 0); p is body-local. stands: plain standing legs."""
    n = len(p)
    j = np.zeros((n, 17, 3))
    hip = mid(p, 23, 24)
    up = unit(mid(p, 11, 12) - hip)
    across, hips = unit(p[:, 11] - p[:, 12]), unit(p[:, 23] - p[:, 24])
    j[:, 1] = NECK_UP * up
    j[:, 0] = j[:, 1] + HEAD_UP * unit(mid(p, 7, 8) - mid(p, 11, 12))
    for side, (s, sh, el, wr, hp, kn, an, toe) in enumerate([(-1, 12, 14, 16, 24, 26, 28, 32), (1, 11, 13, 15, 23, 25, 27, 31)]):
        j[:, 3 + side] = SHOULDER_UP * up + s * SHOULDER_X * across
        j[:, 5 + side] = j[:, 3 + side] + .270 * unit(p[:, el] - p[:, sh])
        j[:, 7 + side] = j[:, 5 + side] + .245 * unit(p[:, wr] - p[:, el])
        j[:, 9 + side] = s * HIP_X * hips
        j[:, 11 + side] = j[:, 9 + side] + .435 * unit(p[:, kn] - p[:, hp])
        j[:, 13 + side] = j[:, 11 + side] + .415 * unit(p[:, an] - p[:, kn])
        j[:, 15 + side] = j[:, 13 + side] + TOE * unit(p[:, toe] - p[:, an])
        if stands:
            j[:, 9 + side], j[:, 11 + side] = (s * HIP_X, 0, 0), (s * .10, -.425, .045)
            j[:, 13 + side], j[:, 15 + side] = (s * .11, -.835, 0), (s * .13, -.89, .16)
    floor = np.minimum.reduce([j[:, 13:15, 1].min(1) - ANKLE_Y, j[:, 15:17, 1].min(1) - TOE_Y, j[:, 11:13, 1].min(1) - KNEE_Y])
    j[..., 1] -= floor[:, None]
    return j


def jumps(foot, least=.09):
    """Metres off the floor, from the lowest foot's height in the picture (m, up): a clear hop only, else 0."""
    n, w = len(foot), int(.6 * FPS)
    pad = np.pad(foot, w, "edge")
    base = np.array([np.percentile(pad[i:i + 2 * w + 1], 30) for i in range(n)])
    lift, out = foot - base, np.zeros(n)
    up = np.flatnonzero(np.diff(np.concatenate([[0], (lift > .035).astype(int), [0]])))
    for a, b in zip(up[::2], up[1::2]):
        if lift[a:b].max() > least and 3 <= b - a <= .9 * FPS and a > 0 and b < n:
            out[a:b] = np.minimum(lift[a:b], .8)
    return out


def smooth(p, good, a, b):
    """The landmarks over one stretch: holes drawn over, single wild frames out, zero-lag filter."""
    return one_euro(median3(fill(p, good, a, b)), 1.8, 2.5)


# ---------------------------------------------------------------- the mouth

WHY_LIPS = ["no face", "face too small", "from the side", "mouth hidden (microphone or hand)"]


def judge_lips(face, least_px=34):
    """(good, reason index) from yaw, height px, share hidden."""
    none = np.isnan(face[:, 0])
    yaw, px, cover = np.nan_to_num(face).T
    bad = np.select([none, px < least_px, np.abs(yaw) > .85, cover > .4], [0, 1, 2, 3], -1)
    return bad < 0, bad


def mouth(raws):
    """[(n x 11 raw, good)] of every clip -> n x 6 (open wide round press smile brow) by this person's own range."""
    seen = np.concatenate([r[g] for r, g in raws])
    if not len(seen):
        return [np.zeros((len(r), 6)) for r, _ in raws]
    lo, usual, hi = np.percentile(seen, [5, 50, 96], 0)
    rise = lambda r, k, least: np.clip((r[:, k] - lo[k]) / max(least, hi[k] - lo[k]), 0, 1)
    out = []
    for r, _ in raws:
        opened = rise(r, 0, .25)
        round_ = np.maximum(rise(r, 3, .35), rise(r, 4, .25))
        wide = np.maximum(rise(r, 1, .25), .8 * rise(r, 2, .4)) * (1 - .6 * round_)
        press = np.maximum(rise(r, 5, .25), .7 * rise(r, 6, .15)) * (1 - opened)
        smile = np.clip((r[:, 2] - .3 * usual[2]) / max(.4, hi[2] - .3 * usual[2]), 0, 1) - np.clip((r[:, 7] - usual[7]) / max(.25, hi[7] - usual[7]), 0, 1)
        brow = np.clip(((r[:, 8] + r[:, 9]) - (usual[8] + usual[9])) / .8, -1, 1) - np.clip((r[:, 10] - usual[10]) / .4, 0, 1)
        out.append(np.stack([opened, wide, round_, press, np.clip(smile, -1, 1), np.clip(brow, -1, 1)], 1))
    return out
