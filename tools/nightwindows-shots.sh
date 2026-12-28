#!/usr/bin/env bash
# Night windows (#3284): the same street and the same city from above at 21:45 (dusk), 23 and 1 h on the real sun, one launch per place, for a
# before/after pair (run it once from a checkout without the change, once with). --sun real: the fixed day screenshot runs
# take by default sets at 18 h, so its evening hours would all be deep night. Cartoon, summer date, no occasions.
#   tools/nightwindows-shots.sh <out_dir> [place ...]      places: paquis servette lignon nyon (default: all)
set -uo pipefail
cd "$(dirname "$0")/.."
. tools/lib/guard.sh
out=${1:?usage: tools/nightwindows-shots.sh <out_dir> [place ...]}
shift
CHUNKS=${CHUNKS:-D:/UnitSportSwitzerland/terrain_chunks}
LEAVES=${LEAVES:-D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube}
SETTLE=${SETTLE:-15}
SIZE=${SIZE:-1600x900}
export GUARD_NEED_MB=${GUARD_NEED_MB:-5000}
export GUARD_WHAT=${GUARD_WHAT:-"#3284 night windows: a street and the city from above at 21:45, 23 and 1 h, real sun (~4 min a place, 5 GB)"}
if [ -z "${GODOT:-}" ] && _guard_windows; then
  for g in "$(cygpath -u "${LOCALAPPDATA:-}" 2>/dev/null)"/Microsoft/WinGet/Packages/GodotEngine.GodotEngine.Mono_*/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe \
           /c/ProgramData/chocolatey/lib/godot-mono/tools/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe; do
    [ -f "$g" ] && { GODOT=$g; break; }
  done
fi
GODOT=${GODOT:-godot}

# name  E,N  yaw  (street view at 1.7 m, then 90 m up looking down 12 degrees the same way)
PLACES="
paquis    2500465,1118723   -23   Geneva Paquis: homes left, the office block right (r7's wall of light)
servette  2499452,1118551    70   Geneva, Rue de la Servette: shops under flats
lignon    2496267,1117554   134   Vernier, Le Lignon estate
nyon      2507756,1137463    66   Nyon old town
"
mkdir -p "$out"
guard_test_userdata "$out/userdata"
want=" $* "
while read -r name at yaw rest; do
  [ -z "$name" ] && continue
  [ $# -gt 0 ] && [[ "$want" != *" $name "* ]] && continue
  q="$out/$name.queue"; : > "$q"
  for h in 21:45 23:00 01:00; do
    echo "/time set $h" >> "$q"
    echo "0,g1.7,0,-3,$yaw,$SETTLE,$out/$name-${h%%:*}h.png" >> "$q"
    echo "0,g90,0,-12,$yaw,$SETTLE,$out/$name-${h%%:*}h-high.png" >> "$q"
  done
  echo quit >> "$q"
  guard_lock 21600 900 || { echo "[nightwin] no heavy-run slot"; exit 1; }
  guard_run 900 "$out/$name.log" "$GODOT" --resolution "$SIZE" --audio-driver Dummy --path . -- \
    --chunks "$CHUNKS" --at "$at" --origin "$at" --frame earth --leaves "$LEAVES" --nohud --style cartoon \
    --date 2027-07-15 --time 23 --sun real --occasion none --weather clear --rings 3 --walkers 60 --traffic 20 --detail high \
    --render-scale 1 --aa fxaa --title "nightwin $name" ${ARGS:-} --shot-queue "$q" < /dev/null
  echo "[nightwin] $name exit $?"
  guard_unlock
done <<< "$PLACES"
