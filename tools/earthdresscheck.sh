#!/usr/bin/env bash
# The dressing services on an earth server over real leaves (#1704, src/Terrain/Earth/DressCheck): B4's region on D:,
# a server and one client under --frame earth at each stop, both counting what the services placed round it (parked
# fleets, airport stands, herds, birds, the Nyon steamer) and checking it stands on the leaves' ground. Skipped
# without the leaves. One stop at a time (a server and a client, ~3 GB): about 3-4 min a stop.
#   GODOT=<exe> [LEAVES=] [CHUNKS=] [STOPS="geneva nyon airport riddes yard village vineyard"; epesses, rhone on request] [DRESSARGS=--dressverbose] tools/earthdresscheck.sh
#   DRESSTIME=900: seconds a stop may take (400), for a machine under load: the check counts frames, which are slow there
#   output in test_output/dress_<stop>_{server,client}.log
. "$(dirname "$0")/lib/twoclient.sh" dress
LEAVES=${LEAVES:-D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube}
CHUNKS=${CHUNKS:-D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks}
PORT=${PORT:-7917}
STOPS=${STOPS:-geneva nyon airport riddes yard village vineyard}
if [ ! -d "$LEAVES" ] || [ ! -d "$CHUNKS" ]; then echo "[earthdresscheck] no LEAVES/CHUNKS on D:: skipped"; echo "[earthdresscheck] RESULT: ok (skipped)"; exit 0; fi
fail=

stop() { # name at expect
  local name=$1 at=$2 expect=$3
  local world=(--frame earth --leaves "$LEAVES" --chunks "$CHUNKS" --traffic 0 --dresscheck "$at" --dressexpect "$expect" ${DRESSARGS:-})
  tc_server "${DRESSTIME:-400}" 180 "$OUT/dress_${name}_server.log" --server --port $PORT --no-query "${world[@]}" \
    || { fail="${fail:+$fail; }$name: the server did not start"; return; }
  tc_client "${DRESSTIME:-400}" "$OUT/dress_${name}_client.log" --connect 127.0.0.1:$PORT --name Dress --at "$at" "${world[@]}" &
  local client=$! i
  # both print their RESULT once their counts are in (the server's round the client's body): the client stays until both have
  for i in $(seq 1 $(( ${DRESSTIME:-400} * 5 ))); do
    [ "$(grep -h "\[dresscheck .*RESULT" "$OUT/dress_${name}_server.log" "$OUT/dress_${name}_client.log" 2>/dev/null | wc -l)" -ge 2 ] && break
    kill -0 "$client" 2>/dev/null || break
    guard_nap 0.2
  done
  tc_stop "$client"
  tc_stop
  grep -h "\[dresscheck" "$OUT/dress_${name}_server.log" "$OUT/dress_${name}_client.log" | sed "s/^/$name: /"
  local ok
  ok=$(grep -h "\[dresscheck .*RESULT: ok" "$OUT/dress_${name}_server.log" "$OUT/dress_${name}_client.log" | wc -l)
  # the dressing (#2676): the same plan on both sides
  if [ "$(grep -ho "dressing: .* plan [0-9a-f]*" "$OUT/dress_${name}_server.log" "$OUT/dress_${name}_client.log" | sed 's/.* plan //' | sort -u | wc -l)" -gt 1 ]; then
    fail="${fail:+$fail; }$name: the server and the client planned different dressings"
  fi
  [ "$ok" -ge 2 ] || fail="${fail:+$fail; }$name"
}

for s in $STOPS; do
  case $s in
    geneva)  stop geneva  2500956,1117569 fleet,birds ;;
    nyon)    stop nyon    2508092,1137444 steamer ;;
    airport) stop airport 2497653,1121360 stands@server,fleet ;;
    riddes)  stop riddes  2581500,1113300 herds ;;
    # #1769: a works' apron pallets by the road at Les Acacias, and the yard forklift by the Rhône west of Pont des Bergues
    yard)    stop yard    2501046,1117167 pallets@client,fleet ;;
    # #2676: the leaves' own dressing, solid on both sides: Cheserex's core, the Lavaux terraces on the Corniche
    village)  stop village  2502840,1140197 village ;;
    vineyard) stop vineyard 2546522,1149226 vineyards ;;
    # Epesses for its parked cars alone: one floats ~2 m, dressed or not (DRESSARGS="--novillage --novineyards --no-groundbyclass")
    epesses)  stop epesses 2546992,1149095 fleet ;;
    rhone)   stop rhone   2500306,1118000 fleet ;;
  esac
done
if [ -z "$fail" ]; then echo "[earthdresscheck] RESULT: ok"; exit 0; fi
echo "[earthdresscheck] RESULT: FAILED ($fail; see $OUT/dress_*.log)"; exit 1
