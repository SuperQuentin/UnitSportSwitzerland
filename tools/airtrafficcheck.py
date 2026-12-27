#!/usr/bin/env python3
"""Compares where the peers of tools/airtrafficcheck.sh had each aircraft (#2606): <server log> <A log> <B log>.

Lines "[airtrafficcheck <role>] at t number x y z vx vy vz heading look body" (ECEF, m; t: seconds of the flights' clock). Two peers
write the same second at different frames, so one's place is brought to the other's moment by its speed. ok: the same aircraft on all
three, 99 % of their places within 0.25 m, the worst within 1.5 m.

The server sends 1.6 s ahead. A process the PC holds up for longer (each writes every second: a second missing in its log) leaves the
aircraft waiting at the last place known, so the 3 s after such a gap, of either peer or of the server, are left out and counted; more
than a tenth of the run left out is no result.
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


RAMP = re.compile(r"\[airtrafficcheck \w+\] ramp (.*)")


def read_ramp(path):
    moments = {}
    with open(path, encoding="utf-8", errors="replace") as f:
        for line in f:
            m = RAMP.search(line)
            c = m.group(1).split() if m else []
            if len(c) == 9:
                t = float(c[0])
                moments.setdefault(int(math.floor(t)), {})[(c[1], c[2], c[3])] = (t, float(c[4]) or t, float(c[5]), float(c[6]), float(c[7]), c[8] == "1")
    return moments


def compare_ramp(name, one, two, *planes):
    """The vehicles at the stands (#2818): each peer works them out by itself. One that gave way to somebody is some metres behind for a while,
    so those are only counted; the rest are where the other has them, for as fast as they drive between the two moments."""
    off, held, unseen, only, shown = [], 0, 0, 0, 0
    for s in sorted(set(one) & set(two))[2:-1]:
        if held_up(s, planes):
            continue
        a, b = one[s], two[s]
        # a stand one of them has not planned yet, or is not near enough to
        stands = {k[:2] for k in a} & {k[:2] for k in b}
        only += len({k for k in set(a) ^ set(b) if k[:2] in stands})
        for k in set(a) & set(b):
            ta, da, xa, ya, la, va = a[k]
            tb, db, xb, yb, lb, vb = b[k]
            if la > 0 or lb > 0:
                held += 1
                continue
            if not (va and vb):
                unseen += va != vb
                continue
            d = max(0.0, math.hypot(xa - xb, ya - yb) - 7 * (abs(da - db) + abs(ta - tb)))
            off.append(d)
            if d > 1.5 and shown < 5:
                shown += 1
                print(f"  {name}, ramp: second {s}, {' '.join(k)}: {d:.2f} m apart")
    if not off:
        print(f"[airramp {name}] nothing in common: FAILED")
        return False
    off.sort()
    ok = off[int(len(off) * 0.99)] < 0.5 and only == 0 and unseen <= len(off) * 0.01 and held < len(off)
    print(f"[airramp {name}] {len(off)} places of vehicles: 99 % {off[int(len(off) * 0.99)]:.2f} m, worst {off[-1]:.2f} m; {held} held up on one, {unseen} seen by one, {only} only on one: {'ok' if ok else 'FAILED'}")
    return ok


AIRSIDE = re.compile(r"\[airtrafficcheck \w+\] airside (.*)")


def read_airside(path):
    moments = {}
    with open(path, encoding="utf-8", errors="replace") as f:
        for line in f:
            m = AIRSIDE.search(line)
            c = m.group(1).split() if m else []
            if len(c) == 9:
                t = float(c[0])
                moments.setdefault(int(math.floor(t)), {})[(c[1], c[2], c[3])] = (float(c[8]) or t, float(c[4]), float(c[5]), float(c[6]), c[7] == "1")
    return moments


def compare_airside(one, two, *planes):
    """The rows, the buses, the fire engines and the airside guard (#3005, #3006): planned and driven by each peer by itself."""
    off, only, who, shown, rows, held = [], 0, set(), 0, [set(), set()], 0
    for peer, had in zip((one, two), rows):
        had.update(k[2] for m in peer.values() for k in m if k[1] == "rows")
    if not one or not two:
        print("[airside A and B] nothing planned on one of them: FAILED")
        return False
    # both have to have planned and made theirs: the later one's first, and a while for the buses
    first, last = max(min(one), min(two)) + 60, min(max(one), max(two))
    for s in range(first, last):
        if s not in one or s not in two or held_up(s, planes):  # a client that wrote nothing that second
            continue
        a, b = ({k: v for k, v in m.get(s, {}).items() if k[1] != "rows"} for m in (one, two))
        lone = set(a) ^ set(b)
        only += len(lone)
        for k in lone:
            if shown < 5:
                shown += 1
                print(f"  airside: second {s}, {' '.join(k)}: only on {'A' if k in a else 'B'}")
        for k in set(a) & set(b):
            (ta, xa, ya, la, va), (tb, xb, yb, lb, vb) = a[k], b[k]
            who.add(k[1:])
            if la > 0 or lb > 0:
                held += 1
                continue
            if not (va and vb):
                continue
            # as fast as they drive, between the two moments they were put there; one far from the eye is moved four times a second
            d = max(0.0, math.hypot(xa - xb, ya - yb) - 24 * abs(ta - tb))
            off.append(d)
            if d > 1.5 and shown < 5:
                shown += 1
                print(f"  airside: second {s}, {' '.join(k)}: {d:.2f} m apart")
    off.sort()
    calls = {k[1] for k in who if k[1].startswith("call_")}
    buses = {k[0] for k in who if k[1] == "bus"}
    same = rows[0] == rows[1] and len(rows[0]) > 0
    ok = same and len(off) > 60 and off[int(len(off) * 0.99)] < 1.5 and only <= len(off) * 0.05 and len(calls) >= 2
    worst = f"99 % {off[int(len(off) * 0.99)]:.2f} m, worst {off[-1]:.2f} m" if off else "none"
    print(f"[airside A and B] rows {'the same' if same else 'OTHERS'} ({', '.join(sorted(rows[0]))} and {', '.join(sorted(rows[1]))}); {len(buses)} buses; "
          f"{len(off)} places of {', '.join(sorted(' '.join(k) for k in who))}: {worst}; {held} held up on one, {only} only on one: {'ok' if ok else 'FAILED'}")
    return ok


def held_up(s, peers):
    return any(k not in p for p in peers for k in (s - 1, s - 2, s - 3))


def compare(name, one, two, *also):
    off, moving, missing, turns, looks, bodies, seconds, shown = [], 0, 0, 0, 0, 0, 0, 0
    common = sorted(set(one) & set(two))
    # the last second of a run may be half written; the first is still filling in
    late = 0
    for s in common[2:-1]:
        if held_up(s, (one, two) + also):
            late += 1
            continue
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
    ok = p99 < 0.25 and worst < 1.5 and seconds >= 60 and moving > 100 and missing <= seconds * 0.02 + 4 and turns <= len(off) * 0.002 and late <= 0.1 * (late + seconds)
    print(f"[airtraffic {name}] {len(off)} places in {seconds} s ({moving} moving, {bodies} walkable on both): median {off[len(off) // 2]:.3f} m, "
          f"99 % {p99:.3f} m, worst {worst:.2f} m; {missing} only on one, {turns} turned otherwise, {looks} looking otherwise; {late} s left out, a process was held up: {'ok' if ok else 'FAILED'}")
    return ok


server, a, b = (read(p) for p in sys.argv[1:4])
good = [compare("server-A", server, a), compare("server-B", server, b), compare("A-B", a, b, server)]
good.append(compare_ramp("A-B", read_ramp(sys.argv[2]), read_ramp(sys.argv[3]), a, b, server))
good.append(compare_airside(read_airside(sys.argv[2]), read_airside(sys.argv[3]), a, b, server))
sys.exit(0 if all(good) else 1)
