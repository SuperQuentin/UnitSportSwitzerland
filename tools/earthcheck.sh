#!/usr/bin/env bash
# The earth world on real leaves (#1510, G2 C1 PR 1, src/Terrain/Earth/EarthCheck): one headless client under
# --frame earth on a region's built cube leaves (B4's): collision against the height queries, a dropped ball, the
# ground streaming under a body at 30 m/s for 4.5 km, and heights across the origin's re-anchors. Needs the leaves:
#   GODOT=<exe> LEAVES=D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube [CHUNKS=] [AT=E,N] [TRAVEL=m] tools/earthcheck.sh [border]
# TRAVEL: a long drive across several of the frame's turning re-anchors (#1512, one every 3 km; default 4.5 km, one),
# back and forth along the same 4.5 km
# RULES=ontario: the leaf under the start must say that rules profile, and under the real sun the clock read there must
# be its zone (#2216; the run then takes --sun real, a summer date and 18:00 Swiss time, noon in Toronto)
# output in test_output/earthcheck.log
. "$(dirname "$0")/lib/guard.sh"
GODOT=${GODOT:-godot}
OUT=test_output
LEAVES=${LEAVES:-D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube}
CHUNKS=${CHUNKS:-D:/UnitSportSwitzerland/terrain_chunks}
AT=${AT:-2500956,1117569}   # Geneva, the densest leaf of the D: region
# `tools/earthcheck.sh border`: from the region's border north of Riddes, where a leaf's patch stood 27 m over its
# height query when the leaf was prepared again (#1626); the check fails on any ray on a leaf's ground off the query
[ "${1:-}" = border ] && { AT=2578113,1115406; BARE=1; }
# DOOR=<key,key>: doors to plan an interior behind besides the 20 nearest to the start (#3095)
# `tools/earthcheck.sh servette`: Servette, and the side door there whose plan had no entrance
[ "${1:-}" = servette ] && { AT=2499506,1118630; DOOR=${DOOR:-107983_108153_1_4}; }
TRAVEL=${TRAVEL:-4500}
# BARE=1 (--earthbare): a start with no town round it (mountains, the region's border): the leaves need roads, not buildings, trees, water and doors
# GROUND=1 (--earthground): leaves of heights alone (outside Switzerland before its roads, #2195): no roads expected either;
#   London, Ontario off its region's edge: LEAVES=<london leaves> CHUNKS=<an empty folder beside a cube_global> AT=43.02,-81.20 GROUND=1
if [ ! -d "$LEAVES" ]; then echo "[earthcheck] no LEAVES with built leaves: skipped"; echo "[earthcheck] RESULT: ok (skipped)"; exit 0; fi
mkdir -p "$OUT"
UD="$OUT/userdata_earthcheck"
( guard_test_userdata "$UD" ) >/dev/null 2>&1
if _guard_windows; then UDENV=(env APPDATA="$(cygpath -w "$(cd "$UD" && pwd)")"); else UDENV=(env XDG_DATA_HOME="$(cd "$UD" && pwd)"); fi
guard_run $((420 + TRAVEL / 30)) "$OUT/earthcheck.log" "${UDENV[@]}" "$GODOT" --headless --path . -- --frame earth --earthcheck \
  --leaves "$LEAVES" --chunks "$CHUNKS" --at "$AT" --earthtravel "$TRAVEL" ${DOOR:+--earthdoor "$DOOR"} ${BARE:+--earthbare} ${GROUND:+--earthground} \
  ${RULES:+--earthrules "$RULES" --sun real --date 2027-07-15 --time 18}
code=$?
grep -a "\[earthcheck\]" "$OUT/earthcheck.log" | tail -20
exit $code
