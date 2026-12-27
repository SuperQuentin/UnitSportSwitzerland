"""One video through the two passes, and the passes' numbers into stretches of body, lips and stage."""
from concurrent.futures import ProcessPoolExecutor, as_completed
from multiprocessing import get_context
import os

import numpy as np

from . import body, detect, hands, lead, stage
from .common import FPS, LEAST, PIECE, Fail, fill, look, one_euro, probe, progress, spans, stretches, wrap

BLOCK = 150            # frames a worker takes at a time
TALL = 1080            # px: taller pictures are halved, nothing is gained


class Clip:
    def __init__(self, path, name):
        self.path, self.name = str(path), name
        w, h, self.seconds, self.sound = probe(path)
        if not w:
            raise Fail(f"{name}: no picture in this file")
        k = min(1, TALL / h)
        self.w, self.h = int(w * k) // 2 * 2, int(h * k) // 2 * 2
        self.offset, self.sure, self.placed = 0.0, 1.0, "its own time"

    def on_grid(self, frames, begin=0.0, end=None):
        """The part of the clip that falls on the song's frames 0..frames, and inside begin..end s of the clip."""
        self.n0 = max(0, int(np.ceil((self.offset + begin) * FPS - 1e-6)))
        last = min(self.seconds, end or self.seconds) - .5 / FPS
        self.start = self.n0 / FPS - self.offset
        self.n = min(frames - self.n0, int((last - self.start) * FPS) + 1)
        if self.n < 25:
            raise Fail(f"{self.name}: less than a second of it falls inside the song")

    def cut(self):
        """Shots, from the cuts tools/video-look.py finds."""
        rgb, luma, small = look.watch(self.path, round(self.start, 4), self.n / FPS)
        self.n = min(self.n, len(luma))
        cuts = [round(c * FPS) for c in look.see(rgb, luma, small)[1]]
        self.edges = [0, *[c for c in cuts if 0 < c < self.n], self.n]
        self.first = np.zeros(self.n, bool)
        self.first[self.edges[:-1]] = True
        self.shot = np.cumsum(self.first) - 1
        self.shots = len(self.edges) - 1


