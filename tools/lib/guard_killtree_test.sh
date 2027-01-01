#!/usr/bin/env bash
# guard.sh (#2280): what a slot holder starts dies with its timeout and with its slot. A dummy "Godot" (a
# copy of ping.exe on Windows, a native Windows child; of sleep elsewhere) that would outlive a 10 s
# timeout or its holder's slot, started the ways real scripts start one:
#   timeout   guard_run on `env X=1 fakegodot ... | tee | grep` (tools/trailer.sh's shape: its Godot ran on
#             1h40 past the timeout) and on `cmd //c fakegodot` (a native parent with a native child)
#   release   a holder leaves fakegodot running in the background and calls guard_unlock
#   taken     a holder's slot is taken over while its fakegodot runs (held past its max)
#   need      a holder's first run waits for GUARD_NEED_MB free before it starts, and gives up (75) unstarted
# Each case fails if a fakegodot is still alive 3 s after. A scratch lock and queue, never the real slot.
# Run: bash tools/lib/guard_killtree_test.sh   (about 50 s)
set -u
here=$(cd "$(dirname "$0")" && pwd)
tmp=$(mktemp -d)
export GUARD_OWN=1   # this checkout's guard.sh, not origin/main's (#2700)
export GUARD_LOCK_DIR="$tmp/heavy.lock" GUARD_QUEUE_DIR="$tmp/heavy.queue" GUARD_BEAT=1 GUARD_STALE=4 GUARD_SLOTS=1 GUARD_AUTO_LOCK=0
export GAMING_GUARD_DIR=/nonexistent   # not the installed gaming guard: a game running now must not hold these tests
. "$here/guard.sh"
fails=0
if _guard_windows; then
  cp "$(cygpath -u "${SYSTEMROOT:-C:/Windows}")/System32/PING.EXE" "$tmp/fakegodot.exe"
  fake=("$tmp/fakegodot.exe" -n 60 127.0.0.1)
  wtmp=$(cygpath -w "$tmp")
  alive() { powershell -NoProfile -c "@(Get-CimInstance Win32_Process -Filter \"Name='fakegodot.exe'\" | ? { \$_.ExecutablePath -like '$wtmp*' }).Count" | tr -dc '0-9'; }
  sweep() { powershell -NoProfile -c "Get-CimInstance Win32_Process -Filter \"Name='fakegodot.exe'\" | ? { \$_.ExecutablePath -like '$wtmp*' } | % { Stop-Process -Id \$_.ProcessId -Force }" 2>/dev/null; }
else
  cp "$(command -v sleep)" "$tmp/fakegodot"
  fake=("$tmp/fakegodot" 60)
  alive() { pgrep -f "^$tmp/fakegodot" | wc -l | tr -dc '0-9'; }
  sweep() { pkill -KILL -f "^$tmp/fakegodot" 2>/dev/null; }
fi
export FAKE="${fake[*]}" TMPD=$tmp
check() {   # name: no fakegodot left
  sleep 3
  local n; n=$(alive)
  if [ "${n:-0}" = 0 ]; then echo "[killtree] $1: ok"; else echo "[killtree] $1: FAILED, $n fakegodot still running"; fails=$(( fails + 1 )); sweep; fi
}

# timeout, trailer.sh's pipeline
guard_run 10 "$tmp/t1.log" bash -c 'env X=1 $FAKE 2>&1 | tee "$TMPD/t1.tee" | grep zzz; echo done'
[ $? = 124 ] || { echo "[killtree] timeout-pipeline: not a 124"; fails=$(( fails + 1 )); }
check timeout-pipeline
# timeout, a native parent with a native child
if _guard_windows; then
  guard_run 10 "$tmp/t2.log" cmd //c "$(cygpath -w "$tmp/fakegodot.exe") -n 60 127.0.0.1"
  check timeout-native-parent
fi

# release: a holder that leaves its Godot running
bash -c '. "'"$here"'/guard.sh"; guard_lock 60 600 || exit 1; $FAKE > /dev/null 2>&1 & sleep 2; guard_unlock; sleep 1' 2>"$tmp/release.err"
grep -q "released the slot" "$tmp/release.err" || { echo "[killtree] release: no kill logged"; cat "$tmp/release.err"; }
check release

