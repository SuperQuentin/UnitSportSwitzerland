#!/usr/bin/env bash
# Self-test of the build lanes (#2700: guard_build in guard.sh, tools/build.sh; no compiler, ~1 min): which command is a
# small build, how many run at a time, and that a build under a heavy slot goes first. The parts run side by side.
# Usage: bash tools/lib/build_lanes_test.sh   -> prints RESULT: ok / RESULT: FAILED
cd "$(dirname "$0")/../.." || exit 1
T=$(mktemp -d) || exit 1
export GUARD_HOLDS_EACH=1 GUARD_USED_S=0 GUARD_OWN=1   # this checkout's guard.sh, not origin/main's (#2700)
export GUARD_GROW_S=0 GUARD_SLOTS=1 GUARD_BEAT=1 GUARD_STALE=20 GUARD_POLL=1 BUILD_NEED_MB=1 BUILD_SMALL_MIN_GB=0 BUILD_SMALL_MB=1 BUILD_SMALL_FLOOR_MB=1
export GAMING_GUARD_DIR=/nonexistent NUMBER_OF_PROCESSORS=16
unset DOTNET_PROCESSOR_COUNT DOTNET_TieredPGO RunAnalyzers EnableNETAnalyzers BUILD_CORES GUARD_LOCK_HELD GUARD_SLOT GUARD_QUEUE_DIR BUILD_LANE UseSharedCompilation MSBUILDDISABLENODEREUSE
check() { if eval "$2"; then echo "ok   $1"; else echo "FAIL $1"; echo "$1" >> "$T/fails"; fi; }
part() { D=$T/$1; mkdir -p "$D"; export D BUILD_LOCK_DIR=$D/build.lock GUARD_LOCK_DIR=$D/heavy.lock; . tools/lib/guard.sh; }

( part which
# 1. the lanes (#2700): which command is a small build
lane() { _guard_build_lane_into "$@"; echo "$_guard_lane"; }
got="$(lane dotnet build tests/UnitSportSwitzerland.Tests -v q) $(lane guard_run 9 test_output/tests/unit.log dotnet build tests/UnitSportSwitzerland.Tests/UnitSportSwitzerland.Tests.csproj) $(lane dotnet publish "$(cygpath -w tools/RoadGen/RoadGen.csproj 2>/dev/null || echo tools/RoadGen/RoadGen.csproj)" -c Release)"
check "tests and tools are small ($got)" '[ "$got" = "small small small" ]'
got="$(lane dotnet build UnitSportSwitzerland.csproj) $(lane guard_run 9 test_output/tests/build.log dotnet build UnitSportSwitzerland.csproj) $(lane dotnet build -v q) $(lane dotnet build -o tools/x) $(lane dotnet build tools/RoadGen tools/MapCore) $(lane dotnet build UnitSportSwitzerland.sln) $(lane dotnet publish tools/RoadGenWasm) $(lane tools/some.sh)"
check "the game, the wasm build and what is not sure are not ($got)" '[ "$got" = "game game game game game game game game" ]'
got="$(BUILD_LANE=small lane x) $(BUILD_LANE=game lane dotnet build tools/RoadGen) $(BUILD_SMALL_MIN_GB=9999 lane dotnet build tools/RoadGen)"
check "BUILD_LANE says it, and little RAM means one lane ($got)" '[ "$got" = "small game game" ]'
mb() { ( unset BUILD_SMALL_MB BUILD_TOOL_MB; _guard_small_build_mb_into "$@"; echo "$_guard_small_build" ); }
got="$(mb dotnet build tests/UnitSportSwitzerland.Tests -v q) $(mb dotnet build tools/RoadGen -c Release -o /x) $(mb guard_run 9 a.log dotnet publish "$PWD/tools/RoadGen/RoadGen.csproj") $(mb _guard_build_libs m) $(mb some.sh) $(cd tools/RoadGen && mb dotnet build)"
check "a tool's build says it takes less than the unit tests' ($got)" '[ "$got" = "2300 1300 1300 1300 2300 1300" ]'
# a project of one's own: what it takes in decides, not where it lies
p() { mkdir -p "$D/$1"; printf '<Project Sdk="Microsoft.NET.Sdk">\n%s\n</Project>\n' "$2" > "$D/$1/x.csproj"; }
R=$PWD; W=$(cygpath -m "$R" 2>/dev/null || echo "$R")
p ok "<ItemGroup><ProjectReference Include=\"$W/tools/RoadGen/RoadGen.csproj\" /><Compile Include=\"$W/src/Terrain/Biomes/*.cs\" /></ItemGroup>"
p ref "<ItemGroup><ProjectReference
  Include=\"$W/UnitSportSwitzerland.csproj\" /></ItemGroup>"
p far '<ItemGroup><ProjectReference Include="..\ref\x.csproj" /></ItemGroup>'
p glob "<ItemGroup><Compile Include=\"$W\\src\\**\\*.cs\" /></ItemGroup>"
p prop '<ItemGroup><ProjectReference Include="$(Game)" /></ItemGroup>'
p imp '<Import Project="..\other.props" />'
p gone '<ItemGroup><ProjectReference Include="..\none\x.csproj" /></ItemGroup>'
p root ''; touch "$D/root/project.godot"; p root/src/probe ''; p root/tools/probe ''
got=; for d in ok ref far glob prop imp gone root root/src/probe root/tools/probe; do got="$got$d:$(lane dotnet build "$D/$d") "; done
check "a probe is small, one that takes in the game in any way is not ($got)" \
  '[ "$got" = "ok:small ref:game far:game glob:game prop:game imp:game gone:game root:game root/src/probe:game root/tools/probe:small " ]'
got=$(cd "$D/ok" && lane dotnet build -v q); check "from its own folder too ($got)" '[ "$got" = small ]' ) &

