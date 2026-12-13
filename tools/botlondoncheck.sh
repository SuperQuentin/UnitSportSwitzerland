#!/usr/bin/env bash
# Server-run bots in London, Ontario (#2239, Ontario P7b): the two bot checks on London's leaves, each a server and two clients.
#   1. tools/botcheck.sh EARTH=1 at King and Wellington: bots walk on the leaves' collision, shoot back, and one drives a
#      car 300 m up Wellington St on the leaves' roads (BotDriving.LeafRoads).
#   2. tools/botindoorcheck.sh EARTH=1 on Dundas St: a bot goes into a shop or venue (P7a's region files, the doors on
#      the leaves' stand-in tiles) and back out.
#   GODOT=<exe> [LONDON=<region folder>] [CHUNKS=<folder>] tools/botlondoncheck.sh
# LONDON: a built London region (tools/build-london.sh plus the living, counts and GTFS stages, docs/notes/tools/geo-living.md);
# CHUNKS: a chunk folder with a cube_global beside or inside it (the globe), no Swiss tiles needed. Skipped without them.
cd "$(dirname "$0")/.."
LONDON=${LONDON:-E:/UnitSportSwitzerland/ontario/london}
CHUNKS=${CHUNKS:-E:/UnitSportSwitzerland/ontario/terrain_chunks}
if [ ! -f "$LONDON/cube_manifest.json" ] || [ ! -d "$CHUNKS" ]; then
  echo "[botlondoncheck] no London region at $LONDON (or no $CHUNKS): skipped"; echo "[botlondoncheck] RESULT: ok (skipped)"; exit 0
fi
ok=0
EARTH=1 LEAVES="$LONDON" CHUNKS="$CHUNKS" AT=${DRIVE_AT:-42.98437,-81.24483} bash tools/botcheck.sh || ok=1
EARTH=1 LEAVES="$LONDON" CHUNKS="$CHUNKS" AT=${SHOP_AT:-42.98345,-81.25062} bash tools/botindoorcheck.sh || ok=1
if [ $ok = 0 ]; then echo "[botlondoncheck] RESULT: ok"; exit 0; fi
echo "[botlondoncheck] RESULT: FAILED (see the bots_* and botindoor_* logs in test_output)"; exit 1
