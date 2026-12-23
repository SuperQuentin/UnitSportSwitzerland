# Two-client loopback checks (tools/*check.sh, docs/notes/general/twoclient-checks.md): a dedicated
# server, clients A and B, then the RESULT lines. Source it first thing:
#   . "$(dirname "$0")/lib/twoclient.sh" <name>
# It sources guard.sh, takes the heavy-run lock (unless GUARD_LOCK_HELD, as under tools/test.sh) and
# waits for 4 GB free, cds to the repo root and sets:
#   OUT     test_output
#   GODOT   the env value, else the Godot console exe on Windows (docs/notes/general/godot-exe.md), else godot
#   CH      (--chunks "$CHUNKS") when CHUNKS is set, else empty: pass it as ${CH[@]+"${CH[@]}"} (bash 3.2 + set -u)
#   NOTERRAIN (--chunks $OUT/no_terrain), an empty folder: for a check of the GENERATED world, on its
#           server and every client, so a terrain_location.json or UNITSPORT_CHUNKS pointing at real
#           tiles (the main checkout's) never puts real ground under its generated sites (#943)
#   TEST_FRAME=earth (env): every Godot run here takes --frame earth after its own args (G2 D0), and at exit the
#           check fails ("RESULT: FAILED", exit 1) if a server's or client's log does not state that frame
#           ("[frame] earth", #1683): a world that silently fell back to flat never passes
#   user:// a fresh $OUT/userdata_<name> for every Godot started here (APPDATA on Windows,
#           XDG_DATA_HOME on Linux, HOME of the Godot runs only on macOS), so loot, bank, placed,
#           birds, identity... are never the real ones; USERDATA=<dir> picks another, USERDATA=real
#           keeps the real one. Every one but the real one holds test_window.cfg (guard_quiet_godot,
#           #1378): a windowed client never takes focus and makes no sound
# Then:
#   tc_server <timeout_s> <wait_s> <log> args...   a headless server ($GODOT --headless --path . -- args)
#                                    in the background, its PID in SERVER; returns once its log says
#                                    "server listening" (or after wait_s, or when it died)
#   tc_client <timeout_s> <log> [--windowed] args...  a client, headless unless --windowed or WINDOWED=1;
#                                    runs in the foreground: add & (and $!) for a background one
#   tc_godot <timeout_s> <log> godot-args...  any other Godot run (a self-test), under guard_run
#   tc_userdata <dir>                the Godots started after it in this shell use <dir> (made if missing) as user://:
#                                    ( tc_userdata "$C_UD"; tc_client ... ) & for a client of its own
#   tc_stop [pid]                    kill a server (default $SERVER) and every process under it, by PID
#   tc_ok <n> <logs...>              true when the logs hold exactly n "RESULT: ok" lines
# Every run goes through guard_run (timeout and RAM floor, tree kill by PID); the servers left at
# exit are killed by the EXIT trap. If the script's own RAM watchdog fires, it prints
# "[<name>] RESULT: FAILED (stopped by a TERM ...)" and exits 143. A headless Godot may exit 139 after its result: read RESULT lines.
_tc_name=${1:?usage: . lib/twoclient.sh <name>}
. "$(dirname "${BASH_SOURCE[0]}")/guard.sh"
# the RAM watchdog ends this script with a TERM, after its Godots: say so, so the run never reads as a pass
trap 'trap "" TERM; echo "[$_tc_name] RESULT: FAILED (stopped by a TERM: RAM floor, see [guard] above)"; exit 143' TERM
set -u
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
OUT=test_output
mkdir -p "$OUT"

# the winget `godot` link hangs: on Windows default to the real console exe, as tools/test.sh does
if [ -z "${GODOT:-}" ] && [ -n "${LOCALAPPDATA:-}" ]; then
  for g in "$(cygpath -u "$LOCALAPPDATA" 2>/dev/null)"/Microsoft/WinGet/Packages/GodotEngine.GodotEngine.Mono_*/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe \
           /c/ProgramData/chocolatey/lib/godot-mono/tools/godot_v4.7.2-stable_mono_win64/godot_v4.7.2-stable_mono_win64_console.exe; do
    [ -f "$g" ] && { GODOT=$g; break; }
  done
