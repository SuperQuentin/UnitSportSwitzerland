"""A made-up concert for the self-check: a performer who walks, turns, waves and hops on a stage, a dancer beside them, three
cameras with cuts, a close-up, a shot without them; a detector that knows the truth and spoils it; a song and a noisy clip of it."""
import subprocess
import wave

import cv2
import numpy as np

from .body import retarget, turned
from .common import FPS, ffmpeg

W, H = 640, 360
SECONDS, SONG, OFFSET = 44.0, 70.0, 12.345
# azimuth deg (0: from the audience), distance m, lens (picture heights), height the camera looks at m, pan speed rad/s
CAMS = {"front": (0, 9.0, 2.2, 1.1, 0), "left": (-48, 7.0, 1.9, 1.1, 0), "right": (38, 11.0, 3.0, 1.1, .035), "close": (8, 9.0, 11.0, 1.75, 0)}
SHOTS = [(0, "front"), (5, "left"), (9, "front"), (13.2, "right"), (17.2, "close"), (20, "front"), (23, "crowd"), (25, "left"),
         (29, "right"), (33.4, "front"), (38, "left"), (41, "front")]
LOST, FLIPPED, HIDDEN = (10.4, 11.6), (30.6, 31.0), (18.4, 19.2)    # nobody found; left and right mixed up; a microphone at the mouth
HOPS = (6.5, 35.0)


def shot_at(t):
    return max(i for i, (s, _) in enumerate(SHOTS) if t >= s - 1e-6)


def camera(t):
    i = shot_at(t)
    name = SHOTS[i][1]
    az, dist, f, look, pan = CAMS["front" if name == "crowd" else name]
    az, pan = np.radians(az), pan * (t - SHOTS[i][0] - 2)
    if name == "close":                        # the operator follows the face
        x, z, _ = spot(t)
        pan = np.arctan2(np.cos(az) * x - np.sin(az) * z, dist - np.sin(az) * x - np.cos(az) * z)
    return name, az, dist, f, look, pan


def spot(t, who=0):
    """x, z, yaw on the stage."""
    if who:
        return np.array([1.9 + .2 * np.sin(t), -1.2, .3 * np.sin(1.3 * t)])
    return np.array([1.1 * np.sin(.45 * t), .7 * np.sin(.31 * t + 1), .75 * np.sin(.6 * t) + .25 * np.sin(1.7 * t)])


def hop(t):
    return max([0] + [.28 * (1 - ((t - h) / .24) ** 2) for h in HOPS if abs(t - h) < .24])


def figure(t, who=0):
    """33 landmarks, body-local, facing +z, y up from the hips' height, in this person's own size (bones not the game's)."""
    b = t * 2 * np.pi * (1.0 if who == 0 else 1.25)
    p = np.zeros((33, 3))
    lean = .1 * np.sin(b / 2)
    up = np.array([np.sin(lean), np.cos(lean), .03])
    up /= np.linalg.norm(up)
    twist = .2 * np.sin(b / 2 + 1)
    across = np.array([np.cos(twist), 0, -np.sin(twist)])
    p[11], p[12] = .56 * up + .2 * across, .56 * up - .2 * across
    head = p[11:13].mean(0) + .22 * up
    p[7], p[8] = head + (.075, 0, 0), head - (.075, 0, 0)
    p[0] = head + (0, -.02, .1)
    for i, x in zip((1, 2, 3, 4, 5, 6, 9, 10), (.02, .03, .045, -.02, -.03, -.045, .025, -.025)):
        p[i] = head + (x, -.06 if i > 8 else .03, .09)
    d = lambda a, g, s: np.array([s * np.cos(a) * np.cos(g), np.sin(a), np.cos(a) * np.sin(g)])
    for s, sh, el, wr, hp, kn, an, toe, ph in ((1, 11, 13, 15, 23, 25, 27, 31, 0), (-1, 12, 14, 16, 24, 26, 28, 32, np.pi)):
        p[el] = p[sh] + .30 * d(-.5 + .7 * np.sin(b / 2 + ph), .5, s)
        p[wr] = p[el] + .27 * d(.3 + .9 * np.sin(b / 2 + ph), .9, s)
        p[wr + 2] = p[wr + 4] = p[wr + 6] = p[wr] + (0, .06, .03)
        bend = .25 + .25 * max(0, np.sin(b / 2 + ph))
        p[hp] = (.11 * s, 0, 0)
        p[kn] = p[hp] + .45 * np.array([.08 * s, -np.cos(bend), np.sin(bend)])
        p[an] = p[kn] + .43 * np.array([.03 * s, -np.cos(.6 * bend), -np.sin(.6 * bend)])
        p[toe] = p[an] + (.03 * s, -.06, .17)
        p[an + 2] = p[an] + (0, -.05, -.04)
    return p


