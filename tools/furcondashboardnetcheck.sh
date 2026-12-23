#!/usr/bin/env bash
# The convention's events by hand over loopback (#2342, src/Occasions/Festivals/Furcon/FurconDashboardNetProbe): a dedicated server on the flat fixture with
# --furconstageroom and an admin password, Thursday noon. A logs in and runs the events page (party, contest, back to the programme, rights removed), B is a plain player: what A
# starts reaches it, its own requests sent by hand are refused by the server and change nothing.
#   GODOT=<exe> [PORT=] tools/furcondashboardnetcheck.sh
. "$(dirname "$0")/lib/twoclient.sh" furcondashboardnet
PORT=${PORT:-7951}
WORLD="--world fixture --chunks fixture:flat"
DATE="--date 2027-10-28 --festival test --festivalhour 12"
CLIENT="--systems network,physics,ui,occasions,adventure $DATE"
RESULT=ok
LOG=$OUT/furcondashboard
S_UD="$OUT/userdata_furcondashboard_S"; rm -rf "$S_UD"; mkdir -p "$S_UD"   # its own admins.json
tc_userdata "$S_UD"
tc_server 600 120 "${LOG}_server.log" --server --port $PORT --admin-password events $WORLD --systems network,adventure,occasions,sky $DATE --furconstageroom --nofurconbots
for role in A B; do
  ud="$OUT/userdata_furcondashboard_$role"; rm -rf "$ud"; mkdir -p "$ud"
  name=Organiser; [ $role = B ] && name=Visitor
  ( tc_userdata "$ud"; tc_client 480 "${LOG}_$role.log" --connect 127.0.0.1:$PORT --name $name --furcondashboardnet $role $WORLD $CLIENT ) &
  eval "$role=$!"
done
wait $A; wait $B
tc_stop
grep -h "\[furcon\] events\|\[furcondashboardnet" "${LOG}_server.log" "${LOG}_A.log" "${LOG}_B.log" | grep -v " ok " | head -60
tc_ok 1 "${LOG}_A.log" || RESULT=FAILED
tc_ok 1 "${LOG}_B.log" || RESULT=FAILED
n=$(grep -c "is no admin, refused" "${LOG}_server.log")
[ "$n" -ge 9 ] || { echo "[furcondashboardcheck] expected nine refusals on the server, got $n"; RESULT=FAILED; }
[ $RESULT = ok ] && { echo "[furcondashboardcheck] RESULT: ok"; exit 0; }
echo "[furcondashboardcheck] RESULT: FAILED (see ${LOG}_*.log)"; exit 1
