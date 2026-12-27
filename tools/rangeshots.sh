#!/usr/bin/env bash
# Pictures of somebody shooting at real ranges (#2407, src/ShootingRange/RangePlayShots), Cartoon and PS1, from the shooter's client and
# a second one beside it: the prompt, the sight, the monitor after a series, the shooter and the marked target as another sees them.
# Needs real tiles: CHUNKS=<terrain_chunks> [ROWS=id:lane,...] [AT=E,N] [FOLDER=test_output/rangeshots3] tools/rangeshots.sh
. "$(dirname "$0")/lib/twoclient.sh" rangeshots
PORT=${PORT:-7884}
# Petit-Lancy St-Georges: 300, 50 and 25 m
AT=${AT:-2497509,1117037}
ROWS=${ROWS:-67868F22:7,3E531324:6,24E88474:8}
FOLDER=${FOLDER:-test_output/rangeshots3}
: "${CHUNKS:?the folder of real tiles}"
WORLD=("${CH[@]}" --at "$AT" --date 2027-07-15 --time 13 --traffic 0)
tc_server 1500 300 "$OUT/rangeshots_server.log" --server --port $PORT "${WORLD[@]}" || exit 1
: > "$OUT/rangeshots_A.log"
for r in A B; do mkdir -p "$OUT/userdata_rangeshots_$r"; done
run() { ( tc_userdata "$OUT/userdata_rangeshots_$1"
  tc_godot 1300 "$OUT/rangeshots_$1.log" --resolution 1600x900 --path . -- --connect 127.0.0.1:$PORT --name "Range$1" "${WORLD[@]}" --view first --rangeplay "$1" --rangeshots "$FOLDER" --rangerows "$ROWS" ); }
run A & A=$!
# one at a time: two worlds loading at once starve the server past the version check's ten seconds
until grep -q "rangeplay A\] in the game\|RESULT" "$OUT/rangeshots_A.log" 2>/dev/null; do kill -0 $A 2>/dev/null || break; guard_nap 1; done
run B & B=$!
wait $A $B
tc_stop
grep -ah "\[rangeplay" "$OUT/rangeshots_A.log" "$OUT/rangeshots_B.log"
if tc_ok 2 "$OUT/rangeshots_A.log" "$OUT/rangeshots_B.log"; then echo "[rangeshots] RESULT: ok"; exit 0; fi
echo "[rangeshots] RESULT: FAILED (see $OUT/rangeshots_*.log)"; exit 1