def floor_of(p):
    return min(p[[27, 28], 1].min() - .085, p[[31, 32], 1].min() - .03)


def truth(t):
    """(17 joints as the game wants them, x z yaw, mouth open)."""
    j = retarget(figure(t)[None])[0]
    j[:, 1] += hop(t)
    return j, spot(t), .5 + .5 * np.sin(t * 2 * np.pi * 1.5)


def seen(t, who=0):
    """(33 x px py, 33 world in MediaPipe's axes) without noise, by the camera on air."""
    name, az, dist, f, look, pan = camera(t)
    x, z, yaw = spot(t, who)
    local = figure(t, who)
    p = turned(local[None], np.array([yaw]))[0]
    at = p + (x, -floor_of(local) + (hop(t) if who == 0 else 0), z)
    c = turned(at[None], np.array([-az]))[0]                     # into the camera's axes
    d, up = dist - c[:, 2], c[:, 1] - look
    a = np.arctan2(c[:, 0], d) - pan
    px = np.stack([W / 2 + f * H * np.tan(a), H / 2 - f * H * up / d], 1)
    hips = c[23:25].mean(0)
    ray = np.arctan2(hips[0], dist - hips[2])                    # the model sees a crop: as if the camera looked straight at them
    w = turned((c - hips)[None], np.array([ray]))[0]
    return px, w * (1, -1, -1)


