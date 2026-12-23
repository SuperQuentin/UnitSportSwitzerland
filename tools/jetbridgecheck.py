#!/usr/bin/env python3
"""Compares where two peers of tools/jetbridgecheck.sh had each jet bridge at the same second of the flights' clock (#424).

Lines "[jetbridge <role>] pose t stand x y z yaw door order" (ECEF, m; t whole seconds). ok: every common place within 2 cm, once
both know the order (a bridge is told a moment ahead; a second in which the orders differ is counted, never more than 2 %)."""
import math
import re
import sys

LINE = re.compile(r"\[jetbridge \w+\] pose (.*)")


def read(path):
    out = {}
    with open(path, encoding="utf-8", errors="replace") as f:
        for line in f:
            m = LINE.search(line)
            if not m:
                continue
            c = m.group(1).split()
            if len(c) == 8:
                out[(int(c[0]), c[1])] = ([float(v) for v in c[2:5]], float(c[5]), float(c[6]), c[7])
    return out


a, b = read(sys.argv[1]), read(sys.argv[2])
common = sorted(set(a) & set(b))
orders = [k for k in common if a[k][3] != b[k][3]]
off = sorted(math.dist(a[k][0], b[k][0]) for k in common if a[k][3] == b[k][3])
stands = {k[1] for k in common}
moved = {s for s in stands if len({a[k][3] for k in common if k[1] == s}) > 1}
ok = len(off) > 200 and off[-1] < 0.02 and len(orders) <= len(common) * 0.02 and len(moved) >= 1
print(f"[jetbridge A-B] {len(common)} places of {len(stands)} bridges, {len(moved)} of them told something meanwhile: worst "
      f"{off[-1] * 100 if off else -1:.1f} cm apart, {len(orders)} with another order: {'ok' if ok else 'FAILED'}")
sys.exit(0 if ok else 1)
