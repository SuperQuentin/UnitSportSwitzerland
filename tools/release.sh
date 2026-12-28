#!/usr/bin/env bash
# Local release: next semver from commits since the last tag, Windows + Linux + macOS exports + an Android APK,
# GitHub release, then the delta files from the previous release (tools/deltas.sh).
# Usage: tools/release.sh [--dry-run] [--no-upload] [--ci]   (Git Bash or WSL, on a main in sync with origin/main; GODOT=godot on WSL)
# --dry-run: print the version and changelog only. --no-upload: build every export and the realistic texture pack but
# publish nothing (no deltas either).
# --ci: run from .github/workflows/release.yml, which already checked out the tip of main detached.
# The build runs in a temporary worktree of the released commit, so your working files are never touched.
# Needs: gh (logged in), dotnet, Godot mono + export templates (windows, linux, macos), export_presets.cfg in the repo root
# ("Linux", "macOS" and "Android" presets are added when missing), curl, unzip (or Windows' tar.exe), tar, xz, zip or PowerShell.
# The APK also needs the Android SDK path in the editor settings (seeded from ANDROID_HOME) and a release keystore in
# GODOT_ANDROID_KEYSTORE_RELEASE_PATH/_USER/_PASSWORD; without the keystore it is skipped.
set -euo pipefail
cd "$(dirname "$0")/.."
DRY=0; CI=0; NOUP=0; ANDROID_ONLY=0
for a in "$@"; do case $a in
  --dry-run) DRY=1 ;;
  --no-upload) NOUP=1 ;;
  --ci) CI=1 ;;
  --android-only) ANDROID_ONLY=1; NOUP=1 ;; # checks the APK build alone: no desktop exports, no release
  *) echo "Unknown option: $a"; exit 2 ;;
esac; done
GODOT=${GODOT:-'/c/ProgramData/chocolatey/lib/godot-mono/tools/godot_v4.7.2-stable_mono_win64/godot_v4.7.2-stable_mono_win64_console.exe'}
OUT=test_output/release; mkdir -p "$OUT"
# The exports run dotnet publish; reused MSBuild nodes outlive it holding Godot's console pipe, so the export never returns
export MSBUILDDISABLENODEREUSE=1

if [ $CI = 0 ] && [ $ANDROID_ONLY = 0 ]; then # an APK check builds any branch, it never releases
  [ "$(git branch --show-current)" = main ] || { echo "Not on main"; exit 1; }
  git fetch -q origin --tags
  [ "$(git rev-parse HEAD)" = "$(git rev-parse origin/main)" ] || { echo "main is not in sync with origin/main (push or pull first)"; exit 1; }
fi
SHA=$(git rev-parse HEAD)

last=$(git describe --tags --abbrev=0 "$SHA" --match 'v[0-9]*' 2>/dev/null || true)
if [ -n "$last" ]; then range="$last..$SHA"; cur="${last#v}"; else range="$SHA"; cur="0.0.0"; fi
IFS=. read -r MA MI PA <<< "$cur"

# major: BREAKING in any commit; minor: anything not fix/docs/chore/merge; patch: only fixes/refactors; none: docs/chore only
git log --no-merges --format='%s' $range > "$OUT/subjects.txt"
if git log --no-merges --format='%B' $range | grep -qE 'BREAKING'; then bump=major
elif grep -qvE '^:(bug|ambulance|recycle|art|white_check_mark|memo|wrench|twisted_rightwards_arrows):' "$OUT/subjects.txt"; then bump=minor
elif grep -qE '^:(bug|ambulance|recycle|art|white_check_mark):' "$OUT/subjects.txt"; then bump=patch
elif [ $ANDROID_ONLY = 1 ]; then bump=patch
else echo "Nothing releasable since ${last:-the start} (docs/chore only)."; exit 0; fi
case $bump in
  major) MA=$((MA+1)); MI=0; PA=0 ;;
  minor) MI=$((MI+1)); PA=0 ;;
  patch) PA=$((PA+1)) ;;
esac
V="$MA.$MI.$PA"

