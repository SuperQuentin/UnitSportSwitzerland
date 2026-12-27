#!/usr/bin/env python3
"""Reference sheet of one person from photos/videos/URLs (#2550). See README.md."""
import argparse, glob, json, math, os, re, shutil, sys, urllib.request
from pathlib import Path
import cv2, numpy as np
from PIL import Image, ImageDraw, ImageFont

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent.parent
IMG_EXT = {".jpg", ".jpeg", ".png", ".bmp", ".webp", ".heic", ".heif"}
VID_EXT = {".mp4", ".mov", ".m4v", ".mkv", ".avi", ".webm"}
CACHE = Path.home() / ".cache" / "refsheet"
MODELS = "https://storage.googleapis.com/mediapipe-models"
MODEL_URL = {"face_landmarker.task": "face_landmarker/face_landmarker/float16/1/",
             "pose_landmarker_full.task": "pose_landmarker/pose_landmarker_full/float16/1/"}
SEG = "mattmdjaga/segformer_b2_clothes"
L_HAIR, L_TOP, L_SKIRT, L_PANTS, L_DRESS, L_SHOE1, L_SHOE2, L_FACE, L_LEG1, L_LEG2, L_ARM1, L_ARM2 = 2, 4, 5, 6, 7, 9, 10, 11, 12, 13, 14, 15
PARTS = {"skin": [L_FACE, L_LEG1, L_LEG2, L_ARM1, L_ARM2], "hair": [L_HAIR], "top": [L_TOP, L_DRESS],
         "bottom": [L_PANTS, L_SKIRT, L_DRESS], "shoes": [L_SHOE1, L_SHOE2]}
BONES = [(11, 12), (11, 13), (13, 15), (12, 14), (14, 16), (11, 23), (12, 24), (23, 24), (23, 25), (25, 27), (24, 26), (26, 28)]


def warn(*a): print("refsheet:", *a, file=sys.stderr)


# ---------------------------------------------------------------- inputs
class Src:
    def __init__(self, path, kind, label, offset=0.0, info=None):
        self.path, self.kind, self.label, self.offset, self.info = str(path), kind, label, offset, info

    def at(self, t):
        return self.label if self.kind == "img" else f"{self.label}#t={t + self.offset:.1f}"


def load_image(p):
    try:
        import pillow_heif; pillow_heif.register_heif_opener()
    except Exception:
        pass
    return cv2.cvtColor(np.array(Image.open(p).convert("RGB")), cv2.COLOR_RGB2BGR)


def parse_section(s):
    def sec(x):
        v = 0.0
        for p in x.split(":"): v = v * 60 + float(p)
        return v
    a, b = s.split("-"); return sec(a), sec(b)


def download(url, name, sections, playlist):
    import yt_dlp
    out = ROOT / "test_output" / "refsheets-input" / name; out.mkdir(parents=True, exist_ok=True)
    fmt = "bv*[height<=1080][ext=mp4]/bv*[height<=1080]/b[height<=1080]"
    if sections and not shutil.which("ffmpeg"):
        warn(f"{url}: --section needs ffmpeg, which is missing; skipped"); return []
    srcs = []
    cached = lambda stem: [f for f in glob.glob(str(out / (stem + ".*"))) if not f.endswith((".part", ".ytdl"))]
    try:
        with yt_dlp.YoutubeDL({"quiet": True, "noplaylist": not playlist, "skip_download": True}) as y:
            info = y.extract_info(url, download=False)
        if info.get("_type") == "playlist":
            if not playlist: warn(f"{url}: is a playlist, pass --playlist to use it; skipped"); return []
            infos = [e for e in info["entries"] if e]
        else:
            infos = [info]
        for inf in infos:
            for sec in (sections or [None]):
                stem = inf["id"] + (f"_{int(sec[0])}-{int(sec[1])}" if sec else "")
                found = cached(stem)  # cache: same video id (and section) is not downloaded again
                if not found:
                    o = {"quiet": True, "noplaylist": True, "format": fmt, "outtmpl": str(out / (stem + ".%(ext)s"))}
                    if sec:
                        o["download_ranges"] = yt_dlp.utils.download_range_func(None, [sec]); o["force_keyframes_at_cuts"] = True
                    with yt_dlp.YoutubeDL(o) as y: y.download([inf.get("webpage_url") or url])
                    found = cached(stem)
                if not found: raise RuntimeError("no file produced")
                lab = inf.get("webpage_url") or url
                srcs.append(Src(found[0], "vid", lab, sec[0] if sec else 0.0,
                                {"url": lab, "title": inf.get("title"), "uploader": inf.get("uploader")}))
    except Exception as e:
        warn(f"{url}: download failed ({str(e).splitlines()[0][:160]}); skipped")
    return srcs


