#!/usr/bin/env bash
# The server's traffic hosts (#2062 P2, src/World/ServerTraffic.cs): a headless server alone, its bots the foci, runs
# --servertrafficcheck: per region a host, its lane graphs built off-thread from the leaves round its foci, its budget;
# RESULT ok when every region with foci has a road graph. Nothing is driven or sent yet (P1, P3).
#   tools/servertrafficcheck.sh                       the junction fixture course, 3 bots
#   CHUNKS=<dir> SPAWN=E,N tools/servertrafficcheck.sh  real leaves (e.g. D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks, 2500956,1117569)
# (GODOT = the editor executable, docs/notes/general/godot-exe.md)
. "$(dirname "$0")/lib/twoclient.sh" servertraffic
SECS=${SECS:-60}
if [ -n "${CHUNKS:-}" ]; then
  WORLD=(--chunks "$CHUNKS" ${SPAWN:+--spawn "$SPAWN" --botsat "$SPAWN"} --date 2027-07-15)
else
  WORLD=(--world fixture --chunks fixture:junction)
fi
tc_godot $((SECS + 240)) "$OUT/servertraffic_server.log" --headless --path . -- --server --port ${PORT:-7871} "${WORLD[@]}" \
  --bots ${BOTS:-3} --servertrafficcheck "$SECS"
grep -a "\[servertraffic\]\|\[regions\]" "$OUT/servertraffic_server.log" | tail -12
grep -aq "\[servertraffic\] RESULT: ok" "$OUT/servertraffic_server.log" && { echo "[servertrafficcheck] RESULT: ok"; exit 0; }
echo "[servertrafficcheck] RESULT: FAILED (see $OUT/servertraffic_server.log)"; exit 1
