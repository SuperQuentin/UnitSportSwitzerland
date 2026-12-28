"""A part of a built cube region as a region folder of its own (#3187), for tools/publish-region.sh: whole bundles, with the manifest's
rows of their leaves alone, and any files that belong beside them. Reads the source, writes OUT only (new or empty).

  python tools/cut-region.py REGION OUT --bundles F0_L9_249_254,F0_L9_249_255 [--with FILE ...]

Bundles are the unit: no leaf is written again, so each is the source's to the byte. Cut where the source already ends (its islands),
or the game joins a cut edge to its generated ground. Notes: docs/notes/tools/region-publish.md.
"""
import argparse, hashlib, json, os, shutil, sys


def sha(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        while block := f.read(1 << 22):
            h.update(block)
    return h.hexdigest()


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("region")
    p.add_argument("out")
    p.add_argument("--bundles", required=True, help="bundle names, comma-separated, without .cubl")
    p.add_argument("--with", dest="extra", action="append", default=[], metavar="FILE", help="a file to put beside them (an airport_site_*.json)")
    a = p.parse_args()
    wanted = [b for b in a.bundles.split(",") if b]
    files = [os.path.join(a.region, b + ".cubl") for b in wanted] + a.extra
    missing = [f for f in files + [os.path.join(a.region, "cube_manifest.json")] if not os.path.isfile(f)]
    if missing:
        sys.exit("[cut-region] not there: " + ", ".join(missing))
    if os.path.isdir(a.out) and os.listdir(a.out):
        sys.exit(f"[cut-region] {a.out} is not empty")
    with open(os.path.join(a.region, "cube_manifest.json"), encoding="utf-8-sig") as f:
        manifest = json.load(f)

    def bundle(key):  # F0/L14/7983_8159 -> F0_L9_249_254
        face, level, xy = key.split("/")
        x, y = (int(v) for v in xy.split("_"))
        up = int(level[1:]) - manifest["bundleLevel"]
        return f"{face}_L{manifest['bundleLevel']}_{x >> up}_{y >> up}"

    tiles = [t for t in manifest["tiles"] if bundle(t["key"]) in wanted]
    empty = set(wanted) - {bundle(t["key"]) for t in tiles}
    if empty:
        sys.exit("[cut-region] no leaves in the manifest for " + ", ".join(sorted(empty)))
    manifest["tiles"] = tiles
    os.makedirs(a.out, exist_ok=True)
    for f in files:
        to = os.path.join(a.out, os.path.basename(f))
        shutil.copy2(f, to)
        if sha(f) != sha(to):
            sys.exit(f"[cut-region] the copy of {f} differs")
    with open(os.path.join(a.out, "cube_manifest.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump(manifest, f, indent=2, ensure_ascii=False)
    size = sum(os.path.getsize(os.path.join(a.out, f)) for f in os.listdir(a.out))
    print(f"[cut-region] {a.out}: {len(wanted)} bundles, {len(tiles)} leaves, {len(a.extra)} more files, {size / 1e6:.0f} MB, each the source's to the byte")


main()
