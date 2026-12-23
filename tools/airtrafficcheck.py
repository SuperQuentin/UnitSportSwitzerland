#!/usr/bin/env python3
"""Compares where the peers of tools/airtrafficcheck.sh had each aircraft (#2606): <server log> <A log> <B log>.

Lines "[airtrafficcheck <role>] at t number x y z vx vy vz heading look body" (ECEF, m; t: seconds of the flights' clock). Two peers
write the same second at different frames, so one's place is brought to the other's moment by its speed. ok: the same aircraft on all
three, 99 % of their places within 0.25 m, the worst within 1.5 m.
"""
import math
import re
import sys

LINE = re.compile(r"\[airtrafficcheck (\w+)\] at (.*)")


def read(path):
    moments = {}
    with open(path, encoding="utf-8", errors="replace") as f:
        for line in f:
            m = LINE.search(line)
            if not m:
                continue
            c = m.group(2).split()
            if len(c) != 11:
                continue
            t = float(c[0])
            moments.setdefault(int(math.floor(t)), {})[int(c[1])] = (t, [float(v) for v in c[2:5]], [float(v) for v in c[5:8]], float(c[8]), int(c[9]), c[10] == "1")
    return moments


def compare(name, one, two):
    off, moving, missing, turns, looks, bodies, seconds, shown = [], 0, 0, 0, 0, 0, 0, 0
    common = sorted(set(one) & set(two))
    # the last second of a run may be half written; the first is still filling in
    for s in common[2:-1]:
        seconds += 1
        a, b = one[s], two[s]
        missing += len(set(a) ^ set(b))
        for n in set(a) & set(b):
            ta, pa, va, ha, la, ba = a[n]
            tb, pb, vb, hb, lb, bb = b[n]
            dt = tb - ta
            d = math.dist([p + (u + v) / 2 * dt for p, u, v in zip(pa, va, vb)], pb)
            off.append(d)
            speed = math.hypot(*va)
            moving += speed > 0.5
            if d > 1.5 and shown < 5:
                shown += 1
                print(f"  {name}: second {s}, #{n}: {d:.2f} m apart at {speed:.1f} m/s, {dt * 1000:.0f} ms between them")
            turn = abs((ha - hb + math.pi) % (2 * math.pi) - math.pi)
            turns += turn > 0.02 + 0.3 * abs(dt)
            looks += la != lb and abs(dt) < 0.05
            bodies += ba and bb
    if not off:
        print(f"[airtraffic {name}] nothing in common: FAILED")
        return False
    off.sort()
    p99, worst = off[int(len(off) * 0.99)], off[-1]
    ok = p99 < 0.25 and worst < 1.5 and seconds >= 60 and moving > 100 and missing <= seconds * 0.02 + 4 and turns <= len(off) * 0.002
    print(f"[airtraffic {name}] {len(off)} places in {seconds} s ({moving} moving, {bodies} walkable on both): median {off[len(off) // 2]:.3f} m, "
          f"99 % {p99:.3f} m, worst {worst:.2f} m; {missing} only on one, {turns} turned otherwise, {looks} looking otherwise: {'ok' if ok else 'FAILED'}")
    return ok


server, a, b = (read(p) for p in sys.argv[1:4])
good = [compare("server-A", server, a), compare("server-B", server, b), compare("A-B", a, b)]
sys.exit(0 if all(good) else 1)
