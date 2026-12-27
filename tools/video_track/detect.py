"""Pictures in, numbers out: the only part that sees the video. Nothing here keeps or writes a picture.

A detector has three functions, so a check can put its own in place of MediaPipe:
  poses(frame, t, box) -> [(img 33x3: x px, y px, visibility; world 33x3: m, MediaPipe's axes)]
  hands(frame, t, img) -> 2 floats: how open each hand of the body img is as read (hands.openness), the own right first, nan for none
  faces(frame, t, box) -> [{"raw": 11 floats (RAW), "box": x0 y0 x1 y1, "eyes" and "lips": x y px, "yaw": rad, "cover": share of the mouth hidden}]
box (x0, y0, x1, y1 px) is where to look; None is the whole frame.
"""
import shutil
import ssl
import subprocess
import urllib.request
from pathlib import Path

import cv2
import numpy as np

from . import hands, quiet
from .common import FPS, Fail, ffmpeg

CACHE = Path.home() / ".cache" / "refsheet"    # shared with tools/refsheet
MODELS = "https://storage.googleapis.com/mediapipe-models/"
URL = {"pose_landmarker_full.task": "pose_landmarker/pose_landmarker_full/float16/1/",
       "face_landmarker.task": "face_landmarker/face_landmarker/float16/1/",
       "hand_landmarker.task": "hand_landmarker/hand_landmarker/float16/1/"}
HANDS = "hand_landmarker.task"                 # without this one everything but the hands is tracked
RAW = ["jawOpen", "mouthStretch", "mouthSmile", "mouthPucker", "mouthFunnel", "mouthPress", "mouthClose", "mouthFrown",
       "browInnerUp", "browOuterUp", "browDown"]
TORSO = [11, 12, 23, 24]


def missing_models():
    return [n for n in URL if not (CACHE / n).exists()]


def certificates():
    """This machine's certificates, or certifi's list where Python cannot read them (Anaconda on Windows)."""
    try:
        return ssl.create_default_context()
    except ssl.SSLError:
        import certifi
        return ssl.create_default_context(cafile=certifi.where())


def get_models():
    CACHE.mkdir(parents=True, exist_ok=True)
    for name in missing_models():
        print(f"downloading {MODELS}{URL[name]}{name} to {CACHE}", flush=True)
        part = CACHE / (name + ".part")
        try:
            with urllib.request.urlopen(MODELS + URL[name] + name, context=certificates(), timeout=60) as src, open(part, "wb") as out:
                shutil.copyfileobj(src, out)
        except (OSError, ImportError) as e:
            raise Fail(f"{name}: download failed ({e})")
        part.replace(CACHE / name)


