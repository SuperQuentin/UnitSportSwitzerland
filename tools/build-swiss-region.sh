#!/usr/bin/env bash
# The Earth leaves of any Swiss box on this machine, from the open Swiss sources into one region folder (#2938, first used for
# Zurich airport): every cube stage in MapSetup's order (tools/MapCore/Pipeline.cs, AddCubeSteps), without MapSetup's state or its
# pyramid, so it never touches the machine's own map. Notes: docs/notes/tools/swiss-region.md.
#
#   tools/build-swiss-region.sh sources BOX SRC [--dry-run]      downloads what only this box needs: heights and building sheets
#   tools/build-swiss-region.sh build BOX SRC OUT [FROM=<stage>] [TO=<stage>]
#
# BOX: minE,minN,maxE,maxN in LV95 metres, whole kilometres. SRC: the folder of this box's own downloads (swiss_chunks, buildings3d);
# the heights and sheets of the kilometre round the box come too, since a leaf reaches past the box and its streets and shadows
# need what stands there. OUT: the region; its logs are OUT.logs, its temp OUT_temp.
# Stages: heights roads buildings sources places network cover water covernet trees fields addresses pistes files check. FROM= starts at one
# (the folder keeps what the earlier ones wrote), TO= stops after one, so a long stage can have a queue slot of its own.
# The country-wide sources are only read, from DATA (default: the "data" of terrain_location.json, else ressources/data): swissTLM3D, the GWR,
# the OpenStreetMap extract, and the bike route keys, swissBATHY3D and the farm fields (LWB) where they are.
# TP= a built TerrainPreprocessor (required: build it with tools/build.sh, outside the project). JOBS= threads (8). BLOCKS= network blocks side
# by side, about 3 GB each (1).
set -euo pipefail
usage() { sed -n '6,7p' "$0" | sed 's/^# *//' >&2; exit 2; }
ROOT=$(cd "$(dirname "$0")/.." && pwd)
CMD=${1:-}; BOX=${2:-}; SRC=${3:-}
[ -n "$SRC" ] || usage
[[ $BOX =~ ^[0-9]{4}000,[0-9]{4}000,[0-9]{4}000,[0-9]{4}000$ ]] || { echo "BOX is minE,minN,maxE,maxN in LV95 metres, whole kilometres: $BOX" >&2; exit 2; }
IFS=, read -r E0 N0 E1 N1 <<<"$BOX"
[ "$E0" -lt "$E1" ] && [ "$N0" -lt "$N1" ] || { echo "BOX is empty: $BOX" >&2; exit 2; }

if [ "$CMD" = sources ]; then
  mkdir -p "$SRC"
  for ((e = E0 / 1000 - 1; e <= E1 / 1000; e++)); do for ((n = N0 / 1000 - 1; n <= N1 / 1000; n++)); do echo "$e-$n"; done; done > "$SRC/tiles.txt"
  echo "[swiss-region] $(wc -l < "$SRC/tiles.txt") tiles: the box and the kilometre round it"
  python "$ROOT/tools/swiss_data.py" swissalti3d --tiles-file "$SRC/tiles.txt" --out "$SRC/swiss_chunks" "${@:4}"
  python "$ROOT/tools/swiss_data.py" swissbuildings3d --tiles-file "$SRC/tiles.txt" --out "$SRC/buildings3d" "${@:4}"
  exit 0
