#!/usr/bin/env bash
# Self-test of the unit tests' queue (#3379: guard_tests, guard_unit in guard.sh, tools/unit.sh; a dotnet of its own, no
# compiler, ~1 min): one whole suite at a time, short ones beside it, at low priority, no build slot kept, and who goes before the others.
# The parts run side by side. Usage: bash tools/lib/guard_tests_test.sh   -> prints RESULT: ok / RESULT: FAILED
cd "$(dirname "$0")/../.." || exit 1
T=$(mktemp -d) || exit 1
export GUARD_OWN=1 GUARD_GROW_S=0 GUARD_SLOTS=1 GUARD_BEAT=1 GUARD_STALE=60 GUARD_POLL=1 GUARD_MIN_FREE_MB=0 GUARD_TEST_NEED_MB=0
export BUILD_NEED_MB=1 BUILD_SMALL_MIN_GB=0 BUILD_SMALL_MB=1 BUILD_SMALL_FLOOR_MB=1 GAMING_GUARD_DIR=/nonexistent NUMBER_OF_PROCESSORS=16
unset DOTNET_PROCESSOR_COUNT DOTNET_GCConserveMemory VSTEST_TESTHOST_SHUTDOWN_TIMEOUT GUARD_LOCK_HELD GUARD_SLOT GUARD_QUEUE_DIR GUARD_IN_TESTS GUARD_TESTS_LOW TESTS_NOW TESTS_WHAT TESTS_WAIT BUILD_LANE
check() { if eval "$2"; then echo "ok   $1"; else echo "FAIL $1"; echo "$1" >> "$T/fails"; fi; }
mkdir "$T/bin"; cat > "$T/bin/dotnet" <<'S'
#!/usr/bin/env bash
# writes "<name> start|end" and its settings; the name is the last word; runs until $D/go.<name> is there (or at once)
name=${*: -1}; name=${name//[^A-Za-z0-9]/}
echo "$*" >> "$D/args"
[ "$1" = build ] && { [ -e "$D/nobuild" ] && exit 3; exit 0; }
echo "$name ${DOTNET_GCConserveMemory:-none} ${VSTEST_TESTHOST_SHUTDOWN_TIMEOUT:-none}" >> "$D/gc"
echo "$name start $(nice) ${DOTNET_PROCESSOR_COUNT:-all}" >> "$D/log"
while [ -e "$D/hold.$name" ]; do sleep 0.2; done
echo "$name end" >> "$D/log"
exit 7
S
chmod +x "$T/bin/dotnet"; export PATH=$T/bin:$PATH
part() { D=$T/$1; mkdir -p "$D"; export D BUILD_LOCK_DIR=$D/build.lock GUARD_LOCK_DIR=$D/heavy.lock TESTS_LOCK_DIR=$D/tests.lock; : > "$D/log"; . tools/lib/guard.sh; }
until_log() { local n=0; until grep -q "$1" "$D/log" || [ $n -gt 300 ]; do sleep 0.2; n=$(( n + 1 )); done; }
queued() { local n=0; until [ "$(ls "$D/tests.queue" 2>/dev/null | wc -l)" -ge "$1" ] || [ $n -gt 300 ]; do sleep 0.2; n=$(( n + 1 )); done; }
seen() { tr '\n' ',' < "$D/log"; }

( part order
touch "$D/hold.a"; guard_run 90 "$D/a.log" dotnet test --no-build a 2>/dev/null & until_log "a start"
guard_tests dotnet test --no-build all 2>/dev/null & queued 1
sleep 3; check "one run at a time, at low priority on 4 processors ($(seen))" '[ "$(seen)" = "a start 10 4," ]'
check "the queue says which and how long" 'bash tools/lib/guard.sh tests | grep -q "queue 1: .*no-build all (~15 min)"'
touch "$D/hold.some"; guard_tests dotnet test --no-build --filter some 2>/dev/null & until_log "some start"
check "some of the tests go beside a whole suite, at low priority too ($(seen))" '[ "$(seen)" = "a start 10 4,some start 10 4," ]'
guard_tests dotnet test --no-build --filter=next next 2>/dev/null & n=0; until [ "$(ls "$D/tests-short.queue" 2>/dev/null | wc -l)" -ge 1 ] || [ $n -gt 300 ]; do sleep 0.2; n=$(( n + 1 )); done
TESTS_WHAT="half of them (~12 min)" guard_tests dotnet test --no-build --filter half 2>/dev/null & queued 2
sleep 3; check "one of them at a time, and none that says it is long ($(seen))" '[ "$(seen)" = "a start 10 4,some start 10 4," ]'
bash tools/unit.sh now "me" > "$D/said" 2>&1; until_log "next end"
check "tools/unit.sh now finds the ones of both queues ($(grep -c "goes before" "$D/said"))" '[ "$(grep -c "goes before" "$D/said")" = 3 ] && [[ $(seen) == *"next start 0 4,"* ]]'
rm "$D/hold.a" "$D/hold.some"; until_log "all end"; until_log "half end"; wait
check "nothing stays in the short ones' queue" '[ -z "$(ls "$D/tests-short.queue" "$D/tests-short.lock.now" | grep "^[0-9]")" ]' ) &

( part now
touch "$D/hold.a" "$D/hold.c"; guard_tests dotnet test --no-build a 2>/dev/null & until_log "a start"
TESTS_NOW="the merge" guard_run 90 "$D/b.log" dotnet test --no-build b 2>/dev/null; rc=$?
check "one waited for goes beside them at once, at normal priority, with its exit code ($rc; $(seen))" '[ "$rc $(seen)" = "7 a start 10 4,b start 0 4,b end," ]'
guard_tests dotnet test --no-build c 2> "$D/c.err" & queued 1
( cd "$T" && GUARD_OWN=1 bash "$OLDPWD/tools/unit.sh" now "other" ) > "$D/other" 2>&1; other=$?
sleep 3; check "another checkout does not move it ($other)" '[ "$other" = 1 ] && [ "$(ls "$D/tests.queue" | wc -l)" = 1 ]'
bash tools/unit.sh now "nothing else left" > "$D/said" 2>&1; until_log "c start"
check "tools/unit.sh now takes a waiting one out of the queue ($(seen))" '[[ $(seen) == *"c start 0 4,"* ]] && grep -q "nothing else left" "$D/c.err" && grep -q "goes before" "$D/said"'
check "they collect their garbage closer and get time to delete their files, under guard_run and without ($(tr '\n' ',' < "$D/gc"))" '[ "$(tr "\n" "," < "$D/gc")" = "a 7 30000,b 7 30000,c 7 30000," ]'
check "and speaks of the one that runs" 'grep -q "now at normal priority: .*build a " "$D/said"'
rm "$D/hold.a" "$D/hold.c"; wait
check "nothing is left behind in the queue" '[ -z "$(ls "$D/tests.queue" "$D/tests.lock.now" | grep "^[0-9]")" ]' ) &

( part raise
[[ $(uname) == MINGW* || $(uname) == MSYS* ]] || exit 0
# a native child of the run, as testhost.exe is: born at low priority, back to normal
guard_tests ping -n 90 127.0.0.1 > /dev/null 2>&1 & hold=$!; n=0; until [ -s "$D/tests.lock/info" ] || [ $n -gt 300 ]; do sleep 0.2; n=$(( n + 1 )); done
class() { local p w; for p in $(_guard_tree "$hold"); do read -r w < "/proc/$p/winpid"; [ "$(basename "$(cat "/proc/$p/exename" 2>/dev/null)" .exe | tr A-Z a-z)" = ping ] && powershell -NoProfile -c "(Get-Process -Id $w).PriorityClass" | tr -d '\r'; done 2>/dev/null; }
a=; n=0; until [ -n "$a" ] || [ $n -gt 30 ]; do a=$(class); n=$(( n + 1 )); done; bash tools/unit.sh now "me" > /dev/null 2>&1; b=$(class); _guard_kill_tree $hold
check "a running one goes back to normal priority ($a, then $b)" '[ "$a $b" = "BelowNormal Normal" ]' ) 2>/dev/null &

( part build
touch "$D/hold.x"; bash tools/build.sh -- dotnet test tests/UnitSportSwitzerland.Tests -c Release --filter A -p:Z=1 --logger trx x 2>/dev/null & until_log "x start"
check "a test given to the builds' queue keeps no build slot" '[ ! -d "$D/build.lock" ] && [ ! -d "$D/build-small.lock" ] && [ -d "$D/tests-short.lock" ]'
rm "$D/hold.x"; wait $!; rc=$?
check "its build gets the build's arguments, the tests all of them ($rc)" '[ "$rc" = 7 ] && [ "$(sed -n 1p "$D/args")" = "build tests/UnitSportSwitzerland.Tests -c Release -p:Z=1 x -v q -nologo" ] && [ "$(sed -n 2p "$D/args")" = "test --no-build tests/UnitSportSwitzerland.Tests -c Release --filter A -p:Z=1 --logger trx x" ]'
: > "$D/args"; bash tools/unit.sh --filter A 2>/dev/null; bash tools/unit.sh --no-build tests/MapCore.Tests 2>/dev/null
check "tools/unit.sh: the game's tests unless it says others, no build when it is done" '[ "$(tr "\n" "," < "$D/args")" = "build tests/UnitSportSwitzerland.Tests -v q -nologo,test --no-build tests/UnitSportSwitzerland.Tests --filter A,test --no-build tests/MapCore.Tests," ]'
: > "$D/args"; touch "$D/nobuild"; bash tools/unit.sh 2>/dev/null; rc=$?
check "no tests after a build that failed ($rc)" '[ "$rc $(wc -l < "$D/args" | tr -d " ")" = "3 1" ]'
bash tools/unit.sh --now --filter A 2>/dev/null; check "--now wants its reason" '[ $? = 2 ]' ) &

( part heavy
touch "$D/hold.a"; guard_tests dotnet test --no-build a 2>/dev/null & until_log "a start"
( guard_lock 20 60 2>/dev/null; trap guard_unlock EXIT; guard_run 60 "$D/b.log" dotnet test --no-build b 2>/dev/null )
check "under a heavy slot it does not wait for the others ($(seen))" '[ "$(seen)" = "a start 10 4,b start 0 4,b end," ]'
TESTS_WAIT=3 guard_tests dotnet test --no-build c 2>/dev/null
check "nor for ever ($(seen))" '[[ $(seen) == *"c start 0 4,c end,"* ]]'
rm "$D/hold.a"; wait
bash -uc '. tools/lib/guard.sh; guard_tests --now me dotnet test --no-build u; guard_tests dotnet test --no-build --filter=v v; guard_run 60 "$D/w.log" dotnet test --no-build w' > /dev/null 2> "$D/err"
check "in a script under set -u too" '! grep -q unbound "$D/err" && [ "$(grep -cE "^[uvw] end" "$D/log")" = 3 ]'
GUARD_NEED_WAIT=2 GUARD_TEST_NEED_MB=99999999 TESTS_NOW=me guard_tests dotnet test --no-build d 2> "$D/err"
check "it waits for free RAM, then starts all the same" 'grep -q "the tests wait up to 2s" "$D/err" && grep -q "d end" "$D/log"'
GUARD_NEED_WAIT=20 GUARD_TEST_NEED_MB=99999999 guard_tests dotnet test --no-build e 2> "$D/err" & n=0; until grep -q "the tests wait" "$D/err" 2>/dev/null || [ $n -gt 300 ]; do sleep 0.2; n=$(( n + 1 )); done
bash tools/unit.sh now "me" > /dev/null 2>&1; wait $!
check "asked for while it waits for RAM, it starts at normal priority" 'grep -q "e start 0 4" "$D/log"' ) &

wait
if [ -s "$T/fails" ]; then echo "[guardtests] RESULT: FAILED ($(wc -l < "$T/fails" | tr -d ' '))"; rm -rf "$T"; exit 1; fi
rm -rf "$T"; echo "[guardtests] RESULT: ok"
