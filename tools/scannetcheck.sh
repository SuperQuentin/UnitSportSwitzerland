#!/usr/bin/env bash
# The terrain scan over loopback (#3292, src/Items/TerrainScanNetProbe): a dedicated server on the scan fixture and two
# clients. A scans with the smart binoculars; B, the remote peer, gets the pulse and builds its marks from its own terrain.
# The server builds nothing.
#   GODOT=<exe> [PORT=] tools/scannetcheck.sh
. "$(dirname "$0")/lib/twoclient.sh" scannet
PORT=${PORT:-7967}
WORLD="--world fixture --chunks fixture:scan"
CLIENT="--systems network,physics,ui,adventure"
: > "$OUT/scannet_A.log"; : > "$OUT/scannet_B.log"
tc_server 600 120 "$OUT/scannet_server.log" --server --port $PORT $WORLD --systems network,adventure
A_UD="$OUT/userdata_scannet_A"; rm -rf "$A_UD"; mkdir -p "$A_UD"
( tc_userdata "$A_UD"; tc_client 420 "$OUT/scannet_A.log" --connect 127.0.0.1:$PORT --name ScanA $WORLD $CLIENT --scannet A ) &
A=$!
B_UD="$OUT/userdata_scannet_B"; rm -rf "$B_UD"; mkdir -p "$B_UD"
( tc_userdata "$B_UD"; tc_client 420 "$OUT/scannet_B.log" --connect 127.0.0.1:$PORT --name ScanB $WORLD $CLIENT --scannet B ) &
B=$!
wait $A $B
tc_stop
grep -h "\[scannet\|\[scan\]" "$OUT/scannet_server.log" "$OUT/scannet_A.log" "$OUT/scannet_B.log"
if tc_ok 2 "$OUT/scannet_A.log" "$OUT/scannet_B.log" && ! grep -q "\[scan\]" "$OUT/scannet_server.log"; then
  echo "[scannetcheck] RESULT: ok"; exit 0
fi
echo "[scannetcheck] RESULT: FAILED (see $OUT/scannet_*.log)"; exit 1
