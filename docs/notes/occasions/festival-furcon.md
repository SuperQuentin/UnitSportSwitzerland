# Furcon festival at Hasliberg Reuti: site facts and phase 0 findings (#2342)

Plan: `docs/plans/furcon-hasliberg.md`. Working name `FurconBrand.Name`, code ids `furcon`. The real hotel and hostel stay unnamed in
game, code, notes and commits ("the hotel", "the hostel"). Checked Dec 15 2026 against the nationwide tiles.

## Which tiles to use

- The repo and the main checkout hold **no** tiles (`terrain_chunks/` empty). The only local set that covers the site is the nationwide
  build on `X:/UnitSportSwitzerland/terrain_chunks` (SMB, read only, 300,672 files, LV95 tiles `chunk_/buildings_/roads_..._<E km>_<N km>`).
  Pass `--chunks X:/UnitSportSwitzerland/terrain_chunks` (scripts: `CHUNKS=`). No `terrain_location.json`, no env var is set.
- **Add `--frame flat`**: the game plays earth leaves by default, and these are LV95 tiles; without it a shot shows bare terrain
  (no buildings). Good probe: `tools/probe.sh --resolution 1280x720 -- --frame flat --nohud --chunks X:/UnitSportSwitzerland/terrain_chunks
  --origin 2658804,1176024 --at 2658804,1176024 --shot 20,1300,0,-89,0,25,test_output/furcon/site-top.png` (about 1.5 min, 360 MB; the first
  frames wait ~15 s for the ground). `--shot x,y,z` is relative to `--origin`, y is world altitude (the site is at 1060-1080 m).
- That chunk folder has **no** `transit_lines.json`, `ropeways.json`, `pois.bin` (only `manifest.json`, `horizon.bin`, `landings.json`,
  `places.json`): what depends on them (b, c) is not testable with it without a rebuild, see below.
