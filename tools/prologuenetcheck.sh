#!/usr/bin/env bash
# The main story's prologue with a helper (#2659, src/Adventure/Story/StoryCheck.Prologue.cs): a dedicated server on a map with
# Betten, Bettmeralp, the glacier's edge and Brig; Lea plays P1 to P3 to the end (cutscenes in full, the way down at a run), Tom in her party helps on each: he
# joins, sees every cutscene, is put down with her above the ice, and each mission counts for him too. About 15 minutes.
# Tom has no map of his own and gets the server's tiles, as players do (TOM_CHUNKS=<dir>: he reads that one instead).
# Each peer keeps its progress in a folder of its own, emptied first: the check's client deletes its folder as it starts, and two on one
# folder deleted it under each other. Whoever ends without a pass ends the other too, rather than leave them to their timeout.
# Three games on real terrain came to 11 GB and were stopped at the RAM floor: they see less far, and collect as an exported game does.
#   CHUNKS=<terrain_chunks> GODOT=<exe> [PORT=] tools/prologuenetcheck.sh
. "$(dirname "$0")/lib/twoclient.sh" prologuenet
[ -n "${CHUNKS:-}" ] || { echo "CHUNKS=<a map with Bettmeralp and Brig> is needed" >&2; exit 2; }
PORT=${PORT:-7946}
TOM=("${NOTERRAIN[@]}"); [ -n "${TOM_CHUNKS:-}" ] && TOM=(--chunks "$TOM_CHUNKS")
export DOTNET_GCConserveMemory=${DOTNET_GCConserveMemory:-7} DOTNET_GCHighMemPercent=${DOTNET_GCHighMemPercent:-41}   # hex: 65 %
AT="--at 2649140,1135753 --date 2027-07-15 --time 10 --occasion none --rings 6 --horizon 15"
: > "$OUT/prologuenet_A.log"; : > "$OUT/prologuenet_B.log"
rm -rf "$OUT/prologuenet_book" "$OUT/prologuenet_book_A" "$OUT/prologuenet_book_B"
tc_server 2700 300 "$OUT/prologuenet_server.log" --server --port $PORT "${CH[@]}" $AT --adventure-dir res://test_output/prologuenet_book
tc_client 2600 "$OUT/prologuenet_A.log" --connect 127.0.0.1:$PORT --name Lea "${CH[@]}" $AT --adventure-dir res://test_output/prologuenet_book_A --prologuecheck keep &
A=$!
B_UD="$OUT/userdata_prologuenet_B"; rm -rf "$B_UD"; mkdir -p "$B_UD"
( tc_userdata "$B_UD"; tc_client 2600 "$OUT/prologuenet_B.log" --connect 127.0.0.1:$PORT --name Tom "${TOM[@]}" $AT --adventure-dir res://test_output/prologuenet_book_B --prologuecheck keep --prologue-help ) &
B=$!
while kill -0 $A 2>/dev/null && kill -0 $B 2>/dev/null; do guard_nap 1; done
kill -0 $A 2>/dev/null || tc_ok 1 "$OUT/prologuenet_A.log" || { echo "[prologuenetcheck] Lea ended without a pass: Tom is stopped too"; tc_stop $B; }
kill -0 $B 2>/dev/null || tc_ok 1 "$OUT/prologuenet_B.log" || { echo "[prologuenetcheck] Tom ended without a pass: Lea is stopped too"; tc_stop $A; }
wait $A $B
tc_stop
grep -h "\[storycheck\]" "$OUT/prologuenet_A.log" "$OUT/prologuenet_B.log" | grep -v " ok " | head -80
if tc_ok 2 "$OUT/prologuenet_A.log" "$OUT/prologuenet_B.log"; then echo "[prologuenetcheck] RESULT: ok"; exit 0; fi
echo "[prologuenetcheck] RESULT: FAILED (see $OUT/prologuenet_*.log)"; exit 1
