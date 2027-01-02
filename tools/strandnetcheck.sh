#!/usr/bin/env bash
# Likes on gadgets over loopback (#3291, src/Items/StrandNetProbe): a dedicated server on the flat fixture, A builds a
# zipline and a trampoline, B (its own user://, so another identity) rides and thumbs them up; A leaves, B likes more, the
# server restarts, A comes back and is told once. Screenshots with WINDOWED=1 (test_output/strand_*.png). No terrain needed.
#   GODOT=<exe> [PORT=] [WINDOWED=1] [STYLE=ps1] tools/strandnetcheck.sh
. "$(dirname "$0")/lib/twoclient.sh" strandnet
PORT=${PORT:-7937}
WORLD="--world fixture --chunks fixture:flat"
SARGS=(--server --port $PORT $WORLD --systems network,build,adventure)
CLIENT="--systems network,physics,ui,build,adventure --traffic 0${STYLE:+ --style $STYLE}"
for f in A B back again; do : > "$OUT/strandnet_$f.log"; done
B_UD="$OUT/userdata_strandnet_B"; rm -rf "$B_UD"; mkdir -p "$B_UD"
tc_server 600 120 "$OUT/strandnet_server1.log" "${SARGS[@]}"
tc_client 300 "$OUT/strandnet_A.log" --connect 127.0.0.1:$PORT --name Ann $WORLD $CLIENT --strandnet A &
A=$!
# B joins once A has built
for _ in $(seq 1 600); do grep -q "say placed" "$OUT/strandnet_A.log" 2>/dev/null && break; kill -0 $A 2>/dev/null || break; guard_nap 0.2; done
( tc_userdata "$B_UD"; tc_client 300 "$OUT/strandnet_B.log" --connect 127.0.0.1:$PORT --name Bea $WORLD $CLIENT --strandnet B )
wait $A
tc_stop
echo "[strandnetcheck] server stopped; restarting it on the same user://"
tc_server 400 120 "$OUT/strandnet_server2.log" "${SARGS[@]}"
tc_client 200 "$OUT/strandnet_back.log" --connect 127.0.0.1:$PORT --name Ann $WORLD $CLIENT --strandnet back
tc_client 200 "$OUT/strandnet_again.log" --connect 127.0.0.1:$PORT --name Ann $WORLD $CLIENT --strandnet again
tc_stop
grep -h "\[strandnet" "$OUT/strandnet_A.log" "$OUT/strandnet_B.log" "$OUT/strandnet_back.log" "$OUT/strandnet_again.log"
grep -h "\[likes\]" "$OUT/strandnet_server1.log"
if tc_ok 4 "$OUT/strandnet_A.log" "$OUT/strandnet_B.log" "$OUT/strandnet_back.log" "$OUT/strandnet_again.log"; then
  echo "[strandnetcheck] RESULT: ok"; exit 0
fi
echo "[strandnetcheck] RESULT: FAILED (see $OUT/strandnet_*.log)"; exit 1