fi
GODOT=${GODOT:-godot}
CH=(); [ -n "${CHUNKS:-}" ] && CH=(--chunks "$CHUNKS")
# (it must exist: TerrainPaths falls back to terrain_location.json when --chunks names no folder)
mkdir -p "$OUT/no_terrain"
NOTERRAIN=(--chunks "$OUT/no_terrain")

# user:// of every Godot started here: Windows reads APPDATA, Linux XDG_DATA_HOME, macOS neither:
# its user:// is $HOME/Library/Application Support/Godot/app_userdata/<project>. HOME goes to the
# Godot runs only (_tc_env), never exported: git, gh and dotnet in the script keep the real one.
_tc_env=()
tc_userdata() {
  local d
  # created here: a failed cd left d empty, and APPDATA=. put user:// (identity.key) in the checkout
  d=$(mkdir -p "$1" && cd "$1" && pwd) || exit 1
  if _guard_windows; then export APPDATA="$(cygpath -w "$d")"
  elif [ "$(uname)" = Darwin ]; then _tc_env=(env HOME="$d")
  else export XDG_DATA_HOME="$d"; fi
  guard_quiet_godot "$d"   # a windowed client never takes focus, and is silent (#1378)
}
if [ "${USERDATA:-}" != real ]; then
  _tc_ud=${USERDATA:-$OUT/userdata_$_tc_name}
  [ -z "${USERDATA:-}" ] && [ -d "$_tc_ud" ] && find "$_tc_ud" -mindepth 1 -delete
  mkdir -p "$_tc_ud"
  _tc_ud=$(cd "$_tc_ud" && pwd)
  tc_userdata "$_tc_ud"
  echo "[$_tc_name] user:// under $_tc_ud"
fi

_tc_servers=()
# every server's and client's log, for the frame check at exit: a file, as background clients run in subshells
# ($$ is this script's PID in them too)
_tc_logs=$OUT/.tc_logs.$$
: > "$_tc_logs"
_tc_cleanup() {
  local p
  # only the ones still up: a tree walk costs ~0.5 s on Git Bash, for a server tc_stop already took down
  for p in ${_tc_servers[@]+"${_tc_servers[@]}"}; do kill -0 "$p" 2>/dev/null && _guard_kill_tree "$p"; done
  [ -n "${GUARD_LOCK_HELD:-}" ] || guard_unlock
  # last, after the check's own RESULT line: tools/test.sh reads the last one
  # each log held to the frame it was started in: a script's own --frame earth stays earth in a flat run (the
  # earth-only checks), anything else is TEST_FRAME's (an own --frame flat in an earth run still fails)
  local f bad=0
  while IFS=$'\t' read -r f p; do
    [ -n "$p" ] && { TEST_FRAME=$f guard_frame_check "$_tc_name" "$p" || bad=1; }
  done < "$_tc_logs"
  rm -f "$_tc_logs"
  [ "$bad" = 0 ] || exit 1
}
trap _tc_cleanup EXIT
# under tools/test.sh the runner already holds the lock: taking it again would wait forever
if [ -z "${GUARD_LOCK_HELD:-}" ]; then guard_lock 1800 "${TC_HOLD:-1500}" || exit 1; fi
guard_wait_ram 4 600 || exit 1
# RAM watchdog for this script's own processes, once they can start (#2235): watching the script while it only
# queued for a slot killed it at every dip of the shared machine's RAM (30 tries in a row), freeing nothing
guard_watch $$ > /dev/null