def collect(args):
    srcs = []; secs = [parse_section(s) for s in args.section]
    for item in args.inputs:
        if re.match(r"https?://", item): srcs += download(item, args.name, secs, args.playlist); continue
        p = Path(item)
        if not p.exists(): warn(f"{item}: not found; skipped"); continue
        for f in (sorted(p.iterdir()) if p.is_dir() else [p]):
            e = f.suffix.lower()
            if e in IMG_EXT: srcs.append(Src(f, "img", f.name))
            elif e in VID_EXT: srcs.append(Src(f, "vid", f.name))
            elif not p.is_dir(): warn(f"{f}: unsupported type; skipped")
    return srcs


def frames(srcs, fps, wanted=None, maxn=900):
    """Yield (key, src, t, bgr); frames not in `wanted` are skipped without decoding."""
    for i, s in enumerate(srcs):
        if s.kind == "img":
            if wanted is None or f"{i}:0" in wanted:
                try: yield f"{i}:0", s, 0.0, load_image(s.path)
                except Exception as e: warn(f"{s.label}: unreadable ({e}); skipped")
            continue
        cap = cv2.VideoCapture(s.path)
        vf = cap.get(cv2.CAP_PROP_FPS) or 25; nf = int(cap.get(cv2.CAP_PROP_FRAME_COUNT) or 0)
        step = max(1, round(vf / fps), math.ceil(nf / maxn) if nf else 1); n = 0
        while cap.grab():
            if n % step == 0 and (wanted is None or f"{i}:{n}" in wanted):
                ok, f = cap.retrieve()
                if ok: yield f"{i}:{n}", s, n / vf, f
            n += 1
        cap.release()


def window(s, t0, t1, fps):
    cap = cv2.VideoCapture(s.path); vf = cap.get(cv2.CAP_PROP_FPS) or 25
    n0 = int(t0 * vf); cap.set(cv2.CAP_PROP_POS_FRAMES, n0); step = max(1, round(vf / fps)); n = n0
    while n / vf <= t1 and cap.grab():
        if (n - n0) % step == 0:
            ok, f = cap.retrieve()
            if ok: yield n / vf, f
        n += 1
    cap.release()


# ---------------------------------------------------------------- models
def model_bytes(name):
    p = CACHE / name
    if not p.exists():
        CACHE.mkdir(parents=True, exist_ok=True); print(f"downloading {name} (once) ...")
        urllib.request.urlretrieve(MODELS + "/" + MODEL_URL[name] + name, p)
    return p.read_bytes()


def make_landmarker(kind):
    from mediapipe.tasks.python import BaseOptions, vision
    if kind == "face":
        o = vision.FaceLandmarkerOptions(base_options=BaseOptions(model_asset_buffer=model_bytes("face_landmarker.task")),
                                         output_face_blendshapes=True, num_faces=4,
                                         min_face_detection_confidence=0.3, min_face_presence_confidence=0.3)
        return vision.FaceLandmarker.create_from_options(o)
    o = vision.PoseLandmarkerOptions(base_options=BaseOptions(model_asset_buffer=model_bytes("pose_landmarker_full.task")), num_poses=4)
    return vision.PoseLandmarker.create_from_options(o)


def mp_detect(lm, bgr):
    """Run a landmarker on the frame scaled to a 720..960 px short side (small footage is upscaled)."""
    import mediapipe as mp
    h, w = bgr.shape[:2]; m = min(h, w)
    s = min(3.0, 720 / m) if m < 720 else (960 / m if m > 960 else 1.0)
    img = cv2.resize(bgr, None, fx=s, fy=s, interpolation=cv2.INTER_CUBIC if s > 1 else cv2.INTER_AREA)
    rgb = np.ascontiguousarray(cv2.cvtColor(img, cv2.COLOR_BGR2RGB))
    return lm.detect(mp.Image(image_format=mp.ImageFormat.SRGB, data=rgb)), img


def face_records(lm, bgr):
    res, img = mp_detect(lm, bgr); h, w = bgr.shape[:2]; out = []
    gray = cv2.cvtColor(img, cv2.COLOR_BGR2GRAY); gh, gw = gray.shape
    for pts, bs in zip(res.face_landmarks, res.face_blendshapes):
        a = np.array([[p.x, p.y, p.z] for p in pts], np.float32)
        x0, y0, x1, y1 = a[:, 0].min(), a[:, 1].min(), a[:, 0].max(), a[:, 1].max()
        c = gray[max(0, int(y0 * gh)):int(y1 * gh) + 1, max(0, int(x0 * gw)):int(x1 * gw) + 1]
        if c.size < 64: continue
        d = cv2.resize(cv2.equalizeHist(c), (24, 24), interpolation=cv2.INTER_AREA).astype(np.float32).ravel()
        d = (d - d.mean()) / (d.std() + 1e-6)
        a[:, 0] *= w; a[:, 1] *= h
        out.append({"bbox": (x0 * w, y0 * h, x1 * w, y1 * h), "desc": d, "lm": a,
                    "blend": {b.category_name: b.score for b in bs}})
    return out


def pose_list(lm, fr):
    res, _ = mp_detect(lm, fr)
    return [np.array([[l.x, l.y, l.z, l.visibility] for l in q], np.float32) for q in res.pose_landmarks]


