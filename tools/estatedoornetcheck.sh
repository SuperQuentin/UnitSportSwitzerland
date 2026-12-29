#!/usr/bin/env bash
# A block of flats entered by one of its other stairwells over the network (#3145, docs/notes/terrain/estate-entrances.md):
# a dedicated server on the built tiles and one client that has no tiles and streams them. Both log, per tile they load,
# a print of where the estate blocks' register entrances are ("[estates] E_N: B blocks, P"); every tile both loaded must
# agree. Then the client's player walks up to the entrance at AT, opens its door, goes in, and comes out again
# (--interiorcheck): the server holds the door and says who is inside, so a door the two place differently fails here.
#   GODOT=<exe> [CHUNKS=<dir>] [AT=E,N] [TILE=E_N] [PORT=] tools/estatedoornetcheck.sh      logs: test_output/estatedoornet_*.log
. "$(dirname "$0")/lib/twoclient.sh" estatedoornet
CHUNKS=${CHUNKS:-D:/UnitSportSwitzerland/terrain_chunks}
AT=${AT:-2495430.8,1121399.0}   # Meyrin, a slab with six entrances: its fourth stairwell
TILE=${TILE:-2495_1121}
PORT=${PORT:-7918}
if ! ls "$CHUNKS"/addr_*.adr > /dev/null 2>&1; then
  echo "[estatedoornetcheck] no address files in $CHUNKS (TerrainPreprocessor --addresses): skipped"; echo "[estatedoornetcheck] RESULT: ok (skipped)"; exit 0
fi
EMPTY="$OUT/estatedoornet_no_tiles"; CACHE="$OUT/estatedoornet_cache"
rm -rf "$EMPTY" "$CACHE"; mkdir -p "$EMPTY" "$CACHE"
S="$OUT/estatedoornet_server.log"; C="$OUT/estatedoornet_client.log"
tc_server 700 180 "$S" --server --port $PORT --no-query --frame flat --chunks "$CHUNKS" --at "$AT" --occasion none || exit 1
tc_client 600 "$C" --connect 127.0.0.1:$PORT --name Tenant --frame flat --globe off --chunks "$EMPTY" --cache "$CACHE" \
  --at "$AT" --origin "$AT" --style cartoon --date 2027-07-15 --time 11 --occasion none --weather clear --rings 2 --walkers 0 --traffic 0 \
  --interiorcheck --no-plancheck --doorwait 120
tc_stop
fail=
prints() { grep -hoE '\[estates\] [0-9]+_[0-9]+: [0-9]+ blocks, [0-9a-f]+' "$1" | sort -u; }
prints "$S" > "$OUT/estatedoornet_s.txt"; prints "$C" > "$OUT/estatedoornet_c.txt"
both=$(comm -12 <(awk '{print $2}' "$OUT/estatedoornet_s.txt" | sort -u) <(awk '{print $2}' "$OUT/estatedoornet_c.txt" | sort -u))
n=0; bad=0
for t in $both; do
  n=$((n + 1)); s=$(grep -F "] $t " "$OUT/estatedoornet_s.txt"); c=$(grep -F "] $t " "$OUT/estatedoornet_c.txt")
  [ "$s" = "$c" ] || { bad=$((bad + 1)); echo "[estatedoornetcheck] differs: server '$s', client '$c'"; }
done
door=$(grep -aoE '\[interior\] door of [^ ]+' "$C" | head -1 | awk '{print $4}')
echo "[estatedoornetcheck] $n tiles on both peers, $bad differ; walked in by door ${door:-none}"
grep -a '\[interior\] FAIL' "$C"
[ "$bad" = 0 ] || fail="${fail:+$fail; }$bad tiles differ"
echo "$both" | grep -qF "$TILE:" || fail="${fail:+$fail; }$TILE has no estate block on both peers"
grep -qa '\[interior\] ok .*space is the building walked into' "$C" || fail="${fail:+$fail; }the server never had the player inside"
grep -qa '\[interior\] FAIL' "$C" && fail="${fail:+$fail; }a step of the walk failed"
# slot 0 (a key with no slot) is the door every building has: it proves nothing about the entrances
case "$door" in *_*_*_*) ;; *) fail="${fail:+$fail; }the door was not one of the block's other stairwells";; esac
if [ -z "$fail" ]; then echo "[estatedoornetcheck] RESULT: ok"; exit 0; fi
echo "[estatedoornetcheck] RESULT: FAIL ($fail)"; exit 1
