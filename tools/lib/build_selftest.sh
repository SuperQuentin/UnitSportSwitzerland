#!/usr/bin/env bash
# Self-test of the build slot (guard_build, tools/build.sh; no compiler, ~1 min): commands of several shells never
# overlap, exit codes come through, a dead holder is taken over, RAM is waited for, a heavy slot stays the caller's.
# The lanes: build_lanes_test.sh.
# Usage: bash tools/lib/build_selftest.sh   -> prints RESULT: ok / RESULT: FAILED
cd "$(dirname "$0")/../.." || exit 1
D=$(mktemp -d) || exit 1
export GUARD_OWN=1   # this checkout's guard.sh, not origin/main's (#2700)
export GUARD_GROW_S=0 BUILD_LOCK_DIR=$D/build.lock GUARD_LOCK_DIR=$D/heavy.lock GUARD_SLOTS=1 GUARD_BEAT=1 GUARD_STALE=6 GUARD_POLL=1 BUILD_NEED_MB=1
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
bash tools/build.sh -- sleep 60 2>/dev/null & holder=$!; until [ -s "$BUILD_LOCK_DIR/info" ]; do sleep 0.2; done
BUILD_WAIT=2 guard_build true 2>/dev/null; rc=$?
check "the turn never came: 75 (rc $rc)" '[ $rc = 75 ]'
GUARD_WAIT=2 guard_build true 2>/dev/null; rc=$?; check "one limit for every queue, GUARD_WAIT ($rc)" '[ $rc = 75 ]'
_guard_kill_tree "$holder" 2>/dev/null; wait 2>/dev/null

# 6. a build in a build goes on; the caller's heavy slot is kept, and the command sees it, not the build's
t0=$SECONDS; bash tools/build.sh -- bash tools/build.sh -- true 2>/dev/null; rc=$?
check "a build inside a build does not wait on itself ($(( SECONDS - t0 ))s)" '[ $rc = 0 ] && [ $(( SECONDS - t0 )) -le 20 ]'
guard_lock 5 60 2>/dev/null; mine=$(_guard_lock_pid)
seen=$(show() { echo "$GUARD_LOCK_DIR $_guard_have_lock ${GUARD_LOCK_HELD:-none}"; }; guard_build show 2>/dev/null)
check "the command keeps the caller's heavy slot ($seen)" '[ "$seen" = "$D/heavy.lock 1 none" ]'
check "and so does the caller" '[ "$(_guard_lock_pid)" = "$mine" ] && [ -d "$D/heavy.lock" ]'
guard_unlock 2>/dev/null

rm -rf "$D"
[ "$fails" -eq 0 ] && echo "RESULT: ok" || echo "RESULT: FAILED ($fails)"
