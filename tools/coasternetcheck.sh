#!/usr/bin/env bash
# Two riders of a coaster on each other's screen (#2585, src/World/Coasters/CoasterProbe): a dedicated server and two clients
# on the fun course's Blue Fire. Both take a seat in the same moment, must end in seats of their own, see each other in them
# all the way round (placed from the shared clock) and standing on the platform after.
#   GODOT=<exe> [PORT=] tools/coasternetcheck.sh
. "$(dirname "$0")/lib/twoclient.sh" coasternet
PORT=${PORT:-7893}
WORLD=(--world fixture --chunks fixture:fun --systems coasters,physics,network --traffic 0)
tc_server 400 120 "$OUT/coasternet_server.log" --server --port $PORT --admin-password coaster "${WORLD[@]}"
tc_client 340 "$OUT/coasternet_A.log" "${WORLD[@]}" --connect 127.0.0.1:$PORT --name CoasterA --coasternet A --checkspeed 3 & A=$!
mkdir -p "$OUT/userdata_coasternet_B"
( tc_userdata "$OUT/userdata_coasternet_B"; tc_client 340 "$OUT/coasternet_B.log" "${WORLD[@]}" --connect 127.0.0.1:$PORT --name CoasterB --coasternet B ) & B=$!
wait $A $B
tc_stop
grep -h "\[coaster" "$OUT/coasternet_A.log" "$OUT/coasternet_B.log"
if tc_ok 2 "$OUT/coasternet_A.log" "$OUT/coasternet_B.log"; then echo "[coasternetcheck] RESULT: ok"; exit 0; fi
echo "[coasternetcheck] RESULT: FAILED (see $OUT/coasternet_*.log)"; exit 1
