#!/usr/bin/env bash
# The furry convention's dealers' den and meet board over loopback (#2342 phase 5, src/Occasions/Festivals/Furcon/FurconDealersNetProbe): a dedicated
# server on the flat fixture with --furcondealersroom (a synthetic dealers' hall round the origin, the server having no interior manager; every peer
# starts with 100 Batzen), day 2 at 15:00 (the den is open, a Halloween edition). A sells, B buys: A claims table 1 and lists bread, B sees it, a buy at a
# stale price is refused and nothing moves, A reprices, B buys one, then the last, a third finds nothing, A cannot buy from A, both wallets and packs
# agree on both peers (124 and 76 of the 200: no Batzen made or lost); B buys a shirt at stall 1; a meet opened by A is seen and joined by B.
#   GODOT=<exe> [PORT=] tools/furcondealersnetcheck.sh
. "$(dirname "$0")/lib/twoclient.sh" furcondealersnet
PORT=${PORT:-7943}
WORLD="--world fixture --chunks fixture:flat"
RESULT=ok
DATE="--date 2027-10-28 --festival test --festivalhour 15"
CLIENT="--systems network,physics,ui,occasions,adventure $DATE"
tc_server 600 120 "$OUT/furcondealers_server.log" --server --port $PORT $WORLD --systems network,adventure,occasions,sky $DATE --furcondealersroom --nofurconbots
rm -f "$OUT/furcondealers_A.log" "$OUT/furcondealers_B.log"   # else the wait below reads the last run's line
A_UD="$OUT/userdata_furcondealers_A"; rm -rf "$A_UD"; mkdir -p "$A_UD"
B_UD="$OUT/userdata_furcondealers_B"; rm -rf "$B_UD"; mkdir -p "$B_UD"
( tc_userdata "$A_UD"; tc_client 480 "$OUT/furcondealers_A.log" --connect 127.0.0.1:$PORT --name Mira --furcondealersnet A $WORLD $CLIENT ) &
A=$!
for _ in $(seq 1 400); do grep -q "the den is open\|dealers' den is open" "$OUT/furcondealers_A.log" 2>/dev/null && break; kill -0 $A 2>/dev/null || break; guard_nap 0.5; done
( tc_userdata "$B_UD"; tc_client 480 "$OUT/furcondealers_B.log" --connect 127.0.0.1:$PORT --name Nico --furcondealersnet B $WORLD $CLIENT )
wait $A
tc_stop
grep -h "\[furcon\]\|\[furcondealers" "$OUT/furcondealers_server.log" "$OUT/furcondealers_A.log" "$OUT/furcondealers_B.log" | grep -v " ok " | head -40
tc_ok 1 "$OUT/furcondealers_A.log" || RESULT=FAILED
tc_ok 1 "$OUT/furcondealers_B.log" || RESULT=FAILED
if [ "$RESULT" = ok ]; then
  n=$(grep -c "den: peer .* bought" "$OUT/furcondealers_server.log")
  [ "$n" -ge 3 ] || { echo "[furcondealerscheck] expected three purchases on the server, it logged $n"; RESULT=FAILED; }
  grep -q "meet #.*opens" "$OUT/furcondealers_server.log" || { echo "[furcondealerscheck] the server never logged the meet"; RESULT=FAILED; }
fi
if [ "$RESULT" = ok ]; then echo "[furcondealerscheck] RESULT: ok"; exit 0; fi
echo "[furcondealerscheck] RESULT: FAILED (see $OUT/furcondealers_*.log)"; exit 1
