#!/usr/bin/env bash
# A lift rider on another peer's screen (#915, src/World/Ropeways/LiftNetProbe): a dedicated server
# and two clients at the bottom station of a chairlift, on one chair (#3383). B asks at the gates and goes by
# itself, A steps onto the loading line and presses nothing. Each must see the other's copy on that chair, on a
# seat of its own (placed from the shared clock, within 0.5 m), sitting, and set down past the top. On the way B, an
# admin, stops the lift and then closes it: it stands still with both on it, reads closed on both, and still takes them up.
# On a machine that stands still for seconds a rider may miss its chair and take the next: red, and the line says so with how
# long it stood; samples taken late in such a frame are left out, and too many of them are red too.
# By default on the fun fixture course's chairlift (#1609, FunCourse.ChairX): no terrain data, the
# probe places A and B by course metres, so it runs the same under TEST_FRAME=earth. With CHUNKS=<dir>
# of real tiles it stands at the chairlift above Verbier instead (LIFT_AT, LV95; tier 3 by hand).
# "drag" does the same on the fun course's T-bar, one rider on each side of the bar.
# "belt": the ski area's magic carpet, one on foot and one on skis, each carried up it and off past its top.
#   GODOT=<exe> [CHUNKS= [LIFT_AT=E,N]] [PORT=] tools/liftnetcheck.sh [chair|drag|belt]
case ${1:-chair} in chair) N=liftnet; ON=();; drag) N=liftnet_drag; ON=(--drag);; belt) N=liftnet_belt; ON=(--carpet);; *) echo "usage: tools/liftnetcheck.sh [chair|drag|belt]"; exit 1;; esac
. "$(dirname "$0")/lib/twoclient.sh" $N
PORT=${PORT:-7891}
COURSE=fun; [ $N = liftnet_belt ] && COURSE=lifts
if [ -n "${CHUNKS:-}" ]; then
  WORLD=(${CH[@]+"${CH[@]}"}); AT=(--at "${LIFT_AT:-2584726,1105180}")
else
  WORLD=(--world fixture --chunks fixture:$COURSE --systems lifts,physics,network --traffic 0); AT=()
fi
tc_server 400 120 "$OUT/${N}_server.log" --server --port $PORT --admin-password liftnet "${WORLD[@]}"
tc_client 340 "$OUT/${N}_A.log" "${WORLD[@]}" --connect 127.0.0.1:$PORT --name LiftA ${AT[@]+"${AT[@]}"} --liftnet A ${ON[@]+"${ON[@]}"} & A=$!
mkdir -p "$OUT/userdata_${N}_B"
( tc_userdata "$OUT/userdata_${N}_B"; tc_client 340 "$OUT/${N}_B.log" "${WORLD[@]}" --connect 127.0.0.1:$PORT --name LiftB ${AT[@]+"${AT[@]}"} --liftnet B ${ON[@]+"${ON[@]}"} ) & B=$!
wait $A $B
tc_stop
grep -h "\[liftnet" "$OUT/${N}_A.log" "$OUT/${N}_B.log"
if tc_ok 2 "$OUT/${N}_A.log" "$OUT/${N}_B.log"; then echo "[liftnetcheck] RESULT: ok"; exit 0; fi
echo "[liftnetcheck] RESULT: FAILED (see $OUT/${N}_*.log)"; exit 1