- Site tiles: `2658_1176` (hotel, hostel, station), `2658_1175`, `2659_1176`, `2657_1175` (the cable car's lower part).

## Site (WGS84 / LV95, notation only; code holds lat/lon rows and `GlobalPos`)

| Place | lat / lon | LV95 E / N |
|---|---|---|
| Hotel, point inside the solid (margin 9 m) | 46.732826 / 8.207984 | 2658804.5 / 1176024.4 |
| Hostel, point inside the solid (margin 5.5 m) | 46.733439 / 8.207205 | 2658744.3 / 1176092.0 |
| Cable car station Reuti (top, OSM "Reuti (Meiringen)") | 46.73289 / 8.20918 | 2658897 / 1176032 |
| Village shop (OSM way, grocery) | 46.73207 / 8.21129 | about 2659057 / 1175941 (266 m ESE of the hotel; an earlier 2659126 / 1175877 was off) |
| Bus stop "Hasliberg Reuti, Dorf" (OSM stop_position, uic_ref 8508778) | 46.73229 / 8.20992 | 2658968 / 1175969 |

## Findings

**a. Hotel and hostel solids exist** in `buildings_2658_1176.bldg`, matched by EGID, and both plan points are strictly inside (tested with
the solid's own roof triangles, `Building.Covers` rule).
- Hotel: building #185, EGID 1397536, Commercial, 6 floors, 26.6 m high, box 69.5 x 58.2 m but footprint about 2,320 m2: an irregular
  multi-winged shape (diagonal wings, 57 % of its box). Hostel: #196, EGID 1397537, kind Other, 3 floors, 16.1 m, box 31.8 x 50.4 m,
  footprint 643 m2 (GWR 647): a 12 m wide bar running diagonally across its box (40 % fill).
- The two stand in the **same tile**. `Landmarks.Match` returns one hit per tile (the largest) and `IsStoreShaped` is the IKEA band
  (6,000-45,000 m2): phase 1 needs per-landmark shape rules and a list of hits (extension point below).
- Neighbours: the station shed #128 (49 x 55 m, EGID 502244102) 90 m east; no other big solid near.

**b. Ropeways.** Both lines are in the tiles' aerial segments (class Cableway) and chain by ends within 0.5 m:
- Meiringen-Reuti: bottom 2657594 / 1175515 (cable at 634 m), over 2658000 / 1175676, top 2658900 / 1176033 (1,075 m), about 1,405 m
  (three segments in tiles `2657_1175`, `2658_1175`, `2658_1176`). Top ends 3 m from the OSM station.
- Reuti-Bidmi: starts 2658889 / 1176064 (31 m north of the other line's top, so not chained to it), to Bidmi about 2659674 / 1177305
  (1,440 m). The Bidmi-Mägisalp piece starts at the same point, so `RopewayJoin` probably chains them into one longer line: check with
  `RopewayService.Load` when it matters.
- OSM (`switzerland-latest.osm.pbf`, read with ogr2ogr): "Luftseilbahn Meiringen-Reuti" is `aerialway=cable_car`, duration 7 min,
  occupancy 80, so it becomes a two-cabin `CableCar` (OSM way ends within 60 m of the TLM line's: 0-3 m). "Gondelbahn Reuti-Bidmi" is
  `gondola`, 5 min, occupancy 8. **But `ropeways.json` is not in the X: folder** (`--pistes` was not run for it): without it the
  lines keep their TLM kind (Gondola) and default speed, and the Meiringen line is not a `CableCar`. To get it: `TerrainPreprocessor --pistes`
  into a scratch copy (it writes `ropeways.json` beside the tiles); never write to X:.
- Boarding is at the bottom station only (R5, #2341). Players reach Reuti from Meiringen by riding up.

**c. Bus.** `transit_lines.json` holds only the lines of `docs/data/transit_lines.txt` (Geneva TPG buses and trams, Vaud and Léman
Express trains): **no line serves Reuti**, so no timetabled bus runs there. The stop exists in OSM (PAG operator). The real line is
PostAuto's Hasliberg-Linie (Linie 158 on PostAuto's page, 151 in older timetables; the Meiringen-Reuti hop itself is the cable car, 2480).
To get buses: one row `<PostAuto agency id>:158` in `docs/data/transit_lines.txt` and `TerrainPreprocessor --transit` with the GTFS
(277 MB, not on this machine) into a copy: a data build, not code. Decision: buses are optional for v1, the cable car is the way in.
`pois.bin` is not in the X: folder either; `PickVillageStops` picks, for the gazetteer town "Hasliberg" (2659250 / 1175750), the nearest
stop whose name holds "hasliberg": by distance that is "Hasliberg Reuti, Dorf" (357 m; Gondelbahn 470 m; Goldern 1 km+). Not verified.

**d. Village shop.** `shops.tsv.gz` has, near Reuti: a **grocery on an OSM way** at 46.7320736 / 8.2112873 (way 294689294, about 266 m
east of the hotel, at the village core): this is the Dorfladen front. Also a hairdresser at 46.7323994 / 8.2099747, a sports shop at
46.7333548 / 8.2083636 (rental, ski) and a ticket office at the station. Another grocery lies 1.1 km west (46.7311 / 8.1984).

**e. Halloween and a festival stack cleanly.** `OccasionManager.Active` holds every running occasion, sorted by priority (Halloween 10, a
festival 8). `Atmosphere` (sky) takes the highest priority that has the facet: Halloween's. A festival entry with `Atmosphere = false`
(every festival's default, as the Christmas market inside Christmas) never competes. Decorations: `OccasionDecor` runs
`Decorate` of **every** active occasion with the Decorations facet, so Halloween's props and the festival's flag ring both appear;
`OccasionAmbience` calls each active occasion's ambience; loot takes the first with Loot (Halloween). A second active occasion works
(precedent: Christmas market over Christmas, `fri#1` UFO over Halloween). Dates: `10-wed#4 .. +4` is 28 Oct - 1 Nov 2026 (4th Wednesday
= 22-28 Oct): Halloween (to 31 Oct) covers the first 4 days in 2026 and always at least the first 3. The Halloween editions are
the festival's own: it reads `OccasionManager.IsActive("halloween")` (and the date) to pick its programme rows.

**f. Required rooms for generated interiors.** The generator has no "programme" input today. Two existing paths, neither enough:
- `HouseLayout` (owner-drawn plans by EGID, `tools/TerrainFormat/HouseLayout.cs`) is applied only when `type == BuildingType.None` and
  its room list is residential (`RoomTypes`: no Lobby, Dining is there, no ballroom, bar, stage).
- The kind planners (`TryIkea`, `TryBowling`, `TryCinema`, `TryArcade`, `TryIndustrial`) sit in one `planned` chain in
  `InteriorGenerator.Generate(...)` (`src/Interiors/InteriorGenerator.cs`, the `bool planned = winged || (type == BuildingType.Ikea ? TryIkea(...) : ...)`
  expression).
Extension point: add `|| type is BuildingType.ConHotel or BuildingType.ConHostel && TryCon(layout, fp, b, type, fp.Door.Height, rng)` to that
chain, in a new `InteriorGenerator.Con.cs`, reading a recipe table (`ConProgramme`: per floor, room type, min area, share, adjacency;
`RoomType` values appended at the end: ballroom, dining hall, bar, dealers' hall, lounge, dorm; numbers are stored). Model it on
`InteriorGenerator.Bowling.cs`/`Dining.cs`. The footprint is irregular (see a), so plan on the front rectangle and let `FitOutline`
grow rooms (`TryOnCore` path, #1290) or wing by wing (`Wings`); the interior frame is `fp` (Width, Depth, Yaw, Door). `BuildingType`
gets two values appended after the last (`stored plans hold numbers`), `Landmarks.All` two rows, `Landmarks.Match` per-row shape
bands and several hits per tile. Use `InteriorValidator.Validate` as the gate like `HouseLayouts` does.

**g. Public layout numbers** (listings only, no plan copied):
- Hotel: about 20-21 rooms, 56 beds, restaurant seats up to 120 and divides into two rooms, a conference room and a play room.
- Hostel: 36 rooms, 135 beds (tourism listing), shared kitchen, terrace and garden, indoor play area; no dorm or common room sizes.
- Recipe sizing decided: hotel dining 120 seats (about 150 m2, two halves), ballroom about 250 m2 (the largest wing, ground), lobby and
  desk 60 m2, bar 50 m2, two lounges 40 m2 each, dealers' hall 120 m2, about 20 guest rooms on the upper floors; hostel 36 rooms of
  2-10 bunks, common room 60 m2, kitchen 25 m2. Where the footprint cannot hold a room, scale it down (the validator is the judge).

## Decisions and defaults

- Chunks dir: `X:/UnitSportSwitzerland/terrain_chunks` with `--frame flat`. Later phases' checks that need real tiles run only on this machine.
- Landmark points are the plan's two points above (inside, margins 9 and 5.5 m).
- Without `ropeways.json` the lines are plain gondolas: phase 1 notes it, a scratch `--pistes` run gives the cable car (not needed for the
  programme).
- No timetabled bus in v1; the stop is only a POI. The village shop is the grocery way above.

## Interfaces (phase 1)

All under `src/Occasions/Festivals/Furcon/` unless named; the first four files are pure and linked into the unit tests.

- `FurconBrand`: the only source of the player-visible name (`Name = "Pfotenalp"`, code id `furcon`) and the teal / rose / cream / deep
  teal colours. `FurconLogo` draws the edelweiss-paw logo once (`Texture`, `Material`, pure `Sample(u,v)`).
- `FestivalCatalog.Furcon.cs`: the def (`FurconId`, `FurconSchedule = 10-wed#4 .. +4`, five days, `Relocates: false`, `ClosingShow.None`,
  site = the hotel's point, radius 200 m) and five stamp games that phase 2+ replace or fill (`meal`, `lounge`, `walk`, `show`,
  `contest`; caps 30/20/60/40/80, token cap 400). The occasion entry (priority 8, no Atmosphere/Loot/Hunt/Hats) is in `OccasionConfig`.
  Dates: 2026 runs 28 Oct to 1 Nov, 2027 27 to 31 Oct, both inside Halloween's window, so Halloween keeps the sky.
- `FurconProgramme`: the table (`ProgrammeItem(Day, From, To, Activity, Place, Title, Edition)`; hours past 24 run into the next day),
  `FurconActivity` and `FurconPlace` ids, `Day`, `Now` (latest begun first, yesterday's late items included), `Next` (crosses into
  tomorrow), `ByKey`, `Problems`. Halloween rows (`Edition = "halloween"`) replace the plain row of the same day and activity.
- `FurconPlaces`: lat/lon rows (hotel, hostel, station, shop), offsets from the site worked out once with `GlobalPos`, `Defaults(site)`,
  `SquareOf`/`StationOf`/`HostelOf`, `ArchOf`, `FlagsOf` (8 flags on a 10 m ring round the square, the way through left open). Terrace,
  pool and campfire are provisional.
- `FurconService` (child `Furcon` of `FestivalService`, on the server, offline and on a full client): ticks the programme every second
  from the sky hour (`Hour` overridable), `State` (`FurconState`: day, Halloween, now, next), `Changed`, `Tick()`, static `Compute`;
  sends `TellProgramme(day, halloween, now[], next)` to adventure peers on change and on load (protocol 105). Lean and swarm clients
  have no adventure peer slot and never get it. Place registry: `PlaceOf(place)` (registered spot, else the default),
  `RegisterPlace(place, GlobalPos, interior)`, `UnregisterPlace`: phase 2's interiors and phase 3's terrace register here.
- `FurconHud`: one now / next line (top left, 24,132) inside the site radius; text rebuilt only when the state changes.
- `FurconJournal`: on the Festival tab's furcon card, "Travel to Pfotenalp" (free teleport where `Permissions.CanTeleport`, else
  disabled with the reason) and today's programme (now green, next amber).
- `FurconModels` (`[Showcase("Furcon")]` banner arch and logo flag) and `FurconSite` (builds them on the square while the Decorations
  facet runs; the generic red pole ring is skipped for furcon in `FestivalOccasion.Decorate`).
- `Landmarks` (`src/Interiors/`): several landmarks per tile, each row with its own `LandmarkBand`; `ConHotel = 14`, `ConHostel = 15`
  appended to `BuildingType` and get generic cored interiors until phase 2 adds their recipes in the `InteriorGenerator` switch.
- Flags: `--furcon` starts the occasion whatever the date; `--furconcheck --festival test --date 2027-10-28 --world fixture --chunks
  fixture:flat --systems ui,physics,occasions,adventure` (quick) checks all of the above on the fixture; `FurconProgrammeTests` and
  `LandmarkTests` are tier 0.
- Later phases plug in as partial classes of `FurconService` (their games and RPCs), new rows in the programme table, and places
  registered over the defaults; bots read `State` and `PlaceOf` on the server (phase 6).
