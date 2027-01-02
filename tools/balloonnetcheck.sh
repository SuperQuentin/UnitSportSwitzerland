#!/usr/bin/env bash
# Sky balloons over loopback (#3293, src/Items/Balloons + BalloonNetProbe): a dedicated server on the fixture; Bea (B) is tied to,
# Ada (A) ties, Cleo (C) joins mid-flight. Refused by B's setting; then A lifts B and sees it rise under the balloon, C sees it
# on arriving, B cuts, ties one to itself and leaves mid-flight.
#   GODOT=<exe> [PORT=] tools/balloonnetcheck.sh
. "$(dirname "$0")/lib/twoclient.sh" balloonnet
PORT=${PORT:-7953}
RESULT=ok

for r in A B C; do : > "$OUT/balloonnet_$r.log"; done
tc_server 900 120 "$OUT/balloonnet_server.log" --server --port $PORT --world fixture
client() { # role name args...
  local r=$1 name=$2; shift 2
  local ud="$OUT/userdata_balloonnet_$r"; rm -rf "$ud"; mkdir -p "$ud"
  ( tc_userdata "$ud"; tc_client 600 "$OUT/balloonnet_$r.log" --connect 127.0.0.1:$PORT --name $name --world fixture --traffic 0 --balloonnet $r "$@" )
}
client A Ada & A=$!
client B Bea --balloontop 4000 & B=$!
for _ in $(seq 1 600); do grep -q "\[balloonnet A\] say up" "$OUT/balloonnet_A.log" 2>/dev/null && break; sleep 0.5; done
client C Cleo & C=$!
wait $A $B $C
tc_stop
grep -h "\[balloon\]\|\[balloonnet" "$OUT"/balloonnet_{server,A,B,C}.log | head -80
# B leaves without waiting for anybody, so its own RESULT line is one of the three
tc_ok 3 "$OUT/balloonnet_A.log" "$OUT/balloonnet_B.log" "$OUT/balloonnet_C.log" || RESULT=FAILED

if [ "$RESULT" = ok ]; then echo "[balloonnetcheck] RESULT: ok"; exit 0; fi
echo "[balloonnetcheck] RESULT: FAILED (see $OUT/balloonnet_*.log)"; exit 1
