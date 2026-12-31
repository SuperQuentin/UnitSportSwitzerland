#!/usr/bin/env bash
# Pictures of terminals' halls on flat ground, no region and no map (#3467): each a recorded outline with an airport's floors,
# from the street, the apron and in every kind of hall (TerminalWalkCheck's own views). For materials and light; people, bags,
# signs and aircraft are not there: those take the look lab at a real airport.
#
#   tools/realistic/halls.sh <dir> [outline:ICAO ...]     default: gva-t1:LSGG zrh-e:LSZH yxu:CYXU
#
# <dir>/<outline>/*.png and run.log. Env: STYLE (real+), METHOD (forward_plus; mobile for Realistic-), TIME (14), SIZE, ARGS, GODOT.
set -uo pipefail
cd "$(dirname "$0")/../.."
. tools/lib/guard.sh
dir=${1:?usage: tools/realistic/halls.sh <dir> [outline:ICAO ...]}; shift
[ $# -gt 0 ] || set -- gva-t1:LSGG zrh-e:LSZH yxu:CYXU
STYLE=${STYLE:-real+} METHOD=${METHOD:-forward_plus}
if [ -z "${GODOT:-}" ] && _guard_windows; then
  for g in "$(cygpath -u "${LOCALAPPDATA:-}" 2>/dev/null)"/Microsoft/WinGet/Packages/GodotEngine.GodotEngine.Mono_*/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe \
           /c/ProgramData/chocolatey/lib/godot-mono/tools/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe; do
    [ -f "$g" ] && { GODOT=$g; break; }
  done
fi
GODOT=${GODOT:-godot}
mkdir -p "$dir"
guard_test_userdata "$dir/userdata" || exit 2
export GUARD_SMALL=1 GUARD_WHAT=${GUARD_WHAT:-"terminal halls on flat ground, $# launches (~2 min each, 3 GB)"}
guard_lock "${WAIT:-14400}" 900 || { echo "[halls] no slot"; exit 1; }
trap guard_unlock EXIT
bad=0
for one in "$@"; do
  what=${one%%:*} floor=${one#*:}
  mkdir -p "$dir/$what"
  guard_run 280 "$dir/$what/run.log" "$GODOT" --rendering-method "$METHOD" --resolution "${SIZE:-1600x900}" --audio-driver Dummy --path . -- \
    --world flat --terminalcheck "tests/UnitSportSwitzerland.Tests/fixtures/airports/$what.txt" --terminalshots "$dir/$what" --terminalfloor "$floor" \
    --style "$STYLE" --date 2027-07-15 --time "${TIME:-14}" --occasion none --weather clear --nohud --detail high --render-scale 1 --title "terminal halls: $what" ${ARGS:-} < /dev/null
  rc=$?
  echo "[halls] $what: exit $rc, $(ls "$dir/$what"/*.png 2>/dev/null | wc -l) pictures, $(grep -c 'SHADER ERROR\|SCRIPT ERROR\|Unhandled' "$dir/$what/run.log") errors"
  [ $rc = 0 ] || bad=1
done
exit $bad
