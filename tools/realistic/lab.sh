#!/usr/bin/env bash
# The look lab (#2729, docs/notes/styles/look-lab.md): one game kept open on a --shot-queue file, so shaders, light
# numbers and places change without another launch. Runs through the machine's guard as one heavy run.
#
#   tools/realistic/lab.sh <dir> [first queue file]
#   tools/realistic/ask.py <dir> <line...>      queue lines while it runs (/style reload <checkout>, /look ..., shots)
#
# <dir>/queue.txt is the queue, <dir>/lab.log the game's log, <dir>/OPEN exists while the game takes lines. It ends on
# "quit", on MINUTES (45), or IDLE minutes (12) with no new line, so it never keeps the slot for nothing.
# No traffic or walkers by default: their network took 6.5 minutes of a real place's run (PLAYER="--walkers 60 --traffic 20 ..." for them).
# Env: STYLE (real+), METHOD (forward_plus; mobile for Realistic-), AT (E,N or lat,lon), CHUNKS, LEAVES, SIZE, RINGS, PLAYER, ARGS, GODOT.
set -uo pipefail
cd "$(dirname "$0")/../.."
. tools/lib/guard.sh
dir=${1:?usage: tools/realistic/lab.sh <dir> [first queue file]}
mkdir -p "$dir"
q=$dir/queue.txt
[ -n "${2:-}" ] && cp "$2" "$q"
[ -f "$q" ] || : > "$q"
STYLE=${STYLE:-real+} METHOD=${METHOD:-forward_plus} AT=${AT:-2583250,1113250}
CHUNKS=${CHUNKS:-D:/UnitSportSwitzerland/terrain_chunks} LEAVES=${LEAVES:-E:/UnitSportSwitzerland/scratch/realistic/leaves}
PLAYER=${PLAYER:---walkers 0 --traffic 0 --detail high --render-scale 1}
MINUTES=${MINUTES:-45} IDLE=${IDLE:-12}
export GUARD_NEED_MB=${GUARD_NEED_MB:-5000}
export GUARD_WHAT=${GUARD_WHAT:-"realistic look lab: many pictures in one launch (at most $MINUTES min)"}
if [ -z "${GODOT:-}" ] && _guard_windows; then
  for g in "$(cygpath -u "${LOCALAPPDATA:-}" 2>/dev/null)"/Microsoft/WinGet/Packages/GodotEngine.GodotEngine.Mono_*/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe \
           /c/ProgramData/chocolatey/lib/godot-mono/tools/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe; do
    [ -f "$g" ] && { GODOT=$g; break; }
  done
fi
GODOT=${GODOT:-godot}
# every asset imported? (by name: a .import file committed from a machine that never imported it holds no path)
missing() {
  { ls .godot/imported 2>/dev/null | sed 's/-[0-9a-f]\{32\}\..*//' | sort -u; echo ==; git ls-files 'assets/realistic/*.import' | sed 's,.*/,,;s/\.import$//'; } |
    awk '$0=="=="{n=1;next} !n{have[$0]=1;next} !($0 in have)'
}
for try in 1 2 3; do
  [ -z "$(missing)" ] && break
  [ $try = 3 ] && { echo "[lab] not imported: $(missing | tr '\n' ' ')"; exit 2; }
  echo "[lab] $(missing | wc -l) assets to import"; bash tools/realistic/import.sh "$dir/import.log"
done
# a picture whose folder is missing is lost, after minutes of loading
grep -o '[A-Za-z]:/[^ ]*\.png' "$q" | sed 's,/[^/]*$,,' | sort -u | while read -r d; do mkdir -p "$d"; done
guard_test_userdata "$dir/userdata" || exit 2
guard_lock "${WAIT:-28800}" $((MINUTES * 60 + 300)) || { echo "[lab] no slot"; exit 1; }
idle_pid=
trap '[ -n "$idle_pid" ] && kill "$idle_pid" 2>/dev/null; rm -f "$dir/OPEN"; guard_unlock' EXIT
dll=.godot/mono/temp/bin/Debug/UnitSportSwitzerland.dll
[ "$dll" -nt src/Styles/LookLab.cs ] || { echo "[lab] build first: tools/build.sh"; exit 2; }
date > "$dir/OPEN"
# ends the queue itself: no new line for IDLE minutes, or two minutes short of the hold
( start=$(date +%s)
  while sleep 10; do
    now=$(date +%s) last=$(stat -c %Y "$q")
    [ $((now - start)) -gt 480 ] && [ $((now - last)) -gt $((IDLE * 60)) ] && { echo quit >> "$q"; break; }
    [ $((now - start)) -gt $((MINUTES * 60 - 120)) ] && { echo quit >> "$q"; break; }
  done ) &
idle_pid=$!
guard_run $((MINUTES * 60)) "$dir/lab.log" "$GODOT" --rendering-method "$METHOD" --resolution "${SIZE:-1600x900}" --audio-driver Dummy --path . -- \
  --chunks "$CHUNKS" --leaves "$LEAVES" --frame earth --at "$AT" --origin "$AT" --nohud --style "$STYLE" \
  --date 2027-07-15 --time 11 --sun real --occasion none --weather clear --rings "${RINGS:-3}" --shot-wait "${SHOT_WAIT:-300}" $PLAYER --title "realistic look lab" \
  ${ARGS:-} --shot-queue "$q" < /dev/null
rc=$?
echo "[lab] ended ($rc)"
exit $rc
