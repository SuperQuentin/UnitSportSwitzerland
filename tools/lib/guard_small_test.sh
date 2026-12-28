#!/usr/bin/env bash
# Self-test of the small-job slot (GUARD_SMALL=1 in guard.sh; no Godot, a private lock, ~1 min): who may use it, its
# number, its order, both limits, RAM, a game, the off switch, builds, and a waiter on guard.sh from before it.
# Usage: bash tools/lib/guard_small_test.sh [part...]   (who second mem two time ram order short build old)   -> prints RESULT: ok / RESULT: FAILED
cd "$(dirname "$0")/../.." || exit 1
T=$(mktemp -d) || exit 1
wanted=" $* "; want() { [ "$wanted" = "  " ] || [[ $wanted == *" $1 "* ]]; }
export GUARD_OWN=1   # this checkout's guard.sh, not origin/main's (#2700)
export GUARD_GROW_S=0 GUARD_SLOTS=1 GUARD_BEAT=1 GUARD_STALE=20 GUARD_POLL=1 GUARD_NEED_MB=0 GUARD_NEED_WAIT=4 GUARD_SMALL_MIN_GB=0 GUARD_SMALL_FLOOR_MB=1 GUARD_MIN_FREE_MB=1 GUARD_SMALL_EVERY=1
export GUARD_SMALL_SLOTS=1   # one, whatever RAM the PC has free: "second" is about the other
export GAMING_GUARD_DIR=/nonexistent
unset GUARD_LOCK_HELD GUARD_SLOT GUARD_SMALL GUARD_QUEUE_DIR
PY=python; "$PY" -c "" 2>/dev/null || PY=python3   # python3 on Windows can be the Store's stub
report() { if eval "$2"; then echo "ok   $1"; else echo "FAIL $1"; echo "$1" >> "$T/fails"; fi; }
# each part on a lock of its own, so they run side by side; big holds its one normal slot
part() { export GUARD_LOCK_DIR=$T/$1.lock; unset GUARD_QUEUE_DIR _guard_lock_base; . tools/lib/guard.sh; }
big() { ( guard_lock 5 300; sleep 100 ) > /dev/null 2>&1 & big=$!; until [ -s "$GUARD_LOCK_DIR/info" ]; do sleep 0.2; done; }
end() { kill "$big" 2>/dev/null; wait 2>/dev/null; }

want who && ( part who; big
  out=$( GUARD_SMALL=1; guard_lock 30 300 2>/dev/null && echo "$GUARD_SLOT $GUARD_LOCK_DIR"; guard_unlock )
  report "a small job runs beside a long one, slot 4 (${out%% *})" '[ "$out" = "4 $T/who.lock.small" ]'
  report "its slot is free afterwards" '[ ! -e "$T/who.lock.small" ]'
  ( guard_lock 6 300 ) > /dev/null 2>&1; rc=$?
  report "a job that does not say so waits (rc $rc)" '[ $rc = 1 ]'
  touch "$T/who.lock.nosmall"; ( GUARD_SMALL=1; guard_lock 6 300 ) > /dev/null 2>&1; rc=$?; rm -f "$T/who.lock.nosmall"
  report "the off switch: waits (rc $rc)" '[ $rc = 1 ]'
  mkdir -p "$T/game"; printf 'game=x.exe\nroom=1\nlevel=calm\nowner=\nbeat=%s\n' "$(( $(date +%s) + 50 ))" > "$T/game/state"
  ( GUARD_GAME_DIR=$T/game GUARD_SMALL=1; guard_game_into; [ -n "$GUARD_GAME" ] && ! _guard_small_ok ); rc=$?
  report "no small slot while a person plays" '[ $rc = 0 ]'
  ( GUARD_SMALL=1 GUARD_SLOTS=5; _guard_small_ok ); rc=$?
  report "none with five normal slots: its number is taken" '[ $rc = 1 ]'
  end ) &
want second && ( part second; big; export GUARD_SMALL_SLOTS=2 GUARD_SMALL_FLOOR_MB=2500
  first() { ( GUARD_SMALL=1; guard_lock 30 300; sleep 100 ) > /dev/null 2>&1 & first=$!; until [ -s "$T/second.lock.small/info" ]; do sleep 0.2; done; }
  ask() { ( free=$1; _guard_free_into() { GUARD_FREE=$free; }; GUARD_SMALL=1; guard_lock 5 300 2>/dev/null && echo "$GUARD_SLOT ${GUARD_LOCK_DIR##*/}"; guard_unlock ); }
  first
  got=$(ask 8644); report "a second small job beside the first, slot 5 ($got)" '[ "$got" = "5 second.lock.small2" ] && [ ! -e "$T/second.lock.small2" ]'
  got=$(ask 8643); report "not without the RAM for both at their limit ($got)" '[ -z "$got" ]'
  got=$(GUARD_SMALL_SLOTS=1 ask 99999); report "GUARD_SMALL_SLOTS=1: one ($got)" '[ -z "$got" ]'
  touch "$T/second.lock.nosmall"; got=$(ask 99999); rm -f "$T/second.lock.nosmall"; report "the off switch is for both ($got)" '[ -z "$got" ]'
  got=$( ( _guard_free_into() { GUARD_FREE=99999; }; GUARD_SMALL=1; guard_lock 9 300 2>/dev/null; guard_status | grep -c "small-job slot held"
    unset GUARD_LOCK_HELD; _guard_have_lock=0; ( unset GUARD_SLOT; _guard_held_above && echo "$GUARD_SLOT" ); _guard_have_lock=1; guard_unlock ) | tr '\n' ' ')
  report "both are listed, and a child finds its own ($got)" '[ "$got" = "2 5 " ]'
  got=$( ( guard_lock 1 300 ) 2>&1 | grep -c "GUARD_SMALL=1 uses" ); report "a run that waits undeclared is told, once ($got)" '[ "$got" = 1 ]'
  kill "$first" 2>/dev/null; end ) &
