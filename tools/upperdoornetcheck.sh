#!/usr/bin/env bash
# In from an airport's upper street over loopback (#3177, src/Airports/Landside/World/LandsideNetProbe): a dedicated server on a
# region's real leaves and two clients. The deck's height is worked out as the region is read: all three must have made the same
# plan of the terminal from it, B with no leaves of its own. A walks from the deck by each upper door into the hall; B, on the
# deck, must see A's copy do it. A server stands a terminal only round its bots: one is put by it (BOT_AT). Output in test_output/upperdoornet_*.log.
#   LEAVES=<region leaves, with its airport_site_*.json> AT=<lat,lon near it> TERMINAL=<id> BOT_AT=<LV95 E,N by it> [GODOT=<exe>] [PORT=] tools/upperdoornetcheck.sh
. "$(dirname "$0")/lib/twoclient.sh" upperdoornet
PORT=${PORT:-7991}
: "${LEAVES:?a folder of leaves with an airport_site_*.json}" "${AT:?a place near the airport, lat,lon}" "${TERMINAL:?the terminal, e.g. way/123}" "${BOT_AT:?a place by the terminal for the server's bot, LV95 E,N}"
NOLEAVES=$OUT/upperdoornet_noleaves; mkdir -p "$NOLEAVES" "$OUT/upperdoornet_cache" "$OUT/userdata_upperdoornet_B"
WORLD=(--frame earth "${NOTERRAIN[@]}" --at "$AT" --systems terrain,airports,interiors,physics,network --traffic 0 --date 2027-07-15 --time 12 --occasion off)
tc_server 1500 600 "$OUT/upperdoornet_server.log" --server --port $PORT --no-query "${WORLD[@]}" --leaves "$LEAVES" --bots 1 --botsat "$BOT_AT" || { echo "[upperdoornetcheck] RESULT: FAILED (the server did not start)"; exit 1; }
tc_client 1200 "$OUT/upperdoornet_A.log" "${WORLD[@]}" --leaves "$LEAVES" --connect 127.0.0.1:$PORT --name UpperA --landside A --landsideupper "$TERMINAL" & A=$!
( tc_userdata "$OUT/userdata_upperdoornet_B"; tc_client 1200 "$OUT/upperdoornet_B.log" "${WORLD[@]}" --leaves "$NOLEAVES" --cache "$OUT/upperdoornet_cache" --connect 127.0.0.1:$PORT --name UpperB --landside B --landsideupper "$TERMINAL" ) & B=$!
wait $A $B
tc_stop
grep -ah "\[landside" "$OUT/upperdoornet_A.log" "$OUT/upperdoornet_B.log"
plans() { for f in server A B; do grep -a "\[terminals\] .*${TERMINAL//\//.}.* stands:" "$OUT/upperdoornet_$f.log" | tail -1 | grep -o "plan [0-9a-f]\{16\}" | sed "s/^/$f /"; done; }
if [ "$(plans | wc -l)" = 3 ] && [ "$(plans | cut -d' ' -f3 | sort -u | wc -l)" = 1 ]; then echo "[upperdoornetcheck] ok   the same plan on the server and both clients: $(plans | head -1 | cut -d' ' -f3)"
else echo "[upperdoornetcheck] FAIL the plans differ or are missing:"; plans; echo "[upperdoornetcheck] RESULT: FAILED"; exit 1; fi
if tc_ok 2 "$OUT/upperdoornet_A.log" "$OUT/upperdoornet_B.log"; then echo "[upperdoornetcheck] RESULT: ok"; exit 0; fi
echo "[upperdoornetcheck] RESULT: FAILED (see $OUT/upperdoornet_*.log)"; exit 1
