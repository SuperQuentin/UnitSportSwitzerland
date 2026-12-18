#!/usr/bin/env bash
# A lane of a shooting range between real clients (#2407, src/ShootingRange/RangeNetProbe): a headless server on the flat fixture
# with made-up ranges (--rangefixture). A, its pack full, takes a lane and is lent a rifle; B is refused that lane, its forged shots
# and starts change nothing; A shoots a series of known hits; B sees the posture, the marks and the same total; C joins after
# the series and sees the same; A's connection drops and the lane is free; B takes it with its own rifle, then a lent one.
#   GODOT=<exe> [PORT=] tools/rangecheck.sh        logs: test_output/range_*.log
. "$(dirname "$0")/lib/twoclient.sh" range
PORT=${PORT:-7883}
WORLD="--world fixture --chunks fixture:flat --traffic 0 --rangefixture"
tc_server 700 150 "$OUT/range_server.log" --server --port $PORT $WORLD --pvp \
  || { echo "[rangecheck] RESULT: FAILED (the server did not start, see $OUT/range_server.log)"; exit 1; }
# each client its own user://: one player's saved pack is not another's
for r in A B C; do rm -rf "$OUT/userdata_range_$r"; mkdir -p "$OUT/userdata_range_$r"; done
: > "$OUT/range_A.log"; : > "$OUT/range_C.log"
( tc_userdata "$OUT/userdata_range_A"; tc_client 500 "$OUT/range_A.log" --connect 127.0.0.1:$PORT --name RangeA $WORLD --rangenet A ) & A=$!
( tc_userdata "$OUT/userdata_range_B"; tc_client 500 "$OUT/range_B.log" --connect 127.0.0.1:$PORT --name RangeB $WORLD --rangenet B ) & B=$!
# the third comes once the series is shot, and is told A's total to hold the server's copy against
until grep -q "the third may come\|RESULT" "$OUT/range_A.log"; do kill -0 $A 2>/dev/null || break; guard_nap 0.5; done
TOTAL=$(grep -ao "say total [0-9]*" "$OUT/range_A.log" | head -1 | grep -o "[0-9]*$")
if [ -n "$TOTAL" ]; then
  ( tc_userdata "$OUT/userdata_range_C"; tc_client 300 "$OUT/range_C.log" --connect 127.0.0.1:$PORT --name RangeC $WORLD --rangenet C --rangetotal "$TOTAL" ) & C=$!
  wait $C
fi
wait $A $B
tc_stop
grep -ah "\[rangenet" "$OUT/range_A.log" "$OUT/range_B.log" "$OUT/range_C.log"
grep -ah "\[ranges\]" "$OUT/range_server.log"
if tc_ok 3 "$OUT/range_A.log" "$OUT/range_B.log" "$OUT/range_C.log"; then echo "[rangecheck] RESULT: ok"; exit 0; fi
echo "[rangecheck] RESULT: FAILED (see $OUT/range_*.log)"; exit 1
