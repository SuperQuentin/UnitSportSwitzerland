#!/usr/bin/env bash
# Pictures of getting on and off a lift (#3383, LiftNetProbe's SOLO): one player offline on the fun fixture course, a window
# that takes no focus, a picture at each stage in test_output/liftboard_*.png, then a closed lift that must pick nobody up.
#   GODOT=<exe> tools/liftboardshots.sh [foot] [skis] [drag] [dragfoot]      (all four by default, ~3 min each)
. "$(dirname "$0")/lib/twoclient.sh" liftboardshots
[ $# = 0 ] && set -- foot skis drag dragfoot
bad=0
for what in "$@"; do
  case $what in foot) more=();; skis) more=(--skis);; drag) more=(--skis --drag);; dragfoot) more=(--drag);; *) echo "no such run: $what"; exit 1;; esac
  log=$OUT/liftboard_$what.log
  tc_godot 420 "$log" --resolution 1600x900 --path . -- --detail High --render-scale 1 --world fixture --chunks fixture:fun --traffic 0 --date 2027-07-15 --time 11 --liftnet SOLO ${more[@]+"${more[@]}"}
  grep -h "\[liftnet" "$log"
  tc_ok 1 "$log" || bad=1
  mkdir -p "$OUT/liftboard_$what" && mv "$OUT"/liftboard_*.png "$OUT/liftboard_$what/" 2>/dev/null
done
[ $bad = 0 ] && { echo "[liftboardshots] RESULT: ok"; exit 0; }
echo "[liftboardshots] RESULT: FAILED (see $OUT/liftboard_*.log)"; exit 1
