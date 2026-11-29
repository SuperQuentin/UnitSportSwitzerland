#!/usr/bin/env bash
# Replicated traffic, bandwidth and smoothness (#2062 phase 1, src/Net/TrafficNetProto.cs): per case a headless server on the
# flat fixture moves N vehicles round circles and replicates them, and one headless client (--systems network) interpolates
# them and prints what it received a second and how far the picture was from the truth. A measurement, not a pass/fail check.
#   tools/trafficnetproto.sh                     the default cases
#   CASES="0,sync 50,batch,10" tools/trafficnetproto.sh
# (GODOT = the editor executable, docs/notes/general/godot-exe.md)
. "$(dirname "$0")/lib/twoclient.sh" trafficnetproto
PORT=${TRAFFICNETPROTO_PORT:-7863}
CASES=${CASES:-"0,sync,10 50,sync,10 50,batch,10 150,sync,10 150,batch,10 50,sync,20 50,batch,20"}
SECS=${SECS:-20}
for c in $CASES; do
  tag=${c//,/_}
  tc_server 200 120 "$OUT/trafficnetproto_server_$tag.log" --server --port $PORT --world fixture --chunks fixture:flat --trafficnetproto "$c"
  tc_client 180 "$OUT/trafficnetproto_client_$tag.log" --connect 127.0.0.1:$PORT --name A --systems network --trafficnetproto "$c" --seconds $SECS
  tc_stop
  grep -ah "\[trafficnetproto server\] server cost" "$OUT/trafficnetproto_server_$tag.log" | tail -1
  grep -ah "\[trafficnetproto client\] RESULT" "$OUT/trafficnetproto_client_$tag.log" || echo "[trafficnetproto] $c: no RESULT (see $OUT/trafficnetproto_client_$tag.log)"
done