# ---------------------------------------------------------------- colour
def to_lab(rgb):  # (...,3) 0-255 -> (N,3)
    return cv2.cvtColor(np.asarray(rgb, np.float32).reshape(-1, 1, 3) / 255, cv2.COLOR_RGB2LAB).reshape(-1, 3)


def to_rgb(lab):
    a = cv2.cvtColor(np.asarray(lab, np.float32).reshape(-1, 1, 3), cv2.COLOR_LAB2RGB)
    return (np.clip(a, 0, 1).reshape(-1, 3) * 255).round().astype(int)


def wmedian(vals, w):
    vals, w = np.asarray(vals), np.asarray(w, float) + 1e-9; out = []
    for c in range(vals.shape[1]):
        o = np.argsort(vals[:, c]); cs = np.cumsum(w[o]); out.append(vals[o, c][min(len(o) - 1, np.searchsorted(cs, cs[-1] / 2))])
    return np.array(out)


def snap(rgb, palette, conf):
    """Nearest palette index in Lab; low confidence trusts lightness more than chroma."""
    lab = to_lab(rgb)[0]; pl = to_lab(palette); w = 0.05 + 0.95 * conf ** 2
    return int(np.argmin((lab[0] - pl[:, 0]) ** 2 + w * ((lab[1] - pl[:, 1]) ** 2 + (lab[2] - pl[:, 2]) ** 2)))


def load_palettes():
    p = HERE / "palettes.json"
    if not p.exists():
        warn("palettes.json missing, using palettes.sample.json (indices may not match the game)"); p = HERE / "palettes.sample.json"
    return json.loads(p.read_text())


_seg = None
def segment(bgr):
    """Part label map (H,W) of a crop, via segformer (CPU works, GPU when torch sees one)."""
    global _seg
    import torch
    from transformers import AutoImageProcessor, SegformerForSemanticSegmentation
    if _seg is None:
        dev = "cuda" if torch.cuda.is_available() else "cpu"
        _seg = (AutoImageProcessor.from_pretrained(SEG), SegformerForSemanticSegmentation.from_pretrained(SEG).to(dev).eval(), dev)
    proc, net, dev = _seg
    h, w = bgr.shape[:2]; side = max(h, w)
    sq = np.full((side, side, 3), 127, np.uint8); y, x = (side - h) // 2, (side - w) // 2; sq[y:y + h, x:x + w] = bgr
    inp = proc(images=Image.fromarray(cv2.cvtColor(sq, cv2.COLOR_BGR2RGB)), return_tensors="pt").to(dev)
    with torch.no_grad():
        lg = torch.nn.functional.interpolate(net(**inp).logits, size=(side, side), mode="bilinear")
    return lg.argmax(1)[0].cpu().numpy().astype(np.uint8)[y:y + h, x:x + w]


def subject_crop(fr, bbox):
    h, w = fr.shape[:2]; x0, y0, x1, y1 = bbox; fw, fh = x1 - x0, y1 - y0; cx = (x0 + x1) / 2
    return max(0, int(cx - 2.5 * fw)), max(0, int(y0 - 1.2 * fh)), min(w, int(cx + 2.5 * fw)), min(h, int(y0 + 9 * fh))


def illuminant(rgb, person):
    """Grey-world on non-person, non-black pixels: gains, cast (max/min channel mean, 1 = neutral) and confidence 0..1."""
    lum = rgb.mean(2); bg = (~person) & (lum > 25)
    if bg.mean() < 0.05: bg = lum > 25
    if bg.sum() < 50: return np.ones(3), 1.0, 0.3
    m = rgb[bg].mean(0) + 1e-3; g = m.mean() / m; clipped = bool(((g < 0.4) | (g > 2.5)).any())
    cast = float(m.max() / m.min())
    return np.clip(g, 0.4, 2.5), cast, float(1 / (1 + 1.5 * (cast - 1)) * (0.6 if clipped else 1.0))


def part_colour(rgb, mask, gains):
    m = cv2.erode(mask.astype(np.uint8), np.ones((3, 3), np.uint8)).astype(bool)
    if m.sum() < 150: return None
    lab = to_lab(np.clip(rgb[m] * gains, 0, 255)); lo, hi = np.percentile(lab[:, 0], [15, 85])
    return np.median(lab[(lab[:, 0] >= lo) & (lab[:, 0] <= hi)], 0), int(m.sum())


def eye_colour(rgb, rec, gains):
    """Iris ring colour, or None unless both irises are open and at least 7 px in radius."""
    a = rec["lm"]; b = rec["blend"]
    if a.shape[0] < 478 or max(b.get("eyeBlinkLeft", 0), b.get("eyeBlinkRight", 0)) > 0.3: return None
    cols, rads = [], []
    yy, xx = np.mgrid[:rgb.shape[0], :rgb.shape[1]]
    for c in (468, 473):
        ctr = a[c, :2]; r = float(np.mean([np.linalg.norm(a[c + k, :2] - ctr) for k in range(1, 5)]))
        if r < 7: return None
        d = np.hypot(xx - ctr[0], yy - ctr[1]); ring = (d > 0.45 * r) & (d < 0.9 * r) & (yy > ctr[1] - 0.5 * r)
        if ring.sum() < 20: return None
        lab = to_lab(np.clip(rgb[ring] * gains, 0, 255)); lo, hi = np.percentile(lab[:, 0], [20, 85])
        cols.append(np.median(lab[(lab[:, 0] >= lo) & (lab[:, 0] <= hi)], 0)); rads.append(r)
    return np.mean(cols, 0), min(rads)


