#!/usr/bin/env bash
# Test of tools/lib/guard.sh's first-come, first-served queue (#2280), on a private lock (no Godot, ~40 s):
# four waiters and a greedy loop that retakes the slot the moment it lets go get it in ticket order; dead and
# stale tickets are skipped; a waiter on the old code (no ticket) neither breaks nor blocks the queue; a slot a
# parent holds counts as held (guard_lock and guard_run's auto lock) and is not released by the child; the auto
# lock holds 2700 s at most; `guard.sh status` prints the queue in order.
# Usage: bash tools/lib/guard_queue_test.sh   -> prints RESULT: ok / RESULT: FAILED
cd "$(dirname "$0")/../.." || exit 1
tmp="${TMPDIR:-${TEMP:-/tmp}}/unitsport-guard-queue.$$"
mkdir -p "$tmp"
export GUARD_OWN=1   # this checkout's guard.sh, not origin/main's (#2700)
export GUARD_LOCK_DIR="$tmp/heavy.lock" GUARD_QUEUE_DIR="$tmp/heavy.queue" GUARD_BEAT=1 GUARD_STALE=20 GUARD_SLOTS=1 GUARD_TICKET_STALE=40
# GUARD_STALE 20, not less: waiters poll every 2 s, and on a busy Git Bash one poll (a kill -0 and a stat a
# ticket) can take seconds; at 4 a live waiter was judged stale and re-queued at the back (#2369)
# tools/test.sh turns the auto lock off for its own jobs; this test checks it
export GUARD_AUTO_LOCK=1
# the wait for RAM before a slot's first run is guard_killtree_test.sh's: off here
export GUARD_NEED_MB=0
export GAMING_GUARD_DIR=/nonexistent   # not the installed gaming guard: a game running now must not hold these tests
. tools/lib/guard.sh
fails=0
check() { if eval "$2"; then echo "ok   $1"; else echo "FAIL $1"; fails=$((fails + 1)); fi; }
order=$tmp/order
pids=()
cleanup() { for p in "${pids[@]}"; do kill "$p" 2>/dev/null; done; wait 2>/dev/null; rm -rf "$tmp"; }
trap cleanup EXIT

# 1. a greedy loop holds the slot and retakes it at once; four waiters queue during its first hold
queued() { ls -A "$GUARD_QUEUE_DIR" 2>/dev/null | wc -l; }
# its first hold lasts until all four waiters have queued, however slow the machine is to start them
( for i in 1 2 3 4 5; do guard_lock 120 60 2>/dev/null || exit 1; echo G >> "$order"
    [ "$i" = 1 ] && until [ "$(queued)" -ge 4 ]; do sleep 0.2; done; sleep 3; guard_unlock; done ) &
pids+=($!)
until [ -d "$GUARD_LOCK_DIR" ]; do sleep 0.1; done
for w in 1 2 3 4; do
  ( guard_lock 120 60 2>/dev/null || exit 1; echo "W$w" >> "$order"; sleep 1; guard_unlock ) &
  pids+=($!)
  until [ "$(queued)" -ge "$w" ]; do sleep 0.1; done   # its ticket made before the next waiter starts: in this order
done
sleep 0.5
status=$(bash tools/lib/guard.sh status)
queued=$(echo "$status" | grep -c '^\[guard\] queue [0-9]')
check "status shows the holder and 4 waiters in order" \
  '[[ $status == *"slot 0/1 held"* ]] && [ "$queued" = 4 ] && [ "$(echo "$status" | grep "^\[guard\] queue 1:" | grep -c "PID ${pids[1]} ")" = 1 ]'
wait "${pids[@]}"
got=$(tr '\n' ' ' < "$order")
check "served in ticket order, the greedy loop behind them ($got)" '[[ $got == "G W1 W2 W3 W4 G G G G " ]]'
pids=()

