#!/usr/bin/env bash
# One frame-time run on a connected phone (#2171): tools/phone-measure.sh <label> <seconds> <game args...>
# The APK from tools/phone.sh must be installed (package ch.unitsport.switzerland.perf). Writes the game's arguments
# to user://cmdline.txt (Core/CmdArgs reads it on Android), starts the game, and after <seconds> pulls the game's own
# perf recording (--perflog, Core/PerfRecorder: frame, GPU and render-CPU ms, draws, primitives) and prints its summary.
# Put --perflog <seconds> in the arguments (it stops itself, then the summary is written): the recording starts at
# boot, so <seconds> is the longest to wait (startup is ~75 s). Logs land in test_output/phone/<label>/.
# Example: tools/phone-measure.sh street 120 --at 2500300,1118450 --heading 207 --seat kart --perflog 60
set -uo pipefail
cd "$(dirname "$0")/.."
export MSYS_NO_PATHCONV=1
ADB=${ADB:-$(command -v adb || echo "${LOCALAPPDATA:-}/Android/Sdk/platform-tools/adb.exe")}
[ -z "${ADB_SERIAL:-}" ] || ADB="$ADB -s $ADB_SERIAL"
PKG=ch.unitsport.switzerland.perf
[ $# -ge 2 ] || { echo "Usage: tools/phone-measure.sh <label> <seconds> <game args...>"; exit 2; }
LABEL=$1; SECS=$2; shift 2
OUT=test_output/phone/$LABEL; rm -rf "$OUT"; mkdir -p "$OUT"
$ADB shell am force-stop $PKG
$ADB shell run-as $PKG mkdir -p files
echo "$*" | $ADB shell run-as $PKG sh -c "'cat > files/cmdline.txt'"
$ADB shell run-as $PKG rm -rf files/perf_logs files/logs/godot.log
$ADB shell input keyevent KEYCODE_WAKEUP
$ADB shell wm dismiss-keyguard 2>/dev/null
$ADB logcat -c
$ADB shell am start -n $PKG/com.godot.game.GodotAppLauncher >/dev/null
# the summary is written when --perflog's time is up: wait for it, at most <seconds>
for ((i = 0; i < SECS; i += 5)); do
  sleep 5
  $ADB shell run-as $PKG sh -c "'cat files/perf_logs/*/summary.txt'" 2>/dev/null | grep -q . && break
done
$ADB logcat -d -s godot:I > "$OUT/godot.log"
dir=$($ADB shell run-as $PKG ls files/perf_logs | tr -d '\r' | tail -1)
for f in summary.txt frames.csv events.log; do $ADB shell run-as $PKG cat files/perf_logs/$dir/$f > "$OUT/$f" 2>/dev/null; done
$ADB shell run-as $PKG rm -f files/cmdline.txt
echo "== $LABEL ($*)"
grep -E "\[settings\]|\[world\] ready|\[seat\]" "$OUT/godot.log" | tail -3
cat "$OUT/summary.txt" | head -60
