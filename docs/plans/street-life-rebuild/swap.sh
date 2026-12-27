#!/usr/bin/env bash
# The street life swap (docs/plans/street-life-rebuild.md): run ONLY after the user's own yes, once run.sh says ALL DONE,
# check-release.sh passed and the runbook's checks are read, with nothing reading D:'s tiles or leaves.
#   bash swap.sh copy     # 1. E:'s staging onto D: as *.newSL, while games still run on the old folders (a minute or two)
#   bash swap.sh swap     # 2. the renames (seconds): every replaced folder or file kept as *.preSL, nothing deleted
#   bash swap.sh back     # the way back: the same renames reversed (seconds)
# Restartable: copy starts each target from empty; swap and back check every name first and stop before renaming
# anything if one is already taken.
set -euo pipefail
B4=D:/UnitSportSwitzerland/test_b3/b4   # the leaves only: the flat map keeps its tiles until it is retired (#2905)
S=${S:-E:/UnitSportSwitzerland/rebuild-street}
say() { echo "$(date '+%F %T') swap: $*" | tee -a "$S/logs/progress.log"; }
nothing_reads_d() {
  # a Godot or a dotnet whose command line names D:'s tiles or leaves (the guard's runs, the user's game, probes)
  local who
  who=$(powershell -NoProfile -c "Get-CimInstance Win32_Process | ? { \$_.CommandLine -match 'UnitSportSwitzerland[/\\\\](terrain_chunks|test_b3)' -and \$_.Name -match 'godot|UnitSport|dotnet' } | % { \"\$(\$_.ProcessId) \$(\$_.Name)\" }")
  [ -z "$who" ] || { say "not now: these read D: ($who)"; exit 1; }
  # any other Godot too: a playtest scenario or a check reads B4's leaves by its built-in path, which its command line does not name
  # (Git Bash has no pgrep: a Windows process query)
  who=$(powershell -NoProfile -c "Get-CimInstance Win32_Process | ? { \$_.Name -match 'godot' } | % { \"\$(\$_.ProcessId) \$(\$_.Name)\" }")
  [ -z "$who" ] || { say "not now: a Godot is running, check it does not read D:, then rerun ($who)"; exit 1; }
}
case ${1:-} in
  copy)
    grep -q "ALL DONE" "$S/logs/progress.log" || { say "run.sh is not finished"; exit 1; }
    rm -rf "$B4/terrain_chunks_cube.newSL" "$B4/terrain_chunks_cube.newSL_temp"
    cp -r "$S/cube" "$B4/terrain_chunks_cube.newSL"
    cp -r "$S/cube_temp" "$B4/terrain_chunks_cube.newSL_temp"
    touch "$S/logs/copy.done"; say "copied onto D: as *.newSL" ;;
  swap)
    [ -f "$S/logs/copy.done" ] || { say "copy first"; exit 1; }
    nothing_reads_d
    for x in "$B4/terrain_chunks_cube.preSL" "$B4/terrain_chunks_cube_temp.preSL"; do [ -e "$x" ] && { say "$x exists already"; exit 1; }; done
    mv "$B4/terrain_chunks_cube" "$B4/terrain_chunks_cube.preSL"; mv "$B4/terrain_chunks_cube.newSL" "$B4/terrain_chunks_cube"
    mv "$B4/terrain_chunks_cube_temp" "$B4/terrain_chunks_cube_temp.preSL"; mv "$B4/terrain_chunks_cube.newSL_temp" "$B4/terrain_chunks_cube_temp"
    say "swapped: the old ones are *.preSL; the way back is 'swap.sh back'" ;;
  back)
    nothing_reads_d
    [ -e "$B4/terrain_chunks_cube.preSL" ] || { say "no terrain_chunks_cube.preSL: nothing to go back to"; exit 1; }
    for x in "$B4/terrain_chunks_cube.newSL" "$B4/terrain_chunks_cube.newSL_temp"; do [ -e "$x" ] && { say "$x exists: remove it first"; exit 1; }; done
    mv "$B4/terrain_chunks_cube" "$B4/terrain_chunks_cube.newSL"; mv "$B4/terrain_chunks_cube.preSL" "$B4/terrain_chunks_cube"
    mv "$B4/terrain_chunks_cube_temp" "$B4/terrain_chunks_cube.newSL_temp"; mv "$B4/terrain_chunks_cube_temp.preSL" "$B4/terrain_chunks_cube_temp"
    say "back to before the swap: the new ones are *.newSL again" ;;
  *) echo "swap.sh copy | swap | back"; exit 2 ;;
esac
