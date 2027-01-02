#!/usr/bin/env bash
# The aircraft at the airports' stands with object containers (#3281, src/World/AirportStands, StandAircraftNetProbe): a server and a headless client at the test
# airport, stands that fill again after 4 s. T takes an A320: no second one while T sits in it, nor while it is left elsewhere; T leaves a lorry on the empty stand.
# The server is killed and started again on the same containers: R finds the lorry and no aircraft in it, and one once the lorry is gone.
# No terrain data needed. Output in test_output/standaircraft_*.log.
#   GODOT=<exe> [PORT=] tools/standaircraftnetcheck.sh
. "$(dirname "$0")/lib/twoclient.sh" standaircraft
PORT=${PORT:-7996}
STORE="$(pwd)/$OUT/standaircraft_store"
rm -rf "$STORE"
win() { if command -v cygpath > /dev/null; then cygpath -w "$1"; else echo "$1"; fi; }
WORLD=(--world fixture --chunks fixture:airport --traffic 0 --time 13.5 --occasion off)
SRV=(--server --port $PORT "${WORLD[@]}" --date 2027-07-15 --admin-password test --standrespawn 4 --containers-dir "$(win "$STORE")" --containers-quick)
# the clients live in another month: the season at an airport is the server's
client() { tc_client 500 "$OUT/standaircraft_$1.log" --connect 127.0.0.1:$PORT --name "Stand$1" "${WORLD[@]}" --date 2027-01-15 --standaircraft "$1"; }
tc_server 700 200 "$OUT/standaircraft_server1.log" "${SRV[@]}" || { echo "[standaircraftnetcheck] RESULT: FAILED (server 1 did not start)"; exit 1; }
client T
tc_stop
tc_server 700 200 "$OUT/standaircraft_server2.log" "${SRV[@]}" || { echo "[standaircraftnetcheck] RESULT: FAILED (server 2 did not start)"; exit 1; }
client R
tc_stop
grep -h "\[standnet" "$OUT"/standaircraft_{T,R}.log
grep -ah "\[airports\]\|\[containers\]" "$OUT"/standaircraft_server{1,2}.log | tail -30
if tc_ok 2 "$OUT"/standaircraft_{T,R}.log; then echo "[standaircraftnetcheck] RESULT: ok"; exit 0; fi
echo "[standaircraftnetcheck] RESULT: FAILED (see $OUT/standaircraft_*.log)"; exit 1
