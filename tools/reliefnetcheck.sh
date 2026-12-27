#!/usr/bin/env bash
# The relief driver card over loopback (#2394, src/Adventure/Errands/Relief*.cs + ReliefNetProbe): a headless dedicated server
# and two clients on the real tiles with the train lines (--transit-dir: T1's transit_lines.json until D:'s rebuild carries the
# trains). A takes the relief card of the nearest station master (the server holds the trip for A), B beside it gets the hold
# and runs no AI copy of the held trip, A gives the card up and the hold goes on both.
#   tools/reliefnetcheck.sh     (GODOT = the editor executable, docs/notes/general/godot-exe.md)
#   RELIEF_AT=E,N (Lausanne's platforms), RELIEF_CHUNKS, RELIEF_TRANSIT (a dir holding transit_lines.json),
#   RELIEF_POIS (a pois.bin with the stations, when the chunk dir has none: the givers stand at its stations)
. "$(dirname "$0")/lib/twoclient.sh" reliefnet
PORT=${RELIEF_PORT:-7939}
AT=${RELIEF_AT:-2537950,1152050}
CHUNKS=${RELIEF_CHUNKS:-D:/UnitSportSwitzerland/terrain_chunks}
TRANSIT=${RELIEF_TRANSIT:?a dir holding T1s transit_lines.json}
POIS=${RELIEF_POIS:+--pois $RELIEF_POIS}
WORLD="--frame flat --chunks $CHUNKS --globe off --date 2027-07-15 --time 12 --occasion none --weather clear --traffic 0 --transit-dir $TRANSIT $POIS"
# the clients: the tiles, the traffic with its train lines, the adventure's givers and cards, nothing else
CLIENT="--systems terrain,traffic,trains,physics,network,adventure,ui --fixed-fps 60"
: > "$OUT/reliefnet_A.log"; : > "$OUT/reliefnet_B.log"
tc_server 1500 120 "$OUT/reliefnet_server.log" --server --port $PORT $WORLD --systems network,adventure,sky
tc_client 1400 "$OUT/reliefnet_A.log" --connect 127.0.0.1:$PORT --name DriverA $WORLD $CLIENT --at $AT --reliefnet A &
A=$!
B_UD="$OUT/userdata_reliefnet_B"; mkdir -p "$B_UD"; find "$B_UD" -mindepth 1 -delete
( tc_userdata "$B_UD"; tc_client 1400 "$OUT/reliefnet_B.log" --connect 127.0.0.1:$PORT --name WatcherB $WORLD $CLIENT --at $AT --nocapture --reliefnet B ) &
B=$!
wait $A $B
tc_stop
grep -h "\[trainservice\]\|\[errands\].*\(relief\|takes\|drove\)\|\[reliefnet" "$OUT/reliefnet_server.log" "$OUT/reliefnet_A.log" "$OUT/reliefnet_B.log" | grep -v " ok " | head -60
if tc_ok 2 "$OUT/reliefnet_A.log" "$OUT/reliefnet_B.log" && grep -q "holds line" "$OUT/reliefnet_server.log"; then
  echo "[reliefnetcheck] RESULT: ok"; exit 0
fi
echo "[reliefnetcheck] RESULT: FAILED (see $OUT/reliefnet_*.log)"; exit 1
