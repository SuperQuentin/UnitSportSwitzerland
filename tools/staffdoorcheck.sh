#!/usr/bin/env bash
# Staff doors of shops and banks over loopback (#3301, src/Interiors/StaffDoorProbe): a headless dedicated server on
# the town fixture, then clients. A and B stand at a card reader's door. B's cheats are refused (an old code, a forged
# pass, an answer to no puzzle, at once, or again, the card from across the building; #3567), B opens it from the staff
# side, A takes the card and opens it (B sees it, and sees it lock again once shut), B opens it with the card A drops, A
# hacks it with the pads and picks a key lock with the dial. C joins afterwards and must find both unlocked. Last, a
# client with no server takes the card, hacks and picks.
#   tools/staffdoorcheck.sh          (GODOT = the editor executable, docs/notes/general/godot-exe.md)
. "$(dirname "$0")/lib/twoclient.sh" staffdoor
PORT=${STAFF_PORT:-7836}
W=(--world fixture --chunks fixture:town)

tc_server 900 120 $OUT/staffdoor_server.log --server --port $PORT "${W[@]}"
client() { tc_client "$1" $OUT/staffdoor_$2.log --connect 127.0.0.1:$PORT --name "Staff$2" --cache "$OUT/staffdoor_cache_$2" \
    --traffic 0 --staffdoorcheck "$2" "${W[@]}"; }
client 400 A &
A=$!
client 400 B
wait $A
client 300 C
tc_stop
# only what it uses, and a user:// of its own: in the server's, A has taken the card already
( tc_userdata "$OUT/userdata_staffdoor/offline"; tc_client 300 $OUT/staffdoor_offline.log --staffdoorcheck offline \
    --systems terrain,interiors,loot,physics,ui "${W[@]}" )
grep -ah "\[staffdoor " $OUT/staffdoor_A.log $OUT/staffdoor_B.log $OUT/staffdoor_C.log $OUT/staffdoor_offline.log
grep -ah "\[staffdoor\]" $OUT/staffdoor_server.log
if tc_ok 4 $OUT/staffdoor_A.log $OUT/staffdoor_B.log $OUT/staffdoor_C.log $OUT/staffdoor_offline.log; then
    echo "[staffdoorcheck] RESULT: ok"; exit 0
fi
echo "[staffdoorcheck] RESULT: FAILED (see $OUT/staffdoor_*.log)"; exit 1
