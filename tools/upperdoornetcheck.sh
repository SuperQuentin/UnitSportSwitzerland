#!/usr/bin/env bash
# In from an airport's upper street over loopback (#3177, src/Airports/Landside/World/LandsideNetProbe): a dedicated server on a
# folder of real leaves and two clients. The deck's height is worked out as the region is read: all three must have made the same
# plan of the terminal from it. A walks from the deck by each upper door into the hall; B, on the deck, must see A's copy do it.
#   CHUNKS=<leaf folder> TERMINAL=<id> [GODOT=<exe>] [PORT=] tools/upperdoornetcheck.sh
. "$(dirname "$0")/lib/twoclient.sh" upperdoornet
PORT=${PORT:-7991}
: "${CHUNKS:?a folder of leaves with an airport_site_*.json}" "${TERMINAL:?the terminal, e.g. way/123}"
WORLD=(--chunks "$CHUNKS" --systems airports,physics,network,interiors --traffic 0 --date 2027-07-15 --time 12 --occasion off)
tc_server 900 240 "$OUT/upperdoornet_server.log" --server --port $PORT "${WORLD[@]}"
tc_client 840 "$OUT/upperdoornet_A.log" "${WORLD[@]}" --connect 127.0.0.1:$PORT --name UpperA --landside A --landsideupper "$TERMINAL" & A=$!
mkdir -p "$OUT/userdata_upperdoornet_B"
( tc_userdata "$OUT/userdata_upperdoornet_B"; tc_client 840 "$OUT/upperdoornet_B.log" "${WORLD[@]}" --connect 127.0.0.1:$PORT --name UpperB --landside B --landsideupper "$TERMINAL" ) & B=$!
wait $A $B
tc_stop
grep -ah "\[landside" "$OUT/upperdoornet_A.log" "$OUT/upperdoornet_B.log"
plans() { for f in server A B; do grep -a "\[terminals\] .*${TERMINAL//\//.}.* stands:" "$OUT/upperdoornet_$f.log" | tail -1 | grep -o "plan [0-9a-f]\{16\}" | sed "s/^/$f /"; done; }
if [ "$(plans | wc -l)" = 3 ] && [ "$(plans | cut -d' ' -f3 | sort -u | wc -l)" = 1 ]; then echo "[upperdoornetcheck] ok   the same plan on the server and both clients: $(plans | head -1 | cut -d' ' -f3)"
else echo "[upperdoornetcheck] FAIL the plans differ or are missing:"; plans; echo "[upperdoornetcheck] RESULT: FAILED"; exit 1; fi
if tc_ok 2 "$OUT/upperdoornet_A.log" "$OUT/upperdoornet_B.log"; then echo "[upperdoornetcheck] RESULT: ok"; exit 0; fi
echo "[upperdoornetcheck] RESULT: FAILED (see $OUT/upperdoornet_*.log)"; exit 1
