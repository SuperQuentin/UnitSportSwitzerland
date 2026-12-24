#!/usr/bin/env bash
# A server hosted from the menu saves before it ends (#2679, src/Ui/LeaveCheck, docs/notes/net/hosting.md). Two runs of one
# client that hosts from the title and joins: (1) it leaves to the title, (2) it closes the window. After each the server's
# newest progress file must be younger than the leave and its process gone, never killed for being too slow. A folder without
# tiles makes both play the generated world: no terrain data needed.
#   GODOT=<exe> [HOSTPORT=] tools/hostsavecheck.sh
. "$(dirname "$0")/lib/twoclient.sh" hostsave
HOSTPORT=${HOSTPORT:-7889}
UD=$OUT/userdata_hostsave_close
LEAVE=$OUT/hostsave_leave.log CLOSE=$OUT/hostsave_close.log
failed=0
fail() { echo "[hostsavecheck] FAIL $1"; failed=1; }

tc_client 400 "$LEAVE" --leavecheck host $HOSTPORT only "${NOTERRAIN[@]}"
grep -h "\[leavecheck\]\|\[host\]\|\[shell\] teardown" "$LEAVE"
# judged by the save, not by the run's RESULT: a slow frame (SLOW, printed above) is this PC's load as often as the game's,
# and --leavecheck fails on it in the quick tier
grep -q "ok   the hosted server saved as it stopped" "$LEAVE" || fail "leaving to the title: no last save seen ($LEAVE)"
grep -q "\[host\] server pid .* saved and ended" "$LEAVE" || fail "leaving to the title: the server did not end by itself"
grep -q "nothing left behind" "$LEAVE" || fail "leaving to the title: something was left behind"

rm -rf "$UD"
tc_userdata "$UD"
tc_client 400 "$CLOSE" --leavecheck host $HOSTPORT close "${NOTERRAIN[@]}"
grep -h "\[leavecheck\]\|\[host\]" "$CLOSE"
marker=$(find "$UD" -name leavecheck_closed | head -1)
if [ -z "$marker" ]; then fail "the window was never closed ($CLOSE)"
else
  [ -n "$(find "$UD" -path '*adventure/players/*.json' -newer "$marker")" ] || fail "closing the window: the server ended without its last save"
  grep -q "\[host\] server pid .* saved and ended" "$CLOSE" || fail "closing the window: the server did not end by itself"
fi

if [ $failed = 0 ]; then echo "[hostsavecheck] RESULT: ok"; exit 0; fi
echo "[hostsavecheck] RESULT: FAILED"; exit 1
