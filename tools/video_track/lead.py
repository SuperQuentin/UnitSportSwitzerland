"""Who is the lead: people of the first pass put together into tracks inside a shot, then the same person across shots."""
import numpy as np

from .body import observe, yaw_of
from .detect import EVERY, likeness


def tracks(people, shot, w, h):
    """[{shot, at: [frame], who: [person]}] by nearness and colour, inside each shot."""
    done, open_ = [], []
    for i in sorted(people):
        open_ = [t for t in open_ if t["shot"] == shot[i] and i - t["at"][-1] <= 3 * EVERY]
        pairs = []
        for a, t in enumerate(open_):
            q = t["who"][-1]
            for b, p in enumerate(people[i]):
                size = max(q["head"][2] - q["head"][0], p["head"][2] - p["head"][0])
                far = np.linalg.norm((p["head"][:2] + p["head"][2:] - q["head"][:2] - q["head"][2:]) / 2) / size
                like = likeness((p["hist"], p["seen"]), (q["hist"], q["seen"]))
                if far < 2.2 * max(1, (i - t["at"][-1]) / EVERY) and like > .3:
                    pairs.append((far * .4 + 1 - like, a, b))
        ta, pb = set(), set()
        for _, a, b in sorted(pairs, key=lambda x: x[0]):
            if a not in ta and b not in pb:
                open_[a]["at"].append(i)
                open_[a]["who"].append(people[i][b])
                ta.add(a)
                pb.add(b)
        for b, p in enumerate(people[i]):
            if b not in pb:
                t = {"shot": int(shot[i]), "at": [i], "who": [p]}
                open_.append(t)
                done.append(t)
    looks = {}
    for i in people:
        looks[shot[i]] = looks.get(shot[i], 0) + 1
    for t in done:
        measure(t, looks[t["shot"]], w, h)
    for t in done:                              # the lead's live picture on a screen: the same moves, higher up
        for u in done:
            if t is u or t["shot"] != u["shot"] or "seen" not in t or "seen" not in u:
                continue
            both, a, b = np.intersect1d(t["seen"]["at"], u["seen"]["at"], return_indices=True)
            if len(both) >= 4 and np.median(np.abs(t["seen"]["p"][a][:, 11:29] - u["seen"]["p"][b][:, 11:29])) < .05 \
                    and likeness(t["model"], u["model"]) > .6 and np.median(t["seen"]["q"][a, 1] - u["seen"]["q"][b, 1]) < -.12:
                t["score"] *= .3
                break
    return done


def measure(t, looks, w, h):
    """How much a track looks like the star: there all along, big, in the middle, face to the camera, mouth moving."""
    t["model"] = blend([(p["hist"], p["seen"], 1) for p in t["who"]])
    head = np.array([p["head"] for p in t["who"]])
    size = np.median(head[:, 3] - head[:, 1]) * 6 / h
    middle = 1 - min(1, abs(np.median(head[:, [0, 2]].mean(1)) / w - .5) * 2)
    jaw = [p["face"]["raw"][0] for p in t["who"] if p["face"]]
    sings = min(1, np.std(jaw) / .12) if len(jaw) > 2 else 0
    t["share"] = len(t["at"]) / looks
    t["score"] = t["share"] * (.35 * min(1, size) + .3 * middle + .15 * min(1, len(jaw) / len(head)) + .2 * sings)
    t["big"] = size > .35 and middle > .4
    bodies = [(i, p) for i, p in zip(t["at"], t["who"]) if p["img"] is not None and p["img"][[11, 12, 23, 24], 2].min() > .5]
    if len(bodies) >= 2:
        img, world = np.stack([p["img"] for _, p in bodies]), np.stack([p["world"] for _, p in bodies])
        q, s, _ = observe(img, world, h)
        hips = (img[:, 23, :2] + img[:, 24, :2]) / 2
        t["seen"] = {"at": np.array([i for i, _ in bodies]), "q": (hips - (w / 2, h / 2)) / h, "scale": s, "yaw": yaw_of(q), "p": q,
                     "front": np.array([p["face"] is not None for _, p in bodies])}


def blend(models):
    hist, seen = np.zeros((2, 24), np.float32), np.zeros(2)
    for h, s, w in models:
        hist += h * (s * w)[:, None]
        seen += s * w
    return hist / np.maximum(seen, 1e-6)[:, None].astype(np.float32), seen > 0


def choose(found, length, named=(), near=None):
    """({shot: track} of the lead, their colours). length: frames per shot; named: tracks the user pointed at;
    near(track): 0..1, how well its place on the stage goes on from the shots around it."""
    if not found:
        return {}, None
    shots = {}
    for t in found:
        shots.setdefault(t["shot"], []).append(t)

    def worth(t, model):
        like = likeness(t["model"], model)
        fit = np.clip((like - .4) / .35, 0, 1)
        rivals = max((u["score"] for u in shots[t["shot"]] if u is not t), default=0)
        if t["big"] and like > .25 and t["score"] > 2 * rivals:    # alone in the picture: the light may have changed their colours
            fit = max(fit, .35)
        return t["score"] * fit * (near(t) if near else 1)

    def pick(model):
        out = {}
        for s, some in shots.items():
            best = max(some, key=lambda t: worth(t, model))
            if worth(best, model) > .06:
                out[s] = best
        out.update({t["shot"]: t for t in named})
        return out
    if named:
        model = blend([(*t["model"], 1) for t in named])
    else:
        seeds = sorted(found, key=lambda t: -t["score"] * length[t["shot"]])[:40]
        model = max((t["model"] for t in seeds), key=lambda m: sum(worth(t, m) * length[s] for s, t in pick(m).items()))
    got = pick(model)
    for _ in range(2):
        some = [(*t["model"], t["score"] * length[s] * (.2 + likeness(t["model"], model))) for s, t in got.items()]
        if not some:
            break
        model = blend(some + [(*t["model"], 1000) for t in named])
        got = pick(model)
    return {s: joined(t, shots[s], model) for s, t in got.items()}, model


def joined(t, some, model):
    """The track with the other pieces of the same person in this shot: found again after a while hidden."""
    at, who = list(t["at"]), list(t["who"])
    for u in sorted(some, key=lambda u: -u["score"]):
        if u is not t and likeness(u["model"], t["model"]) > .75 and likeness(u["model"], model) > .6:
            more = [(i, p) for i, p in zip(u["at"], u["who"]) if not at[0] <= i <= at[-1]]
            order = sorted([*zip(at, who), *more], key=lambda o: o[0])
            at, who = [o[0] for o in order], [o[1] for o in order]
    return t if len(at) == len(t["at"]) else {**t, "at": at, "who": who}


def boxes(track, a, b):
    """The box to expect at each frame a..b, between the looks; nan where they were not seen."""
    at, box = np.array(track["at"]), np.array([p["box"] for p in track["who"]])
    i = np.arange(a, b)
    out = np.stack([np.interp(i, at, box[:, k]) for k in range(4)], 1)
    out[(i < at[0] - EVERY) | (i > at[-1] + EVERY)] = np.nan
    return out
