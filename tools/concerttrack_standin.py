#!/usr/bin/env python3
"""Stands in for tools/video-track.py in tools/concertmotioncheck.sh (--trackscript): the same arguments and lines, no video.

A link with "slow" in it runs until it is stopped (2 minutes at most), one with "fail" is left out, any other run succeeds:
its first video used, the others not, and a made-up .motion file.
"""
import gzip
import json
import struct
import sys
import time


def say(line):
    print(line, flush=True)


def video(i, used, title, why=""):
    say("[video] " + json.dumps({"i": i, "used": used, "title": title, "why": why}))


args = sys.argv[1:]
links = args[:args.index("--song")]
out = args[args.index("--out") + 1]

if any("slow" in link for link in links):
    for tick in range(600):
        say(f"[track] {min(95, 5 + tick)}% looking very slowly")
        time.sleep(.2)
    sys.exit(1)
if any("fail" in link for link in links):
    say("[track] 20% listening")
    video(0, False, "Another song", "the sound is not this song")
    sys.exit(1)
for percent in (10, 30, 60, 90):
    say(f"[track] {percent}% standing in")
    time.sleep(.5)
for i in range(len(links)):
    video(i, i == 0, f'Stand-in "{i}" é', "" if i == 0 else "the singer was not found in it")
# MotionTrack.cs: version 2, 25 a second, 30 s, one camera; every frame a body (flag 1), all joints zero
frames = 750
with open(out, "wb") as f:
    f.write(gzip.compress(b"UMOT" + struct.pack("<BBii", 2, 25, frames, 1) + (bytes([1, 255]) + bytes(118)) * frames))
