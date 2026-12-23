#!/usr/bin/env bash
# The server sends its airports' networks to a client that has none (#2580, src/World/AirportSites, AssetKind.AirportSites): a
# dedicated server whose leaf folder holds one airport's file, a client with empty folders and an empty cache, then the
# same client again from the cache it filled. No terrain data needed. With LEAVES=<a built region with an airport> CODE=<its ICAO
# code> the server runs --frame earth on it instead.
#   GODOT=<exe> [LEAVES=<dir> CODE=CYXU] [PORT=] tools/airportsitesnetcheck.sh      logs: test_output/airportsites_*.log
. "$(dirname "$0")/lib/twoclient.sh" airportsites
PORT=${PORT:-7874}
EMPTY="$OUT/airportsites_none"; CACHE="$OUT/airportsites_cache"
rm -rf "$EMPTY" "$CACHE"; mkdir -p "$EMPTY" "$CACHE"
if [ -n "${LEAVES:-}" ]; then WORLD=(--frame earth); CODE=${CODE:-CYXU}
else
  WORLD=(--generated-world); CODE=TSTA; LEAVES="$OUT/airportsites_server"
  rm -rf "$LEAVES"; mkdir -p "$LEAVES"
  cat > "$LEAVES/airport_site_TSTA.json" <<'J'
{"version":1,"code":"TSTA","name":"Test field","origin":{"lat":46.9,"lon":7.5,"h":550},
 "taxi":{"nodes":[{"at":[0,0],"kind":"Stand","provenance":"Mapped","stand":"1"},{"at":[0,90],"kind":"Point","provenance":"Mapped"}],
  "edges":[{"a":0,"b":1,"via":[],"kind":"LeadIn","code":"C","width":15,"provenance":"Mapped"}]},
 "stands":[{"id":"1","ref":"1","at":[0,0],"heading":180,"size":"C","kind":"Remote","use":"Passenger","node":0,"provenance":"Mapped"}]}
J
fi
tc_server 700 180 "$OUT/airportsites_server.log" --server --port $PORT --no-query "${NOTERRAIN[@]}" "${WORLD[@]}" --leaves "$LEAVES" --traffic 0 || exit 1
for n in A B; do
  tc_client 300 "$OUT/airportsites_$n.log" --connect 127.0.0.1:$PORT --name "Sites$n" "${NOTERRAIN[@]}" "${WORLD[@]}" --leaves "$EMPTY" --cache "$CACHE" --traffic 0 --airportsitescheck $CODE
done
tc_stop
grep -h "\[airports\]" "$OUT/airportsites_server.log"
for n in A B; do grep -hE "\[airportsitescheck\]|\[stream\] airport networks" "$OUT/airportsites_$n.log" | sed "s/^/$n: /"; done
fail=
tc_ok 2 "$OUT"/airportsites_{A,B}.log || fail="a check failed"
grep -q "airport networks received" "$OUT/airportsites_A.log" || fail="${fail:+$fail; }A was sent nothing"
grep -q "airport networks: the copy from the last visit is still the server's" "$OUT/airportsites_B.log" || fail="${fail:+$fail; }B was sent them again"
if [ -z "$fail" ]; then echo "[airportsitesnetcheck] RESULT: ok"; exit 0; fi
echo "[airportsitesnetcheck] RESULT: FAILED ($fail; see $OUT/airportsites_*.log)"; exit 1