fi
[ "$CMD" = build ] && [ -n "${4:-}" ] || usage
OUT=${4%/}
for a in "${@:5}"; do case $a in FROM=*) FROM=${a#FROM=} ;; TO=*) TO=${a#TO=} ;; *) echo "unknown argument $a" >&2; exit 2 ;; esac; done
FROM=${FROM:-heights} TO=${TO:-check} JOBS=${JOBS:-8} BLOCKS=${BLOCKS:-1}
TEMP=${OUT}_temp LOGS=${OUT}.logs
if [ -z "${DATA:-}" ]; then
  DATA=$(python -c 'import json,sys; print(json.load(open(sys.argv[1])).get("data",""))' "$ROOT/terrain_location.json" 2>/dev/null | tr -d '\r') || true
  DATA=${DATA:-$ROOT/ressources/data}
fi

newest() { ls "$@" 2>/dev/null | sort | tail -1 || true; }
TLM=${TLM:-$(newest "$DATA"/tlm3d/*.gpkg)}
PBF=${PBF:-$(newest "$DATA"/osm/switzerland-*.osm.pbf)}
GWR=${GWR:-$DATA/gwr/data.sqlite}
for f in "${TP:-(TP= a built TerrainPreprocessor)}" "${TLM:-$DATA/tlm3d/*.gpkg}" "${PBF:-$DATA/osm/switzerland-*.osm.pbf}" "$GWR"; do
  [ -f "$f" ] || { echo "[swiss-region] missing: $f" >&2; exit 1; }
done
# the newest flight of each sheet (MapSetup's rule)
buildings=()
while IFS= read -r zip; do buildings+=(--buildings-gdb "$zip"); done < <(ls "$SRC"/buildings3d/swissbuildings3d_3_0_*.gdb.zip 2>/dev/null | sort |
  awk '{ k = $0; sub(/.*swissbuildings3d_3_0_[0-9]+_/, "", k); last[k] = $0 } END { for (k in last) print last[k] }' | sort)
[ ${#buildings[@]} -gt 0 ] && ls "$SRC"/swiss_chunks/*.xyz.zip >/dev/null 2>&1 || { echo "[swiss-region] no heights or no building sheets in $SRC: run 'sources' first" >&2; exit 1; }
mkdir -p "$OUT" "$TEMP" "$LOGS"

STAGES=(heights roads buildings sources places network cover water covernet trees fields addresses pistes files check)
printf '%s\n' "${STAGES[@]}" | grep -qx "$FROM" || { echo "unknown stage $FROM (${STAGES[*]})" >&2; exit 2; }
printf '%s\n' "${STAGES[@]}" | sed -n "/^$FROM\$/,\$p" | grep -qx "$TO" || { echo "no stage $TO from $FROM on (${STAGES[*]})" >&2; exit 2; }
# a finished store's ground is already carved: heights has to write it anew first (#2656, as tools/build-london.sh)
case $FROM in roads|buildings|sources|places|network|cover|water)
  if grep -q '(WaterBed)' "$OUT/cube_manifest.json" 2>/dev/null; then
    echo "[swiss-region] $OUT already has carved water beds: FROM=$FROM would carve them twice. Start from heights in an empty folder, or FROM=covernet or later (#2656)" >&2
    exit 2
  fi ;;
esac
started=0
run() {  # run <stage> <args...>: skipped before FROM, logged, stops the build on a failure
  local stage=$1; shift
  [ "$stage" = "$FROM" ] && started=1
  [ $started = 1 ] || { echo "[swiss-region] $stage: skipped (FROM=$FROM)"; return 0; }
  local t0=$SECONDS
  echo "[swiss-region] $stage: start"
  echo "$TP $*" > "$LOGS/$stage.log"
  if ! "$TP" "$@" >> "$LOGS/$stage.log" 2>&1; then echo "[swiss-region] $stage FAILED: $LOGS/$stage.log" >&2; tail -5 "$LOGS/$stage.log" >&2; exit 1; fi
  echo "[swiss-region] $stage: done in $((SECONDS - t0)) s"
  if [ "$stage" = "$TO" ] && [ "$TO" != check ]; then echo "[swiss-region] stopped after $TO (TO=)"; exit 0; fi
}

cd "$ROOT"   # the preprocessor reads its shared data (the geoid, the rules, the overrides) from the repo
R=(--cube-out "$OUT") B=(--cube-box "$BOX") J=(--jobs "$JOBS")
bathy=(); [ -d "$DATA/bathy3d" ] && bathy=(--bathy "$DATA/bathy3d")
keys=(); [ -f "$DATA/routes/route_keys.sqlite" ] && keys=(--route-keys "$DATA/routes/route_keys.sqlite")
lwb=(); [ -d "$DATA/lwb" ] && lwb=(--fields "$DATA/lwb")
run heights   --cube "${R[@]}" --in "$SRC/swiss_chunks" "${B[@]}" --cube-cache "$TEMP/cube_cache" "${J[@]}"
run roads     --cube-roads "${R[@]}" --tlm "$TLM" "${keys[@]}" "${B[@]}" "${J[@]}"
run buildings --cube-buildings "${R[@]}" "${buildings[@]}" --gwr "$GWR" "${B[@]}" "${J[@]}"
run sources   --cube-sources "${R[@]}" --tlm "$TLM" --osm-pbf "$PBF" "${J[@]}"
run places    --cube-places "${R[@]}" --gwr "$GWR" --tlm "$TLM" "${J[@]}"
run network   --cube-network "${R[@]}" "${B[@]}" --blocks-parallel "$BLOCKS" "${J[@]}"
run cover     --cube-cover "${R[@]}" --tlm "$TLM" "${B[@]}" "${J[@]}"
run water     --cube-water "${R[@]}" "${bathy[@]}" "${J[@]}"
run covernet  --cube-cover-network "${R[@]}" "${B[@]}" "${J[@]}"
run trees     --cube-trees "${R[@]}" --tlm "$TLM" "${B[@]}" "${J[@]}"
run fields    --cube-fields "${R[@]}" "${lwb[@]}" --osm-pbf "$PBF" --gwr "$GWR" "${B[@]}" "${J[@]}"
run addresses --cube-addresses "${R[@]}" --gwr "$GWR" "${B[@]}"
run pistes    --cube-pistes "${R[@]}" --osm-pbf "$PBF" "${B[@]}" "${J[@]}"
# POIs, landings, lifts and the airports with their networks (airport_site_<ICAO>.json, docs/notes/world/airports.md)
run files     --cube-region-files "${R[@]}" --tlm "$TLM" --osm-pbf "$PBF" --gwr "$GWR" "${J[@]}"
run check     --cube --cube-check-only "${R[@]}" --in "$SRC/swiss_chunks" "${B[@]}" --cube-cache "$TEMP/cube_cache" "${J[@]}"
echo "[swiss-region] built: $OUT ($(du -sh "$OUT" | cut -f1), $(ls "$OUT"/*.cubl | wc -l) bundles); logs in $LOGS"
