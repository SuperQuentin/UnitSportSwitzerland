#!/usr/bin/env bash
# The cabin between two buildings of an airport over loopback (#2977, src/Airports/Building/ShuttleProbe): a dedicated server on
# the fixture airport with a dock added to it, and two clients. A rides from the terminal to the dock and back on its own feet;
# B, in the dock, must see A's copy there and never between the buildings, and one of the server's bots that rode as well.
# No terrain data needed. Output in test_output/shuttleride_*.log.
#   GODOT=<exe> [PORT=] tools/shuttleridecheck.sh
. "$(dirname "$0")/lib/twoclient.sh" shuttleride
PORT=${PORT:-7888}
WORLD=(--world fixture --chunks fixture:airport --airportdock --systems airports,physics,network,interiors --traffic 0 --date 2027-07-15 --time 12 --occasion off)
tc_server 700 120 "$OUT/shuttleride_server.log" --server --port $PORT "${WORLD[@]}" --bots 1 --botsat "${BOT_AT:-2583410,1113185}" --botsindoors --botlog --botcabin
tc_client 640 "$OUT/shuttleride_A.log" "${WORLD[@]}" --connect 127.0.0.1:$PORT --name RideA --shuttleride A & A=$!
mkdir -p "$OUT/userdata_shuttleride_B"
( tc_userdata "$OUT/userdata_shuttleride_B"; tc_client 640 "$OUT/shuttleride_B.log" "${WORLD[@]}" --connect 127.0.0.1:$PORT --name RideB --shuttleride B --shuttlebot ) & B=$!
wait $A $B
tc_stop
grep -h "\[terminals\]\|\[bots\].*rode\|\[bots\].*gate\|\[bots\].*visit\|\[bots\].*street" "$OUT/shuttleride_server.log" | grep -v "status" | head -14
grep -h "\[shuttleride" "$OUT/shuttleride_A.log" "$OUT/shuttleride_B.log"
if tc_ok 2 "$OUT/shuttleride_A.log" "$OUT/shuttleride_B.log"; then echo "[shuttleridecheck] RESULT: ok"; exit 0; fi
echo "[shuttleridecheck] RESULT: FAILED (see $OUT/shuttleride_*.log)"; exit 1