REPO_URL=$(git remote get-url origin | sed -E 's#git@github.com:#https://github.com/#; s#\.git$##')
# feature clips (#487, tools/record-clip.sh): every GIF in $OUT/clips/ is uploaded with the release and shown
# at the top of its notes, captioned by <name>.txt beside it or else its name; moved to clips/released/ after
shopt -s nullglob; CLIPS=("$PWD/$OUT"/clips/*.gif); shopt -u nullglob

section() { # title, ERE on the leading emoji code
  local body; body=$(git log --no-merges --format='%s' $range | grep -E "$2" | sed -E 's/^:[a-z0-9_+-]+: *//; s/^/- /') || true
  if [ -n "$body" ]; then printf '### %s\n%s\n\n' "$1" "$body"; fi
}
{
  if [ ${#CLIPS[@]} -gt 0 ]; then
    echo '### Highlights'
    for c in "${CLIPS[@]}"; do
      n=$(basename "$c" .gif); cap=${n//[-_]/ }
      if [ -s "${c%.gif}.txt" ]; then cap=$(head -1 "${c%.gif}.txt"); fi
      printf '**%s**\n\n![%s](%s/releases/download/v%s/%s)\n\n' "$cap" "$cap" "$REPO_URL" "$V" "$n.gif"
    done
  fi
  f=$(git log --no-merges --format='%s' $range | grep -vE '^:(bug|ambulance|memo|wrench|recycle|art|white_check_mark|boom):' | sed -E 's/^:[a-z0-9_+-]+: *//; s/^/- /') || true
  if [ -n "$f" ]; then printf '### Features and changes\n%s\n\n' "$f"; fi
  section "Fixes" '^:(bug|ambulance):'
  section "Docs and maintenance" '^:(memo|wrench|recycle|art|white_check_mark):'
  if [ -n "$last" ]; then echo "**Full diff:** $REPO_URL/compare/$last...v$V"; fi
} > "$OUT/notes.md"

echo "Next version: v$V ($bump)"; cat "$OUT/notes.md"
echo "Build features: ${UNITSPORT_FEATURES:-none} (UNITSPORT_FEATURES, docs/notes/general/build-features.md)"
[ $DRY = 1 ] && exit 0
. tools/lib/unzip.sh # stops here, before the build, when nothing can read a zip

WT="$PWD/$OUT/wt"; REPO=$PWD
git worktree remove --force "$WT" 2>/dev/null || true
git worktree add -q --detach "$WT" "$SHA"
trap 'cd "$REPO"; git worktree remove --force "$WT"' EXIT
# export_presets.cfg is gitignored (per machine), so the worktree does not have it
[ -f export_presets.cfg ] || { echo "No export_presets.cfg in the repo root"; exit 1; }
cp export_presets.cfg "$WT/"
cd "$WT"
sed -i "s|^config/name=.*|&\\nconfig/version=\"$V\"|" project.godot

ensure_preset() { # name, platform, extra option lines: appended to the (gitignored, per machine) export_presets.cfg when missing
  local f="$REPO/export_presets.cfg" n excl
  grep -q "^name=\"$1\"" "$f" && return
  n=$(grep -c '^\[preset\.[0-9]*\]$' "$f"); excl=$(sed -n 's/^exclude_filter="\(.*\)"$/\1/p' "$f" | head -1)
  echo "Adding preset.$n \"$1\" to export_presets.cfg"
  printf '\n[preset.%s]\n\nname="%s"\nplatform="%s"\nrunnable=false\ndedicated_server=false\ncustom_features=""\nexport_filter="all_resources"\ninclude_filter="assets/music/*, assets/bodies/*"\nexclude_filter="%s"\nexport_path=""\npatches=PackedStringArray()\nencryption_include_filters=""\nencryption_exclude_filters=""\nseed=0\nencrypt_pck=false\nencrypt_directory=false\nscript_export_mode=2\n\n[preset.%s.options]\n\ncustom_template/debug=""\ncustom_template/release=""\ndotnet/include_scripts_content=false\ndotnet/include_debug_symbols=false\ndotnet/embed_build_outputs=false\n%s\n' \
    "$n" "$1" "$2" "$excl" "$n" "$3" >> "$f"
}
ensure_preset "Linux" "Linux" 'binary_format/embed_pck=false
binary_format/architecture="x86_64"
texture_format/s3tc_bptc=true
texture_format/etc2_astc=false'
ensure_preset "macOS" "macOS" 'binary_format/architecture="universal"
texture_format/s3tc_bptc=true
texture_format/etc2_astc=true
application/bundle_identifier="ch.unitsport.switzerland"
codesign/codesign=1
notarization/notarization=0'
ensure_preset "Android" "Android" 'gradle_build/use_gradle_build=true
gradle_build/export_format=0
gradle_build/compress_native_libraries=true
architectures/armeabi-v7a=false
architectures/arm64-v8a=true
architectures/x86=false
architectures/x86_64=false
keystore/release=""
keystore/release_user=""
keystore/release_password=""
version/code=1
version/name=""
package/unique_name="ch.unitsport.switzerland"
package/name="UnitSport Switzerland"
package/signed=true
screen/immersive_mode=true
permissions/access_network_state=true
permissions/access_wifi_state=true
permissions/change_wifi_multicast_state=true
permissions/internet=true
permissions/vibrate=true'
cp "$REPO/export_presets.cfg" .
# the venues' tracker modules and the globe's shipped levels (#1430 H4) are no Godot resources: every
# preset packs them by name (#1244)
sed -i 's|^include_filter=""$|include_filter="assets/music/*, assets/bodies/*"|; s|^include_filter="assets/music/\*"$|include_filter="assets/music/*, assets/bodies/*"|' export_presets.cfg
# the shipped bases moved (#1849): assets/globe is assets/bodies/earth, beside every other body's in assets/bodies
sed -i 's|assets/globe/\*|assets/bodies/*|g; s|assets/bodies/earth/\*|assets/bodies/*|g' export_presets.cfg
# the realistic styles' material sets (436 MB of imported textures) are never in a desktop export: they are a pack of
# their own, downloaded once (#3299, docs/notes/styles/realistic-pack.md). Phones keep carrying them.
awk '/^name=/ { desktop = /^name="(Windows Desktop|Linux|macOS)"\r?$/ }
  desktop && /^exclude_filter="/ { sub(/^exclude_filter="/, "&assets/realistic/materials/*, ") } { print }' \
  export_presets.cfg > export_presets.tmp && mv export_presets.tmp export_presets.cfg
# Android installs an update only over a lower version code, so it follows the semver
sed -i -E "s|^version/code=.*|version/code=$((MA*10000+MI*100+PA))|; s|^version/name=.*|version/name=\"$V\"|" export_presets.cfg
# a preset made before #1029 still says no Gradle; only the Android preset has this key
sed -i -E "s|^gradle_build/use_gradle_build=.*|gradle_build/use_gradle_build=true|" export_presets.cfg
# ... nor packs its .so files (#1082): Gradle stores them uncompressed, 71 MB of the 126 MB APK
grep -q '^gradle_build/compress_native_libraries=' export_presets.cfg   || sed -i -E "s|^gradle_build/use_gradle_build=.*|&\ngradle_build/compress_native_libraries=true|" export_presets.cfg
sed -i -E "s|^gradle_build/compress_native_libraries=.*|gradle_build/compress_native_libraries=true|" export_presets.cfg

# yt-dlp + its QuickJS runtime (else 403s) + ffmpeg (CD burning, GPX video export) ship in bin/ beside the
# executable (BundledTools), one set per platform, cached in $OUT/tools/<platform>/ between releases; delete it to refresh
TOOLS="$REPO/$OUT/tools"
LLAMA_WIN=test_output/llama/windows # tools/build-llama.ps1 output (REPO is the main checkout, not the temporary worktree)
YT=https://github.com/yt-dlp/yt-dlp/releases/latest/download QJ=https://github.com/quickjs-ng/quickjs/releases/latest/download
FF=https://github.com/BtbN/FFmpeg-Builds/releases/download/latest
get() { [ -s "$1" ] || curl -fsSL -o "$1" "$2"; }
# A tool that cannot be downloaded is left out of that platform, never fatal (#1050: the macOS ffmpeg host
# answered 521 and took the whole release down). The game finds it on PATH then (BundledTools), as an Intel
# Mac does, and the notes say what is missing.
MISSING_TOOLS=()
fetch() { # platform, tool, file, url
  get "$3" "$4" && return 0
  rm -f "$3"; echo "WARNING: could not download $2 for $1 ($4)"; return 1
}
ship() { # platform, from, bin dir, tools...: what did not arrive or did not unpack is named, never silently left out
  local p=$1 t=$2 b=$3 f; shift 3
  for f in "$@"; do
    if [ -s "$t/$f" ]; then cp "$t/$f" "$b/"
    else echo "WARNING: no ${f%.exe} for $p; this release ships without it"; MISSING_TOOLS+=("${f%.exe} ($p)"); fi
  done
}
fetch_tools() { # platform, bin dir
  local t="$TOOLS/$1"; mkdir -p "$t" "$2/video_track"
  # the video tracker (#3000, CdLibrary.Motion): scripts only, the host needs its own Python (tools/deploy/get-video-tracker.sh)
  cp tools/video-track.py tools/video-look.py "$2/" && cp tools/video_track/*.py "$2/video_track/"
  case $1 in
    windows) # LGPL ffmpeg (BtbN, libvorbis included)
      fetch Windows yt-dlp "$t/yt-dlp.exe" $YT/yt-dlp.exe || true
      fetch Windows qjs "$t/qjs.exe" $QJ/qjs-windows-x86_64.exe || true
      [ -s "$t/ffmpeg.exe" ] || { fetch Windows ffmpeg "$t/ffmpeg.zip" $FF/ffmpeg-master-latest-win64-lgpl.zip && unzip -qjo "$t/ffmpeg.zip" '*/bin/ffmpeg.exe' -d "$t"; } || true
      ship Windows "$t" "$2" yt-dlp.exe qjs.exe ffmpeg.exe
      # the NPC model's llama-server (Vulkan), built by hand with tools/build-llama.ps1 into the main checkout (#2377)
      if [ -s "$REPO/$LLAMA_WIN/llama-server.exe" ]; then mkdir -p "$2/llama" && cp "$REPO/$LLAMA_WIN"/* "$2/llama/"
      else echo "WARNING: no $LLAMA_WIN/llama-server.exe (run tools/build-llama.ps1), this release ships without the NPC model's server"; fi ;;
    linux) # x86_64, LGPL ffmpeg (BtbN)
      fetch Linux yt-dlp "$t/yt-dlp" $YT/yt-dlp_linux || true
      fetch Linux qjs "$t/qjs" $QJ/qjs-linux-x86_64 || true
      [ -s "$t/ffmpeg" ] || { fetch Linux ffmpeg "$t/ffmpeg.tar.xz" $FF/ffmpeg-master-latest-linux64-lgpl.tar.xz && tar -xJf "$t/ffmpeg.tar.xz" -C "$t" --wildcards --strip-components=2 '*/bin/ffmpeg'; } || true
      ship Linux "$t" "$2" yt-dlp qjs ffmpeg ;;
    macos) # yt-dlp universal; qjs and ffmpeg (martin-riedl.de, GPL, libvorbis) Apple Silicon only: Intel Macs use PATH
      fetch macOS yt-dlp "$t/yt-dlp" $YT/yt-dlp_macos || true
      fetch macOS qjs "$t/qjs" $QJ/qjs-darwin-arm64 || true
      [ -s "$t/ffmpeg" ] || { fetch macOS ffmpeg "$t/ffmpeg.zip" https://ffmpeg.martin-riedl.de/redirect/latest/macos/arm64/release/ffmpeg.zip && unzip -qjo "$t/ffmpeg.zip" ffmpeg -d "$t"; } || true
      ship macOS "$t" "$2" yt-dlp qjs ffmpeg ;;
  esac
  return 0
}
# tar.gz with Unix modes set explicitly (NTFS has none): $1 archive, $2 dir, then the paths to mark executable
tarball() {
  local out=$1 dir=$2; shift 2
  local all; all=$(cd "$dir" && ls -A); printf '%s\n' "$@" > "$dir.exec"
  tar -cf "${out%.gz}" -C "$dir" --owner=0 --group=0 --mode=a+rX,u+w --exclude-from="$dir.exec" $all
  tar -rf "${out%.gz}" -C "$dir" --owner=0 --group=0 --mode=0755 "$@"
  gzip -f "${out%.gz}"
}
SKIPPED=()
export_preset() { # preset, output file: returns 1 (never exits) so the caller can skip that platform
  # Android is a Gradle build (#1029: the .gpx intent filter of addons/unitsport_android); its build
  # template (android/, gitignored) is installed fresh from the export templates at each export
  # ... and without the Gradle daemon: it inherits the export's output handles, so Godot (and a CI
  # step reading it) waited on it long after the APK was written
  local template=(); [ "$1" = "Android" ] && template=(--install-android-build-template)
  GRADLE_OPTS="${GRADLE_OPTS:-} -Dorg.gradle.daemon=false" "$GODOT" --headless --path . "${template[@]}" --export-release "$1" "$2" || true
  if [ ! -e "$2" ]; then echo "WARNING: export \"$1\" produced nothing (template missing on this host?), skipping that platform"
  # a failed dotnet publish still writes the export, just without the game (#548): never ship that
  elif ! has_game "$2"; then echo "WARNING: export \"$1\" has no UnitSportSwitzerland.dll (dotnet publish failed), skipping that platform"
  else return 0; fi
  SKIPPED+=("$1"); return 1
}
has_game() { # export output: an archive (.zip/.apk) or the executable inside its build dir
  case $1 in *.zip|*.apk) unzip -l "$1" | grep '/UnitSportSwitzerland\.dll$' > /dev/null ;; # not -q: it breaks the pipe
    *) find "$(dirname "$1")" -name UnitSportSwitzerland.dll | grep -q . ;; esac
}

