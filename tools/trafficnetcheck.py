"""Pairs tools/trafficnetcheck.sh's logs (#2062 P3, src/World/TrafficNetCheck.cs): each car a client drew against the
server's truth for that car (moved on along its forward to the sample's time), and the two clients' samples of the same
car at the same instant. Prints the errors; exit 0 when they are within the bar.
   python tools/trafficnetcheck.py <server.log> <a.log> <b.log>"""
import bisect
import math
import re
import sys

LINE = re.compile(r"\[trafficnetcheck (\w+)\] (truth|drawn) (.*)")
# the bar: drawn within this of the truth (95th percentile, worst), and the clients' copies within this of each other
P95, WORST, PEERS_P95, MIN_PAIRS = 0.5, 2.0, 0.5, 100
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


def pct(xs, p):
    xs = sorted(xs)
    return xs[min(len(xs) - 1, int(p * len(xs)))] if xs else float("nan")


def main(server, a, b):
    truth = {}  # id -> sorted [(t, pos, fwd, speed)]
    lagged = []
    for kind, f in read(server):
        if kind != "truth":
            continue
        t, cid = float(f[0]), int(f[1])
        pos = tuple(map(float, f[2:5]))
        fwd = tuple(map(float, f[5:8]))
        if len(f) > 10 and float(f[10]) > LAG:
            lagged.append(t)
            continue
        truth.setdefault(cid, []).append((t, pos, fwd, float(f[8])))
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

    ok = True
    drawn_by = {}
    for name, path in (("A", a), ("B", b)):
        errs, vert = [], []
        drawn_by[name] = {}
        for kind, f in read(path):
            if kind != "drawn":
                continue
            t, cid = float(f[0]), int(f[1])
            pos = tuple(map(float, f[2:5]))
            drawn_by[name][(round(t / 0.5), cid)] = (t, pos)
            if cid not in truth or near_lag(lag_at, t) or near_flip(cid, t):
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
            up = [moved[i] / math.sqrt(sum(m * m for m in moved)) for i in range(3)]
            vert.append(sum(d[i] * up[i] for i in range(3)))
        print(f"[trafficnetcheck] {name}: {len(errs)} samples paired with the truth: median {pct(errs, 0.5):.3f} m, "
              f"95% {pct(errs, 0.95):.3f} m, worst {max(errs, default=float('nan')):.3f} m; vertical median {pct(vert, 0.5):+.3f} m")
        if len(errs) < MIN_PAIRS or pct(errs, 0.95) > P95 or max(errs) > WORST:
            ok = False
    # each client samples at its first frame past the instant: B's sample moved on to A's time along the car's true heading
    shared, gaps = set(), []
    for k in set(drawn_by["A"]) & set(drawn_by["B"]):
        (ta, pa), (tb, pb) = drawn_by["A"][k], drawn_by["B"][k]
        if near_lag(lag_at, ta) or near_flip(k[1], ta):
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
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main(*sys.argv[1:4]))
