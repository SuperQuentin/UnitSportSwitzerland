#!/usr/bin/env bash
# The server sends its airports' networks to a client that has none (#2580, src/World/AirportSites, AssetKind.AirportSites): a
# dedicated server whose leaf folder holds one airport's file, a client with empty folders and an empty cache, then the
# same client again from the cache it filled, then one with another file of that airport. Its terminal (#2579) must stand on each
# with the server's plan, as round the server's bot. No terrain data needed. With LEAVES=<a built region with an airport> CODE=<its ICAO
# code> the server runs --frame earth on it instead.
#   GODOT=<exe> [LEAVES=<dir> CODE=CYXU] [PORT=] tools/airportsitesnetcheck.sh      logs: test_output/airportsites_*.log
. "$(dirname "$0")/lib/twoclient.sh" airportsites
PORT=${PORT:-7874}
EMPTY="$OUT/airportsites_none"; CACHE="$OUT/airportsites_cache"; OWN="$OUT/airportsites_own"
rm -rf "$EMPTY" "$CACHE" "$OWN"; mkdir -p "$EMPTY" "$CACHE" "$OWN"
MADE=
if [ -n "${LEAVES:-}" ]; then WORLD=(--frame earth); CODE=${CODE:-CYXU}
else
  WORLD=(--generated-world); CODE=TSTA; LEAVES="$OUT/airportsites_server"
  rm -rf "$LEAVES"; mkdir -p "$LEAVES"
  MADE=1; site=tests/UnitSportSwitzerland.Tests/fixtures/airports/airport_site_TSTA.json
  cp $site "$LEAVES/"; sed 's/\[90,/[70,/g' $site > "$OWN/airport_site_TSTA.json"
fi
tc_server 700 180 "$OUT/airportsites_server.log" --server --port $PORT --no-query "${NOTERRAIN[@]}" "${WORLD[@]}" --leaves "$LEAVES" --traffic 0 ${MADE:+--bots 1} || exit 1
RUNS="A B${MADE:+ C}"
for n in $RUNS; do
  mine=$EMPTY; more=(${MADE:+--airportsitesstands})
  [ $n = A ] && more+=(${MADE:+--airportsitesnew})
  [ $n = C ] && { mine=$OWN; more+=(--airportsitesown); }
  tc_client 300 "$OUT/airportsites_$n.log" --connect 127.0.0.1:$PORT --name "Sites$n" "${NOTERRAIN[@]}" "${WORLD[@]}" --leaves "$mine" --cache "$CACHE" --traffic 0 --airportsitescheck $CODE ${more[@]+"${more[@]}"}
done
tc_stop
grep -h "\[airports\]\|\[terminals\]" "$OUT/airportsites_server.log"
for n in $RUNS; do grep -hE "\[airportsitescheck\]|\[stream\] airport networks|\[terminals\]" "$OUT/airportsites_$n.log" | sed "s/^/$n: /"; done
fail=
logs=(); for n in $RUNS; do logs+=("$OUT/airportsites_$n.log"); done
tc_ok ${#logs[@]} "${logs[@]}" || fail="a check failed"
grep -q "airport networks received" "$OUT/airportsites_A.log" || fail="${fail:+$fail; }A was sent nothing"
grep -q "airport networks: the copy from the last visit is still the server's" "$OUT/airportsites_B.log" || fail="${fail:+$fail; }B was sent them again"
if [ -n "$MADE" ]; then
  # A's first, the others' last: C may have stood its own until the server's came
  plan() { grep -aoh "$CODE-.* plan [0-9a-f]\{16\}" "$OUT/airportsites_$1.log" | sed 's/.* //' | $2 -1; }
  want=$(plan server head)
  [ -n "$want" ] || fail="${fail:+$fail; }no terminal stands on the server"
  [ "$(plan A head)" = "$want" ] && [ "$(plan B tail)" = "$want" ] && [ "$(plan C tail)" = "$want" ] || fail="${fail:+$fail; }a client's terminal is not the server's"
fi
if [ -z "$fail" ]; then echo "[airportsitesnetcheck] RESULT: ok"; exit 0; fi
echo "[airportsitesnetcheck] RESULT: FAILED ($fail; see $OUT/airportsites_*.log)"; exit 1
