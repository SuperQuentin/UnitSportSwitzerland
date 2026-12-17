#!/usr/bin/env bash
# Conversations with errand givers over loopback (#2345, src/Npc/Talk + NpcTalkNetProbe): a dedicated server on the flat fixture with
# the fixture POIs and givers and no model of its own, Lea (lead, a model of her own that is a fake) and Tom (follow, none, its own user://).
# The first line is written by Lea's model and sent on by the server to both; both answer the same turn and the first answer counts; a
# bad text from Lea's model is refused by the server and a written line goes out; with her model gone Tom talks to a giver on written
# lines alone, and is shown no error.
#   GODOT=<exe> [PORT=] tools/npctalknetcheck.sh
. "$(dirname "$0")/lib/twoclient.sh" npctalknet
PORT=${PORT:-7939}
WORLD="--world fixture --chunks fixture:flat --pois fixture --givers fixture"
SARGS=(--server --port $PORT $WORLD --systems network,adventure,sky --npc-talk-trace --npc-talk-patience 12)
CLIENT="--systems network,physics,ui,adventure"
: > "$OUT/npctalknet_A.log"; : > "$OUT/npctalknet_B.log"
tc_server 600 120 "$OUT/npctalknet_server.log" "${SARGS[@]}"
tc_client 540 "$OUT/npctalknet_A.log" --connect 127.0.0.1:$PORT --name Lea $WORLD $CLIENT --npc-fake-model --npctalknet lead &
A=$!
B_UD="$OUT/userdata_npctalknet_B"; rm -rf "$B_UD"; mkdir -p "$B_UD"
( tc_userdata "$B_UD"; tc_client 540 "$OUT/npctalknet_B.log" --connect 127.0.0.1:$PORT --name Tom $WORLD $CLIENT --npctalknet follow ) &
B=$!
wait $A $B
tc_stop
grep -h "\[npc-talk\]\|\[npctalknet" "$OUT/npctalknet_server.log" "$OUT/npctalknet_A.log" "$OUT/npctalknet_B.log" | grep -v " ok " | head -80
# the server refused the bad text of Lea's model, and a turn was written by her model and relayed
if tc_ok 2 "$OUT/npctalknet_A.log" "$OUT/npctalknet_B.log" \
  && grep -q "refused text from peer" "$OUT/npctalknet_server.log" \
  && grep -q "by PlayerModel (Lea)" "$OUT/npctalknet_server.log" \
  && grep -q "by Written" "$OUT/npctalknet_server.log"; then
  echo "[npctalknetcheck] RESULT: ok"; exit 0
fi
echo "[npctalknetcheck] RESULT: FAILED (see $OUT/npctalknet_*.log)"; exit 1
