# Aerial ropeways

- **Aerial ropeways**: `tlm_oev_uebrige_bahn` -> `RoadClass.Cableway/Chairlift/SkiLift/RopeTow`,
  carried in the `.road` file but **not draped** — TLM digitises these along the *cable*, verified
  against our own heightfield: chairlifts run a median 11.9 m up, gondolas 14.6 m, and the
  Isérables tramway spans the Rhône valley 200 m clear of the ground. `RoadMeshBuilder` draws the
  cable as two ribbons crossed in a plus (a single flat one vanishes edge-on) and grows a tower
  from the terrain under every vertex — which is where the real pylons are, because that is where
  a cable changes direction. `Foerderband` and `Lift` are dropped: a conveyor and a building lift
  are not ropeways.
- **Every lift of Switzerland, embedded** (#3383): `TerrainPreprocessor --ropeways src/World/Ropeways/ropeways.json.gz
  --osm <switzerland.osm.pbf> --tlm <swisstlm3d.gpkg> [--survey ropeways.csv] [--ground-cache heights.tsv]` (`RopewayStage`).
  - The lines are swissTLM3D's `Luftseilbahn`, `Gondelbahn`, `Sesselbahn` and `Skilift`; their ends are the game's own, so
    `RopewayInfoIndex.Match` finds each again. **`Transportseil` (1,076) carries goods**: not in the file.
  - From OSM (both ends within 60 m, or several aerialways in a row): kind, minutes, seats, detachable, name, `capacity`,
    `bubble`, `heating`, `access`, mid-stations (`aerialway=station`) and pylons (`aerialway=pylon`), in metres along.
  - **Closed station** = a cabin lift whose end lies in a building that swissTLM3D does not call open
    (`Offenes Gebaeude`), at least 8 m long and 6-7 m wide. Everything else is open, chairs always.
  - **Ground** = the highest of nine heights of swisstopo's profile service under the platform. The cache file makes a second
    run ask for nothing.
  - **The cable ends too high**: 5-8 m above the ground (median), at the drive or the roof. The game lowers its ends to what the
    carriers need (`RopewayLine.StandOn`).
  - The survey CSV has one row a lift: look at it (and a few on map.geo.admin.ch) after a change of the rules.
