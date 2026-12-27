#!/usr/bin/env bash
# The lyric timeline of a CD over loopback (#2552): a headless dedicated server burns a made-up click track (ffmpeg on
# PATH) and scores it with a fake transcript and scorer (--lyricfake, fixture CDs only) instead of whisper and the
# embedder; queue, scoring, music gate, saving and replication are the game's. A is in before the result and asks for a
# rescore, B joins after it, the server restarts and C joins: all hold the same events and samples, no word, and the
# restart scores nothing.
#   tools/lyricnetcheck.sh   (GODOT = the editor executable, docs/notes/general/godot-exe.md)
. "$(dirname "$0")/lib/twoclient.sh" lyricnet
PORT=${LYRIC_PORT:-7897}
W=(--world fixture)
SONG="$PWD/$OUT/lyricfixture.wav"
GO="$PWD/$OUT/lyricnet.go"
ffmpeg -y -loglevel error -f lavfi -i "sine=f=440:b=4:d=52" -ac 1 -ar 22050 "$SONG" || { echo "ffmpeg is needed on PATH"; exit 1; }
rm -f "$GO" $OUT/lyricnet_{server,restart,A,B,C}.log
rm -rf $OUT/userdata_lyricnet_{A,B,C}
SERVER_ARGS=(--server --port $PORT --admin-password test "${W[@]}" --cdfixture "$SONG" --lyricfake "$GO")
# a client with a user dir of its own: whatever it holds is what the server sent it
client() {   # <role> args...
  local role=$1; shift
  ( tc_userdata $OUT/userdata_lyricnet_$role; tc_client 240 $OUT/lyricnet_$role.log --connect 127.0.0.1:$PORT --name Lyric$role "${W[@]}" --lyricnetcheck $role "$@" )
}

tc_server 420 150 $OUT/lyricnet_server.log "${SERVER_ARGS[@]}"
client A --lyricgo "$GO" &
A=$!
# B once A holds the result (or ended without one)
for _ in $(seq 1 1200); do
  grep -q "say scored" $OUT/lyricnet_A.log 2>/dev/null && break
  kill -0 $A 2>/dev/null || break
  guard_nap 0.2
done
client B
wait $A
tc_stop
tc_server 240 150 $OUT/lyricnet_restart.log "${SERVER_ARGS[@]}"
client C
tc_stop

code=0
grep -h "\[lyricnet" $OUT/lyricnet_{A,B,C}.log | grep -v " samples \| say "
grep -h "\[cd\] \(lyrics\|/cd\)" $OUT/lyricnet_server.log $OUT/lyricnet_restart.log
tc_ok 3 $OUT/lyricnet_{A,B,C}.log || code=1
# the same events and samples on all three
for what in events samples; do
  n=$(for r in A B C; do grep -m1 "\[lyricnet $r\] $what " $OUT/lyricnet_$r.log | sed "s/.*\] $what //"; done | sort | uniq -c | awk '{print $1}')
  [ "$n" = 3 ] || { echo "[lyricnetcheck] FAIL the $what differ between the peers"; code=1; }
done
grep -q "cached transcript" $OUT/lyricnet_server.log || { echo "[lyricnetcheck] FAIL the rescore did not read the cached words"; code=1; }
grep -q "fixture already burnt" $OUT/lyricnet_restart.log || { echo "[lyricnetcheck] FAIL the restart did not find the CD"; code=1; }
grep -q "\[cd\] lyrics" $OUT/lyricnet_restart.log && { echo "[lyricnetcheck] FAIL the restart queued lyrics again"; code=1; }
[ -n "$(find $OUT/userdata_lyricnet_{A,B,C} -name '*.lyr.json')" ] && { echo "[lyricnetcheck] FAIL a client holds a transcript"; code=1; }
echo "[lyricnetcheck] RESULT: $([ $code = 0 ] && echo ok || echo FAILED)"
exit $code
