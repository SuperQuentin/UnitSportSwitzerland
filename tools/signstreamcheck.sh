#!/usr/bin/env bash
# Street signs on a client that streams its tiles (#2525, docs/notes/terrain/street-signs.md): a dedicated server on the
# built tiles (flat frame), and one client with no tiles on its disk and an empty cache, at a Lausanne corner whose plate
# reads "Avenue de Cour". The client must stream the tiles' address files (addr_E_N.adr in its cache), plan name plates
# from them ([signs] lines in its log) and write its shot of the plate (for the eye: test_output/signstream/).
#   GODOT=<exe> [CHUNKS=<dir>] [AT=E,N] [YAW=deg] [PORT=] tools/signstreamcheck.sh      logs: test_output/signstream_*.log
. "$(dirname "$0")/lib/twoclient.sh" signstream
CHUNKS=${CHUNKS:-D:/UnitSportSwitzerland/terrain_chunks}
AT=${AT:-2537025,1151890}   # Lausanne, Avenue de Cour (the shot 4 m on toward the plate: 0.76,-3.93 at the default yaw)
YAW=${YAW:--11}
PORT=${PORT:-7914}
if ! ls "$CHUNKS"/addr_*.adr > /dev/null 2>&1; then
  echo "[signstreamcheck] no address files in $CHUNKS (TerrainPreprocessor --addresses): skipped"; echo "[signstreamcheck] RESULT: ok (skipped)"; exit 0
fi
EMPTY="$OUT/signstream_no_tiles"; CACHE="$OUT/signstream_cache"; SHOTS="$OUT/signstream"
rm -rf "$EMPTY" "$CACHE" "$SHOTS"; mkdir -p "$EMPTY" "$CACHE" "$SHOTS"
printf '0.76,g1.7,-3.93,10,%s,40,%s/plate.png\nquit\n' "$YAW" "$SHOTS" > "$SHOTS/queue.txt"
tc_server 600 180 "$OUT/signstream_server.log" --server --port $PORT --no-query --frame flat --chunks "$CHUNKS" --at "$AT" || exit 1
tc_client 600 "$OUT/signstream_client.log" --windowed --connect 127.0.0.1:$PORT --name Streamer --frame flat --globe off \
  --chunks "$EMPTY" --cache "$CACHE" --at "$AT" --origin "$AT" --nohud --nocapture --style cartoon --date 2027-07-15 --time 11 \
  --occasion none --weather clear --rings 2 --walkers 0 --traffic 0 --shot-queue "$SHOTS/queue.txt"
tc_stop
fail=
addr=$(ls "$CACHE" | grep -c '^addr_.*\.adr$')
plates=$(grep -hoE '\[signs\] [0-9_]+: [0-9]+ name plates' "$OUT/signstream_client.log" | awk '{s += $3} END {print s + 0}')
echo "[signstreamcheck] client: $addr address files streamed, $plates name plates planned"
[ "$addr" -gt 0 ] || fail="${fail:+$fail; }no address file streamed"
[ "$plates" -gt 0 ] || fail="${fail:+$fail; }no name plate planned"
grep -q "\[shot\] wrote" "$OUT/signstream_client.log" || fail="${fail:+$fail; }no shot written"
if [ -z "$fail" ]; then echo "[signstreamcheck] RESULT: ok"; exit 0; fi
echo "[signstreamcheck] RESULT: FAILED ($fail; see $OUT/signstream_*.log)"; exit 1
