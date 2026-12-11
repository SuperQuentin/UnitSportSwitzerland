#!/usr/bin/env bash
# The song a radio shows is the song it plays (#2126), over loopback: a dedicated server burns three
# short fixture CDs (ffmpeg on PATH); a windowed op throws a radio and works its panel (a row, next
# three times fast, previous, Repeat, Play the list, Shuffle and Play once over CDs that run out by
# themselves), picks it up and does it all again in the hand, comparing every frame what the panel
# shows with what its speaker plays; a windowed watcher does the same for the op's radio as a remote
# peer. The op has a user dir of its own with a song of its own burning as it joins (an exported
# game's default CDs at start), which must not change the server's list.
#   tools/radiosongcheck.sh      (about 4 min; read the RESULT lines)
. "$(dirname "$0")/lib/twoclient.sh" radiosong
W=(--world fixture)
PORT=7823
A="$PWD/$OUT/radiosongA.wav"; B="$PWD/$OUT/radiosongB.wav"; C="$PWD/$OUT/radiosongC.wav"; X="$PWD/$OUT/radiosongX.wav"
# click tracks of different lengths, so a speaker's file tells which CD it is
ffmpeg -y -loglevel error -f lavfi -i "sine=f=440:b=4:d=6" -ac 1 -ar 22050 "$A" || { echo "ffmpeg is needed on PATH"; exit 1; }
ffmpeg -y -loglevel error -f lavfi -i "sine=f=550:b=4:d=7.5" -ac 1 -ar 22050 "$B"
ffmpeg -y -loglevel error -f lavfi -i "sine=f=660:b=4:d=9" -ac 1 -ar 22050 "$C"
ffmpeg -y -loglevel error -f lavfi -i "sine=f=330:b=4:d=11" -ac 1 -ar 22050 "$X"
# the op's own user dir: the chess type beat burnt offline first, so its own fixture is the burn in flight at the join
OP_UD=$OUT/userdata_radiosong_op
rm -rf "$OP_UD"; mkdir -p "$OP_UD"
( tc_userdata "$OP_UD"; tc_godot 150 $OUT/radiosong_seed.log --headless --path . -- ${W[@]} --radiosongcheck seed )
grep -q "RESULT: ok" $OUT/radiosong_seed.log || { echo "[radiosong] RESULT: FAILED (the op's user dir was not seeded)"; grep "\[radiosong\]\|\[cd\]" $OUT/radiosong_seed.log; exit 1; }
tc_server 400 150 $OUT/radiosong_server.log --server --port $PORT ${W[@]} --cdfixture "$A" --cdfixture "$B" --cdfixture "$C"
sleep 2
tc_client 380 $OUT/radiosong_watch.log --windowed --connect 127.0.0.1:$PORT ${W[@]} --name Watcher --radiosongcheck watch --traffic 0 --cache "$PWD/$OUT/radiosong_cache_watch" &
WATCH=$!
sleep 2
( tc_userdata "$OP_UD"; tc_client 370 $OUT/radiosong_op.log --windowed --connect 127.0.0.1:$PORT ${W[@]} --name Op --radiosongcheck op --cdfixture "$X" --traffic 0 --cache "$PWD/$OUT/radiosong_cache_op" )
code=$?
wait $WATCH
grep -q "RESULT: ok" $OUT/radiosong_watch.log || code=1
grep -q "RESULT: ok" $OUT/radiosong_op.log || code=1
grep -h "\[radiosong\]\|\[cd\]\|\[radio\]" $OUT/radiosong_server.log $OUT/radiosong_op.log $OUT/radiosong_watch.log | grep -v "speaker .* loaded"
tc_stop
exit $code
