#!/usr/bin/env bash
# A flight with a player aboard (#2935, src/Airports/Traffic/AirTraffic.EnRoute.cs, AirPassengers.Flight.cs, PassengerProbe.Flight.cs).
# SOLO=1: one game alone. Otherwise a server and two clients at the test airport: A sits in an aircraft that leaves, is carried through
# pushback, take-off and climb, walks about in the cruise, and takes the button to the destination; B watches from the apron: A stays in
# its seat, and the aircraft is gone once nobody is in it. Output in test_output/passengerflight_*.log.
# The test airport's world has no ground beyond it: there the check wants one brought back to the airport. The landing near a destination
# without an airport is seen in a region with the generated terrain round it: WHERE="<its flags>", SOLO=1 or OFF=1 OFF_AT=air.
# BESIDE=1: B sits in the seat next to A's and goes along; both count the other passengers in every frame of the take-off (#3498),
#   each game stopped for 0.7 s now and then, as a busy machine does.
# VIEW=1: one game alone, the outside view from a seat at the stand, in the climb and in the descent, and the button before the doors shut (#3075).
#   GODOT=<exe> [PORT=] [DATE=] [TIME=] [SOLO=1 | OFF=1: logging off in flight] [SPEED=<x, SOLO only: 8, the most>] [SHOTS=<dir>, SOLO only: that game has a window; STYLE=real+ and others, cartoon by itself]
#   [TO=<ICAO>, SOLO only: stays aboard to that airport, with WHERE="<flags of a world that has both, --at the first>"; Geneva to Zurich: DATE=2027-07-17 TIME=10.0, two aircraft with a cabin] tools/passengerflightcheck.sh
# (each kind of run its own user://: a start clears it, and took the identity of who was in the air in another one)
KIND=passengerflight${OFF:+_off}${BESIDE:+_beside}${SOLO:+_solo${TO:-}}
. "$(dirname "$0")/lib/twoclient.sh" "$KIND"
PORT=${PORT:-7903}
WORLD=(--world fixture --chunks fixture:airport --systems "airports,physics,network,interiors,sky,ui,adventure")   # (adventure: the travel curtain)
[ -n "${WHERE:-}" ] && read -ra WORLD <<< "$WHERE"
WORLD+=(--traffic 0 --airtraffic 1 --date "${DATE:-2027-07-15}" --time "${TIME:-13.25}")
if [ -n "${VIEW:-}" ]; then SOLO=1; fi
if [ -n "${SOLO:-}" ]; then
  HOW=(--headless --fixed-fps 60); PICS=()
  [ -n "${SHOTS:-}" ] && { HOW=(--fixed-fps 60 --resolution 1600x900); [ "${STYLE:-}" = real+ ] && HOW+=(--rendering-method forward_plus); PICS=(--style "${STYLE:-cartoon}" --passengershots "$SHOTS"); }
  [ -n "${TO:-}" ] && PICS+=(--flightto "$TO")
  [ -n "${SPEED:-}" ] && PICS+=(--checkspeed "$SPEED")
  tc_godot "${LIMIT:-2400}" "$OUT/passengerflight_solo${TO:-}.log" "${HOW[@]}" --path . -- "${WORLD[@]}" ${PICS[@]+"${PICS[@]}"} --passenger "$([ -n "${VIEW:-}" ] && echo view || echo flysolo)"
  grep -ahE "\[passenger|\[airtraffic\]" "$OUT/passengerflight_solo${TO:-}.log" | tail -90
  tc_ok 1 "$OUT/passengerflight_solo${TO:-}.log" && { echo "[passengerflightcheck] RESULT: ok"; exit 0; }
  echo "[passengerflightcheck] RESULT: FAILED (see $OUT/passengerflight_solo${TO:-}.log)"; exit 1
fi
S=${SECONDS_IN:-2000}
if [ -n "${OFF:-}" ]; then   # logged off while it taxies, then in the air; the same player back on the same server
  LOGS=()
  for AT in ${OFF_AT:-ground air}; do
    tc_server $((S + 200)) 200 "$OUT/passengerflight_off_${AT}_server.log" --server --port $PORT "${WORLD[@]}" --serverstats --admin-password test
    for ROLE in fly back; do
      LOG=$OUT/passengerflight_off_${AT}_$ROLE.log; LOGS+=("$LOG")
      ( tc_userdata "$PWD/$OUT/userdata_$KIND/$AT"; tc_client "$S" "$LOG" --connect 127.0.0.1:$PORT --name PassA "${WORLD[@]}" --passenger $ROLE --logoff $AT )
      grep -ahE "\[passenger" "$LOG" | tail -12
    done
    tc_stop
    grep -ahE "\[passenger\]|\[sleepers\]" "$OUT/passengerflight_off_${AT}_server.log" | tail -6
  done
  tc_ok ${#LOGS[@]} "${LOGS[@]}" && { echo "[passengerflightcheck] RESULT: ok"; exit 0; }
  echo "[passengerflightcheck] RESULT: FAILED (see $OUT/passengerflight_off_*.log)"; exit 1
fi
tc_server $((S + 200)) 200 "$OUT/passengerflight_server.log" --server --port $PORT "${WORLD[@]}" --serverstats --admin-password test
( tc_userdata "$PWD/$OUT/userdata_$KIND/a"; tc_client "$S" "$OUT/passengerflight_A.log" --connect 127.0.0.1:$PORT --name PassA "${WORLD[@]}" --passenger fly ${BESIDE:+--hitches} ) & A=$!
( tc_userdata "$PWD/$OUT/userdata_$KIND/b"; tc_client "$S" "$OUT/passengerflight_B.log" --connect 127.0.0.1:$PORT --name PassB "${WORLD[@]}" --passenger see ${BESIDE:+--beside --hitches} ) & B=$!
wait "$A"; wait "$B"
tc_stop
grep -ahE "\[passenger|\[airtraffic\].*(somebody|gone|aboard|has it)" "$OUT/passengerflight_A.log" "$OUT/passengerflight_B.log"
grep -ahE "\[passenger\]|\[airtraffic\]" "$OUT/passengerflight_server.log" | tail -30
if tc_ok 2 "$OUT/passengerflight_A.log" "$OUT/passengerflight_B.log"; then echo "[passengerflightcheck] RESULT: ok"; exit 0; fi
echo "[passengerflightcheck] RESULT: FAILED (see $OUT/passengerflight_*.log)"; exit 1
