#!/usr/bin/env bash
# London, Ontario's full build (#2236, Ontario P7c): every cube stage on the sources of #2183, in MapSetup's cube order,
# into one region folder ready for tools/publish-region.sh. Notes: docs/notes/tools/region-publish.md.
#
#   tools/build-london.sh OUT [FROM=<stage>]      e.g. tools/build-london.sh E:/UnitSportSwitzerland/scratch/london
#
# Stages: heights profiles roads buildings network cover water paving trees fields living counts gtfs check. FROM= starts at one
# (the folder keeps what the earlier ones wrote). Each stage's log is OUT.logs/<stage>.log; the temp is OUT_temp.
# Sources (override any by environment): ONTARIO=E:/UnitSportSwitzerland/data/ontario, its HRDEM DTM and DSM, the
# Ontario OSM extract, ODB, OLC, ACI, OHN, the Ontario boundary, the traffic counts and LTC's GTFS. TP= a built TerrainPreprocessor (default: built here
# into OUT.bin, never inside the project). Peak RAM ~4.5 GB (the network stage), ~40 min on 8 threads.
set -euo pipefail
OUT=${1:?usage: tools/build-london.sh OUT [FROM=stage]}
for a in "${@:2}"; do case $a in FROM=*) FROM=${a#FROM=} ;; *) echo "unknown argument $a" >&2; exit 2 ;; esac; done
FROM=${FROM:-heights}
ONTARIO=${ONTARIO:-E:/UnitSportSwitzerland/data/ontario}
DTM=${DTM:-$ONTARIO/hrdem/hrdem-mosaic-1m/8_1-mosaic-1m-dtm.tif}
DSM=${DSM:-$ONTARIO/hrdem/hrdem-mosaic-1m/8_1-mosaic-1m-dsm.tif}
PBF=${PBF:-$(ls "$ONTARIO"/osm/ontario-*.osm.pbf | tail -1)}
ODB=${ODB:-$ONTARIO/odb/odb-v3-london-box.gpkg}
OLC=${OLC:-$ONTARIO/landcover/olc-v1-london-15m-utm17.tif}
ACI=${ACI:-$ONTARIO/landcover/aci-2025-london-30m-utm17.tif}
OHN_WATER=${OHN_WATER:-$ONTARIO/ohn/ohn-waterbody.geojson}
OHN_COURSES=${OHN_COURSES:-$ONTARIO/ohn/ohn-watercourse.geojson}
BOUNDARY=${BOUNDARY:-$ONTARIO/boundary/ontario-admin4.json}
GTFS=${GTFS:-$(ls "$ONTARIO"/gtfs/ltc-google_transit-*.zip | tail -1)}
COUNTS_CITY1=${COUNTS_CITY1:-$ONTARIO/traffic/london-traffic-volumes-1.geojson}
COUNTS_CITY2=${COUNTS_CITY2:-$ONTARIO/traffic/london-traffic-volumes-2.geojson}
COUNTS_MTO=${COUNTS_MTO:-$ONTARIO/traffic/mto-historical-aadt-london.geojson}
BOX=${BOX:-42.925,-81.31,43.035,-81.19}   # P0's London box (#2183), north edge 43.035 (#2439: 43.03 left out the leaf row north of the Kipps/Adelaide T, F4/L14/2790_1944); the leaves reach past it by up to a leaf
JOBS=${JOBS:-8}
TEMP=${OUT%/}_temp
LOGS=${OUT%/}.logs
for f in "$DTM" "$DSM" "$PBF" "$ODB" "$OLC" "$ACI" "$OHN_WATER" "$OHN_COURSES" "$BOUNDARY" "$GTFS" "$COUNTS_CITY1" "$COUNTS_CITY2" "$COUNTS_MTO"; do
  [ -f "$f" ] || { echo "[london] missing source: $f" >&2; exit 1; }
done
ROOT=$(cd "$(dirname "$0")/.." && pwd)
if [ -z "${TP:-}" ]; then
  echo "[london] building the preprocessor into ${OUT%/}.bin"
  dotnet build "$ROOT/tools/TerrainPreprocessor" -c Release -p:UseSharedCompilation=false -v q -nologo -o "${OUT%/}.bin" | grep -E "rror\(s\)" | sort -u
  TP=${OUT%/}.bin/TerrainPreprocessor.exe; [ -f "$TP" ] || TP=${OUT%/}.bin/TerrainPreprocessor
fi
mkdir -p "$OUT" "$TEMP" "$LOGS"

STAGES=(heights profiles roads buildings network cover water paving trees fields living counts gtfs check)
started=0
run() {  # run <stage> <args...>: skipped before FROM, logged, stops the build on a failure
  local stage=$1; shift
  [ "$stage" = "$FROM" ] && started=1
  [ $started = 1 ] || { echo "[london] $stage: skipped (FROM=$FROM)"; return 0; }
  local t0=$SECONDS
  echo "[london] $stage: $TP $*"
  if ! "$TP" "$@" > "$LOGS/$stage.log" 2>&1; then echo "[london] $stage FAILED: $LOGS/$stage.log" >&2; tail -5 "$LOGS/$stage.log" >&2; exit 1; fi
  echo "[london] $stage: done in $((SECONDS - t0)) s"
}
printf '%s\n' "${STAGES[@]}" | grep -qx "$FROM" || { echo "unknown stage $FROM (${STAGES[*]})" >&2; exit 2; }
# A finished store's ground is already carved by the water stage: rerunning it from profiles..water carves the beds twice
# (#2656: London's levels ~2 m lower, the check's mesh against the DEM off by 1.2 m). Heights rewrites the ground first.
case $FROM in profiles|roads|buildings|network|cover|water)
  if grep -q '(WaterBed)' "$OUT/cube_manifest.json" 2>/dev/null; then
    echo "[london] $OUT already has carved water beds: FROM=$FROM would carve them twice. Start from heights in an empty folder, or FROM=paving or later (#2656)" >&2
    exit 2
  fi ;;
