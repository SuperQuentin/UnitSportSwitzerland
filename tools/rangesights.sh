#!/usr/bin/env bash
# Pictures of the sights at a shooting range (#2498, src/ShootingRange/RangePlayShots, role S), Cartoon and PS1, on the fixture ranges (no real tiles):
# the key list and the monitor on taking a lane, the group off centre after five sighting shots with a known error, and the same after clicking it out.
#   GODOT=<exe> [FOLDER=test_output/correction] tools/rangesights.sh
. "$(dirname "$0")/lib/twoclient.sh" rangesights
PORT=${PORT:-7885}
FOLDER=${FOLDER:-test_output/correction}
WORLD="--world fixture --chunks fixture:flat --traffic 0 --rangefixture"
tc_server 400 150 "$OUT/rangesights_server.log" --server --port $PORT $WORLD \
  || { echo "[rangesights] RESULT: FAILED (the server did not start, see $OUT/rangesights_server.log)"; exit 1; }
rm -rf "$OUT/userdata_rangesights_S"; mkdir -p "$OUT/userdata_rangesights_S"
( tc_userdata "$OUT/userdata_rangesights_S"
  tc_godot 400 "$OUT/rangesights_S.log" --resolution 1600x900 --path . -- --connect 127.0.0.1:$PORT --name RangeS $WORLD --view first --rangeplay S --rangeshots "$FOLDER" ) 
tc_stop
grep -ah "\[rangeplay" "$OUT/rangesights_S.log"
if tc_ok 1 "$OUT/rangesights_S.log"; then echo "[rangesights] RESULT: ok"; exit 0; fi
echo "[rangesights] RESULT: FAILED (see $OUT/rangesights_S.log)"; exit 1
