#!/usr/bin/env bash
# A server hosted from the menu saves before it ends (#2679, src/Ui/LeaveCheck, docs/notes/net/hosting.md): one client hosts
# from the title, joins, leaves, and the server's newest progress file must be younger than the leave, its process gone and
# no frame of the leave long. A folder without tiles makes both play the generated world: no terrain data needed.
#   GODOT=<exe> [HOSTPORT=] tools/hostsavecheck.sh
. "$(dirname "$0")/lib/twoclient.sh" hostsave
HOSTPORT=${HOSTPORT:-7889}
tc_client 360 "$OUT/hostsave.log" --leavecheck host $HOSTPORT "${NOTERRAIN[@]}"
grep -h "\[leavecheck\]\|\[host\]\|\[shell\] teardown" "$OUT/hostsave.log"
if tc_ok 1 "$OUT/hostsave.log"; then echo "[hostsavecheck] RESULT: ok"; exit 0; fi
echo "[hostsavecheck] RESULT: FAILED (see $OUT/hostsave.log)"; exit 1