want mem && ( part mem; big
  ( GUARD_SMALL=1 GUARD_SMALL_MB=200; guard_lock 30 300; s=$GUARD_SLOT
    guard_run 60 "$T/m1" "$PY" -c 'import time; a = b"x" * (400 << 20); time.sleep(50)'; a=$?
    guard_run 60 "$T/m2" touch "$T/after"; echo "$s $a $?" > "$T/mem"; guard_unlock ) 2>/dev/null
  got=$(cat "$T/mem")
  report "over its memory: stopped with 137, and nothing more starts ($got)" '[ "$got" = "4 137 137" ] && [ ! -e "$T/after" ] && grep -q "uses [0-9]* MB" "$T/m1"'
  end ) &
want two && ( part two; big
  ( GUARD_SMALL=1 GUARD_SMALL_MB=500; guard_lock 30 300
    for i in 1 2; do guard_run 60 "$T/t$i" "$PY" -c 'import time; a = b"x" * (350 << 20); time.sleep(50)' & r[i]=$!; done
    wait "${r[1]}"; a=$?; wait "${r[2]}"; echo "$a $?" > "$T/two"; guard_unlock ) 2>/dev/null
  got=$(cat "$T/two")
  report "its processes count together: a server and a client, each under the limit ($got)" '[ "$got" = "137 137" ]'
  end ) &
want time && ( part time; big; t0=$SECONDS
  ( GUARD_SMALL=1 GUARD_SMALL_S=3; guard_lock 30 300; guard_run 60 "$T/l1" "$PY" -c 'import time; time.sleep(50)'; echo $? > "$T/time"; guard_unlock ) 2>/dev/null
  got=$(cat "$T/time")
  report "over its time: stopped with 124 ($got, $(( SECONDS - t0 ))s)" '[ "$got" = 124 ] && [ $(( SECONDS - t0 )) -lt 45 ]'
  GUARD_SMALL_MB=99999 GUARD_SMALL_S=99999 _guard_small_limits_into
  report "the limits cannot be raised ($_guard_small_mb MB, $_guard_small_s s)" '[ "$_guard_small_mb $_guard_small_s" = "3072 600" ]'
  end ) &
want ram && ( part ram; big
  ( GUARD_SMALL=1 GUARD_SMALL_FLOOR_MB=99999999; guard_ram_cap_mb() { echo 0; }; guard_lock 30 300; guard_run 60 "$T/r1" touch "$T/ran"; echo $? > "$T/ram"; guard_unlock ) 2>/dev/null
  report "short of RAM: not started, 75 ($(cat "$T/ram"))" '[ "$(cat "$T/ram")" = 75 ] && [ ! -e "$T/ran" ]'
  ( GUARD_SMALL=1; guard_lock 30 300; guard_run 60 "$T/r2" touch "$T/ran"; echo $? > "$T/ram"; guard_unlock ) 2>/dev/null
  report "a job inside its limits just runs ($(cat "$T/ram"))" '[ "$(cat "$T/ram")" = 0 ] && [ -e "$T/ran" ]'
  end ) &
want order && ( part order; : > "$T/seq"; big
  # a small job holds the small slot; two more queue behind an undeclared waiter, and are served in their order
  ( GUARD_SMALL=1; guard_lock 30 300; sleep 6; guard_unlock ) 2>/dev/null & until [ -s "$T/order.lock.small/info" ]; do sleep 0.2; done
  ( guard_lock 40 300 && echo big >> "$T/seq"; guard_unlock ) 2>/dev/null & until [ "$(ls "$GUARD_QUEUE_DIR" | wc -l)" -ge 1 ]; do sleep 0.2; done
  for i in 1 2; do ( GUARD_SMALL=1; guard_lock 60 300 && echo "s$i" >> "$T/seq"; sleep 1; guard_unlock ) 2>/dev/null & until [ "$(ls "$GUARD_QUEUE_DIR" | wc -l)" -ge $(( i + 1 )) ]; do sleep 0.2; done; done
  for _ in $(seq 40); do [ "$(wc -l < "$T/seq" 2>/dev/null || echo 0)" -ge 2 ] && break; sleep 1; done
  got=$(tr '\n' ' ' < "$T/seq"); report "small jobs in their order, past a long one waiting ($got)" '[ "$got" = "s1 s2 " ]'
  end ) &
