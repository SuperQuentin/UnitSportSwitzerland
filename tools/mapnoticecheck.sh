#!/usr/bin/env bash
# A player whose own map is not the server's is told so (#3187, src/World/MapNotice): a server without the client's airport, then a client
# without a map of its own. No terrain data needed. With LEAVES=<the client's leaf folder> AT=<lat,lon in it> also ground only the
# client has, and with SERVER_LEAVES=<another build of that place> ground of two builds.
#   GODOT=<exe> [LEAVES=<dir> AT=46.2352,6.1075 [SERVER_LEAVES=<dir>]] [PORT=] tools/mapnoticecheck.sh      logs: test_output/mapnotice_*.log
. "$(dirname "$0")/lib/twoclient.sh" mapnotice
PORT=${PORT:-7876}
NONE="$OUT/mapnotice_none"; OWN="$OUT/mapnotice_own"
rm -rf "$NONE" "$OWN"; mkdir -p "$NONE" "$OWN"
cp tests/UnitSportSwitzerland.Tests/fixtures/airports/airport_site_TSTA.json "$OWN/"
W=("${NOTERRAIN[@]}" --generated-world --frame earth --traffic 0 --occasion none --date 2027-07-15)
logs=()
server() { tc_server 900 180 "$OUT/mapnotice_server_$1.log" --server --port $PORT --no-query "${W[@]}" --leaves "$2" || exit 1; }
client() {   # name, what it must be told, its leaves, more
  local log="$OUT/mapnotice_$1.log"; logs+=("$log")
  tc_client 420 "$log" --connect 127.0.0.1:$PORT --name "Map$1" "${W[@]}" --leaves "$3" --cache "$OUT/mapnotice_cache_$1" --mapnoticecheck "$2" "${@:4}"
}
server none "$NONE"
client airport airport "$OWN"
client bare none "$NONE"
[ -n "${LEAVES:-}" ] && client only only "$LEAVES" --at "$AT"
tc_stop
if [ -n "${SERVER_LEAVES:-}" ]; then server other "$SERVER_LEAVES"; client other other "$LEAVES" --at "$AT"; tc_stop; fi
for l in "${logs[@]}"; do grep -hE "\[mapnotice(check)?\]" "$l" | sed "s|^|$(basename "$l" .log): |"; done
if tc_ok ${#logs[@]} "${logs[@]}"; then echo "[mapnoticecheck] RESULT: ok"; exit 0; fi
echo "[mapnoticecheck] RESULT: FAILED (see $OUT/mapnotice_*.log)"; exit 1
