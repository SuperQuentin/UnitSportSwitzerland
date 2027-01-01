#!/usr/bin/env bash
# The apron buses ridden (#3010, src/Airports/Ramp/World/BusRides, ApronBusProbe). SOLO=1: one game alone, on game time. Otherwise a server and
# two clients at the test airport: A and B go by the same bus from the gate to the aircraft and up its stairs, then with a landed flight's bus to
# the terminal, and each must see the other in it at its place; a bot of the server's goes to its seat by bus too. No terrain data needed.
# Output in test_output/apronbus_*.log.
#   GODOT=<exe> [PORT=] [TIME=10.1: there an A320 lands at 08:10 UTC and leaves at 08:55] [SOLO=1] [SHOTS=<dir>, SOLO only: that game has a window, and the other passengers on the stairs are counted] [ONLY=leave,land | ONLY=foot: a gate one walks from]
#   [WHERE="--frame earth --leaves <dir> --at <lat>,<lon>": a real airport, with SYSTEMS=terrain,airports,...] tools/apronbuscheck.sh
. "$(dirname "$0")/lib/twoclient.sh" apronbus
PORT=${PORT:-7917}
WORLD=(--world fixture --chunks fixture:airport --airportbuses)
# those who walk from the gate to the stairs (#3102): no buses there
[ "${ONLY:-}" = foot ] && WORLD=(--world fixture --chunks fixture:airport --airportfoot)
# shellcheck disable=SC2206
[ -n "${WHERE:-}" ] && WORLD=($WHERE)
WORLD+=(${ONLY:+--apronbusonly "$ONLY"} --systems "${SYSTEMS:-airports,physics,network,interiors,sky,ui}" --traffic 0 --airtraffic 1 --date 2027-07-15 --time "${TIME:-10.1}")
if [ -n "${SOLO:-}" ]; then
  HOW=(--headless --fixed-fps 60); PICS=()
  [ -n "${SHOTS:-}" ] && { HOW=(--fixed-fps 60 --resolution 1600x900); PICS=(--style cartoon --passengershots "$SHOTS"); }
  tc_godot "${LIMIT:-1500}" "$OUT/apronbus_solo.log" "${HOW[@]}" --path . -- "${WORLD[@]}" ${PICS[@]+"${PICS[@]}"} --apronbus solo
  grep -ah "\[apronbus\|\[airramp" "$OUT/apronbus_solo.log" | tail -60
  tc_ok 1 "$OUT/apronbus_solo.log" && { echo "[apronbuscheck] RESULT: ok"; exit 0; }
  echo "[apronbuscheck] RESULT: FAILED (see $OUT/apronbus_solo.log)"; exit 1
fi
S=${SECONDS_IN:-1800}
# (the bot leaves with the flight of the leaving trip: after a landing alone its bus is still minutes away)
BOT=(); [ -z "${WHERE:-}" ] && [[ "${ONLY:-leave}" = *leave* ]] && BOT=(--bots 1 --botsat 2583410,1113185 --botsindoors --botlog --botbus)
[ ${#BOT[@]} -gt 0 ] && WAITS=(--apronbusbot) || WAITS=()
tc_server $((S + 200)) 200 "$OUT/apronbus_server.log" --server --port $PORT "${WORLD[@]}" --serverstats --admin-password test "${BOT[@]}"
( tc_userdata "$PWD/$OUT/userdata_apronbus/a"; tc_client "$S" "$OUT/apronbus_A.log" --connect 127.0.0.1:$PORT --name BusA "${WORLD[@]}" ${WAITS[@]+"${WAITS[@]}"} --apronbus a ) & A=$!
( tc_userdata "$PWD/$OUT/userdata_apronbus/b"; tc_client "$S" "$OUT/apronbus_B.log" --connect 127.0.0.1:$PORT --name BusB "${WORLD[@]}" ${WAITS[@]+"${WAITS[@]}"} --apronbus b ) & B=$!
wait "$A"; wait "$B"
# (the clients wait for the bot to sit: without a player near, the server takes its aircraft away)
[ ${#BOT[@]} -gt 0 ] && tc_ok 2 "$OUT/apronbus_A.log" "$OUT/apronbus_B.log" && "$(dirname "$0")/wait-for.sh" -t 420 "$OUT/apronbus_server.log" "in the cabin of .* by the stairs"
tc_stop
grep -ah "\[apronbus" "$OUT/apronbus_A.log" "$OUT/apronbus_B.log"
grep -ah "\[bots\]\|\[airramp" "$OUT/apronbus_server.log" | head -30
if [ ${#BOT[@]} -gt 0 ] && ! grep -aq "\[bots\].*in the cabin of .* by the stairs" "$OUT/apronbus_server.log"; then echo "[apronbuscheck] RESULT: FAILED (no bot went by bus)"; exit 1; fi
if tc_ok 2 "$OUT/apronbus_A.log" "$OUT/apronbus_B.log"; then echo "[apronbuscheck] RESULT: ok"; exit 0; fi
echo "[apronbuscheck] RESULT: FAILED (see $OUT/apronbus_*.log)"; exit 1