want short && ( part short; : > "$T/short"; big
  # behind a small job that runs: a long one, then a bench; the bench goes first
  ( GUARD_SMALL=1; guard_lock 30 300; sleep 8; guard_unlock ) 2>/dev/null & until [ -s "$T/short.lock.small/info" ]; do sleep 0.2; done
  n=0; for w in "checks (~6-10 min)" "bench (~40 s)"; do n=$(( n + 1 ))
    ( GUARD_SMALL=1 GUARD_WHAT=$w; guard_lock 60 300 && echo "${w%% *}" >> "$T/short"; sleep 1; guard_unlock ) 2>/dev/null & until [ "$(ls "$GUARD_QUEUE_DIR" | wc -l)" -ge $n ]; do sleep 0.2; done; done
  for _ in $(seq 40); do [ "$(wc -l < "$T/short")" -ge 2 ] && break; sleep 1; done
  got=$(tr '\n' ' ' < "$T/short"); report "a bench passes the long one before it ($got)" '[ "$got" = "bench checks " ]'
  got=$(for w in "x (~40 s)" "x (~3 min)" "x (~6-12 min)" "~1 min" "x"; do _guard_small_says_into "$w"; printf '%s ' "$_guard_says"; done; GUARD_SMALL_S=90; _guard_small_says_into "x (~3 min)"; echo "$_guard_says")
  report "what a job says it takes ($got)" '[ "$got" = "40 180 600 60 300 90" ]'
  # turns told from tickets alone; every PID is this live shell's
  Q=$T/turns; mkdir -p "$Q"; me=$BASHPID; now=$(date +%s)
  ticket() { printf 'pid=%s\nwhat=x\nsmall=1\n%s' "$me" "${2:+due=$2
}" > "$Q/$(printf '%020d' "$1")-$me"; }
  turn() { ( GUARD_QUEUE_DIR=$Q; _guard_ticket=$Q/$(printf '%020d' "$1")-$me; _guard_small_turn && echo yes || echo no ); }
  ticket 1 $(( now + 3600 )); ticket 2 $(( now + 900 )); ticket 3 $(( now + 4000 ))
  got="$(turn 1) $(turn 2) $(turn 3)"; report "the lowest due has the turn, alone ($got)" '[ "$got" = "no yes no" ]'
  ticket 4; got="$(turn 1) $(turn 2) $(turn 3) $(turn 4)"; report "a waiter from before, younger than others: passed ($got)" '[ "$got" = "no yes no no" ]'
  ticket 0; got="$(turn 0) $(turn 1) $(turn 2) $(turn 3) $(turn 4)"; report "the oldest of all: its turn, alone ($got)" '[ "$got" = "yes no no no no" ]'
  end ) &
want build && ( part build
  ( export GUARD_SMALL=1 BUILD_LOCK_DIR=$T/b.lock BUILD_NEED_MB=1
    seen() { echo "$GUARD_SMALL" > "$T/bs"; }; guard_build seen
    guard_build sleep 100 & until [ -s "$T/b.lock/info" ]; do sleep 0.2; done
    BUILD_WAIT=2 guard_build true; echo "$?" > "$T/build"; _guard_kill_tree $! ) > /dev/null 2>&1
  report "GUARD_SMALL gives no second build ($(cat "$T/build")), and the build still sees it ($(cat "$T/bs"))" '[ "$(cat "$T/build")" = 75 ] && [ "$(cat "$T/bs")" = 1 ]' ) &
if git show 302444315:tools/lib/guard.sh > "$T/old.sh" 2>/dev/null; then
want old && ( part old; big
  ( . "$T/old.sh"; export GUARD_SMALL=1; guard_lock 5 300 ) > /dev/null 2>&1; rc=$?
  report "guard.sh from before: waits, never takes it (rc $rc)" '[ $rc = 1 ] && [ ! -e "$T/old.lock.small" ]'
  ( GUARD_SMALL=1; guard_lock 30 300; sleep 60 ) > /dev/null 2>&1 & small=$!; until [ -s "$T/old.lock.small/info" ]; do sleep 0.2; done
  kill "$big"; got=$( . "$T/old.sh"; guard_lock 30 300 > /dev/null 2>&1 && echo "$GUARD_SLOT"; guard_unlock )
  report "and takes a normal slot beside a small job (slot $got)" '[ "$got" = 0 ]'
  kill "$small" 2>/dev/null; end ) &
fi
wait
n=$( [ -f "$T/fails" ] && wc -l < "$T/fails" || echo 0 ); rm -rf "$T"
[ "$n" -eq 0 ] && echo "RESULT: ok" || echo "RESULT: FAILED ($n)"
