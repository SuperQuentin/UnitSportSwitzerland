#!/usr/bin/env bash
# The story runtime over loopback (#2445, src/Adventure/Story + StoryNetProbe): a dedicated server on the flat fixture with the
# story's test chain keeps both players' stories. Lea (lead) and Tom (follow, its own user://) form a party and play each case
# of the co-op table: Lea's Arrival alone; Lea's Lost and found with Tom not there yet (CHF 60, "Count this mission for you
# too?" accepted, Lea's choice as his flag); Tom's Arrival with Lea past it (helped; the cutscene starts together, Lea skips, Tom sees it through); Night walk
# at 21:30 (admin /time) with both on it, one each and the question to go on together (#2949): the old photo (#2639) refused from the wrong place, framing and lens, then taken by Lea (full credit). Each checked on the peer it reaches. No terrain data needed.
#   GODOT=<exe> [PORT=] [PATIENCE=3] tools/storynetcheck.sh   (PATIENCE: every wait and timeout N times as long, for a PC at full load)
. "$(dirname "$0")/lib/twoclient.sh" storynet
PORT=${PORT:-7945}
PATIENCE=${PATIENCE:-1}
WORLD="--world fixture --chunks fixture:flat --story-test"
SARGS=(--server --port $PORT $WORLD --systems network,adventure,sky --admin-password storypw)
CLIENT="--systems network,physics,ui,adventure --patience $PATIENCE"
: > "$OUT/storynet_A.log"; : > "$OUT/storynet_B.log"
tc_server $((720 * PATIENCE)) $((120 * PATIENCE)) "$OUT/storynet_server.log" "${SARGS[@]}"
tc_client $((660 * PATIENCE)) "$OUT/storynet_A.log" --connect 127.0.0.1:$PORT --name Lea $WORLD $CLIENT --storynet lead &
A=$!
B_UD="$OUT/userdata_storynet_B"; rm -rf "$B_UD"; mkdir -p "$B_UD"
( tc_userdata "$B_UD"; tc_client $((660 * PATIENCE)) "$OUT/storynet_B.log" --connect 127.0.0.1:$PORT --name Tom $WORLD $CLIENT --storynet follow ) &
B=$!
wait $A $B
tc_stop
grep -h "\[story\]\|\[storynet" "$OUT/storynet_server.log" "$OUT/storynet_A.log" "$OUT/storynet_B.log" | grep -v " ok " | head -80
if tc_ok 2 "$OUT/storynet_A.log" "$OUT/storynet_B.log" && grep -q "\[story\] .* counts story-test-2" "$OUT/storynet_server.log"; then
  echo "[storynetcheck] RESULT: ok"; exit 0
fi
echo "[storynetcheck] RESULT: FAILED (see $OUT/storynet_*.log)"; exit 1
