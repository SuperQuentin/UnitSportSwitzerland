#!/usr/bin/env bash
# The paint arena's lobby over loopback (#2408 phase 2 step 9, src/PaintArena/PaintManager + PaintNetProbe): a dedicated server with
# --paintmatch --paintmin 2 --paintbots off and three clients. A opens, B is invited and accepts and changes team, B's forged start (not the opener) is refused,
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
  tc_server 300 120 "$S" --server --port $PORT $WORLD --systems network --paintmatch --paintmin 2 --paintbots off
  tc_client 240 "$OUT/paintcheck_T.log" --connect 127.0.0.1:$PORT --name PaintT $WORLD $CLIENT --paintnet t &
  T=$!
  TC_ENGINE_ARGS="--resolution 1280x720" tc_client 240 "$OUT/paintcheck_S.log" --windowed --connect 127.0.0.1:$PORT --name PaintS --render-scale 1 $WORLD --systems network,physics,ui --paintnet s &
  SC=$!
  wait $T $SC
  tc_stop
  grep -ah "\[paintnet" "$OUT/paintcheck_S.log" "$OUT/paintcheck_T.log" | grep -v " say \| heard "
  if tc_ok 2 "$OUT/paintcheck_S.log" "$OUT/paintcheck_T.log"; then echo "[paintcheck] RESULT: ok (pictures in $OUT/paint_lobby)"; exit 0; fi
  echo "[paintcheck] RESULT: FAILED"; exit 1
fi

want() { case " ${PHASES:-lobby arena kill crash fight match} " in *" $1 "*) return 0;; esac; return 1; }
fail=0
if want lobby; then
# 1. off by default
tc_server 200 120 "$OUT/paintcheck_off_server.log" --server --port $((PORT + 1)) $WORLD --systems network
tc_client 150 "$OUT/paintcheck_O.log" --connect 127.0.0.1:$((PORT + 1)) --name PaintO $WORLD $CLIENT --paintnet o
tc_stop

# 2. the lobby and the clock
tc_server 480 120 "$S" --server --port $PORT $WORLD --systems network --admin-password ptpw --paintmatch --paintmin 2 --paintbots off
client() { tc_client 420 "$OUT/paintcheck_$1.log" --connect 127.0.0.1:$PORT --name "Paint$1" $WORLD $CLIENT --paintnet "$1" --checkspeed ${CHECKSPEED:-4} ${STAMP_SLACK:+--stampslack $STAMP_SLACK}; }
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
  echo "[paintcheck] lobby: ok"
else
  echo "[paintcheck] lobby: FAILED"; fail=1
fi
fi

if want arena; then
# 3. the arena in the sky (design scenarios 1, 8, 11): two matches at once, E+F and G+H. Each pair sees the other at its arena place within
# 0.3 m and nothing else; H leaves mid-match and, back on the ground, receives neither; G leaves after it; E and F play to the end. All four
# come back to their start place with pack and cash. Slots 0 and 1 of the sky site are both used.
A3="$OUT/paintcheck_arena_server.log"
tc_server 700 120 "$A3" --server --port $((PORT + 2)) $WORLD --systems network --admin-password ptpw --paintmatch --paintmin 2 --paintbots off
arena() { tc_client 900 "$OUT/paintcheck_$1.log" --connect 127.0.0.1:$((PORT + 2)) --name "Paint$1" $WORLD $CLIENT --paintnet "$1" --checkspeed ${CHECKSPEED:-4} ${STAMP_SLACK:+--stampslack $STAMP_SLACK}; }
arena E & E=$!
arena F & F=$!
arena G & G=$!
arena H & H=$!
wait $E $F $G $H
tc_stop
grep -ah "\[paintnet [EFGH]\] \(ok\|FAIL\)\|\[paint\] \(entered\|left\)" "$OUT"/paintcheck_[EFGH].log | grep -a "FAIL" || true
grep -ah "\[paint\] match" "$A3" | head -20
if tc_ok 4 "$OUT/paintcheck_E.log" "$OUT/paintcheck_F.log" "$OUT/paintcheck_G.log" "$OUT/paintcheck_H.log" \
   && grep -q "arena slot 0 at" "$A3" && grep -q "arena slot 1 at" "$A3" && grep -q "arena slot [01] freed" "$A3"; then
  echo "[paintcheck] arena (two matches at once, leave mid-match, normal end): ok"
