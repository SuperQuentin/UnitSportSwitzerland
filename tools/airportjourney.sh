#!/usr/bin/env bash
# The whole way through an airport in one piece (#3025, AirportJourneyProbe): in by the road signs in a car, parked, by the fingerposts to
# the door, by the signs inside to the desk, security, the gate, over the bridge to the seat. One game alone; a table at its end says for
# each part how long it took, what the signs promised and the frame times (true ones only with SHOTS: a window). No terrain data needed at
# the test airport. Output in test_output/airportjourney.log.
#   GODOT=<exe> [TIME=13.25] [SHOTS=<dir>: a window, a picture of each part]
#   [WHERE="--frame earth --leaves <dir> --at <lat>,<lon>": a real airport, with SYSTEMS=terrain,airports,...] tools/airportjourney.sh
. "$(dirname "$0")/lib/twoclient.sh" airportjourney
WORLD=(--world fixture --chunks fixture:airport)
# shellcheck disable=SC2206
[ -n "${WHERE:-}" ] && WORLD=($WHERE)
HOW=(--headless --fixed-fps 60); PICS=()
[ -n "${SHOTS:-}" ] && { HOW=(--fixed-fps 60 --disable-vsync --resolution 1600x900); PICS=(--style cartoon --passengershots "$SHOTS"); }
tc_godot "${LIMIT:-1500}" "$OUT/airportjourney.log" "${HOW[@]}" --path . -- "${WORLD[@]}" ${PICS[@]+"${PICS[@]}"} \
  --systems "${SYSTEMS:-airports,dormant,physics,network,interiors,sky,ui}" --traffic 0 --airtraffic 1 --date 2027-07-15 --time "${TIME:-13.25}" --airportjourney
grep -ah "\[airportjourney" "$OUT/airportjourney.log" | tail -90
tc_ok 1 "$OUT/airportjourney.log" && { echo "[airportjourney] RESULT: ok"; exit 0; }
echo "[airportjourney] RESULT: FAILED (see $OUT/airportjourney.log)"; exit 1
