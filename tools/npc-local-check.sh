#!/usr/bin/env bash
# The local NPC model through the real game (#2377, docs/notes/npc/model-connection.md): the game starts the llama-server, asks it one
# request (--npc-model-check), and the server must go with the game however it ends. Windows (Git Bash). Needs the real llama-server and
# the model (5.0 GB), so it is not part of any tier of tools/test.sh.
#   tools/npc-local-check.sh [--server llama-server.exe] [--model gemma.gguf]
# defaults: test_output/llama/windows/llama-server.exe and the model of the LM Studio folder (NPC_SERVER, NPC_MODEL do the same).
# Cases: a start + valid reply, f listening address (127.0.0.1 only), c game killed hard (taskkill /F on its PID only), b normal exit,
# d model file missing, e server program missing, g a server program with a missing DLL (no Windows error dialog). Everything is by PID:
# only what this script started is ended. Logs and result: test_output/npc_local_*.log
SERVER=${NPC_SERVER:-}; MODEL=${NPC_MODEL:-}
while [ $# -gt 0 ]; do
  case $1 in --server) SERVER=$2; shift 2 ;; --model) MODEL=$2; shift 2 ;; *) echo "usage: $0 [--server exe] [--model gguf]" >&2; exit 2 ;; esac
done
. "$(dirname "$0")/lib/twoclient.sh" npc_local
[ -n "$SERVER" ] || SERVER=$OUT/llama/windows/llama-server.exe
[ -n "$MODEL" ] || MODEL=$USERPROFILE/.lmstudio/models/unsloth/gemma-4-E4B-it-GGUF/gemma-4-E4B-it-Q4_K_M.gguf
[ -f "$SERVER" ] || { echo "[npc-local] RESULT: FAILED (no server program: $SERVER)"; exit 1; }
[ -f "$MODEL" ] || { echo "[npc-local] RESULT: FAILED (no model: $MODEL)"; exit 1; }
SERVER_W=$(cygpath -w "$(cd "$(dirname "$SERVER")" && pwd)/$(basename "$SERVER")")
MODEL_W=$(cygpath -w "$MODEL")

ps() { powershell.exe -NoProfile -Command "$1" | tr -d '\r'; }
# a llama-server is running that this script did not start: the GPU is not quiet (timings), and PIDs could be confused
foreign=$(ps "(Get-Process llama-server -ErrorAction SilentlyContinue).Id -join ' '")
[ -z "$foreign" ] || [ -n "${FORCE:-}" ] || { echo "[npc-local] RESULT: FAILED (llama-server already running: PIDs $foreign; FORCE=1 to go on)"; exit 1; }

