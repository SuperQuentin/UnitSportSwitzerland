#!/usr/bin/env bash
# A timetabled train trip driven over loopback (#76 T3): a headless dedicated server and two clients on the real tiles with the
# train lines (a scratch transit_lines.json through --transit-dir until D:'s rebuild carries T1's lines). A puts a train at the
# nearest stop board whose piece holds 3 stops, takes the soonest trip (the server grants it) and a scripted driver drives it
# three stops (TrainServiceCheck: each stop rated, the sheet kept by the server); B, beside it, sees the record, never runs an AI
# copy of that trip while it is taken, and sees A's train standing at each of the three boards (TrainServiceNetCheck).
#   tools/trainservicenetcheck.sh     (GODOT = the editor executable, docs/notes/general/godot-exe.md)
#   TRAINSERVICE_AT=E,N (Lausanne's platforms), TRAINSERVICE_CHUNKS, TRAINSERVICE_TRANSIT (a dir holding transit_lines.json)
. "$(dirname "$0")/lib/twoclient.sh" trainservicenet
PORT=${TRAINSERVICE_PORT:-7933}
AT=${TRAINSERVICE_AT:-2537950,1152050}
CHUNKS=${TRAINSERVICE_CHUNKS:-D:/UnitSportSwitzerland/terrain_chunks}
TRANSIT=${TRAINSERVICE_TRANSIT:?a dir holding T1s transit_lines.json}
WORLD="--frame flat --chunks $CHUNKS --globe off --date 2027-07-15 --time 12 --occasion none --weather clear --traffic 0"
# the clients: what the trip needs (the tiles, the traffic with its train lines, physics, the network), nothing else
CLIENT="--systems terrain,traffic,trains,physics,network --fixed-fps 60"
tc_server 5000 120 $OUT/trainservicenet_server.log --server --port $PORT $WORLD
tc_client 4900 $OUT/trainservicenet_A.log --connect 127.0.0.1:$PORT --name DriverA $WORLD $CLIENT --transit-dir $TRANSIT --at $AT --trainservicecheck &
A=$!
B_UD="$OUT/userdata_trainservicenet_B"; mkdir -p "$B_UD"; find "$B_UD" -mindepth 1 -delete
( tc_userdata "$B_UD"; tc_client 4900 $OUT/trainservicenet_B.log --connect 127.0.0.1:$PORT --name WatcherB $WORLD $CLIENT --transit-dir $TRANSIT --at $AT --nocapture --trainservicenet B )
wait $A
tc_stop
grep -h "\[trainservice" $OUT/trainservicenet_server.log $OUT/trainservicenet_A.log $OUT/trainservicenet_B.log
code=0
tc_ok 2 $OUT/trainservicenet_A.log $OUT/trainservicenet_B.log || code=1
echo "[trainservicenetcheck] RESULT: $([ $code = 0 ] && echo ok || echo FAILED)"
exit $code
