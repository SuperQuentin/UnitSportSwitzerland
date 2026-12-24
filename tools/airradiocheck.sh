#!/usr/bin/env bash
# The airports' radio on two clients (#2642, src/Airports/Radio): a server on the fixture airport runs its flights; client A goes up the
# control tower and follows a landing and a departure on its frequencies, then asks for a take-off of its own; client B comes later and
# hears a departure from that aircraft's cockpit. Every peer writes each exchange as it comes and as it is heard; tools/airradiocheck.py
# compares them. The server runs the minutes when nothing is said four times as fast. No terrain data needed. Output in test_output/airradio_*.log.
#   GODOT=<exe> [PORT=] [TIME=13.2] tools/airradiocheck.sh
#   SHOTS=<dir> tools/airradiocheck.sh   one windowed game alone, with pictures of the words on the screen (OWN=1: without the tower; RES=1280x720, SCALE=1.5: a smaller window, larger writing)
TC_HOLD=${TC_HOLD:-2700}
. "$(dirname "$0")/lib/twoclient.sh" airradio
PORT=${PORT:-7896}
WORLD=(--world fixture --chunks fixture:airport --frame earth --systems airports,network,physics,sky,ui --occasion off --date 2027-07-15 --time "${TIME:-13.2}")
if [ -n "${SHOTS:-}" ]; then
  tc_godot 2400 "$OUT/airradio_shots.log" --resolution "${RES:-1600x900}" --path . -- "${WORLD[@]}" --view first --render-scale 1 --aa Fxaa --airradiocheck shots --airradiodir "$SHOTS" ${OWN:+--airradioown} ${SCALE:+--airradioscale "$SCALE"}
  grep -ah "\[airradiocheck" "$OUT/airradio_shots.log" | grep -v "\] call " | tail -60
  tc_ok 1 "$OUT/airradio_shots.log"; exit
fi
L=2400
tc_server $((L + 300)) 180 "$OUT/airradio_server.log" --server --port $PORT "${WORLD[@]}" --airradiocheck server
tc_client $L "$OUT/airradio_A.log" --connect 127.0.0.1:$PORT --name RadioA "${WORLD[@]}" --view first --airradiocheck a &
A=$!
# B is the late joiner: it comes once A listens in the tower
for _ in $(seq 1 1200); do grep -aq "stage 3" "$OUT/airradio_A.log" 2>/dev/null && break; kill -0 $A 2>/dev/null || break; guard_nap 0.5; done
tc_client $L "$OUT/airradio_B.log" --connect 127.0.0.1:$PORT --name RadioB "${WORLD[@]}" --view first --airradiocheck b
wait $A
tc_stop
grep -ah "\[airradiocheck [ab]\]" "$OUT/airradio_A.log" "$OUT/airradio_B.log" | grep -v "\] call "
if tc_ok 2 "$OUT/airradio_A.log" "$OUT/airradio_B.log" \
   && python tools/airradiocheck.py "$OUT/airradio_server.log" "$OUT/airradio_A.log" "$OUT/airradio_B.log"; then
  echo "[airradiocheck] RESULT: ok"; exit 0
fi
echo "[airradiocheck] RESULT: FAILED (see $OUT/airradio_*.log)"; exit 1