STARTED=()   # PIDs of the games and servers this script saw start
cleanup() { local p; for p in ${STARTED[@]+"${STARTED[@]}"}; do taskkill //F //PID "$p" > /dev/null 2>&1; done; }
trap cleanup EXIT
FAILS=0
pass() { echo "[npc-local] ok     $1"; }
fail() { echo "[npc-local] FAILED $1"; FAILS=$((FAILS + 1)); }
alive() { [ "$(ps "if (Get-Process -Id $1 -ErrorAction SilentlyContinue) { 1 } else { 0 }")" = 1 ]; }
# gone <pid> <seconds>: true once the process has ended
gone() { local i; for i in $(seq 1 $(( $2 * 2 ))); do alive "$1" || return 0; sleep 0.5; done; return 1; }

# game <name> <hold> <server> <model>: starts the game in the background; GAME_LOG, GAME_PID (the game's own, from its log), SERVER_PID
game() {
  GAME_LOG=$OUT/npc_local_$1.log; GAME_PID=; SERVER_PID=
  : > "$GAME_LOG"
  local hold=; [ "$2" = hold ] && hold=hold
  local file=(); [ -n "$4" ] && file=(--npc-model-file "$4")
  ( [ -n "${SCRATCH_APPDATA:-}" ] && export APPDATA=$SCRATCH_APPDATA   # the game's user:// is the scratch profile
    "$GODOT" --headless --path . -- --npc-model-check $hold --npc-model local --npc-llama-server "$3" ${file[@]+"${file[@]}"} > "$GAME_LOG" 2>&1 ) &
  local i
  for i in $(seq 1 240); do
    GAME_PID=$(sed -n 's/.*game pid \([0-9]*\).*/\1/p' "$GAME_LOG" | head -1)
    [ -n "$GAME_PID" ] && break
    sleep 0.5
  done
  [ -n "$GAME_PID" ] && STARTED+=("$GAME_PID")
}
# wait_result <seconds>: until the log holds a RESULT line
wait_result() { local i; for i in $(seq 1 $(( $1 * 2 ))); do grep -q "npc-model-check\] RESULT" "$GAME_LOG" && return 0; sleep 0.5; done; return 1; }
server_pid() { SERVER_PID=$(sed -n 's/.*llama-server pid \([0-9]*\) started.*/\1/p' "$GAME_LOG" | head -1); [ -n "$SERVER_PID" ] && STARTED+=("$SERVER_PID"); true; }

echo "[npc-local] server $SERVER_W, model $MODEL_W"

# ---- a (start + valid reply), f (address), c (game killed hard) -------------------------------------------------
game hold hold "$SERVER_W" "$MODEL_W"
if wait_result 420 && grep -q "npc-model-check\] RESULT: ok" "$GAME_LOG"; then
  server_pid
  pass "a: started, valid reply: $(grep -h 'npc-model-check\] \(Ok\|Bad\|Unav\|Timed\)' "$GAME_LOG" | head -1 | cut -c1-200)"
  grep -h "\[npc\] local" "$GAME_LOG" | sed 's/^/[npc-local]          /'
else
  fail "a: no valid reply ($GAME_LOG)"; grep -h "npc" "$GAME_LOG" | tail -5; server_pid
fi
if [ -n "$SERVER_PID" ] && alive "$SERVER_PID"; then
  addrs=$(ps "(Get-NetTCPConnection -State Listen -OwningProcess $SERVER_PID).LocalAddress | Sort-Object -Unique")
  [ "$addrs" = 127.0.0.1 ] && pass "f: server pid $SERVER_PID listens on $addrs only" || fail "f: server pid $SERVER_PID listens on: ${addrs:-nothing}"
  taskkill //F //PID "$GAME_PID" > /dev/null 2>&1   # the game only, not its tree
  if gone "$GAME_PID" 10 && gone "$SERVER_PID" 10; then pass "c: game killed hard (pid $GAME_PID), server pid $SERVER_PID gone"
  else fail "c: server pid $SERVER_PID still running after the game was killed"; fi
else
  fail "f/c: no running server to check (pid '${SERVER_PID}')"
fi

# ---- b: normal exit ------------------------------------------------------------------------------------------------
game exit nohold "$SERVER_W" "$MODEL_W"
if wait_result 420; then
  server_pid
  if [ -n "$SERVER_PID" ] && gone "$GAME_PID" 30 && gone "$SERVER_PID" 10; then pass "b: normal exit, game pid $GAME_PID and server pid $SERVER_PID gone"
  else fail "b: server pid '${SERVER_PID}' outlived the normal exit (game pid $GAME_PID)"; fi
else fail "b: no result ($GAME_LOG)"; fi

# ---- h: the opt-in download's file, found with npcModelFile empty (#2377) -------------------------------------------------
# A hard link (or copy) of the model in a SCRATCH profile's user://models/npc (never the real user data); removed afterwards, the model itself stays.
SCRATCH=$OUT/npc_scratch_appdata
SCRATCH_APPDATA=$(cygpath -w "$(pwd)/$SCRATCH")
MODELS_DIR=$SCRATCH/Godot/app_userdata/UnitSportSwitzerland/models/npc
rm -rf "$SCRATCH"; mkdir -p "$MODELS_DIR"
game h_part nohold "$SERVER_W" ""   # nothing downloaded: no model file
if wait_result 60 && grep -q "local: no model file" "$GAME_LOG"; then pass "h0: no downloaded file, no model"; else fail "h0: expected 'local: no model file' ($GAME_LOG)"; fi
# a hard link; a copy when the model is on another drive
ln "$MODEL" "$MODELS_DIR/gemma-4-E4B-it-Q4_K_M.gguf" 2>/dev/null || cp "$MODEL" "$MODELS_DIR/gemma-4-E4B-it-Q4_K_M.gguf"
game h_downloaded nohold "$SERVER_W" ""
if wait_result 420 && grep -q "npc-model-check\] RESULT: ok" "$GAME_LOG"; then
  server_pid
  pass "h: downloaded file used with npcModelFile empty: $(grep -h 'npc-model-check\] \(Ok\|Bad\|Unav\|Timed\)' "$GAME_LOG" | head -1 | cut -c1-160)"
  gone "$GAME_PID" 30 && gone "$SERVER_PID" 10 || fail "h: server pid '${SERVER_PID}' outlived the game"
else fail "h: no valid reply from the downloaded file ($GAME_LOG)"; server_pid; fi
rm -rf "$SCRATCH"; SCRATCH_APPDATA=

# ---- d, e, g: the reasons, and no process ---------------------------------------------------------------------------
missing() { # name server model expected-text
  game "$1" nohold "$2" "$3"
  if wait_result 60 && ! grep -q "npc-model-check\] RESULT: ok" "$GAME_LOG" && grep -q "$4" "$GAME_LOG"; then
    server_pid
    [ -z "$SERVER_PID" ] && pass "$1: '$(grep -o "$4[^\"]*" "$GAME_LOG" | head -1)', no server started" || fail "$1: a server was started (pid $SERVER_PID)"
  else fail "$1: expected '$4' ($GAME_LOG)"; fi
}
missing d_no_model "$SERVER_W" "$MODEL_W.missing" "local: no model file"
missing e_no_server "$SERVER_W.missing" "$MODEL_W" "local: no llama-server"
# g: a program that imports a DLL that is not there: Windows must not ask a person to click (the loader's dialog would hang it)
cp "$SYSTEMROOT/System32/where.exe" "$OUT/npc_local_nodll.exe"
python -c "import sys; p = sys.argv[1]; d = bytearray(open(p, 'rb').read()); i = d.find(b'VERSION.dll'); d[i:i+7] = b'VERSIOX'; open(p, 'wb').write(d)" "$OUT/npc_local_nodll.exe"
t0=$SECONDS
missing g_missing_dll "$(cygpath -w "$(pwd)/$OUT/npc_local_nodll.exe")" "$MODEL_W" "local: no usable GPU"
echo "[npc-local]          g took $((SECONDS - t0)) s (a dialog would hold it for the 20 s listing limit)"

[ $FAILS -eq 0 ] && { echo "[npc-local] RESULT: ok"; exit 0; }
echo "[npc-local] RESULT: FAILED ($FAILS)"; exit 1
