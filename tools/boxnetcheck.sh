#!/usr/bin/env bash
# The cardboard box over loopback (#3294, src/Items/CardboardBoxNetProbe): a headless server on the flat
# fixture and two clients. B must see A's box, shoes, slow walk and the "!" as A's walk passes its view.
#   tools/boxnetcheck.sh            (GODOT = the editor executable, docs/notes/general/godot-exe.md)
# SHOTS=1 runs B windowed and saves test_output/boxnet_B_*.png.
. "$(dirname "$0")/lib/twoclient.sh" boxnet
PORT=${BOXNET_PORT:-7931}
WORLD="--world fixture --time 13 --weather clear"   # daylight, for the pictures
tc_server 400 120 $OUT/boxnet_server.log --server --port $PORT $WORLD
tc_client 300 $OUT/boxnet_A.log --connect 127.0.0.1:$PORT --name BoxerA $WORLD --traffic 0 --boxnet A &
A=$!
WIN=; [ -n "${SHOTS:-}" ] && WIN=--windowed
tc_client 300 $OUT/boxnet_B.log $WIN --connect 127.0.0.1:$PORT --name WatcherB $WORLD --traffic 0 --view first --nocapture --boxnet B
wait $A
tc_stop
grep -h "\[boxnet" $OUT/boxnet_A.log $OUT/boxnet_B.log
code=0
tc_ok 2 $OUT/boxnet_A.log $OUT/boxnet_B.log || code=1
# a failure beside other checks is run again alone, which overwrites the logs: keep the failed run's
[ $code = 0 ] || for f in server A B; do cp "$OUT/boxnet_$f.log" "$OUT/boxnet_failed_$f.log"; done
echo "[boxnetcheck] RESULT: $([ $code = 0 ] && echo ok || echo FAILED)"
exit $code