esac

cd "$ROOT"   # the preprocessor reads its shared data (the geoid, the rules) from the repo
run heights   --cube --cube-out "$OUT" --geo-dem "$DTM" --cube-geo-box "$BOX" --jobs "$JOBS"
run profiles  --cube-profiles "$OUT" --rules-boundary "$BOUNDARY"
run roads     --cube-roads --cube-out "$OUT" --cube-osm "$PBF" --cube-geo-box "$BOX" --cube-temp "$TEMP" --jobs "$JOBS"
run buildings --cube-buildings --cube-out "$OUT" --temp "$TEMP" --odb "$ODB" --osm-pbf "$PBF" --geo-dsm "$DSM" --geo-dtm "$DTM" \
  --cube-geo-box "$BOX" --jobs "$JOBS"
run network   --cube-network --cube-out "$OUT" --cube-temp "$TEMP"
run cover     --cube-cover --cube-out "$OUT" --cube-geo-box "$BOX" --osm-pbf "$PBF" --cube-temp "$TEMP" --land-cover "$OLC" \
  --ohn-water "$OHN_WATER" --ohn-courses "$OHN_COURSES" --geo-dtm "$DTM"
run water     --cube-water --cube-out "$OUT" --water-max-depth 2.0
run paving    --cube-cover-network --cube-out "$OUT"
run trees     --cube-trees --cube-out "$OUT" --cube-temp "$TEMP" --geo-dsm "$DSM" --geo-dtm "$DTM" --land-cover "$OLC"
run fields    --cube-fields --cube-out "$OUT" --cube-geo-box "$BOX" --osm-pbf "$PBF" --cube-temp "$TEMP" --crops "$ACI"
# P7a's living city (#2229, docs/notes/tools/geo-living.md): names, venues and shops; AADT counts; LTC's buses
run living    --cube-living --cube-out "$OUT" --osm-pbf "$PBF" --cube-geo-box "$BOX" --temp "$TEMP"
run counts    --cube-counts --cube-out "$OUT" --cube-geo-box "$BOX" \
  --counts "$COUNTS_CITY1|VolumeCount|london|2023|StreetName" --counts "$COUNTS_CITY2|VolumeCount|london|2023|StreetName" \
  --counts "$COUNTS_MTO|AADT19|mto|2019|HIGHWAY"
run gtfs      --cube-gtfs --cube-out "$OUT" --gtfs "$GTFS" --agency "London Transit"
run check     --cube --cube-check-only --cube-out "$OUT" --geo-dem "$DTM"
echo "[london] built: $OUT ($(du -sh "$OUT" | cut -f1), $(ls "$OUT"/*.cubl | wc -l) bundles); logs in $LOGS"
