#!/usr/bin/env bash
# The street life swap (docs/plans/street-life-rebuild.md): run ONLY after the user's own yes, once run.sh says ALL DONE,
# check-release.sh passed and the runbook's checks are read, with nothing reading D:'s tiles or leaves.
#   bash swap.sh copy     # 1. E:'s staging onto D: as *.newSL, while games still run on the old folders (~36 min)
#   bash swap.sh swap     # 2. the renames (seconds): every replaced folder or file kept as *.preSL, nothing deleted
#   bash swap.sh back     # the way back: the same renames reversed (seconds)
# Restartable: copy starts each target from empty; swap and back check every name first and stop before renaming
# anything if one is already taken.
set -euo pipefail
D=D:/UnitSportSwitzerland B4=D:/UnitSportSwitzerland/test_b3/b4 T=D:/UnitSportSwitzerland/terrain_chunks_temp
S=${S:-E:/UnitSportSwitzerland/rebuild-street}
TEMP_ENTRIES=(roads_raw parking_raw osm_overlay.tsv osm_nodes.tsv osm_overlay_report.txt street_names.tsv)
say() { echo "$(date '+%F %T') swap: $*" | tee -a "$S/logs/progress.log"; }
nothing_reads_d() {
  # a Godot or a dotnet whose command line names D:'s tiles or leaves (the guard's runs, the user's game, probes)
  local who
  who=$(powershell -NoProfile -c "Get-CimInstance Win32_Process | ? { \$_.CommandLine -match 'UnitSportSwitzerland[/\\\\](terrain_chunks|test_b3)' -and \$_.Name -match 'godot|UnitSport|dotnet' } | % { \"\$(\$_.ProcessId) \$(\$_.Name)\" }")
  [ -z "$who" ] || { say "not now: these read D: ($who)"; exit 1; }
  pgrep -f "godot" > /dev/null 2>&1 && { say "not now: a Godot is running (check it does not read D:, then rerun)"; exit 1; } || true
}
case ${1:-} in
  copy)
    grep -q "ALL DONE" "$S/logs/progress.log" || { say "run.sh is not finished"; exit 1; }
    rm -rf "${D:?}/terrain_chunks.newSL" "$D/terrain_chunks.newSL_temp" "$B4/terrain_chunks_cube.newSL" "$B4/terrain_chunks_cube.newSL_temp"
    cp -r "$S/flat" "$D/terrain_chunks.newSL"
    mkdir -p "$D/terrain_chunks.newSL_temp"
    for e in "${TEMP_ENTRIES[@]}"; do [ -e "$S/flat_temp/$e" ] && cp -r "$S/flat_temp/$e" "$D/terrain_chunks.newSL_temp/"; done
    cp -r "$S/cube" "$B4/terrain_chunks_cube.newSL"
    cp -r "$S/cube_temp" "$B4/terrain_chunks_cube.newSL_temp"
    touch "$S/logs/copy.done"; say "copied onto D: as *.newSL" ;;
  swap)
    [ -f "$S/logs/copy.done" ] || { say "copy first"; exit 1; }
    nothing_reads_d
    for x in "$D/terrain_chunks.preSL" "$B4/terrain_chunks_cube.preSL" "$B4/terrain_chunks_cube_temp.preSL"; do [ -e "$x" ] && { say "$x exists already"; exit 1; }; done
    for e in "${TEMP_ENTRIES[@]}"; do [ -e "$T/$e.preSL" ] && { say "$T/$e.preSL exists already"; exit 1; }; done
    mv "$D/terrain_chunks" "$D/terrain_chunks.preSL"; mv "$D/terrain_chunks.newSL" "$D/terrain_chunks"
    for e in "${TEMP_ENTRIES[@]}"; do
      [ -e "$D/terrain_chunks.newSL_temp/$e" ] || continue
      [ -e "$T/$e" ] && mv "$T/$e" "$T/$e.preSL"
      mv "$D/terrain_chunks.newSL_temp/$e" "$T/$e"
    done
    mv "$B4/terrain_chunks_cube" "$B4/terrain_chunks_cube.preSL"; mv "$B4/terrain_chunks_cube.newSL" "$B4/terrain_chunks_cube"
    mv "$B4/terrain_chunks_cube_temp" "$B4/terrain_chunks_cube_temp.preSL"; mv "$B4/terrain_chunks_cube.newSL_temp" "$B4/terrain_chunks_cube_temp"
    say "swapped: the old ones are *.preSL; the way back is 'swap.sh back'" ;;
  back)
    nothing_reads_d
    [ -e "$D/terrain_chunks.preSL" ] || { say "no terrain_chunks.preSL: nothing to go back to"; exit 1; }
    for x in "$D/terrain_chunks.newSL" "$B4/terrain_chunks_cube.newSL"; do [ -e "$x" ] && { say "$x exists: remove it first"; exit 1; }; done
    mv "$D/terrain_chunks" "$D/terrain_chunks.newSL"; mv "$D/terrain_chunks.preSL" "$D/terrain_chunks"
    mkdir -p "$D/terrain_chunks.newSL_temp"
    for e in "${TEMP_ENTRIES[@]}"; do
      [ -e "$T/$e.preSL" ] || continue
      mv "$T/$e" "$D/terrain_chunks.newSL_temp/$e"; mv "$T/$e.preSL" "$T/$e"
    done
    # street_names.tsv had no older copy: it goes back out of the temp
    [ -e "$T/street_names.tsv" ] && [ ! -e "$D/terrain_chunks.newSL_temp/street_names.tsv" ] && mv "$T/street_names.tsv" "$D/terrain_chunks.newSL_temp/"
    mv "$B4/terrain_chunks_cube" "$B4/terrain_chunks_cube.newSL"; mv "$B4/terrain_chunks_cube.preSL" "$B4/terrain_chunks_cube"
    mv "$B4/terrain_chunks_cube_temp" "$B4/terrain_chunks_cube.newSL_temp"; mv "$B4/terrain_chunks_cube_temp.preSL" "$B4/terrain_chunks_cube_temp"
    say "back to before the swap: the new ones are *.newSL again" ;;
  *) echo "swap.sh copy | swap | back"; exit 2 ;;
esac
