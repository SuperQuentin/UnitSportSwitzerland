#!/usr/bin/env bash
# What becomes of an airport's spare vehicle that is driven away (#3163, src/Airports/Ramp/World/AirRamp.Spares.cs, AirfieldVehicleNetProbe): a server and two
# clients at the test airport, with places that fill again after 4 s. No second crash tender while S sits in the first, nor beside it once it is left; S gone,
# it stands there with W near. Then the server is killed and started again on the same object containers: R finds each of the four once, at its place,
# and the place of one that is gone for good fills again.
# No terrain data needed. Output in test_output/airfieldspare_*.log.
#   GODOT=<exe> [PORT=] tools/airfieldsparenetcheck.sh
. "$(dirname "$0")/lib/twoclient.sh" airfieldspare
PORT=${PORT:-7998}
STORE="$(pwd)/$OUT/airfieldspare_store"
rm -rf "$STORE"
win() { if command -v cygpath > /dev/null; then cygpath -w "$1"; else echo "$1"; fi; }
WORLD=(--world fixture --chunks fixture:airport --systems airports,network,physics,sky,ui,containers --traffic 0 --airtraffic 1 --date 2027-07-15 --time 13.5 --occasion off)
SRV=(--server --port $PORT "${WORLD[@]}" --admin-password test --standrespawn 4 --containers-dir "$(win "$STORE")" --containers-quick)
client() { tc_client 500 "$OUT/airfieldspare_$1.log" --connect 127.0.0.1:$PORT --name "Spare$1" "${WORLD[@]}" --airfieldvehiclenet "$1"; }
tc_server 900 200 "$OUT/airfieldspare_server1.log" "${SRV[@]}" || { echo "[airfieldsparenetcheck] RESULT: FAILED (server 1 did not start)"; exit 1; }
client S & S=$!
client W & W=$!
wait $S $W
tc_stop
tc_server 600 200 "$OUT/airfieldspare_server2.log" "${SRV[@]}" || { echo "[airfieldsparenetcheck] RESULT: FAILED (server 2 did not start)"; exit 1; }
client R
tc_stop
grep -h "\[airfieldnet" "$OUT"/airfieldspare_{S,W,R}.log
grep -ah "to drive it\|\[containers\]" "$OUT"/airfieldspare_server{1,2}.log
if tc_ok 3 "$OUT"/airfieldspare_{S,W,R}.log; then echo "[airfieldsparenetcheck] RESULT: ok"; exit 0; fi
echo "[airfieldsparenetcheck] RESULT: FAILED (see $OUT/airfieldspare_*.log)"; exit 1
