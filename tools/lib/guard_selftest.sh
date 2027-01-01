#!/usr/bin/env bash
# Self-test of tools/lib/guard.sh's lock and RAM watchdog (no Godot, ~1 min): a lock whose owner died, whose heartbeat
# stopped, or which is held past its max is taken over at once; a live lock is waited for.
# Usage: bash tools/lib/guard_selftest.sh   -> prints RESULT: ok / RESULT: FAILED
cd "$(dirname "$0")/../.." || exit 1
export GUARD_OWN=1   # this checkout's guard.sh, not origin/main's (#2700)
export GUARD_LOCK_DIR="${TMPDIR:-${TEMP:-/tmp}}/unitsport-guard-selftest.$$.lock" GUARD_BEAT=1 GUARD_STALE=4 GUARD_SLOTS=1
# the wait for RAM before a slot's first run is guard_killtree_test.sh's: off here
export GUARD_NEED_MB=0
export GAMING_GUARD_DIR=/nonexistent   # not the installed gaming guard: a game running now must not hold these tests
. tools/lib/guard.sh
fails=0
check() { if eval "$2"; then echo "ok   $1"; else echo "FAIL $1"; fails=$((fails + 1)); fi; }
# the seconds guard_lock took: the unlock is not counted (it walks the process tree for Godots left running)
took() { local t0=$SECONDS t; t=$( ( guard_lock 30 > /dev/null && echo $(( SECONDS - t0 )); guard_unlock ) 2>/dev/null ); echo "${t:-99}"; }

# 1. owner killed without unlocking -> taken over without waiting for the heartbeat
( guard_lock; kill -9 "$(_guard_lock_pid)" ) 2>/dev/null; sleep 1
# limits: a poll takes 2-3 s on a full CPU (Dec 23 2026), so a failure is made far slower than the limit instead:
# 25 s for the heartbeat here, owners that live 30 s below
GUARD_STALE=25
t=$(took); check "dead owner taken over at once (${t}s)" '[ "$t" -le 12 ]'
GUARD_STALE=4

# 2. owner alive but heartbeat stopped (hung, or its PID reused) -> taken over after GUARD_STALE
( guard_lock; kill "$_guard_beat_pid"; sleep 30 ) & hung=$!; sleep 2
t=$(took); check "stalled heartbeat taken over within GUARD_STALE (${t}s)" '[ "$t" -le 15 ]'
kill $hung 2>/dev/null; wait $hung 2>/dev/null

# 3. owner alive and beating but past max_hold + 120 s -> taken over
( guard_lock 10 1; sleep 30 ) & over=$!; sleep 2
for _ in 1 2 3 4 5; do [ -s "$GUARD_LOCK_DIR/info" ] && break; sleep 1; done
sed -i.bak "s/^started=.*/started=$(( $(date +%s) - 200 ))/" "$GUARD_LOCK_DIR/info" && rm -f "$GUARD_LOCK_DIR/info.bak"
check "held past its max taken over" '[ "$(took)" -le 12 ]'
kill $over 2>/dev/null; wait $over 2>/dev/null

# 4. a live, beating owner is waited for, then the lock passes on
( guard_lock; sleep 6; guard_unlock ) & live=$!; sleep 1
t=$(took)
check "live lock waited for (${t}s)" '[ "$t" -ge 4 ] && [ "$t" -le 25 ]'
wait $live 2>/dev/null

# 4b. slots (#1008): with two, a second run takes slot 1 at once while slot 0 is held, and says so
( guard_lock; sleep 6; guard_unlock ) & live=$!; sleep 1
t0=$SECONDS; read -r slot dt < <( GUARD_SLOTS=2; guard_lock 30 > /dev/null 2>&1 && echo "$GUARD_SLOT $(( SECONDS - t0 ))"; guard_unlock 2>/dev/null )
# 5 s, not 3: a busy Git Bash is slow to fork (#2369); slot 0 is held until ~6 s, so "slot 1" still tells them apart
check "a second slot taken at once (slot $slot, ${dt}s)" '[ "$slot" = 1 ] && [ "${dt:-99}" -le 5 ]'
wait $live 2>/dev/null
GUARD_LOCK_DIR=$_guard_lock_base; ( GUARD_SLOTS=2; GUARD_LOCK_DIR=$(_guard_slot_dir 1); _guard_drop_lock )