class MediaPipe:
    def __init__(self):
        quiet.no_network()
        from mediapipe.tasks.python import BaseOptions, vision
        base = lambda name: BaseOptions(model_asset_buffer=(CACHE / name).read_bytes())
        self.pose = vision.PoseLandmarker.create_from_options(vision.PoseLandmarkerOptions(
            base_options=base("pose_landmarker_full.task"), num_poses=4, min_pose_detection_confidence=.4,
            min_pose_presence_confidence=.4))
        self.face = vision.FaceLandmarker.create_from_options(vision.FaceLandmarkerOptions(
            base_options=base("face_landmarker.task"), num_faces=3, output_face_blendshapes=True,
            output_facial_transformation_matrixes=True, min_face_detection_confidence=.4, min_face_presence_confidence=.4))

        self.hand = vision.HandLandmarker.create_from_options(vision.HandLandmarkerOptions(
            base_options=base(HANDS), num_hands=1, min_hand_detection_confidence=.2,
            min_hand_presence_confidence=.2)) if (CACHE / HANDS).exists() else None

    def hands(self, frame, t, img):
        """Each hand is cut out standing up, as the model knows them best, closer and then wider."""
        import mediapipe as mp
        out = np.full(2, np.nan, np.float32)
        if self.hand is None:
            return out
        h, w = frame.shape[:2]
        size = max(np.linalg.norm(img[11:13, :2].mean(0) - img[23:25, :2].mean(0)), 1.2 * np.linalg.norm(img[11, :2] - img[12, :2]))
        for s, (wrist, little, index) in enumerate(((16, 18, 20), (15, 17, 19))):
            way = img[[little, index], :2].mean(0) - img[wrist, :2]
            up = way / (np.linalg.norm(way) + 1e-6)
            mid = img[wrist, :2] + .16 * size * up
            if img[wrist, 2] < .5 or not (0 < mid[0] < w and 0 < mid[1] < h) or size < 40:
                continue
            for r in (.30 * size, .45 * size):
                k = 128 / r
                m = np.array([[-up[1], up[0], 0], [-up[0], -up[1], 0]]) * k
                m[:, 2] = 128 - m[:, :2] @ mid
                part = cv2.warpAffine(frame, m, (256, 256), flags=cv2.INTER_CUBIC if k > 1 else cv2.INTER_AREA)
                got = self.hand.detect(mp.Image(image_format=mp.ImageFormat.SRGB, data=np.ascontiguousarray(part)))
                if not got.hand_landmarks:
                    continue
                p = np.array([[q.x, q.y] for q in got.hand_landmarks[0]]) * 256 / k / size      # in trunk lengths
                off = np.linalg.norm(p[0] - np.array([128, 128 + .16 * size * k]) / k / size)
                if off < .16 and .05 < np.linalg.norm(p[9] - p[0]) < .32:                       # this hand, not the other or a lamp
                    out[s] = hands.openness(np.array([[q.x, q.y, q.z] for q in got.hand_world_landmarks[0]]))
                    break
        return out

    @staticmethod
    def _crop(frame, box, low, high):
        """The box as an mp.Image whose long side is low..high px (small people are enlarged), and px -> frame."""
        import mediapipe as mp
        h, w = frame.shape[:2]
        x0, y0, x1, y1 = (0, 0, w, h) if box is None else (max(0, int(box[0])), max(0, int(box[1])), min(w, int(box[2]) + 1), min(h, int(box[3]) + 1))
        if x1 - x0 < 16 or y1 - y0 < 16:
            return None, 0, 0, 0, 0
        part = frame[y0:y1, x0:x1]
        side = max(part.shape[:2])
        k = min(4, low / side) if side < low else high / side if side > high else 1
        if k != 1:
            part = cv2.resize(part, None, fx=k, fy=k, interpolation=cv2.INTER_CUBIC if k > 1 else cv2.INTER_AREA)
        return mp.Image(image_format=mp.ImageFormat.SRGB, data=np.ascontiguousarray(part)), x0, y0, x1 - x0, y1 - y0

    def poses(self, frame, t, box):
        img, x, y, w, h = self._crop(frame, box, 512, 960)
        if img is None:
            return []
        r = self.pose.detect(img)
        return [(np.array([[x + p.x * w, y + p.y * h, p.visibility] for p in a], np.float32),
                 np.array([[p.x, p.y, p.z] for p in b], np.float32)) for a, b in zip(r.pose_landmarks, r.pose_world_landmarks)]

    def faces(self, frame, t, box):
        img, x, y, w, h = self._crop(frame, box, 320, 960)
        if img is None:
            return []
        r, out = self.face.detect(img), []
        for pts, shapes, m in zip(r.face_landmarks, r.face_blendshapes, r.facial_transformation_matrixes):
            b = {s.category_name: s.score for s in shapes}
            raw = [b[k] if k in b else (b[k + "Left"] + b[k + "Right"]) / 2 for k in RAW]
            p = np.array([[x + q.x * w, y + q.y * h] for q in pts], np.float32)
            out.append({"raw": np.array(raw, np.float32), "box": (*p.min(0), *p.max(0)), "eyes": p[[33, 263]].mean(0), "lips": p[[61, 291]].mean(0),
                        "yaw": float(np.arctan2(m[0, 2], m[2, 2])), "cover": covered(frame, p)})
        return out


