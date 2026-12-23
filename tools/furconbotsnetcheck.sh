#!/usr/bin/env bash
# The furry convention's bots over loopback (#2342 phase 6, src/Occasions/Festivals/Furcon/FurconBotsNetProbe): a dedicated server on the flat fixture with
# --furconbotsroom (a synthetic hotel round the origin; the village, station and terrace 90 m out) at the dance contest's hour, and one client on the apron:
#  it sees the crowd arrive (bodies of its own copy, mostly in fursuits), signs up and dances, cheers nobody; the round ends with the human in first place
#  and no bot placed or paid, though the bots had cheers; at least two kinds of errand were on at the server; the crowd leaves once the visitor does.
#   GODOT=<exe> [PORT=] tools/furconbotsnetcheck.sh
. "$(dirname "$0")/lib/twoclient.sh" furconbotsnet
PORT=${PORT:-7951}
WORLD="--world fixture --chunks fixture:flat"
RESULT=ok
DATE="--date 2027-10-30 --festival test --festivalhour 15.5"
CLIENT="--systems network,physics,ui,occasions,adventure $DATE"
tc_server 700 120 "$OUT/furconbots_server.log" --server --port $PORT $WORLD --systems network,adventure,occasions,sky $DATE --furconbotsroom
A_UD="$OUT/userdata_furconbots_A"; rm -rf "$A_UD"; mkdir -p "$A_UD"
( tc_userdata "$A_UD"; tc_client 560 "$OUT/furconbots_A.log" --connect 127.0.0.1:$PORT --name Dancer --furconbotsnet A $WORLD $CLIENT )
sleep 2
tc_stop
grep -h "\[furcon\]\|\[furconbots" "$OUT/furconbots_server.log" "$OUT/furconbots_A.log" | grep -v " ok " | grep -v "orders drink\|browses\|eats\|cheers:" | head -40
tc_ok 1 "$OUT/furconbots_A.log" || RESULT=FAILED
S="$OUT/furconbots_server.log"
grep -q "contest result: .*(bot) .*place 0" "$S" || { echo "[furconbotscheck] no bot result with place 0 in the server's log"; RESULT=FAILED; }
grep -q "contest result: Dancer .*place 1" "$S" || { echo "[furconbotscheck] the human did not win"; RESULT=FAILED; }
grep -E "contest result: .*\(bot\)" "$S" | grep -vq "prize 0" && { echo "[furconbotscheck] a bot was paid"; RESULT=FAILED; }
kinds=$(grep -o "\] bot [^:]*: [A-Za-z]* at" "$S" | sed 's/.*: \([A-Za-z]*\) at/\1/' | sort -u | wc -l)
[ "$kinds" -ge 3 ] || { echo "[furconbotscheck] only $kinds kinds of errand at the server"; RESULT=FAILED; }
grep -qE "bot -?[0-9]+ leaves" "$S" || { echo "[furconbotscheck] no bot ever left"; RESULT=FAILED; }
if [ "$RESULT" = ok ]; then echo "[furconbotscheck] RESULT: ok ($kinds kinds of errand)"; exit 0; fi
echo "[furconbotscheck] RESULT: FAILED (see $OUT/furconbots_*.log)"; exit 1
