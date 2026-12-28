#!/usr/bin/env bash
# Test of the order of the heavy-run queue in tools/lib/guard.sh (no Godot, a private lock, ~20 s): what a run says it
# takes, short ones first within limits, and beside waiters on a guard.sh from before, which go by age.
# Usage: bash tools/lib/guard_order_test.sh   -> prints RESULT: ok / RESULT: FAILED
cd "$(dirname "$0")/../.." || exit 1
tmp="${TMPDIR:-${TEMP:-/tmp}}/unitsport-guard-order.$$"
mkdir -p "$tmp/heavy.queue"
export GUARD_OWN=1   # this checkout's guard.sh, not origin/main's (#2700)
export GUARD_LOCK_DIR="$tmp/heavy.lock" GUARD_QUEUE_DIR="$tmp/heavy.queue" GUARD_SLOTS=1 GAMING_GUARD_DIR=/nonexistent
unset GUARD_SMALL GUARD_KEEP_PLACE GUARD_LOCK_HELD
. tools/lib/guard.sh
fails=0
check() { if eval "$2"; then echo "ok   $1"; else echo "FAIL $1"; fails=$((fails + 1)); fi; }
sleep 600 & live=$!   # every ticket's process
trap 'kill $live 2>/dev/null; rm -rf "$tmp"' EXIT

# short first: the ticket's turn is when it queued plus twice what it says it takes (60 min at most, 20 unsaid)
rm -f "$GUARD_QUEUE_DIR"/*
says() { _guard_says_into "$1"; echo -n "${_guard_says:-none} "; }
got=$(says "a (~25 min, 5 GB)"; says "b ~6-12 min"; says "~40 s"; says "(~2 h)"; says "~3 minutes"; says "~1.5 h"
  says "4 places (~4 min a place)"; says "~5 min each"; says "~2 min/shot"; says "3 pictures"; says "~4 shots")
check "what a run says it takes ($got)" '[ "$got" = "1500 720 40 7200 180 3600 none none none none none " ]'
# a ticket as guard_lock makes it, queued $1 s after the first; $3 = old: one of a guard.sh from before, without a turn
T0=$(( $(date +%s) - 9000 ))
put() { local t=$(( T0 + $1 )) says turn=; _guard_says_into "$2"; says=${_guard_says:-1200}; [ "$says" -le 3600 ] || says=3600
  [ "${3:-}" = old ] || turn=$'\n'"turn=$(( t + 2 * says ))"
  printf 'pid=%s\nqueued=%s\nwhat=%s%s\nsmall=0\n' "$live" "$t" "$2" "$turn" > "$GUARD_QUEUE_DIR/$(printf '%020d' "${t}000000000")-$live"; }
listed() { guard_status | sed -n 's/^\[guard\] queue [0-9]*: PID [0-9]* (\([a-z0-9]*\).*/\1/p' | tr '\n' ' '; }
# which tickets have the turn now, with the slot free: by the code itself, each looked at as ours
turns() { local f w; for f in "$GUARD_QUEUE_DIR"/*; do w=$(sed -n 's/^what=\([a-z0-9]*\).*/\1/p' "$f")
  ( _guard_ticket=$f; _guard_my_turn x 60 ) 2>/dev/null && echo -n "$w "; done; }
put 0 "long ~45 min"; put 600 "unsaid"; put 1200 "short ~5 min"; put 5000 "late ~5 min"
got=$(listed); check "a short run passes a long one, not when it comes 2 h later ($got)" '[ "$got" = "short unsaid long late " ]'
got=$(turns); check "and only the first has the turn ($got)" '[ "$got" = "short " ]'
got=$(GUARD_SLOTS=2 turns); check "two slots free: the first two ($got)" '[ "$got" = "unsaid short " ]'
rm -f "$GUARD_QUEUE_DIR"/*; put 0 "old1 ~3 min" old; put 60 "long ~2 h"; put 120 "old2 ~3 min" old; put 7300 "late ~1 min"
got=$(turns); check "beside waiters on the old code: age, and never nobody's turn ($got)" '[ "$got" = "old1 " ]'
rm -f "$GUARD_QUEUE_DIR"/*; put 0 "long ~2 h"; put 60 "old ~3 min" old; put 120 "short ~3 min"
got=$(turns); check "a short one passes both kinds ($got)" '[ "$got" = "short " ]'
rm -f "$GUARD_QUEUE_DIR"/*
( _guard_ticket_new "x ~10 min" 60; f=$_guard_ticket; n=${f##*/}; sed -n 's/^turn=//p' "$f"; echo $(( 10#${n%%-*} / 1000000000 + 1200 )) ) > "$tmp/turn"
( _guard_lock_base=other; rm -f "$GUARD_QUEUE_DIR"/*; _guard_ticket_new "x ~10 min" 60; grep -c '^turn=' "$_guard_ticket" ) > "$tmp/lane"
check "guard_lock writes it, a build lane's ticket has none" '[ "$(sed -n 1p "$tmp/turn")" = "$(sed -n 2p "$tmp/turn")" ] && [ -s "$tmp/turn" ] && [ "$(cat "$tmp/lane")" = 0 ]'

[ "$fails" -eq 0 ] && echo "RESULT: ok" || echo "RESULT: FAILED ($fails)"
