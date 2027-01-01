#!/usr/bin/env bash
# How long a lift station takes to carry somebody who teleports to it, and that it carries them all the while the lines are
# read again (#3383, src/World/Ropeways/LiftSolidProbe): alone, in the "Ski area" (Terrain/Fixture/FixtureLifts), at full speed
# and at 5 frames a second.
#   GODOT=<exe> tools/liftsolidcheck.sh ["Cable car;Gondola"]
cd "$(dirname "$0")/.."
mkdir -p test_output
R=0
for fps in 0 5; do
  LOG=test_output/liftsolid_$fps.log
  bash tools/probe.sh --resolution 640x360 -- --world fixture --chunks fixture:lifts --systems lifts,physics --traffic 0 \
    --date 2027-07-15 --time 11 --liftsolid "${1:-Cable car;Gondola}" --liftsolidfps $fps > "$LOG" 2>&1
  echo "[liftsolidcheck] at ${fps/#0/full} frames a second:"
  grep "\[liftsolid" "$LOG"
  grep -q "RESULT: ok" "$LOG" || R=1
done
[ $R = 0 ] && echo "[liftsolidcheck] RESULT: ok" || echo "[liftsolidcheck] RESULT: FAILED (see test_output/liftsolid_*.log)"
exit $R
