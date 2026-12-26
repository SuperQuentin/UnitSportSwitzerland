#!/usr/bin/env python3
"""Compares what the server and the clients of tools/jetbridgecheck.sh had of the jet bridges (#424): jetbridgecheck.py server A B.

"[jetbridge <role>] pose t stand x y z yaw door order" (ECEF, m; t whole seconds of the flights' clock). ok for each two peers: every
common place within 2 cm where both know the same order (one is told a moment ahead; never more than 2 % of the seconds differ).

"[jetbridge <role>] told t aircraft order at": an aircraft as a peer first has it (order 0: no bridge), then every order its bridge
gets. ok: every order the server had while a client was looking is that client's too, and each peer, the server as well, saw a bridge
sent to an aircraft it already had without one, and one called back from an aircraft it already had with one."""
import math
import re
import sys

LINE = re.compile(r"\[jetbridge \w+\] (pose|told) (.*)")
NEAR_END = 30  # s of the flights' clock: an order given just before a peer stopped may not have come


def read(path):
    pose, told = {}, {}
    with open(path, encoding="utf-8", errors="replace") as f:
        for line in f:
            m = LINE.search(line)
            if not m:
                continue
            c = m.group(2).split()
            if m.group(1) == "pose" and len(c) == 8:
                pose[(int(c[0]), c[1])] = ([float(v) for v in c[2:5]], float(c[5]), float(c[6]), c[7])
            elif m.group(1) == "told" and len(c) == 4:
                told.setdefault(c[1], []).append((int(c[0]), int(c[2]), float(c[3])))
    return pose, told


def places(what, a, b):
    common = sorted(set(a) & set(b))
    orders = [k for k in common if a[k][3] != b[k][3]]
    off = sorted(math.dist(a[k][0], b[k][0]) for k in common if a[k][3] == b[k][3])
    stands = {k[1] for k in common}
    moved = {s for s in stands if len({a[k][3] for k in common if k[1] == s}) > 1}
    ok = len(off) > 200 and off[-1] < 0.02 and len(orders) <= len(common) * 0.02 and len(moved) >= 1
    print(f"[jetbridge {what}] {len(common)} places of {len(stands)} bridges, {len(moved)} of them told something meanwhile: worst "
          f"{off[-1] * 100 if off else -1:.1f} cm apart, {len(orders)} with another order: {'ok' if ok else 'FAILED'}")
    return ok


def standing(what, told):
    """An aircraft the peer had already: its bridge sent to it, and called back from it."""
    pairs = [(o[i][1], o[i + 1][1]) for o in told.values() for i in range(len(o) - 1)]
    sent, back = pairs.count((0, 1)), pairs.count((1, -1))
    ok = sent > 0 and back > 0
    print(f"[jetbridge {what}] a bridge sent to {sent} aircraft that stood there already, called back from {back}: {'ok' if ok else 'FAILED'}")
    return ok


def same_orders(what, server, client, pose):
    seconds = [t for t, _ in pose]
    if not seconds:
        print(f"[jetbridge S-{what}] no lines: FAILED")
        return False
    first, last = min(seconds) + 5, max(seconds) - NEAR_END
    given = {(n, o, at) for n, l in server.items() for t, o, at in l if o != 0 and first < t < last}
    has = {(n, o, round(at, 1)) for n, l in client.items() for _, o, at in l}
    lost = sorted(g for g in given if (g[0], g[1], round(g[2], 1)) not in has)
    ok = len(given) > 1 and not lost
    print(f"[jetbridge S-{what}] {len(given)} orders given while {what} looked, {len(lost)} it never had {lost[:4] if lost else ''}: {'ok' if ok else 'FAILED'}")
    return ok


peers = dict(zip("SAB", (read(p) for p in sys.argv[1:4])))
results = [places(f"{x}-{y}", peers[x][0], peers[y][0]) for x, y in ("SA", "SB", "AB")]
results += [standing({"S": "server", "A": "A", "B": "B"}[x], peers[x][1]) for x in "SAB"]
results += [same_orders(x, peers["S"][1], peers[x][1], peers[x][0]) for x in "AB"]
sys.exit(0 if all(results) else 1)
