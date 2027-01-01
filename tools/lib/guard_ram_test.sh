#!/usr/bin/env bash
# Self-test of the RAM promised to jobs that just started (#3282, guard.sh _guard_growth_into): made-up free RAM, seconds.
#   bash tools/lib/guard_ram_test.sh
cd "$(dirname "${BASH_SOURCE[0]}")/../.." || exit 1
D=$(mktemp -d); trap 'kill $(jobs -p) 2>/dev/null; rm -rf "$D"' EXIT
export GUARD_HOLDS_EACH=1 GUARD_USED_S=0 GUARD_OWN=1 GUARD_LOCK_DIR=$D/heavy.lock BUILD_LOCK_DIR=$D/build.lock TESTS_LOCK_DIR=$D/tests.lock GUARD_SLOTS=2 GUARD_POLL=1 GUARD_STALE=60 GUARD_GAME_DIR=$D/none GAMING_GUARD_DIR=$D/none
unset GUARD_LOCK_HELD GUARD_SLOT GUARD_QUEUE_DIR GUARD_SMALL GUARD_NEED_MB BUILD_LANE UseSharedCompilation GUARD_GROW_S
export GUARD_GROW_FADE_S=0   # whole until 300 s, but where it is tested
source tools/lib/guard.sh
fails=0; ok() { if [ "$2" = "$3" ]; then echo "ok    $1"; else echo "FAIL  $1: got '$2', wanted '$3'"; fails=$((fails + 1)); fi; }
guard_ram_cap_mb() { echo 0; }
_guard_free_into() { GUARD_FREE=$(cat "$D/free"); }
_guard_hold_mb() { local n=0 m=0; read -r n 2>/dev/null < "$D/used.$1"; [ -n "${2:-}" ] && read -r m 2>/dev/null < "$D/used.compiler"; echo $(( ${n:-0} + ${m:-0} )); }
sleep 300 & a=$!; sleep 300 & b=$!
now=$(date +%s)
slot() { # <dir> <pid> <asked, s ago> <MB> <let in, s ago, or ->
  mkdir -p "$1"; echo "$2" > "$1/pid"; echo "$now" > "$1/beat"; printf 'started=%s\nmax_hold=9999\nwhat=t\nsmall=0\n' "$now" > "$1/info"
  _guard_promise "$1" "$2 $now" $(( now - $3 )) "$4" "$([ "$5" = - ] && echo 0 || echo $(( now - $5 )))"; }
# (the clock stands still in here: on a busy PC the script outlived its 5 min, and its 10 s)
grown() { _guard_now_into() { _guard_now=$now; }; _guard_growth_into "${1:-$D/heavy.lock.1}" "${3:-$now}" "${2:-}"; echo "$GUARD_GROWTH"; }
ok "nobody: nothing" "$(grown)" 0
slot "$D/heavy.lock" $a 20 4000 10
ok "one that just started counts whole" "$(grown)" 4000
echo 1500 > "$D/used.$a"; ok "what it uses already is not counted twice" "$(grown)" 2500
# one look for all who wait (#3521): kept GUARD_USED_S, not for a job it did not ask about
slot "$D/heavy.lock" $a 20 4000 10; echo 1000 > "$D/used.$a"
got=$( GUARD_USED_S=100; grown; echo 3000 > "$D/used.$a"; grown; slot "$D/heavy.lock.2" $b 20 1000 10; grown; rm -rf "$D"/heavy.lock.2*; GUARD_USED_S=0; grown )
ok "the look at the jobs' memory is shared" "$(echo $got)" "3000 3000 2000 1000"; rm -f "$D/heavy.lock.used"
if _guard_windows; then got=$(_guard_holds_windows $$ $a:compiler | sed -E 's/ [1-9][0-9]*$/ some/'); ok "one look for several jobs" "$(echo $got)" "$$ some $a:compiler some"; fi
# both ways of asking agree: a process that stands still, to 3 MB; the compiler server's group has the same members
if _guard_windows; then
  one=$(_guard_holds_windows $a $b); two=$(GUARD_HOLDS_PS=1 _guard_holds_windows $a $b)
  ok "Windows asked directly says what PowerShell says" "$(paste -d' ' <(echo "$one") <(echo "$two") | awk '{ d = $2 - $4; if ($1 == $3 && $2 > 0 && d < 4 && d > -4) n++ } END { print n + 0 }')" 2
