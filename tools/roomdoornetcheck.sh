#!/usr/bin/env bash
# The doors between rooms over loopback (#2342, src/Interiors/RoomDoorProbe): a dedicated server on the town fixture where every building has room doors
# (--roomdoors all; in the game only the convention's hotel has them) and two clients. A opens a room's door and stands in the doorway; B joins only then and
# must know the door is open; A goes into the room and the server shuts the door: B no longer draws the room nor A, who is still there; B opens it with E and
# draws both again.
#   GODOT=<exe> [PORT=] tools/roomdoornetcheck.sh
. "$(dirname "$0")/lib/twoclient.sh" roomdoornet
PORT=${PORT:-7963}
WORLD=(--world fixture --chunks fixture:town --roomdoors all --traffic 0 --systems interiors,network,physics,ui)
tc_server 420 120 "$OUT/roomdoor_server.log" --server --port $PORT "${WORLD[@]}"
rm -f "$OUT/roomdoor_A.log"
( tc_userdata "$OUT/userdata_roomdoornet_A"; tc_client 360 "$OUT/roomdoor_A.log" --connect 127.0.0.1:$PORT --name DoorA --cache "$OUT/roomdoor_cache_A" "${WORLD[@]}" --view first --roomdoorcheck A ) &
A=$!
# B is the late joiner: not before the door stands open
for _ in $(seq 1 900); do grep -qsa "HOLDING\|RESULT" "$OUT/roomdoor_A.log" && break; kill -0 $A 2>/dev/null || break; sleep 0.2; done
( tc_userdata "$OUT/userdata_roomdoornet_B"; tc_client 300 "$OUT/roomdoor_B.log" --connect 127.0.0.1:$PORT --name DoorB --cache "$OUT/roomdoor_cache_B" "${WORLD[@]}" --view first --roomdoorcheck B )
wait $A
tc_stop
grep -ha "\[roomdoor [AB]\]" "$OUT/roomdoor_A.log" "$OUT/roomdoor_B.log" | grep -v " say "
if tc_ok 2 "$OUT/roomdoor_A.log" "$OUT/roomdoor_B.log"; then echo "[roomdoornetcheck] RESULT: ok"; exit 0; fi
echo "[roomdoornetcheck] RESULT: FAILED (see $OUT/roomdoor_*.log)"; exit 1
