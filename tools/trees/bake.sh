#!/usr/bin/env bash
# bake.sh <scratch folder> [species ...]: pictures the grown trees into the impostor sheet, in the machine's small-job slot (~1 min).
# Run it after trees.py or cards.py, then tools/realistic/import.sh.
set -uo pipefail
cd "$(dirname "$0")/../.."
raw=$1; shift; mkdir -p "$raw"
export GUARD_SMALL=1 GUARD_WHAT="tree impostor bake (~1 min)"
. tools/lib/guard.sh
if [ -z "${GODOT:-}" ]; then
  for g in "$(cygpath -u "${LOCALAPPDATA:-}" 2>/dev/null)"/Microsoft/WinGet/Packages/GodotEngine.GodotEngine.Mono_*/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe \
           /c/ProgramData/chocolatey/lib/godot-mono/tools/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe; do
    [ -f "$g" ] && { GODOT=$g; break; }
  done
fi
real_appdata=${APPDATA:-}
guard_test_userdata "$raw/userdata" || exit 2
guard_lock 14400 600 || exit 1
trap guard_unlock EXIT
rm -f "$raw"/raw_*.png
guard_run 300 "$raw/bake.log" "${GODOT:-godot}" --rendering-method forward_plus --audio-driver Dummy --path tools/trees/bake -s bake.gd -- "$(cygpath -m "$PWD" 2>/dev/null || pwd)" "$(cygpath -m "$raw" 2>/dev/null || echo "$raw")" "$@"
grep -E "ERROR|SHADER|RESULT|bake\]" "$raw/bake.log"
grep -q "RESULT PASS" "$raw/bake.log" || exit 1
guard_unlock; trap - EXIT   # packing is some minutes of Python on a busy machine: the slot is only for Godot, and its time runs out
APPDATA=$real_appdata python tools/trees/bake/pack.py "$raw"
