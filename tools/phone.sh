#!/usr/bin/env bash
# Phone APK for measuring (#2171): the game as the phone build, from this checkout (HEAD plus the uncommitted
# changes to tracked files) in a temporary worktree outside the project. Debug-signed and debuggable (adb run-as
# reads user://), under its OWN package, ch.unitsport.switzerland.perf, so it installs beside a player's release app
# without touching its data (a different signature on the same package would need an uninstall, which wipes it).
# Usage: tools/phone.sh [--install] [--out <apk>]   (Git Bash; GODOT=<console exe> to override)
# --install: adb install -r on the connected phone (ADB_SERIAL=<serial> when several). Notes: docs/notes/core/platform.md.
set -euo pipefail
cd "$(dirname "$0")/.."
INSTALL=0; OUT=""
while [ $# -gt 0 ]; do case $1 in
  --install) INSTALL=1 ;;
  --out) OUT=$2; shift ;;
  *) echo "Unknown option: $1"; exit 2 ;;
esac; shift; done
GODOT=${GODOT:-'/c/ProgramData/chocolatey/lib/godot-mono/tools/godot_v4.7.2-stable_mono_win64/godot_v4.7.2-stable_mono_win64_console.exe'}
PACKAGE=ch.unitsport.switzerland.perf
STAGE=${PHONE_STAGE:-${TEMP:-/tmp}/unitsport-phone}
REPO=$PWD
MAIN=$(cd "$(git rev-parse --path-format=absolute --git-common-dir)/.." && pwd)
[ -n "$OUT" ] || OUT="$STAGE/UnitSportSwitzerland-phone-debug.apk"
PRESETS="$REPO/export_presets.cfg"; [ -f "$PRESETS" ] || PRESETS="$MAIN/export_presets.cfg"
[ -f "$PRESETS" ] || { echo "No export_presets.cfg here or in $MAIN"; exit 1; }
export MSBUILDDISABLENODEREUSE=1

mkdir -p "$STAGE"
WT="$STAGE/wt"
git worktree remove --force "$WT" 2>/dev/null || rm -rf "$WT"
git worktree add -q --detach "$WT" HEAD
trap 'cd "$REPO"; git -c core.longpaths=true worktree remove --force "$WT" 2>/dev/null || { rm -rf "$WT"; git worktree prune; }' EXIT
git diff HEAD --binary | (cd "$WT" && git apply --allow-empty)
cd "$WT"

# the Android preset of tools/release.sh (arm64, Gradle), with the perf package; the machine's presets give the exclude filter
cp "$PRESETS" export_presets.cfg
n=$(grep -c '^\[preset\.[0-9]*\]$' export_presets.cfg)
excl=$(sed -n 's/^exclude_filter="\(.*\)"$/\1/p' export_presets.cfg | head -1)
code=$(git rev-list --count HEAD)
cat >> export_presets.cfg <<EOF

[preset.$n]

name="PhonePerf"
platform="Android"
runnable=false
dedicated_server=false
custom_features=""
export_filter="all_resources"
include_filter="assets/music/*, assets/bodies/*"
exclude_filter="$excl"
export_path=""
patches=PackedStringArray()
encryption_include_filters=""
encryption_exclude_filters=""
seed=0
encrypt_pck=false
encrypt_directory=false
script_export_mode=2

[preset.$n.options]

custom_template/debug=""
custom_template/release=""
dotnet/include_scripts_content=false
dotnet/include_debug_symbols=false
dotnet/embed_build_outputs=false
gradle_build/use_gradle_build=true
gradle_build/export_format=0
gradle_build/compress_native_libraries=true
architectures/armeabi-v7a=false
architectures/arm64-v8a=true
architectures/x86=false
architectures/x86_64=false
keystore/release=""
keystore/release_user=""
keystore/release_password=""
version/code=$code
version/name="perf-$(git rev-parse --short HEAD)"
package/unique_name="$PACKAGE"
package/name="UnitSport Perf"
package/signed=true
screen/immersive_mode=true
command_line/extra_args="${PHONE_ENGINE_ARGS:-}"
shader_baker/enabled=true
permissions/access_network_state=true
permissions/access_wifi_state=true
permissions/change_wifi_multicast_state=true
permissions/internet=true
permissions/vibrate=true
EOF

# Optimize=true: a debug export's C# is otherwise built unoptimized and Mono's JIT then skips its own optimizations
dotnet build UnitSportSwitzerland.csproj -c Release
"$GODOT" --headless --path . --import || true
mkdir -p "$(dirname "$OUT")"; rm -f "$OUT"
# not headless: the Shader Baker bakes the material shaders into the APK only with the Mobile renderer up
Optimize=true GRADLE_OPTS="${GRADLE_OPTS:-} -Dorg.gradle.daemon=false" \
  "$GODOT" --rendering-driver vulkan --rendering-method mobile --path . --install-android-build-template --export-debug "PhonePerf" "$OUT" || true
[ -s "$OUT" ] || { echo "The export produced no APK"; exit 1; }
[ "$(unzip -l "$OUT" | grep -c '/UnitSportSwitzerland\.dll$')" -gt 0 ] || { echo "The APK has no UnitSportSwitzerland.dll"; exit 1; }
echo "Phone APK: $OUT ($(du -h "$OUT" | cut -f1))"

if [ $INSTALL = 1 ]; then
  ADB=${ADB:-$(command -v adb || echo "${LOCALAPPDATA:-}/Android/Sdk/platform-tools/adb.exe")}
  "$ADB" ${ADB_SERIAL:+-s "$ADB_SERIAL"} install -r "$OUT"
fi
