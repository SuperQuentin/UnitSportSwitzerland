"""Pairs tools/trafficnetcheck.sh's logs (#2062 P3, src/World/TrafficNetCheck.cs): each car a client drew against the
server's truth for that car (moved on along its forward to the sample's time), and the two clients' samples of the same
car at the same instant. Prints the errors; exit 0 when they are within the bar.
   python tools/trafficnetcheck.py <server.log> <a.log> <b.log> [--real]
--real: a real region's run (trafficnetcheck.sh REAL=1), held to the real-road bars below"""
import bisect
import math
import re
import sys

LINE = re.compile(r"\[trafficnetcheck (\w+)\] (truth|drawn) (.*)")
KNOCK = re.compile(r"\[trafficnetcheck a\] knock: step \d+ at (\S+)")
PARKED = re.compile(r"\[trafficnetcheck server\] parked at (\S+) (\S+) (\S+) (\S+)")
# the server parks a car in a lane (#2211): the cars round it stop and pull out; their samples within this (m) are left out
PARK_ROUND = 25.0
# the bar: drawn within this of the truth (95th percentile, worst), and the clients' copies within this of each other
P95, WORST, PEERS_P95, MIN_PAIRS = 0.5, 2.0, 0.5, 100
# the bar on real roads (REAL=1, #2351), the fixture's above kept: calibrated Dec 14 2026 on main with server traffic, cars
# drawn against the truth: London (Ontario P7b leaves) 95% 0.66 m, worst 5.58 m; Lausanne (B4 leaves) 95% 0.66 m, worst
# 2.91 m; London's buses 95% 0.36 m, worst 3.39 m. Real junctions turn tighter and stop harder than the fixture's, while the
# two clients still agree to the centimetre (95% 0.011 and 0.038 m): the peers' bar stays. London's 5.58 m was a car drawn
# ahead at its first half second (#2353, fixed): the worst bar comes from the next worst, the 3.39 m bus
REAL_P95, REAL_WORST = 0.8, 4.0
# a server whose sim is this far behind its clock (catching up after a stall, a starved PC) sends what its clients must
# extrapolate over the lag: those instants are counted apart, not held to the bar
LAG = 0.1
# ... and for this long after one, while its corrections reach each client (s)
AFTER_LAG = 2.0


def near_lag(lag_at, t):
    """An instant within a lag or the AFTER_LAG s after one."""
    i = bisect.bisect_right(lag_at, t + 0.5)
    return i > 0 and t - lag_at[i - 1] < AFTER_LAG


def read(path):
    rows = []
    with open(path, encoding="utf-8", errors="replace") as f:
        for line in f:
            m = LINE.search(line)
            if m:
                rows.append((m.group(2), m.group(3).split()))
    return rows


STALL = re.compile(r"\[stall\] the main thread stood (\d+) ms.*?on the CPU (\d+) ms of it; the process (\d+) ms of CPU; the machine (\d+) % busy")


def starved(name, path):
    """How long a client's main thread stood, and how much processor it got meanwhile: little of it is a starved PC, not slow code."""
    with open(path, encoding="utf-8", errors="replace") as f:
        rows = [tuple(map(int, m.groups())) for m in map(STALL.search, f) if m]
    if rows:
        wall, cpu, process, busy = (sum(c) for c in zip(*rows))
        print(f"[trafficnetcheck] {name}: {len(rows)} stalls, {wall / 1000:.1f} s in all; its main thread had {cpu / 1000:.1f} s of processor "
              f"meanwhile ({100 * cpu / max(1, wall):.0f} %), the process {process / 1000:.1f} s, the PC {busy / len(rows):.0f} % busy")


def pct(xs, p):
    xs = sorted(xs)
    return xs[min(len(xs) - 1, int(p * len(xs)))] if xs else float("nan")