( part ram
# RAM: a small build waits for its own and for what the others have still to take (#3493). Free RAM and what a build holds are files here
export GUARD_GROW_S=300 GUARD_GROW_FADE_S=0 TESTS_LOCK_DIR=$D/tests.lock BUILD_LANE=small BUILD_SMALL_MB=1000 BUILD_SMALL_FLOOR_MB=500
guard_ram_cap_mb() { echo 0; }; _guard_free_into() { GUARD_FREE=$(cat "$D/free"); }; _guard_hold_mb() { cat "$D/hold"; }
small() { ( BUILD_RAM_WAIT=$1; guard_build bash -c "echo $2 >> '$D/log'; until [ -e '$D/$2.end' ]; do sleep 0.2; done; echo end$2 >> '$D/log'" ) 2>/dev/null; }
try() { echo "$1" > "$D/free"; echo "$2" > "$D/hold"; ( BUILD_RAM_WAIT=2; guard_build true ) 2>/dev/null; echo $?; }
logged() { local n=0; until grep -qx "$1" "$D/log" 2>/dev/null || [ $n -ge 150 ]; do sleep 0.2; n=$(( n + 1 )); done; }
echo 9000 > "$D/free"; echo 0 > "$D/hold"; small 60 A & logged A
got="$(try 2400 0) $(try 2600 0) $(try 1600 1000) $(try 1400 1000)"
check "a second small build waits for its own RAM and what the first has still to take, not for what it holds ($got)" '[ "$got" = "75 0 0 75" ]'
touch "$D/A.end"; wait; rm -f "$D/A.end"; : > "$D/log"; echo 100 > "$D/free"; echo 500 > "$D/hold"
small 90 A & until [ -s "$D/build-small.lock.need" ]; do sleep 0.2; done; sleep 1.2; small 90 B &
until [ -s "$D/build-small.lock.1.need" ]; do sleep 0.2; done; echo 1600 > "$D/free"; logged A; sleep 5; touch "$D/A.end" "$D/B.end"; wait
got=$(tr '\n' ' ' < "$D/log"); check "two that wait do not block each other: the first starts with room for one, then the other ($got)" '[ "$got" = "A endA B endB " ]' ) 2>/dev/null &