else
  echo "[paintcheck] arena: FAILED"; fail=1
fi
fi

if want kill; then
# 4. a process killed in the sky: K (its own user:// to keep its identity), L stays. The server lays K down at its start place (never in the
# sky) and K's identity, connected again as R, wakes there with its pack and cash.
A4="$OUT/paintcheck_kill_server.log"
tc_server 700 120 "$A4" --server --port $((PORT + 3)) $WORLD --systems network --paintmatch --paintmin 2 --paintbots off
P4=$((PORT + 3))
mkdir -p "$OUT/userdata_paintcheck_K"; rm -f "$OUT/paintcheck_K.log" "$OUT/paintcheck_R.log"
( tc_userdata "$OUT/userdata_paintcheck_K"; tc_client 400 "$OUT/paintcheck_K.log" --connect 127.0.0.1:$P4 --name PaintK $WORLD $CLIENT --paintnet K ) & K=$!
tc_client 600 "$OUT/paintcheck_L.log" --connect 127.0.0.1:$P4 --name PaintL $WORLD $CLIENT --paintnet L & L=$!
wait $K
HOME_K=$(grep -ao "\[paintnet K\] home [-0-9.,]*" "$OUT/paintcheck_K.log" | head -1 | sed 's/.*home //')
echo "[paintcheck] K was killed in the sky; it started at $HOME_K"
until grep -aq "PN L kgone" "$OUT/paintcheck_L.log" || ! kill -0 $L 2>/dev/null; do sleep 2; done
( tc_userdata "$OUT/userdata_paintcheck_K"; tc_client 300 "$OUT/paintcheck_R.log" --connect 127.0.0.1:$P4 --name PaintK $WORLD $CLIENT --paintnet R --painthome "$HOME_K" ) & R=$!
wait $L $R
tc_stop
grep -ah "FAIL" "$OUT/paintcheck_L.log" "$OUT/paintcheck_R.log" || true
grep -ah "\[sleepers\].*\(paint\|asleep\)" "$A4" | tail -3
# K prints its result and dies: three results (K, L, R)
if tc_ok 3 "$OUT/paintcheck_K.log" "$OUT/paintcheck_L.log" "$OUT/paintcheck_R.log" && grep -q "returned to\|return place\|falls asleep at" "$A4"; then
  echo "[paintcheck] killed process: ok"
else
  echo "[paintcheck] killed process: FAILED"; fail=1
fi
fi

