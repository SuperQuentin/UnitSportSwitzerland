#!/usr/bin/env bash
# Fast review of tests/TO-TEST-BY-HUMAN.md in a local web page (#3572; docs/notes/general/human-test-list.md).
#   tools/human-review.sh [--no-browser] [--port N]   start the server on 127.0.0.1 and open the page
#   tools/human-review.sh apply                       write the verdicts into the list (nothing is committed)
#   tools/human-review.sh report                      write and print the failures (test_output/human-review/report.md)
#   tools/human-review.sh list                        counts
# Env: GODOT (the Godot executable, see docs/notes/general/godot-exe.md).
set -u
cd "$(dirname "$0")/.."

# as in tools/playtest.sh
godot_exe() {
  if [ -n "${GODOT:-}" ]; then echo "$GODOT"; return; fi
  case "$(uname -s)" in
    MINGW* | MSYS* | CYGWIN*)
      for g in "$(cygpath -u "${LOCALAPPDATA:-}" 2>/dev/null)"/Microsoft/WinGet/Packages/GodotEngine.GodotEngine.Mono_*/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe \
               /c/ProgramData/chocolatey/lib/godot-mono/tools/godot_v4.7.2-stable_mono_win64/godot_v4.7.2-stable_mono_win64_console.exe; do
        [ -f "$g" ] && { echo "$g"; return; }
      done ;;
  esac
  echo godot
}

GODOT="$(godot_exe)"
export GODOT
for py in python3 python; do
  # -c '' fails for the Windows Store's python3 stub
  "$py" -c '' >/dev/null 2>&1 && exec "$py" tools/human_review.py "$@"
done
echo "Python 3 is needed" >&2
exit 1
