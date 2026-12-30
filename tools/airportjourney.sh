#!/usr/bin/env bash
# The whole way through an airport in one piece (#3025, AirportJourneyProbe): in by the road signs in a car, parked, by the fingerposts to
# the door, by the signs inside to the desk, security, the gate, over the bridge to the seat, off the ground, and by the flight's button to
# where it goes. The way out (passports, belt, street) follows there when that is an airport of the world; at the test airport it never is,
# so the way out is a second game (LEG=back alone, LEG=there without it). One game alone; a table at its end says for
# each part how long it took, what the signs promised and the frame times (true ones only with SHOTS: a window). No terrain data needed at
# the test airport. Output in test_output/airportjourney_there.log and _back.log.
#   GODOT=<exe> [TIME=13.25] [SHOTS=<dir>: a window, a picture of each part] [LEG=there|back|road: from the road signs to the door alone|house: its parking houses, up and down (HOUSE=<id>: one; DOOR=1: only in and out at the door)]
#   [LOOKAT=<lat>,<lon>, with SHOTS: a picture of that place as the car comes to it] [TRAFFIC=<cars>, with traffic in SYSTEMS: what is before the car is said whenever it makes no way] [WHERE="--frame earth --leaves <dir> --at <lat>,<lon>": a real airport, with SYSTEMS=terrain,airports,...] tools/airportjourney.sh
. "$(dirname "$0")/lib/twoclient.sh" airportjourney
WORLD=(--world fixture --chunks fixture:airport)
# shellcheck disable=SC2206
[ -n "${WHERE:-}" ] && WORLD=($WHERE)
HOW=(--headless --fixed-fps 60); PICS=()
[ -n "${SHOTS:-}" ] && { HOW=(--fixed-fps 60 --disable-vsync --resolution 1600x900); PICS=(--style cartoon --passengershots "$SHOTS"); }
LEGS=${LEG:-there back}
[ -n "${WHERE:-}" ] && LEGS=${LEG:-there}
LOGS=()
for L in $LEGS; do
  LOG=$OUT/airportjourney_$L.log; LOGS+=("$LOG"); WAY=()
  [ "$L" = back ] && WAY=(--journeyback --passengerlands)
  [ "$L" = road ] && WAY=(--journeyroad)
  [ "$L" = house ] && WAY=(--journeyhouse ${HOUSE:+"$HOUSE"} ${DOOR:+--journeydoor})   # (a real airport's: WHERE, #3398)
  # (adventure: the travel curtain, for the button)
  tc_godot "${LIMIT:-2400}" "$LOG" "${HOW[@]}" --path . -- "${WORLD[@]}" ${PICS[@]+"${PICS[@]}"} \
    --systems "${SYSTEMS:-airports,dormant,physics,network,interiors,sky,ui,adventure}" --traffic "${TRAFFIC:-0}" --airtraffic 1 --date 2027-07-15 --time "${TIME:-13.25}" --airportjourney ${WAY[@]+"${WAY[@]}"} ${LOOKAT:+--journeylook "$LOOKAT"}
  grep -ah "\[airportjourney" "$LOG" | tail -110
done
tc_ok ${#LOGS[@]} "${LOGS[@]}" && { echo "[airportjourney] RESULT: ok"; exit 0; }
echo "[airportjourney] RESULT: FAILED (see ${LOGS[*]})"; exit 1