def hands(t):
    """The own right hand closes and opens every 1.5 s, the left stays open."""
    return np.array([float(t // 1.5 % 2), 1.0])


class Fake:
    """Stands in for detect.MediaPipe: the truth with noise, holes, and its usual mistakes."""

    def poses(self, frame, t, box):
        name = camera(t)[0]
        rng, out = np.random.default_rng(int(round(t * 1000))), []
        for who in (0, 1):
            if who == 0 and (name == "crowd" or LOST[0] < t < LOST[1] or rng.random() < .05):
                continue
            px, w = seen(t, who)
            c = px[[11, 12]].mean(0)
            if box is not None and not (box[0] <= c[0] <= box[2] and box[1] <= c[1] <= box[3]) or not (0 < c[0] < W and 0 < c[1] < H):
                continue
            inside = (px[:, 0] > 0) & (px[:, 0] < W) & (px[:, 1] > 0) & (px[:, 1] < H)
            size = abs(px[11, 1] - px[23, 1]) / .56
            img = np.concatenate([px + rng.normal(0, .012 * size, (33, 2)), np.where(inside, .95, .05)[:, None]], 1)
            w = w * rng.normal(.93, .02) + rng.normal(0, 1, (33, 3)) * (.012, .012, .03)
            if who == 0 and FLIPPED[0] < t < FLIPPED[1]:
                swap = np.arange(33)
                swap[7:33] = [8, 7, 10, 9] + [i + 1 if i % 2 else i - 1 for i in range(11, 33)]
                img, w = img[swap], w[swap] * (1, 1, -1)
            out.append((img.astype(np.float32), w.astype(np.float32)))
        return out

    def hands(self, frame, t, img):
        rng = np.random.default_rng(int(round(t * 1000)) + 7)
        return np.where(rng.random(2) < .5, .98 + .77 * hands(t) + rng.normal(0, .1, 2), np.nan).astype(np.float32)

    def faces(self, frame, t, box):
        if camera(t)[0] == "crowd":
            return []
        out = []
        for who in (0, 1):
            px, w = seen(t, who)
            size = abs(px[11, 1] - px[23, 1]) / .56 * .2
            c = px[[7, 8]].mean(0)
            line = (w[7] - w[8]) * (1, -1, -1)
            yaw = np.arctan2(-line[2], line[0])
            if abs(yaw) > 1.2 or size < 12 or box is not None and not (box[0] <= c[0] <= box[2] and box[1] <= c[1] <= box[3]):
                continue
            raw = np.zeros(11, np.float32)
            raw[0] = .05 + .6 * truth(t)[2] if who == 0 else .05
            raw[4] = .3 * (1 - truth(t)[2])
            out.append({"raw": raw + np.random.default_rng(int(t * 1000)).normal(0, .01, 11).astype(np.float32),
                        "box": (*(c - size / 2), *(c + size / 2)), "eyes": c - (0, size * .15), "lips": c + (0, size * .3), "yaw": yaw, "cover": .8 if HIDDEN[0] < t < HIDDEN[1] else .05})
        return out


def backdrop(seed):
    rng = np.random.default_rng(seed)
    img = cv2.resize(rng.integers(20, 110, (12, 40, 3), np.uint8), (2400, H), interpolation=cv2.INTER_CUBIC)
    for _ in range(500):
        x, y, s = rng.integers(0, 2400), rng.integers(0, H), rng.integers(4, 18)
        cv2.rectangle(img, (int(x), int(y)), (int(x + s), int(y + s)), rng.integers(0, 255, 3).tolist(), -1)
    return img


def make_video(path, sound):
    """Simple coloured figures: only the colours, the cuts and the backgrounds matter to what is under test."""
    walls = {n: backdrop(i) for i, n in enumerate([*CAMS, "crowd"])}
    p = subprocess.Popen(ffmpeg("-y", "-f", "rawvideo", "-pix_fmt", "rgb24", "-s", f"{W}x{H}", "-r", FPS, "-i", "-", "-i", sound,
                                "-c:v", "libx264", "-preset", "veryfast", "-crf", 20, "-pix_fmt", "yuv420p", "-c:a", "aac", path), stdin=subprocess.PIPE)
    for i in range(int(SECONDS * FPS)):
        t = i / FPS
        name, _, _, f, _, pan = camera(t)
        x = int(1200 - W / 2 + f * H * np.tan(pan))
        img = walls[name][:, x:x + W].copy()
        for who, top, legs in ((1, (40, 200, 60), (30, 60, 200)), (0, (220, 40, 40), (240, 220, 60))):
            if who == 0 and name == "crowd":
                continue
            q = seen(t, who)[0]
            at = lambda k: tuple(int(v) for v in np.clip(q[k], -3000, 3000))
            thick = max(2, int(abs(q[11, 1] - q[23, 1]) * .22))
            for a, b, c in ((23, 25, legs), (25, 27, legs), (24, 26, legs), (26, 28, legs), (11, 13, top), (13, 15, top), (12, 14, top), (14, 16, top)):
                cv2.line(img, at(a), at(b), c, thick)
            cv2.fillConvexPoly(img, cv2.convexHull(np.array([at(k) for k in (11, 12, 24, 23)])), top)
            m = abs(q[11, 1] - q[23, 1]) / .56
            cv2.circle(img, tuple(int(v) for v in q[[7, 8]].mean(0) - (0, .06 * m)), max(2, int(.17 * m)), (150, 80, 30) if who == 0 else (20, 20, 25), -1)
            cv2.ellipse(img, tuple(int(v) for v in q[0] + (0, .02 * m)), (max(1, int(.09 * m)), max(1, int(.12 * m))), 0, 0, 360, (225, 180, 150), -1)
        p.stdin.write(img.tobytes())
    p.stdin.close()
    if p.wait():
        raise RuntimeError("ffmpeg could not write the check's video")


def make_song(song, clip, rate=22050):
    """A song that never quite repeats, and SECONDS of it from OFFSET heard in a crowd: dull, quiet and noisy."""
    rng = np.random.default_rng(3)
    n = int(SONG * rate)
    x, t = np.zeros(n + rate), 0.0
    k = np.arange(rate // 2) / rate
    while t < SONG:
        i, f = int(t * rate), 110 * 2 ** (rng.integers(0, 24) / 12)
        x[i:i + len(k)] += .3 * np.exp(-6 * k) * sum(np.sin(2 * np.pi * f * h * k) / h for h in (1, 2, 3, 5))
        if rng.random() < .6:
            x[i:i + len(k)] += .4 * np.exp(-25 * k) * rng.normal(0, 1, len(k))
        t += .125 * rng.choice([1, 2, 2, 3, 4])
    x = x[:n]
    a = int(OFFSET * rate)
    y = np.convolve(x[a:a + int(SECONDS * rate)], np.ones(6) / 6, "same") * .3
    y += rng.normal(0, 1, len(y)) * y.std() * .7 * (1 + .5 * np.sin(np.arange(len(y)) / rate))
    for path, v in ((song, x), (clip, y)):
        with wave.open(str(path), "wb") as f:
            f.setparams((1, 2, rate, 0, "NONE", ""))
            f.writeframes((np.clip(v / np.abs(v).max() * .8, -1, 1) * 32767).astype("<i2").tobytes())
