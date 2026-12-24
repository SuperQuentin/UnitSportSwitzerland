"""Queues lines in a running look lab (lab.sh) and waits for their pictures, then puts them beside a reference photo.

  python tools/realistic/ask.py <dir> [--ref photo.jpg] [--sheet out.jpg] [--timeout 300] "line" "line" ...
  python tools/realistic/ask.py <dir> --views views.txt --tag before [--only a,b]   every view of the table
  --from <checkout> first resets the look and reloads that worktree's shaders (always, when lanes share a lab);
  --shaders terrain,grass takes only those, the rest stays as built

A picture's line is a --shot-queue line; {tag} in it is replaced. Prints each picture as it lands."""
import argparse, re, time
from pathlib import Path


def picture(line):
    f = line.split(",")
    return Path(f[6].strip()) if len(f) >= 7 and f[6].strip().lower().endswith((".png", ".jpg")) else None


def unmangle(line):
    """Git Bash turns an argument that starts with / into a path under its own folder: a chat line back as it was typed."""
    return re.sub(r"^[A-Za-z]:[/\\\\].*?[/\\\\]Git[/\\\\](?=[a-z]+( |$))", "/", re.sub(
        r"\b([A-Za-z]);[A-Za-z]:[/\\][^;]*?[/\\]Git[/\\](\S*)", lambda m: f"{m[1]}:/" + m[2].replace("\\", "/"), line))


def lv95(place):
    """An "E,N" as it is; a "lat,lon" in the LV95 notation an "at" line reads (SwissGeodesy.FromWgs84, which holds world-wide)."""
    import math as m
    u, v = map(float, place.split(","))
    if abs(u) > 90:
        return place
    lat, lon = m.radians(u), m.radians(v)
    a, f = 6378137.0, 1 / 298.257223563                        # WGS84, 500 m up, to ECEF
    e2 = f * (2 - f); nu = a / m.sqrt(1 - e2 * m.sin(lat) ** 2)
    x = (nu + 500) * m.cos(lat) * m.cos(lon) - 674.374          # less the datum shift to CH1903+
    y = (nu + 500) * m.cos(lat) * m.sin(lon) - 15.056
    z = (nu * (1 - e2) + 500) * m.sin(lat) - 405.346
    a, e2 = 6377397.155, 0.006674372230614                      # Bessel 1841
    e, r, lon, lat = m.sqrt(e2), m.hypot(x, y), m.atan2(y, x), m.atan2(z, m.hypot(x, y))
    for _ in range(8):
        nu = a / m.sqrt(1 - e2 * m.sin(lat) ** 2)
        lat = m.atan2(z + e2 * nu * m.sin(lat), r)
    p0, l0 = m.radians(46 + 57 / 60 + 8.66 / 3600), m.radians(7 + 26 / 60 + 22.5 / 3600)
    R = a * m.sqrt(1 - e2) / (1 - e2 * m.sin(p0) ** 2)
    al = m.sqrt(1 + e2 / (1 - e2) * m.cos(p0) ** 4)
    b0 = m.asin(m.sin(p0) / al)
    iso = lambda t: m.log(m.tan(m.pi / 4 + t / 2))
    q = lambda t: al * iso(t) - al * e / 2 * m.log((1 + e * m.sin(t)) / (1 - e * m.sin(t)))
    b = 2 * (m.atan(m.exp(q(lat) + iso(b0) - q(p0))) - m.pi / 4)
    l = al * (lon - l0)
    lb = m.atan2(m.sin(l), m.sin(b0) * m.tan(b) + m.cos(b0) * m.cos(l))
    bb = m.asin(m.cos(b0) * m.sin(b) - m.sin(b0) * m.cos(b) * m.cos(l))
    return f"{2600000 + R * lb:.2f},{1200000 + R / 2 * m.log((1 + m.sin(bb)) / (1 - m.sin(bb))):.2f}"


def views(table, tag, only, out):
    """name | E,N | eye height | heading clockwise | pitch | fov | date | hour | page | author | judge"""
    lines, refs = [], {}
    for row in Path(table).read_text(encoding="utf-8").splitlines():
        f = [x.strip() for x in row.split("|")]
        if len(f) < 8 or f[0].startswith("#") or (only and f[0] not in only):
            continue
        hour = float(f[7])
        shot = f"{out}/{tag}/{f[0]}.png"
        # the shot queue's yaw is counter-clockwise from north
        lines += [f"at {lv95(f[1])}", f"/time set {int(hour):02d}:{int(hour % 1 * 60):02d}", f"fov {f[5]}",
                  f"0,g{f[2]},0,{f[4]},{-float(f[3]):g},6,{shot}"]
        refs[shot] = Path(table).parent / f"{f[0]}.jpg"
    return lines, refs


def main():
    a = argparse.ArgumentParser()
    a.add_argument("dir"); a.add_argument("lines", nargs="*")
    a.add_argument("--views"); a.add_argument("--tag", default="look"); a.add_argument("--only", default="")
    a.add_argument("--from", dest="checkout", help="first reset the look and reload the shaders of this checkout")
    a.add_argument("--shaders", default="", help="with --from: only the shaders whose file name holds one of these (terrain,grass)")
    a.add_argument("--ref"); a.add_argument("--sheet"); a.add_argument("--timeout", type=float, default=300)
    a.add_argument("--now", action="store_true", help="queue and return")
    a = a.parse_args()
    d = Path(a.dir)
    lines, refs = [unmangle(l).replace("{tag}", a.tag) for l in a.lines], {}
    if a.views:
        more, refs = views(a.views, a.tag, set(filter(None, a.only.split(","))), d.as_posix())
        lines += more
    if a.checkout:
        lines = ["/look reset", f"/style reload {Path(a.checkout).as_posix()} {a.shaders}".strip()] + lines
    wanted = [p for p in map(picture, lines) if p]
    for p in wanted:
        p.parent.mkdir(parents=True, exist_ok=True)
        p.unlink(missing_ok=True)
    if not (d / "OPEN").exists():
        print("the lab is not open yet: the lines wait in its queue")
    with open(d / "queue.txt", "a", encoding="utf-8", newline="\n") as q:
        q.write("".join(l + "\n" for l in lines))
    if a.now:
        return
    left, end = set(wanted), time.time() + a.timeout
    while left and time.time() < end:
        for p in sorted(left):
            if p.exists():
                print("ok", p); left.discard(p)
        time.sleep(0.3)
    for p in left:
        print("MISSING", p)
    if a.sheet:
        from PIL import Image
        pairs = [(Path(a.ref) if a.ref else refs.get(p.as_posix()), p) for p in wanted if p.exists()]
        h, rows = 420, []
        for ref, p in pairs:
            ims = [Image.open(x).convert("RGB") for x in (ref, p) if x and Path(x).exists()]
            ims = [i.resize((round(i.width * h / i.height), h)) for i in ims]
            row = Image.new("RGB", (sum(i.width for i in ims) + 6 * (len(ims) - 1), h))
            x = 0
            for i in ims:
                row.paste(i, (x, 0)); x += i.width + 6
            rows.append(row)
        if rows:
            s = Image.new("RGB", (max(r.width for r in rows), (h + 6) * len(rows)))
            for i, r in enumerate(rows):
                s.paste(r, (0, i * (h + 6)))
            s.save(a.sheet, quality=88); print("sheet", a.sheet)
    raise SystemExit(1 if left else 0)


if __name__ == "__main__":
    main()
