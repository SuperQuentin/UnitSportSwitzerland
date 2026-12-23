#!/usr/bin/env bash
# The paint bots' simulation (#2590, src/PaintArena/PaintBotSim, docs/notes/bots/paint-arena.md): whole matches of eight bots on a dedicated
# server at --fixed-fps 60, and their numbers.
#   GODOT=<exe> [MATCHES=40] [SKILLS=normal,normal] [PAR=4] [PORT=] tools/paintsim.sh     output in test_output/paintsim_<skills>.log
. "$(dirname "$0")/lib/twoclient.sh" paintsim
PORT=${PORT:-7930}
MATCHES=${MATCHES:-40} SKILLS=${SKILLS:-normal,normal} PAR=${PAR:-4}
L="$OUT/paintsim_${SKILLS/,/_}.log"
tc_godot ${SIM_TIMEOUT:-3000} "$L" --headless --fixed-fps 60 --path . -- --server --port $PORT --world fixture --chunks fixture:flat --traffic 0 \
  --systems network,physics --paintsim $MATCHES --paintsimskill "$SKILLS" --paintsimpar $PAR ${SIM_ARGS:-}
grep -a "\[paintsim\]" "$L"; grep -a "\[botprofile\]" "$L" | tail -${PROFILE_LINES:-3}
if grep -aq "\[paintsim\].*bots left: 0; RESULT: ok" "$L" && ! grep -aq "SCRIPT ERROR\|Unhandled\|System\.\w*Exception" "$L"; then echo "[paintsim] RESULT: ok"; exit 0; fi
echo "[paintsim] RESULT: FAILED (see $L)"; exit 1
