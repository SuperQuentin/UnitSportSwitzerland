#!/usr/bin/env bash
# The convention's barman and DJ over loopback (#2342 playtest notes 9 and 5, src/Occasions/Festivals/Furcon/FurconHostNetProbe): a dedicated server on the
# flat fixture with --furconhostroom (a synthetic hotel's room round the origin, the server having no interior manager), and two clients at the counter.
#  bar (Friday 22:30): A orders a drink, B sees it handed over; A's wait and A's refusal stay A's; B is served too.
#   GODOT=<exe> [PORT=] tools/furconhostnetcheck.sh
. "$(dirname "$0")/lib/twoclient.sh" furconhostnet
PORT=${PORT:-7947}
WORLD="--world fixture --chunks fixture:flat"
RESULT=ok

scene() {
  local name=$1 date=$2 hour=$3 port=$4
  local DATE="--date $date --festival test --festivalhour $hour"
  local CLIENT="--systems network,physics,ui,occasions,adventure $DATE"
  tc_server 600 120 "$OUT/furconhost_${name}_server.log" --server --port $port $WORLD --systems network,adventure,occasions,sky $DATE --furconhostroom $name --nofurconbots
  local A_UD="$OUT/userdata_furconhost_${name}_A"; rm -rf "$A_UD"; mkdir -p "$A_UD"
  local B_UD="$OUT/userdata_furconhost_${name}_B"; rm -rf "$B_UD"; mkdir -p "$B_UD"
  ( tc_userdata "$A_UD"; tc_client 400 "$OUT/furconhost_${name}_A.log" --connect 127.0.0.1:$port --name Asker --furconhostnet A --hostscene $name $WORLD $CLIENT ) &
  local A=$!
  ( tc_userdata "$B_UD"; tc_client 400 "$OUT/furconhost_${name}_B.log" --connect 127.0.0.1:$port --name Guest --furconhostnet B --hostscene $name $WORLD $CLIENT )
  wait $A
  tc_stop
  grep -h "\[furcon\]\|\[furconhost" "$OUT/furconhost_${name}_server.log" "$OUT/furconhost_${name}_A.log" "$OUT/furconhost_${name}_B.log" | grep -v " ok " | head -40
  tc_ok 1 "$OUT/furconhost_${name}_A.log" || RESULT=FAILED
  tc_ok 1 "$OUT/furconhost_${name}_B.log" || RESULT=FAILED
}

scene bar 2027-10-29 22.5 $PORT
if [ "$RESULT" = ok ]; then echo "[furconhostcheck] RESULT: ok"; exit 0; fi
echo "[furconhostcheck] RESULT: FAILED (see $OUT/furconhost_*.log)"; exit 1
