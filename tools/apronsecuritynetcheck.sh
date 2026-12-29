#!/usr/bin/env bash
# Driving on an apron without right (#3264, src/Airports/Ramp/World/ApronSecurity, ApronSecurityProbe): a server and two headless clients at the test airport. A drives
# on a taxiway, is told off by the security car, goes behind it and leaves; comes back, is known, does not follow and is left alone; then takes a follow-me car, which
# nobody minds until it is on a runway. B has the car where A has it and is not told off. No terrain data needed. PICTURES=1: A has a window and
# takes pictures into test_output/apronsecurity_*.png. Output in test_output/apronsecurity_*.log.
#   GODOT=<exe> [PORT=] tools/apronsecuritynetcheck.sh
. "$(dirname "$0")/lib/twoclient.sh" apronsecurity
PORT=${PORT:-7997}
WORLD=(--world fixture --chunks fixture:airport --systems airports,network,physics,sky,ui --traffic 0 --airtraffic 1 --date 2027-07-15 --time "${TIME:-13.5}" --occasion off --style cartoon)
# (its wait for memory before it starts counts too; a server that ends is noticed at once)
tc_server 1500 3600 "$OUT/apronsecurity_server.log" --server --port $PORT "${WORLD[@]}" --admin-password test || { echo "[apronsecuritynetcheck] RESULT: FAILED (the server did not start)"; exit 1; }
client() { local w=(); [ "$1" = A ] && [ -n "${PICTURES:-}" ] && w=(--windowed)
  tc_client 1200 "$OUT/apronsecurity_$1.log" ${w[@]+"${w[@]}"} --connect 127.0.0.1:$PORT --name "Apron$1" "${WORLD[@]}" --apronsecurity "$1"; }
client A & A=$!
client B & B=$!
wait $A $B
tc_stop
grep -h "\[apronsec" "$OUT"/apronsecurity_{A,B}.log | grep -v "say hello"
grep -ah "\[security\]" "$OUT/apronsecurity_server.log"
if tc_ok 2 "$OUT"/apronsecurity_{A,B}.log; then echo "[apronsecuritynetcheck] RESULT: ok"; exit 0; fi
echo "[apronsecuritynetcheck] RESULT: FAILED (see $OUT/apronsecurity_*.log)"; exit 1