def main(server, a, b, real=False):
    p95, worst = (REAL_P95, REAL_WORST) if real else (P95, WORST)
    starved("A", a)
    starved("B", b)
    if real:
        print(f"[trafficnetcheck] a real region: drawn within {p95} m of the truth (95%), worst {worst} m")
    truth = {}  # id -> sorted [(t, pos, fwd, speed)]
    kinds = {}  # id -> car, bus or tram
    lagged, lagged_clock = [], []
    for kind, f in read(server):
        if kind != "truth":
            continue
        t, cid = float(f[0]), int(f[1])
        pos = tuple(map(float, f[2:5]))
        fwd = tuple(map(float, f[5:8]))
        if len(f) > 10 and float(f[10]) > LAG:
            lagged.append(t)
            lagged_clock.append(t + float(f[10]))
            continue
        truth.setdefault(cid, []).append((t, pos, fwd, float(f[8])))
        kinds[cid] = f[11] if len(f) > 11 else "car"
    for v in truth.values():
        v.sort()
    if lagged:
        print(f"[trafficnetcheck] the server's sim lagged its clock by more than {LAG} s at {len(set(lagged))} instants "
              f"({min(lagged):.1f}-{max(lagged):.1f} s): left out, with the {AFTER_LAG} s after each")
    times = {cid: [r[0] for r in v] for cid, v in truth.items()}
    lag_at = sorted(set(lagged))
    # a car turned round between two truth samples (the cosmetic drivers turn on the spot at a dead end): the server's car
    # jumps there, and a client follows a round later; those half seconds are counted apart
    flips = {cid: [(v[j - 1][0], v[j][0]) for j in range(1, len(v)) if sum(a * b for a, b in zip(v[j - 1][2], v[j][2])) < 0]
             for cid, v in truth.items()}
    n_flips = sum(len(f) for f in flips.values())
    if n_flips:
        print(f"[trafficnetcheck] {n_flips} turnarounds: the half second round each left out")

    def near_flip(cid, t):
        return any(a - 0.5 <= t <= b + 0.5 for a, b in flips.get(cid, ()))

    # a steps in front of a server car to be knocked over (#2062 P5): from then on the cars stop for its body, which no dead
    # reckoning foresees; the samples after its first step are left out
    knock_at = float("inf")
    with open(a, encoding="utf-8", errors="replace") as f:
        for line in f:
            m = KNOCK.search(line)
            if m:
                knock_at = min(knock_at, float(m.group(1)))
    parked = None
    with open(server, encoding="utf-8", errors="replace") as f:
        for line in f:
            m = PARKED.search(line)
            if m:
                parked = (float(m.group(1)), tuple(float(m.group(i)) for i in (2, 3, 4)))
    if parked:
        print(f"[trafficnetcheck] a car parked in a lane at {parked[0]:.1f} s: samples within {PARK_ROUND:.0f} m of it from then on left out")

    def near_park(t, pos):
        return parked is not None and t >= parked[0] and math.dist(pos, parked[1]) < PARK_ROUND

    if knock_at < float("inf"):
        print(f"[trafficnetcheck] a stepped in front of a car at {knock_at:.1f} s: samples from then on left out")

    ok = True
    drawn_by = {}
    for name, path in (("A", a), ("B", b)):
        errs, vert, by_kind = [], [], {}
        drawn_by[name] = {}
        for kind, f in read(path):
            if kind != "drawn":
                continue
            t, cid = float(f[0]), int(f[1])
            pos = tuple(map(float, f[2:5]))
            drawn_by[name][(round(t / 0.5), cid)] = (t, pos)
            if cid not in truth or near_lag(lag_at, t) or near_flip(cid, t) or t >= knock_at - 0.5 or near_park(t, pos):
                continue
            k = bisect.bisect_left(times[cid], t)
            near = [j for j in (k - 1, k) if 0 <= j < len(times[cid])]
            if not near:
                continue
            j = min(near, key=lambda j: abs(times[cid][j] - t))
            tt, tp, tf, sp = truth[cid][j]
            if abs(tt - t) > 0.1:
                continue
            moved = tuple(tp[i] + tf[i] * sp * (t - tt) for i in range(3))
            d = [pos[i] - moved[i] for i in range(3)]
            errs.append(math.sqrt(sum(x * x for x in d)))
            by_kind.setdefault(kinds.get(cid, "car"), []).append(errs[-1])
            up = [moved[i] / math.sqrt(sum(m * m for m in moved)) for i in range(3)]
            vert.append(sum(d[i] * up[i] for i in range(3)))
        print(f"[trafficnetcheck] {name}: {len(errs)} samples paired with the truth: median {pct(errs, 0.5):.3f} m, "
              f"95% {pct(errs, 0.95):.3f} m, worst {max(errs, default=float('nan')):.3f} m; vertical median {pct(vert, 0.5):+.3f} m")
        for k, e in sorted(by_kind.items()):
            print(f"[trafficnetcheck] {name}: {k}s {len(e)} samples: median {pct(e, 0.5):.3f} m, 95% {pct(e, 0.95):.3f} m, "
                  f"worst {max(e):.3f} m")
        # with trams (#2062 P4) the trams are what is checked, the cars only shown: their cosmetic drivers' junction jumps
        # are the cars' own (and checked by the cars' run)
        graded = by_kind.get("tram", []) if "tram" in kinds.values() else errs
        if len(graded) < MIN_PAIRS or pct(graded, 0.95) > p95 or max(graded) > worst:
            ok = False
    # each client samples at its first frame past the instant: B's sample moved on to A's time along the car's true heading
    shared, gaps = set(), []
    for k in set(drawn_by["A"]) & set(drawn_by["B"]):
        (ta, pa), (tb, pb) = drawn_by["A"][k], drawn_by["B"][k]
        if near_lag(lag_at, ta) or near_flip(k[1], ta) or ta >= knock_at - 0.5 or near_park(ta, pa):
            continue
        if k[1] not in truth:
            continue
        j = min(range(len(times[k[1]])), key=lambda j: abs(times[k[1]][j] - ta))
        _, _, tf, sp = truth[k[1]][j]
        shared.add(k)
        gaps.append(math.dist(pa, tuple(pb[i] + tf[i] * sp * (ta - tb) for i in range(3))))
    print(f"[trafficnetcheck] A and B: {len(shared)} samples of the same car at the same instant, {len({k[1] for k in shared})} cars: "
          f"median {pct(gaps, 0.5):.3f} m, 95% {pct(gaps, 0.95):.3f} m, worst {max(gaps, default=float('nan')):.3f} m")
    if len(shared) < MIN_PAIRS // 2 or pct(gaps, 0.95) > PEERS_P95:
        ok = False
    if not doors(server, a, b, sorted(set(lagged_clock))):
        ok = False
    if not looks(server, a, b):
        ok = False
    return 0 if ok else 1


