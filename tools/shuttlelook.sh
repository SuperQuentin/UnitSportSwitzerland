#!/usr/bin/env bash
# The cabin between two buildings of a real airport in one windowed game (#3337, src/Airports/Building/ShuttleProbe): there and back on
# foot, with pictures of the station, the ride and the hall over there with its people (whose flights have their stands from --airtraffic). Output in test_output/shuttlelook.log.
#   GODOT=<exe> LEAVES=<dir> AT=<lat>,<lon> BETWEEN=<terminal>:<terminal> SHOTS=<dir> [TIME=10] [CHUNKS=<dir>] tools/shuttlelook.sh
. "$(dirname "$0")/lib/twoclient.sh" shuttlelook
: "${LEAVES:?}" "${AT:?}" "${BETWEEN:?}" "${SHOTS:?}"
tc_godot "${LIMIT:-1200}" "$OUT/shuttlelook.log" --fixed-fps 60 --resolution 1600x900 --path . -- --frame earth --leaves "$LEAVES" --at "$AT" ${CHUNKS:+--chunks "$CHUNKS"} \
  --systems "${SYSTEMS:-terrain,airports,interiors,physics,sky,ui}" --traffic 0 --airtraffic 1 --date 2027-07-15 --time "${TIME:-10}" --occasion off --style cartoon --render-scale 1 \
  --shuttleride solo --shuttlebetween "$BETWEEN" --shuttleshots "$SHOTS"
grep -ah "\[shuttleride\|\[terminal" "$OUT/shuttlelook.log" | tail -40
tc_ok 1 "$OUT/shuttlelook.log" && { echo "[shuttlelook] RESULT: ok"; exit 0; }
echo "[shuttlelook] RESULT: FAILED (see $OUT/shuttlelook.log)"; exit 1
