#!/usr/bin/env bash
# The convention's barman and DJ over loopback (#2342 playtest notes 9 and 5, src/Occasions/Festivals/Furcon/FurconHostNetProbe): a dedicated server on the
# flat fixture with --furconhostroom (a synthetic hotel's room round the origin, the server having no interior manager), and two clients at the counter.
#  bar (Friday 22:30): A orders a drink, B sees it handed over; A's wait and A's refusal stay A's; B is served too.
#  dj (Thursday 22:00): the server burns two click tracks (ffmpeg on PATH); A's forged and rushed answers are refused, a good one is taken; B, and C who joins
#   while it plays, have the asked song at the same second in the room's speaker, with A's name. The DJ's headphones: B sees them on A, C comes in while B has them on.
#   SCENES="bar dj" picks.  GODOT=<exe> [PORT=] tools/furconhostnetcheck.sh
. "$(dirname "$0")/lib/twoclient.sh" furconhostnet
PORT=${PORT:-7947}
WORLD="--world fixture --chunks fixture:flat"
RESULT=ok

scene() {
  local name=$1 date=$2 hour=$3 port=$4
  local DATE="--date $date --festival test --festivalhour $hour"
  local CLIENT="--systems network,physics,ui,occasions,adventure $DATE"
  tc_server 600 120 "$OUT/furconhost_${name}_server.log" --server --port $port $WORLD --systems network,adventure,occasions,sky $DATE --furconhostroom $name --nofurconbots $EXTRA
  rm -f "$OUT/furconhost_${name}_"[ABC].log   # the last run's: C waits for a line of A's
  local A_UD="$OUT/userdata_furconhost_${name}_A"; rm -rf "$A_UD"; mkdir -p "$A_UD"
  local B_UD="$OUT/userdata_furconhost_${name}_B"; rm -rf "$B_UD"; mkdir -p "$B_UD"
  ( tc_userdata "$A_UD"; tc_client 400 "$OUT/furconhost_${name}_A.log" --connect 127.0.0.1:$port --name Asker --furconhostnet A --hostscene $name $WORLD $CLIENT ) &
  local A=$!
  ( tc_userdata "$B_UD"; tc_client 400 "$OUT/furconhost_${name}_B.log" --connect 127.0.0.1:$port --name Guest --furconhostnet B --hostscene $name $WORLD $CLIENT ) &
  local B=$!
  if [ $name = dj ]; then
    # C comes once B has heard the song: B waits for it
    while kill -0 $B 2>/dev/null && ! grep -q "B heard it too" "$OUT/furconhost_${name}_A.log" 2>/dev/null; do guard_nap 0.2; done
    local C_UD="$OUT/userdata_furconhost_${name}_C"; rm -rf "$C_UD"; mkdir -p "$C_UD"
    ( tc_userdata "$C_UD"; tc_client 300 "$OUT/furconhost_${name}_C.log" --connect 127.0.0.1:$port --name Late --furconhostnet C --hostscene $name $WORLD $CLIENT )
    tc_ok 1 "$OUT/furconhost_${name}_C.log" || RESULT=FAILED
  fi
  wait $A $B
  tc_stop
  grep -h "\[furcon\]\|\[furconhost" "$OUT/furconhost_${name}_server.log" "$OUT/furconhost_${name}_A.log" "$OUT/furconhost_${name}_B.log" $(ls "$OUT/furconhost_${name}_C.log" 2>/dev/null) | grep -v " ok " | head -40
  tc_ok 1 "$OUT/furconhost_${name}_A.log" || RESULT=FAILED
  tc_ok 1 "$OUT/furconhost_${name}_B.log" || RESULT=FAILED
}

SCENES=${SCENES:-bar dj}
EXTRA=""
case " $SCENES " in *" bar "*) scene bar 2027-10-29 22.5 $PORT;; esac
case " $SCENES " in *" dj "*)
  command -v ffmpeg >/dev/null || { echo "ffmpeg is needed on PATH"; exit 1; }
  for i in 1 2; do
    ffmpeg -y -loglevel error -f lavfi -i "aevalsrc='sin(2*PI*$((300 + i * 150))*t)*exp(-30*mod(t,0.5))':d=$((140 + i * 5)):s=22050" -ac 1 "$OUT/furconsong$i.wav"
    EXTRA="$EXTRA --cdfixture $OUT/furconsong$i.wav"
  done
  scene dj 2027-10-28 22 $((PORT + 1));;
esac
if [ "$RESULT" = ok ]; then echo "[furconhostcheck] RESULT: ok"; exit 0; fi
echo "[furconhostcheck] RESULT: FAILED (see $OUT/furconhost_*.log)"; exit 1
