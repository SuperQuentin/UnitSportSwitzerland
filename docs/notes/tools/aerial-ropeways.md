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
    (`Offenes Gebaeude`), at least 8 m long and 6-7 m wide; for a chairlift, at least 14 m
    both ways (the cover over a drive alone is up to 10 m wide and is mapped as a building too), at most 50 m long and as long
    along the line as wide. Everything else is open. Looked at from the air (SWISSIMAGE): Bergläger - Höchsthorn, Geils-Lavey,
    Gaffia - Pizolhütte, Curtinella, Flesch, Plattenhorn, Chalberhöni and Salaniva are halls; Calmut-Flyer, Cuolm Val-Flyer and Les Masses
    are drives in the open beside a wide building, which the last two conditions leave open. Trabanta, Läger, Fallboden and
    Mandras (11-14 m) are roofed too and stay open: when in doubt, open.
  - **Ground** = the highest of nine heights of swisstopo's profile service under the platform. The cache file makes a second
    run ask for nothing.
  - **The cable ends too high**: it is drawn to the drive or the roof. Measured over every line, from the line's end to the
    highest ground under the building's footprint there (median): chairlifts 5 m, gondolas 6.6-7.7 m, cable cars 5.3-5.9 m, 15 m for
    the highest twentieth. The game lowers the ends' altitude, never their place, to what the carriers need (`RopewayLine.StandOn`).
  - **Clearance**: the ground is asked every 10 m under the first and last 200 m. A carrier leaves at the floor's height and needs
    0.5 m under it from 15 m past the level part. Where the lowered cable leaves less, `Mast0`/`Mast1` hold it up 28 m from the
    end, no higher than the map's own cable **there** (its bends near the end hold it over an edge: a straight line to the next
    support put 60 ends into the ground); what is still missing raises the platform, up to 1 m. The survey has the mast's
    height and the least clearance of every end.
  - **Boarded between the tracks** (`Island`): a cable car whose outer platforms would stand on a railway (2.2 m from its middle) or in
    another lift's way has one platform between its cabins, at both ends; of two in each other's way the shorter first. `Room0`/`Room1` say how
    far behind an end a railway or another lift's cabins leave people, so its queue is shorter. Betten Talstation - Betten Dorf is why.
    Where another lift's cabins or a railway take the middle too (two cable cars end to end in one station, Verdasio - Rasa), `Only` names the one
    track whose outer side is free at both ends: people come to it from the side, the other cabin runs shut.
  - The survey CSV has one row a lift: look at it (and a few on map.geo.admin.ch) after a change of the rules.
