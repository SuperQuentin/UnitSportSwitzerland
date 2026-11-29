#!/usr/bin/env bash
# Replicated traffic, bandwidth and smoothness (#2062, src/Net/TrafficNetProto.cs): per case a headless server on the flat
# fixture drives N vehicles stop-and-go round circles and replicates them, and one headless client (--systems network) draws
# them and prints what it received a second and how far the picture was from the truth, per tier (touch, near, far).
# Modes: sync (a synchronizer per vehicle), batch (states at hz), tiers (states at TrafficInterest's rates), path (geometry
# paths and motions, dead reckoned). A measurement, not a pass/fail check; numbers in docs/plans/server-traffic.md 2.3, 2.5.
#   tools/trafficnetproto.sh                     the default cases
#   CASES="0,batch,10 75,tiers 75,path 600,path" tools/trafficnetproto.sh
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
