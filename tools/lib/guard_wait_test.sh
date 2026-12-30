#!/usr/bin/env bash
# Self-test of a guard_run whose command only waits in a queue (#3416; no compiler, ~45 s): short RAM and its timeout leave it
# alone until its turn comes, and stop it as before once it runs or when it holds real memory. The parts run side by side.
# Usage: bash tools/lib/guard_wait_test.sh   -> prints RESULT: ok / RESULT: FAILED
cd "$(dirname "$0")/../.." || exit 1
T=$(mktemp -d) || exit 1
export GUARD_OWN=1 GUARD_GROW_S=0 GUARD_SLOTS=1 GUARD_BEAT=1 GUARD_STALE=20 GUARD_POLL=1 GUARD_MEM_EVERY=1 GUARD_NEED_MB=0
export BUILD_NEED_MB=1 BUILD_SMALL_MIN_GB=0 BUILD_SMALL_MB=1 BUILD_SMALL_FLOOR_MB=1 BUILD_SMALL_SLOTS=1 BUILD_LANE=small GUARD_TEST_NEED_MB=0
export GAMING_GUARD_DIR=/nonexistent GUARD_MIN_FREE_MB=1000
unset GUARD_LOCK_HELD GUARD_SLOT GUARD_QUEUE_DIR GUARD_QUEUE_MARKS TESTS_NOW GUARD_IN_TESTS
check() { if eval "$2"; then echo "ok   $1"; else echo "FAIL $1"; echo "$1" >> "$T/fails"; fi; }
# free RAM is what the part's file says, for the runs started here; what they start sees the real one
part() {
  D=$T/$1; mkdir -p "$D"; export D BUILD_LOCK_DIR=$D/build.lock GUARD_LOCK_DIR=$D/heavy.lock TESTS_LOCK_DIR=$D/tests.lock
  . tools/lib/guard.sh; echo 5000 > "$D/free"
  _guard_free_into() { GUARD_FREE=$(cat "$D/free"); }
}
until_() { local i; for i in $(seq 1 150); do eval "$1" && return 0; sleep 0.2; done; return 1; }
# somebody holds the small lane's slots until $D/go is there
hold() { ( ( until [ -e "$D/go" ]; do sleep 0.2; done ) & w=$!; . tools/lib/guard.sh; _guard_build_env small; GUARD_SLOTS=1; guard_lock 5 60; wait $w; guard_unlock ) > /dev/null 2>&1 &
  until_ '[ -s "$D/build-small.lock/info" ]'; }
queued() { until_ 'ls "$D"/build-small.queue/* > /dev/null 2>&1'; }

( part build; hold
# 1. it waits 13 s with a timeout of 10 and no RAM, then runs
( guard_run 10 "$D/log" bash tools/build.sh -- touch "$D/ran"; echo $? > "$D/rc" ) 2> /dev/null & queued; echo 100 > "$D/free"; sleep 13
check "a build that waits for its turn outlives short RAM and its timeout" '[ ! -e "$D/rc" ] && [ ! -e "$D/ran" ] && grep -q "stands still" "$D/log"'
echo 5000 > "$D/free"; touch "$D/go"; until_ '[ -e "$D/rc" ]'
check "it runs when its turn comes (exit $(cat "$D/rc" 2>/dev/null))" '[ "$(cat "$D/rc")" = 0 ] && [ -e "$D/ran" ]' ) &

( part runs; hold
# 2. from its turn on it is stopped as ever
( guard_run 60 "$D/log" bash tools/build.sh -- sleep 40; echo $? > "$D/rc" ) 2> /dev/null & queued; echo 100 > "$D/free"; sleep 3
a=$([ -e "$D/rc" ] && echo dead || echo waits); touch "$D/go"; until_ '[ -e "$D/rc" ]'
check "once it runs, short RAM stops it ($a, exit $(cat "$D/rc" 2>/dev/null))" '[ "$a" = waits ] && [ "$(cat "$D/rc")" = 137 ]' ) &

# a dip under the floor (#3458): 900 of 1000 MB, 6 s allowed; well under it there is no waiting
dip() { # <name> <slot> <s it lasts, - for good> <MB>: the exit code and after how many s, in $D/rc
  ( part "$1"; export GUARD_FLOOR_GRACE=6 GUARD_SLOT=$2 GUARD_AUTO_LOCK=0; t=$SECONDS
    ( sleep 1; echo "$4" > "$D/free"; [ "$3" = - ] || { sleep "$3"; echo 5000 > "$D/free"; } ) &
    guard_run 60 "$D/log" bash -c 'sleep 22' 2> /dev/null; echo "$? $(( SECONDS - t ))" > "$D/rc" )
}
( for a in "dip 0 3 900" "low 0 - 900" "low1 1 - 900" "deep 0 - 400"; do dip $a & done; wait
read -r dip _ < "$T/dip/rc"; read -r low at < "$T/low/rc"; read -r low1 at1 < "$T/low1/rc"; read -r deep at2 < "$T/deep/rc"
check "a dip of 3 s stops nothing, and the log tells it (exit $dip)" '[ "$dip" = 0 ] && grep -q "the run went on" "$T/dip/log"'
check "RAM that stays short stops the run (exit $low after $at s)" '[ "$low" = 137 ] && [ "$at" -ge 6 ]'
check "the run in the next slot goes later (exit $low1 after $at1 s)" '[ "$low1" = 137 ] && [ $(( at1 - at )) -ge 5 ]'
check "well under the floor it goes at once (exit $deep after $at2 s)" '[ "$deep" = 137 ] && [ "$at2" -lt "$at" ]' ) &

