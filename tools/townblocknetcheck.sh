#!/usr/bin/env bash
# Blocks of houses on a client that streams its tiles (#2712, docs/notes/terrain/town-blocks.md): a dedicated server on the
# built tiles (flat frame) and one client with no tiles and an empty cache at Coppet's Grand-Rue, where one annex record holds
# twelve houses' doors (#2672). Each peer logs, per tile it loads, how many records TownBlocks read and how many entrances
# it had ("[townblocks] E_N: R read, A entrances"). Every tile both loaded must agree, and Coppet's tile must have a read.
#   GODOT=<exe> [CHUNKS=<dir>] [AT=E,N] [PORT=] tools/townblocknetcheck.sh      logs: test_output/townblocknet_*.log
. "$(dirname "$0")/lib/twoclient.sh" townblocknet
CHUNKS=${CHUNKS:-D:/UnitSportSwitzerland/terrain_chunks}
AT=${AT:-2504080,1130191}   # Coppet, Grand-Rue
PORT=${PORT:-7916}
if ! ls "$CHUNKS"/addr_*.adr > /dev/null 2>&1; then
  echo "[townblocknetcheck] no address files in $CHUNKS (TerrainPreprocessor --addresses): skipped"; echo "[townblocknetcheck] RESULT: ok (skipped)"; exit 0
fi
EMPTY="$OUT/townblocknet_no_tiles"; CACHE="$OUT/townblocknet_cache"; SHOTS="$OUT/townblocknet"
rm -rf "$EMPTY" "$CACHE" "$SHOTS"; mkdir -p "$EMPTY" "$CACHE" "$SHOTS"
: > "$SHOTS/queue.txt"   # the shot is appended once Coppet's tile has loaded: a queue taken at once shot an empty world
tc_server 600 180 "$OUT/townblocknet_server.log" --server --port $PORT --no-query --frame flat --chunks "$CHUNKS" --at "$AT" || exit 1
tc_client 600 "$OUT/townblocknet_client.log" --windowed --connect 127.0.0.1:$PORT --name Streamer --frame flat --globe off \
  --chunks "$EMPTY" --cache "$CACHE" --at "$AT" --origin "$AT" --nohud --nocapture --style cartoon --date 2027-07-15 --time 11 \
  --occasion none --weather clear --rings 2 --walkers 0 --traffic 0 --shot-queue "$SHOTS/queue.txt" &
CLIENT=$!
# wait for the client's Coppet tile (its [townblocks] line) or the client's end, 0.2 s polls, at most 300 s
for _ in $(seq 1500); do
  grep -q "\[townblocks\] 2504_1130:" "$OUT/townblocknet_client.log" 2>/dev/null && break
  kill -0 $CLIENT 2>/dev/null || break
  sleep 0.2
done
printf '0,g1.7,0,-3,-80,30,%s/wall.png\nquit\n' "$SHOTS" >> "$SHOTS/queue.txt"
wait $CLIENT
tc_stop
fail=
lines() { grep -hoE '\[townblocks\] [0-9]+_[0-9]+: [0-9]+ read, -?[0-9]+ entrances' "$1" | sort -u; }
lines "$OUT/townblocknet_server.log" > "$SHOTS/server.txt"; lines "$OUT/townblocknet_client.log" > "$SHOTS/client.txt"
tiles() { awk '{print $2}' "$1" | sort -u; }
both=$(comm -12 <(tiles "$SHOTS/server.txt") <(tiles "$SHOTS/client.txt"))
n=0; bad=0
for t in $both; do
  n=$((n + 1))
  s=$(grep -F "] $t " "$SHOTS/server.txt"); c=$(grep -F "] $t " "$SHOTS/client.txt")
  [ "$s" = "$c" ] || { bad=$((bad + 1)); echo "[townblocknetcheck] differs: server '$s', client '$c'"; }
done
coppet=$(grep -F "] 2504_1130:" "$SHOTS/client.txt" | head -1)
echo "[townblocknetcheck] $n tiles on both peers, $bad differ; client at Coppet: ${coppet:-none}; $(ls "$CACHE" | grep -c '^addr_') address files streamed"
[ "$n" -gt 0 ] || fail="${fail:+$fail; }no tile logged on both peers"
[ "$bad" = 0 ] || fail="${fail:+$fail; }$bad tiles differ"
echo "$coppet" | grep -qE ': [1-9][0-9]* read' || fail="${fail:+$fail; }the client read no block at Coppet"
grep -q "\[shot\] wrote" "$OUT/townblocknet_client.log" || fail="${fail:+$fail; }no shot written"
if [ -z "$fail" ]; then echo "[townblocknetcheck] RESULT: ok"; exit 0; fi
echo "[townblocknetcheck] RESULT: FAIL ($fail)"; exit 1
