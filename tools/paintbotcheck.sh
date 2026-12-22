#!/usr/bin/env bash
# The paint arena's bots over loopback (#2590, src/Bots/PaintSquad, PaintNetProbe.Bots): a dedicated server with --paintmatch (bots on, the
# default) and two clients. One person opens and starts, seven bots fill 4 v 4 and are seen on the remote client moving, firing, painting and
# diving in their team's look; a late joiner replaces a bot and leaves again; the results, and every bot body freed.
#   GODOT=<exe> [PORT=] tools/paintbotcheck.sh      output in test_output/paintbotcheck_*.log
. "$(dirname "$0")/lib/twoclient.sh" paintbotcheck
PORT=${PORT:-7934}
WORLD="--world fixture --chunks fixture:flat --traffic 0"
CLIENT="--systems network,physics,ui"
S="$OUT/paintbotcheck_server.log"

tc_server 700 120 "$S" --server --port $PORT $WORLD --systems network,physics --admin-password ptpw --paintmatch
client() { tc_client 600 "$OUT/paintbotcheck_$1.log" --connect 127.0.0.1:$PORT --name "Paint$1" $WORLD $CLIENT --paintnet "$1" --checkspeed ${CHECKSPEED:-3}; }
client bq & A=$!
client bw & B=$!
wait $A $B
tc_stop
grep -ah "\[paintnet b[qw]\] \(FAIL\|seat\|result\|RESULT\)\|\[paint\] match" "$OUT/paintbotcheck_bq.log" "$OUT/paintbotcheck_bw.log" "$S" | head -60
if tc_ok 2 "$OUT/paintbotcheck_bq.log" "$OUT/paintbotcheck_bw.log" && ! grep -aq "SCRIPT ERROR\|System\.\w*Exception" "$S" "$OUT/paintbotcheck_bq.log" "$OUT/paintbotcheck_bw.log"; then
  echo "[paintbotcheck] RESULT: ok"; exit 0
fi
echo "[paintbotcheck] RESULT: FAILED"; exit 1
