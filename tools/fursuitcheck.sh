#!/usr/bin/env bash
# A fursuit over loopback (src/Avatar/FursuitNetProbe, #2178): a dedicated server, client A in a preset suit (--fursuit fox),
# client B (remote) must see A's FursuitCode, decode the same suit and have A's walker built with it; A changes its suit and
# B follows, a code that does not decode is refused, then A takes the suit off. Headless, on the flat test world.
#   GODOT=<exe> tools/fursuitcheck.sh
. "$(dirname "$0")/lib/twoclient.sh" fursuit
SW=(--world fixture); CW=(--world fixture)
PORT=7863
tc_server 200 120 "$OUT/fursuit_server.log" --server "${SW[@]}" --port $PORT
( tc_userdata "$OUT/userdata_fursuit_A"; tc_client 150 "$OUT/fursuit_A.log" --connect 127.0.0.1:$PORT "${CW[@]}" --name FurA --cache "$OUT/fursuit_cache_A" --fursuit fox --fursuitcheck A ) & A=$!
( tc_userdata "$OUT/userdata_fursuit_B"; tc_client 150 "$OUT/fursuit_B.log" --connect 127.0.0.1:$PORT "${CW[@]}" --name FurB --cache "$OUT/fursuit_cache_B" --fursuitcheck B ) & B=$!
wait $A; wait $B
tc_stop
grep -h "\[fursuit" "$OUT"/fursuit_A.log "$OUT"/fursuit_B.log
if tc_ok 2 "$OUT"/fursuit_A.log "$OUT"/fursuit_B.log; then echo "[fursuit] RESULT: ok"; exit 0; fi
echo "[fursuit] RESULT: FAILED (see $OUT/fursuit_*.log)"; exit 1
