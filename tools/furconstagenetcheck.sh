#!/usr/bin/env bash
# The furry convention's main stage over loopback (#2342 phase 4, src/Occasions/Festivals/Furcon/FurconStageNetProbe): a dedicated server on the flat
# fixture with --furconstageroom (a synthetic ballroom round the origin, the server having no interior manager), twice:
#  contest (Saturday 15:30): A and B sign up, the server fixes the order, each dances on its turn, B sees A as the dancer and dancing, each cheers the
#          other's turn once (a second cheer does not count), both place and get a rosette.
#  show (Friday 20:06): both watch the puppet show from the ballroom; at the same shared-clock instant both read the same puppet poses; the server stamps both.
#  party (Thursday 22:00): B joins while the ballroom's song plays: both have the same song since the same moment.
#   GODOT=<exe> [PORT=] tools/furconstagenetcheck.sh
. "$(dirname "$0")/lib/twoclient.sh" furconstagenet
PORT=${PORT:-7941}
WORLD="--world fixture --chunks fixture:flat"
RESULT=ok

scene() {
  local name=$1 date=$2 hour=$3 ready=$4 port=$5
  local DATE="--date $date --festival test --festivalhour $hour"
  local CLIENT="--systems network,physics,ui,occasions,adventure $DATE"
  tc_server 600 120 "$OUT/furconstage_${name}_server.log" --server --port $port $WORLD --systems network,adventure,occasions,sky $DATE --furconstageroom --nofurconbots
  rm -f "$OUT/furconstage_${name}_A.log" "$OUT/furconstage_${name}_B.log"   # the wait below read the last run's line, and B started with A
  local A_UD="$OUT/userdata_furconstage_${name}_A"; rm -rf "$A_UD"; mkdir -p "$A_UD"
  local B_UD="$OUT/userdata_furconstage_${name}_B"; rm -rf "$B_UD"; mkdir -p "$B_UD"
  ( tc_userdata "$A_UD"; tc_client 480 "$OUT/furconstage_${name}_A.log" --connect 127.0.0.1:$port --name Dancer --furconstagenet A --stagescene $name $WORLD $CLIENT ) &
  local A=$!
  for _ in $(seq 1 400); do grep -q "$ready" "$OUT/furconstage_${name}_A.log" 2>/dev/null && break; kill -0 $A 2>/dev/null || break; guard_nap 0.5; done
  ( tc_userdata "$B_UD"; tc_client 480 "$OUT/furconstage_${name}_B.log" --connect 127.0.0.1:$port --name Cheerer --furconstagenet B --stagescene $name $WORLD $CLIENT )
  wait $A
  tc_stop
  grep -h "\[furcon\]\|\[furconstage" "$OUT/furconstage_${name}_server.log" "$OUT/furconstage_${name}_A.log" "$OUT/furconstage_${name}_B.log" | grep -v " ok " | head -40
  tc_ok 1 "$OUT/furconstage_${name}_A.log" || RESULT=FAILED
  tc_ok 1 "$OUT/furconstage_${name}_B.log" || RESULT=FAILED
}

scene contest 2027-10-30 15.5 "the stage stands" $PORT
if [ "$RESULT" = ok ]; then
  grep -q "contest result" "$OUT/furconstage_contest_server.log" || { echo "[furconstagecheck] the server never paid a contest"; RESULT=FAILED; }
fi
scene show 2027-10-29 20.1 "the stage stands" $((PORT + 1))
if [ "$RESULT" = ok ]; then
  n=$(grep -c "show stamp for peer" "$OUT/furconstage_show_server.log")
  [ "$n" -ge 2 ] || { echo "[furconstagecheck] expected two show stamps, the server gave $n"; RESULT=FAILED; }
fi
# B comes in while the party's song plays: told which and since when (playtest of 22 Dec 2026, note 6)
scene party 2027-10-28 22 "the song is on" $((PORT + 2))
if [ "$RESULT" = ok ]; then echo "[furconstagecheck] RESULT: ok"; exit 0; fi
echo "[furconstagecheck] RESULT: FAILED (see $OUT/furconstage_*.log)"; exit 1
