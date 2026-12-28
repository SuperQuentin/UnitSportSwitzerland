#!/usr/bin/env bash
# The street life rebuild (docs/plans/street-life-rebuild.md), staged on E:. Run ONLY after the user's own yes, passed on
# by the coordinator of #2250. Writes nothing to D: (reads its sources and copies today's folders from it).
#
#   W=<main worktree> bash run.sh            # every unfinished step, in order; again = resume
#   SHORT=1 ...                              # the shorter way: buildings, addresses and classes only (no road steps)
#   FROM=C4 ...                              # redo that step and every later one
#   AUTO_RESUME=1 ...                        # after a stop for a game, wait for its end and go on by itself
#   BLOCKS=4 ...                             # blocks of the leaf network at once (#2905); fewer run while memory is short
#
# It builds the leaves only (#2905). The flat map is about to be retired, so its live tiles stay as they are: the few flat
# files copied here are an input of the leaf steps (the places, ages, addresses and classes), never swapped.
#
# Restartable: a step that ends with exit 0 leaves logs/<step>.done and is skipped next time; a step that was stopped (a
# game, a restart of the PC, a kill) starts over, and each step starts from its own inputs (the network from roads_raw,
# the copies from an emptied target), so a step run twice gives the same files.
# Stops cleanly when the user starts a video game (the gaming guard's state file, as tools/gaming-guard/wait.sh reads
# it): the running step's process tree is ended by its own PID, nothing is marked done, exit 75.
set -uo pipefail

W=${W:?W=<a worktree of main with the merged pieces, TerrainPreprocessor and RoadGen built -c Release>}
D=D:/UnitSportSwitzerland
S=${S:-E:/UnitSportSwitzerland/rebuild-street}
NEW=$S/flat NEWT=$S/flat_temp CNEW=$S/cube CNEWT=$S/cube_temp GDB=$S/gdb LOGS=$S/logs
TP="dotnet $W/tools/TerrainPreprocessor/bin/Release/net8.0/TerrainPreprocessor.dll"
GPKG=$D/data/tlm3d/SWISSTLM3D_2026_LV95_LN02.gpkg
PBF=$D/data/osm/switzerland-latest.osm.pbf
GWR=$D/data/gwr/data.sqlite
BOX=2494000,1108000,2588000,1163000   # B4's 825 tiles (tools/regions/d2-server.tiles)
STATE="${GAMING_GUARD_DIR:-$HOME/.unitsport-gaming-guard}/state"
mkdir -p "$LOGS"
# E: is shared by every session: the run needs ~10 GB of its own and stops below 25 GB free, at the start and before each step
e_free_gb() { df -BG --output=avail E:/ | tail -1 | tr -dc 0-9; }
powershell -NoProfile -c "(Get-Process -Id $(cat /proc/$$/winpid)).PriorityClass='BelowNormal'" >/dev/null 2>&1

say() { echo "$(date '+%F %T') $*" | tee -a "$LOGS/progress.log"; }
playing() {
  local k v beat=0 game=
  while IFS='=' read -r k v; do case $k in beat) beat=${v%%.*} ;; game) game=$v ;; esac; done 2>/dev/null < "$STATE"
  [ -n "$game" ] && [ $(( $(date +%s) - beat )) -le 60 ]
}
# C4, the leaf network (11 GB at its peak), holds one heavy-run slot of the machine's test guard (tools/lib/guard.sh) while it runs,
# so no other session's run starts into its memory: guard_lock, not guard_run (whose 10,240 MB cap is below that peak). The slot
# is taken before the RAM wait and let go when the step ends, stops or waits for a game, and after 30 min of waiting for RAM
# within it (then queued for again, behind the others): an idle slot is kept from everyone, and past its 4 h hold the guard
# would give it away while C4 still thought it held it.
HEAVY=" C4 "
source "$W/tools/lib/guard.sh"
trap guard_unlock EXIT
free_gb() { powershell -NoProfile -c "[math]::Floor((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory/1MB)"; }
# copy_dir <from> <to> <robocopy's files and flags>: eight files at a time (3.5 times cp from D: to E:); robocopy's codes under 8 are successes
copy_dir() { MSYS_NO_PATHCONV=1 robocopy "$(cygpath -w "$1")" "$(cygpath -w "$2")" "${@:3}" /MT:8 /R:2 /W:5 /NFL /NDL /NP; [ $? -lt 8 ]; }
export -f copy_dir
# the newest flight of each swissBUILDINGS3D sheet (as tools/lib/cube-nas-chain.sh picks them)
sheets() {
  ls "$D"/data/buildings3d/swissbuildings3d_3_0_*.gdb.zip | sort |
    awk '{ k = $0; sub(/.*swissbuildings3d_3_0_[0-9]+_/, "", k); last[k] = $0 } END { for (k in last) print last[k] }' | sort |
    while read -r z; do printf -- '--buildings-gdb %s ' "$z"; done
}