if want crash; then
# 5. the server killed in the sky (user://paint_returns.json) and started again: M's identity wakes at its start place with pack and cash
A5="$OUT/paintcheck_crash_server.log"
tc_server 400 120 "$A5" --server --port $((PORT + 4)) $WORLD --systems network --paintmatch --paintmin 2 --paintbots off
P5=$((PORT + 4))
mkdir -p "$OUT/userdata_paintcheck_M"; rm -f "$OUT/paintcheck_M.log" "$OUT/paintcheck_N.log" "$OUT/paintcheck_Q.log"
( tc_userdata "$OUT/userdata_paintcheck_M"; tc_client 300 "$OUT/paintcheck_M.log" --connect 127.0.0.1:$P5 --name PaintM $WORLD $CLIENT --paintnet M ) & M=$!
tc_client 300 "$OUT/paintcheck_N.log" --connect 127.0.0.1:$P5 --name PaintN $WORLD $CLIENT --paintnet N & N=$!
until { grep -aq "PN M in the sky\|in the sky" "$OUT/paintcheck_M.log" && grep -aq "in the sky" "$OUT/paintcheck_N.log"; } || ! kill -0 $M 2>/dev/null; do sleep 2; done
find "$OUT/userdata_paintcheck" -name paint_returns.json | head -2
tc_stop
wait $M $N
HOME_M=$(grep -ao "\[paintnet M\] home [-0-9.,]*" "$OUT/paintcheck_M.log" | head -1 | sed 's/.*home //')
echo "[paintcheck] the server was killed in the sky; M started at $HOME_M; the file: $(find "$OUT/userdata_paintcheck" -name paint_returns.json | head -1)"
tc_server 300 120 "$A5.2" --server --port $P5 $WORLD --systems network --paintmatch --paintmin 2 --paintbots off
( tc_userdata "$OUT/userdata_paintcheck_M"; tc_client 300 "$OUT/paintcheck_Q.log" --connect 127.0.0.1:$P5 --name PaintM $WORLD $CLIENT --paintnet Q --painthome "$HOME_M" )
tc_stop
grep -ah "FAIL" "$OUT/paintcheck_Q.log" || true
grep -ah "lie down at their return place" "$A5.2"
# the file is deleted at the restart and rewritten as "[]" (2 bytes) when a player who was inside is released: what matters is that no return is left in it
if tc_ok 3 "$OUT/paintcheck_M.log" "$OUT/paintcheck_N.log" "$OUT/paintcheck_Q.log" && grep -q "lie down at their return place" "$A5.2" \
   && ! find "$OUT/userdata_paintcheck" -name paint_returns.json -size +2c | grep -q .; then
  echo "[paintcheck] server killed in the sky: ok"
else
  echo "[paintcheck] server killed in the sky: FAILED"; fail=1
fi
fi

if want fight; then
# 7. the fight (design scenarios 2, 4, 5, 6, 7, 10): two matches at once. P (team A) and U (B) play match 1: P shoots a wall (the same splat number and
# sum on P, U and the server), hits U until it is down (burst, respawn, protection on both), forges every message the design lists (the server refuses
# each and says so), one cell of U's grid is changed (the server's check finds it, a snapshot repairs it within 5 s); X joins late and has the same sum;
# /tp, /goto and /city are refused in a match. I and J play match 2 at full rate: nothing crosses, and the cost is measured.
# LAG=40,15 runs every client with --paintlag (about 80 ms more of round trip, jittered); PICS=1 makes U a window that takes two pictures.
A7="$OUT/paintcheck_fight_server.log"
P7=$((PORT + 6))
mkdir -p "$OUT/paint_fight"
tc_server 900 120 "$A7" --server --port $P7 $WORLD --systems network --admin-password ptpw --paintmatch --paintmin 2 --paintbots off
LAGARG=(); [ -n "${LAG:-}" ] && LAGARG=(--paintlag "$LAG")
fight() { tc_client 780 "$OUT/paintcheck_$1.log" --connect 127.0.0.1:$P7 --name "Paint$1" $WORLD $CLIENT ${LAGARG[@]+"${LAGARG[@]}"} --paintnet "$1"; }
if [ -n "${PICS:-}" ]; then PIC_ARG="--paintshots"; else PIC_ARG=""; fi
fight() { tc_client 780 "$OUT/paintcheck_$1.log" --connect 127.0.0.1:$P7 --name "Paint$1" $WORLD $CLIENT ${LAGARG[@]+"${LAGARG[@]}"} $PIC_ARG --paintnet "$1"; }
fight P & FP=$!
if [ -n "${PICS:-}" ]; then
  TC_ENGINE_ARGS="--resolution 1280x720" tc_client 780 "$OUT/paintcheck_U.log" --windowed --connect 127.0.0.1:$P7 --name PaintU --render-scale 1 $WORLD --systems network,physics,ui,sky ${LAGARG[@]+"${LAGARG[@]}"} --paintnet U --paintshots & FU=$!
