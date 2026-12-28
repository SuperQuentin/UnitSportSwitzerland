#!/usr/bin/env bash
# Before any swap: an older release loads the staged files (docs/plans/street-life-rebuild.md, check 5).
#   REL=<unzipped release folder> bash check-release.sh
# v0.294.0 (Dec 24, has #2726's v2 addresses) must load the staged leaves (and today's flat tiles) without an error: it skips the
# leaf sections 13 and 14 and the road tiles' SNAM. v0.293.0 and older refuse the v2 .adr files, as #2726 says: run it
# with REL=<v0.293.0> EXPECT=refuse to see that refusal in the log, and tell the user.
# Get the release (a 280 MB download: only with the user's OK):
#   gh release download v0.294.0 -R SuperQuentin/UnitSportSwitzerland -p 'UnitSportSwitzerland-v0.294.0-windows.zip' -D E:/UnitSportSwitzerland/releases
#   unzip -q E:/UnitSportSwitzerland/releases/UnitSportSwitzerland-v0.294.0-windows.zip -d E:/UnitSportSwitzerland/releases/v0.294.0
# Reads the staging folders only; a small window (a shot needs the renderer), low priority, scratch user data, one launch per frame and spot through the guard.
set -uo pipefail
S=${S:-E:/UnitSportSwitzerland/rebuild-street}
D=D:/UnitSportSwitzerland
REL=${REL:?REL=<the unzipped release folder, e.g. E:/UnitSportSwitzerland/releases/v0.294.0>}
EXPECT=${EXPECT:-load}
O=$S/check-release/$(basename "$REL"); mkdir -p "$O"
# REL is an unzipped release (its .exe), or a worktree at the release's tag with the game built (project.godot), run by
# Godot with --path: the same code without the download, e.g.
#   git worktree add --detach E:/UnitSportSwitzerland/rebuild-street-v0294 v0.294.0 && (cd there && tools/build.sh UnitSportSwitzerland.csproj)
G="C:/ProgramData/chocolatey/lib/godot-mono/tools/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe"
if [ -f "$REL/project.godot" ]; then EXE=$G; PATHARG=(--path "$REL")
else EXE=$(ls "$REL"/*.exe 2>/dev/null | grep -iv console | head -1); PATHARG=(); fi
[ -n "$EXE" ] || { echo "no game .exe in $REL: download and unzip the release first (see the head of this script)"; exit 3; }
[ -f "$S/logs/X1.done" ] || [ -f "$S/logs/C3.done" ] || { echo "the run is not finished ($S/logs)"; exit 3; }
source C:/Users/Nicolas/git/UnitSportSwitzerland/tools/lib/guard.sh
guard_test_userdata "$O/userdata"
export GUARD_NEED_MB=5000
fail=0
# run <name> <at> <frame flags...>: a shot at the spot, then quit; the log is read for load errors
run() {
  local name=$1 at=$2; shift 2
  local q="$O/$name.queue" log="$O/$name.log"
  printf '/time set 11:00\n0,g1.7,0,-3,0,20,%s\nquit\n' "$O/$name.png" > "$q"
  rm -f "$O/$name.png"
  guard_run 900 "$log" "$EXE" --resolution 640x360 --audio-driver Dummy "${PATHARG[@]}" -- --chunks "$D/terrain_chunks" --at "$at" --origin "$at" "$@" \
    --date 2027-07-15 --time 11 --occasion none --weather clear --traffic 0 --walkers 0 --shot-queue "$q" < /dev/null
  local rc=$? bad
  # Godot's own leak report at quit (RIDs, shaders, pages, resources "at exit") and the NPC talk tally ("refused 0") are not load errors
  bad=$(grep -iE "error|exception|unsupported|unknown version|refus" "$log" | grep -vicE "at exit|never freed|^\[npc-talk\]")
  [ $rc = 137 ] && grep -q "^\[guard\] only .* free" "$log" && echo "[release] $name: the guard stopped it for lack of RAM: rerun it when more is free"
  if [ "$EXPECT" = load ]; then
    if [ $rc = 0 ] && [ -f "$O/$name.png" ] && [ "$bad" = 0 ]; then echo "[release] $name: PASS"
    else echo "[release] $name: FAIL (rc $rc, picture $( [ -f "$O/$name.png" ] && echo yes || echo no ), $bad error lines in $log)"; fail=1; fi
  else
    grep -iE "adr|address" "$log" | grep -iE "version|refus|unsupported" | head -3 | sed "s/^/[release] $name refused: /"
  fi
}
GUARD_WHAT="street life rebuild: $(basename "$REL") loads the staged tiles and leaves (4 small-window launches, ~1-2 min each)" guard_lock 21600 2700 || { echo "no slot"; exit 1; }
for spot in carouge:2499851,1115696 gy:2508630,1122842 saillon:2580411,1113466 hermance:2507835,1128637; do
  run "${spot%%:*}-earth" "${spot#*:}" --frame earth --leaves "$S/cube"
done
guard_unlock
[ "$EXPECT" = load ] && { [ $fail = 0 ] && echo "[release] RESULT pass: $(basename "$REL") loads every staged spot" || echo "[release] RESULT FAIL"; }
exit $fail
