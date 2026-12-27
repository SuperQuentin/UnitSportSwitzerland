#!/usr/bin/env python3
"""Mean of a phone run's frames.csv from 70 s on (#2176): python tools/phone-frames.py test_output/phone/<label>... [from_s]"""
import csv, sys, os
args = [a for a in sys.argv[1:]]
start = float(args.pop()) if args and args[-1].replace('.', '').isdigit() else 70.0
print(f"{'run':28} {'fps':>5} {'frame':>6} {'gpu':>6} {'tris M':>7} {'draws':>6} {'n':>5}")
for d in args:
    rows = [r for r in csv.DictReader(open(os.path.join(d, 'frames.csv'))) if float(r['t_s']) >= start]
    if not rows: print(f"{os.path.basename(d.rstrip('/')):28} no frames"); continue
    m = lambda k: sum(float(r[k]) for r in rows) / len(rows)
    print(f"{os.path.basename(d.rstrip('/')):28} {1000 / m('frame_ms'):5.1f} {m('frame_ms'):6.1f} {m('gpu_ms'):6.1f} {m('prims') / 1e6:7.2f} {m('draws'):6.0f} {len(rows):5}")