# ---------------------------------------------------------------- drawing
def font(sz):
    for f in ("arial.ttf", "DejaVuSans.ttf"):
        try: return ImageFont.truetype(f, sz)
        except OSError: pass
    return ImageFont.load_default(sz)


def tile(img, w, h, bg=(70, 70, 76)):
    t = Image.new("RGB", (w, h), bg)
    if img is not None:
        im = img.copy(); im.thumbnail((w, h), Image.LANCZOS); t.paste(im, ((w - im.width) // 2, (h - im.height) // 2))
    return t


def grid(items, cols, tw, th, title, cap_h=46):
    rows = max(1, math.ceil(len(items) / cols)); W = cols * (tw + 8) + 8; H = 52 + rows * (th + cap_h + 8) + 8
    sheet = Image.new("RGB", (W, H), (40, 40, 44)); d = ImageDraw.Draw(sheet); d.text((10, 10), title, fill="white", font=font(28))
    for i, (im, cap) in enumerate(items):
        x, y = 8 + (i % cols) * (tw + 8), 52 + (i // cols) * (th + cap_h + 8)
        sheet.paste(tile(im, tw, th), (x, y))
        for j, line in enumerate(cap.split("\n")[:2]): d.text((x + 2, y + th + 3 + j * 20), line, fill="white", font=font(15))
    return sheet


def pil(bgr): return Image.fromarray(cv2.cvtColor(bgr, cv2.COLOR_BGR2RGB))
def swatch(rgb, w, h): return Image.new("RGB", (w, h), tuple(int(v) for v in rgb))


def sq_crop(fr, bbox, margin, size):
    x0, y0, x1, y1 = bbox; cx, cy = (x0 + x1) / 2, (y0 + y1) / 2; r = max(x1 - x0, y1 - y0) * (0.5 + margin)
    h, w = fr.shape[:2]; c = fr[max(0, int(cy - r)):min(h, int(cy + r)), max(0, int(cx - r)):min(w, int(cx + r))]
    return cv2.resize(c, (size, size), interpolation=cv2.INTER_CUBIC)


# ---------------------------------------------------------------- expressions and gestures
def label_face(b):
    g = lambda *n: float(np.mean([b.get(x, 0) for x in n]))
    tags = []
    if g("tongueOut") > 0.25: tags.append("tongueOut: tongue out")
    if max(g("jawOpen"), g("mouthLowerDownLeft", "mouthLowerDownRight") - 0.2) > 0.3:  # low-res faces open the mouth mostly via lowerDown
        tags.append("jawOpen+eyeWide: scream" if g("eyeWideLeft", "eyeWideRight") > 0.25 or g("jawOpen") > 0.5 else "jawOpen: open mouth (sing/shout)")
    if g("mouthSmileLeft", "mouthSmileRight") > 0.3: tags.append("mouthSmile: grin")
    if g("browDownLeft", "browDownRight") > 0.35 and g("mouthPressLeft", "mouthPressRight") > 0.15: tags.append("browDown+mouthPress: snarl")
    if g("mouthPucker", "mouthFunnel") > 0.3: tags.append("mouthPucker: pucker")
    if g("eyeBlinkLeft", "eyeBlinkRight") > 0.5: tags.append("eyeBlink: eyes closed")
    if g("browInnerUp") > 0.3: tags.append("browInnerUp: brows up")
    if g("browDownLeft", "browDownRight") > 0.3 and not tags: tags.append("browDown: frown")
    return tags[0] if tags else "neutral"


def pick_distinct(X, kmax, mind, minsize, cap):
    """k-means, then drop tiny and near-duplicate clusters. [(medoid index, member indices)], largest first."""
    n = len(X)
    if n == 0: return []
    k = int(min(kmax, max(1, n // 3)))
    _, lab, cen = cv2.kmeans(X.astype(np.float32), k, None, (cv2.TERM_CRITERIA_EPS + cv2.TERM_CRITERIA_MAX_ITER, 50, 1e-3), 5, cv2.KMEANS_PP_CENTERS)
    lab = lab.ravel(); keep = []
    for c in sorted(range(k), key=lambda c: -(lab == c).sum()):
        mem = list(np.where(lab == c)[0])
        if len(mem) < minsize and n >= 10: continue
        for kc in keep:
            if np.linalg.norm(cen[c] - cen[kc[0]]) < mind: kc[1].extend(mem); break
        else: keep.append([c, mem])
    out = []
    for c, mem in keep[:cap]:
        mem = np.array(mem); out.append((int(mem[np.argmin(np.linalg.norm(X[mem] - cen[c], axis=1))]), [int(m) for m in mem]))
    return out


def expressions(subj, outdir):
    names = sorted({k for r in subj for k in r["face"]["blend"] if k != "_neutral"})
    X = np.array([[r["face"]["blend"].get(k, 0) for k in names] for r in subj], np.float32); res = []
    for med, mem in pick_distinct(X, 10, 0.3, 2, 8):
        mean = X[mem].mean(0); fn = f"expr_{len(res)}.png"; cv2.imwrite(str(outdir / fn), subj[med]["crop"])
        res.append({"label": label_face(dict(zip(names, mean))), "blendshapes": {k: round(float(v), 3) for k, v in zip(names, mean) if v > 0.02},
                    "crop": fn, "count": len(mem), "times": [subj[m]["at"] for m in sorted(mem, key=lambda m: subj[m]["t"])[:12]]})
    return res


def pose_feat(p):
    sh = (p[11, :2] + p[12, :2]) / 2; w = np.linalg.norm(p[11, :2] - p[12, :2]) + 1e-6
    return ((p[[0, 11, 12, 13, 14, 15, 16], :2] - sh) / w).ravel()


def label_pose(p):
    sh = (p[11, :2] + p[12, :2]) / 2; w = np.linalg.norm(p[11, :2] - p[12, :2]) + 1e-6; n = p[0, :2]; tags = []
    for nm, wr in (("left", 15), ("right", 16)):
        if p[wr, 3] < 0.4: continue
        v = (p[wr, :2] - sh) / w
        if p[wr, 1] < n[1]: tags.append(f"{nm} arm raised")
        elif np.linalg.norm(p[wr, :2] - n) < 0.9 * w: tags.append(f"{nm} hand at face/mic")
        elif np.linalg.norm(v) > 1.9 and abs(v[1]) < 0.9: tags.append(f"{nm} arm out")
    if p[15, 3] > .4 and p[16, 3] > .4 and np.linalg.norm(p[15, :2] - p[16, :2]) < 0.8 * w: tags.append("hands together")
    if n[1] > sh[1] - 0.6 * w: tags.append("head dropped/thrown")
    return ", ".join(tags) or "arms down"


def draw_stick(p, size=200):
    im = np.full((size, size, 3), 30, np.uint8); xy = p[:, :2]; ok = p[:, 3] > 0.3
    lo, hi = xy[ok].min(0), xy[ok].max(0); sc = (size - 30) / max(1e-6, max(hi - lo))
    pt = lambda i: tuple(int(v) for v in (xy[i] - lo) * sc + 15)
    for a, b in BONES:
        if ok[a] and ok[b]: cv2.line(im, pt(a), pt(b), (80, 220, 255), 3)
    if ok[0]: cv2.circle(im, pt(0), 9, (255, 200, 80), -1)
    return im


def gestures(poses, outdir):
    ok = [r for r in poses if r["pose"][11, 3] > 0.5 and r["pose"][12, 3] > 0.5]
    if len(ok) < 3: return [], ok
    X = np.array([pose_feat(r["pose"]) for r in ok], np.float32); res = []
    for med, mem in pick_distinct(X, 7, 0.9, 2, 6):
        r = ok[med]; fn = f"gesture_{len(res)}.png"; cv2.imwrite(str(outdir / fn), r["bodycrop"])
        res.append({"label": label_pose(r["pose"]), "landmarks": np.round(r["pose"], 3).tolist(), "crop": fn, "count": len(mem),
                    "times": [ok[m]["at"] for m in sorted(mem, key=lambda m: ok[m]["t"])[:12]], "_pose": r["pose"], "_img": r["bodycrop"]})
    return res, ok


def sequences(ok, srcs, pose_lm, n=2, secs=2.0, fps=10):
    """Dense pose arrays around the most energetic moments (wrist speed in shoulder widths per second)."""
    sp = []
    for a, b in zip(ok, ok[1:]):
        if a["src"] == b["src"] and 0 < b["t"] - a["t"] < 1.2:
            w = np.linalg.norm(a["pose"][11, :2] - a["pose"][12, :2]) + 1e-6
            sp.append((sum(np.linalg.norm(a["pose"][i, :2] - b["pose"][i, :2]) for i in (15, 16)) / w / (b["t"] - a["t"]), a))
    out = []
    for _, a in sorted(sp, key=lambda s: -s[0]):
        s = srcs[a["src"]]
        if len(out) >= n: break
        if s.kind != "vid" or any(o["_src"] == a["src"] and abs(o["_t0"] - a["t"]) < 5 for o in out): continue
        t0 = max(0.0, a["t"] - secs / 2); ref = a["pose"][0, :2]; fr = []
        for t, f in window(s, t0, t0 + secs, fps):
            ps = pose_list(pose_lm, f)
            if ps:
                q = min(ps, key=lambda q: np.linalg.norm(q[0, :2] - ref)); ref = q[0, :2]; fr.append(np.round(q, 3).tolist())
        if len(fr) >= 4: out.append({"label": "energetic moment", "source": s.at(t0), "fps": fps, "frames": fr, "_src": a["src"], "_t0": t0})
    for o in out: o.pop("_src"), o.pop("_t0")
    return out


# ---------------------------------------------------------------- user dir
def user_dir(arg):
    if arg: return Path(arg)
    txt = (ROOT / "project.godot").read_text(encoding="utf-8", errors="ignore")
    name = re.search(r'config/name="([^"]*)"', txt).group(1)
    m = re.search(r'custom_user_dir_name="([^"]*)"', txt)
    if re.search(r"use_custom_user_dir\s*=\s*true", txt) and m:
        return (Path(os.environ.get("APPDATA", "")) if os.name == "nt" else Path.home() / ".local/share") / m.group(1)
    if os.name == "nt": return Path(os.environ["APPDATA"]) / "Godot" / "app_userdata" / name
    return Path.home() / ".local/share/godot/app_userdata" / name


def install(look, d):
    d.mkdir(parents=True, exist_ok=True); f = d / "looks.json"
    data = json.loads(f.read_text()) if f.exists() else {"looks": []}
    data["looks"] = [x for x in data.get("looks", []) if x.get("name") != look["name"]] + [{"name": look["name"], "appearance": look["appearance"]}]
    f.write_text(json.dumps(data, indent=2)); return f


# ---------------------------------------------------------------- main
area = lambda f: (f["bbox"][2] - f["bbox"][0]) * (f["bbox"][3] - f["bbox"][1])


def find_subject(recs, srcs, args, out):
    """Cluster all faces by appearance; the subject is the identity with the most face area (or --pick N)."""
    from scipy.cluster.hierarchy import fcluster, linkage
    flat = [(r, f) for r in recs for f in r["faces"]]
    lab = fcluster(linkage(np.array([f["desc"] for _, f in flat]), "average", "correlation"), args.cluster, "distance") if len(flat) > 1 else np.array([1])
    cl = {}
    for (r, f), c in zip(flat, lab): cl.setdefault(int(c), []).append((r, f))
    order = sorted(cl, key=lambda c: -sum(area(f) for _, f in cl[c]))
    print(f"{len(order)} identities among {len(flat)} faces")
    if len(order) > 1:  # candidates grid, so a human can --pick
        best = {c: max(cl[c], key=lambda rf: area(rf[1])) for c in order[:12]}; want = {r["key"] for r, _ in best.values()}
        got = {k: fr for k, _, _, fr in frames(srcs, args.fps, want)}
        grid([(pil(sq_crop(got[best[c][0]["key"]], best[c][1]["bbox"], 0.4, 160)), f"#{i + 1}  {len(cl[c])} faces\nbest {best[c][0]['at']}") for i, c in enumerate(order[:12])],
             6, 160, 160, "Candidates (--pick N)").save(out / "candidates.png")
    pick = (args.pick or 1) - 1
    if pick >= len(order): sys.exit(f"refsheet: --pick {args.pick} out of range ({len(order)} candidates)")
    subj = []
    for r in recs:
        mine = [f for rr, f in cl[order[pick]] if rr is r]
        if mine: r["face"] = max(mine, key=area); subj.append(r)
    return subj, len(order)


def main():
    ap = argparse.ArgumentParser(description="Reference sheet of one person from photos, videos or URLs.")
    ap.add_argument("name"); ap.add_argument("inputs", nargs="+", help="image/video files, folders or http(s) video URLs")
    ap.add_argument("--install", action="store_true"); ap.add_argument("--user-dir"); ap.add_argument("--out")
    ap.add_argument("--pick", type=int, help="subject = candidate N of candidates.png (1-based); default the most prominent face")
    ap.add_argument("--fps", type=float, default=2.5, help="video sampling rate (default 2.5)")
    ap.add_argument("--cluster", type=float, default=0.7, help="identity clustering distance (lower = more identities)")
    ap.add_argument("--section", action="append", default=[], help="URL inputs: keep only start-end, e.g. 1:20-2:45 (repeatable)")
    ap.add_argument("--playlist", action="store_true"); ap.add_argument("--no-expressions", action="store_true"); ap.add_argument("--no-gestures", action="store_true")
    args = ap.parse_args()
    out = Path(args.out) if args.out else ROOT / "test_output" / "refsheets" / args.name; out.mkdir(parents=True, exist_ok=True)
    srcs = collect(args)
    if not srcs: sys.exit("refsheet: no usable input")
    pal = load_palettes()

    # pass 1: faces (with blendshapes) in every sampled frame
    face_lm = make_landmarker("face"); recs = []
    for key, s, t, fr in frames(srcs, args.fps):
        g = cv2.cvtColor(fr, cv2.COLOR_BGR2GRAY); m = fr.reshape(-1, 3).mean(0) + 1e-3
        recs.append({"key": key, "src": int(key.split(":")[0]), "t": t, "at": s.at(t), "faces": face_records(face_lm, fr),
                     "cast": float(m.max() / m.min()), "sharp": float(cv2.Laplacian(g, cv2.CV_64F).var())})
    print(f"{len(recs)} frames sampled")
    if not any(r["faces"] for r in recs): sys.exit("refsheet: no person (face) found in any input")
    subj, nident = find_subject(recs, srcs, args, out)
    print(f"subject found in {len(subj)} frames")

    # look frames: sharp, near-neutral light, large face, spread in time
    sh = np.array([r["sharp"] for r in subj]); rank = sh.argsort().argsort() / max(1, len(sh) - 1); fmax = max(area(r["face"]) for r in subj)
    for r, rk in zip(subj, rank): r["score"] = (0.3 + rk) * (area(r["face"]) / fmax) ** 0.5 / (1 + 2 * (r["cast"] - 1))
    look = []
    for r in sorted(subj, key=lambda r: -r["score"]):
        if len(look) < 10 and all(l["src"] != r["src"] or srcs[r["src"]].kind == "img" or abs(l["t"] - r["t"]) > 2.0 for l in look): look.append(r)

    # pass 2: face crops + pose for subject frames, keep the look frames in memory
    pose_lm = make_landmarker("pose") if not args.no_gestures else None
    byk = {r["key"]: r for r in subj}; lookkeys = {r["key"] for r in look}; poses, held = [], {}
    for key, s, t, fr in frames(srcs, args.fps, set(byk)):
        r = byk[key]; fb = r["face"]["bbox"]; h, w = fr.shape[:2]
        r["crop"] = sq_crop(fr, fb, 0.6, 192) if (fb[2] - fb[0]) >= 12 else None
        if key in lookkeys: held[key] = fr
        if not pose_lm: continue
        fc = np.array([(fb[0] + fb[2]) / 2 / w, (fb[1] + fb[3]) / 2 / h])
        ps = [q for q in pose_list(pose_lm, fr) if np.linalg.norm(q[0, :2] - fc) < 1.5 * (fb[2] - fb[0]) / w + 0.05]
        if ps:
            q = min(ps, key=lambda q: np.linalg.norm(q[0, :2] - fc)); v = q[q[:, 3] > 0.3]
            if len(v) >= 6 and abs(q[11, 0] - q[12, 0]) * w >= 1.1 * (fb[2] - fb[0]) and min(q[11, 3], q[12, 3]) > .5:
                xy = v[:, :2] * [w, h]; lo, hi = xy.min(0), xy.max(0); pad = 0.25 * (hi - lo)
                c = fr[max(0, int(lo[1] - pad[1])):int(hi[1] + pad[1]), max(0, int(lo[0] - pad[0])):int(hi[0] + pad[0])]
                if c.size: poses.append({"src": r["src"], "t": t, "at": r["at"], "pose": q, "bodycrop": c})

    # colours: segment, correct the light per frame, measure
    meas = {k: [] for k in PARTS}; eyes = []; bodies = []
    for r in look:
        fr = held[r["key"]]; fb = r["face"]["bbox"]; x0, y0, x1, y1 = subject_crop(fr, fb)
        lm = segment(fr[y0:y1, x0:x1]); person = np.zeros(fr.shape[:2], bool); person[y0:y1, x0:x1] = lm > 0
        full = np.zeros(fr.shape[:2], np.uint8); full[y0:y1, x0:x1] = lm
        fw = fb[2] - fb[0]; cx = (fb[0] + fb[2]) / 2; band = (np.abs(np.arange(fr.shape[1]) - cx) < 2.0 * fw)[None, :]
        _, cc = cv2.connectedComponents((person & band).astype(np.uint8))
        fx, fy = int(np.clip(cx, 0, fr.shape[1] - 1)), int(np.clip((fb[1] + fb[3]) / 2, 0, fr.shape[0] - 1))
        own = (cc == cc[fy, fx]) if cc[fy, fx] else (person & band)
        rgb = cv2.cvtColor(fr, cv2.COLOR_BGR2RGB).astype(np.float32); gains, cast, conf = illuminant(rgb, person)
        for k, ls in PARTS.items():
            m = own & np.isin(full, ls); c = part_colour(rgb, m, gains)
            if c: meas[k].append((c[0], conf * min(1, c[1] / 400), c[1], r, m))
        if own.sum() > 200:
            ys, xs = np.where(own); lmk = r["face"]["lm"]
            bodies.append((r, fr[ys.min():ys.max() + 1, xs.min():xs.max() + 1].copy(), own.sum() * (1 + abs(lmk[1, 0] - lmk[4, 0]) / max(1, fw))))
        e = eye_colour(rgb, r["face"], gains)
        if e: eyes.append((e[0], conf * min(1, e[1] / 12)))
    measured, confid, partcrop = {}, {}, {}
    for k, v in meas.items():
        if not v: measured[k], confid[k] = None, 0.0; continue
        lab = wmedian([x[0] for x in v], [x[1] for x in v])
        measured[k] = to_rgb(lab)[0].tolist(); confid[k] = round(float(np.mean([x[1] for x in v]) * (0.6 + 0.4 * min(1, len(v) / 4))), 2)
        _, _, _, r, m = max(v, key=lambda x: x[2]); fr = held[r["key"]].copy(); fr[~m] = (118, 110, 110)
        ys, xs = np.where(m); partcrop[k] = fr[ys.min():ys.max() + 1, xs.min():xs.max() + 1]
    if eyes: measured["eyes"] = to_rgb(wmedian([e[0] for e in eyes], [e[1] for e in eyes]))[0].tolist(); confid["eyes"] = round(float(np.mean([e[1] for e in eyes])), 2)
    else: measured["eyes"], confid["eyes"] = None, 0.0
    if not measured["skin"] or not measured["hair"]: sys.exit("refsheet: a person was found but skin/hair could not be segmented")
    idx = {k: snap(measured[k], pal[k], confid[k]) for k in ("skin", "hair", "eyes") if measured[k]}
    guessed = ["build", "face", "hair"] + ([] if measured["eyes"] else ["eyes"])

    # sheet.png
    fr0 = max(look, key=lambda r: r["score"]); fcrop = sq_crop(held[fr0["key"]], fr0["face"]["bbox"], 0.5, 360); cv2.imwrite(str(out / "face.png"), fcrop)
    chosen = []
    for b in sorted(bodies, key=lambda b: -b[2]):
        if len(chosen) < 3 and all(b[0]["src"] != c[0]["src"] or abs(b[0]["t"] - c[0]["t"]) > 3 for c in chosen): chosen.append(b)
    sheet = Image.new("RGB", (1400, 1010), (40, 40, 44)); d = ImageDraw.Draw(sheet)
    d.text((16, 10), f"{args.name} - reference sheet", fill="white", font=font(36))
    sheet.paste(pil(fcrop), (16, 64)); d.text((16, 428), f"face ({fr0['at']})", fill="white", font=font(16))
    for i, b in enumerate(chosen):
        cv2.imwrite(str(out / f"body_{i}.png"), b[1]); sheet.paste(tile(pil(b[1]), 320, 360), (400 + i * 330, 64)); d.text((400 + i * 330, 428), f"full body {i + 1} ({b[0]['at']})", fill="white", font=font(16))
    for i, k in enumerate(["skin", "hair", "top", "bottom", "shoes", "eyes"]):
        x, y = 16 + (i % 3) * 460, 470 + (i // 3) * 270
        if k in partcrop: sheet.paste(tile(pil(partcrop[k]), 150, 190), (x, y)); cv2.imwrite(str(out / f"{k}.png"), partcrop[k])
        elif k == "eyes": sheet.paste(pil(sq_crop(held[fr0["key"]], fr0["face"]["bbox"], 0.0, 150)), (x, y))
        d.text((x, y + 195), k, fill="white", font=font(20))
        if measured.get(k) is None: d.text((x + 160, y + 20), "not measurable (null)", fill=(255, 190, 120), font=font(18)); continue
        sheet.paste(swatch(measured[k], 90, 60), (x + 160, y + 20)); d.text((x + 160, y + 84), "measured", fill="white", font=font(14))
        if k in idx: sheet.paste(swatch(pal[k][idx[k]], 90, 60), (x + 260, y + 20)); d.text((x + 260, y + 84), f"palette #{idx[k]}", fill="white", font=font(14))
        d.text((x + 160, y + 110), f"rgb {tuple(measured[k])}  conf {confid[k]}", fill="white", font=font(14))
    sheet.save(out / "sheet.png")

    lj = {"name": args.name, "appearance": {"build": 0, "face": 0, "eyes": idx.get("eyes", 0), "skin": idx["skin"], "hair": 0, "hairColour": idx["hair"]},
          "guessed": guessed, "measured": measured, "confidence": confid, "sources": sorted({r["at"] for r in look}), "sourceInfo": [s.info for s in srcs if s.info]}
    if not args.no_expressions:
        sf = [r for r in subj if r.get("crop") is not None]; ex = expressions(sf, out) if sf else []
        print(f"expressions: {len(sf)}/{len(subj)} subject frames usable, {len(ex)} distinct")
        if ex: grid([(pil(cv2.imread(str(out / e["crop"]))), f"{e['label']}\n{e['count']} frames, {e['times'][0].split('#')[-1]}") for e in ex], 4, 220, 220, f"{args.name} - expressions").save(out / "expressions.png")
        lj["expressions"] = ex
    if pose_lm:
        gs, ok = gestures(poses, out); print(f"gestures: {len(ok)}/{len(subj)} subject frames with a pose, {len(gs)} distinct")
        items = []
        for g in gs:
            stick = draw_stick(g.pop("_pose")); items.append((pil(np.hstack([cv2.resize(g.pop("_img"), (200, 200)), stick])), f"{g['label']}\n{g['count']} frames, {g['times'][0].split('#')[-1]}"))
        if gs: grid(items, 3, 400, 200, f"{args.name} - gestures").save(out / "gestures.png")
        lj["gestures"] = gs; lj["gestureSequences"] = sequences(ok, srcs, pose_lm) if ok else []
    (out / "look.json").write_text(json.dumps(lj, indent=2))
    print(f"sheet: {out / 'sheet.png'}")
    if args.install: print("installed into", install(lj, user_dir(args.user_dir)))


if __name__ == "__main__":
    main()