fi
faded() { slot "$D/heavy.lock" $a 400 4000 "$1"; echo "$2" > "$D/used.$a"; ( GUARD_GROW_FADE_S=150; grown ); }
ok "what it has not taken counts less by the second, a quarter at the end" "$(faded 0 1000) $(faded 30 0) $(faded 90 1000) $(faded 90 3000) $(faded 200 0) $(faded 299 0) $(faded 300 0)" "3000 3200 1600 1000 1000 1000 0"
slot "$D/heavy.lock" $a 20 4000 10
echo 4700 > "$D/used.$a"; ok "one past its need takes nothing off" "$(grown)" 0
echo 1000 > "$D/used.$a"; slot "$D/build.lock" $b 30 5000 -
ok "a build that waits for its own counts too, in its lane" "$(grown)" 8000
ok "never for itself" "$(grown "$D/build.lock")" 3000
rm -rf "$D"/build.lock*; slot "$D/tests.lock" $b -5 5000 -; ok "nor who asked later: two never wait for each other" "$(grown)" 3000; rm -rf "$D"/tests.lock*
# the game's build goes first (#3420)
slot "$D/build.lock" $b -5 5000 -; ok "but the game's build, which goes first" "$(grown)" 8000
ok "for 5 min at most" "$(grown "" "" $(( now - 400 )))" 0
ok "a small build is held up for a minute" "$(grown "" 60 $(( now - 50 ))) $(grown "" 60 $(( now - 70 )))" "5000 0"
slot "$D/build.lock" $b 20 5000 10; ok "but longer by one that was let in and still grows" "$(grown "" 60 $(( now - 70 )))" 5000; slot "$D/build.lock" $b -5 5000 -
slot "$D/heavy.lock" $a 20 4000 -; ok "it waits for no one who waits too" "$(grown "$D/build.lock")" 0
slot "$D/heavy.lock" $a 20 4000 10; ok "but for one that was let in" "$(grown "$D/build.lock")" 3000
slot "$D/build.lock" $b 900 5000 -; ok "the game's build as long as it waits" "$(grown)" 8000
ok "but for no one longer than 5 min" "$(grown "" "" $(( now - 400 )))" 0
rm -rf "$D"/build.lock*; slot "$D/tests.lock" $b 900 5000 -; ok "nor one that has waited 5 min" "$(grown)" 3000; rm -rf "$D"/tests.lock*
slot "$D/build.lock" $b 900 5000 400; ok "nor one started 5 min ago" "$(grown)" 3000
echo 3300 > "$D/used.compiler"; slot "$D/build.lock" $b 900 5000 10; ok "a build's compiler, a server beside it, is not counted twice" "$(grown)" 4700
rm -f "$D/used.compiler"; slot "$D/build.lock" $$ 20 5000 10; ok "nor the job this one runs in" "$(grown)" 3000
slot "$D/build.lock" 999999 20 5000 10; ok "nor a dead one" "$(grown)" 3000
echo 12345 > "$D/build.lock/pid"; ok "nor what a slot's last owner left" "$(grown)" 3000
rm -rf "$D"/build.lock*; ok "GUARD_GROW_S=0 turns it off" "$(GUARD_GROW_S=0 grown)" 0

# through the two doors: a run and a build. $a holds slot 0 and has 3000 MB to grow
again() { now=$(date +%s); slot "$D/heavy.lock" $a 20 4000 10; }
wants() { # <free MB> <cmd...>: did it start
  again
  echo "$1" > "$D/free"; shift; rm -f "$D/ran"; ( GUARD_NEED_WAIT=2 BUILD_RAM_WAIT=2 "$@" ) > /dev/null 2>> "$D/err"; [ -e "$D/ran" ] && echo started || echo waits; }
run() { guard_lock 20 60; GUARD_NEED_MB=4000 guard_run 30 "$D/log" touch "$D/ran"; guard_unlock; }
ok "a run waits while another still grows into the free RAM" "$(wants 6500 run)" waits
ok "it says so" "$(grep -c '3000 of it for jobs that just started' "$D/err" | sed 's/[1-9][0-9]*/yes/')" yes
ok "and starts with room for both" "$(wants 7100 run)" started
export BUILD_NEED_MB=6000
ok "so does a build of the game" "$(BUILD_LANE=game wants 8000 guard_build touch "$D/ran") $(BUILD_LANE=game wants 9100 guard_build touch "$D/ran")" "waits started"
# a hold's later launches (#3446)
twice() { # <free MB for the first> <for the second> [a program that runs beside them]: did the second start at once, and what it says
  local beside=; again; echo "$1" > "$D/free"; rm -f "$D/ran" "$D/log2"
  ( guard_lock 20 60; [ -n "${3:-}" ] && { cp "$(command -v sleep)" "$D/prog.exe"; "$D/prog.exe" 60 & beside=$!; }
    GUARD_NEED_MB=4000 GUARD_NEED_WAIT=2 guard_run 30 "$D/log" true; echo "$2" > "$D/free"
    GUARD_NEED_MB=4000 GUARD_LATER_WAIT=${LATER:-2} guard_run 30 "$D/log2" touch "$D/ran"
    GUARD_NEED_MB=4000 GUARD_LATER_WAIT=${LATER:-2} GUARD_LATER_MAX=3 guard_run 30 "$D/log3" true
    [ -n "$beside" ] && kill $beside; guard_unlock ) > /dev/null 2>> "$D/err"
  echo "$([ -e "$D/ran" ] && echo started || echo not) $(grep -c 'later launch' "$D/log2") $(grep -c 'waiting up to' "$D/log2")"; }
ok "a later launch with room starts at once" "$(twice 7100 7100)" "started 0 0"
ok "one without waits, then starts as before" "$(twice 7100 5000)" "started 1 1"
ok "but no longer than its hold may in all" "$(grep -oE 'waiting up to [0-9]+' "$D/log3")" "waiting up to 1"
ok "a script under set -u too" "$(set -u; twice 7100 5000)" "started 1 1"
ok "not beside a program of its own hold" "$(twice 7100 5000 beside)" "started 0 0"
ok "a free slot leaves no promise that counts" "$(rm -rf "$D/heavy.lock"; grown "$D/heavy.lock")" 0

# the compiler server
_guard_compiler_mb() { cat "$D/server"; }; shared() { echo "$1" > "$D/free"; echo "$2" > "$D/server"; guard_shared_compiler; }
ok "server: 10 GB free, or what it holds less" "$(shared 10300 '') $(shared 8000 '') $(shared 8000 300) $(shared 6000 5000) $(shared 3000 9000)" "true false false true false"
[ $fails = 0 ] && echo "guard_ram RESULT: ok" || echo "guard_ram RESULT: $fails FAILED"
exit $(( fails > 0 ))