# 5. RAM watchdog: with the floor above the machine's free RAM, guard_run kills the run (and its
#    child) within a few seconds (a full PC: 8, #2819; the runs last 50, so the limits are 30) and returns 137; guard_watch does the same for a PID it watches
log=${TMPDIR:-${TEMP:-/tmp}}/unitsport-guard-selftest.$$.log
t0=$SECONDS
GUARD_MIN_FREE_MB=999999999 guard_run 60 "$log" bash -c 'sleep 50 & wait' 2>/dev/null; rc=$?
check "guard_run killed at the RAM floor (rc $rc, $(( SECONDS - t0 ))s)" '[ "$rc" = 137 ] && [ $(( SECONDS - t0 )) -le 30 ]'
check "guard_run logged why" 'grep -q "floor" "$log"'
check "its child died with it" '! ps -ef | grep -q "[s]leep 50"'
bash -c 'sleep 50' & victim=$!
t0=$SECONDS
w=$(guard_watch "$victim" 999999999 2>/dev/null)
wait "$victim" 2>/dev/null
check "guard_watch killed its PID at the floor ($(( SECONDS - t0 ))s)" '[ $(( SECONDS - t0 )) -le 30 ]'
kill "$w" 2>/dev/null; rm -f "$log"
# a script watching itself ($$, as tools/lib/twoclient.sh does) loses its children, then exits 143:
# killed outright it exited 0 with no RESULT line, which tools/test.sh read as a pass
t0=$SECONDS
out=$(GUARD_MIN_FREE_MB=999999999 bash -c '. tools/lib/guard.sh; guard_watch $$ > /dev/null; trap "echo trapped" TERM EXIT
  sleep 51 & sleep 52; wait' 2>/dev/null); rc=$?
check "guard_watch \$\$ ends its script 143 (rc $rc, $(( SECONDS - t0 ))s)" '[ "$rc" = 143 ] && [ $(( SECONDS - t0 )) -le 30 ]'
check "with its traps run" '[[ $out == *trapped* ]]'
check "and its children dead" '! ps -ef | grep -q "[s]leep 5[12]"'
check "free RAM is read ($(guard_free_mb) MB)" '[ "$(guard_free_mb)" -gt 0 ]'

# what a run is started with (#2853): a game its budget, one that measures its own none, dotnet test a few processors
got=; for a in "godot --headless --path ." "/c/x/Godot_v4.7.2_console.exe --path . -- --shot-queue q" "godot --path . -- --perflog" "dotnet test --no-build x" "dotnet build x" "bash tools/x.sh godot-notes.md"; do
  _guard_run_kind_into $a; got="$got${_guard_run_kind:-none} "; done
check "a run's kind ($got)" '[ "$got" = "game game none tests none game " ]'
d=$(mktemp -d); printf '#!/usr/bin/env bash\necho "$DOTNET_GCgen0size $DOTNET_PROCESSOR_COUNT $(nice) $DOTNET_GCConserveMemory"\n' | tee "$d/godot" > "$d/dotnet"; chmod +x "$d/godot" "$d/dotnet"
for a in "godot --path ." "godot --perflog" "dotnet test x" "dotnet test y"; do
  ( unset DOTNET_GCgen0size DOTNET_PROCESSOR_COUNT DOTNET_GCConserveMemory; export TESTS_LOCK_DIR=$d/t.lock TESTS_NOW=; [[ $a == *y ]] && TESTS_NOW=me; NUMBER_OF_PROCESSORS=16 GUARD_AUTO_LOCK=0 GUARD_MIN_FREE_MB=0 GUARD_TEST_NEED_MB=0 guard_run 30 "$d/log" "$d/"$a 2>/dev/null ); cat "$d/log"; done > "$d/all" 2>&1
check "a run's settings ($(tr '\n' ',' < "$d/all"))" '[ "$(tr -d " " < "$d/all" | tr "\n" ,)" = "$GUARD_GEN0""07,0,4107,407," ]'; rm -rf "$d"

# dotnet test waits for free RAM (#2865): starts at once with enough, after its longest wait without, and says so
d=$(mktemp -d); printf '#!/usr/bin/env bash\necho ran\n' > "$d/dotnet"; chmod +x "$d/dotnet"; got=
for need in 1 99999999; do t0=$SECONDS
  GUARD_POLL=1 GUARD_GROW_S=0 TESTS_LOCK_DIR=$d/t.lock TESTS_NOW=me GUARD_NEED_WAIT=4 GUARD_TEST_NEED_MB=$need GUARD_AUTO_LOCK=0 GUARD_MIN_FREE_MB=0 guard_run 30 "$d/log" "$d/dotnet" test x 2>"$d/err"
  got="$got$(grep -c '^ran' "$d/log")$(grep -c 'the tests wait' "$d/err")$([ $(( SECONDS - t0 )) -ge 4 ] && echo late) "; done
check "dotnet test waits for free RAM, then starts all the same ($got)" '[[ $got =~ ^10(late)?\ 11late\ $ ]]'; rm -rf "$d"

# an old tools/test.sh is told of the fast one (#2798), today's and other scripts are not
h=$(mktemp -d); mkdir "$h/tools"; printf '. "%s"\ndone < tools/lib/checkmap.txt\n' "$PWD/tools/lib/guard.sh" > "$h/tools/test.sh"
sed '1s/^/select_checks() { :; }\n/' "$h/tools/test.sh" > "$h/test.sh"; cp "$h/tools/test.sh" "$h/other.sh"
got=; for f in tools/test.sh test.sh other.sh; do got="$got$(cd "$h" && GUARD_OWN=1 TEST_RUN= bash "$f" 2>&1 | grep -c '#2798') "; done
check "an old test.sh is told of the fast one, others not ($got)" '[ "$got" = "1 0 0 " ]'; rm -rf "$h"

_guard_drop_lock; rm -rf "$GUARD_QUEUE_DIR"
[ "$fails" -eq 0 ] && echo "RESULT: ok" || echo "RESULT: FAILED ($fails)"
