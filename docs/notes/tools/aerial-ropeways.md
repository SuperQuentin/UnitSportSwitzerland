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
  - **Two lifts that end in one place** (a second section going on from the first, or two side by side): the map often ends both within 1-3 m of
    each other, and cabins and halls would run into each other. `Fit` ends both a little earlier (`Back0/1`, 0.5 m steps, at most 12 m a pass,
    the least that sets the halls apart); where nothing does, the smaller lift goes open. Checked: 13 pairs, no overlap left, one open (Globi).
    Because of that a known large cable car or gondola may take 13 % of its hall out of a neighbour (`BesideLift`) even beside another lift.
  - **Travel landings** (`LiftLanding`): the travel network's cable car points are the map's own line ends, so 5 m east of them was in a hall at 403 and
    in or against its wall at 37; now in front of the way in, of every lift with cabins (`ATravellerLandsInFrontOfTheWayIn`). `Next` and `Gap` are
    written for all of those, not only the ones with a hall. The stage picks one of
    `LiftLanding.Places` (`Land0/1`, `Landings`): free of buildings, halls, roads and decks, about 2 m beyond the foot of a ramp or steps. All 876 are free.
    The travel sign (`LiftLanding.Signs`, `Sign0/1`) stands beside each landing, facing it, free of the same things and 1.5 m from the next sign: all 876 too.
  - **Large cable cars that stay open** are mostly so on the map: their station there is an `Offenes Gebaeude` or a `Flugdach` (Klosters Gotschnaboden,
    Col du Pillon, Betten, Champéry, Mörel, Blatten). A few in closed buildings do not fit (Stockhorn's middle station, Gemmi, Hoher Kasten's bottom).
  - **The map's line is the middle of the lift** (`world/ski-lifts`): `End` and `P` are the map's, `Foot` is the way-up cable's end, where a
    station's frame has its origin (`Seen`, `Probe`, `Laid`), `Beside` how far apart the two are, `Side` as `RopewayLine.Side`.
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
  - **Neighbours** (`Around`): walled buildings push things aside, open roofs do not. Compared with the leaves of 58 ends round Aletsch, 86 % of
    the map's walled buildings' ground is solid in the game and 25 % of `Offenes Gebaeude`'s. Not the one the game takes down for the station
    (`LiftLeaves`: it holds the cable's end, and is 34 m long at most or an open roof). A cable car with walls on its outer platform is boarded between
    its tracks or on one of them, a gondola's station on one side alone (`Side0`/`Side1`).
  - **A cable car's station beside its end** (`Halls`, needs `--gwr <data.sqlite>`): a walled building where a platform would be, or in the cabins'
    way, is the station and closes the end (51 ends: Ebenalp, Schilthorn, Diavolezza, Corvatsch). Not one the federal register or the map has as a
    home, inn, garage, farm or church, nor one under 50 m² that the register does not call a lift's (Urdenbahn's sheds), nor one the game takes
    down for an open end, also another lift's (Betten Talstation). Those stay neighbours.
  - **Carriers through a wall** (also `Halls`): a gondola's or chairlift's end whose carriers would turn through a building of 50 m² or more is closed
    (81 ends). A shed under 50 m² goes (`Down0`/`Down1`, a point in each; 39). A drag lift is never in a hall: it turns up to 15 m before the wall
    (`Back0`/`Back1`: `RopewayLine.Apply` cuts the line, the ends in the file and the line's `Key` stay the map's), and so do the chairlifts in
    `SeenOpen`, seen from the air to turn in the open. Homes, inns, garages, farms and churches stay as they are: ten ends still cross a wall, the run names them.
  - **Control cabins** (`Booth0`/`Booth1`, the end of `Queues`): the plan offers two to four places (`LiftStationPlan.BoothPlaces`), and the first
    free of walls, other lifts' carriers, platforms, queues and cabins, and of its own queue, is taken. Twin T-bars 5 m apart (Alpmatten) had one
    lift's cabin on the other's loading place. Queues keep off the neighbours' platforms and queues too.
  - **Queues** (`Queues`): the stage asks `LiftStationPlan` itself (compiled into the tool) for each of three places (`Turn0`/`Turn1`) and up
    to three lengths (`Long0`/`Long1`), over a 4 m grid of heights: the first with no wall, no other lift's carriers and no deck over 1.5 m; else
    the best of them. The same for a chairlift's exit. The survey has the deck's and the platform's height of every end.
  - **Which closed ends get a hall** (`Fit`): the end's own building is the one most in the carriers' way. The least hall (`LiftHall.Needs`) may stick
    out of it by 3 m, 6 m where the building is too large to go, 12 m for a gondola or a cable car of more than 15 people, with nothing
    else there (2 %; for those known ones 30 % in a neighbour and 5 % on a road, unless another lift ends within 25 m). Tried in turn: the
    layouts, the platform between the tracks, a small cabin where the size is not known. No room: the end goes open and its building goes (`Down`);
    is that too large to go, the hall is cut out of it all the same (`Forced`). It then grows into its building, up to 30 m, clear of the next lift's.
  - **A hall's doors** (`Doors0/1`: wall 0 right, 1 behind, 2 left, 3 the carriers'; metres along it; metres of passage): free outside, and `LiftHall.Leads` inside; none free: the shortest
    straight passage, up to 30 m. The log names the halls in a neighbour, on a road or in the next lift's hall.
  - **Doors and the ground** (`Entrances`, after the heights): the ground 1 to 6 m before the first door may be 0.3 m over the floor at most, else the door goes to
    the nearest place along the walls where it is not (a road's surface counts as ground; the wall the carriers leave by, beside their opening, comes last); a second door in the slope goes. The log names those that still need a way in cut.
  - The map draws a large building in parts, wall to wall, but the game has it as one solid: whether it goes whole is asked of all parts together.
  - **A hall under a roof**: where a walled building goes all round the end (4 m or more, and round the carriers' whole room), the station is closed
    although the map has an open roof over it as well: Fiesch (the public transport hub), Mörel's and Anzère's top.
  - The survey CSV has one row a lift: look at it (and a few on map.geo.admin.ch) after a change of the rules.