# 2. a dead waiter's ticket and a stale one (its PID alive, no poll for 60 s) are older than ours: both skipped
mkdir -p "$GUARD_QUEUE_DIR"
bash -c 'exit 0' & dead=$!; wait "$dead"
sleep 300 & alive=$!; pids+=($alive)
printf 'pid=%s\nqueued=0\nwhat=dead\n' "$dead" > "$GUARD_QUEUE_DIR/00000000000000000001-$dead"
printf 'pid=%s\nqueued=0\nwhat=stale\n' "$alive" > "$GUARD_QUEUE_DIR/00000000000000000002-$alive"
touch -d '@'$(( $(date +%s) - 60 )) "$GUARD_QUEUE_DIR/00000000000000000002-$alive" 2>/dev/null \
  || touch -t "$(date -r $(( $(date +%s) - 60 )) +%Y%m%d%H%M.%S 2>/dev/null)" "$GUARD_QUEUE_DIR/00000000000000000002-$alive"
# took: the seconds guard_lock took, the unlock not counted (it walks the process tree for Godots left running)
took() { local t0=$SECONDS; ( guard_lock 20 > /dev/null && echo $(( SECONDS - t0 )); guard_unlock ) 2>/dev/null; }
t=$(took); rc=$?; [ -n "$t" ] || rc=1
check "dead and stale tickets skipped and removed (rc $rc, ${t}s)" \
  '[ "$rc" = 0 ] && [ "$t" -le 12 ] && [ -z "$(ls -A "$GUARD_QUEUE_DIR")" ]'

# 2b. a live waiter slow to poll (#2390: a paging machine): past GUARD_STALE but not GUARD_TICKET_STALE, its ticket
# is kept and stays ahead of ours; and a ticket whose mtime cannot be read (stat failed to fork) is never removed
age() { touch -d '@'$(( $(date +%s) - $2 )) "$1" 2>/dev/null \
  || touch -t "$(date -r $(( $(date +%s) - $2 )) +%Y%m%d%H%M.%S 2>/dev/null)" "$1"; }
slow=$GUARD_QUEUE_DIR/00000000000000000003-$alive
printf 'pid=%s\nqueued=0\nwhat=slow\n' "$alive" > "$slow"; age "$slow" 25
( guard_lock 5 > /dev/null 2>&1 ) && rc=0 || rc=1
check "a live ticket idle 25 s (GUARD_STALE 20, GUARD_TICKET_STALE 40) kept and ahead of ours (rc $rc)" \
  '[ "$rc" = 1 ] && [ -f "$slow" ]'
age "$slow" 600
out=$( stat() { return 1; }; _guard_ticket_new probe 60; _guard_my_turn probe 60; rm -f "$_guard_ticket" ) 2>&1
check "a ticket whose mtime reads 0 is not removed (${out:-no message})" '[ -f "$slow" ] && [ -z "$out" ]'
rm -f "$slow"

# 3. a waiter on the old code (no ticket: mkdir in a loop) takes the slot and lets it go; the queue goes on
( until mkdir "$GUARD_LOCK_DIR" 2>/dev/null; do sleep 0.5; done; echo "$BASHPID" > "$GUARD_LOCK_DIR/pid"; sleep 2
  rm -f "$GUARD_LOCK_DIR/pid"; rmdir "$GUARD_LOCK_DIR" ) & old=$!; pids+=($old)
sleep 0.5
t=$(took); rc=0; [ -n "$t" ] || rc=1
check "an old-code holder is waited for, then the slot passes (${t}s)" \
  '[ "$rc" = 0 ] && [ "$t" -ge 1 ] && [ "$t" -le 12 ]'

# 4. re-entrance: a child (a script that locks by itself) of the holder runs at once, under its lock
guard_lock 20 60 2>/dev/null
t0=$SECONDS
out=$(bash -c '. tools/lib/guard.sh; guard_lock 10 && echo "held=$GUARD_LOCK_HELD"; guard_unlock' 2>&1)
check "a child's guard_lock returns at once under its parent's slot ($(( SECONDS - t0 ))s)" \
  '[[ $out == *"held=nested"* ]] && [ $(( SECONDS - t0 )) -le 8 ]'
