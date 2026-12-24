#!/usr/bin/env python3
"""Compares the radio of the peers of tools/airradiocheck.sh (#2642): <server log> <A log> <B log>.

Lines "[airradiocheck <role>] call <start> <airport> <channel> <kind> <number> takes <s> at <now> <callsign>", "... read" (its words) and
"... heard" (its sound) "<start> <channel> <kind> <number> late <s> ..." and, the server's, "... event <time> <kind> <number> after <s>" (how late the desk was told); times on the flights' clock. ok: from its first on a client has every
exchange the server gave out, with the same start; none cuts into the one before it on its frequency; what is followed begins within 1 s of
its start, nearly all of it with its sound; a landing or take-off clearance is given before the
wheels touch or leave the ground (one that a server which stood still learnt of more than 3 s late is counted, not judged); and B, who came late, has none from before it came.
"""
import re
import sys

CALL = re.compile(r"\] call ([\d.]+) (\S+) (\w+) (\w+) (\d+) takes ([\d.]+) at ([\d.]+) rate (\d+)")
READ = re.compile(r"\] read ([\d.]+) (\w+) (\w+) (\d+) late (-?[\d.]+)")
HEARD = re.compile(r"\] heard ([\d.]+) (\w+) (\w+) (\d+) late (-?[\d.]+)")
EVENT = re.compile(r"\] event ([\d.]+) (\w+) (\d+) after (-?[\d.]+)")


def read(path):
    calls, read_, heard, events = [], [], [], []
    with open(path, encoding="utf-8", errors="replace") as f:
        for line in f:
            if m := CALL.search(line):
                calls.append((float(m[1]), m[2], m[3], m[4], int(m[5]), float(m[6]), float(m[7]), int(m[8])))
            elif m := READ.search(line):
                read_.append((float(m[1]), m[2], m[3], int(m[4]), float(m[5])))
            elif m := HEARD.search(line):
                heard.append((float(m[1]), m[2], m[3], int(m[4]), float(m[5])))
            elif m := EVENT.search(line):
                events.append((float(m[1]), m[2], int(m[3]), float(m[4])))
    return calls, read_, heard, events


def main():
    (sc, _, _, events), (ac, ar, ah, _), (bc, br, bh, _) = (read(p) for p in sys.argv[1:4])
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
    for start, _, channel, kind, number, takes, _, rate in sorted(sc):
        if start < last.get(channel, 0):
            bad.append(f"{kind} for {number} cuts into the one before on {channel}")
        # (begun while the clock ran faster it lasts longer on it only until the server slows down for it)
        last[channel] = start + takes / rate
    for name, seen, heard in (("A", ar, ah), ("B", br, bh)):
        # the sound is made aside at a low priority: on a machine with no time left a call has its words alone
        silent = len(seen) - len(heard)
        if silent > 1 + len(seen) * 0.2:
            bad.append(f"{name} had no sound for {silent} of {len(seen)}")
        late = [h for h in seen if h[4] > 1.0]
        # (coming to a frequency in the middle of a call is heard from there)
        if len(late) > 1 + len(seen) * 0.1:
            bad.append(f"{name} read {len(late)} of {len(seen)} late: {late[:3]}")
        print(f"[airradiocheck] {name}: {len(seen)} followed, their words {sorted(h[4] for h in seen)[len(seen) // 2]:.2f} s and their sound {sorted(h[4] for h in heard)[len(heard) // 2]:.2f} s after the start (median), {silent} without sound")
    said = stalled = 0
    waits = [0.0]
    for event, call, done in (("ClearedToLand", "Land", "Touchdown"), ("ClearedForTakeOff", "TakeOff", "Airborne")):
        for t, kind, number, after in events:
            end = min((e[0] for e in events if e[1] in (done, "GoAround", "OwnCancel") and e[2] == number and e[0] >= t), default=None)
            if kind != event or end is None:
                continue
            delays = [c[0] - t for c in sc if c[3] == call and c[4] == number and t <= c[0] <= end]
            if delays:
                said += 1
                waits.append(min(delays))
            elif after > 3:
                stalled += 1
                print(f"[airradiocheck] {event} for {number} not said: the server stood still and learnt of it {after:.1f} s late")
            else:
                bad.append(f"{event} for {number} at {t:.2f} not said before {end:.2f}")
    if not said:
        bad.append("no clearance for the runway was said")
    both = {(h[0], h[1]) for h in ah} & {(h[0], h[1]) for h in bh}
    print(f"[airradiocheck] {len(sc)} exchanges, {said} clearances said before the wheels moved on them, {max(waits):.0f} s of the clock after the decision at most, {stalled} lost to a stall, {len(both)} heard by both at once; B's first came {bc[0][0] - sc[0][0]:.0f} s after the server's first")
    if not both:
        bad.append("nothing was heard by both")
    for b in bad:
        print(f"[airradiocheck] WRONG: {b}")
    return 1 if bad else 0


sys.exit(main())
