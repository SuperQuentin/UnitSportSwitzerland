#!/usr/bin/env bash
# Check 4 of docs/plans/street-life-rebuild.md: today's folders against the staged ones, with the same build of main, one
# launch per frame and folder set (4 launches), every spot in each launch (the queue's "at E,N" lines move the camera).
#   W=<main worktree, game built> bash check-pictures.sh
# Cartoon, 2027-07-15 11:00, no occasion. Pictures in $S/check-pictures/<today|staged>-<flat|earth>/<spot>-<n>.png.
# Brig is not here: it lies outside B4's box (2494000-2588000 E), so the rebuild leaves it as it is.
set -uo pipefail
W=${W:?W=<a worktree of main with the game built>}
S=${S:-E:/UnitSportSwitzerland/rebuild-street}
D=D:/UnitSportSwitzerland
G="C:/ProgramData/chocolatey/lib/godot-mono/tools/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe"
[ -f "$S/logs/X1.done" ] || [ -f "$S/logs/C3.done" ] || { echo "the run is not finished ($S/logs)"; exit 3; }
O=$S/check-pictures; mkdir -p "$O"
cd "$W"; source C:/Users/Nicolas/git/UnitSportSwitzerland/tools/lib/guard.sh
guard_test_userdata "$O/userdata"; export GUARD_NEED_MB=5000
# spot E,N and two headings (Godot yaw: -B looks at bearing B)
SPOTS=("carouge 2499851,1115696" "hermance 2507835,1128637" "saillon 2580411,1113466" "gy 2508630,1122842" "servette 2499040,1118960" "coinsins 2509640,1140130")
queue() {   # queue <out dir>
  printf '/time set 11:00\n'
  for s in "${SPOTS[@]}"; do
    local name=${s%% *} at=${s#* }
    echo "at $at"
    echo "0,g1.7,0,-3,0,20,$1/$name-1.png"
    echo "0,g1.7,0,-3,-180,8,$1/$name-2.png"
  done
  echo quit
}
FIRST=${SPOTS[0]#* }
GUARD_WHAT="street life rebuild: pictures today vs staged (4 launches, ~6 min each)" guard_lock 21600 2700 || { echo "no slot"; exit 1; }
fail=0
for set in today staged; do
  if [ $set = today ]; then flat=$D/terrain_chunks; cube=$D/test_b3/b4/terrain_chunks_cube; else flat=$S/flat; cube=$S/cube; fi
  for frame in flat earth; do
    out=$O/$set-$frame; mkdir -p "$out"; rm -f "$out"/*.png
    q=$O/$set-$frame.queue; queue "$out" > "$q"
    fl="--frame flat --globe off"; [ $frame = earth ] && fl="--frame earth --leaves $cube"
    guard_run 2400 "$O/$set-$frame.log" "$G" --resolution 1600x900 --audio-driver Dummy --path "$W" -- --chunks "$flat" \
      --at "$FIRST" --origin "$FIRST" $fl --nohud --style cartoon --date 2027-07-15 --time 11 --occasion none --weather clear \
      --rings 2 --walkers 120 --traffic 35 --detail high --render-scale 1 --aa fxaa --title "rebuild $set $frame" --shot-queue "$q" < /dev/null
    n=$(ls "$out"/*.png 2>/dev/null | wc -l)
    echo "[pictures] $set $frame: rc $?, $n of $(( ${#SPOTS[@]} * 2 )) pictures"
    [ "$n" = $(( ${#SPOTS[@]} * 2 )) ] || fail=1
  done
done
guard_unlock
echo "[pictures] RESULT $([ $fail = 0 ] && echo 'pass: look at them side by side' || echo FAIL)"
exit $fail