LOOK = re.compile(r"\[trafficnetcheck (\w+)\] look (\d+) (\d+) (\S+)")


def looks(server, a, b):
    """Every car a client drew is the model and paint the server's is (#2746), so both clients draw the same car. A look counts
    from its time on: a server's traffic that emptied and came back gives the same ids to other cars."""
    def of(path):
        out = {}
        with open(path, encoding="utf-8", errors="replace") as f:
            for m in map(LOOK.search, f):
                if m:
                    out.setdefault(int(m.group(2)), []).append((float(m.group(4)), int(m.group(3))))
        return out
    truth, ok = of(server), True
    for name, path in (("A", a), ("B", b)):
        got = [(i, t, look) for i, seen in of(path).items() for t, look in seen]
        held = wrong = 0
        for i, t, look in got:
            # the server logs at its instants, 0.5 s apart: what the car was at the last one before, or became just after
            then = [k for at, k in truth.get(i, ()) if at <= t][-1:] + [k for at, k in truth.get(i, ()) if t < at <= t + 1.0]
            held += bool(then)   # one here and gone between two of the server's instants is not in its log
            wrong += bool(then) and look not in then
        print(f"[trafficnetcheck] {name}: {held} cars' looks held against the server's (of {len(got)} drawn), {len({k & 255 for _, _, k in got})} models, {wrong} unlike")
        ok &= not wrong and held > 0 and held * 2 > len(got)
    return ok


DOORS = re.compile(r"\[trafficnetcheck (\w+)\] doors (\S+) (\d+) ([01])(.*)")
# a bus's doors (#2062 P6): each client draws them open and shut within this of the server (s), and of each other
DOORS_SERVER, DOORS_PEERS = 1.0, 0.5


def door_events(path):
    out = []
    with open(path, encoding="utf-8", errors="replace") as f:
        for line in f:
            m = DOORS.search(line)
            if m:
                t, rest = float(m.group(2)), m.group(5).strip()
                # the server's: at its sim's time, which lags the clock while it catches up; sent at the clock's now
                lag = re.search(r"lag (\S+)", rest)
                out.append((t + (float(lag.group(1)) if lag else 0.0), int(m.group(3)), m.group(4), rest))
    return out


def doors(server, a, b, lag_clock=()):
    """The buses' doors: every opening and shutting a client drew matched to the server's, A's to B's. True when within the bar
    (and trivially without buses). As for the positions, what happens while the server's sim lags its clock (at the clock's
    times in lag_clock) and AFTER_LAG after is counted apart: such a server sends its doors late."""
    truth = door_events(server)
    if not truth:
        return True
    for t, cid, state, rest in truth:
        if state == "1":
            print(f"[trafficnetcheck] server: bus {cid} opened its doors at {t:.1f} s ({rest})")
    seen = {}
    ok = True
    for name, path in (("A", a), ("B", b)):
        evs = door_events(path)
        off = []
        lagged = [e for e in evs if near_lag(lag_clock, e[0])]
        if lagged:
            print(f"[trafficnetcheck] {name}: {len(lagged)} door events while the server lagged: left out")
        evs = [e for e in evs if not near_lag(lag_clock, e[0])]
        for t, cid, state, _ in evs:
            near = [tt for tt, c, s, _ in truth if c == cid and s == state and abs(tt - t) < 5]
            off.append(min((abs(tt - t) for tt in near), default=float("inf")))
            seen.setdefault((cid, state, round(min(near, key=lambda tt: abs(tt - t)), 1) if near else None), {})[name] = t
        print(f"[trafficnetcheck] {name}: {len(evs)} door openings and shuttings drawn, the server's within "
              f"{max(off, default=float('nan')):.2f} s (worst)")
        if not evs or max(off) > DOORS_SERVER:
            ok = False
    both = [abs(v["A"] - v["B"]) for k, v in seen.items() if k[2] is not None and "A" in v and "B" in v]
    print(f"[trafficnetcheck] A and B: {len(both)} door events both drew, within {max(both, default=float('nan')):.2f} s of each other")
    if not both or max(both) > DOORS_PEERS:
        ok = False
    return ok


if __name__ == "__main__":
    sys.exit(main(*sys.argv[1:4], real="--real" in sys.argv[4:]))
