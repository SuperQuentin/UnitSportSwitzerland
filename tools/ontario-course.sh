#!/usr/bin/env bash
# #2228 (Ontario P5b): the Ontario junction course and its driving-rule checks, end to end.
#   tools/ontario-course.sh [OUT]            (OUT: where the course, its JSON and the logs go; default test_output/ontario-course)
#   STAGES="build sim game" (default all); GAMES="allway-ontario rtor-ontario rtor-swiss ban-ontario arrows-j8 arrows-j9" (default all); SIM_MINUTES=10;
#   GAME_SECONDS=240; QUEUE_WAIT=3600 (s a game waits for the guard's slot and its RAM)
# build: RoadGen builds tools/RoadGen/Design/examples/ontario-junctions.json (rules "ontario": two all-way stops, a tagged and an
#        inferred two-way stop, a first-to-arrive four-way, two lit junctions with right on red, a one-way pair with left on red),
#        car endpoints at its dead ends (tools/traffic-web/dead-end-endpoints.ts), the region's JSON export;
# sim:   the web sim (tools/traffic-web/sim-check.ts) under Ontario's rules (stops, turn order, turns on red, no red run, no clash)
#        and under Switzerland's (no turn on red), with J8's protected and dark-arrow turns (#2265);
# game:  --allwaycheck and --rtorcheck at the course's middle under --rules ontario (the tiles carry the design's planning, not
#        its profile), --rtorcheck under Switzerland's, and --bancheck at J6 in its rush-hour ban (#2265), --arrowcheck at J8 (#2265), --arrowcheck-brt at J9 (#2292), each through the guard.
# RoadGen is built outside the project (a build under it broke the game's debug trails): into $TMPDIR.
set -u
cd "$(dirname "$0")/.."
source tools/lib/guard.sh
OUT=${1:-test_output/ontario-course}
STAGES=${STAGES:-build sim game}
mkdir -p "$OUT"
REGION=$OUT/region JSON=$OUT/json
fails=0
has() { case " $STAGES " in *" $1 "*) return 0;; esac; return 1; }

if has build; then
  BIN=${TMPDIR:-/tmp}/ontario-course-roadgen
  # (no shared compiler server: one left running held 5 GB on a machine whose runs die at the RAM floor)
  dotnet build tools/RoadGen/RoadGen.csproj -o "$BIN" -v q -nologo -p:UseSharedCompilation=false > "$OUT/roadgen-build.log" 2>&1 || { echo "[course] RoadGen build failed: $OUT/roadgen-build.log"; exit 1; }
  RG=$BIN/RoadGen; [ -f "$RG.exe" ] && RG=$RG.exe
  rm -rf "$REGION" "${REGION}_temp"
  "$RG" --design tools/RoadGen/Design/examples/ontario-junctions.json --out "$REGION" > "$OUT/design.log" 2>&1
  grep -a "control (#2231)" "$OUT/design.log" | sed 's/^ */[course] /'
  grep -aq "RESULT: ok" "$OUT/design.log" || { echo "[course] design build failed: $OUT/design.log"; exit 1; }
  node tools/traffic-web/dead-end-endpoints.ts tools/RoadGen/Design/examples/ontario-junctions.json "$REGION" --per-minute 2 || exit 1
  "$RG" --export-json "$JSON" --chunks "$REGION" > "$OUT/export.log" 2>&1 || { echo "[course] export failed: $OUT/export.log"; exit 1; }
fi

if has sim; then
  for rules in ontario switzerland; do
    # (#2265: from Monday 08:55, five minutes inside J6's rush-hour left ban, five after it lifts)
    node tools/traffic-web/sim-check.ts "$JSON" --rules $rules --minutes "${SIM_MINUTES:-10}" --clock "Mo 08:55" --bans 1 --arrows 1 > "$OUT/sim-$rules.log" 2>&1
    v=$(grep -a "RESULT" "$OUT/sim-$rules.log" | tail -1)
    echo "[course] sim ($rules): $(grep -aE "stop signs|turns on red|timed turn bans" "$OUT/sim-$rules.log" | tr '\n' ' ')"
    echo "[course] sim ($rules): $v"
    case "$v" in *"RESULT: ok"*) ;; *) fails=$((fails + 1));; esac
  done
fi

if has game; then
  GODOT=${GODOT:-godot}
  guard_test_userdata "$OUT/userdata"
  game() {   # name, args...
    local name=$1; shift
    case " ${GAMES:-$name} " in *" $name "*) ;; *) return 0;; esac
    guard_wait_ram 4 "${QUEUE_WAIT:-3600}" || return 1
    guard_lock "${QUEUE_WAIT:-3600}" $(( ${GAME_SECONDS:-240} + 300 )) || return 1
    guard_run $(( ${GAME_SECONDS:-240} + 240 )) "$OUT/$name.log" "$GODOT" --headless --path . -- --frame flat --chunks "$REGION" --at "${AT:-2941500,1321000}" \
      --traffic 80 --generated off --seconds "${GAME_SECONDS:-240}" --date 2027-07-15 "$@"
    local code=$?
    guard_unlock
    echo "[course] $name: $(grep -a "turn junctions\|timed turn bans\|turn arrows\|RESULT" "$OUT/$name.log" | tail -3 | tr '\n' ' ')"
    [ $code -eq 0 ] || fails=$((fails + 1))
  }
  game allway-ontario --allwaycheck --rules ontario
  # right on red over J6's lights (design 2500,1500; the course's middle is 1.1 km from them)
  AT=2942500,1321500 game rtor-ontario --rtorcheck --rules ontario
  AT=2942500,1321500 game rtor-swiss --rtorcheck --rules switzerland
  # J6's rush-hour left ban (Mo-Fr 07:00-09:00 local): Thursday 14:00 Swiss summer time is 08:00 in Toronto (#2265)
  AT=2942500,1321500 game ban-ontario --bancheck --rules ontario --time 14
  # J8's leading dual left (#2246): turns on the arrows' green, then on the dark arrows behind the ball's green (#2265)
  AT=2941000,1322500 game arrows-j8 --arrowcheck --rules ontario
  # J9's BRT road (#2292): its lefts protected only on heads of their own, its car lanes beside the centre bus lanes
  AT=2943000,1322500 game arrows-j9 --trafficcheck --arrowcheck-brt --rules ontario
fi

[ $fails -eq 0 ] && echo "[course] RESULT: ok" || echo "[course] RESULT: FAILED ($fails)"
exit $(( fails > 0 ))