def covered(frame, p):
    """Share of the skin round the mouth and chin that does not look like the cheeks: a microphone, a hand, a mask."""
    x0, y0 = np.maximum(0, p.min(0).astype(int) - 2)
    x1, y1 = p.max(0).astype(int) + 3
    part = frame[y0:y1, x0:x1]
    if part.size == 0 or part.shape[1] < 12:
        return 1.0
    lab = cv2.cvtColor(part.astype(np.float32) / 255, cv2.COLOR_RGB2LAB)

    def area(ids):
        m = np.zeros(part.shape[:2], np.uint8)
        cv2.fillConvexPoly(m, cv2.convexHull(np.round(p[ids] - (x0, y0)).astype(np.int32)), 1)
        return m > 0
    cheeks = area([50, 117, 118, 101, 205]) | area([280, 346, 347, 330, 425])
    round_ = area([2, 98, 327, 206, 426, 210, 430, 176, 400, 152]) & ~area([61, 40, 37, 0, 267, 270, 291, 321, 314, 17, 84, 91])
    if cheeks.sum() < 6 or round_.sum() < 12:
        return 1.0
    skin, look = np.median(lab[cheeks], 0), lab[round_]
    dark = look[:, 0] < .5 * skin[0]
    other = np.linalg.norm(look[:, 1:] - skin[1:], axis=1) > 22
    return float((dark | other).mean())


# ---------------------------------------------------------------- one person in one frame

def head_box(img):
    p = img[:11, :2]
    size = max(1.9 * np.ptp(p, 0).max(), .42 * np.linalg.norm(img[11:13, :2].mean(0) - img[23:25, :2].mean(0)))
    c = p.mean(0)
    return np.array([c[0] - size * .75, c[1] - size * .8, c[0] + size * .75, c[1] + size * .7])


def body_box(img):
    p = img[img[:, 2] > .4, :2] if (img[:, 2] > .4).sum() >= 6 else img[:, :2]
    h = head_box(img)
    return np.array([*np.minimum(p.min(0), h[:2]), *np.maximum(p.max(0), h[2:])])


def grown(box, k):
    """A square round the box, k times its long side."""
    c, r = (box[:2] + box[2:]) / 2, k * max(box[2] - box[0], box[3] - box[1]) / 2
    return np.array([c[0] - r, c[1] - r, c[0] + r, c[1] + r])


GRID = np.stack(np.meshgrid(np.linspace(.15, .85, 11), np.linspace(.08, .92, 14)), -1).reshape(-1, 2)


WEIGH = np.array([1.2, .6, .8, .5])    # top, legs, hair, face: how much each tells people apart