dotnet build UnitSportSwitzerland.csproj -c Release
"$GODOT" --headless --path . --import || true
rm -rf build; mkdir -p build/windows build/linux build/macos
ASSETS=()

# The pack is named by what goes into it (the sources' git hashes, LFS pointers and .import settings), so unchanged
# materials keep their name: nobody downloads them again and they are not uploaded again. A published pack is never
# rebuilt: this release expects the published file's own size and SHA-256. Bump "s3tc 1" if realistic_pack.gd changes
# what it writes.
PACK_TAG=realistic-pack
PACK_NAME=realistic-materials-s3tc-$( { echo "s3tc 1"; git ls-files -s -- assets/realistic/materials; } | sha256sum | cut -c1-16).zip
PACK="$REPO/$OUT/$PACK_NAME" PACK_NEW=0
if [ $ANDROID_ONLY = 0 ]; then
  published=$(gh release view $PACK_TAG --json assets --jq ".assets[] | select(.name == \"$PACK_NAME\") | \"\(.size) \(.digest)\"" 2>/dev/null || true)
  if [[ $published == *sha256:* ]]; then
    PACK_SIZE=${published%% *} PACK_SHA=${published##*sha256:}
  else
    if [ -n "$published" ]; then gh release download $PACK_TAG -p "$PACK_NAME" -D "$REPO/$OUT" --clobber
    else
      PACK_NEW=1; rm -f "$PACK"
      "$GODOT" --headless --path . -s tools/realistic_pack.gd -- "$(cygpath -m "$PACK" 2>/dev/null || echo "$PACK")"
      [ -s "$PACK" ] || { echo "The realistic pack was not built"; exit 1; }
    fi
    PACK_SIZE=$(($(wc -c < "$PACK"))) PACK_SHA=$(sha256sum "$PACK" | cut -d' ' -f1)
  fi
  echo "Realistic pack: $PACK_NAME, $((PACK_SIZE / 1000000)) MB"
  sed -i "s|^config/version=.*|&\\nconfig/realistic_pack=\"$PACK_NAME\|$PACK_SIZE\|$PACK_SHA\"|" project.godot
fi

# the size gate of the desktop downloads, as the APK's (#3299): over it they still ship, with the log, the notes and
# CI saying by how much. DESKTOP_BUDGET_MB overrides all three.
SIZE_OVER=()
budget() { # archive, platform, its budget in MB
  local mb=$(($(wc -c < "$1") / 1000000)) max=${DESKTOP_BUDGET_MB:-$3}
  echo "$2 archive: $mb MB (budget $max MB)"
  [ "$mb" -le "$max" ] || { SIZE_OVER+=("the $2 download is $mb MB, $((mb - max)) MB over its $max MB budget"); echo "WARNING: ${SIZE_OVER[-1]}"; }
}

if [ $ANDROID_ONLY = 0 ] && export_preset "Windows Desktop" build/windows/UnitSportSwitzerland.exe; then
  fetch_tools windows build/windows/bin
  ZIP="$REPO/$OUT/UnitSportSwitzerland-v$V-windows.zip"; rm -f "$ZIP"
  if command -v zip >/dev/null; then (cd build/windows && zip -qr "$ZIP" .)
  else powershell -NoProfile -Command "Compress-Archive -Path 'build/windows/*' -DestinationPath '$(cygpath -w "$ZIP" 2>/dev/null || echo "$ZIP")'"; fi
  ASSETS+=("$ZIP"); budget "$ZIP" Windows 330
fi

if [ $ANDROID_ONLY = 0 ] && export_preset "Linux" build/linux/UnitSportSwitzerland.x86_64; then
  fetch_tools linux build/linux/bin
  TGZ="$REPO/$OUT/UnitSportSwitzerland-v$V-linux-x86_64.tar.gz"
  tarball "$TGZ" build/linux UnitSportSwitzerland.x86_64 $(cd build/linux && find bin -type f ! -name '*.py' 2>/dev/null)
  ASSETS+=("$TGZ"); budget "$TGZ" Linux 340
fi

# Godot can only write a macOS export as a .zip off a Mac; unpacked here so the tools go inside the bundle
# (Contents/MacOS/bin, next to the executable) and the exec bits are set. Unsigned: first launch needs xattr -cr.
if [ $ANDROID_ONLY = 0 ] && export_preset "macOS" build/macos.zip; then
  unzip -qo build/macos.zip -d build/macos
  APP=$(cd build/macos && ls -d *.app | head -1)
  fetch_tools macos "build/macos/$APP/Contents/MacOS/bin"
  TGZ="$REPO/$OUT/UnitSportSwitzerland-v$V-macos.tar.gz"
  tarball "$TGZ" build/macos $(cd build/macos && find "$APP/Contents/MacOS" -type f)
  ASSETS+=("$TGZ"); budget "$TGZ" macOS 400
fi

# Sideloaded APK (#544): no bin/ tools and no deltas. Signed with the release keystore Godot reads from
# GODOT_ANDROID_KEYSTORE_RELEASE_*; every release must use the same one, or phones refuse the update.
if [ -z "${GODOT_ANDROID_KEYSTORE_RELEASE_PATH:-}" ]; then
  echo "WARNING: no GODOT_ANDROID_KEYSTORE_RELEASE_PATH, skipping the Android APK"; SKIPPED+=("Android")
else
  APK="$REPO/$OUT/UnitSportSwitzerland-v$V-android-arm64.apk"; rm -f "$APK"
  # a failed .NET publish still yields an APK, just without the game: never ship that
  # "A valid Android SDK path is required": Editor Settings > Export > Android > Android SDK Path (ANDROID_HOME
  # only seeds a fresh editor settings file, as on CI)
  if export_preset "Android" "$APK"; then
    ASSETS+=("$APK")
    # the size gate (#1198): over budget it still ships, but the log, the notes and CI say by how much
    APK_MB=$(( $(wc -c < "$APK") / 1000000 )); echo "Android APK: $APK_MB MB (budget ${APK_BUDGET_MB:-100} MB)"
    if [ "$APK_MB" -gt "${APK_BUDGET_MB:-100}" ]; then
      APK_OVER="the Android APK is $APK_MB MB, $((APK_MB - ${APK_BUDGET_MB:-100})) MB over its ${APK_BUDGET_MB:-100} MB budget"
      echo "WARNING: $APK_OVER (tools/apksizecheck.sh names what the publish adds)"
    fi
  fi
fi

[ ${#ASSETS[@]} -gt 0 ] || { echo "Every export failed, nothing to release. Are the mono export templates installed?"; exit 1; }
# Say so in the notes rather than silently shipping fewer downloads than usual.
if [ ${#SKIPPED[@]} -gt 0 ]; then
  printf '\n_Built on a host that could not export %s, so this release ships without it._\n' \
    "$(IFS=,; echo "${SKIPPED[*]}")" >> "$REPO/$OUT/notes.md"
fi
for over in "${APK_OVER:-}" "${SIZE_OVER[@]}"; do
  if [ -n "$over" ]; then printf '\n_Size: %s._\n' "$over" >> "$REPO/$OUT/notes.md"; fi
done
if [ ${#MISSING_TOOLS[@]} -gt 0 ]; then
  printf '\n_This release was built without %s: those builds use the copy on your PATH instead._\n' \
    "$(IFS=,; echo "${MISSING_TOOLS[*]}")" >> "$REPO/$OUT/notes.md"
fi

if [ $NOUP = 1 ]; then
  echo "Built v$V without releasing${SKIPPED[0]+, skipping ${SKIPPED[*]}}:"
  for a in "${ASSETS[@]}"; do echo "  $(du -h "$a" | cut -f1)	${a#$REPO/}"; done
  exit 0
fi

# the pack first: no release is out before what it expects can be downloaded. Its release is a prerelease, never
# "latest", with no v tag, so the updater, deltas.sh and the version numbers pass it by; old packs stay.
if [ $PACK_NEW = 1 ]; then
  gh release view $PACK_TAG >/dev/null 2>&1 || gh release create $PACK_TAG --target "$SHA" --prerelease --latest=false \
    --title "Realistic textures" --notes "The realistic styles' textures, downloaded by the game when needed. Not a game version."
  gh release upload $PACK_TAG "$PACK"
fi

gh release create "v$V" "${ASSETS[@]}" "${CLIPS[@]}" --target "$SHA" --title "v$V" --notes-file "$REPO/$OUT/notes.md"
if [ ${#CLIPS[@]} -gt 0 ]; then
  mkdir -p "$REPO/$OUT/clips/released/v$V"
  for c in "${CLIPS[@]}" "${CLIPS[@]/%.gif/.txt}"; do if [ -e "$c" ]; then mv "$c" "$REPO/$OUT/clips/released/v$V/"; fi; done
fi
echo "Released v$V with ${#ASSETS[@]} asset(s)${SKIPPED[0]+, skipping ${SKIPPED[*]}}"

# delta updates (#532): the game updates from $last with these instead of the full archive
if [ -n "$last" ]; then
  (cd "$REPO" && tools/deltas.sh "$last" "v$V" --upload) || echo "Deltas failed; the release stands. Retry with: tools/deltas.sh $last v$V --upload"
fi
# On CI, a skipped platform is a run annotation, not only a log line: v0.28-v0.31.1 shipped no APK unnoticed
[ $CI = 1 ] && [ -n "${APK_OVER:-}" ] && echo "::warning title=Android APK over budget::v$V: $APK_OVER"
for over in "${SIZE_OVER[@]}"; do if [ $CI = 1 ]; then echo "::warning title=Download over budget::v$V: $over"; fi; done
# ::error, not ::warning: GitHub keeps 10 warnings per step and the C# build's fill them (v0.214-v0.290 shipped
# no APK under a dropped warning); the job summary says it on the run's page too
if [ $CI = 1 ] && [ ${#SKIPPED[@]} -gt 0 ]; then
  echo "::error title=Release skipped platforms::v$V shipped without ${SKIPPED[*]} (see the export log above)"
  [ -n "${GITHUB_STEP_SUMMARY:-}" ] && echo "**v$V shipped without ${SKIPPED[*]}** (see the export log)" >> "$GITHUB_STEP_SUMMARY"
fi
