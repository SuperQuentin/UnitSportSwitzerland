#!/usr/bin/env bash
# London, Ontario's full build (#2236, Ontario P7c): every cube stage on the sources of #2183, in MapSetup's cube order,
# into one region folder ready for tools/publish-region.sh. Notes: docs/notes/tools/region-publish.md.
#
#   tools/build-london.sh OUT [FROM=<stage>] [TO=<stage>]      e.g. tools/build-london.sh E:/UnitSportSwitzerland/scratch/london
#
# Stages: heights profiles roads buildings gtfs network cover water paving trees fields living counts airports check. FROM= starts at one
# (the folder keeps what the earlier ones wrote), TO= stops after one, so a long stage can have a queue slot of its own. Each stage's log is OUT.logs/<stage>.log; the temp is OUT_temp.
# Sources (override any by environment): ONTARIO=E:/UnitSportSwitzerland/data/ontario, its HRDEM DTM and DSM, the
# Ontario OSM extract, ODB, OLC, ACI, OHN (these five over the box: $BOX_SOURCES, by MapSetup --hrdem and tools/ontario_sources.py), the Ontario boundary, the traffic counts and LTC's GTFS. TP= a built TerrainPreprocessor (default: built here
# into OUT.bin, never inside the project). Peak RAM 7.0 GB (the network stage, up to 1.5 h of it on a busy machine).
set -euo pipefail
OUT=${1:?usage: tools/build-london.sh OUT [FROM=stage] [TO=stage]}
for a in "${@:2}"; do case $a in FROM=*) FROM=${a#FROM=} ;; TO=*) TO=${a#TO=} ;; *) echo "unknown argument $a" >&2; exit 2 ;; esac; done
FROM=${FROM:-heights}
TO=${TO:-check}
ONTARIO=${ONTARIO:-E:/UnitSportSwitzerland/data/ontario}
BOX_SOURCES=${BOX_SOURCES:-$ONTARIO/london-yxu}   # the sources cut to the box below (#2580: the airport)
DTM=${DTM:-$BOX_SOURCES/hrdem-mosaic-1m/8_1-mosaic-1m-dtm.tif}
DSM=${DSM:-$BOX_SOURCES/hrdem-mosaic-1m/8_1-mosaic-1m-dsm.tif}
PBF=${PBF:-$(ls "$ONTARIO"/osm/ontario-*.osm.pbf | tail -1)}
ODB=${ODB:-$BOX_SOURCES/odb.gpkg}
OLC=${OLC:-$BOX_SOURCES/olc.tif}
ACI=${ACI:-$BOX_SOURCES/aci.tif}
OHN_WATER=${OHN_WATER:-$BOX_SOURCES/ohn-waterbody.geojson}
OHN_COURSES=${OHN_COURSES:-$BOX_SOURCES/ohn-watercourse.geojson}
BOUNDARY=${BOUNDARY:-$ONTARIO/boundary/ontario-admin4.json}
GTFS=${GTFS:-$(ls "$ONTARIO"/gtfs/ltc-google_transit-*.zip | tail -1)}
COUNTS_CITY1=${COUNTS_CITY1:-$ONTARIO/traffic/london-traffic-volumes-1.geojson}
COUNTS_CITY2=${COUNTS_CITY2:-$ONTARIO/traffic/london-traffic-volumes-2.geojson}
COUNTS_MTO=${COUNTS_MTO:-$ONTARIO/traffic/mto-historical-aadt-london.geojson}
# P0's London box (#2183: 42.925,-81.31,43.035,-81.19) grown east and north to the airport, YXU (#2580): its leaves share the
# level-9 bundle F4/87_60 with London's, and two regions may not hold one bundle
# (south-west corner moved out 80 m: F4/L14/2778_1961 only touched it, and the 50 m probes missed it on the wider clip)
BOX=${BOX:-42.9243,-81.311,43.065,-81.115}   # the leaves reach past it by up to a leaf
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

STAGES=(heights profiles roads buildings gtfs network cover water paving trees fields living counts airports check)
started=0
run() {  # run <stage> <args...>: skipped before FROM, logged, stops the build on a failure
  local stage=$1; shift
  [ "$stage" = "$FROM" ] && started=1
  [ $started = 1 ] || { echo "[london] $stage: skipped (FROM=$FROM)"; return 0; }
  local t0=$SECONDS
  echo "[london] $stage: $TP $*"
  if ! "$TP" "$@" > "$LOGS/$stage.log" 2>&1; then echo "[london] $stage FAILED: $LOGS/$stage.log" >&2; tail -5 "$LOGS/$stage.log" >&2; exit 1; fi
  echo "[london] $stage: done in $((SECONDS - t0)) s"
  if [ "$stage" = "$TO" ] && [ "$TO" != check ]; then echo "[london] stopped after $TO (TO=)"; exit 0; fi
}
printf '%s\n' "${STAGES[@]}" | grep -qx "$FROM" || { echo "unknown stage $FROM (${STAGES[*]})" >&2; exit 2; }
printf '%s\n' "${STAGES[@]}" | sed -n "/^$FROM\$/,\$p" | grep -qx "$TO" || { echo "no stage $TO from $FROM on (${STAGES[*]})" >&2; exit 2; }
# A finished store's ground is already carved by the water stage: rerunning it from profiles..water carves the beds twice
# (#2656: London's levels ~2 m lower, the check's mesh against the DEM off by 1.2 m). Heights rewrites the ground first.
case $FROM in profiles|roads|buildings|gtfs|network|cover|water)
  if grep -q '(WaterBed)' "$OUT/cube_manifest.json" 2>/dev/null; then
    echo "[london] $OUT already has carved water beds: FROM=$FROM would carve them twice. Start from heights in an empty folder, or FROM=paving or later (#2656)" >&2
    exit 2
  fi ;;
