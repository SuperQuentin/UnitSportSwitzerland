#!/usr/bin/env bash
# The herds on an earth server over real leaves (#3279, docs/notes/farming/cows.md): client A joins, then client B late,
# both at one place, and every peer logs where the first cow of each herd stands every 5 s of the shared clock (--herdlog).
# Passes when server, A and B hold the same herds of the same breeds and each cow stands within 0.5 m of the others' at the same second.
# Skipped without the leaves. A server and two clients, ~4.5 GB, ~4 min.
#   GODOT=<exe> [LEAVES=] [CHUNKS=] [AT=E,N] tools/herdnetcheck.sh      output in test_output/herdnet_{server,A,B}.log
. "$(dirname "$0")/lib/twoclient.sh" herdnet
LEAVES=${LEAVES:-D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube}
CHUNKS=${CHUNKS:-D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks}
PORT=${PORT:-7919}
AT=${AT:-2581500,1113300}
if [ ! -d "$LEAVES" ] || [ ! -d "$CHUNKS" ]; then echo "[herdnetcheck] no LEAVES/CHUNKS: skipped"; echo "[herdnetcheck] RESULT: ok (skipped)"; exit 0; fi
W=(--frame earth --leaves "$LEAVES" --chunks "$CHUNKS" --traffic 0 --herdlog)
ticks() { grep "^\[herdlog\]" "$1" 2>/dev/null | cut -d' ' -f2 | sort -u | wc -l; }
upto() { # log, ticks, seconds, pid
  local i; for i in $(seq 1 $(( $3 * 5 ))); do [ "$(ticks "$1")" -ge "$2" ] && return 0; kill -0 "$4" 2>/dev/null || return 1; guard_nap 0.2; done; return 1; }
rm -f $OUT/herdnet_{server,A,B}.log
tc_server 1100 420 $OUT/herdnet_server.log --server --port $PORT --no-query "${W[@]}" || { echo "[herdnetcheck] RESULT: FAILED (no server)"; exit 1; }
tc_client 640 $OUT/herdnet_A.log --connect 127.0.0.1:$PORT --name HerdA --rings 5 --at "$AT" "${W[@]}" &
A=$!
upto $OUT/herdnet_A.log 3 240 $A || echo "[herdnetcheck] A logged no herd"
( tc_userdata "$OUT/userdata_herdnet_B"; tc_client 400 $OUT/herdnet_B.log --connect 127.0.0.1:$PORT --name HerdB --rings 5 --at "$AT" "${W[@]}" ) &
B=$!
upto $OUT/herdnet_B.log 6 240 $B || echo "[herdnetcheck] B logged no herd"
tc_stop $B; tc_stop $A; tc_stop
# the seconds all three logged, B's first two left out (its leaves still come in)
awk -v from="$(grep "^\[herdlog\]" $OUT/herdnet_B.log | cut -d' ' -f2 | sort -un | sed -n 3p)" '
  FNR == 1 { f++ }
  /^\[herdlog\]/ && from != "" && $2 + 0 >= from + 0 { k = $2 " " $3; n[k]++; tick[f, $2] = 1; t[$2] = 1; lat[f, k] = $5; lon[f, k] = $6; breed[f, k] = $7; kinds[$7] = 1 }
  END {
    for (x in t) if (tick[1, x] && tick[2, x] && tick[3, x]) { common[x] = 1; secs++ }
    for (k in n) { split(k, p, " "); if (!common[p[1]]) continue
      # the server holds the herds round both clients: what a client holds, the others must
      if (!((2, k) in lat) && !((3, k) in lat)) continue
      herds[p[2]] = 1
      if (n[k] < 3) { missing++; continue }
      for (i = 2; i <= 3; i++) { if (breed[i, k] == "" || breed[i, k] != breed[1, k]) other++; dy = (lat[i, k] - lat[1, k]) * 111200; dx = (lon[i, k] - lon[1, k]) * 111200 * cos(lat[1, k] * 3.14159265 / 180); d = sqrt(dx * dx + dy * dy); if (d > worst) worst = d; pairs++ } }
    for (h in herds) hs++
    for (b in kinds) bs = bs (bs == "" ? "" : " and ") b
    ok = pairs > 0 && missing + 0 == 0 && other + 0 == 0 && worst < 0.5
    printf "[herdnetcheck] %d herds on server, A and late B at %d common seconds, %d missing on a peer, %d of another breed, cows apart at most %.2f m (%s)\n", hs, secs, missing, other, worst, bs
    printf "[herdnetcheck] RESULT: %s\n", ok ? "ok" : "FAILED"; exit !ok }' $OUT/herdnet_server.log $OUT/herdnet_A.log $OUT/herdnet_B.log