( part way
# 5. a build of the game gives way when RAM runs short, and starts over (#2865): what stops it, how often, and what is left alone
mkdir "$D/bin"; cat > "$D/bin/dotnet" <<'S'
#!/usr/bin/env bash
[ "$1" = build-server ] && { echo server >> "$D/log"; echo 5000 > "$D/free"; exit 0; }
echo start >> "$D/log"; ls .godot/mono/temp/obj/x.dll >> "$D/left" 2>/dev/null
[ "$(grep -c start "$D/log")" -le "$(cat "$D/short")" ] && { echo cut > .godot/mono/temp/obj/x.dll; echo 100 > "$D/free"; sleep 40; [ $SECONDS -ge 35 ] || exit 1; }   # stopped: a killed sleep says 0 on Windows
echo done >> "$D/log"; exit 3
S
mkdir -p "$D/p/.godot/mono/temp/obj"; cd "$D/p" || exit 1; touch -d '1 hour ago' .godot/mono/temp/obj/old.dll
chmod +x "$D/bin/dotnet"; export PATH=$D/bin:$PATH GUARD_MEM_EVERY=1 BUILD_FLOOR_MB=1000 BUILD_NEED_MB=3000
guard_ram_cap_mb() { echo 0; }; _guard_compiler_mb() { echo 5000; }
_guard_free_into() { GUARD_FREE=$(cat "$D/free"); }   # free RAM is what the file says; the server's end gives it back
way() { echo "$1" > "$D/short"; echo 5000 > "$D/free"; : > "$D/log"; shift; ( guard_build "$@" ) 2>> "$D/err"; echo "$? $(tr '\n' ' ' < "$D/log")"; }
got=$(way 0 dotnet build x); check "a build with room runs once, its exit code kept ($got)" '[ "$got" = "3 start done " ]'
got=$(way 1 dotnet build x); check "one that runs the RAM short is stopped and starts over, without what it left half written ($got)" '[ "$got" = "3 start server start done " ] && [ ! -s "$D/left" ] && [ -e .godot/mono/temp/obj/old.dll ] && grep -q "gives way" "$D/err"'
got=$(GUARD_MIN_FREE_MB=0 way 9 guard_run 99 "$D/run.log" dotnet build x); check "twice at most, inside guard_run too ($got)" '[ "$got" = "3 start server start server start done server " ]'
got=$(way 9 dotnet publish x); check "another command is never run twice; short of RAM, the compiler server goes after it ($got)" '[ "$got" = "3 start done server " ]'
got=$(way 1 timeout 99 dotnet build x); check "one with a time limit in front gives way too ($got)" '[ "$got" = "3 start server start done " ]'
# one with nothing to compile waits for less (#3422)
B=.godot/mono/temp; mkdir -p src/a "$B/obj/Debug" "$B/bin/Debug"; echo x > src/a/x.cs; touch UnitSportSwitzerland.csproj; sleep 1.1
echo dll | tee "$B/obj/Debug/UnitSportSwitzerland.dll" > "$B/bin/Debug/UnitSportSwitzerland.dll"
less() { echo 0 > "$D/short"; echo 2000 > "$D/free"; : > "$D/log"; ( export BUILD_DONE_MB=1500 BUILD_RAM_WAIT=2 BUILD_WARM=0; guard_build "$@" ) 2>> "$D/err"; echo "$?"; }
got="$(less dotnet build UnitSportSwitzerland.csproj -v q) $(less guard_run 99 "$D/run.log" dotnet build UnitSportSwitzerland.csproj) $(less dotnet build UnitSportSwitzerland.csproj -c Release) $(less dotnet build x)"
check "a build with nothing to compile starts with less RAM, another kind of build does not ($got)" '[ "$got" = "3 3 75 75" ]'
sleep 1.1; touch src/a/x.cs; got=$(less dotnet build UnitSportSwitzerland.csproj); touch "$B/obj/Debug/UnitSportSwitzerland.dll"; sleep 1.1; rm src/a/x.cs; got="$got $(less dotnet build UnitSportSwitzerland.csproj)"
check "nor one with a source that changed or went ($got)" '[ "$got" = "75 75" ]'
got=$(way 9 dotnet publish x -p:UseSharedCompilation=false); check "one that used no compiler server ends none ($got)" '[ "$got" = "3 start done " ]' ) 2>/dev/null &

