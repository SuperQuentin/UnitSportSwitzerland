#!/usr/bin/env bash
# Two real peers at a concert stage (#2501): a headless dedicated server on the fixture world at Stade de Genève, and clients that each
# run the stage (--concert 5) on the same made-up sung song. A stands on the deck with a held item and holds Sing: B (in the audience) must see
# the singer's microphone at the mouth, the lips move, the item hidden, and its own rig pick A as the guest (attention, follow spot, the lead
# turned to A), agreeing with A's rig within tolerances; a special move puts the microphone away and brings it back; A stops and both let go.
# Then A dances a duet (#2888): B must see A draw the lead's move and phase, the lead beside A and the two looking at each other.
# Then A sings again and C joins while it does and must find all the same. Only replicated state crosses (DanceId, positions, chat).
#   tools/singnetcheck.sh   (GODOT = the editor executable, docs/notes/general/godot-exe.md)
. "$(dirname "$0")/lib/twoclient.sh" singnet
PORT=${SING_PORT:-7897}
WORLD="--world fixture --at 2498751,1114890"
STAGE="--concert 5 --time 22"
rm -f $OUT/singnet_A.log $OUT/singnet_B.log $OUT/singnet_C.log   # the late joiner waits on a line of this run's A log
tc_server 300 120 $OUT/singnet_server.log --server --port $PORT $WORLD
tc_client 420 $OUT/singnet_A.log --connect 127.0.0.1:$PORT --name SingA $WORLD $STAGE --singnet A &
A=$!
( mkdir -p "$PWD/$OUT/userdata_singnet_B"; tc_userdata "$PWD/$OUT/userdata_singnet_B"; tc_client 420 $OUT/singnet_B.log --connect 127.0.0.1:$PORT --name WatchB $WORLD $STAGE --singnet B ) &
B=$!
# C, the late joiner: once A is singing and asks for it
for _ in $(seq 1 900); do grep -q "say late" $OUT/singnet_A.log 2>/dev/null && break; sleep 0.5; done
( mkdir -p "$PWD/$OUT/userdata_singnet_C"; tc_userdata "$PWD/$OUT/userdata_singnet_C"; tc_client 300 $OUT/singnet_C.log --connect 127.0.0.1:$PORT --name LateC $WORLD $STAGE --singnet C )
wait $A
wait $B
tc_stop
grep -h "\[singnet" $OUT/singnet_A.log $OUT/singnet_B.log $OUT/singnet_C.log | grep -v " say "
code=0
tc_ok 3 $OUT/singnet_A.log $OUT/singnet_B.log $OUT/singnet_C.log || code=1
echo "[singnetcheck] RESULT: $([ $code = 0 ] && echo ok || echo FAILED)"
exit $code