else
  fight U & FU=$!
fi
fight X & FX=$!
FI=""; FJ=""
if [ -z "${PICS:-}" ]; then fight I & FI=$!; fight J & FJ=$!; fi
wait $FP $FU $FX $FI $FJ
tc_stop
grep -ah "FAIL" "$OUT"/paintcheck_[PUXIJ].log || true
pid=$(grep -ao "\[paintnet P\] peer [0-9]*" "$OUT/paintcheck_P.log" | head -1 | sed 's/.*peer //')
echo "[paintcheck] P is peer $pid"
grep -ah "\[paint\] \(refused\|match [0-9]*: server cost\)" "$A7" | head -40
missing=""
for what in fire:Rate fire:Diving "note:ChargeClamped|fire:Charge" claim:Path claim:VictimFar claim:UnknownShot claim:BadVictim flood note:DiveNoPaint note:MoveTooHigh note:PutBackStrikes note:MoveOutOfBounds; do
  grep -aqE "refused: peer $pid ($what)" "$A7" || missing="$missing $what"
done
[ -z "$missing" ] && echo "[paintcheck] the server refused and logged every forgery" || echo "[paintcheck] NOT in the server log:$missing"
s1=$(grep -ah "\[paintnet P\] final " "$OUT/paintcheck_P.log" | head -1 | sed 's/.*final //')
s2=$(grep -ah "\[paintnet I\] sum2 " "$OUT/paintcheck_I.log" | head -1 | sed 's/.*sum2 //')
echo "[paintcheck] match 1 ends on splat/sum $s1; match 2 on $s2"
grep -ah "\[paintnet [PUXIJ]\] \(cost\|paint bytes\|repair took\)" "$OUT"/paintcheck_[PUXIJ].log
if [ -n "${PICS:-}" ]; then logs=("$OUT/paintcheck_P.log" "$OUT/paintcheck_U.log" "$OUT/paintcheck_X.log"); s2=none
else logs=("$OUT/paintcheck_P.log" "$OUT/paintcheck_U.log" "$OUT/paintcheck_X.log" "$OUT/paintcheck_I.log" "$OUT/paintcheck_J.log"); fi
if tc_ok ${#logs[@]} "${logs[@]}" \
   && [ -z "$missing" ] && [ -n "$s1" ] && [ -n "$s2" ] && [ "$s1" != "$s2" ]; then
  echo "[paintcheck] fight${LAG:+ with lag $LAG}: ok"
else
  echo "[paintcheck] fight${LAG:+ with lag $LAG}: FAILED"; fail=1
fi
fi

if want match; then
# 8. the others' bodies and the match's end (design scenarios 3 and 11; src/PaintArena/PaintNetProbe.Match.cs): Y (team A) stands, dives off paint (the marmot), dives in its paint
# (nothing of it on Z and D: no figure, tag, shadow, steps or compass pip), swims fast (the bump), climbs a wall (the bump on it) and splats Z (hidden until Up, no glide, a shield on
# Up). At the reveal every client says the same percentages; Z leaves in the reveal and D from the results, Y presses Again and leaves. PICS=1 makes Z a window taking the
# pictures of test_output/paint_match (and runs the match at normal speed, so the reveal can be photographed).
A8="$OUT/paintcheck_match_server.log"
P8=$((PORT + 7))
mkdir -p "$OUT/paint_match"
tc_server 1500 120 "$A8" --server --port $P8 $WORLD --systems network --admin-password ptpw --paintmatch --paintmin 2 --paintbots off
LAGARG=(); [ -n "${LAG:-}" ] && LAGARG=(--paintlag "$LAG")
if [ -n "${PICS:-}" ]; then PIC_ARG="--paintshots"; SPEED=(); else PIC_ARG=""; SPEED=(--checkspeed ${CHECKSPEED:-4}); fi
rm -f "$OUT/paintcheck_Y.log"
mclient() { tc_client 1400 "$OUT/paintcheck_$1.log" --connect 127.0.0.1:$P8 --name "Paint$1" $WORLD $CLIENT ${LAGARG[@]+"${LAGARG[@]}"} ${SPEED[@]+"${SPEED[@]}"} $PIC_ARG ${STAMP_SLACK:+--stampslack $STAMP_SLACK} --paintnet "$1"; }
if [ -n "${PICS:-}" ]; then
  TC_ENGINE_ARGS="--resolution 1280x720" tc_client 1400 "$OUT/paintcheck_Y.log" --windowed --connect 127.0.0.1:$P8 --name PaintY --render-scale 1 $WORLD --systems network,physics,ui,sky ${LAGARG[@]+"${LAGARG[@]}"} --paintshots --paintnet Y & MY=$!
  until grep -aq "Y\] say ready" "$OUT/paintcheck_Y.log" || ! kill -0 $MY 2>/dev/null; do sleep 2; done   # the others' "ready" is lost on a Y still loading
else
  mclient Y & MY=$!
fi
if [ -n "${PICS:-}" ]; then
  TC_ENGINE_ARGS="--resolution 1280x720" tc_client 1400 "$OUT/paintcheck_Z.log" --windowed --connect 127.0.0.1:$P8 --name PaintZ --render-scale 1 $WORLD --systems network,physics,ui,sky ${LAGARG[@]+"${LAGARG[@]}"} --paintshots --paintnet Z & MZ=$!
else
  mclient Z & MZ=$!
fi
mclient D & MD=$!
wait $MY $MZ $MD
tc_stop
grep -ah "FAIL" "$OUT/paintcheck_Y.log" "$OUT/paintcheck_Z.log" "$OUT/paintcheck_D.log" || true
if tc_ok 3 "$OUT/paintcheck_Y.log" "$OUT/paintcheck_Z.log" "$OUT/paintcheck_D.log"; then
  echo "[paintcheck] match (others' bodies, reveal, results${PICS:+, pictures in $OUT/paint_match}): ok"
else
  echo "[paintcheck] match: FAILED"; fail=1
fi
fi

# 6. pictures (PICS=1 PHASES=pics): V (windowed) and W: the arena from a spawn with the other in view, the horizon, the sky, the way back
if want pics; then
  mkdir -p "$OUT/paint_enter"
  A6="$OUT/paintcheck_pics_server.log"
  tc_server 400 120 "$A6" --server --port $((PORT + 5)) $WORLD --systems network --paintmatch --paintmin 2 --paintbots off
  tc_client 360 "$OUT/paintcheck_W.log" --connect 127.0.0.1:$((PORT + 5)) --name PaintW $WORLD $CLIENT ${PICS_ARGS:-} --paintnet W & W=$!
  TC_ENGINE_ARGS="--resolution 1280x720" tc_client 360 "$OUT/paintcheck_V.log" --windowed --connect 127.0.0.1:$((PORT + 5)) --name PaintV --render-scale 1 $WORLD --systems ${PICS_SYSTEMS:-network,physics,ui} ${PICS_ARGS:-} --paintnet V & V=$!
  wait $V $W
  tc_stop
  grep -ah "FAIL" "$OUT/paintcheck_V.log" "$OUT/paintcheck_W.log" || true
  if tc_ok 2 "$OUT/paintcheck_V.log" "$OUT/paintcheck_W.log"; then echo "[paintcheck] pictures: ok ($OUT/paint_enter)"; else echo "[paintcheck] pictures: FAILED"; fail=1; fi
fi

if [ $fail = 0 ]; then echo "[paintcheck] RESULT: ok"; exit 0; fi
echo "[paintcheck] RESULT: FAILED (see $OUT/paintcheck_*.log)"; exit 1
