#!/usr/bin/env bash
# The paint arena's lobby over loopback (#2408 phase 2 step 9, src/PaintArena/PaintManager + PaintNetProbe): a dedicated server with
# --paintmatch --paintmin 2 and three clients. A opens, B is invited and accepts and changes team, B's forged start (not the opener) is refused,
# C opens a second match at the same time and floods requests (the server drops them), A starts and every phase reaches A and B on the stamps'
# clock, A leaves the rematch and the opener role passes to B, C closes its own match and joins B's, B's process is killed and the role passes to
# C. Then a server WITHOUT --paintmatch refuses /paint (the mode is off by default).
#   GODOT=<exe> [PORT=] tools/paintcheck.sh      output in test_output/paintcheck_*.log
#   SHOTS=1 tools/paintcheck.sh   only the Activities tab's pictures (one windowed client): test_output/paint_lobby/*.png
. "$(dirname "$0")/lib/twoclient.sh" paintcheck
PORT=${PORT:-7996}
WORLD="--world fixture --chunks fixture:flat --traffic 0"
CLIENT="--systems network,physics,ui"
S="$OUT/paintcheck_server.log"

if [ -n "${SHOTS:-}" ]; then
  mkdir -p "$OUT/paint_lobby"
  tc_server 300 120 "$S" --server --port $PORT $WORLD --systems network --paintmatch --paintmin 2
  tc_client 240 "$OUT/paintcheck_T.log" --connect 127.0.0.1:$PORT --name PaintT $WORLD $CLIENT --paintnet t &
  T=$!
  tc_client 240 "$OUT/paintcheck_S.log" --windowed --connect 127.0.0.1:$PORT --name PaintS --resolution 1280x720 $WORLD --systems network,physics,ui --paintnet s &
  SC=$!
  wait $T $SC
  tc_stop
  grep -ah "\[paintnet" "$OUT/paintcheck_S.log" "$OUT/paintcheck_T.log" | grep -v " say \| heard "
  if tc_ok 2 "$OUT/paintcheck_S.log" "$OUT/paintcheck_T.log"; then echo "[paintcheck] RESULT: ok (pictures in $OUT/paint_lobby)"; exit 0; fi
  echo "[paintcheck] RESULT: FAILED"; exit 1
fi

# 1. off by default
tc_server 200 120 "$OUT/paintcheck_off_server.log" --server --port $((PORT + 1)) $WORLD --systems network
tc_client 150 "$OUT/paintcheck_O.log" --connect 127.0.0.1:$((PORT + 1)) --name PaintO $WORLD $CLIENT --paintnet o
tc_stop

# 2. the lobby and the clock
tc_server 480 120 "$S" --server --port $PORT $WORLD --systems network --admin-password ptpw --paintmatch --paintmin 2
client() { tc_client 420 "$OUT/paintcheck_$1.log" --connect 127.0.0.1:$PORT --name "Paint$1" $WORLD $CLIENT --paintnet "$1" --checkspeed 4; }
client A & A=$!
client B & B=$!
client C & C=$!
wait $A $B $C
tc_stop
grep -ah "\[paintnet\|\[paint\]" "$OUT/paintcheck_O.log" "$OUT/paintcheck_A.log" "$OUT/paintcheck_B.log" "$OUT/paintcheck_C.log" "$S" | grep -v " say \| heard "
phases=$(grep -ao "\[paint\] game 1: [A-Za-z]*" "$S" | sed 's/.*: //' | tr '\n' ' ')
echo "[paintcheck] server phases of game 1: $phases"
# A, C finish ok, the off client too; B prints its result and kills itself: four results
if tc_ok 4 "$OUT/paintcheck_O.log" "$OUT/paintcheck_A.log" "$OUT/paintcheck_B.log" "$OUT/paintcheck_C.log" \
   && [ "$phases" = "Lobby Countdown Playing Reveal Results Lobby closed " ] && grep -q "\[paint\] dropped" "$S" \
   && grep -q "\[paint\] game 2: closed" "$S"; then
  echo "[paintcheck] RESULT: ok"; exit 0
fi
echo "[paintcheck] RESULT: FAILED (see $OUT/paintcheck_*.log)"; exit 1
