#!/usr/bin/env bash
# Timetabled trams on two clients (#2070, #2071, src/World/BusProbe in tram mode, docs/notes/world/traffic-trams-timetabled.md):
# tools/busnetcheck.sh on a world with tram lines. A dedicated server, client A, then client B 20 s later, each running the
# region's tram lines on its own (the trams are local scenery, nothing replicated) from the server's simulation clock. Each
# prints where its copy of every trip was when the trip was due to leave each stop ("[trams] due <trip> <stop> <m along the
# line>"); fails if the two copies of one trip are more than TRAM_APART m apart there, or if they shared no sample.
# Needs real tiles with a transit_lines.json holding tram lines (Geneva): CHUNKS=<tiles>, TRAM_AT=<LV95 e,n on a tram line>.
#   GODOT=<exe> CHUNKS=<tiles> [TRAM_AT=] [PORT=] [TRAM_APART=] [TRAM_SECONDS=] tools/tramnetcheck.sh
. "$(dirname "$0")/lib/twoclient.sh" tramnet
if [ -z "${CHUNKS:-}" ]; then echo "[tramnetcheck] RESULT: FAILED (CHUNKS=<tiles with tram lines> not set)"; exit 1; fi
PORT=${PORT:-7893}
APART=${TRAM_APART:-30}
SECONDS_RUN=${TRAM_SECONDS:-420}
AT=${TRAM_AT:-2500300,1118400}   # central Geneva (the timetabled-tram note's point): trams 12, 15, 17, 18
WORLD=(--frame flat --globe off ${CH[@]+"${CH[@]}"} --at "$AT" --date 2027-07-15 --time 12)
# only what the trams need (#221): the server is the clock, a client the ground the tram graph is read from and the traffic
# (three full Geneva worlds overran a 32 GB machine's RAM floor)
tc_server $((SECONDS_RUN + 400)) 240 "$OUT/tramnet_server.log" --server --port $PORT "${WORLD[@]}" --systems network
tc_client $((SECONDS_RUN + 360)) "$OUT/tramnet_A.log" --connect 127.0.0.1:$PORT --name TramA "${WORLD[@]}" --systems network,physics,terrain,traffic --traffic 20 --tramcheck --seconds $SECONDS_RUN & A=$!
# B joins later: its trams spawn at a later moment of the same trips
for _ in $(seq 1 40); do kill -0 $A 2>/dev/null || break; guard_nap 0.5; done
tc_client $((SECONDS_RUN + 360)) "$OUT/tramnet_B.log" --connect 127.0.0.1:$PORT --name TramB "${WORLD[@]}" --systems network,physics,terrain,traffic --traffic 20 --tramcheck --seconds $SECONDS_RUN & B=$!
wait $A $B
tc_stop
grep -h "\[tramcheck\]" "$OUT/tramnet_A.log" "$OUT/tramnet_B.log"
# the two copies of each trip at each stop's due time
report=$(awk -v apart="$APART" '
  FNR == 1 { f++ }
  /\[trams\] due / { k = $3 " " $4; if (f == 1) a[k] = $5; else b[k] = $5 }
  END {
    n = 0; worst = 0; wk = "-"
    for (k in a) if (k in b) { d = a[k] - b[k]; if (d < 0) d = -d; n++; if (d > worst) { worst = d; wk = k } }
    printf "%d %.1f %s\n", n, worst, wk
  }' "$OUT/tramnet_A.log" "$OUT/tramnet_B.log")
read -r shared worst worstAt <<< "$report"
echo "[tramnetcheck] stop due times both clients sampled: $shared; the copies at most $worst m apart (trip/stop $worstAt; fails over $APART m)"
if ! tc_ok 2 "$OUT/tramnet_A.log" "$OUT/tramnet_B.log"; then echo "[tramnetcheck] RESULT: FAILED (a client's tramcheck failed, see $OUT/tramnet_*.log)"; exit 1; fi
if [ "$shared" -eq 0 ]; then echo "[tramnetcheck] RESULT: FAILED (no trip sampled by both clients)"; exit 1; fi
if awk -v w="$worst" -v x="$APART" 'BEGIN { exit !(w > x) }'; then echo "[tramnetcheck] RESULT: FAILED (copies $worst m apart)"; exit 1; fi
echo "[tramnetcheck] RESULT: ok ($shared samples, at most $worst m apart)"; exit 0