ORDER=(F1 C1 F2 F3 F4 F5 C2 C3 C4 C5 C6 X1)
# SELFTEST=1 (with S= a scratch folder and GAMING_GUARD_DIR= a fake guard): one step, T1, that only waits, to test the stops
[ -n "${SELFTEST:-}" ] && ORDER=(T1)
[ -n "${SHORT:-}" ] && ORDER=(F1 C1 F4 F5 C2 C3)
if [ -n "${FROM:-}" ]; then
  hit=0; for s in "${ORDER[@]}"; do [ "$s" = "$FROM" ] && hit=1; [ $hit = 1 ] && rm -f "$LOGS/$s.done"; done
  [ $hit = 1 ] || { say "FROM=$FROM is not a step of this run (${ORDER[*]})"; exit 2; }
fi

# step <name> <GB of free RAM it needs> <command...>
step() {
  local name=$1 need=$2 held=0 since=0; shift 2
  [ -f "$LOGS/$name.done" ] && { say "$name: done earlier"; return 0; }
  [ "$(e_free_gb)" -ge 25 ] || { say "$name: STOPPED, E: has $(e_free_gb) GB free (25 GB needed); free space and rerun"; exit 1; }
  while :; do
    if playing; then
      [ -n "${AUTO_RESUME:-}" ] || { say "$name: not started, a video game is running; rerun to resume"; exit 75; }
      [ $held = 1 ] && { guard_unlock; held=0; }
      say "$name: waiting for the video game to end"; bash "$W/tools/gaming-guard/wait.sh" > /dev/null
      continue
    fi
    if [ $held = 0 ] && [[ $HEAVY == *" $name "* ]]; then
      say "$name: waiting for a heavy-run slot (bash $W/tools/lib/guard.sh status)"
      GUARD_WHAT="street life rebuild $name, the leaf network (~40 min, 11 GB peak)" guard_lock 43200 14400 \
        || { say "$name: STOPPED, no heavy-run slot within 12 h; rerun"; exit 1; }
      held=1 since=$(date +%s); say "$name: holds heavy-run slot $GUARD_SLOT"
      continue
    fi
    local free; free=$(free_gb)
    [ "${free:-0}" -ge "$need" ] && break
    if [ $held = 1 ] && [ $(( $(date +%s) - since )) -ge 1800 ]; then
      say "$name: still not $need GB of free RAM ($free GB) after 30 min in the slot: slot given back, queueing again"
      guard_unlock; held=0
      continue
    fi
    say "$name: waiting for $need GB of free RAM ($free GB free)"; sleep 60
  done
  say "$name start (E: $(e_free_gb) GB free): $*"
  bash -c "$*" > "$LOGS/$name.log" 2>&1 &
  local pid=$! winpid peak=0 m rc
  winpid=$(cat /proc/$pid/winpid 2>/dev/null)
  while kill -0 $pid 2>/dev/null; do
    if playing; then
      # end the step's whole process tree, by its own PID only
      taskkill //T //F //PID "$winpid" > /dev/null 2>&1; wait $pid 2>/dev/null
      guard_unlock
      say "$name: STOPPED for a video game (nothing marked done; it starts over on the next run)"
      if [ -n "${AUTO_RESUME:-}" ]; then bash "$W/tools/gaming-guard/wait.sh" > /dev/null; step "$name" "$need" "$@"; return; fi
      exit 75
    fi
    # the peak working set of the step's process tree (its largest process), sampled every 10 s
    m=$(powershell -NoProfile -c "\$p=Get-CimInstance Win32_Process; \$k=@($winpid); do { \$n=\$k.Count; \$k=@(\$k + (\$p | ? { \$k -contains \$_.ParentProcessId } | % ProcessId) | select -Unique) } while (\$k.Count -gt \$n); [math]::Floor(((\$p | ? { \$k -contains \$_.ProcessId } | measure WorkingSetSize -Max).Maximum)/1MB)" 2>/dev/null)
    [ "${m:-0}" -gt "$peak" ] 2>/dev/null && peak=$m
    sleep 10
  done
  wait $pid; rc=$?
  # a game starting caps project work at 6 GB at once, and a step above that can end before the loop above looks
  if [ $rc != 0 ]; then
    sleep 2
    if playing; then
      guard_unlock
      say "$name: ended by a video game's memory limit (exit $rc; nothing marked done)"
      [ -n "${AUTO_RESUME:-}" ] || exit 75
      bash "$W/tools/gaming-guard/wait.sh" > /dev/null; step "$name" "$need" "$@"; return
    fi
  fi
  guard_unlock
  say "$name exit $rc, peak ${peak} MB, E: $(e_free_gb) GB free"
  [ $rc = 0 ] || { say "STOPPED at $name (exit $rc): read $LOGS/$name.log, fix, rerun"; exit $rc; }
  touch "$LOGS/$name.done"
}

