#!/usr/bin/env bash
# The jet bridges in the running game (#424, src/Airports/Bridges, JetBridgeProbe). SOLO=1: one game alone, on game time. Otherwise a
# server and two clients: A comes in aboard an aircraft, walks through the bridge to the lounge, back in to a seat, then stands in
# bridges as they leave their aircraft; B sees it from the apron; tools/jetbridgecheck.py compares where each of them and the
# server has every bridge, and the orders the bridges of standing aircraft got.
# No terrain data needed at the test airport. Output in test_output/jetbridge_*.log.
#   (STANDS=31+33,9+10 with SOLO=1: the arrival's part at 31 or 33, then at 9 or 10, #3346)
#   GODOT=<exe> [PORT=] [TIME=19.05: there an arrival is due at a bridge at 19:16] [SOLO=1] [SHOTS=<dir>] [WHERE="--frame earth --leaves <dir> --at <lat>,<lon>"] tools/jetbridgecheck.sh
# (LIMIT: only against a hang; the probe waits for each flight itself, up to an hour of the airport's clock, and a busy PC makes that longer)
# SHOTS writes pictures (SOLO only: that game then has a window).
. "$(dirname "$0")/lib/twoclient.sh" jetbridge
PORT=${PORT:-7897}
WORLD=(--world fixture --chunks fixture:airport)
# shellcheck disable=SC2206
[ -n "${WHERE:-}" ] && WORLD=($WHERE)
WORLD+=(--systems "${SYSTEMS:-${WHERE:+terrain,}airports,physics,network,interiors,sky,ui}" --traffic 0 --airtraffic 1 --date 2027-07-15 --time "${TIME:-19.05}")
if [ -n "${SOLO:-}" ]; then
  HOW=(--headless --fixed-fps 60); PICS=()
  [ -n "${SHOTS:-}" ] && { HOW=(--fixed-fps 60 --resolution 1600x900); PICS=(--style cartoon --jetbridgeshots "$SHOTS"); }
  [ -n "${STANDS:-}" ] && PICS+=(--jetbridgestands "$STANDS")
  tc_godot "${LIMIT:-3600}" "$OUT/jetbridge_solo.log" "${HOW[@]}" --path . -- "${WORLD[@]}" "${PICS[@]}" --jetbridge solo
  grep -ah "\[jetbridge\|\[terminal" "$OUT/jetbridge_solo.log" | grep -v "\] pose \|\] told " | tail -60
  tc_ok 1 "$OUT/jetbridge_solo.log" && { echo "[jetbridgecheck] RESULT: ok"; exit 0; }
  echo "[jetbridgecheck] RESULT: FAILED (see $OUT/jetbridge_solo.log)"; exit 1
fi
S=${SECONDS_IN:-2400}
# at the test airport a bot walks to the gate of the stand the arrival is due at (2), goes through its bridge and comes back
BOT=(); [ -z "${WHERE:-}" ] && BOT=(--bots 1 --botsat 2583410,1113185 --botsindoors --botlog --botgate 2)
tc_server $((S + 200)) 200 "$OUT/jetbridge_server.log" --server --port $PORT "${WORLD[@]}" --serverstats --admin-password test --jetbridge server "${BOT[@]}"
tc_client "$S" "$OUT/jetbridge_A.log" --connect 127.0.0.1:$PORT --name BridgeA "${WORLD[@]}" --jetbridge a & A=$!
tc_client "$S" "$OUT/jetbridge_B.log" --connect 127.0.0.1:$PORT --name BridgeB "${WORLD[@]}" --jetbridge b & B=$!
# (by PID: job 1 is the server, and a bare wait would wait for the RAM watchdog, which never ends)
wait "$A"; wait "$B"
tc_stop
grep -ah "\[jetbridge" "$OUT/jetbridge_A.log" "$OUT/jetbridge_B.log" | grep -v "\] pose \|\] told "
grep -ah "\[bots\]" "$OUT/jetbridge_server.log" | grep "gate\|bridge\|cabin\|visit" | head -8
if [ ${#BOT[@]} -gt 0 ] && ! grep -aq "\[bots\].*is back at gate" "$OUT/jetbridge_server.log"; then echo "[jetbridgecheck] RESULT: FAILED (no bot went aboard and back)"; exit 1; fi
if tc_ok 2 "$OUT/jetbridge_A.log" "$OUT/jetbridge_B.log" && python tools/jetbridgecheck.py "$OUT/jetbridge_server.log" "$OUT/jetbridge_A.log" "$OUT/jetbridge_B.log"; then
  echo "[jetbridgecheck] RESULT: ok"; exit 0
fi
echo "[jetbridgecheck] RESULT: FAILED (see $OUT/jetbridge_*.log)"; exit 1
