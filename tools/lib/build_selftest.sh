#!/usr/bin/env bash
# Self-test of the build slot (guard_build, tools/build.sh; no compiler, ~1 min): commands of several shells never
# overlap, exit codes come through, a dead holder is taken over, RAM is waited for, a heavy slot stays the caller's.
# Usage: bash tools/lib/build_selftest.sh   -> prints RESULT: ok / RESULT: FAILED
cd "$(dirname "$0")/../.." || exit 1
D=$(mktemp -d) || exit 1
export BUILD_LOCK_DIR=$D/build.lock GUARD_LOCK_DIR=$D/heavy.lock GUARD_SLOTS=1 GUARD_BEAT=1 GUARD_STALE=6 GUARD_POLL=1 BUILD_NEED_MB=1
export GAMING_GUARD_DIR=/nonexistent
unset GUARD_LOCK_HELD GUARD_SLOT
. tools/lib/guard.sh
fails=0
check() { if eval "$2"; then echo "ok   $1"; else echo "FAIL $1"; fails=$((fails + 1)); fi; }

# 1. four at once: each marks itself inside; a second mark there means an overlap
export D
inside='mkdir "$D/in" 2>/dev/null || echo overlap >> "$D/overlap"; sleep 1; rmdir "$D/in"; echo done >> "$D/done"'
for i in 1 2 3 4; do bash tools/build.sh -- bash -c "$inside" 2>/dev/null & done; wait
check "four builds, all ran" '[ "$(wc -l < "$D/done")" -eq 4 ]'
check "never two at once" '[ ! -e "$D/overlap" ]'
check "the slot is free afterwards" '[ ! -d "$BUILD_LOCK_DIR" ]'

# 2. exit code
bash tools/build.sh -- bash -c 'exit 3' 2>/dev/null; rc=$?
check "the exit code comes through ($rc)" '[ $rc = 3 ]'

# 3. a holder killed outright is taken over
bash tools/build.sh -- sleep 40 2>/dev/null & sleep 4
kill -9 "$(cat "$BUILD_LOCK_DIR/pid")" 2>/dev/null; t0=$SECONDS
bash tools/build.sh -- true 2>/dev/null; rc=$?
check "a dead holder is taken over ($(( SECONDS - t0 ))s)" '[ $rc = 0 ] && [ $(( SECONDS - t0 )) -le 12 ]'

# 4. no RAM: nothing started, 75
cap=$(guard_ram_cap_mb)
out=$( _guard_free_into() { GUARD_FREE=100; }; BUILD_NEED_MB=6144 BUILD_RAM_WAIT=2 guard_build touch "$D/started" 2>&1 ); rc=$?
check "short of RAM: not started (rc $rc)" '[ $rc = 75 ] && [ ! -e "$D/started" ] && [[ $out == *"not started"* ]]'

# 5. a turn that never comes
bash tools/build.sh -- sleep 7 2>/dev/null & sleep 3
BUILD_WAIT=2 guard_build true 2>/dev/null; rc=$?
check "the turn never came: 75 (rc $rc)" '[ $rc = 75 ]'
wait

# 6. a build in a build goes on; the caller's heavy slot is kept, and the command sees it, not the build's
t0=$SECONDS; bash tools/build.sh -- bash tools/build.sh -- true 2>/dev/null; rc=$?
check "a build inside a build does not wait on itself ($(( SECONDS - t0 ))s)" '[ $rc = 0 ] && [ $(( SECONDS - t0 )) -le 20 ]'
guard_lock 5 60 2>/dev/null; mine=$(_guard_lock_pid)
seen=$(show() { echo "$GUARD_LOCK_DIR $_guard_have_lock ${GUARD_LOCK_HELD:-none}"; }; guard_build show 2>/dev/null)
check "the command keeps the caller's heavy slot ($seen)" '[ "$seen" = "$D/heavy.lock 1 none" ]'
check "and so does the caller" '[ "$(_guard_lock_pid)" = "$mine" ] && [ -d "$D/heavy.lock" ]'
guard_unlock 2>/dev/null

# 7. the tools' lane: found from the project, never claimed
lane() { _guard_build_is_small "$@" && echo small || echo game; }
p() { mkdir -p "$D/$1"; printf '<Project Sdk="Microsoft.NET.Sdk">\n%s\n</Project>\n' "$2" > "$D/$1/x.csproj"; }
got="$(lane dotnet build tools/RoadGen -c Release) $(lane dotnet publish tools/MapSetup/MapSetup.csproj -r win-x64)"
check "tools that do not compile the game are small ($got)" '[ "$got" = "small small" ]'
got="$(lane dotnet build) $(lane dotnet build UnitSportSwitzerland.csproj) $(lane dotnet build tests/UnitSportSwitzerland.Tests -v q) $(lane dotnet build UnitSportSwitzerland.sln) $(lane dotnet test tools/RideLink) $(lane bash x) $(lane dotnet publish tools/RoadGenWasm)"
check "the game, its tests, a solution, another command, ahead-of-time compiling are not" '[ "$got" = "game game game game game game game" ]'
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
got=$(cd "$D/ok" && lane dotnet build -v q); check "from its own folder too ($got)" '[ "$got" = small ]'
# beside a build of the game, but one tool at a time; a stand-in for dotnet says when it runs
mkdir -p "$D/bin"; printf '#!/usr/bin/env bash\nmkdir "%s/two" 2>/dev/null || echo overlap >> "%s/overlap2"; sleep 1; rmdir "%s/two"; echo x >> "%s/tools"\n' "$D" "$D" "$D" "$D" > "$D/bin/dotnet"; chmod +x "$D/bin/dotnet"
bash tools/build.sh -- sleep 60 2>/dev/null & game=$!; until [ -s "$BUILD_LOCK_DIR/info" ]; do sleep 0.2; done
for i in 1 2 3; do PATH="$D/bin:$PATH" BUILD_SMALL_NEED_MB=1 BUILD_WAIT=40 bash tools/build.sh tools/RoadGen 2>/dev/null & t[i]=$!; done; wait "${t[@]}"
check "three tools ran beside a build of the game, one at a time" '[ "$(wc -l < "$D/tools")" = 3 ] && [ ! -e "$D/overlap2" ] && kill -0 "$game"'
_guard_kill_tree "$game" 2>/dev/null; wait 2>/dev/null

rm -rf "$D"
[ "$fails" -eq 0 ] && echo "RESULT: ok" || echo "RESULT: FAILED ($fails)"
