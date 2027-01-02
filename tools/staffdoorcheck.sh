#!/usr/bin/env bash
# Staff doors of shops and banks over loopback (#3301, src/Interiors/StaffDoorProbe): a headless dedicated server on
# the town fixture, then clients. A and B stand at a card reader's door: a wrong code and a key are refused, B opens it
# from the staff side, A opens it with the card (B sees it, and sees it lock again once shut), hacks it with the pads and
# picks a key lock with the dial. C joins afterwards and must find both unlocked.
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
grep -ah "\[staffdoor " $OUT/staffdoor_A.log $OUT/staffdoor_B.log $OUT/staffdoor_C.log
grep -ah "\[staffdoor\]" $OUT/staffdoor_server.log
if tc_ok 3 $OUT/staffdoor_A.log $OUT/staffdoor_B.log $OUT/staffdoor_C.log; then
    echo "[staffdoorcheck] RESULT: ok"; exit 0
fi
echo "[staffdoorcheck] RESULT: FAILED (see $OUT/staffdoor_*.log)"; exit 1
