#!/usr/bin/env bash
# The server's traffic as two clients draw it (#2062 P3, src/World/TrafficNet.cs, TrafficView.cs, TrafficNetCheck.cs): a
# server with --servertraffic on the junction fixture, clients A and B on it. The server logs where its cars truly are, each
# client where it draws them; tools/trafficnetcheck.py pairs them: drawn within 0.5 m of the truth (95 %), A's and B's copies
# of the same car within 0.5 m of each other. Also the bytes a second each client received.
#   tools/trafficnetcheck.sh
# (GODOT = the editor executable, docs/notes/general/godot-exe.md)
. "$(dirname "$0")/lib/twoclient.sh" trafficnet
PORT=${PORT:-7874}
WORLD=(--world fixture --chunks fixture:junction --date 2027-07-15)
tc_server 300 120 "$OUT/trafficnet_server.log" --server --port $PORT "${WORLD[@]}" --servertraffic --trafficnetcheck server
tc_client 240 "$OUT/trafficnet_A.log" --connect 127.0.0.1:$PORT --name A "${WORLD[@]}" --trafficnetcheck a &
A=$!
sleep 6
tc_client 240 "$OUT/trafficnet_B.log" --connect 127.0.0.1:$PORT --name B "${WORLD[@]}" --trafficnetcheck b
wait $A
tc_stop
grep -ah "\[servertraffic\]" "$OUT/trafficnet_server.log" | tail -3
grep -ah "\[trafficnetcheck [ab]\] \(RESULT\|bytes\)" "$OUT/trafficnet_A.log" "$OUT/trafficnet_B.log"
if tc_ok 2 "$OUT/trafficnet_A.log" "$OUT/trafficnet_B.log" \
   && python tools/trafficnetcheck.py "$OUT/trafficnet_server.log" "$OUT/trafficnet_A.log" "$OUT/trafficnet_B.log"; then
  echo "[trafficnetcheck] RESULT: ok"; exit 0
fi
echo "[trafficnetcheck] RESULT: FAILED (see $OUT/trafficnet_*.log)"; exit 1
