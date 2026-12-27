#!/usr/bin/env bash
# The phone's hologram over loopback (#1827): its two close bands read the terrain tiles through a connected client's tile
# source, from the server. A opens the hologram and zooms in band by band; it logs the tile requests, the time until each
# relief is built and its frame times while the tiles come, and fails over 2 s or a frame over 30 ms. B, connected too,
# logs its own frames and the round trip to the server meanwhile: neither stalls.
#   tools/hologramnetcheck.sh                 the fixture world (few tiles: the path, not the load)
#   CHUNKS=<real tiles> tools/hologramnetcheck.sh   the measurement: a cold client cache, real tiles from the server
#   WIN_A=1 ...                               A windowed (its frames include the mesh upload)
. "$(dirname "$0")/lib/twoclient.sh" hologramnet
PORT=${HOLO_PORT:-7861}
# real tiles on the server only: a client with them on its disk reads them there (NetworkChunkSource asks its local copy
# first), so the clients get an empty folder and every tile comes over the network
if [ -n "${CHUNKS:-}" ]; then WORLD=(${CH[@]+"${CH[@]}"}); CWORLD=(${NOTERRAIN[@]+"${NOTERRAIN[@]}"}); else WORLD=(--world fixture); CWORLD=(--world fixture); fi
tc_server 300 150 $OUT/hologramnet_server.log --server --port $PORT "${WORLD[@]}"
WIN=; [ -n "${WIN_A:-}" ] && WIN=--windowed
tc_client 260 $OUT/hologramnet_A.log $WIN --connect 127.0.0.1:$PORT --name HoloA "${CWORLD[@]}" --phonenet A --holonet &
A=$!
tc_client 260 $OUT/hologramnet_B.log --connect 127.0.0.1:$PORT --name HoloB "${CWORLD[@]}" --phonenet B --holonet
wait $A
tc_stop
grep -h "\[phonenet\] \(band\|while\|ok\|FAIL\)\|\[hologram\] built" $OUT/hologramnet_A.log $OUT/hologramnet_B.log
code=0
tc_ok 2 $OUT/hologramnet_A.log $OUT/hologramnet_B.log || code=1
echo "[hologramnetcheck] RESULT: $([ $code = 0 ] && echo ok || echo FAILED)"
exit $code
