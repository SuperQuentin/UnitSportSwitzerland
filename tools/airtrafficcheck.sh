#!/usr/bin/env bash
# The airports' aircraft on two clients (#2606, src/Airports/Traffic): a server on the fixture airport runs its flights;
# client A stands on the apron, steps aboard an aircraft with its doors open and stays aboard; client B comes later. Every peer
# writes where it has each aircraft once a second of the flights' clock; tools/airtrafficcheck.py compares them: A and B
# with the server and with each other, and A and B with the vehicles at the stands (#2818), which nobody sends. No terrain data needed. Output in test_output/airtraffic_*.log.
#   GODOT=<exe> [PORT=] [SECONDS_IN=840] [TIME=13.93] tools/airtrafficcheck.sh
#   WINTER=1: snow, so de-icers and ploughs, and birds looked for all the time (#3006)
#   HOUR=1 [MINUTES=60] [WHERE="--frame earth --leaves <dir> --at <lat>,<lon>"] tools/airtrafficcheck.sh   one headless game alone, an hour of flights eight times as
#                                                     fast: every one at its time, no overlap, nothing stuck, and what it costs
. "$(dirname "$0")/lib/twoclient.sh" airtraffic
PORT=${PORT:-7893}
WORLD=(--world fixture --chunks fixture:airport --systems airports,network,physics,sky,ui --date 2027-07-15 --time "${TIME:-13.93}")
[ -n "${WINTER:-}" ] && WORLD+=(--occasion none --weather "fall 60" --airfieldoften --systems airports,network,physics,sky,ui,snow)
if [ -n "${HOUR:-}" ]; then
  # shellcheck disable=SC2206
  [ -n "${WHERE:-}" ] && WORLD=($WHERE --date 2027-07-15 --time "${TIME:-12}")
  # on game time: a busy machine makes it slower, not wrong
  tc_godot "${LIMIT:-2300}" "$OUT/airtraffic_hour.log" --headless --fixed-fps 60 --path . -- "${WORLD[@]}" --airtrafficcheck hour --minutes "${MINUTES:-60}" --checkspeed "${SPEED:-8}"
  grep -ah "\[airtraffic\]\|\[airtrafficcheck hour\]" "$OUT/airtraffic_hour.log" | grep -v "OnBlocks\|Pushback \|Airborne \|Touchdown " | tail -30
  tc_ok 1 "$OUT/airtraffic_hour.log" && { echo "[airtrafficcheck] RESULT: ok"; exit 0; }
  echo "[airtrafficcheck] RESULT: FAILED (see $OUT/airtraffic_hour.log)"; exit 1
fi
cut_off() { grep -aq "The server closed the connection\|Could not connect" "$1" 2>/dev/null; }
# 13:56 there: A goes to the next one to leave that one can walk into (pushed back at 14:05) and steps aboard
S=${SECONDS_IN:-840}
# (the server is stopped at the end: its own limit only has to outlast two clients that a busy PC keeps loading)
tc_server $((S + 1200)) 120 "$OUT/airtraffic_server.log" --server --port $PORT "${WORLD[@]}" --airtrafficcheck server --serverstats
tc_client $((S + 300)) "$OUT/airtraffic_A.log" --connect 127.0.0.1:$PORT --name AirA "${WORLD[@]}" --airtrafficcheck a --seconds $((S + 60)) &
A=$!
# B is the late joiner: it comes once A has the airport's aircraft
for _ in $(seq 1 600); do grep -aq "\[airtrafficcheck a\]" "$OUT/airtraffic_A.log" 2>/dev/null && break; kill -0 $A 2>/dev/null || break; cut_off "$OUT/airtraffic_A.log" && break; guard_nap 0.5; done
if cut_off "$OUT/airtraffic_A.log"; then
  _guard_kill_tree "$A"; wait $A 2>/dev/null; tc_stop
  grep -a "\[stall\]" "$OUT/airtraffic_A.log" | sort -t' ' -k6 -n | tail -1 | cut -c1-600
  echo "[airtrafficcheck] RESULT: FAILED (no verdict: A lost the server while it loaded, see the stall above)"; exit 1
fi
tc_client $((S + 240)) "$OUT/airtraffic_B.log" --connect 127.0.0.1:$PORT --name AirB "${WORLD[@]}" --airtrafficcheck b --seconds "$S"
wait $A
tc_stop
grep -ah "\[airtraffic\]" "$OUT/airtraffic_server.log" | head -5
grep -ah "\[airtrafficcheck [ab]\]" "$OUT/airtraffic_A.log" "$OUT/airtraffic_B.log" | grep -v "\] at \|\] ramp "
if tc_ok 2 "$OUT/airtraffic_A.log" "$OUT/airtraffic_B.log" \
   && python tools/airtrafficcheck.py "$OUT/airtraffic_server.log" "$OUT/airtraffic_A.log" "$OUT/airtraffic_B.log"; then
  echo "[airtrafficcheck] RESULT: ok"; exit 0
fi
echo "[airtrafficcheck] RESULT: FAILED (see $OUT/airtraffic_*.log)"; exit 1
