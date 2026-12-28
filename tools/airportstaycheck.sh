#!/usr/bin/env bash
# An airport's car rental, its guards and a passenger's arrival (#2935 part 2b, AirportStayProbe). SOLO=1: one game alone. Otherwise a
# server and two clients at the test airport: A rents a car, drives it and gives it back, is told off by the guards and led out, lands
# with a bag and takes it off the belt; B may not drive A's car, sees the guard and the bag. Then what stays right when somebody drops out
# (#3226, AirportStayProbe.Leave.cs), with the containers on: D parks a rented car and drops out with a bag on the belt, comes back (F) and
# drops out at the wheel, watched by E; the server is killed and started again, and G may not drive the car, H, the renter, may.
# No terrain data needed. Output in test_output/airportstay_*.log. PART=stay|leave: one half alone.
#   GODOT=<exe> [PORT=] [TIME=13.25] [SOLO=1] [SHOTS=<dir>, SOLO only: that game has a window] [ONLY=rent,guards,land]
#   [WHERE="--frame earth --leaves <dir> --at <lat>,<lon>": a real airport, with SYSTEMS=terrain,airports,...] tools/airportstaycheck.sh
. "$(dirname "$0")/lib/twoclient.sh" airportstay
PORT=${PORT:-7911}
WORLD=(--world fixture --chunks fixture:airport)
# shellcheck disable=SC2206
[ -n "${WHERE:-}" ] && WORLD=($WHERE)
WORLD+=(${ONLY:+--airportstayonly "$ONLY"} --systems "${SYSTEMS:-airports,dormant,containers,physics,network,interiors,sky,ui}" --traffic 0 --airtraffic 1 --date 2027-07-15 --time "${TIME:-13.25}")
if [ -n "${SOLO:-}" ]; then
  HOW=(--headless --fixed-fps 60); PICS=()
  [ -n "${SHOTS:-}" ] && { HOW=(--fixed-fps 60 --resolution 1600x900); PICS=(--style cartoon --passengershots "$SHOTS"); }
  tc_godot "${LIMIT:-1500}" "$OUT/airportstay_solo.log" "${HOW[@]}" --path . -- "${WORLD[@]}" ${PICS[@]+"${PICS[@]}"} --passengerlands --airportstay solo
  grep -ah "\[airportstay\|\[guards\|\[rental" "$OUT/airportstay_solo.log" | tail -80
  tc_ok 1 "$OUT/airportstay_solo.log" && { echo "[airportstaycheck] RESULT: ok"; exit 0; }
  echo "[airportstaycheck] RESULT: FAILED (see $OUT/airportstay_solo.log)"; exit 1
fi
S=${SECONDS_IN:-1500}
STORE="$PWD/$OUT/airportstay_store"; rm -rf "$STORE"
command -v cygpath > /dev/null && STORE=$(cygpath -w "$STORE")
SRV=(--server --port $PORT "${WORLD[@]}" --serverstats --admin-password test --passengerlands --containers-dir "$STORE" --containers-quick)
one() { ( tc_userdata "$PWD/$OUT/userdata_airportstay/$1"; tc_client "$S" "$OUT/airportstay_$2.log" --connect 127.0.0.1:$PORT --name "Stay$2" "${WORLD[@]}" --airportstay "$2" ${3:+--airportstaycar "$3"} ); }
# the one who watches first, the other once it stands there: two games that load at once need 5 GB for a moment, and stand for seconds
loaded() { for _ in $(seq 1 300); do grep -aq "flights are known" "$OUT/airportstay_$1.log" 2>/dev/null && return; kill -0 "$2" 2>/dev/null || return; guard_nap 1; done; }
rm -f "$OUT"/airportstay_[A-H].log
tc_server $((S + 200)) 200 "$OUT/airportstay_server.log" "${SRV[@]}"
if [ "${PART:-stay}" = stay ]; then
( tc_userdata "$PWD/$OUT/userdata_airportstay/b"; tc_client "$S" "$OUT/airportstay_B.log" --connect 127.0.0.1:$PORT --name StayB "${WORLD[@]}" --airportstay b ) & B=$!
loaded B "$B"
( tc_userdata "$PWD/$OUT/userdata_airportstay/a"; tc_client "$S" "$OUT/airportstay_A.log" --connect 127.0.0.1:$PORT --name StayA "${WORLD[@]}" --airportstay a ) & A=$!
wait "$A"; wait "$B"
fi
if [ "${PART:-leave}" = leave ]; then
  one c E & E=$!
  loaded E "$E"
  one d D; one d F; wait "$E"
  CAR=$(grep -aho "say car [^ ]*" "$OUT/airportstay_D.log" | tail -1 | cut -d' ' -f3 | tr -d '\r')
  tc_stop; cp "$OUT/airportstay_server.log" "$OUT/airportstay_server1.log"
  tc_server $((S + 200)) 200 "$OUT/airportstay_server.log" "${SRV[@]}"
  one c G "${CAR:-none}"; one d H "${CAR:-none}"
fi
tc_stop
WANT=(); [ "${PART:-stay}" = stay ] && WANT+=(A B); [ "${PART:-leave}" = leave ] && WANT+=(D E F G H)
LOGS=(); for r in "${WANT[@]}"; do LOGS+=("$OUT/airportstay_$r.log"); done
grep -ah "\[airportstay" "${LOGS[@]}"
grep -ah "\[guards\|\[rental\|\[passengers\|\[containers\|\[passenger\]" "$OUT"/airportstay_server*.log | head -60
if tc_ok ${#LOGS[@]} "${LOGS[@]}"; then echo "[airportstaycheck] RESULT: ok"; exit 0; fi
echo "[airportstaycheck] RESULT: FAILED (see $OUT/airportstay_*.log)"; exit 1