( part time; hold
( guard_run 10 "$D/log" bash tools/build.sh -- sleep 40; echo $? > "$D/rc" ) 2> /dev/null & queued; sleep 13; touch "$D/go"; until_ '[ -e "$D/rc" ]'
check "its timeout counts from its turn (exit $(cat "$D/rc" 2>/dev/null))" '[ "$(cat "$D/rc")" = 124 ]' ) &

( part heavy; hold
# 3. one that waits with real memory beside it frees some
_guard_hold_mb() { echo 3000; }
( guard_run 60 "$D/log" bash tools/build.sh -- true; echo $? > "$D/rc" ) 2> /dev/null & queued; echo 100 > "$D/free"; until_ '[ -e "$D/rc" ]'
check "a waiting run that holds 3 GB is stopped (exit $(cat "$D/rc" 2>/dev/null))" '[ "$(cat "$D/rc")" = 137 ]'; touch "$D/go" ) &

( part nested; hold
# 4. a run inside a run: both know
( guard_run 10 "$D/log" bash -c '. tools/lib/guard.sh; guard_run 10 "$D/log2" bash tools/build.sh -- true'; echo $? > "$D/rc" ) 2> /dev/null & queued; echo 100 > "$D/free"; sleep 13
a=$([ -e "$D/rc" ] && echo dead || echo waits); echo 5000 > "$D/free"; touch "$D/go"; until_ '[ -e "$D/rc" ]'
check "a run inside a run ($a, exit $(cat "$D/rc" 2>/dev/null))" '[ "$a" = waits ] && [ "$(cat "$D/rc")" = 0 ]' ) &

( part lock
# 5. a script that waits for a heavy slot, and one whose waiter died
( . tools/lib/guard.sh; guard_lock 5 60; until [ -e "$D/go" ]; do sleep 0.2; done; guard_unlock ) > /dev/null 2>&1 & until_ '[ -s "$D/heavy.lock/info" ]'
( guard_run 10 "$D/log" bash -c '. tools/lib/guard.sh; guard_lock 60 60 && guard_unlock'; echo $? > "$D/rc" ) 2> /dev/null &
until_ 'ls "$D"/heavy.queue/* > /dev/null 2>&1'; echo 100 > "$D/free"; sleep 13
a=$([ -e "$D/rc" ] && echo dead || echo waits); echo 5000 > "$D/free"; touch "$D/go"; until_ '[ -e "$D/rc" ]'
check "a script that waits for a heavy slot ($a, exit $(cat "$D/rc" 2>/dev/null))" '[ "$a" = waits ] && [ "$(cat "$D/rc")" = 0 ]'
sleep 0 & dead=$!; wait $dead; : > "$D/mark.q.$dead"; : > "$D/mark2.q.$$"
check "a waiter that died waits no more" '! _guard_is_queued "$D/mark" && _guard_is_queued "$D/mark2"' ) &

( part tests
# 6. unit tests in their queue
( . tools/lib/guard.sh; _guard_tests_env last; guard_lock 5 60; until [ -e "$D/go" ]; do sleep 0.2; done; guard_unlock ) > /dev/null 2>&1 & until_ '[ -s "$D/tests.lock/info" ]'
( guard_run 10 "$D/log" bash -c '. tools/lib/guard.sh; guard_tests true'; echo $? > "$D/rc" ) 2> /dev/null &
until_ 'ls "$D"/tests.queue/* > /dev/null 2>&1'; echo 100 > "$D/free"; sleep 13
a=$([ -e "$D/rc" ] && echo dead || echo waits); echo 5000 > "$D/free"; touch "$D/go"; until_ '[ -e "$D/rc" ]'
check "unit tests that wait for their turn ($a, exit $(cat "$D/rc" 2>/dev/null))" '[ "$a" = waits ] && [ "$(cat "$D/rc")" = 0 ]' ) &

wait
left=$(ls "${TMPDIR:-${TEMP:-/tmp}}"/guard_run.$$.* 2>/dev/null | wc -l)
check "no mark is left behind ($left)" '[ "$left" = 0 ]'
if [ -e "$T/fails" ]; then echo "RESULT: FAILED ($(wc -l < "$T/fails"))"; rc=1; else echo "RESULT: ok"; rc=0; fi
rm -rf "$T"; exit $rc
