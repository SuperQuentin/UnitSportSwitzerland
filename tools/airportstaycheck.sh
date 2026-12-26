#!/usr/bin/env bash
# An airport's car rental, its guards and a passenger's arrival (#2935 part 2b, AirportStayProbe). SOLO=1: one game alone. Otherwise a
# server and two clients at the test airport: A rents a car, drives it and gives it back, is told off by the guards and led out, lands
# with a bag and takes it off the belt; B may not drive A's car, sees the guard and the bag. No terrain data needed. Output in
# test_output/airportstay_*.log.
#   GODOT=<exe> [PORT=] [TIME=13.25] [SOLO=1] [SHOTS=<dir>, SOLO only: that game has a window] [ONLY=rent,guards,land]
#   [WHERE="--frame earth --leaves <dir> --at <lat>,<lon>": a real airport, with SYSTEMS=terrain,airports,...] tools/airportstaycheck.sh
. "$(dirname "$0")/lib/twoclient.sh" airportstay
PORT=${PORT:-7911}
WORLD=(--world fixture --chunks fixture:airport)
# shellcheck disable=SC2206
[ -n "${WHERE:-}" ] && WORLD=($WHERE)
WORLD+=(${ONLY:+--airportstayonly "$ONLY"} --systems "${SYSTEMS:-airports,dormant,physics,network,interiors,sky,ui}" --traffic 0 --airtraffic 1 --date 2027-07-15 --time "${TIME:-13.25}")
if [ -n "${SOLO:-}" ]; then
  HOW=(--headless --fixed-fps 60); PICS=()
  [ -n "${SHOTS:-}" ] && { HOW=(--fixed-fps 60 --resolution 1600x900); PICS=(--style cartoon --passengershots "$SHOTS"); }
  tc_godot "${LIMIT:-1500}" "$OUT/airportstay_solo.log" "${HOW[@]}" --path . -- "${WORLD[@]}" ${PICS[@]+"${PICS[@]}"} --passengerlands --airportstay solo
  grep -ah "\[airportstay\|\[guards\|\[rental" "$OUT/airportstay_solo.log" | tail -80
  tc_ok 1 "$OUT/airportstay_solo.log" && { echo "[airportstaycheck] RESULT: ok"; exit 0; }
  echo "[airportstaycheck] RESULT: FAILED (see $OUT/airportstay_solo.log)"; exit 1
fi
S=${SECONDS_IN:-1500}
tc_server $((S + 200)) 200 "$OUT/airportstay_server.log" --server --port $PORT "${WORLD[@]}" --serverstats --admin-password test --passengerlands
( tc_userdata "$PWD/$OUT/userdata_airportstay/a"; tc_client "$S" "$OUT/airportstay_A.log" --connect 127.0.0.1:$PORT --name StayA "${WORLD[@]}" --airportstay a ) & A=$!
( tc_userdata "$PWD/$OUT/userdata_airportstay/b"; tc_client "$S" "$OUT/airportstay_B.log" --connect 127.0.0.1:$PORT --name StayB "${WORLD[@]}" --airportstay b ) & B=$!
wait "$A"; wait "$B"
tc_stop
grep -ah "\[airportstay" "$OUT/airportstay_A.log" "$OUT/airportstay_B.log"
grep -ah "\[guards\|\[rental" "$OUT/airportstay_server.log" | head -30
if tc_ok 2 "$OUT/airportstay_A.log" "$OUT/airportstay_B.log"; then echo "[airportstaycheck] RESULT: ok"; exit 0; fi
echo "[airportstaycheck] RESULT: FAILED (see $OUT/airportstay_*.log)"; exit 1
