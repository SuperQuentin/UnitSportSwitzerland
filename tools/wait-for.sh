#!/usr/bin/env bash
# Waits for a run to end by watching its log, instead of sleeping a fixed time (docs/notes/general/agent-waits.md).
#   tools/wait-for.sh [-t seconds] [-p pid] <log> [regex]
# Returns as soon as <log> (which may not exist yet) has a line matching the extended regex, by default one of the
# project's end lines: "RESULT:" (a check), "[test] results:" (tools/test.sh), "exit N" (at a line's start), or the
# guard's word that it killed the run (timeout, RAM).
# A log left by an earlier run matches at once: give each run a new log, or delete the old one first.
#   exit 0    matched: the last matching line is printed
#   exit 3    -p: that process ended without a match (in Git Bash the shell's own PID, $!, not a Windows one)
#   exit 124  still no match after -t seconds (540, under a foreground tool call's 10 min): call it again
#   exit 2    bad usage
limit=540 pid=
while getopts t:p: opt; do
  case $opt in
    t) limit=$OPTARG ;;
    p) pid=$OPTARG ;;
    *) exit 2 ;;
  esac
done
shift $((OPTIND - 1))
[ $# -ge 1 ] || { echo "usage: tools/wait-for.sh [-t seconds] [-p pid] <log> [regex]" >&2; exit 2; }
log=$1
re=${2:-}
end_re='RESULT:|^exit |^\[guard\] (timeout after|only .*killing|PID .*killing|stopped by the gaming guard)'

# tools/test.sh runs a check the guard killed again: only its own last line is its end
matched() {
  [ -f "$log" ] || return 1
  if [ -z "$re" ]; then grep -qa '^\[test\] ' "$log" && use='^\[test\] results:' || use=$end_re; else use=$re; fi
  grep -qaE -e "$use" "$log"
}
done_ok() { grep -aE -e "$use" "$log" | tail -n 1; exit 0; }
give_up() { # code, why
  echo "[wait-for] $2: $log"
  if [ -f "$log" ]; then tail -n 15 "$log"; else echo "[wait-for] no such file yet"; fi
  exit "$1"
}

end=$((SECONDS + limit))
while :; do
  matched && done_ok
  if [ -n "$pid" ] && ! kill -0 "$pid" 2>/dev/null; then
    matched && done_ok   # written between the look above and its end
    give_up 3 "process $pid ended with no match"
  fi
  [ $SECONDS -ge $end ] && give_up 124 "no match after ${limit}s"
  # a second look costs two or three processes: twice a second only for a short run (#2611)
  if [ $((end - SECONDS)) -gt $((limit - 10)) ]; then sleep 0.5; elif [ $((end - SECONDS)) -gt $((limit - 60)) ]; then sleep 2; else sleep 5; fi
done
