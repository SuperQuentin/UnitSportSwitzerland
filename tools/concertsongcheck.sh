#!/usr/bin/env bash
# The setlist the server holds (#2127, #2126) over loopback: a headless dedicated server on the fixture world burns four
# fixture CDs at boot (ffmpeg on PATH); A logs in, hosts a set at Stade de Genève and moves its songs through the chat
# (play, next x6, prev, seek, down, up, remove, add, shuffle, PA level, stop, play); after each change B must hold the
# same set (CDs, order, cue, PA level) and find the same song at the same second. C joins late, once A asks for it,
# and must get the set as it is, then follow one more change. Peers with a rig check their PA against their desk.
#   tools/concertsongcheck.sh   (GODOT = the editor executable, docs/notes/general/godot-exe.md)
. "$(dirname "$0")/lib/twoclient.sh" concertsong
PORT=${CONCERT_PORT:-7896}
WORLD="--world fixture --at 2498751,1114890"
FIX=()
for f in 440:40 550:45 660:50 770:55; do
  hz=${f%%:*}; d=${f##*:}
  # tones with a beep every second (60 bpm click tracks the analyser locks to), each its own length
  ffmpeg -y -loglevel error -f lavfi -i "sine=f=$hz:b=4:d=$d" -ac 1 -ar 22050 "$PWD/$OUT/concertsong_$hz.wav" || { echo "ffmpeg is needed on PATH"; exit 1; }
  FIX+=(--cdfixture "$PWD/$OUT/concertsong_$hz.wav")
done
ffmpeg -y -loglevel error -f lavfi -i "sine=f=880:b=4:d=45" -ac 1 -ar 22050 "$PWD/$OUT/concertsong_new.wav"   # the song A uploads (#3000)
rm -f $OUT/concertsong_A.log $OUT/concertsong_B.log $OUT/concertsong_C.log   # the late joiner waits on a line of this run's A log
tc_server 360 120 $OUT/concertsong_server.log --server --port $PORT --admin-password test $WORLD "${FIX[@]}"
tc_client 300 $OUT/concertsong_A.log --connect 127.0.0.1:$PORT --name SetA $WORLD --concertsongs A --newsong "$PWD/$OUT/concertsong_new.wav" --cache "$PWD/$OUT/concertsong_cache_A" &
A=$!
tc_client 300 $OUT/concertsong_B.log --connect 127.0.0.1:$PORT --name SetB $WORLD --concertsongs B --cache "$PWD/$OUT/concertsong_cache_B" &
B=$!
# C, the late joiner: once A has moved the set and asks for it
for _ in $(seq 1 600); do grep -q "say late" $OUT/concertsong_A.log 2>/dev/null && break; sleep 0.5; done
tc_client 200 $OUT/concertsong_C.log --connect 127.0.0.1:$PORT --name LateC $WORLD --concertsongs C --cache "$PWD/$OUT/concertsong_cache_C"
wait $A
wait $B
tc_stop
grep -h "\[concertsong" $OUT/concertsong_A.log $OUT/concertsong_B.log $OUT/concertsong_C.log | grep -v " say "
code=0
tc_ok 3 $OUT/concertsong_A.log $OUT/concertsong_B.log $OUT/concertsong_C.log || code=1
echo "[concertsongcheck] RESULT: $([ $code = 0 ] && echo ok || echo FAILED)"
exit $code
