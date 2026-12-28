#!/usr/bin/env bash
# The airport vehicles one drives, over loopback (#3163, src/Player/AirfieldVehicleNetProbe): a dedicated server on the flat fixture and two headless clients.
# A sprays with a crash tender and lowers a plough's blade; B sees both, and the parked ones as A left them. When both players have gone, the server's
# object containers hold the ordinary lorry A left, and neither the tender nor the plough: their places fill again, so left ones must not be kept. No terrain data needed. Output in
# test_output/airfieldvehiclenet_*.log.
#   GODOT=<exe> [PORT=] tools/airfieldvehiclenetcheck.sh
. "$(dirname "$0")/lib/twoclient.sh" airfieldvehiclenet
PORT=${PORT:-7999}
STORE="$(pwd)/$OUT/airfieldvehiclenet_store"
rm -rf "$STORE"
win() { if command -v cygpath > /dev/null; then cygpath -w "$1"; else echo "$1"; fi; }
WORLD="--world fixture --chunks fixture:flat --traffic 0"
tc_server 240 120 "$OUT/airfieldvehiclenet_server.log" --server --port $PORT --world fixture --chunks fixture:flat --admin-password test --containers-dir "$(win "$STORE")" --containers-quick
client() { tc_client 200 "$OUT/airfieldvehiclenet_$1.log" --connect 127.0.0.1:$PORT --name "Field$1" $WORLD --airfieldvehiclenet "$1"; }
client A & A=$!
client B & B=$!
wait $A $B
# the players are gone: the lorry goes to sleep, and is in the store by the next checkpoint
stored() { cat "$STORE"/* 2>/dev/null | sed 's/\\u0022/"/g; s/\\"/"/g' | grep -oE '"kind": *(104|109|110|111|112)\b' | grep -oE '[0-9]+$' | sort -u | tr '\n' ' '; }
for _ in $(seq 1 120); do [ -n "$(stored)" ] && break; guard_nap 0.5; done
guard_nap 6   # one more checkpoint, for a tender or a plough that would follow it
kept=$(stored)
tc_stop
grep -h "\[airfieldnet" "$OUT/airfieldvehiclenet_A.log" "$OUT/airfieldvehiclenet_B.log"
echo "[airfieldvehiclenetcheck] kinds in the store: ${kept:-none} (only the lorry's)"
if tc_ok 2 "$OUT/airfieldvehiclenet_A.log" "$OUT/airfieldvehiclenet_B.log" && [ "$kept" = "104 " ]; then echo "[airfieldvehiclenetcheck] RESULT: ok"; exit 0; fi
echo "[airfieldvehiclenetcheck] RESULT: FAILED (see $OUT/airfieldvehiclenet_*.log)"; exit 1
