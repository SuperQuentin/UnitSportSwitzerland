#!/usr/bin/env bash
# The main doors of a town on the Earth's leaves over the network (#3267, docs/notes/terrain/main-doors.md): a dedicated server
# on built leaves and one client that has none and streams them. Both log, for each leaf they make, a print of where its main
# doors stand ("[maindoors] <leaf>: N main doors, K buildings with a register entrance, P"); every leaf both made must agree. Then
# the client's player walks up to the nearest door, opens it, goes in and comes out again (--interiorcheck): the server holds
# the door and says who is inside.
#   GODOT=<exe> [LEAVES=<dir>] [AT=E,N] [PORT=] tools/maindoornetcheck.sh      logs: test_output/maindoornet_*.log
. "$(dirname "$0")/lib/twoclient.sh" maindoornet
LEAVES=${LEAVES:-D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube}
AT=${AT:-2499700,1115600}   # Carouge
PORT=${PORT:-7963}
if [ ! -d "$LEAVES" ]; then echo "[maindoornetcheck] no LEAVES with built leaves: skipped"; echo "[maindoornetcheck] RESULT: ok (skipped)"; exit 0; fi
EMPTY="$OUT/maindoornet_no_leaves"; CACHE="$OUT/maindoornet_cache"
rm -rf "$EMPTY" "$CACHE"; mkdir -p "$EMPTY" "$CACHE"
S="$OUT/maindoornet_server.log"; C="$OUT/maindoornet_client.log"
tc_server 900 300 "$S" --server --port $PORT --no-query --frame earth --leaves "$LEAVES" --at "$AT" --spawn "$AT" --occasion none --traffic 0 || exit 1
tc_client 700 "$C" --connect 127.0.0.1:$PORT --name Tenant --frame earth --leaves "$EMPTY" --cache "$CACHE" --generated off \
  --at "$AT" --origin "$AT" --style cartoon --date 2027-07-15 --time 11 --occasion none --weather clear --rings 2 --walkers 0 --traffic 0 \
  --interiorcheck --no-plancheck --doorwait 180
tc_stop
prints() { grep -ahoE '\[maindoors\] [^:]+: [0-9]+ main doors, [0-9]+ buildings with a register entrance, [0-9a-f]+' "$1" | sort -u; }
prints "$S" > "$OUT/maindoornet_s.txt"; prints "$C" > "$OUT/maindoornet_c.txt"
n=0 bad=0 known=0 fail=
for leaf in $(comm -12 <(awk '{print $2}' "$OUT/maindoornet_s.txt" | sort -u) <(awk '{print $2}' "$OUT/maindoornet_c.txt" | sort -u)); do
  n=$((n + 1)); s=$(grep -F "] $leaf " "$OUT/maindoornet_s.txt"); c=$(grep -F "] $leaf " "$OUT/maindoornet_c.txt")
  known=$((known + $(echo "$c" | head -1 | sed -E 's/.*doors, ([0-9]+) buildings.*/\1/')))
  [ "$s" = "$c" ] || { bad=$((bad + 1)); echo "[maindoornetcheck] differs: server '$s', client '$c'"; }
done
echo "[maindoornetcheck] $n leaves on both peers, $known buildings with a register entrance on them, $bad leaves differ; walked in by door $(grep -aoE '\[interior\] door of [^ ]+' "$C" | head -1 | awk '{print $4}')"
grep -a '\[interior\] FAIL' "$C" && fail="a step of the walk failed"
[ "$known" -gt 0 ] || fail="${fail:+$fail; }no leaf with register entrances on both peers"
[ "$bad" = 0 ] || fail="${fail:+$fail; }$bad leaves differ"
grep -qa '\[interior\] ok .*space is the building walked into' "$C" || fail="${fail:+$fail; }the server never had the player inside"
if [ -z "$fail" ]; then echo "[maindoornetcheck] RESULT: ok"; exit 0; fi
echo "[maindoornetcheck] RESULT: FAILED ($fail; see $OUT/maindoornet_*.log)"; exit 1