check "and its guard_unlock leaves the parent's lock alone" '[ "$(_guard_lock_pid)" = "$_guard_my_pid" ]'
out=$(bash -c '. tools/lib/guard.sh; guard_run 10 "'"$tmp"'/auto.log" true fake-godot && echo "held=$GUARD_LOCK_HELD"' 2>&1)
check "a child's auto lock (guard_run of a Godot) runs under it too ($(( SECONDS - t0 ))s)" \
  '[[ $out == *"held=nested"* ]] && [ $(( SECONDS - t0 )) -le 12 ] && [ "$(_guard_lock_pid)" = "$_guard_my_pid" ]'
guard_unlock

# 5. the auto lock holds 2700 s at most, whatever GUARD_AUTO_HOLD asks
hold=$(GUARD_AUTO_HOLD=10800 bash -c '. tools/lib/guard.sh; guard_run 10 "'"$tmp"'/auto.log" bash -c "sleep 3" fake-godot &
  for i in $(seq 50); do grep -q "^max_hold=" "$GUARD_LOCK_DIR/info" 2>/dev/null && break; sleep 0.2; done
  sed -n "s/^max_hold=//p" "$GUARD_LOCK_DIR/info"; wait' 2>/dev/null)
check "auto lock's max_hold capped at 2700 (got $hold)" '[ "$hold" = 2700 ]'
until [ ! -d "$GUARD_LOCK_DIR" ] || [ -n "$(_guard_stale_reason)" ]; do sleep 0.2; done

# 6. GUARD_KEEP_PLACE: a run started again takes its old ticket's place, and only that one; without a ticket, the back
sleep 60 & first=$!; sleep 60 & old=$!; sleep 60 & last=$!; pids+=($first $old $last)
for t in "10-$first" "20-$old" "30-$last"; do printf 'queued=0\nwhat=x\n' > "$GUARD_QUEUE_DIR/$(printf '%020d' "${t%-*}")-${t#*-}"; done
( GUARD_KEEP_PLACE=$old; _guard_ticket_new again 60 ) 2>/dev/null
places=$(ls "$GUARD_QUEUE_DIR" | sed 's/^0*//; s/-.*//' | tr '\n' ' ')
check "a restarted run keeps its place ($places)" '[ "$places" = "10 20 30 " ] && [ ! -e "$GUARD_QUEUE_DIR/$(printf "%020d" 20)-$old" ]'
( GUARD_KEEP_PLACE=999999; _guard_ticket_new gone 60 ) 2>/dev/null
places=$(ls "$GUARD_QUEUE_DIR" | sed 's/^0*//; s/-.*//' | head -3 | tr '\n' ' ')
check "a place that is gone: at the back" '[ "$places" = "10 20 30 " ] && [ "$(queued)" = 4 ]'

# 7. the old run still polls while a new one takes its place: a ticket removed between the look at it and the touch is
# not made again, empty, at the old place (that held one place twice, Dec 24 2026); the old run goes to the back
rm -f "$GUARD_QUEUE_DIR"/*
printf 'queued=0\nwhat=x\n' > "$GUARD_QUEUE_DIR/$(printf '%020d' 10)-$first"
gone=$GUARD_QUEUE_DIR/$(printf '%020d' 20)-$old; printf 'queued=0\nwhat=x\n' > "$gone"
out=$( eval "real_seen$(declare -f _guard_seen_live | sed '1s/.*/()/')"
  _guard_seen_live() { [[ $1 == "touched "* ]] || { real_seen "$@"; return; }; rm -f "$gone"; return 1; }
  _guard_ticket=$gone; _guard_my_turn again 60 && echo "its turn" ) 2>/dev/null
back=$(ls "$GUARD_QUEUE_DIR" | tail -1)
check "a place given up is not taken back by the old run's poll ($(ls "$GUARD_QUEUE_DIR" | tr '\n' ' '))" \
  '[ ! -e "$gone" ] && [ -z "$out" ] && [ "$(queued)" = 2 ] && [ -s "$GUARD_QUEUE_DIR/$back" ]'

[ "$fails" -eq 0 ] && echo "RESULT: ok" || echo "RESULT: FAILED ($fails)"
