#!/usr/bin/env bash
# The boarding contract over the network (#2105 B1, src/World/TransitService.cs, TransitCheck.cs): a server-run walkable
# city bus on a two-stop test line, driven by a pilot that waits for the service's MayLeave. A steps aboard at stop 0,
# sits (the seat asked of the service, sat on the deck), rides to stop 1 and steps off; B checks A is drawn seated on its
# own copy of the bus while it drives. The flat fixture; no terrain data.
#   tools/transitnetcheck.sh
# (GODOT = the editor executable, docs/notes/general/godot-exe.md; TRANSITNET_EXTRA="--globe off" in a worktree without the globe files)
. "$(dirname "$0")/lib/twoclient.sh" transitnet
PORT=${PORT:-7873}
WORLD=(--world fixture --chunks fixture:flat ${TRANSITNET_EXTRA:-})
tc_server 300 120 "$OUT/transitnet_server.log" --server --port $PORT "${WORLD[@]}" --transitcheck server
tc_client 280 "$OUT/transitnet_A.log" --connect 127.0.0.1:$PORT --name A "${WORLD[@]}" --transitcheck a &
A=$!
sleep 8
tc_client 280 "$OUT/transitnet_B.log" --connect 127.0.0.1:$PORT --name B "${WORLD[@]}" --transitcheck b
wait $A
tc_stop
grep -ah "\[transitcheck\|\[transit\]" "$OUT/transitnet_server.log" | tail -8
grep -ah "\[transitcheck [ab]\] \(RESULT\|A off\|stage\)" "$OUT/transitnet_A.log" "$OUT/transitnet_B.log" | tail -14
if tc_ok 2 "$OUT/transitnet_A.log" "$OUT/transitnet_B.log" && ! grep -aq "MOVED WITH ITS DOORS OPEN" "$OUT/transitnet_server.log"; then
  echo "[transitnetcheck] RESULT: ok"; exit 0
fi
echo "[transitnetcheck] RESULT: FAILED (see $OUT/transitnet_*.log)"; exit 1
