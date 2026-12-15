#!/usr/bin/env bash
# The furry convention's insides over loopback (#2342 phase 2, src/Occasions/Festivals/Furcon + FurconNetProbe): a dedicated server on the
# flat fixture, the convention running on its day 2 (--festival test --date 2027-10-28, sky hour 12:30 by --festivalhour), and Tom in a fursuit
# on the dance floor on site. The heat the server works out reaches him as a message a tenth (not one a second), the programme's lunch and
# lounge reach him, a drink asked at the bar from the grass is refused by the server and the refusal reaches him as a toast. The rest of the
# insides (the plans, fans, the stamp, the meal, the cooldown) is --furconcheck's on synthetic plans.
#   GODOT=<exe> [PORT=] tools/furconnetcheck.sh
. "$(dirname "$0")/lib/twoclient.sh" furconnet
PORT=${PORT:-7937}
DATE="--date 2027-10-28 --festival test --festivalhour 12.5"
WORLD="--world fixture --chunks fixture:flat"
CLIENT="--systems network,physics,ui,occasions,adventure $DATE"
RESULT=ok

: > "$OUT/furconnet_A.log"
tc_server 600 120 "$OUT/furconnet_server.log" --server --port $PORT $WORLD --systems network,adventure,occasions,sky $DATE --nofurconbots
A_UD="$OUT/userdata_furconnet_A"; rm -rf "$A_UD"; mkdir -p "$A_UD"
( tc_userdata "$A_UD"; tc_client 480 "$OUT/furconnet_A.log" --connect 127.0.0.1:$PORT --name Tom $WORLD $CLIENT --furconnet suit )
tc_stop
grep -h "\[furcon\]\|\[furconnet" "$OUT/furconnet_server.log" "$OUT/furconnet_A.log" | grep -v " ok " | head -40
tc_ok 1 "$OUT/furconnet_A.log" || RESULT=FAILED

if [ "$RESULT" = ok ]; then echo "[furconnetcheck] RESULT: ok"; exit 0; fi
echo "[furconnetcheck] RESULT: FAILED (see $OUT/furconnet_*.log)"; exit 1
