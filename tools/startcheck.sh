#!/usr/bin/env bash
# How long the main thread stands while a world starts (#3399): every "[stall]" line from the start until the player is on
# the ground, of a game started as from the menus (loading screen, --at), of a server and of a client joining it.
#   CHUNKS=<real terrain dir> tools/startcheck.sh [solo|net|all] [lat,lon[@leaf folder] ...]     (default: all, at Riddes)
#   a leaf folder after a place: a region built apart, e.g. one that holds an airport (default: the chunk folder's own)
#   TRACE=1   also the stacks of every thread (dotnet-trace, about 1 GB beside each log): tools/startstacks.py <trace>.speedscope.json
#   MAX_MS=1000   what a frame may take
# RESULT: ok when no frame took longer. Real terrain: the PC's load shows in the numbers, run it with nothing beside it.
. "$(dirname "$0")/lib/twoclient.sh" startcheck
PORT=${PORT:-7894}
MAX_MS=${MAX_MS:-1000}
: "${CHUNKS:?set CHUNKS to the real terrain folder}"
WHAT=${1:-all}; shift || true
PLACES=("$@"); [ $# = 0 ] && PLACES=(46.1725,7.2235)
LOGS=(); BAD=0
trace() { # <log> <the words of the game's command line that name it>
  [ -n "${TRACE:-}" ] || return 0
  local pid i
  for i in $(seq 1 300); do
    # the game itself, never the _console launcher before it, which has no .NET
    pid=$(dotnet-trace ps 2>/dev/null | grep -F -- "$2" | grep -v _console | awk '{ print $1; exit }')
    [ -n "$pid" ] && break
    guard_nap 0.2
  done
  [ -n "$pid" ] || { echo "[startcheck] no process to trace for $2"; return 1; }
  dotnet-trace collect -p "$pid" --profile dotnet-sampled-thread-time --duration "${TRACE_FOR:-00:00:01:30}" --format Speedscope -o "${1%.log}.nettrace" > "${1%.log}_trace.log" 2>&1
}
until_ready() { # <log> <pid>: ready, then the seconds just after it, in which a player already walks
  local i
  for i in $(seq 1 1500); do
    grep -aq "\[world\] ready after\|RESULT: FAILED\|connection failed" "$1" 2>/dev/null && break
    kill -0 "$2" 2>/dev/null || break
    guard_nap 0.2
  done
  grep -aq "\[world\] ready after" "$1" || { echo "[startcheck] $1: never ready"; BAD=1; }
  guard_nap "${AFTER:-10}"
}
said() { # <what> <log>
  local over
  over=$(grep -a "^\[stall\]" "$2" | sed -E 's/.* stood ([0-9]+) ms .*/\1/' | awk -v m="$MAX_MS" '$1 > m')
  echo "[startcheck] $1: $(grep -ao "\[world\] ready after [0-9.,]* s" "$2" | tail -1) frames over $MAX_MS ms: $(echo ${over:-none})"
  [ -z "$over" ] || BAD=1
}
play() { # <log> <the client's arguments...>
  local log=$1 pid tracer=; shift
  : > "$log"
  tc_client 420 "$log" --windowed "$@" ${LEAVES[@]+"${LEAVES[@]}"} --chunks "$CHUNKS" --frame earth --style cartoon --time 10.5 &
  pid=$!
  if [ -n "${TRACE:-}" ]; then trace "$log" "$2" & tracer=$!; fi
  until_ready "$log" "$pid"
  [ -n "$tracer" ] && wait "$tracer"
  tc_stop "$pid"
}
n=0
for at in "${PLACES[@]}"; do
  n=$((n + 1))
  LEAVES=(); case $at in *@*) LEAVES=(--leaves "${at#*@}"); at=${at%%@*} ;; esac
  if [ "$WHAT" != net ]; then
    play "$OUT/startcheck_solo_$n.log" --at "$at"
    said "solo at $at" "$OUT/startcheck_solo_$n.log"
  fi
  if [ "$WHAT" != solo ]; then
    log=$OUT/startcheck_server_$n.log
    if [ -n "${TRACE:-}" ]; then trace "$log" --server & fi
    tc_server 900 420 "$log" --server --port $PORT --at "$at" ${LEAVES[@]+"${LEAVES[@]}"} --chunks "$CHUNKS" --frame earth --time 10.5
    play "$OUT/startcheck_joined_$n.log" --connect 127.0.0.1:$PORT --name Start
    [ -n "${TRACE:-}" ] && wait $(jobs -p | grep -vx "$SERVER") 2>/dev/null
    tc_stop "$SERVER"
    said "server at $at" "$log"
    said "joined at $at" "$OUT/startcheck_joined_$n.log"
  fi
done
[ "$BAD" = 0 ] && echo "[startcheck] RESULT: ok" || echo "[startcheck] RESULT: FAILED"
