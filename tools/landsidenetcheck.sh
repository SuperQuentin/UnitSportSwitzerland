#!/usr/bin/env bash
# From an airport's car park to its check-in hall over loopback (#2633, src/Airports/Landside/World/LandsideNetProbe): a
# dedicated server on the fixture airport and two clients. Each works the marked ways out by itself (nothing is sent). A walks
# from the car park to the door and in; B, at the door, must see A's copy come along the way B worked out, and one of the
# server's bots follow it from the car park. No terrain data needed. Output in test_output/landsidenet_*.log.
#   GODOT=<exe> [PORT=] tools/landsidenetcheck.sh
. "$(dirname "$0")/lib/twoclient.sh" landsidenet
PORT=${PORT:-7996}
WORLD=(--world fixture --chunks fixture:airport --systems airports,physics,network,interiors --traffic 0 --date 2027-07-15 --time 12 --occasion off)
tc_server 600 120 "$OUT/landsidenet_server.log" --server --port $PORT "${WORLD[@]}" --bots 1 --botsat "${BOT_AT:-2583410,1113080}" --botsafter "LS B watching" --botsonway --botsindoors --botlog
tc_client 540 "$OUT/landsidenet_A.log" "${WORLD[@]}" --connect 127.0.0.1:$PORT --name LandA --landside A & A=$!
mkdir -p "$OUT/userdata_landsidenet_B"
( tc_userdata "$OUT/userdata_landsidenet_B"; tc_client 540 "$OUT/landsidenet_B.log" "${WORLD[@]}" --connect 127.0.0.1:$PORT --name LandB --landside B --landsidebot ) & B=$!
wait $A $B
tc_stop
grep -h "\[landside\]\|\[bots\].*sign\|\[bots\].*gate\|\[bots\].*visit" "$OUT/landsidenet_server.log" | grep -v "status" | head -12
grep -h "\[landside" "$OUT/landsidenet_A.log" "$OUT/landsidenet_B.log"
# nothing is sent: all three must have planned the same ways
ways() { for f in server A B; do grep -aoh "ways [0-9a-f]\{16\}" "$OUT/landsidenet_$f.log" | sort -u | sed "s/^/$f /"; done; }
if [ "$(ways | wc -l)" = 3 ] && [ "$(ways | cut -d' ' -f3 | sort -u | wc -l)" = 1 ]; then echo "[landsidenetcheck] ok   the same ways on the server and both clients"
else echo "[landsidenetcheck] FAIL the ways differ or are missing:"; ways; echo "[landsidenetcheck] RESULT: FAILED"; exit 1; fi
if tc_ok 2 "$OUT/landsidenet_A.log" "$OUT/landsidenet_B.log"; then echo "[landsidenetcheck] RESULT: ok"; exit 0; fi
echo "[landsidenetcheck] RESULT: FAILED (see $OUT/landsidenet_*.log)"; exit 1