esac

cd "$ROOT"   # the preprocessor reads its shared data (the geoid, the rules) from the repo
run heights   --cube --cube-out "$OUT" --geo-dem "$DTM" --cube-geo-box "$BOX" --jobs "$JOBS"
run profiles  --cube-profiles "$OUT" --rules-boundary "$BOUNDARY"
run roads     --cube-roads --cube-out "$OUT" --cube-osm "$PBF" --geo-dsm "$DSM" --cube-geo-box "$BOX" --cube-temp "$TEMP" --jobs "$JOBS"
run buildings --cube-buildings --cube-out "$OUT" --temp "$TEMP" --odb "$ODB" --osm-pbf "$PBF" --geo-dsm "$DSM" --geo-dtm "$DTM" \
  --cube-geo-box "$BOX" --jobs "$JOBS"
# LTC's buses (#2229) before the network: it reads transit_lines.json for the stops' totems and furniture (#3178); gtfs reads only the GTFS and the ground
run gtfs      --cube-gtfs --cube-out "$OUT" --gtfs "$GTFS" --agency "London Transit"
run network   --cube-network --cube-out "$OUT" --cube-temp "$TEMP"
run cover     --cube-cover --cube-out "$OUT" --cube-geo-box "$BOX" --osm-pbf "$PBF" --cube-temp "$TEMP" --land-cover "$OLC" \
  --ohn-water "$OHN_WATER" --ohn-courses "$OHN_COURSES" --geo-dtm "$DTM"
run water     --cube-water --cube-out "$OUT" --water-max-depth 2.0
run paving    --cube-cover-network --cube-out "$OUT"
run trees     --cube-trees --cube-out "$OUT" --cube-temp "$TEMP" --geo-dsm "$DSM" --geo-dtm "$DTM" --land-cover "$OLC"
run fields    --cube-fields --cube-out "$OUT" --cube-geo-box "$BOX" --osm-pbf "$PBF" --cube-temp "$TEMP" --crops "$ACI"
# P7a's living city (#2229, docs/notes/tools/geo-living.md): names, venues and shops; AADT counts (LTC's buses: before the network)
run living    --cube-living --cube-out "$OUT" --osm-pbf "$PBF" --cube-geo-box "$BOX" --temp "$TEMP"
run counts    --cube-counts --cube-out "$OUT" --cube-geo-box "$BOX" \
  --counts "$COUNTS_CITY1|VolumeCount|london|2023|StreetName" --counts "$COUNTS_CITY2|VolumeCount|london|2023|StreetName" \
  --counts "$COUNTS_MTO|AADT19|mto|2019|HIGHWAY"
# the airports' networks (#2580, docs/notes/world/airports.md): airport_site_CYXU.json
run airports  --airport-sites --cube-out "$OUT" --osm-pbf "$PBF" --cube-temp "$TEMP" --jobs "$JOBS"
run check     --cube --cube-check-only --cube-out "$OUT" --geo-dem "$DTM"
# #3178: a timetable with lines and no totems in the network is a city without bus stops (the network read no transit_lines.json)
if [ -s "$OUT/transit_lines.json" ] && grep -q '"stops"' "$OUT/transit_lines.json" && [ -f "$LOGS/network.log" ]; then
  totems=$(grep -a -o 'cube network: bus stops [0-9,]* totems' "$LOGS/network.log" | tail -1 | tr -dc 0-9)
  [ "${totems:-0}" -gt 0 ] || { echo "[london] FAILED: $OUT/transit_lines.json has lines but the network wrote ${totems:-no} bus-stop totems (#3178): rerun from gtfs in an empty folder" >&2; exit 1; }
  echo "[london] bus stops: $totems totems"
fi
echo "[london] built: $OUT ($(du -sh "$OUT" | cut -f1), $(ls "$OUT"/*.cubl | wc -l) bundles); logs in $LOGS"
