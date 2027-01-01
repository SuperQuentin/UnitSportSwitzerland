#!/usr/bin/env bash
# The tracked performance of a CD on the other peers (docs/notes/concert/tracked-performance.md), over loopback: a headless
# server on the fixture world burns one fixture CD at boot (ffmpeg on PATH) and gives it a made-up track (--motionfixture);
# A hosts a set and switches dance, lips and place; B must have the switches and the file from the server, and may not switch;
# C joins late and gets both; a link elsewhere and a file of the server's machine are refused; taken off, it is gone on B.
# Tracking (#3126), with tools/concerttrack_standin.py for the tracker (--trackscript; a python on PATH): jobs run and wait with a status on B,
# who may stop or replace neither; stop and failure keep the performance; a success stores the videos, for B and the late C.
#   tools/concertmotioncheck.sh   (GODOT = the editor executable, docs/notes/general/godot-exe.md)
. "$(dirname "$0")/lib/twoclient.sh" concertmotion
PORT=${CONCERT_PORT:-7897}
WORLD="--world fixture --at 2498751,1114890"
# two songs: one asked for while another is tracked
for f in concertmotion:440 concertmotion2:330; do
  ffmpeg -y -loglevel error -f lavfi -i "sine=f=${f#*:}:b=4:d=60" -ac 1 -ar 22050 "$PWD/$OUT/${f%:*}.wav" || { echo "ffmpeg is needed on PATH"; exit 1; }
done
rm -f $OUT/concertmotion_A.log $OUT/concertmotion_B.log $OUT/concertmotion_C.log   # the late joiner waits on a line of this run's A log
rm -rf $OUT/concertmotion_cache_A $OUT/concertmotion_cache_B $OUT/concertmotion_cache_C   # the file must come from the server
tc_server 900 120 $OUT/concertmotion_server.log --server --port $PORT --admin-password test $WORLD --cdfixture "$PWD/$OUT/concertmotion.wav" \
  --cdfixture "$PWD/$OUT/concertmotion2.wav" --motionfixture --trackscript "$PWD/tools/concerttrack_standin.py"
tc_client 840 $OUT/concertmotion_A.log --connect 127.0.0.1:$PORT --name MotionA $WORLD --concertmotionnet A --cache "$PWD/$OUT/concertmotion_cache_A" &
A=$!
tc_client 840 $OUT/concertmotion_B.log --connect 127.0.0.1:$PORT --name MotionB $WORLD --concertmotionnet B --cache "$PWD/$OUT/concertmotion_cache_B" &
B=$!
for i in $(seq 1 4000); do
  grep -q "say late" $OUT/concertmotion_A.log 2>/dev/null && break
  kill -0 $A 2>/dev/null || break
  guard_nap 0.2
done
tc_client 300 $OUT/concertmotion_C.log --connect 127.0.0.1:$PORT --name MotionC $WORLD --concertmotionnet C --cache "$PWD/$OUT/concertmotion_cache_C"
wait $A
wait $B
tc_stop
grep -h "\[concertmotionnet" $OUT/concertmotion_A.log $OUT/concertmotion_B.log $OUT/concertmotion_C.log | grep -v " say "
code=0
# a stopped tracker's folder goes with its process tree
if grep -h "could not delete" $OUT/concertmotion_server.log; then code=1; fi
tc_ok 3 $OUT/concertmotion_A.log $OUT/concertmotion_B.log $OUT/concertmotion_C.log || code=1
echo "[concertmotioncheck] RESULT: $([ $code = 0 ] && echo ok || echo FAILED)"
exit $code
