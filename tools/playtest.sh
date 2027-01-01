#!/usr/bin/env bash
# The playtest suite (#751, #844; docs/notes/general/playtest.md).
#   tools/playtest.sh [batch] [course] [-- game args]
#                                               build, then play the scenarios on a fixture course (flat by default),
#                                               recorded (--playtest-record): F12 notes what is wrong, End session
#                                               writes test_output/playtest/sessions/<time>/report.md for Claude
#   tools/playtest.sh retest [course]           the same, with only the scenarios due: failed, stale, never played
#   tools/playtest.sh live [course]             the live loop: Claude listens through the MCP server (.mcp.json), /playtest
#   tools/playtest.sh london [retest]           London, Ontario's batch (#2183, src/Playtest/Scenarios/LondonScenarios.cs) on the
#                                               published terrain (CHUNKS=D:/UnitSportSwitzerland/terrain_chunks, London in its
#                                               _cube sibling's regions/london), recorded
#   tools/playtest.sh story [retest]            the main story's prologue (#2659, src/Playtest/Scenarios/StoryScenarios.cs) on a map with
#                                               Bettmeralp and Brig (CHUNKS=E:/UnitSportSwitzerland/data/aletsch/terrain_chunks), recorded, on a
#                                               copy of your settings: your own progress and money stay as they are
#   tools/playtest.sh airport [short|long] [retest]
#                                               the guided airport playtest at Geneva (#3137, src/Playtest/Scenarios/AirportScenarios.cs): short, a
#                                               passenger's way in about 15 minutes; long, all the rest; both without a word. Needs leaves with an airport
#                                               network (LEAVES=E:/UnitSportSwitzerland/scratch/2606/geneva, GLOBE=D:/UnitSportSwitzerland/cube_global);
#                                               recorded, on a copy of your settings
#   tools/playtest.sh pending                   the scenarios due: never played, or their code changed since
#   tools/playtest.sh list                      every scenario with its standing
#   tools/playtest.sh last                      the newest session's folder
#   tools/playtest.sh report [dir]              write a session's report.md again (after a crash; newest session by default)
#   tools/playtest.sh topview [dir] [args]      a session's top view (--from --to --at --around E,N --radius --out --html,
#                                               docs/notes/general/topview.md), newest session by default
#   tools/playtest.sh relaunch <pid> build|nobuild <godot> <args...>
#                                               used by the game itself (Claude's `restart` tool): waits for the game
#                                               to quit, rebuilds, starts it again; not meant to be typed
# Env: GODOT (the Godot executable, see docs/notes/general/godot-exe.md).
set -u
cd "$(dirname "$0")/.."

godot_exe() {
  if [ -n "${GODOT:-}" ]; then echo "$GODOT"; return; fi
  case "$(uname -s)" in
    MINGW* | MSYS* | CYGWIN*)
      for g in "$(cygpath -u "${LOCALAPPDATA:-}" 2>/dev/null)"/Microsoft/WinGet/Packages/GodotEngine.GodotEngine.Mono_*/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe \
               /c/ProgramData/chocolatey/lib/godot-mono/tools/godot_v4.7.2-stable_mono_win64/godot_v4.7.2-stable_mono_win64_console.exe; do
        [ -f "$g" ] && { echo "$g"; return; }
      done ;;
  esac
  echo godot
}

alive() {
  case "$(uname -s)" in
    MINGW* | MSYS* | CYGWIN*) tasklist //FI "PID eq $1" 2>/dev/null | grep -q " $1 " ;;
    *) kill -0 "$1" 2>/dev/null ;;
  esac
}

