#!/usr/bin/env bash
# The furry convention's outdoors over loopback (#2342 phase 3, src/Occasions/Festivals/Furcon/FurconOutsideNetProbe): a dedicated server on the flat
# fixture, the convention on its pool day (--festival test --date 2027-10-28, sky hour 15:30). Client A in a fursuit drops into the terrace's pool;
# the server soaks the suit and tells A; client B (joined after) sees A's soaked flag replicated and its fur drawn wet, then dry again, and A's torch.
#   GODOT=<exe> [PORT=] tools/furconoutnetcheck.sh
. "$(dirname "$0")/lib/twoclient.sh" furconoutnet
PORT=${PORT:-7938}
DATE="--date 2027-10-28 --festival test --festivalhour 15.5"
WORLD="--world fixture --chunks fixture:flat"
CLIENT="--systems network,physics,ui,occasions,adventure $DATE"
RESULT=ok

tc_server 600 120 "$OUT/furconoutnet_server.log" --server --port $PORT $WORLD --systems network,adventure,occasions,sky $DATE --nofurconbots
rm -f "$OUT/furconoutnet_A.log" "$OUT/furconoutnet_B.log"   # else the wait below reads the last run's line
A_UD="$OUT/userdata_furconoutnet_A"; rm -rf "$A_UD"; mkdir -p "$A_UD"
B_UD="$OUT/userdata_furconoutnet_B"; rm -rf "$B_UD"; mkdir -p "$B_UD"
( tc_userdata "$A_UD"; tc_client 480 "$OUT/furconoutnet_A.log" --connect 127.0.0.1:$PORT --name Wet --furconoutnet A $WORLD $CLIENT ) &
A=$!
for _ in $(seq 1 400); do grep -q "terrace stands here" "$OUT/furconoutnet_A.log" 2>/dev/null && break; kill -0 $A 2>/dev/null || break; guard_nap 0.5; done
( tc_userdata "$B_UD"; tc_client 400 "$OUT/furconoutnet_B.log" --connect 127.0.0.1:$PORT --name Watch --furconoutnet B $WORLD $CLIENT )
wait $A
tc_stop
grep -h "\[furcon\]\|\[furconoutnet" "$OUT/furconoutnet_server.log" "$OUT/furconoutnet_A.log" "$OUT/furconoutnet_B.log" | grep -v " ok " | head -40
tc_ok 1 "$OUT/furconoutnet_A.log" || RESULT=FAILED
tc_ok 1 "$OUT/furconoutnet_B.log" || RESULT=FAILED
if [ "$RESULT" = ok ]; then echo "[furconoutnetcheck] RESULT: ok"; exit 0; fi
echo "[furconoutnetcheck] RESULT: FAILED (see $OUT/furconoutnet_*.log)"; exit 1
