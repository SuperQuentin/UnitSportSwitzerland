#!/usr/bin/env bash
# Pictures of a lift station's pass gates, boards and control panel in the world (#3383, src/World/Ropeways/LiftRunProbe,
# role P): solo, in a test's window, into test_output/liftrun_shots. Without names the fun course's chairlift; with them
# lifts of the "Ski area" (Terrain/Fixture/FixtureLifts.Main), all in one run:
#   GODOT=<exe> tools/liftrunshots.sh ["Gondola;Cable car"]
# Films each queue moving up too, from 6 and 12 m (test_output/clips/*_queue_*m.mp4); FILM= leaves that out.
# HEADLESS=1: no window and no pictures, only who is there and whether they are drawn (a small job).
cd "$(dirname "$0")/.."
LOG=test_output/liftrunshots.log
FILM="${FILM-1}"
mkdir -p test_output
WORLD=(--chunks fixture:fun)
[ -z "${1:-}" ] || WORLD=(--chunks fixture:lifts --liftnames "$1")
VIEW=(--resolution 1600x900); [ -z "${HEADLESS:-}" ] || VIEW=(--headless)
bash tools/probe.sh "${VIEW[@]}" -- --world fixture "${WORLD[@]}" --systems lifts,physics,ui,sky,snow --liftpeople --render-scale 1 --detail "${DETAIL:-high}" \
  --traffic 0 --date 2027-07-15 --time 11 --liftrun P ${FILM:+--liftfilm --clip-realtime} > "$LOG" 2>&1
grep "\[liftrun" "$LOG"
grep -q "RESULT: ok" "$LOG"
