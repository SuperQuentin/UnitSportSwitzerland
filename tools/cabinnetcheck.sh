#!/usr/bin/env bash
# Two players in one gondola cabin (#2341, src/World/Ropeways/CabinNetProbe): a dedicated server and two clients at the fun
# course's gondola. Both walk into the same moving cabin with no key, ride up, walk out, and ride another one down; each must
# stay aboard and see the other stand at its place in the cabin all the way, and the lift's own people ride along where no player stands. No terrain data needed.
# With a lift's name, on that one of the "Ski area" (FixtureLifts.Main): the cable cars wait at the platform instead of going round.
#   GODOT=<exe> [PORT=] tools/cabinnetcheck.sh ["Cable car" | "Small cable car, one cabin" | ...]
. "$(dirname "$0")/lib/twoclient.sh" cabinnet
PORT=${PORT:-7938}
LIFT=${1:-} COURSE=fun LIMIT=440
[ -n "$LIFT" ] && COURSE=lifts LIMIT=700   # a cable car comes by every 2 to 4 min
WORLD=(--world fixture --chunks fixture:$COURSE --systems lifts,physics,network --traffic 0 --liftpeople --date 2027-07-15 --time 11)
[ -n "$LIFT" ] && WORLD+=(--cabinlift "$LIFT")
tc_server $((LIMIT + 60)) 120 "$OUT/cabinnet_server.log" --server --port $PORT --admin-password cabinnet "${WORLD[@]}"
tc_client $LIMIT "$OUT/cabinnet_A.log" "${WORLD[@]}" --connect 127.0.0.1:$PORT --name CabinA --cabinnet A & A=$!
mkdir -p "$OUT/userdata_cabinnet_B"
( tc_userdata "$OUT/userdata_cabinnet_B"; tc_client $LIMIT "$OUT/cabinnet_B.log" "${WORLD[@]}" --connect 127.0.0.1:$PORT --name CabinB --cabinnet B ) & B=$!
wait $A $B
tc_stop
grep -h "\[cabinnet" "$OUT/cabinnet_A.log" "$OUT/cabinnet_B.log"
if tc_ok 2 "$OUT/cabinnet_A.log" "$OUT/cabinnet_B.log"; then echo "[cabinnetcheck] RESULT: ok"; exit 0; fi
echo "[cabinnetcheck] RESULT: FAILED (see $OUT/cabinnet_*.log)"; exit 1
