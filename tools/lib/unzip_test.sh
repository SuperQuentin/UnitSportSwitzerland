#!/usr/bin/env bash
# Self-test of tools/lib/unzip.sh (#2880): the forms the release scripts use, on a small zip, seconds.
#   bash tools/lib/unzip_test.sh
set -o pipefail
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
D=$(mktemp -d); trap 'rm -rf "$D"' EXIT
for py in python3 python; do "$py" -c '' 2>/dev/null && break; done
fails=0; ok() { if [ "$2" = "$3" ]; then echo "ok    $1"; else echo "FAIL  $1: got '$2', wanted '$3'"; fails=$((fails + 1)); fi; }
cd "$D" || exit 1
"$py" - <<'PY'
import zipfile
with zipfile.ZipFile('a.zip', 'w') as z:
    z.writestr('Game.app/Contents/Resources/data/UnitSportSwitzerland.dll', b'game\r\n\0\n')
    z.writestr('build-1/bin/ffmpeg.exe', b'tool\r\n\0\n'); z.writestr('build-1/readme.txt', b'x')
PY
. "$here/unzip.sh"
echo "with $(type -t unzip) unzip"
ok "the list names the game" "$(unzip -l a.zip | grep -c '/UnitSportSwitzerland\.dll$')" 1
unzip -qo a.zip -d "all of it"
ok "everything in its folders" "$(cd "all of it" && find . -type f | sort | tr '\n' ' ')" \
  "./Game.app/Contents/Resources/data/UnitSportSwitzerland.dll ./build-1/bin/ffmpeg.exe ./build-1/readme.txt "
unzip -qjo a.zip '*/bin/ffmpeg.exe' -d one
ok "one file, without its folders" "$(ls one)" ffmpeg.exe
ok "its bytes" "$(cmp one/ffmpeg.exe "all of it/build-1/bin/ffmpeg.exe" && echo same)" same
unzip -qjo a.zip '*/bin/nothing' -d one > /dev/null 2>&1; ok "no such file fails" "$([ $? != 0 ] && echo yes)" yes
ok "and leaves nothing" "$(ls one)" ffmpeg.exe
echo text > b.zip; unzip -qo b.zip -d bad > /dev/null 2>&1; ok "a damaged zip fails" "$([ $? != 0 ] && echo yes)" yes
[ $fails = 0 ] && echo "RESULT: ok" || { echo "RESULT: FAILED $fails"; exit 1; }
