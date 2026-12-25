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
                like = likeness((p["tones"], p["seen"]), (q["tones"], q["seen"]))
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
    t["model"] = blend([(p["tones"], p["seen"], 1) for p in t["who"]])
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
    tones, seen = np.zeros((4, 9), np.float32), np.zeros(4)
    for h, s, w in models:
        tones += h * (s * w)[:, None]
        seen += s * w
    return tones / np.maximum(seen, 1e-6)[:, None].astype(np.float32), seen > 0


def choose(found, length, named=(), near=None):
    """{shot: track} of the lead. length: frames per shot; named: tracks the user pointed at;
    near(track): 0..1, how well its place on the stage goes on from the shots around it.
    One person looks different from shot to shot (light, angle), so they are known by the five other shots they look most like."""
    if not found:
        return {}
    n, shot = len(found), np.array([t["shot"] for t in found])
    like = np.array([[likeness(a["model"], b["model"]) for b in found] for a in found])
    score = np.array([t["score"] * (near(t) if near else 1) for t in found])
    first, last = np.array([t["at"][0] for t in found]), np.array([t["at"][-1] for t in found])
    beside = (shot[:, None] == shot[None]) & (first[:, None] <= last[None]) & (last[:, None] >= first[None]) & ~np.eye(n, dtype=bool)
    heads = np.array([np.median([p["head"] for p in t["who"]], 0) for t in found])
    mid = (heads[:, :2] + heads[:, 2:]) / 2
    beside &= np.linalg.norm(mid[:, None] - mid[None], axis=-1) > .8 * (heads[:, 2] - heads[:, 0])[:, None]    # not the same one twice
    rival = np.where(beside, score[None], 0).max(1)
    big = np.array([t["big"] for t in found])
    few = len(np.unique(shot)) < 6             # a short clip: too little to compare with, so who is alone there is believed
    alone = .3 if few else .56
    told = [next(i for i, t in enumerate(found) if t is k) for k in named]

    def pick(as_lead):
        fit = np.clip((as_lead - .62) / .1, 0, 1)
        fit = np.where(big & (as_lead > alone) & (score > 2 * rival), np.maximum(fit, .3), fit)     # alone there: another light
        twin = (beside & (as_lead[None] > as_lead[:, None] - .05) & (score[None] > .6 * score[:, None])).any(1)
        worth = score * fit * np.where(twin, .15, 1)                                              # one of many alike: a crowd
        got = {}
        for s in np.unique(shot):
            here = np.flatnonzero(shot == s)
            k = here[worth[here].argmax()]
            if worth[k] > .12:
                got[int(s)] = int(k)
        got.update({int(shot[k]): k for k in told})
        return got, worth
    if told:
        got = {int(shot[k]): k for k in told}
        got = pick(like[told].max(0))[0]
    else:
        best = -1
        for k in np.argsort(-score * np.array([length[s] for s in shot]))[:60]:
            some, worth = pick(like[k])
            total = sum(worth[i] * length[s] for s, i in some.items())
            if total > best:
                best, got, seed = total, some, k
    for _ in range(4):
        who = np.array(sorted(got.values()), int)
        if not len(who):
            break
        near_ = np.where(shot[:, None] == shot[who][None], np.nan, like[:, who])                 # never by its own shot
        alike = np.sort(np.nan_to_num(near_, nan=-1), 1)[:, ::-1][:, :5]
        count = (alike >= 0).sum(1)
        as_lead = np.where(count > 0, np.where(alike >= 0, alike, 0).sum(1) / np.maximum(count, 1), like[:, who].max(1))
        if told:
            as_lead = np.maximum(as_lead - .05, like[told].max(0))
        elif few:
            as_lead = np.maximum(as_lead, like[seed])
        for t, v in zip(found, as_lead):
            t["like"] = float(v)
        new = pick(as_lead)[0]
        if new == got:
            break
        got = new
    for s, k in got.items():                   # the face alone was followed, and its body as well: the body tells more
        if "seen" not in found[k]:
            same = [i for i in np.flatnonzero((shot == s) & ~beside[k] & (first <= last[k]) & (last >= first[k]))
                    if "seen" in found[i] and found[i].get("like", 0) > .6]
            got[s] = max(same, key=lambda i: score[i], default=k)
    return {s: joined(found[k], [t for t in found if t["shot"] == s]) for s, k in got.items()}


def joined(t, some):
    """The track with the other pieces of the same person in this shot: found again after a while hidden."""
    at, who = list(t["at"]), list(t["who"])
    for u in sorted(some, key=lambda u: -u["score"]):
        if u is t:
            continue
        x = np.median([p["head"] for p in u["who"]], 0)
        others = [v for v in some if v is not u and v["at"][0] < u["at"][-1] and v["at"][-1] > u["at"][0] and v["score"] > .5 * u["score"]
                  and len(v["at"]) > 2 and np.linalg.norm(np.median([p["head"] for p in v["who"]], 0) - x) > 1.5 * (x[2] - x[0])]
        if likeness(u["model"], t["model"]) > .7 or u["big"] and len(u["at"]) > 3 and not others:       # alone: in another light
            more = [(i, p) for i, p in zip(u["at"], u["who"]) if not at[0] <= i <= at[-1]]
            order = sorted([*zip(at, who), *more], key=lambda o: o[0])
            at, who = [o[0] for o in order], [o[1] for o in order]
    return t if len(at) == len(t["at"]) else {**t, "at": at, "who": who}


def looks(track, a, b):
    """Their colours at each frame a..b, from the nearest look: the light changes inside a shot."""
    at = np.array(track["at"])
    return [(p["tones"], p["seen"]) for p in (track["who"][int(np.abs(at - i).argmin())] for i in range(a, b))]


def boxes(track, a, b):
    """The box to expect at each frame a..b, between the looks; nan where they were not seen."""
    at, box = np.array(track["at"]), np.array([p["box"] for p in track["who"]])
    i = np.arange(a, b)
    out = np.stack([np.interp(i, at, box[:, k]) for k in range(4)], 1)
    out[(i < at[0] - EVERY) | (i > at[-1] + EVERY)] = np.nan
    return out
