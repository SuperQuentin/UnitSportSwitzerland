"""Fetches the realistic styles' CC0 material sets (materials.txt) and packs each into two textures.

  python tools/realistic/fetch_materials.py <raw folder> <out folder> [--res 2k] [--only a,b]

<name>_ah.webp  sRGB colour, height in alpha     <name>_nr.jpg  normal x, normal y (OpenGL), roughness
The raw downloads stay in the raw folder and are not fetched twice."""
import argparse, io, json, urllib.request, zipfile
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import numpy as np
from PIL import Image

HERE = Path(__file__).parent


def fetch(url):
    r = urllib.request.Request(url, headers={"User-Agent": "asset-fetch/1.0"})
    return urllib.request.urlopen(r, timeout=120).read()


def polyhaven(aid, res, raw):
    files = json.loads(fetch(f"https://api.polyhaven.com/files/{aid}"))
    out = {}
    for key, want in (("color", ("Diffuse", "diffuse", "diff")), ("normal", ("nor_gl",)), ("rough", ("Rough", "rough")),
                      ("height", ("Displacement", "disp"))):
        k = next((w for w in want if w in files), None)
        if k is None:
            continue
        p = raw / f"{aid}_{res}_{key}.jpg"
        if not p.exists():
            p.write_bytes(fetch(files[k][res]["jpg"]["url"]))
        out[key] = p
    return out


def ambientcg(aid, res, raw):
    z = raw / f"{aid}_{res}.zip"
    if not z.exists():
        z.write_bytes(fetch(f"https://ambientcg.com/get?file={aid}_{res.upper()}-JPG.zip"))
    out = {}
    with zipfile.ZipFile(z) as f:
        for n in f.namelist():
            for key, tail in (("color", "_Color.jpg"), ("normal", "_NormalGL.jpg"), ("rough", "_Roughness.jpg"), ("height", "_Displacement.jpg")):
                if n.endswith(tail):
                    p = raw / f"{aid}_{res}_{key}.jpg"
                    p.write_bytes(f.read(n))
                    out[key] = p
    return out


def pack(name, maps, out):
    colour = Image.open(maps["color"]).convert("RGB")
    size = colour.size
    grey = lambda k, d: np.asarray(Image.open(maps[k]).convert("L").resize(size)) if k in maps else np.full(size[::-1], d, np.uint8)
    h = grey("height", 128).astype(np.float32)
    lo, hi = np.percentile(h, (0.5, 99.5))            # the full range, whatever the source's scale
    h = np.clip((h - lo) / max(hi - lo, 1) * 255, 0, 255).astype(np.uint8)
    Image.fromarray(np.dstack([np.asarray(colour), h])).save(out / f"{name}_ah.webp", quality=88, alpha_quality=90, method=4, exact=True)
    n = np.asarray(Image.open(maps["normal"]).convert("RGB").resize(size))
    Image.fromarray(np.dstack([n[..., 0], n[..., 1], grey("rough", 200)])).save(out / f"{name}_nr.jpg", quality=91, subsampling=0)
    c = (np.asarray(colour, np.float64) / 255) ** 2.2
    return "%.3f %.3f %.3f" % tuple(c.reshape(-1, 3).mean(0))


def main():
    a = argparse.ArgumentParser()
    a.add_argument("raw"); a.add_argument("out"); a.add_argument("--res", default="2k"); a.add_argument("--only", default="")
    a = a.parse_args()
    raw, out = Path(a.raw), Path(a.out)
    raw.mkdir(parents=True, exist_ok=True); out.mkdir(parents=True, exist_ok=True)
    only = set(filter(None, a.only.split(",")))
    rows = [[x.strip() for x in l.split("|")] for l in (HERE / "materials.txt").read_text(encoding="utf-8").splitlines() if l.strip() and l[0] != "#"]

    def one(row):
        name, src, aid, _ = row
        try:
            maps = (polyhaven if src == "ph" else ambientcg)(aid, a.res, raw)
            mean = pack(name, maps, out)
            return f"{name:14} ok, linear mean {mean}, has {sorted(maps)}"
        except Exception as e:
            return f"{name:14} FAILED {type(e).__name__}: {e}"

    with ThreadPoolExecutor(4) as ex:
        for line in ex.map(one, [r for r in rows if not only or r[0] in only]):
            print(line, flush=True)


main()
