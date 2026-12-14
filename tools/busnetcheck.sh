#!/usr/bin/env bash
# Timetabled buses on two clients (#2064, src/World/BusProbe, docs/notes/world/traffic-buses.md): a dedicated server on the
# junction fixture, client A, then client B 20 s later, each running the fixture's bus line on its own (the buses are local
# scenery, nothing replicated) from the server's simulation clock. Each prints where its copy of every trip was when the trip
# was due to leave each stop ("[buses] due <trip> <stop> <m along the line>"); fails if the two copies of one trip are more
# than BUS_APART m apart there, or if they shared no sample. No terrain data needed.
#   GODOT=<exe> [PORT=] [BUS_APART=] [BUS_SECONDS=] tools/busnetcheck.sh
. "$(dirname "$0")/lib/twoclient.sh" busnet
PORT=${PORT:-7891}
APART=${BUS_APART:-30}
SECONDS_RUN=${BUS_SECONDS:-420}
WORLD="--world fixture --chunks fixture:junction --date 2027-07-15 --time 12"
tc_server $((SECONDS_RUN + 300)) 120 "$OUT/busnet_server.log" --server --port $PORT $WORLD
tc_client $((SECONDS_RUN + 240)) "$OUT/busnet_A.log" --connect 127.0.0.1:$PORT --name BusA $WORLD --traffic 20 --buscheck --seconds $SECONDS_RUN & A=$!
# B joins later: its buses spawn at a later moment of the same trips
for _ in $(seq 1 40); do kill -0 $A 2>/dev/null || break; guard_nap 0.5; done
tc_client $((SECONDS_RUN + 240)) "$OUT/busnet_B.log" --connect 127.0.0.1:$PORT --name BusB $WORLD --traffic 20 --buscheck --seconds $SECONDS_RUN & B=$!
wait $A $B
tc_stop
grep -h "\[buscheck\]" "$OUT/busnet_A.log" "$OUT/busnet_B.log"
# the two copies of each trip at each stop's due time
report=$(awk -v apart="$APART" '
  FNR == 1 { f++ }
  /\[buses\] due / { k = $3 " " $4; if (f == 1) a[k] = $5; else b[k] = $5 }
  END {
    n = 0; worst = 0; wk = "-"
    for (k in a) if (k in b) { d = a[k] - b[k]; if (d < 0) d = -d; n++; if (d > worst) { worst = d; wk = k } }
    printf "%d %.1f %s\n", n, worst, wk
  }' "$OUT/busnet_A.log" "$OUT/busnet_B.log")
read -r shared worst worstAt <<< "$report"
echo "[busnetcheck] stop due times both clients sampled: $shared; the copies at most $worst m apart (trip/stop $worstAt; fails over $APART m)"
if ! tc_ok 2 "$OUT/busnet_A.log" "$OUT/busnet_B.log"; then echo "[busnetcheck] RESULT: FAILED (a client's buscheck failed, see $OUT/busnet_*.log)"; exit 1; fi
if [ "$shared" -eq 0 ]; then echo "[busnetcheck] RESULT: FAILED (no trip sampled by both clients)"; exit 1; fi
if awk -v w="$worst" -v x="$APART" 'BEGIN { exit !(w > x) }'; then echo "[busnetcheck] RESULT: FAILED (copies $worst m apart)"; exit 1; fi
echo "[busnetcheck] RESULT: ok ($shared samples, at most $worst m apart)"; exit 0
