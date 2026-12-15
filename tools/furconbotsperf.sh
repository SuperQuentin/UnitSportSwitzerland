#!/usr/bin/env bash
# What the convention's bots cost (#2342 phase 6): a dedicated server on the flat fixture with --furconbotsroom at the dance contest's hour and
# --furconbotcount N (0 = none), --serverstats; one windowed client standing at the origin, where the crowd gathers, recording --perflog.
#   GODOT=<exe> tools/furconbotsperf.sh <bots> [seconds=150]
# Output: test_output/loadtest/furconbots<N>/server_summary.txt, the client's perf summary (printed).
. "$(dirname "$0")/lib/twoclient.sh" furconbotsperf
N=${1:?usage: tools/furconbotsperf.sh <bots> [seconds]}
SECS=${2:-150}
PORT=${PORT:-7961}
WORLD="--world fixture --chunks fixture:flat"
DATE="--date 2027-10-30 --festival test --festivalhour 15.5"
tc_server $((SECS + 300)) 120 "$OUT/furconbotsperf_server.log" --server --port $PORT $WORLD --systems network,adventure,occasions,sky $DATE --furconbotsroom --furconbotcount $N --serverstats,furconbots$N ${SERVER_EXTRA:-}
A_UD="$OUT/userdata_furconbotsperf"; rm -rf "$A_UD"; mkdir -p "$A_UD"
( tc_userdata "$A_UD"; tc_client $((SECS + 120)) "$OUT/furconbotsperf_A.log" --windowed --connect 127.0.0.1:$PORT --name Looker $WORLD --systems network,physics,ui,occasions,adventure,sky $DATE --perflog $SECS )
tc_stop
echo "[furconbotsperf] $N bots, ${SECS}s"
grep -h "busy\|frame_ms\|gc\|ws_mb\|net_" "$OUT/loadtest/furconbots$N/server_summary.txt" 2>/dev/null | head -20
grep -h "bot .* arrives" "$OUT/furconbotsperf_server.log" | wc -l
summary=$(find "$A_UD" -path "*perf_logs*" -name summary.txt 2>/dev/null | tail -1)
[ -n "$summary" ] && { echo "[furconbotsperf] client: $summary"; cat "$summary"; }
