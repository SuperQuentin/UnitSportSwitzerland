#!/usr/bin/env bash
# C4's fourth try (coordinator, Dec 28): one heavy slot held empty for C4's RAM, until C4 ends or 05:00
D=E:/UnitSportSwitzerland/rebuild-street-scripts/hold4
P=E:/UnitSportSwitzerland/rebuild-street/logs/progress.log
source C:/Users/Nicolas/git/UnitSportSwitzerland/tools/lib/guard.sh
end=$(date -d "05:00" +%s); hold=$(( end - $(date +%s) + 60 ))
trap 'guard_unlock' EXIT
GUARD_WHAT="street life rebuild: second slot kept empty for C4's RAM, until C4 ends" guard_lock 3600 "$hold" || { echo "$(date +%T) holder: no slot"; exit 1; }
start=$(wc -l < $P); echo "$(date +%T) holder: holds slot $GUARD_SLOT" | tee $D/have
while [ "$(date +%s)" -lt "$end" ]; do
  hit=$(tail -n +$(( start + 1 )) $P | grep -E "C4 exit|C4 done|STOPPED" | head -1)
  [ -n "$hit" ] && { echo "$(date +%T) holder: C4 ended: $hit"; exit 0; }
  [ -e $D/release ] && { echo "$(date +%T) holder: released by hand"; exit 0; }
  sleep 5
done
echo "$(date +%T) holder: 05:00, letting go"
