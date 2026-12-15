#!/usr/bin/env bash
# One Godot run by hand (a probe, a check's flags, a quick look), as a test's window (#2338): a fresh user://
# of its own (test_output/probe/userdata) holding test_window.cfg, so the window never takes focus or the
# mouse and makes no sound (#1378), and the player's settings stay out of it. Never run $GODOT directly
# or the godot-ai MCP's project_run for a check: both take the pointer from whoever uses the machine.
#
#   tools/probe.sh [godot args...] -- <game args...>
#   e.g. tools/probe.sh --headless -- --world flat --systems physics --flagcheck
#        tools/probe.sh -- --world fixture --stairscheck
# Args before `--` go to Godot (--headless, --resolution, --fixed-fps), after it to the game.
# Env: GODOT (as tools/test.sh), PROBE_USERDATA (the user:// folder, wiped each run). Exits with Godot's code.
set -uo pipefail
cd "$(dirname "$0")/.."
. tools/lib/guard.sh

engine=()
while [ $# -gt 0 ] && [ "$1" != -- ]; do engine+=("$1"); shift; done
[ "${1:-}" = -- ] && shift

# Windows: the winget links start the GUI build and hang headless runs (docs/notes/general/godot-exe.md)
if [ -z "${GODOT:-}" ] && _guard_windows; then
  for g in "$(cygpath -u "${LOCALAPPDATA:-}" 2>/dev/null)"/Microsoft/WinGet/Packages/GodotEngine.GodotEngine.Mono_*/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe \
           /c/ProgramData/chocolatey/lib/godot-mono/tools/godot_v4.7.2-stable_mono_win64/godot_v4.7.2-stable_mono_win64_console.exe; do
    [ -f "$g" ] && { GODOT=$g; break; }
  done
fi
GODOT=${GODOT:-godot}

guard_test_userdata "${PROBE_USERDATA:-test_output/probe/userdata}" || { echo "[probe] no user:// folder" >&2; exit 2; }
${GUARD_GODOT_ENV[@]+"${GUARD_GODOT_ENV[@]}"} "$GODOT" ${engine[@]+"${engine[@]}"} --path . -- "$@"