# the newest recorded session, or the folder given
session() {
  if [ -n "${1:-}" ] && [ "${1#--}" = "$1" ]; then echo "$1"; return; fi
  ls -1d test_output/playtest/sessions/*/ 2>/dev/null | sort | tail -1 | sed 's#/$##'
}

# play: build, then the game on a fixture course; $1 the course (or --), then game args
play() {
  local mode=$1 course=flat
  shift
  if [ $# -gt 0 ] && [ "$1" != -- ]; then course=$1; shift; fi
  [ "${1:-}" = -- ] && shift
  dotnet build UnitSportSwitzerland.csproj -v q -nologo || exit 1
  local flags=(--playtest)
  case $mode in
    batch) flags+=(--playtest-batch --playtest-record)
           echo "Batch playtest on the '$course' course: F12 notes what is wrong, End session in the panel (F10) when done." ;;
    retest) flags+=(--playtest-batch --playtest-record --playtest-retest)
            echo "Retest on the '$course' course: only the scenarios due." ;;
    live) echo "Live playtest on the '$course' course. In Claude Code (in this repo): /playtest" ;;
  esac
  exec "$(godot_exe)" --path . -- --world fixture --chunks "fixture:$course" "${flags[@]}" "$@"
}

mkdir -p test_output/playtest
case "${1:-}" in
  pending | list)
    which=$([ "$1" = list ] && echo all || echo due)
    "$(godot_exe)" --headless --path . -- --playtest-list "$which" 2>&1 | grep -a '^\[playtest-list\]' | sed 's/^\[playtest-list\] //'
    ;;
  last)
    session
    ;;
  report)
    dir=$(session "${2:-}")
    [ -n "$dir" ] || { echo "no recorded session in test_output/playtest/sessions" >&2; exit 1; }
    "$(godot_exe)" --headless --path . -- --playtest-report "$dir" 2>&1 | grep -a '^\[playtest\]'
    ;;
  topview)
    shift
    dir=$(session "${1:-}")
    [ -n "${1:-}" ] && [ "${1#--}" = "$1" ] && shift
    [ -n "$dir" ] || { echo "no recorded session in test_output/playtest/sessions" >&2; exit 1; }
    "$(godot_exe)" --headless --path . -- --topview "$dir" "$@" 2>&1 | grep -a '^\[topview\]'
    ;;
  relaunch)
    pid=$2 build=$3 exe=$4
    shift 4
    # the game quits a moment after asking; give it 30 s
    for _ in $(seq 1 60); do alive "$pid" || break; sleep 0.5; done
    # a game that hangs while exiting would hold the playtest port and keep the new one from listening (#1774):
    # end that one process, by its PID, and wait until it is gone
    if alive "$pid"; then
      echo "$(date +%T) relaunch: game $pid still running after 30 s, ending it" >> test_output/playtest/relaunch.log
      case "$(uname -s)" in
        MINGW* | MSYS* | CYGWIN*) taskkill //PID "$pid" //F > /dev/null 2>&1 ;;
        *) kill -9 "$pid" 2>/dev/null ;;
      esac
      for _ in $(seq 1 20); do alive "$pid" || break; sleep 0.5; done
    fi
    echo "$(date +%T) relaunch: starting $exe $*" >> test_output/playtest/relaunch.log
    if [ "$build" = build ]; then
      dotnet build UnitSportSwitzerland.csproj > test_output/playtest/build.log 2>&1 || echo "Build FAILED" >> test_output/playtest/build.log
    fi
    # detached, so this helper can end
    nohup "$exe" "$@" > test_output/playtest/game.log 2>&1 &
    ;;
  london)
    # every london- scenario in one recorded game, started in Bern (the first scenario jumps to London) on the scenarios' own flags (each relaunches only if its
    # flags differ); `london retest` plays only those due
    CHUNKS=${CHUNKS:-D:/UnitSportSwitzerland/terrain_chunks}
    [ -f "${CHUNKS}_cube/regions/london/cube_manifest.json" ] || {
      echo "no London published beside $CHUNKS: tools/publish-region.sh (docs/notes/tools/region-publish.md)" >&2; exit 1; }
    dotnet build UnitSportSwitzerland.csproj -v q -nologo || exit 1
    flags=(--playtest --playtest-batch --playtest-record --playtest-only london-)
    [ "${2:-}" = retest ] && flags+=(--playtest-retest)
    echo "London playtest: F12 notes what is wrong, End session in the panel (F10) when done."
    exec "$(godot_exe)" --path . -- --chunks "$CHUNKS" --at 46.94800,7.44740 --date 2027-07-15 --time 18 --sun real \
      --occasion none --weather clear "${flags[@]}"
    ;;
  story)
    CHUNKS=${CHUNKS:-E:/UnitSportSwitzerland/data/aletsch/terrain_chunks}
    [ -d "$CHUNKS" ] || { echo "no terrain at $CHUNKS: CHUNKS=<a map with Betten, Bettmeralp and Brig> $0 story" >&2; exit 1; }
    dotnet build UnitSportSwitzerland.csproj -v q -nologo || exit 1
    # a user folder of its own, with the player's settings in it (Windows; elsewhere the player's own folder)
    if [ -n "${APPDATA:-}" ]; then
      own="$APPDATA/Godot/app_userdata/UnitSportSwitzerland" mine="$PWD/test_output/playtest/story-user"
      mkdir -p "$mine/Godot/app_userdata/UnitSportSwitzerland"
      [ -f "$own/settings.json" ] && cp "$own/settings.json" "$mine/Godot/app_userdata/UnitSportSwitzerland/"
      export APPDATA
      APPDATA=$(cygpath -w "$mine")
    fi
    flags=(--playtest --playtest-batch --playtest-record --playtest-only story-)
    [ "${2:-}" = retest ] && flags+=(--playtest-retest)
    echo "The prologue: F12 notes what is wrong, End session in the panel (F10) when done."
    exec "$(godot_exe)" --path . -- --chunks "$CHUNKS" --at 2649140,1135753 --date 2027-07-15 --time 10 --occasion none \
      --story on --adventure-dir res://test_output/playtest/story "${flags[@]}"
    ;;
  airport)
    shift
    only=airport retest=
    for a in "$@"; do
      case "$a" in
        short) only=airport1- ;;
        long) only=airport2- ;;
        retest) retest=1 ;;
        *) echo "airport [short|long] [retest], not $a" >&2; exit 1 ;;
      esac
    done
    # the published Switzerland has no airport network: leaves built with one
    LEAVES=${LEAVES:-E:/UnitSportSwitzerland/scratch/2606/geneva} GLOBE=${GLOBE:-D:/UnitSportSwitzerland/cube_global}
    [ -f "$(find "$LEAVES" -maxdepth 2 -name 'airport_site_LSGG.json' 2>/dev/null | head -1)" ] || {
      echo "no Geneva airport network in $LEAVES: LEAVES=<leaves built with it> $0 airport" >&2; exit 1; }
    [ -d "$GLOBE" ] || { echo "no globe at $GLOBE: GLOBE=<cube_global> $0 airport" >&2; exit 1; }
    dotnet build UnitSportSwitzerland.csproj -v q -nologo || exit 1
    mkdir -p test_output/playtest/airport-nochunks
    # a user folder of its own, with the player's settings in it (Windows; elsewhere the player's own folder)
    if [ -n "${APPDATA:-}" ]; then
      own="$APPDATA/Godot/app_userdata/UnitSportSwitzerland" mine="$PWD/test_output/playtest/airport-user"
      mkdir -p "$mine/Godot/app_userdata/UnitSportSwitzerland"
      [ -f "$own/settings.json" ] && cp "$own/settings.json" "$mine/Godot/app_userdata/UnitSportSwitzerland/"
      export APPDATA
      APPDATA=$(cygpath -w "$mine")
    fi
    flags=(--playtest --playtest-batch --playtest-record --playtest-only "$only")
    [ -n "$retest" ] && flags+=(--playtest-retest)
    echo "The airport: F12 notes what is wrong, End session in the panel (F10) when done."
    exec "$(godot_exe)" --path . -- --frame earth --leaves "$LEAVES" --chunks "$PWD/test_output/playtest/airport-nochunks" --globe "$GLOBE" \
      --at 46.2352,6.1075 --date 2027-07-15 --time 11 --occasion none --weather clear --airtraffic 1 "${flags[@]}"
    ;;
  batch | retest | live)
    mode=$1
    shift
    play "$mode" "$@"
    ;;
  *)
    play batch "$@"
    ;;
esac
