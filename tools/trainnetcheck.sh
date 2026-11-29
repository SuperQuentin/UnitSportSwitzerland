#!/usr/bin/env bash
# A driven train over loopback (#71): a headless dedicated server on the flat fixture and two clients. A lays the fixture
# course beside it, tells B where, puts a FLIRT on it and drives off; B must see A's copy as that train with every car on
# the track (posed from the legs A sends), moving. Then (#2135) A parks it (an admin, so the server keeps it), B sees the
# parked train on the track, A gets back in at the cab and B sees it driven again.
#   tools/trainnetcheck.sh            (GODOT = the editor executable, docs/notes/general/godot-exe.md)
. "$(dirname "$0")/lib/twoclient.sh" trainnet
PORT=${TRAIN_PORT:-7931}
WORLD="--world fixture ${TRAINNET_EXTRA:-}"
tc_server 300 120 $OUT/trainnet_server.log --server --port $PORT $WORLD --admin-password test
tc_client 280 $OUT/trainnet_A.log --connect 127.0.0.1:$PORT --name DriverA $WORLD --trainnet A &
A=$!
B_UD="$OUT/userdata_trainnet_B"; mkdir -p "$B_UD"; find "$B_UD" -mindepth 1 -delete
( tc_userdata "$B_UD"; tc_client 280 $OUT/trainnet_B.log --connect 127.0.0.1:$PORT --name WatcherB $WORLD --view third --nocapture --trainnet B )
wait $A
tc_stop
grep -h "\[trainnet" $OUT/trainnet_A.log $OUT/trainnet_B.log
code=0
tc_ok 2 $OUT/trainnet_A.log $OUT/trainnet_B.log || code=1
echo "[trainnetcheck] RESULT: $([ $code = 0 ] && echo ok || echo FAILED)"
exit $code