# Ports per slot (#1008): checks run side by side in different slots of the heavy lock, and every script has a
# fixed PORT; the Godot runs here get --port N and 127.0.0.1:N / localhost:N moved by GUARD_SLOT * 1000, so slot
# 0 keeps today's ports and no script's PORT line changes. TC_PORT_OFFSET for a port a script uses otherwise.
TC_PORT_OFFSET=$(( ${GUARD_SLOT:-0} * 1000 ))
# a log for the frame check at exit, with the frame it must state ("" = none asked: TEST_FRAME unset)
_tc_register() {
  local log=$1 f=${TEST_FRAME:-}; shift
  [[ " $* " == *" --frame earth "* ]] && f=earth
  [ -n "$f" ] && printf '%s\t%s\n' "$f" "$log" >> "$_tc_logs"
  return 0
}
_tc_ports() {
  _tc_args=()
  local a prev=
  for a in "$@"; do
    if [ "$prev" = --port ] && [[ $a =~ ^[0-9]+$ ]]; then a=$(( a + TC_PORT_OFFSET ))
    elif [[ $a =~ ^(127\.0\.0\.1|localhost):([0-9]+)$ ]]; then a="${BASH_REMATCH[1]}:$(( BASH_REMATCH[2] + TC_PORT_OFFSET ))"
    fi
    _tc_args+=("$a"); prev=$a
  done
  # TEST_FRAME=earth (G2 D0, #1682): every Godot of the check under that frame. A script's own --frame is kept and
  # none added (GameSettings reads the last, ServerWorld the first: two would split the frame); the log check still
  # holds it to TEST_FRAME (#1710)
  [ -n "${TEST_FRAME:-}" ] && [[ " $* " != *" --frame "* ]] && _tc_args+=(--frame "$TEST_FRAME")
  return 0
}

# TEST_FRAME=earth: every Godot of a check makes its own fill leaves before it stands (a server round each body), so
# each gets this much longer before it is stopped (#1704; the probes' own waits for a joining player: ChatProbe.Joined)
_tc_earth_slack=0; [ "${TEST_FRAME:-}" = earth ] && _tc_earth_slack=${TC_EARTH_SLACK:-300}
tc_server() {
  local timeout_s=$(( $1 + _tc_earth_slack )) wait_s=$2 log=$3 i
  shift 3
  : > "$log"
  _tc_register "$log" "$@"
  _tc_ports "$@"; set -- ${_tc_args[@]+"${_tc_args[@]}"}
  guard_run "$timeout_s" "$log" ${_tc_env[@]+"${_tc_env[@]}"} "$GODOT" ${TC_MAX_FPS:+--max-fps $TC_MAX_FPS} --headless --path . -- "$@" &
  SERVER=$!
  _tc_servers+=("$SERVER")
  # every 0.2 s (#992): the clients start the moment it listens
  for i in $(seq 1 $(( wait_s * 5 ))); do
    grep -q "server listening" "$log" 2>/dev/null && return 0
    kill -0 "$SERVER" 2>/dev/null || return 1
    guard_nap 0.2
  done
  echo "[$_tc_name] the server did not listen within ${wait_s}s ($log)" >&2
  return 1
}

tc_client() {
  local timeout_s=$(( $1 + _tc_earth_slack )) log=$2 headless=--headless
  shift 2
  # TC_WINDOW: engine arguments of a windowed client (--position off the screen, --resolution)
  [ "${1:-}" = --windowed ] && { headless=${TC_WINDOW:-}; shift; }
  [ -n "${WINDOWED:-}" ] && headless=
  _tc_register "$log" "$@"
  _tc_ports "$@"; set -- ${_tc_args[@]+"${_tc_args[@]}"}
  guard_run "$timeout_s" "$log" ${_tc_env[@]+"${_tc_env[@]}"} "$GODOT" ${TC_MAX_FPS:+--max-fps $TC_MAX_FPS} $headless --path . -- "$@"
}

tc_godot() {
  local timeout_s=$1 log=$2; shift 2
  _tc_register "$log" "$@"
  _tc_ports "$@"; set -- ${_tc_args[@]+"${_tc_args[@]}"}
  guard_run "$timeout_s" "$log" ${_tc_env[@]+"${_tc_env[@]}"} "$GODOT" "$@"
}

tc_stop() { local p=${1:-$SERVER}; _guard_kill_tree "$p"; wait "$p" 2>/dev/null; return 0; }

tc_ok() { local n=$1; shift; [ "$(grep -h "RESULT: ok" "$@" 2>/dev/null | wc -l)" -eq "$n" ]; }