def workers(make):
    # started afresh on every system: a fork (Linux's default before Python 3.14) copies OpenCV's locks as they are held, and waits forever
    return ProcessPoolExecutor(max(1, min(4, (os.cpu_count() or 2) // 2)), mp_context=get_context("spawn"), initializer=detect.begin, initargs=(make,))


def run(pool, task, jobs, lo, hi, what):
    todo = [pool.submit(task, j) for j in jobs]
    try:
        for k, f in enumerate(as_completed(todo)):
            progress(lo + (hi - lo) * (k + 1) / len(todo), what)
            yield f.result()
    finally:
        for f in todo:
            f.cancel()


def first_pass(pool, c, lo, hi):
    c.move, c.sure_move = np.tile(np.eye(2, 3), (c.n, 1, 1)), np.zeros(c.n)
    people, c.marks = {}, [None] * c.shots
    jobs = [(c.path, c.start, a, min(c.n, a + BLOCK), c.w, c.h, c.first) for a in range(0, c.n, BLOCK)]
    for a, move, sure, some, marks in run(pool, detect.scan, jobs, lo, hi, f"looking for people in {c.name}"):
        c.move[a:a + len(move)], c.sure_move[a:a + len(sure)] = move, sure
        people.update(some)
        for i, m in marks.items():
            c.marks[c.shot[i]] = m
    c.people = sum(len(p) for p in people.values()) / max(1, len(people))
    c.tracks = lead.tracks(people, c.shot, c.w, c.h)


def cameras(clips):
    """Which shots are the same camera, over all clips, and every frame's way into its camera's reference."""
    cam, into = stage.cameras([m for c in clips for m in c.marks])
    at = 0
    for c in clips:
        c.cam, some = cam[at:at + c.shots], into[at:at + c.shots]
        at += c.shots
        got = [stage.motion(c.move, c.sure_move, c.edges[s], c.edges[s + 1], some[s]) for s in range(c.shots)]
        c.into, c.held = np.concatenate([g[0] for g in got]), np.concatenate([g[1] for g in got])
    return int(cam.max()) + 1


def sketch(c, got):
    """What the first pass saw of a choice of tracks, as `solved` wants it."""
    c.obs = []
    for s in range(c.shots):
        t = got.get(s)
        c.obs.append(seen_from(c, t) if t and "seen" in t else None)


def seen_from(c, t):
    o = t["seen"]
    q, scale = stage.reference(o["q"], o["scale"], c.into[o["at"]])
    return {"at": o["at"], "x": q[:, 0] / scale, "w": 1 / scale, "yaw": o["yaw"], "good": c.held[o["at"]] & (scale > .02), "front": o["front"]}


def solved(clips, ncam):
    depth, front, weight, cuts = [[] for _ in range(ncam)], np.zeros(ncam), np.zeros(ncam), []
    for c in clips:
        c.ends = []
        for s, o in enumerate(c.obs):
            if o is None or o["good"].sum() < 2:
                c.ends.append((None, None))
                continue
            k = c.cam[s]
            depth[k].append(np.median(o["w"][o["good"]]))
            weight[k] += o["good"].sum()
            front[k] += (o["good"] & o["front"] & (np.abs(wrap(o["yaw"])) < .7)).sum()
            c.ends.append(stage.ends(o["at"], o["x"], o["w"], o["yaw"], o["good"], c.edges[s] - .5, c.edges[s + 1] - .5))
        cuts += [((c.cam[s], c.ends[s][1]), (c.cam[t], c.ends[t][0])) for s in range(c.shots)
                 for t in range(s + 1, min(s + 3, c.shots)) if t == s + 1 or c.ends[s + 1][0] is None]
    depth = np.array([np.median(d) if d else 4.0 for d in depth])
    seen = [{c.cam[s] for s in range(c.shots) if c.obs[s] is not None} for c in clips]
    return stage.solve(cuts, ncam, depth, front, weight, seen)


def pick_lead(clips, ncam, named):
    """The lead of each clip; a second time knowing where on the stage they were before and after."""
    for c in clips:
        length = np.diff(c.edges)
        c.got = lead.choose(c.tracks, length, named.get(c.name, ()))
        sketch(c, c.got)
    sol = solved(clips, ncam)
    for c in clips:
        def near(t):
            s = t["shot"]
            if "seen" not in t or sol["group"][c.cam[s]] < 0:
                return 1
            o, off = seen_from(c, t), []
            if o["good"].sum() < 2:
                return 1
            mine = stage.ends(o["at"], o["x"], o["w"], o["yaw"], o["good"], c.edges[s] - .5, c.edges[s + 1] - .5)
            for other, a, b in ((s - 1, 0, 1), (s + 1, 1, 0)):
                if 0 <= other < c.shots and c.ends[other][b] and mine[a] and sol["group"][c.cam[other]] == sol["group"][c.cam[s]]:
                    p, q = stage.place(c.cam[s], *mine[a][:3], sol), stage.place(c.cam[other], *c.ends[other][b][:3], sol)
                    off.append(max(0, np.hypot(*(p - q)[:2]) - .5) / (1 + mine[a][3] + c.ends[other][b][3]))
            return float(.4 + .6 * np.exp(-(min(off) / 1.5) ** 2)) if off else 1
        c.got = lead.choose(c.tracks, np.diff(c.edges), named.get(c.name, ()), near)


def second_pass(pool, c, lo, hi):
    guess, looks = np.full((c.n, 4), np.nan), [None] * c.n
    for s, t in c.got.items():
        guess[c.edges[s]:c.edges[s + 1]] = lead.boxes(t, c.edges[s], c.edges[s + 1])
        looks[c.edges[s]:c.edges[s + 1]] = lead.looks(t, c.edges[s], c.edges[s + 1])
    c.img, c.world = np.full((c.n, 33, 3), np.nan, np.float32), np.full((c.n, 33, 3), np.nan, np.float32)
    c.raw, c.face = np.full((c.n, len(detect.RAW)), np.nan, np.float32), np.full((c.n, 3), np.nan, np.float32)
    c.hand, c.mouth = np.full((c.n, 2), np.nan, np.float32), np.full((c.n, 2), np.nan, np.float32)
    jobs = [(c.path, c.start, a, min(c.n, a + BLOCK), c.w, c.h, guess[a:a + BLOCK], looks[a:a + BLOCK])
            for a in range(0, c.n, BLOCK) if not np.isnan(guess[a:a + BLOCK, 0]).all()]
    for a, img, world, raw, face, hand, mouth in run(pool, detect.follow, jobs, lo, hi, f"following the lead in {c.name}"):
        b = a + len(img)
        c.img[a:b], c.world[a:b], c.raw[a:b], c.face[a:b], c.hand[a:b], c.mouth[a:b] = img, world, raw, face, hand, mouth


def understand(c, ncam, half=False):
    """Landmarks into smooth stretches: joints and yaw as the camera sees them, and the numbers the stage is solved from."""
    edge = np.zeros(c.n, bool)                 # the frames at a cut may hold both pictures
    for e in c.edges[1:-1]:
        edge[max(0, e - 1):e + 1] = True
    c.img[edge], c.world[edge], c.raw[edge], c.face[edge] = np.nan, np.nan, np.nan, np.nan
    c.hand[edge] = np.nan
    c.hands = hands.judge(c.hand, c.shot)
    j = body.judge(c.img, c.world, c.shot, c.w, c.h, c.face[:, 1])
    c.why = j["why"]
    c.why[edge] = "at a cut"
    p = j["p"]
    for k in range(ncam):
        here = j["whole"] & (c.cam[c.shot] == k)
        if here.sum() > 2 * FPS:
            fix = body.upright(p[here])
            on = c.cam[c.shot] == k
            p[on] = p[on] @ fix.T
    q = (c.img[:, 23, :2] + c.img[:, 24, :2]) / 2 - np.array([c.w, c.h]) / 2
    q, scale = stage.reference(q / c.h, j["scale"], c.into)
    low = stage.reference((np.stack([c.img[:, 23, 0], np.max(c.img[:, 27:33, 1], 1)], 1) - np.array([c.w, c.h]) / 2) / c.h, j["scale"], c.into)[0][:, 1]
    c.yaw, c.x, c.wd = np.zeros(c.n), np.zeros(c.n), np.ones(c.n)
    c.joints, c.body, c.placed_ = np.zeros((c.n, 17, 3)), np.zeros(c.n, bool), np.zeros(c.n, bool)
    c.conf = j["q"]
    c.obs = [None] * c.shots
    runs = stretches(j["upper"], j["part"], PIECE)
    short = j["upper"].copy()
    for a, b in runs:
        short[a:b] = False
        x = body.smooth(p, j["upper"], a, b)
        c.yaw[a:b] = one_euro(np.unwrap(body.yaw_of(x)), 1.2, .6)
        local = body.turned(x, -c.yaw[a:b])
        size = np.exp(one_euro(np.log(fill(1 / scale, j["upper"], a, b)), .5, 1.0))
        c.wd[a:b] = size
        c.x[a:b] = one_euro(fill(q[:, 0], j["upper"], a, b), 2, 8) * size
        c.placed_[a:b] = c.held[a:b]
        c.conf[a:b] = fill(c.conf, j["upper"], a, b)
        kept = [(s + a, e + a, False) for s, e in stretches(j["whole"][a:b], j["part"][a:b], PIECE)]
        if half:                               # with the legs out of the picture: standing ones, a hole between the two
            rest = j["arms"][a:b].copy()
            for s, e, _ in kept:
                rest[max(0, s - a - 1):e - a + 1] = False
            kept += [(s + a, e + a, True) for s, e in stretches(rest, j["part"][a:b], PIECE)]
        for s, e, stands in kept:
            joints = body.retarget(local[s - a:e - a], stands)
            hop = np.zeros(e - s)
            if c.held[s:e].all() and not stands:
                hop = body.jumps(-fill(low, j["whole"], s, e) * size[s - a:e - a])
            c.joints[s:e] = joints + hop[:, None, None] * np.array([0, 1, 0])
            c.body[s:e] = True
            if stands:
                c.conf[s:e] *= .6
    c.why[short] = "shorter than 0.7 s"
    whole = j["whole"] & ~c.body
    c.why[whole] = "shorter than 0.7 s"
    for s in range(c.shots):
        at = np.arange(c.edges[s], c.edges[s + 1])
        if c.placed_[at].any():
            c.obs[s] = {"at": at, "x": c.x[at], "w": c.wd[at], "yaw": c.yaw[at], "good": c.placed_[at], "front": ~np.isnan(c.face[at, 0])}
    c.lips_ok, c.why_lips = body.judge_lips(c.face)


def on_stage(clips, ncam):
    """Places on the one stage; a clip's shots whose camera could not be tied to the others get none."""
    sol = solved(clips, ncam)
    for c in clips:
        c.stage = np.zeros((c.n, 3))
        c.why_stage = np.where(c.placed_, "", "body or camera movement not known").astype(object)
        for s, o in enumerate(c.obs):
            if o is None:
                continue
            at = o["at"]
            if sol["group"][c.cam[s]] < 0:
                c.placed_[at] = False
                c.why_stage[at[o["good"]]] = "camera not tied to the others"
            else:
                c.stage[at] = stage.place(np.full(len(at), c.cam[s]), o["x"], o["w"], o["yaw"], sol)
            here = at[o["good"]]               # a camera that travels itself looks like a lead who races or crosses the stadium
            if len(here) and c.placed_[here].all():
                d = np.hypot(*(c.stage[here[13:], :2] - c.stage[here[:-13], :2]).T) * FPS / np.maximum(13, here[13:] - here[:-13])
                if np.ptp(c.stage[here, :2], 0).max() > 10 or len(d) and np.percentile(d, 90) > 3.5:
                    c.placed_[at] = False
                    c.why_stage[here] = "the camera itself travels"
        steps, bad = [], np.zeros(c.shots)
        for s in range(c.shots - 1):           # what is left at a cut is shared out over the second on each side
            e = c.edges[s + 1]
            a, b = np.flatnonzero(c.placed_[c.edges[s]:e]), np.flatnonzero(c.placed_[e:c.edges[s + 2]])
            if not len(a) or not len(b):
                continue
            a, b = c.edges[s] + a[-1], e + b[0]
            if b - a > 12:
                continue
            d = c.stage[b] - c.stage[a]
            d[2] = wrap(d[2])
            if np.hypot(*d[:2]) > .8 + .1 * (b - a) or abs(d[2]) > .7:
                bad[s] += 1
                bad[s + 1] += 1
            else:
                steps.append((s, a, b, d))
        good = np.zeros(c.shots)
        for s, a, b, d in steps:
            good[s] += 1
            good[s + 1] += 1
        for s, a, b, d in steps:
            i, k = np.arange(c.edges[s], a + 1), np.arange(b, c.edges[s + 2])
            c.stage[i] += d / 2 * np.exp(-(a - i) / (.5 * FPS))[:, None]
            c.stage[k] -= d / 2 * np.exp(-(k - b) / (.5 * FPS))[:, None]
        for s in np.flatnonzero((bad > 0) & (good == 0)):      # fits nothing round it: somebody else, or a wrong tie
            at = np.arange(c.edges[s], c.edges[s + 1])
            c.why_stage[at[c.placed_[at]]] = "does not meet the shots round it"
            c.placed_[at] = False
        c.cuts_met = [float(np.hypot(*d[:2])) for *_, d in steps]
    for g in set(sol["group"]) - {-1}:          # (0, 0) is the middle of where they were
        mine = [(c, c.placed_ & (sol["group"][c.cam[c.shot]] == g)) for c in clips]
        xz = np.concatenate([c.stage[m, :2] for c, m in mine])
        if len(xz):
            middle = np.percentile(xz, [3, 97], 0).mean(0)
            for c, m in mine:
                c.stage[m, :2] -= middle
    return sol


def lips(clips):
    shapes = body.mouth([(c.raw, c.lips_ok) for c in clips])
    for c, shape in zip(clips, shapes):
        c.lips, c.lips_kept = np.zeros((c.n, 6)), np.zeros(c.n, bool)
        for a, b in stretches(c.lips_ok, c.shot, PIECE):
            c.lips[a:b] = one_euro(fill(shape, c.lips_ok, a, b), 4, 1)
            c.lips_kept[a:b] = True
        c.lip_conf = np.clip(np.nan_to_num(1 - .4 * np.abs(c.face[:, 0]) - .5 * c.face[:, 2]), .1, 1) * np.clip(np.nan_to_num(c.face[:, 1]) / 100, .4, 1)


def over_cuts(c):
    """What goes on over a cut is drawn over its few frames, so the game does not fade there; then what is too short goes."""
    for ok, value, far in ((c.body, c.joints, lambda a, b: np.linalg.norm(a - b, axis=-1).mean() < .3),
                           (c.placed_, c.stage, lambda a, b: np.hypot(*(a - b)[:2]) < .5 and abs(wrap(a[2] - b[2])) < .5),
                           (c.lips_kept, c.lips, lambda a, b: True)):
        for e in c.edges[1:-1]:
            a, b = np.flatnonzero(ok[max(0, e - 4):e]), np.flatnonzero(ok[e:e + 4])
            if not len(a) or not len(b):
                continue
            a, b = max(0, e - 4) + a[-1], e + b[0]
            if b - a > 1 and far(value[a], value[b]):
                d = value[b] - value[a]
                if ok is c.placed_:
                    d[2] = wrap(d[2])
                for i in range(a + 1, b):
                    value[i], ok[i] = value[a] + d * (i - a) / (b - a), True
                    c.conf[i] = min(c.conf[a], c.conf[b])
                    c.lip_conf[i] = min(c.lip_conf[a], c.lip_conf[b])
        long = np.zeros(c.n, bool)
        for a, b in spans(ok, LEAST):
            long[a:b] = True
        if ok is not c.lips_kept:
            (c.why if ok is c.body else c.why_stage)[ok & ~long] = "shorter than 0.7 s"
        ok &= long


# ---------------------------------------------------------------- several clips, one track

def best_source(q, cost=12.0):
    """q: clips x frames, 0 where a clip has nothing. The clip to use at each frame: as good as can be, changing seldom."""
    n = q.shape[1]
    if len(q) == 1:
        return np.zeros(n, int)
    back, best = np.zeros(q.shape, int), q[:, 0].copy()
    for i in range(1, n):
        top = int(best.argmax())
        change = best[top] - cost > best
        back[:, i] = np.where(change, top, np.arange(len(q)))
        best = np.where(change, best[top] - cost, best) + q[:, i]
    out = np.zeros(n, int)
    out[-1] = best.argmax()
    for i in range(n - 1, 0, -1):
        out[i - 1] = back[out[i], i]
    return out


def merge(clips, frames, ncam):
    """The song's track out of every clip's stretches."""
    body_q, lip_q = np.zeros((len(clips), frames)), np.zeros((len(clips), frames))
    for k, c in enumerate(clips):
        at = slice(c.n0, c.n0 + c.n)
        body_q[k, at] = c.body * np.clip(c.conf, .1, 1) + .4 * c.placed_
        lip_q[k, at] = c.lips_kept * c.lip_conf
    from_body, from_lips = best_source(body_q), best_source(lip_q)
    t = {"rate": FPS, "cameras": 0, "has": np.zeros(frames, np.uint8), "conf": np.zeros(frames), "joints": np.zeros((frames, 17, 3)),
         "stage": np.zeros((frames, 3)), "lips": np.zeros((frames, 6)), "hands": np.full((frames, 2), np.nan)}
    keys, used = np.full((frames, 2), -1), set()
    for k, c in enumerate(clips):
        i = np.arange(c.n)
        mine, mouth = from_body[i + c.n0] == k, from_lips[i + c.n0] == k
        for flag, ok, field in ((1, c.body & mine, "joints"), (4, c.placed_ & mine, "stage"), (2, c.lips_kept & mouth, "lips")):
            part = np.zeros(c.n, bool)
            for a, b in spans(ok, LEAST):
                part[a:b] = True
            t["has"][c.n0 + i[part]] |= flag
            t[field][c.n0 + i[part]] = getattr(c, field)[part]
            if flag == 1:
                t["hands"][c.n0 + i[part]] = c.hands[part]
            t["conf"][c.n0 + i[part]] = np.maximum(t["conf"][c.n0 + i[part]], c.lip_conf[part] if flag == 2 else c.conf[part])
            used |= set(c.cam[c.shot[part]].tolist())
        keys[c.n0 + i[mine], 0] = k * 10000 + c.shot[mine]
        keys[c.n0 + i[mouth], 1] = k * 10000 + c.shot[mouth]
    change = (np.diff(keys, axis=0) != 0).any(1)
    t["shot"] = np.concatenate([[0], np.cumsum(change)]) & 0xFFFF
    t["cameras"] = len(used)
    return t