# taken: the slot goes to someone else while the holder's Godot runs on (as the stale takeover does)
bash -c '. "'"$here"'/guard.sh"; guard_lock 60 600 || exit 1; $FAKE > /dev/null 2>&1 & sleep 30' 2>"$tmp/taken.err" & holder=$!
until [ -s "$GUARD_LOCK_DIR/pid" ]; do sleep 0.2; done
sleep 2
echo 999999 > "$GUARD_LOCK_DIR/pid"   # what a takeover leaves: another owner in the slot
sleep $(( GUARD_BEAT + 1 ))
grep -q "lost the slot" "$tmp/taken.err" || { echo "[killtree] taken: no kill logged"; cat "$tmp/taken.err"; }
check taken
_guard_kill_tree "$holder"

# need: a holder's first run waits for GUARD_NEED_MB before it starts, then gives up with 75, nothing started;
# a run the RAM is there for starts, and a later run of the same hold waits too but always starts (#3446)
export GUARD_LOCK_DIR="$tmp/need.lock" GUARD_QUEUE_DIR="$tmp/need.queue" GUARD_POLL=1 GUARD_RAM_RESERVE_MB=0
bash -c '. "'"$here"'/guard.sh"; guard_lock 60 600 || exit 1
  GUARD_NEED_MB=99999999 GUARD_NEED_WAIT=3 guard_run 10 "$TMPD/n1.log" touch "$TMPD/n1.ran"; echo "rc $?" > "$TMPD/n1.rc"
  guard_unlock' 2> /dev/null
if grep -q "rc 75" "$tmp/n1.rc" && [ ! -e "$tmp/n1.ran" ] && grep -q "not started" "$tmp/n1.log"; then echo "[killtree] need-starved: ok"
else echo "[killtree] need-starved: FAILED ($(cat "$tmp/n1.rc"), $(cat "$tmp/n1.log"))"; fails=$(( fails + 1 )); fi
bash -c '. "'"$here"'/guard.sh"; guard_lock 60 600 || exit 1
  GUARD_NEED_MB=1 guard_run 10 "$TMPD/n2.log" touch "$TMPD/n2.ran"
  GUARD_NEED_MB=99999999 GUARD_LATER_WAIT=3 guard_run 10 "$TMPD/n3.log" touch "$TMPD/n3.ran"; echo "rc $?" > "$TMPD/n3.rc"
  guard_unlock' 2> /dev/null
if [ -e "$tmp/n2.ran" ] && [ -e "$tmp/n3.ran" ] && grep -q "rc 0" "$tmp/n3.rc" && grep -q "a later launch" "$tmp/n3.log"; then echo "[killtree] need-later: ok"
else echo "[killtree] need-later: FAILED ($(cat "$tmp/n3.rc" 2>/dev/null), $(cat "$tmp/n3.log"))"; fails=$(( fails + 1 )); fi
# mixed code (#2305's first version wedged the slot): a holder whose run waited, released by code from before
# #2305 (rm pid/info/beat, then rmdir), leaves no slot behind; the next hold waits again (the old marker is not its)
bash -c '. "'"$here"'/guard.sh"; guard_lock 60 600 || exit 1
  GUARD_NEED_MB=1 guard_run 10 "$TMPD/n4.log" true
  _guard_beat_pid=; _guard_have_lock=0
  rm -f "$GUARD_LOCK_DIR/pid" "$GUARD_LOCK_DIR/info" "$GUARD_LOCK_DIR/beat"; rmdir "$GUARD_LOCK_DIR"' 2> /dev/null
if [ ! -d "$GUARD_LOCK_DIR" ]; then echo "[killtree] old-code release: ok"
else echo "[killtree] old-code release: FAILED, the slot is left with $(ls -A "$GUARD_LOCK_DIR")"; fails=$(( fails + 1 )); rm -rf "$GUARD_LOCK_DIR"; fi
bash -c '. "'"$here"'/guard.sh"; guard_lock 60 600 || exit 1
  GUARD_NEED_MB=99999999 GUARD_NEED_WAIT=2 guard_run 10 "$TMPD/n5.log" touch "$TMPD/n5.ran"; echo "rc $?" > "$TMPD/n5.rc"
  guard_unlock' 2> /dev/null
if grep -q "rc 75" "$tmp/n5.rc" && [ ! -e "$tmp/n5.ran" ]; then echo "[killtree] next hold waits again: ok"
else echo "[killtree] next hold waits again: FAILED ($(cat "$tmp/n5.rc"))"; fails=$(( fails + 1 )); fi

sweep
rm -rf "$tmp"
if [ "$fails" = 0 ]; then echo "[killtree] RESULT: ok"; else echo "[killtree] RESULT: FAILED $fails"; exit 1; fi
