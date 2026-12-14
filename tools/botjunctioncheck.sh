#!/usr/bin/env bash
# Bot drivers obey the junctions (#2248, src/Bots/BotJunctionSolo): one offline game per case, a bot put in a car before a
# junction of that kind and sent through it; it drives under the traffic's own junction step (BotJunctions, Traffic.Guests).
#   red     Geneva's lights (Swiss tiles): it stands for the red short of its line, never crosses on red, goes on the green
#   yield   a Swiss give-way line in Geneva, the player standing in the junction: it stands for them, then goes
#   allway  an all-way stop on London's leaves (Ontario rules): it stops at its line and goes in its turn
#   GODOT=<exe> [CASES="red yield allway"] [LEAVES=<Swiss leaves>] [LONDON=<leaves>] tools/botjunctioncheck.sh
# The cases run one after another, each under the guard's lock (tools/lib/twoclient.sh takes it once for the script).
# one Godot on earth leaves peaked at 3.3 GB (Dec 13-14 runs): wait for that much free before it starts (#2305)
export GUARD_NEED_MB=${GUARD_NEED_MB:-3800}
. "$(dirname "$0")/lib/twoclient.sh" botjunction
CASES=${CASES:-red yield allway}
CHUNKS=${CHUNKS:-D:/UnitSportSwitzerland/terrain_chunks}
LEAVES=${LEAVES:-D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube}   # the D: region's earth leaves (Geneva)
GENEVA=${GENEVA:-2500956,1117569}   # Geneva, the densest leaf: lit junctions on every side, give-way lines on the side streets
LONDON=${LONDON:-E:/UnitSportSwitzerland/scratch/2248/london}   # leaves built after #2231 (JCTL junction control)
LONDON_AT=${LONDON_AT:-42.9905,-81.2350}   # Old East Village's grid of all-way stops
LONDON_CHUNKS=${LONDON_CHUNKS:-}           # an empty chunks folder with a cube_global junction beside it (docs: ontario notes)
fails=0 ran=0
common=(--view first --traffic 60 --date 2027-07-15 --time 14 --occasion none --weather clear --botlog)
one() {   # case, args...
  local name=$1; shift
  ran=$((ran + 1))
  tc_client 420 "$OUT/botjunction_$name.log" "$@" ${common[@]+"${common[@]}"} --botjunctioncheck "$name" ${CLIENT_ARGS:-}
  grep -ha "\[botjunction\]" "$OUT/botjunction_$name.log" | head -20
  tc_ok 1 "$OUT/botjunction_$name.log" || fails=$((fails + 1))
}
for c in $CASES; do
  case $c in
    red|yield)
      if [ ! -d "$LEAVES" ]; then echo "[botjunction] $c: no Swiss leaves at $LEAVES: skipped"; continue; fi
      one "$c" --frame earth --leaves "$LEAVES" --chunks "$CHUNKS" --at "$GENEVA" ;;
    allway)
      if [ ! -d "$LONDON" ] || [ -z "$LONDON_CHUNKS" ]; then echo "[botjunction] allway: no LONDON leaves or LONDON_CHUNKS: skipped"; continue; fi
      one allway --frame earth --leaves "$LONDON" --chunks "$LONDON_CHUNKS" --at "$LONDON_AT" ;;
  esac
done
if [ $fails -eq 0 ] && [ $ran -gt 0 ]; then echo "[botjunction] RESULT: ok ($ran cases)"; exit 0; fi
echo "[botjunction] RESULT: FAILED ($fails of $ran; see $OUT/botjunction_*.log)"; exit 1
