#!/usr/bin/env bash
# Boarding the server's timetabled buses (#2105 B1b, src/World/TrafficTransit.cs, TrafficDeckHost.cs, BoardCheck.cs): a server
# with --servertraffic on the junction fixture and its bus line; A waits at the line's second stop, steps aboard the bus standing
# there with its doors open, sits (the seat asked of the transit service), rides to the next stop and gets off; B, beside the stop,
# checks A is drawn seated on its own copy of the bus while it drives (within 5 cm of the seat throughout, #2235). Fails if a registered bus
# ever moved with its doors open. The flat fixture; no terrain data.
# stops (#2105 B2, --boardstops): the bus passes the next stop (nobody waits there, nobody asked: its doors never open), A asks for
# the one after (G / pad X seated), stands in the middle doorway past the departure time (the doors held), then steps off; B sees
# the stop lamp lit and A on the pavement beside the bus.
#   tools/boardnetcheck.sh [stops]
# (GODOT = the editor executable, docs/notes/general/godot-exe.md; BOARDNET_EXTRA="--globe off" in a worktree without the globe files)
. "$(dirname "$0")/lib/twoclient.sh" boardnet
PORT=${PORT:-7876}
MODE=()
[ "${1:-}" = stops ] && MODE=(--boardstops)
WORLD=(--world fixture --chunks fixture:junction --date 2027-07-15 --time 12 --busline fixture --systems network,physics,traffic ${BOARDNET_EXTRA:-})
tc_server 1000 120 "$OUT/boardnet_server.log" --server --port $PORT "${WORLD[@]}" --servertraffic --boardcheck server \
  || { echo "[boardnetcheck] RESULT: FAILED (the server did not start, see $OUT/boardnet_server.log)"; tc_stop; exit 1; }
tc_client 960 "$OUT/boardnet_A.log" --connect 127.0.0.1:$PORT --name A "${WORLD[@]}" --boardcheck a "${MODE[@]}" &
A=$!
sleep 6
tc_client 960 "$OUT/boardnet_B.log" --connect 127.0.0.1:$PORT --name B "${WORLD[@]}" --boardcheck b "${MODE[@]}"
wait $A
tc_stop
grep -ah "\[boardcheck server\]\|\[transit\]" "$OUT/boardnet_server.log" | tail -10
grep -ah "\[boardcheck [ab]\] \(RESULT\|stage\|stepping\|at stop\|A \|passed\|asked\|the doors\|at the asked\|saw the\)" "$OUT/boardnet_A.log" "$OUT/boardnet_B.log" | tail -16
# the bus's next-stops display (#2105 B3): A's and B's copies show the same stops at the stop (minutes may differ by one)
DA=$(grep -ah "\[boardcheck a\] display " "$OUT/boardnet_A.log" | head -1)
SHAPE() { echo "$1" | sed -e 's/^\[boardcheck [ab]\] //' -e "s/[0-9-]*'//g"; }
echo "[boardnetcheck] A: ${DA:-no display line}"
B_LINE=$(grep -ah "\[boardcheck b\] display " "$OUT/boardnet_B.log" | head -1)
echo "[boardnetcheck] B: ${B_LINE:-no display line}"
DISPLAY_OK=0
[ -n "$DA" ] && [ -n "$B_LINE" ] && [ "$(SHAPE "$DA")" = "$(SHAPE "$B_LINE")" ] && DISPLAY_OK=1
[ $DISPLAY_OK = 1 ] || echo "[boardnetcheck] the two displays differ (or one is missing)"
if [ $DISPLAY_OK = 1 ] && tc_ok 2 "$OUT/boardnet_A.log" "$OUT/boardnet_B.log" && ! grep -aq "MOVED WITH ITS DOORS OPEN" "$OUT/boardnet_server.log"; then
  echo "[boardnetcheck] RESULT: ok"; exit 0
fi
echo "[boardnetcheck] RESULT: FAILED (see $OUT/boardnet_*.log)"; exit 1
