#!/usr/bin/env bash
# A bot goes into a building on a dedicated server and comes back out, seen from two clients (src/Bots/BotIndoorProbe,
# #1330): the server (--generated-world) runs one bot with --botsindoors beside a generated village, so its every goal is
# a visit. The server builds the interior's collision in the bot's region; each client sees the bot's space become the
# building's, its body indoors and standing, walking inside, then the street again.
#   GODOT=<exe> tools/botindoorcheck.sh
#   EARTH=1 LEAVES=<dir> CHUNKS=<dir> AT=<E,N or LAT,LON> tools/botindoorcheck.sh   on built leaves (London: tools/botlondoncheck.sh)
# SHOTS=<dir>: client A in a window, behind the bot, saves its last frames before it steps through the door as PNG
# (bot_in_NN.png); everyone on a summer noon without occasions, as shots are taken.
. "$(dirname "$0")/lib/twoclient.sh" botindoor
WORLD=(--generated-world)
CWORLD=()
if [ -n "${EARTH:-}" ]; then
  # on built leaves (#2239: London, Ontario's shops, tools/botlondoncheck.sh): the doors on the leaves' stand-in tiles
  [ -n "${LEAVES:-}" ] && [ -n "${CHUNKS:-}" ] && [ -n "${AT:-}" ] || { echo "[botindoorcheck] RESULT: FAILED (EARTH=1 needs LEAVES, CHUNKS and AT)"; exit 1; }
  WORLD=(--frame earth --leaves "$LEAVES" --chunks "$CHUNKS")
  CWORLD=("${WORLD[@]}")
fi
AT=${AT:-2586561,1115543}   # a generated village with houses, a church and a building site (interiorcheck's)
# B stands beside A: 12 m east in LV95, or 0.0001 deg north (11 m) for a lat,lon AT (#2239)
AT_B=$(awk -v a="$AT" 'BEGIN { split(a, p, ","); if (index(a, ".")) printf "%.6f,%s", p[1] + 0.0001, p[2]; else printf "%d,%s", p[1] + 12, p[2] }')
PORT=7838
SHOT_TIME=()
[ -n "${SHOTS:-}" ] && SHOT_TIME=(--date 2027-07-15 --time 12 --occasion off)
tc_server 600 120 "$OUT/botindoor_server.log" --server "${WORLD[@]}" --port $PORT --no-query --admin-password botindoor \
    --bots 1 --botsat "$AT" --botsindoors --botlog ${SHOT_TIME[@]+"${SHOT_TIME[@]}"}
client() {
  local win=() shot=()
  if [ -n "${SHOTS:-}" ] && [ "$1" = A ]; then win=(--windowed); shot=(--botindoorshot "$SHOTS"); fi
  tc_client 540 "$OUT/botindoor_$1.log" ${win[@]+"${win[@]}"} --connect 127.0.0.1:$PORT --name "Bi$1" \
    --cache "$OUT/botindoor_cache_$1" ${CWORLD[@]+"${CWORLD[@]}"} --at "$2" --view first --botindoorcheck "$1" \
    ${shot[@]+"${shot[@]}"} ${SHOT_TIME[@]+"${SHOT_TIME[@]}"} ${CLIENT_ARGS:-}
}
client A "$AT" & A=$!
client B "$AT_B"
wait $A
tc_stop
grep -ha "\[botindoor [AB]\]" "$OUT/botindoor_A.log" "$OUT/botindoor_B.log"
grep -h "\[interior\] bots:\|visit\|shop or venue" "$OUT/botindoor_server.log" | head -20
if tc_ok 2 "$OUT"/botindoor_A.log "$OUT"/botindoor_B.log; then
    echo "[botindoorcheck] RESULT: ok"; exit 0
fi
echo "[botindoorcheck] RESULT: FAILED (see $OUT/botindoor_*.log)"; exit 1
