#!/usr/bin/env bash
# A player as an airline passenger, from the ticket to the seat (#2935, src/Airports/Passenger, PassengerProbe). SOLO=1: one game
# alone. Otherwise a server and two clients at the test airport: A buys, checks in, drops a bag, goes through security with a pistol
# and gets it back in the street and when knocked out, has the pass read and sits in its seat; B hears the arch and the reader,
# is refused A's seat and sees A in it; then the server is restarted and A comes back (C): what was held is still given back.
# The server's own bot takes a flight too. No terrain data needed. Output in test_output/passenger_*.log.
#   GODOT=<exe> [PORT=] [TIME=13.25: KL 2497 at 12:05 boards at 11:27 there] [SOLO=1] [HELP=1, SOLO only: the information desk and passport control (#3296)] [ARRIVALS=1, SOLO only: the others of a flight that lands get off (#3049)] [SHOTS=<dir>, SOLO only: that game has a window] tools/passengercheck.sh
. "$(dirname "$0")/lib/twoclient.sh" passenger
PORT=${PORT:-7899}
WORLD=(--world fixture --chunks fixture:airport --systems "airports,physics,network,interiors,sky,ui" --traffic 0 --airtraffic 1 --date 2027-07-15 --time "${TIME:-13.25}")
if [ -n "${SOLO:-}" ]; then
  HOW=(--headless --fixed-fps 60); PICS=()
  [ -n "${SHOTS:-}" ] && { HOW=(--fixed-fps 60 --resolution 1600x900); PICS=(--style cartoon --passengershots "$SHOTS"); }
  tc_godot "${LIMIT:-2400}" "$OUT/passenger_solo.log" "${HOW[@]}" --path . -- "${WORLD[@]}" ${PICS[@]+"${PICS[@]}"} --passenger "$([ -n "${ARRIVALS:-}" ] && echo arrivals || { [ -n "${HELP:-}" ] && echo help; } || echo solo)"
  grep -ah "\[passenger" "$OUT/passenger_solo.log" | tail -70
  tc_ok 1 "$OUT/passenger_solo.log" && { echo "[passengercheck] RESULT: ok"; exit 0; }
  echo "[passengercheck] RESULT: FAILED (see $OUT/passenger_solo.log)"; exit 1
fi
S=${SECONDS_IN:-2000}
SERVER_ARGS=(--server --port $PORT "${WORLD[@]}" --serverstats --admin-password test)
tc_server $((S + 200)) 200 "$OUT/passenger_server.log" "${SERVER_ARGS[@]}" --bots 1 --botsat 2583410,1113185 --botsindoors --botlog --botfly
A_UD=$PWD/$OUT/userdata_passenger/a; B_UD=$PWD/$OUT/userdata_passenger/b
( tc_userdata "$A_UD"; tc_client "$S" "$OUT/passenger_A.log" --connect 127.0.0.1:$PORT --name PassA "${WORLD[@]}" --passenger a ) & A=$!
( tc_userdata "$B_UD"; tc_client "$S" "$OUT/passenger_B.log" --connect 127.0.0.1:$PORT --name PassB "${WORLD[@]}" --passenger b ) & B=$!
wait "$A"; wait "$B"
tc_stop
GUN=$(grep -ao "held at the end: pistol .*" "$OUT/passenger_A.log" | sed 's/.*pistol //' | tr -d '\r')
if [ -n "$GUN" ]; then
  tc_server 600 200 "$OUT/passenger_server2.log" "${SERVER_ARGS[@]}"
  ( tc_userdata "$A_UD"; tc_client 500 "$OUT/passenger_C.log" --connect 127.0.0.1:$PORT --name PassA "${WORLD[@]}" --passenger c --passengergun "$GUN" )
  tc_stop
else echo "nothing was held at the end of A" > "$OUT/passenger_C.log"; fi
grep -ah "\[passenger" "$OUT/passenger_A.log" "$OUT/passenger_B.log" "$OUT/passenger_C.log"
grep -ah "\[bots\]" "$OUT/passenger_server.log" | grep "gate\|bridge\|cabin\|seat\|gives up" | head -12
BOT=0; grep -aq "\[bots\].*sits in its seat" "$OUT/passenger_server.log" && BOT=1
[ $BOT = 1 ] || echo "[passengercheck] no bot sat in its seat"
if [ $BOT = 1 ] && tc_ok 3 "$OUT/passenger_A.log" "$OUT/passenger_B.log" "$OUT/passenger_C.log"; then echo "[passengercheck] RESULT: ok"; exit 0; fi
echo "[passengercheck] RESULT: FAILED (see $OUT/passenger_*.log)"; exit 1
