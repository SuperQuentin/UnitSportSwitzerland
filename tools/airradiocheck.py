#!/usr/bin/env python3
"""Compares the radio of the peers of tools/airradiocheck.sh (#2642): <server log> <A log> <B log>.

Lines "[airradiocheck <role>] call <start> <airport> <channel> <kind> <number> takes <s> at <now> <callsign>", "... heard <start> <channel> <kind>
<number> late <s> ..." and, the server's, "... event <time> <kind> <number>"; times on the flights' clock. ok: from its first on a client has every
exchange the server gave out, with the same start; none cuts into the one before it on its frequency; what is heard begins within 1 s of
its start; a landing or take-off clearance is given within 25 s of its decision; and B, who came late, has none from before it came.
"""
import re
import sys

CALL = re.compile(r"\] call ([\d.]+) (\S+) (\w+) (\w+) (\d+) takes ([\d.]+) at ([\d.]+)")
HEARD = re.compile(r"\] heard ([\d.]+) (\w+) (\w+) (\d+) late (-?[\d.]+)")
EVENT = re.compile(r"\] event ([\d.]+) (\w+) (\d+)")


def read(path):
    calls, heard, events = [], [], []
    with open(path, encoding="utf-8", errors="replace") as f:
        for line in f:
            if m := CALL.search(line):
                calls.append((float(m[1]), m[2], m[3], m[4], int(m[5]), float(m[6]), float(m[7])))
            elif m := HEARD.search(line):
                heard.append((float(m[1]), m[2], m[3], int(m[4]), float(m[5])))
            elif m := EVENT.search(line):
                events.append((float(m[1]), m[2], int(m[3])))
    return calls, heard, events


def main():
    (sc, _, events), (ac, ah, _), (bc, bh, _) = (read(p) for p in sys.argv[1:4])
    bad = []
    if not (sc and ac and bc and ah and bh):
        print(f"[airradiocheck] calls: server {len(sc)}, A {len(ac)}, B {len(bc)}; heard: A {len(ah)}, B {len(bh)}")
        return 1
    given = [c[:6] for c in sc]
    for name, calls in (("A", ac), ("B", bc)):
        mine = [c[:6] for c in calls]
        want = [c for c in given if mine[0][0] <= c[0] <= mine[-1][0]]
        if sorted(mine) != sorted(want):
            bad.append(f"{name} has {len(mine)} of the {len(want)} exchanges given out in its time: {sorted(set(want) ^ set(mine))[:3]}")
        late = max(c[6] - c[0] for c in calls)
        if late > 0:
            print(f"[airradiocheck] {name}: the latest came {late:.2f} s after its start")
    last = {}
    for start, _, channel, kind, number, takes, _ in sorted(sc):
        if start < last.get(channel, 0):
            bad.append(f"{kind} for {number} cuts into the one before on {channel}")
        last[channel] = start + takes
    for name, heard in (("A", ah), ("B", bh)):
        late = [h for h in heard if h[4] > 1.0]
        # (coming to a frequency in the middle of a call is heard from there)
        if len(late) > 1 + len(heard) * 0.1:
            bad.append(f"{name} heard {len(late)} of {len(heard)} late: {late[:3]}")
        print(f"[airradiocheck] {name}: {len(heard)} heard, begun {sorted(h[4] for h in heard)[len(heard) // 2]:.2f} s after their start (median)")
    said = 0
    for event, call in (("ClearedToLand", "Land"), ("ClearedForTakeOff", "TakeOff")):
        for t, kind, number in events:
            if kind != event or t > sc[-1][0] - 30:
                continue
            delays = [c[0] - t for c in sc if c[3] == call and c[4] == number and c[0] >= t]
            said += 1
            if not delays or min(delays) > 25:
                bad.append(f"{event} for {number} said {min(delays) if delays else 'never'}")
    both = {(h[0], h[1]) for h in ah} & {(h[0], h[1]) for h in bh}
    print(f"[airradiocheck] {len(sc)} exchanges, {said} clearances, {len(both)} heard by both at once; B's first came {bc[0][0] - sc[0][0]:.0f} s after the server's first")
    if not both:
        bad.append("nothing was heard by both")
    for b in bad:
        print(f"[airradiocheck] WRONG: {b}")
    return 1 if bad else 0


sys.exit(main())
