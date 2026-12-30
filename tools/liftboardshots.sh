#!/usr/bin/env bash
# Pictures of getting on and off a lift (#3383, LiftNetProbe's SOLO): one player offline on the fun fixture course, a window
# that takes no focus, a picture at each stage in test_output/liftboard_*.png, then a closed lift that must pick nobody up.
#   GODOT=<exe> tools/liftboardshots.sh [foot] [skis] [drag] [dragfoot] [closed] [carpet] [belt]     (the first four by default, ~3 min each)
# closed: the ski area's chairlift with a closed building over each end; carpet: its six-seat one, with a loading carpet and bubbles;
# belt: its magic carpet, on foot, skis and a board.
. "$(dirname "$0")/lib/twoclient.sh" liftboardshots
[ $# = 0 ] && set -- foot skis drag dragfoot
bad=0
for what in "$@"; do
  case $what in foot) more=();; skis) more=(--skis);; drag) more=(--skis --drag);; dragfoot) more=(--drag);;
    closed) more=(--skilift "Chairlift between closed buildings");; carpet) more=(--skilift "Six-seat chairlift with bubbles");; belt) more=(--carpet);; *) echo "no such run: $what"; exit 1;; esac
  course=fun; case $what in closed|carpet|belt) course=lifts;; esac
  log=$OUT/liftboard_$what.log
  tc_godot 420 "$log" --resolution 1600x900 --path . -- --detail High --render-scale 1 --world fixture --chunks fixture:$course --traffic 0 --date 2027-07-15 --time 11 --liftnet SOLO ${more[@]+"${more[@]}"}
  grep -h "\[liftnet" "$log"
  tc_ok 1 "$log" || bad=1
  mkdir -p "$OUT/liftboard_$what" && mv "$OUT"/liftboard_*.png "$OUT/liftboard_$what/" 2>/dev/null
done
[ $bad = 0 ] && { echo "[liftboardshots] RESULT: ok"; exit 0; }
echo "[liftboardshots] RESULT: FAILED (see $OUT/liftboard_*.log)"; exit 1