( part warm
# 6. a build of the game that waits compiles its libraries meanwhile, in the small lane, never beside its own compile (#2896)
export BUILD_FLOOR_MB=1   # not the PC's real free RAM: a dip under 2 GB made the build give way and start over
R=$PWD; mkdir -p "$D/bin" "$D/p/tools/MapCore" "$D/p/tools/RideLink/src/RideLink.Simulation" "$D/p/src"; cd "$D/p" || exit 1
touch UnitSportSwitzerland.csproj src/a.cs tools/MapCore/a.cs tools/MapCore/MapCore.csproj
cat > "$D/bin/dotnet" <<'S'
#!/usr/bin/env bash
n=${2##*/}; echo "+${n%%.*}" >> "$D/log"; echo "${RunAnalyzers:-}/${EnableNETAnalyzers:-}" >> "$D/set"; sleep "$(cat "$D/slow")"; echo "-${n%%.*}" >> "$D/log"
S
chmod +x "$D/bin/dotnet"; export PATH=$D/bin:$PATH; mkdir -p "$D/tmp"; export TMPDIR=$D/tmp   # not the real builds' files
run() { # <how long the lane is held> <how long a library takes>
  : > "$D/log"; echo "$2" > "$D/slow"; bash "$R/tools/build.sh" -- sleep "$1" 2>/dev/null & until [ -s "$BUILD_LOCK_DIR/info" ]; do sleep 0.2; done
  bash "$R/tools/build.sh" 2>/dev/null; wait; tr '\n' ' ' < "$D/log"; }
got=$(run 40 1); check "a waiting build compiles its libraries first ($got)" '[ "$got" = "+MapCore -MapCore +RideLink -RideLink +UnitSportSwitzerland -UnitSportSwitzerland " ]'
got=$(run 12 25); check "a library still compiling at its turn is waited for, the next left to it ($got)" '[ "$got" = "+MapCore -MapCore +UnitSportSwitzerland -UnitSportSwitzerland " ]'
mkdir -p tools/MapCore/bin/Debug/net8.0; touch tools/MapCore/bin/Debug/net8.0/MapCore.dll
got=$(run 12 1); check "libraries up to date are left alone ($got)" '[ "$got" = "+UnitSportSwitzerland -UnitSportSwitzerland " ]'
check "the libraries are compiled with the game's settings ($(sort -u "$D/set" | tr '\n' ' '))" '[ "$(sort -u "$D/set")" = /false ]'
check "nothing of the preparation is left" '[ -z "$(ls "${TMPDIR:-${TEMP:-/tmp}}"/guard_warm.* 2>/dev/null)" ]' ) 2>/dev/null &

( part two
# 2. two small builds beside one of the game, never three small ones; what they leave behind
: > "$D/seq"; two='mkdir "$D/a" 2>/dev/null || mkdir "$D/b" 2>/dev/null || echo three >> "$D/overlap"; echo "$UseSharedCompilation$MSBUILDDISABLENODEREUSE" > "$D/env"; echo "$DOTNET_PROCESSOR_COUNT $DOTNET_TieredPGO" > "$D/cores"; sleep 3; rmdir "$D/a" 2>/dev/null || rmdir "$D/b"; echo done >> "$D/seq"'
bash tools/build.sh -- sleep 60 2>/dev/null & game=$!; until [ -s "$BUILD_LOCK_DIR/info" ]; do sleep 0.2; done
small=(); for i in 1 2 3; do BUILD_LANE=small bash tools/build.sh -- bash -c "$two" 2>/dev/null & small+=($!); done; wait "${small[@]}"
check "small builds run beside the game's, two at a time" '[ "$(wc -l < "$D/seq")" -eq 3 ] && [ ! -e "$D/overlap" ] && kill -0 $game'
got=$(for _guard_lane in small game; do ( _guard_build_analysers; echo "$_guard_lane:${RunAnalyzers:-as-set},${EnableNETAnalyzers:-as-set}" ); done; RunAnalyzers=true; for _guard_lane in small game; do _guard_build_analysers; done; echo "asked:$RunAnalyzers,${EnableNETAnalyzers:-as-set}")
check "no analysers in a small build, only Godot's in the game's, and all when asked ($(echo $got))" '[ "$(echo $got)" = "small:false,as-set game:as-set,false asked:true,as-set" ]'
check "no compiler server or node left by them ($(cat "$D/env"))" '[ "$(cat "$D/env")" = false1 ]'
got="$(cat "$D/cores"), $(unset DOTNET_PROCESSOR_COUNT; NUMBER_OF_PROCESSORS=4; _guard_build_cores; echo "${DOTNET_PROCESSOR_COUNT:-all}"), $(DOTNET_PROCESSOR_COUNT=3; _guard_build_cores; echo "$DOTNET_PROCESSOR_COUNT"), $(BUILD_CORES=10; _guard_build_cores; echo "$DOTNET_PROCESSOR_COUNT")"
check "six processors at most, fewer on a small machine or when asked ($got)" '[ "$got" = "6 0, all, 3, 10" ]'
_guard_kill_tree $game ) 2>/dev/null &

( part front
# 3. under a heavy slot: ahead of who waited first, and it says so. Then a build of one lane inside the other's
: > "$D/order"; bash tools/build.sh -- sleep 60 2>/dev/null & game=$!; until [ -s "$BUILD_LOCK_DIR/info" ]; do sleep 0.2; done
( bash tools/build.sh -- bash -c 'echo waited >> "$D/order"' ) 2>/dev/null & until [ -n "$(ls "$D/build.queue" 2>/dev/null)" ]; do sleep 0.2; done
( guard_lock 5 60; bash tools/build.sh -- bash -c 'echo slot >> "$D/order"'; guard_unlock ) 2> "$D/err" & until [ "$(ls "$D/build.queue" | wc -l)" -ge 2 ]; do sleep 0.2; done
_guard_kill_tree $game; for _ in $(seq 120); do [ "$(wc -l < "$D/order" 2>/dev/null || echo 0)" -ge 2 ] && break; sleep 1; done
check "a build under a heavy slot is next in line ($(tr '\n' ' ' < "$D/order"))" '[ "$(tr "\n" " " < "$D/order")" = "slot waited " ] && grep -q "front of the build queue" "$D/err"'
wait; t0=$SECONDS; BUILD_LANE=small bash tools/build.sh -- env BUILD_LANE=game bash tools/build.sh -- true 2>/dev/null; rc=$?
check "a build inside one of the other lane does not wait ($(( SECONDS - t0 ))s)" '[ $rc = 0 ] && [ $(( SECONDS - t0 )) -le 20 ]' ) 2>/dev/null &

( part moves
# 4. while a person plays a small build waits in the game's lane; when the game is over it goes to its own (#2770)
export GAMING_GUARD_DIR=$D/gg GUARD_GAME_DIR=$D/gg; mkdir -p "$D/gg"
# a beat of the future, so it is written once a change: with mv, unlike the service's own way, a reader now and then finds no file
playing() { printf 'beat=%s\ngame=%s\nlevel=%s\nroom=1\nowner=\n' "$(( $(date +%s) + 600 ))" "$1" "$2" > "$D/gg/s"; mv -f "$D/gg/s" "$D/gg/state"; }
playing "" idle; bash tools/build.sh -- sleep 90 2>/dev/null & game=$!; until [ -s "$BUILD_LOCK_DIR/info" ]; do sleep 0.2; done
playing Doom game
BUILD_LANE=small bash tools/build.sh -- touch "$D/done" 2> "$D/err" & small=$!; BUILD_LANE=game bash tools/build.sh -- touch "$D/big" 2> "$D/bigerr" & big=$!
until [ "$(ls "$D/build.queue" 2>/dev/null | wc -l)" -ge 1 ] && [ -s "$D/bigerr" ]; do sleep 0.2; done; sleep 3
check "a small build waits in the game's lane while a person plays, one of the game outside it (#2764)" '[ ! -e "$D/done" ] && [ "$(ls "$D/build.queue" | wc -l)" = 1 ] && grep -q "a person is playing" "$D/bigerr"'
playing "" idle; wait $small; rc=$?
until [ "$(ls "$D/build.queue" | wc -l)" -ge 1 ]; do sleep 0.2; done
check "and goes on in the small lane after the game, the game's build in its own ($rc, $(ls "$D/build.queue" | wc -l) left waiting)" '[ $rc = 0 ] && [ -e "$D/done" ] && kill -0 $game && [ ! -e "$D/big" ] && [ "$(ls "$D/build.queue" | wc -l)" = 1 ] && grep -q "goes on in the small lane" "$D/err"'
# a video game that starts while it waits for its turn: the turn is given up, and taken again when the game is over
playing Doom game; _guard_kill_tree $game; until grep -q "gives its turn up" "$D/bigerr"; do sleep 0.2; done
until [ ! -e "$BUILD_LOCK_DIR" ]; do sleep 0.2; done; sleep 2; [ -e "$D/big" ] && echo early > "$D/early"
playing "" idle; wait $big; rc=$?
check "a video game that starts meanwhile: the build waits for its end, then runs ($rc)" '[ $rc = 0 ] && [ -e "$D/big" ] && [ ! -e "$D/early" ]'
playing Doom game; BUILD_LANE=small bash tools/build.sh -- sh -c "exit 1" 2> "$D/dead"; rc=$?
check "a build that fails while they play says what it may have died of ($rc)" '[ $rc = 1 ] && grep -q "a video game runs" "$D/dead"' ) 2>/dev/null &
wait

if [ -e "$T/fails" ]; then echo "RESULT: FAILED ($(wc -l < "$T/fails"))"; else echo "RESULT: ok"; fi
rm -rf "$T"
