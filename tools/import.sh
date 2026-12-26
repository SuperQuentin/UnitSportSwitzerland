#!/usr/bin/env bash
# A worktree's Godot import cache, before its first run (#2819): copied from the other worktrees in seconds
# (tools/lib/import_seed.py); Godot starts, in the small-job slot, only for assets none of them has imported.
#   bash tools/import.sh [worktree]          GODOT=<godot>
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
cd "${1:-$here/..}" || exit 1
for py in python3 python; do "$py" -c '' 2>/dev/null && break; done
"$py" "$here/lib/import_seed.py" . && exit 0
for g in "${GODOT:-godot}" /c/ProgramData/chocolatey/lib/godot-mono/tools/*/Godot_v*_console.exe; do
  command -v "$g" > /dev/null && break
done
export GUARD_SMALL=1 GUARD_WHAT="${GUARD_WHAT:-import of ${PWD##*/} (~2 min)}"
source "$here/lib/guard.sh"
guard_lock 43200 1200 || exit 1
guard_run 900 test_output/import.log "$g" --headless --path . --import; code=$?
guard_unlock
exit $code