[ "$(e_free_gb)" -ge 25 ] || { say "not started: E: has $(e_free_gb) GB free, 25 GB needed"; exit 1; }
say "run from $(git -C "$W" rev-parse --short HEAD) (${SHORT:+short, }steps ${ORDER[*]})"
for s in "${ORDER[@]}"; do
  case $s in
    # the copies start from an emptied target, so a copy stopped halfway is redone whole
    # of the flat tiles only what a later step reads: manifest and places (F2-F5), ground .terrc (F2), buildings and addresses (F4, F5, C2);
    # of their temp the .tsv files C4 reads beside the overlay
    F1) step F1 2 "rm -rf '${NEW:?}' '${NEWT:?}' && copy_dir $D/terrain_chunks '$NEW' '*.json' '*.terrc' '*.bldg' '*.adr' && copy_dir $D/terrain_chunks_temp '$NEWT' '*.tsv'" ;;
    C1) step C1 2 "rm -rf '${CNEW:?}' '${CNEWT:?}' && copy_dir $D/test_b3/b4/terrain_chunks_cube '$CNEW' /E && copy_dir $D/test_b3/b4/terrain_chunks_cube_temp '$CNEWT' /E" ;;
    F2) step F2 4 "DOTNET_GCHeapHardLimit=0x80000000 $TP --out '$NEW' --temp '$NEWT' --tlm '$GPKG' --osm-overlay '$PBF'" ;;
    # the official street names (#2776) alone: --cube-sources into a scratch temp, without the OSM extract (pointed at the
    # real temp it would rewrite tram_stops.tsv and rail_stations.tsv too), then beside the overlay, where the leaf
    # network (--osm) reads it
    F3) step F3 4 "rm -rf '${S:?}/names_temp' && $TP --cube-sources --cube-out '$CNEW' --tlm '$GPKG' --cube-temp '$S/names_temp' && cp '$S/names_temp/street_names.tsv' '$NEWT/street_names.tsv'" ;;
    F4) step F4 2 "$TP --addresses --gwr '$GWR' --out '$NEW'" ;;
    F5) step F5 2 "$TP --building-years --gwr '$GWR' --out '$NEW'" ;;
    C2) step C2 6 "$TP --cube-buildings --cube-out '$CNEW' $(sheets) --gwr '$GWR' --settlement-tiles '$NEW' --temp '$GDB' --cube-box $BOX" ;;
    C3) step C3 2 "$TP --cube-addresses --cube-out '$CNEW' --gwr '$GWR' --cube-box $BOX" ;;
    # read when C4's turn comes, so they can be set while the run goes on (bash must not have this file changed under it):
    # $S/c4.hold (wait while it exists: a check that must pass first), $S/c4.need (GB of free RAM, else 12), $S/c4.env
    # (environment for the tool, e.g. DOTNET_gcServer=0 DOTNET_GCConserveMemory=7), $S/c4.blocks (else BLOCKS or 4)
    C4) told=0; while [ -e "$S/c4.hold" ]; do [ $told = 1 ] || say "C4: held until $S/c4.hold is removed ($(cat "$S/c4.hold"))"; told=1; sleep 30; done
        step C4 "$(cat "$S/c4.need" 2>/dev/null || echo 12)" "$(cat "$S/c4.env" 2>/dev/null) $TP --cube-network --cube-out '$CNEW' --cube-temp '$CNEWT' --osm '$NEWT' --block 8 --blocks-parallel $(cat "$S/c4.blocks" 2>/dev/null || echo ${BLOCKS:-4})" ;;
    C5) step C5 4 "$TP --cube-cover-network --cube-out '$CNEW'" ;;
    C6) step C6 4 "$TP --cube-trees --cube-out '$CNEW' --tlm '$GPKG'" ;;
    # the names read by the road stage ("no street_names.tsv" would mean guessed names again); every section of every leaf is
    # read back by the runbook's compare
    T1) step T1 0 "${T1CMD:-sleep 600}" ;;
    X1) step X1 2 "grep 'official street names (#2771): [0-9,]* named lines' '$LOGS/C4.log'" ;;
  esac
done
# #3105: the merged solids told by the largest building in them (0 for a town would mean the record rule did not run)
[ -f "$LOGS/C2.log" ] && say "C2: $(grep -o '[0-9]* told by a larger building in them' "$LOGS/C2.log" | awk '{n += $1} END {print n + 0}') solids told by a larger building in them ($(grep -c 'told by a larger building' "$LOGS/C2.log") lines)"
[ -f "$LOGS/C2.log" ] && say "C2: $(grep -o '[0-9,]* kept old by a house from before 1919' "$LOGS/C2.log" | tr -d , | awk '{n += $1} END {print n + 0}') solids kept old by a house from before 1919 under them (#3151); place size: $(grep -o '[0-9,]* of [0-9,]* city cells under' "$LOGS/C2.log" | tr -d , | awk '{a += $1; b += $3} END {print a + 0 " of " b + 0}') city cells in small places read as villages (#3141)"
say "ALL DONE${SHORT:+ (short)}: next, compare, check-release.sh and the other checks of the runbook, then swap.sh after the user's yes"
