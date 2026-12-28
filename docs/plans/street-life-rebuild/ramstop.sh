#!/usr/bin/env bash
# ramstop.sh <command...>: runs the command and ends its process tree (by its own PID) when the PC's free RAM falls under
# RAMSTOP_MB (default 2500, 1 GB above the guard's 1500 MB floor), checked every 5 s, so a step stops itself before the guard
# or the OS has to. Exit 76 then, with a line in the step's log; else the command's own exit code. C4 of the street life
# rebuild runs under it through c4.env (the coordinator, Dec 28: "let C4 stop itself if free RAM gets near the guard's floor").
lim=${RAMSTOP_MB:-2500}
free_mb() { awk '/^MemFree:/ {print int($2/1024)}' /proc/meminfo; }
"$@" &
pid=$!
winpid=$(cat /proc/$pid/winpid 2>/dev/null)
while kill -0 $pid 2>/dev/null; do
  f=$(free_mb)
  if [ "${f:-99999}" -lt "$lim" ]; then
    sleep 5; f=$(free_mb)
    if [ "${f:-99999}" -lt "$lim" ]; then
      echo "ramstop: STOPPED, ${f} MB of free RAM (under ${lim} MB twice, 5 s apart): ending PID $winpid and its children"
      taskkill //T //F //PID "$winpid" > /dev/null 2>&1; wait $pid 2>/dev/null
      exit 76
    fi
  fi
  sleep 5
done
wait $pid
