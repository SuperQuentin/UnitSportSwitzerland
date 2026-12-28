#!/usr/bin/env bash
# The airport vehicles one drives, over loopback (#3163, src/Player/AirfieldVehicleNetProbe): a dedicated server on the flat fixture and two headless clients.
# A sprays with a crash tender and lowers a plough's blade; B sees both, and the parked ones as A left them. No terrain data needed. Output in
# test_output/airfieldvehiclenet_*.log.
#   GODOT=<exe> [PORT=] tools/airfieldvehiclenetcheck.sh
. "$(dirname "$0")/lib/twoclient.sh" airfieldvehiclenet
PORT=${PORT:-7999}
WORLD="--world fixture --chunks fixture:flat --traffic 0"
tc_server 240 120 "$OUT/airfieldvehiclenet_server.log" --server --port $PORT --world fixture --chunks fixture:flat --admin-password test
client() { tc_client 200 "$OUT/airfieldvehiclenet_$1.log" --connect 127.0.0.1:$PORT --name "Field$1" $WORLD --airfieldvehiclenet "$1"; }
client A & A=$!
client B & B=$!
wait $A $B
tc_stop
grep -h "\[airfieldnet" "$OUT/airfieldvehiclenet_A.log" "$OUT/airfieldvehiclenet_B.log"
if tc_ok 2 "$OUT/airfieldvehiclenet_A.log" "$OUT/airfieldvehiclenet_B.log"; then echo "[airfieldvehiclenetcheck] RESULT: ok"; exit 0; fi
echo "[airfieldvehiclenetcheck] RESULT: FAILED (see $OUT/airfieldvehiclenet_*.log)"; exit 1
