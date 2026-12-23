#!/usr/bin/env bash
# An old photo's picture, rendered from the game itself (#2639, docs/notes/adventure/rephotography.md): the view from its stand
# in src/Adventure/Rewards/OldPhotos.cs, along its own axes, then the print (tools/oldphoto/print.py). Build the game first.
#
#   tools/oldphoto.sh <id>                e.g. REGION=E:/.../terrain_chunks tools/oldphoto.sh bettmerhorn-1957
#
# Writes assets/adventure/oldphotos/<id>.jpg; the raw view stays in test_output/oldphoto/<id>.png. Env:
#   REGION   the LV95 region the stand is in (required); for the ice of 1957, a copy made by tools/oldphoto/ice.py
#   AT_TIME  the hour, local (10:30)      DATE  the day (2027-07-15: summer, no occasion)
#   OUT      the print's path instead, e.g. to look at it first
#   GODOT    the Godot executable (as tools/probe.sh)
set -euo pipefail
cd "$(dirname "$0")/.."
id=${1:?usage: REGION=dir tools/oldphoto.sh <id>}
[ -d "${REGION:?REGION= the terrain_chunks the stand is in}" ] || { echo "no terrain at $REGION" >&2; exit 2; }
grep -q "new(\"$id\"" src/Adventure/Rewards/OldPhotos.cs || { echo "no old photo '$id' in OldPhotos.cs" >&2; exit 2; }
mkdir -p test_output/oldphoto assets/adventure/oldphotos
view=$(cd test_output/oldphoto && { pwd -W 2>/dev/null || pwd; })/$id.png
rm -f "$view"
# the stand's whole km: where the world opens
read -r e n < <(grep "new(\"$id\"" src/Adventure/Rewards/OldPhotos.cs | grep -oE '[0-9]{7}' | head -2 | tr '\n' ' '; echo)
# flat: the raised ice is LV95 tiles; nothing that moves, and the horizon far and clear
PROBE_USERDATA=test_output/oldphoto/userdata tools/probe.sh --resolution 1440x1080 --audio-driver Dummy -- --frame flat --chunks "$REGION" \
  --at "$e,$n" --origin "$((e / 1000 * 1000)),$((n / 1000 * 1000))" --oldphoto "$id,$view,20" --nohud --nocapture \
  --date "${DATE:-2027-07-15}" --time "${AT_TIME:-10:30}" --style cartoon --systems terrain,generated,physics,sky \
  --rings 12 --detail high --horizon 150 --fog off --vsync off --render-scale 1 --aa msaa4 > "test_output/oldphoto/$id.log" 2>&1 || true
grep -aE '\[shot\]|\[guard|SHADER ERROR' "test_output/oldphoto/$id.log" | tail -6 || true
[ -f "$view" ] || { echo "[oldphoto] no picture: test_output/oldphoto/$id.log" >&2; exit 1; }
python tools/oldphoto/print.py "$view" "${OUT:-assets/adventure/oldphotos/$id.jpg}"
