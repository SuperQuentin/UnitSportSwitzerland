#!/usr/bin/env bash
# One headless Godot import of this checkout in the machine's small-job slot (#2729): new textures and models, no window.
set -uo pipefail
cd "$(dirname "$0")/../.."
export GUARD_SMALL=1 GUARD_WHAT=${GUARD_WHAT:-"import of $(basename "$PWD") (~2 min)"}
. tools/lib/guard.sh
if [ -z "${GODOT:-}" ] && _guard_windows; then
  for g in "$(cygpath -u "${LOCALAPPDATA:-}" 2>/dev/null)"/Microsoft/WinGet/Packages/GodotEngine.GodotEngine.Mono_*/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe \
           /c/ProgramData/chocolatey/lib/godot-mono/tools/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe; do
    [ -f "$g" ] && { GODOT=$g; break; }
  done
fi
log=${1:-test_output/import.log}
mkdir -p "$(dirname "$log")"
guard_test_userdata "$(dirname "$log")/import-userdata" || exit 2
guard_lock 14400 600 || exit 1
trap guard_unlock EXIT
guard_run 580 "$log" "${GODOT:-godot}" --headless --import --path .
rc=$?
echo "[import] exit $rc, $(ls .godot/imported 2>/dev/null | wc -l) files"
exit $rc
