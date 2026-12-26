#!/usr/bin/env bash
# The airports' radio on two clients (#2642, src/Airports/Radio): a server on the fixture airport runs its flights; client A goes up the
# control tower and follows a landing and a departure on its frequencies, then asks for a take-off of its own; client B comes later and
# hears a departure from that aircraft's cockpit. Every peer writes each exchange as it comes and as it is heard; tools/airradiocheck.py
# compares them. The server runs the minutes when nothing is said four times as fast. No terrain data needed. Output in test_output/airradio_*.log.
#   GODOT=<exe> [PORT=] [TIME=13.2] tools/airradiocheck.sh
#   SHOTS=<dir> tools/airradiocheck.sh   one windowed game alone, with pictures of the words on the screen (OWN=1: without the tower; RES=1280x720, SCALE=1.5: a smaller window, larger writing)
#   STRESS=on|made|off [FOR=420] tools/airradiocheck.sh   one headless game alone, one exchange after the other: does the radio crash it (made: sounds made, never played)
TC_HOLD=${TC_HOLD:-3900}
. "$(dirname "$0")/lib/twoclient.sh" airradio${STRESS:+stress}
PORT=${PORT:-7896}
# two clients: early enough that B, who comes last, still boards the departure of 13:20 (a slow machine takes eight minutes to have both in)
[ -n "${SHOTS:-}" ] || TIME=${TIME:-13.1}
WORLD=(--world fixture --chunks fixture:airport --frame earth --systems airports,network,physics,sky,ui --occasion off --date 2027-07-15 --time "${TIME:-13.2}")
# this run's own logs: another way of it may run beside it
LOGS=("$OUT"/airradio_{server,A,B}.log); [ -z "${SHOTS:-}" ] || LOGS=("$OUT/airradio_shots.log"); [ -z "${STRESS:-}" ] || LOGS=("$OUT/airradio_stress.log")
rm -f "${LOGS[@]}"
# failed <why>: ends the check; a run the guard stopped for memory (it says so in the log of the peer it stopped) proves nothing: 137, run it again
failed() {
  if grep -ahE "\(floor [0-9]+ MB\): killing|^\[guard\] stopped by the gaming guard" "${LOGS[@]}" 2>/dev/null; then
    echo "[airradiocheck] RESULT: FAILED (stopped by the guard, not judged)"; exit 137
  fi
  echo "[airradiocheck] RESULT: FAILED ($1)"; exit 1
}
if [ -n "${SHOTS:-}" ]; then
  tc_godot 2400 "$OUT/airradio_shots.log" --resolution "${RES:-1600x900}" --path . -- "${WORLD[@]}" --view first --render-scale 1 --aa Fxaa --airradiocheck shots --airradiodir "$SHOTS" ${OWN:+--airradioown} ${SCALE:+--airradioscale "$SCALE"}
  grep -ah "\[airradiocheck" "$OUT/airradio_shots.log" | grep -v "\] call " | tail -60
  tc_ok 1 "$OUT/airradio_shots.log" || failed "see $OUT/airradio_shots.log"
  exit 0
fi
if [ -n "${STRESS:-}" ]; then
  # it ends itself after FOR s, or 150 s in when it never began: at this limit (124) it hangs
  tc_godot $(( ${FOR:-420} + 230 )) "$OUT/airradio_stress.log" --headless --path . -- "${WORLD[@]}" --view first --airradiocheck stress --airradiostress "$STRESS" --airradiofor "${FOR:-420}"
  r=$?
  case $r in 0) how="by itself, clean";; 1) how="by itself, failed";; 124) how="stopped: it hung";; 137|143) how="stopped by the guard or killed";; *) how="crashed";; esac
  echo "[airradiocheck] the game ended with $r ($how)"
  grep -ah "\[airradiocheck\|Fatal error" "$OUT/airradio_stress.log" | grep -v "\] call " | tail -4
  # (the game may have written over the guard's own line in the log)
  case $r in 137|143) echo "[airradiocheck] RESULT: FAILED (stopped by the guard, not judged)"; exit 137;; esac
  [ $r = 0 ] && tc_ok 1 "$OUT/airradio_stress.log" || failed "see $OUT/airradio_stress.log"
  exit 0
fi
L=2400
tc_server $((L + 1200)) 180 "$OUT/airradio_server.log" --server --port $PORT "${WORLD[@]}" --airradiocheck server
# join <letter> <what its log says once it is on its way>: a client in the background, its PID in JOINED. On a machine busy with other work
# the server may leave one's version check unanswered: that client only sits there, so it is stopped and joins again
join() {
  local log="$OUT/airradio_$1.log" way
  way=$(echo "$1" | tr AB ab)
  for _ in 1 2 3; do
    : > "$log"
    tc_client $L "$log" --connect 127.0.0.1:$PORT --name Radio$1 "${WORLD[@]}" --view first --airradiocheck "$way" &
    JOINED=$!
    while kill -0 $JOINED 2>/dev/null; do
      grep -aq "$2" "$log" && return 0
      grep -aq "did not answer the version check" "$log" && break
      guard_nap 0.5
    done
    grep -aq "did not answer the version check" "$log" || break
    echo "[airradiocheck] client $1 was not let in, once more"
    tc_stop $JOINED
  done
  failed "client $1 never got going, see $log"
}
join A "stage 3"; A=$JOINED
# B is the late joiner: it comes once A listens in the tower
join B "\[airradiocheck b\] stage"; wait $JOINED
wait $A
tc_stop
grep -ah "\[airradiocheck [ab]\]" "$OUT/airradio_A.log" "$OUT/airradio_B.log" | grep -v "\] call "
if tc_ok 2 "$OUT/airradio_A.log" "$OUT/airradio_B.log" \
   && python tools/airradiocheck.py "$OUT/airradio_server.log" "$OUT/airradio_A.log" "$OUT/airradio_B.log"; then
  echo "[airradiocheck] RESULT: ok"; exit 0
fi
failed "see $OUT/airradio_*.log"
