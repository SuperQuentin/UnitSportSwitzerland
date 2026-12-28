#!/usr/bin/env bash
# Check 4 of docs/plans/street-life-rebuild.md: today's folders against the staged ones, with the same build of main, on
# earth, one launch per folder set (2 launches; the flat map is not rebuilt, #2905), every spot in each launch (the queue's "at E,N" lines move the camera).
#   W=<main worktree, game built> bash check-pictures.sh
# Cartoon, 2027-07-15 11:00, no occasion. Pictures in $S/check-pictures/<today|staged>/<spot>-<n>.png.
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
# spot E,N [yaw yaw] (Godot yaw: -B looks at bearing B; north and south when none are given)
# mermillod: Carouge, Avenue Cardinal-Mermillod 36-40 (EGID 2034817), nine storeys with windows since #3105, a grey cube before
SPOTS=("carouge 2499851,1115696" "hermance 2507835,1128637" "saillon 2580411,1113466" "gy 2508630,1122842" "servette 2499040,1118960" "coinsins 2509640,1140130"
  "mermillod 2499990,1115752 -139 -110")
queue() {   # queue <out dir>
  printf '/time set 11:00\n'
  for s in "${SPOTS[@]}"; do
    local name at y1 y2
    read -r name at y1 y2 <<< "$s"
    echo "at $at"
    local pitch=-3; [ -n "$y1" ] && pitch=8   # a spot with its own headings looks up at a tall front
    echo "0,g1.7,0,$pitch,${y1:-0},20,$1/$name-1.png"
    echo "0,g1.7,0,$pitch,${y2:--180},8,$1/$name-2.png"
  done
  echo quit
}
read -r _ FIRST _ <<< "${SPOTS[0]}"
GUARD_WHAT="street life rebuild: pictures today vs staged (2 launches, ~6 min each)" guard_lock 21600 2700 || { echo "no slot"; exit 1; }
fail=0
for set in today staged; do
  if [ $set = today ]; then cube=$D/test_b3/b4/terrain_chunks_cube; else cube=$S/cube; fi
  out=$O/$set; mkdir -p "$out"; rm -f "$out"/*.png
  q=$O/$set.queue; queue "$out" > "$q"
  guard_run 2400 "$O/$set.log" "$G" --resolution 1600x900 --audio-driver Dummy --path "$W" -- --chunks "$D/terrain_chunks" \
    --at "$FIRST" --origin "$FIRST" --frame earth --leaves "$cube" --nohud --style cartoon --date 2027-07-15 --time 11 --occasion none --weather clear \
    --rings 2 --walkers 120 --traffic 35 --detail high --render-scale 1 --aa fxaa --title "rebuild $set" --shot-queue "$q" < /dev/null
  rc=$?; n=$(ls "$out"/*.png 2>/dev/null | wc -l)
  echo "[pictures] $set: rc $rc, $n of $(( ${#SPOTS[@]} * 2 )) pictures"
  [ "$n" = $(( ${#SPOTS[@]} * 2 )) ] || fail=1
done
guard_unlock
echo "[pictures] RESULT $([ $fail = 0 ] && echo 'pass: look at them side by side' || echo FAIL)"
exit $fail