def colours(frame, person):
    """Colours of top, legs, hair and face (Lab at the darkest fifth, the middle and the brightest fifth), and which are seen.
    Read at points inside the body only: a box round it would hold the background, which everybody shares."""
    h, w = frame.shape[:2]
    q, parts = person["img"], [np.zeros((0, 2))] * 4
    quad = lambda a, b, c, d: (a + GRID[:, :1] * (b - a)) * (1 - GRID[:, 1:]) + (c + GRID[:, :1] * (d - c)) * GRID[:, 1:]
    if q is not None:
        size = np.linalg.norm(q[11:13, :2].mean(0) - q[23:25, :2].mean(0))
        if q[TORSO, 2].min() > .4:
            parts[0] = quad(*q[[11, 12, 23, 24], :2])
        elif q[11:13, 2].min() > .6:           # only the shoulders in the picture
            down = np.array([0, .5 * np.linalg.norm(q[11, :2] - q[12, :2])])
            parts[0] = quad(q[11, :2], q[12, :2], q[11, :2] + down, q[12, :2] + down)
        if q[23:27, 2].min() > .4:
            t, thick = np.linspace(.1, .9, 40)[:, None], np.array([.12 * size, 0])
            parts[1] = np.concatenate([q[a, :2] + t * (q[b, :2] - q[a, :2]) + k * thick for a, b in ((23, 25), (24, 26)) for k in (-.4, 0, .4)])
        eyes, lips = q[[2, 5], :2].mean(0), q[[9, 10], :2].mean(0)
    else:
        x0, y0, x1, y1 = person["head"]
        parts[0] = np.array([x0, y1]) + GRID * (x1 - x0, (y1 - y0) * .5)
        eyes, lips = person["face"]["eyes"], person["face"]["lips"]
    up = eyes - lips                           # the head turned or leaning takes its hair with it
    long = max(np.linalg.norm(up), .5 * (person["head"][2] - person["head"][0]) * .45)
    up = up / (np.linalg.norm(up) + 1e-6) * long
    side = np.array([-up[1], up[0]])
    if q is None or q[[2, 5], 2].min() > .3:
        parts[2] = quad(eyes - side + 1.75 * up, eyes + side + 1.75 * up, eyes - side + 1.0 * up, eyes + side + 1.0 * up)
        parts[3] = quad(eyes - .55 * side - .1 * up, eyes + .55 * side - .1 * up, eyes - .45 * side - .8 * up, eyes + .45 * side - .8 * up)
    tones, seen = np.zeros((4, 9), np.float32), np.zeros(4, bool)
    for i, p in enumerate(parts):
        p = np.round(p).astype(int)
        p = p[(p[:, 0] >= 0) & (p[:, 0] < w) & (p[:, 1] >= 0) & (p[:, 1] < h)]
        if len(p) < 40:
            continue
        lab = cv2.cvtColor(frame[p[:, 1], p[:, 0]][None].astype(np.float32) / 255, cv2.COLOR_RGB2LAB)[0] * (.55, 1, 1)
        order = np.sort(lab, 0)
        tones[i], seen[i] = order[[len(p) // 5, len(p) // 2, len(p) * 4 // 5]].ravel(), True
    return tones, seen


def person(frame, img=None, world=None, face=None):
    p = {"img": img, "world": world, "face": face}
    if img is not None:
        p["box"], p["head"] = body_box(img), head_box(img)
    else:
        x0, y0, x1, y1 = face["box"]
        w, h = x1 - x0, y1 - y0
        p["head"] = np.array([x0 - .2 * w, y0 - .3 * h, x1 + .2 * w, y1 + .1 * h])
        p["box"] = np.array([x0 - w, y0 - .4 * h, x1 + w, y1 + 2.5 * h])
    p["tones"], p["seen"] = colours(frame, p)
    return p


def face_of(head, faces):
    c = (head[:2] + head[2:]) / 2
    near = [(np.hypot(*((np.array(f["box"][:2]) + f["box"][2:]) / 2 - c)), i) for i, f in enumerate(faces)]
    near = [n for n in near if n[0] < .55 * (head[2] - head[0])]
    return faces[min(near)[1]] if near else None


def everyone(det, frame, t):
    """Everybody in the frame; small people are looked for again in enlarged tiles."""
    h, w = frame.shape[:2]
    found = det.poses(frame, t, None)
    tall = max((np.ptp(body_box(i)[1::2]) for i, _ in found), default=0)
    if tall < .5 * h:
        n = max(2, int(np.ceil(w / h * 1.5)))
        for x in np.linspace(0, max(0, w - h), n):
            found += det.poses(frame, t, (x, 0, x + h, h))
        found += det.poses(frame, t, (w / 2 - h * .3, h * .3, w / 2 + h * .3, h * .9))
    kept = []
    for img, world in sorted(found, key=lambda f: -f[0][TORSO, 2].mean()):
        c, size = img[TORSO, :2].mean(0), np.linalg.norm(img[11:13, :2].mean(0) - img[23:25, :2].mean(0)) + 1
        if img[11:13, 2].min() > .3 and all(np.linalg.norm(c - k[0][TORSO, :2].mean(0)) > .5 * size for k in kept):
            kept.append((img, world))
    out, used = [], []
    faces = det.faces(frame, t, None)
    for img, world in kept:
        head = head_box(img)
        f = face_of(head, faces) or face_of(head, det.faces(frame, t, grown(head, 1.3)))
        used.append(id(f))
        out.append(person(frame, img, world, f))
    for f in faces:                            # a face without a body, unless a body found badly is under it
        c = (np.array(f["box"][:2]) + f["box"][2:]) / 2
        over = [p for p in out if p["img"] is not None and np.all(np.abs(c - (p["head"][:2] + p["head"][2:]) / 2) < .8 * (p["head"][2:] - p["head"][:2]))]
        if id(f) not in used and not any(p["face"] is not None for p in over):
            if over:
                over[0]["face"] = f
            else:
                out.append(person(frame, face=f))
    return out


# ---------------------------------------------------------------- reading frames

def decode(video, start, a, b, w, h):
    """(index, RGB) of the frames a..b of the 25 Hz grid that begins at `start` s."""
    p = subprocess.Popen(ffmpeg("-ss", f"{start + a / FPS:.4f}", "-t", f"{(b - a) / FPS + .1:.3f}", "-i", video, "-an", "-vf",
                                f"fps={FPS}:start_time=0,scale={w}:{h}", "-f", "rawvideo", "-pix_fmt", "rgb24", "-"),
                         stdout=subprocess.PIPE, stderr=subprocess.DEVNULL)
    try:
        for i in range(a, b):
            data = p.stdout.read(w * h * 3)
            if len(data) < w * h * 3:
                return
            yield i, np.frombuffer(data, np.uint8).reshape(h, w, 3)
    finally:
        p.kill()
        p.stdout.close()
        p.wait()


_det = None


def begin(make):
    """In each worker: one detector for its whole life."""
    global _det
    cv2.setNumThreads(1)
    _det = make()


EVERY = 8              # frames between two looks at everybody
FLOW_W = 480


def scan(job):
    """First pass over frames a..b: everybody every EVERY frames, and how the camera moves from frame to frame."""
    video, start, a, b, w, h, first = job      # first: bool per frame of the clip, True at a shot's start
    n = b - a
    move = np.tile(np.array([[1, 0, 0], [0, 1, 0]], np.float32), (n, 1, 1))
    sure = np.zeros(n, np.float32)
    people, marks, last, boxes = {}, {}, None, []
    orb = cv2.ORB_create(700)
    k = min(1, FLOW_W / w)
    back = a - (a > 0 and not first[a])
    begins = np.maximum.accumulate(np.where(first, np.arange(len(first)), 0))
    for i, frame in decode(video, start, back, b, w, h):
        grey = cv2.cvtColor(cv2.resize(frame, None, fx=k, fy=k, interpolation=cv2.INTER_AREA), cv2.COLOR_RGB2GRAY)
        since = i - begins[i]
        if i >= a and (since % EVERY == 2 or i == back):
            people[i] = everyone(_det, frame, start + i / FPS)
            boxes = [p["box"] * k for p in people[i]]
        off = np.full(grey.shape, 255, np.uint8)
        for x0, y0, x1, y1 in boxes:
            m = .08 * (y1 - y0)
            off[max(0, int(y0 - m)):max(0, int(y1 + m)), max(0, int(x0 - m)):max(0, int(x1 + m))] = 0
        if i >= a and since == 2:              # the shot's landmarks of the place, to know the camera again
            kp, de = orb.detectAndCompute(grey, off)
            marks[i] = (centred(np.array([q.pt for q in kp], np.float32).reshape(-1, 2) / k, w, h), de)
        if last is not None and i >= a and not first[i]:
            move[i - a], sure[i - a] = moved(last, grey, off, w, h, k)
        elif first[i] and i >= a:
            sure[i - a] = 1
        last = grey
    return a, move, sure, people, marks


def centred(p, w, h):
    """px -> from the picture's middle, in picture heights."""
    return (p - np.array([w, h], np.float32) / 2) / h


def similar(src, dst, limit):
    """(2x3 turn-zoom-shift from src to dst, share of the points that agree)."""
    m, ok = cv2.estimateAffinePartial2D(src.astype(np.float32), dst.astype(np.float32), method=cv2.RANSAC, ransacReprojThreshold=limit)
    return (None, 0) if m is None else (m, float(ok.mean()) * (ok.sum() >= 8))


def moved(last, grey, off, w, h, k):
    """This frame's points -> where they were in the last frame."""
    still = np.array([[1, 0, 0], [0, 1, 0]], np.float32)
    p = cv2.goodFeaturesToTrack(last, 160, .01, 9, mask=off)
    if p is None or len(p) < 10:
        return still, 0
    q, ok, _ = cv2.calcOpticalFlowPyrLK(last, grey, p, None, winSize=(17, 17), maxLevel=3)
    ok = ok.ravel() > 0
    if ok.sum() < 10:
        return still, 0
    a, b = p[ok].reshape(-1, 2), q[ok].reshape(-1, 2)
    if np.median(np.abs(a - b)) < .04:         # a camera on its stand: no drift from adding up noise
        return still, 1
    m, share = similar(centred(b / k, w, h), centred(a / k, w, h), 1.2 / (h * k))
    if m is None or not .8 < np.hypot(m[0, 0], m[1, 0]) < 1.25:
        return still, 0
    return m, share


def likeness(a, b):
    """0..1 of two people's colours (tones, seen); .6 and up is usually one person in one light."""
    w = WEIGH * (a[1] & b[1])
    if w.sum() < .5:
        return .5                              # nothing to compare
    far = np.linalg.norm(a[0] - b[0], axis=1) / 3 ** .5
    return float((np.exp(-far / 25) * w).sum() / w.sum())


def follow(job):
    """Second pass: the lead only, in every frame. guess[i] = the box to expect (nan: not there), models[i] = its colours."""
    video, start, a, b, w, h, guess, models = job
    n = b - a
    img, world = np.full((n, 33, 3), np.nan, np.float32), np.full((n, 33, 3), np.nan, np.float32)
    raw, face = np.full((n, len(RAW)), np.nan, np.float32), np.full((n, 3), np.nan, np.float32)    # yaw, height px, covered
    hand = np.full((n, 2), np.nan, np.float32)
    mouth = np.full((n, 2), np.nan, np.float32)    # the lips' middle, px, where a face was found
    todo = np.flatnonzero(~np.isnan(guess[:, 0]))
    if not len(todo):
        return a, img, world, raw, face, hand, mouth
    box, age = None, 99
    for i, frame in decode(video, start, a + todo[0], a + todo[-1] + 1, w, h):
        k, t = i - a, start + i / FPS
        if np.isnan(guess[k, 0]):
            box = None
            continue
        g = guess[k]
        if box is not None and age < 4 and np.abs(box - g).max() < .6 * max(g[2:] - g[:2]):
            g = box                            # the frame before knows better than the looks EVERY frames apart
        size, some = max(g[2:] - g[:2]), []
        for q, wld in _det.poses(frame, t, grown(g, 1.35)):
            bb = body_box(q)
            cost = np.linalg.norm((bb[:2] + bb[2:] - g[:2] - g[2:]) / 2) / size + .5 * abs(np.log(max(bb[2:] - bb[:2]) / size))
            if cost < .6:
                p = person(frame, q, wld)
                like = likeness((p["tones"], p["seen"]), models[k])
                cost += .8 * (1 - like)
                if like > .4:
                    some.append((cost, p))
        age += 1
        some.sort(key=lambda s: s[0])
        if len(some) > 1 and some[1][0] - some[0][0] < .12 and np.abs(some[1][1]["img"][11:29, :2] - some[0][1]["img"][11:29, :2]).mean() > .05 * size:
            some = []                          # two people who could both be the lead, one before the other
        if some:
            p, age = some[0][1], 0
            box, img[k], world[k] = p["box"], p["img"], p["world"]
            head = p["head"]
            hand[k] = _det.hands(frame, t, p["img"])
        else:
            head = np.array([g[0] + .25 * (g[2] - g[0]), g[1], g[2] - .25 * (g[2] - g[0]), g[1] + .4 * (g[3] - g[1])])
        look_at = grown(head, 1.3)
        f = face_of(head, _det.faces(frame, t, look_at))
        if f:
            raw[k], face[k], mouth[k] = f["raw"], (f["yaw"], f["box"][3] - f["box"][1], f["cover"]), f["lips"]
    return a, img, world, raw, face, hand, mouth
