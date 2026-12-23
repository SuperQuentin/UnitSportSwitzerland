#!/usr/bin/env bash
# The con desk and /tp to a bot, as a player does them, at the convention's real hotel and hostel (#2342, src/Occasions/Festivals/Furcon/FurconDeskProbe).
# Real tiles on this machine only: CHUNKS=<folder> (default X:/UnitSportSwitzerland/terrain_chunks, read only); skipped when they are not there.
#   MODE=client (default): a dedicated server on the tiles with the crowd, and one client that opens the hotel's door with E, walks to the desk, registers,
#     asks again, goes to the hostel's desk, then is refused /tp to a bot without the rights, logs in and goes to bots inside and outside
#   MODE=offline: the same with no server, and bots put at the desk beside the player
#   GODOT=<exe> [PORT=] [BOTS=30] tools/furcondeskcheck.sh
. "$(dirname "$0")/lib/twoclient.sh" furcondesk
PORT=${PORT:-7963}
TILES=${CHUNKS:-X:/UnitSportSwitzerland/terrain_chunks}
[ -d "$TILES" ] || { echo "[furcondeskcheck] no real tiles at $TILES: skipped"; echo "[furcondeskcheck] RESULT: ok (skipped)"; exit 0; }
BOTS=${BOTS:-30}
HERE="--furcon --date 2027-10-28 --festivalhour 14.5 --frame flat --chunks $TILES --at 2658804,1176024"
SYS="terrain,interiors,physics,ui,occasions,adventure"
if [ "${MODE:-client}" = offline ]; then
  LOG="$OUT/furcondesk_offline.log"
  tc_godot 1500 "$LOG" --headless --path . -- --furcondesk $HERE --furconbotcount "$BOTS" --systems $SYS
else
  LOG="$OUT/furcondesk_A.log"
  tc_server 1700 240 "$OUT/furcondesk_server.log" --server --port "$PORT" $HERE --furconbotcount "$BOTS" --admin-password furcondeskpw
  A_UD="$OUT/userdata_furcondesk_A"; rm -rf "$A_UD"; mkdir -p "$A_UD"
  ( tc_userdata "$A_UD"; tc_client 1500 "$LOG" --connect 127.0.0.1:"$PORT" --name Visitor $HERE --systems network,$SYS --furcondesk --furcondesk-password furcondeskpw )
  tc_stop
fi
grep -h "\[furcondesk\]" "$LOG"
if tc_ok 1 "$LOG"; then echo "[furcondeskcheck] RESULT: ok"; exit 0; fi
echo "[furcondeskcheck] RESULT: FAILED (see $LOG)"; exit 1
