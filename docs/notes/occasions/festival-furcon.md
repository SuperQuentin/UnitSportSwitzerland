# Furcon festival at Hasliberg Reuti: site facts and phase 0 findings (#2342)

Plan: `docs/plans/furcon-hasliberg.md`. Name `FurconBrand.Name` (FursPaws, decided Dec 2026), code ids `furcon`. The real hotel and hostel stay unnamed in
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

- `FurconBrand`: the only source of the player-visible name (`Name = "FursPaws"`, code id `furcon`) and the teal / rose / cream / deep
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
  sends `TellProgramme(day, halloween, now[], next)` to adventure peers on change and on load (protocol 119). Lean and swarm clients
  have no adventure peer slot and never get it. Place registry: `PlaceOf(place)` (registered spot, else the default),
  `RegisterPlace(place, GlobalPos, interior)`, `UnregisterPlace`: phase 2's interiors and phase 3's terrace register here.
- `FurconHud`: one now / next line (top left, 24,132) inside the site radius; text rebuilt only when the state changes.
- `FurconJournal`: on the Festival tab's furcon card, "Travel to FursPaws" (free teleport where `Permissions.CanTeleport`, else
  disabled with the reason) and today's programme (now green, next amber).
- `FurconTrack` (the Journal's "Find your way", at the card's head): **Track** for the place of the event on now and for any place picked from
  a list (all but the dealers' numbered stalls and tables); the same button stops it. It moves the one tracked place
  (`AdventureService.TrackPlace` with a `TrackMark`), so the compass, marker, watch and gust all follow. Outdoors a room is its
  building's **main street door** (`DoorIndex.Entry.Landmark`, lowest slot; the building's point until that tile's doors are drawn); inside
  that building it is the room (`ConPlaces`), inside any other the nearest way out, never the world 3 km above. It ends with a toast in
  the room, within 2.5 m of a spot (bar, stage), within 12 m outdoors, when the plan has no such room or the convention is over;
  tracking anything else takes over. Checks: `--furconcheck` (fixture: positions, buttons, stop, take-over, arrival) and
  `tools/probe.sh -- --furcontrack --furcon --frame flat --chunks <X: tiles> --at 2658829,1176011 --time 13` (the real hotel, D-pad focus, through the door).
- `FestivalPage`: a focused scroll area keeps the D-pad, so with the convention's buttons on the page it takes no focus (before, a pad could not reach the meet form).
- `FurconModels` (`[Showcase("Furcon")]` banner arch and logo flag) and `FurconSite` (builds them on the square while the Decorations
  facet runs; the generic red pole ring is skipped for furcon in `FestivalOccasion.Decorate`).
- `Landmarks` (`src/Interiors/`): several landmarks per tile, each row with its own `LandmarkBand`; `ConHotel = 14`, `ConHostel = 15`
  appended to `BuildingType` and get generic cored interiors until phase 2 adds their recipes in the `InteriorGenerator` switch.
- Flags: `--furcon` starts the occasion whatever the date; `--furconcheck --festival test --date 2027-10-28 --world fixture --chunks
  fixture:flat --systems ui,physics,occasions,adventure` (quick) checks all of the above on the fixture; `FurconProgrammeTests` and
  `LandmarkTests` are tier 0.
- Later phases plug in as partial classes of `FurconService` (their games and RPCs), new rows in the programme table, and places
  registered over the defaults; bots read `State` and `PlaceOf` on the server (phase 6).

## Insides (phase 2)

The hotel and hostel plans, the lounges' fans and suit heat, the dining hall's meals and the bar. Files under `src/Interiors/` unless named.

- **Layout** (`ConRules = 2`, so stored plans regenerate: `GroupPrint`): `LodgingRules.cs` (plain C#, `LodgingRulesTests`) plans the whole building in one frame
  from `PlanOutline.Wings`; `InteriorGenerator.Lodging.cs` turns that into rooms, flights, toilets, street doorways and windows. Never the cored plan or its
  treemap, which put bedrooms behind bedrooms. Each wing is a 2.4 m corridor along its long axis with a row of rooms each side (one side under 11.4 m wide: two
  rows would be under 4.5 m deep; a wing under 6.9 m is left out); the wings' corridors meet through 2.4 m passages **on every floor**, so a small wing needs no stair
  (a wing from 24 m long has one). A bedroom or dorm has one door, onto the corridor, and a window; a stretch with no facade is a store.
  Sizes: a room someone sleeps or sits in is at least 4.5 m a side (a 2.05 m bed, 1.8 m for two fursuits to pass, a 0.6 m wardrobe); bedrooms are made for 32 m2,
  dorms for 32 to 50 (7 m2 a bunk): fewer, larger rooms. Flights and landings 1.9 m, so 1.8 clear of the handrails; public doors 1.8 m, arches 2.0 m, bedroom doors 1.0 m, risers at most 0.18 m.
  `Build` tries each side for a narrow wing's corridor and each wing end for the big room, and keeps the cheapest layout.
  Hotel ground floor: lobby 60 m2 behind the main door, ballroom 250 across a wing's end (two storeys high from three floors up), dining 150 with the kitchen
  beside it through a hatch, den, conference 60, bar 56, lounge 54, washrooms. Hostel: lobby, canteen 90 (`ConDining`) and kitchen with the hatch, common room 70,
  conference, washrooms, no dorm there. Too small: conference, bar, lounge, den go in that order (`DropOrder`), never the lobby, dining room, washrooms or stair;
  then the biggest wing alone, the box, and last one hall.
  The rooms stay rectangles (no `FitOutline`): the real hotel's facades stand about 30 degrees off its box, so its wings cover 66 % of the outline, the hostel's 81 %;
  the rest is not used. Turning the frame gains nothing (tried every 3 degrees), `Pieces` would add only slivers of 4 to 5 m.
- **Furnishing** (`ConFurnish`): lobby con desk + sofa; dining hall counter + `Tables` of table sets; ballroom raised `Stage` (0.5 m) on a wall with a
  blocked 4 m apron before it, dance floor, DJ booth, speakers, benches; bar counter + stools + high tables; dealers' hall by `LodgeDen`
  (5 `ConDesk`s then up to 8 `Table`s: a 2.6 m module, 1.0 m behind the desk for the seller, 2.6 m between facing rows, 2.0 m before a single one, 1.5 m off a door;
  what does not fit is not placed, so there is no `stall-6` and a small den has fewer `table-N`); lounge sofas, benches, two standing fans, a hand dryer 1.05 m up, rug, armchairs; dorms bunks and a wardrobe.
  New pieces in `InteriorMeshBuilder.Con.cs`; `[Showcase("Furcon")]` for the fan (with its blades), pumpkin and cobweb in `FurconModels`.
- **Places** (`ConPlaces.Of(layout)`, `FurconInteriors`): a pure reading of a plan gives `hotel-lobby, dining, ballroom, stage` (3 m before the stage),
  `bar` (1 m before the counter), `lounge-hotel, dealers-hall, stall-1..5, table-1..8, conference`, and for the hostel `hostel-common, hostel-canteen, hostel-conference`; no id is in both buildings
  (`ConPlaces.FrontOf` is where a visitor stands to a stall or table: 0.8 m before it, on the aisle). `InteriorManager` calls `FurconInteriors.Planned`
  wherever it caches a plan (server, client, `--enter`), which registers them with `FurconService.RegisterPlace(place, GlobalPos, plan key, radius)`;
  `Clear()` on teardown. Until a plan exists a place stands at its building's point (the phase 1 default). `FurconPlace` gained `Stage`, `Stall(i)`, `Table(i)`.
- **Fans**: the cage is in the merged mesh, the three blades are a node (`InteriorNode.Con.cs`, `FanSpin`, one rotation a frame); Halloween pumpkins and
  cobwebs are shared meshes in a `HalloweenDecor` node of the lounge and dining rooms, shown while `State.Halloween`.
- **Suit heat** (`FurconService.Inside.cs`, rules in `SuitHeatRules`, plain C#): the authority judges each adventuring peer once a second
  (`InsideStep`): suit, on site (200 m), outdoors, daytime 08-19, dancing, seated in a lounge, a fan within 4.5 m. Sun rises 1/720 per s, dancing 1/300, a lounge seat
  falls 1/150, by a fan 1/40. It is told to the owner as one int, `TellHeat(tenths)`, only when the tenth changes (not a `FootPlayer` property: nothing
  replicated to other players). `FurconInside` (client): a floating line under the programme's (`Suit: cool |....`) and a six-particle sparkle node on the
  body while cool (<= 2 tenths).
- **Lounge stamp**: seated in a lounge, in a suit, cool, during that lounge's window for 20 s: `Award(..., 5, "lounge", lounge)` once per peer and window.
- **Custom interiors and drawn layouts** (main's #2486, #1186): never for the hotel or the hostel. They are a group's type (`ConHotel`,
  `ConHostel`), and `InteriorGenerator.Generate` takes a `HouseLayouts` plan only for `BuildingType.None`, as for a church or an IKEA: a
  file for their EGID logs "not used" once and the convention's plan stays, all year (the types come from `Landmarks`, not the date).
- **Street doors** (`BuildingFootprint`, `ConDoorWidth/Height`): every street door of both buildings is 1.8 x 2.3 m, and only a door the plan opens exists: `InteriorGenerator.LodgeServes` plans the
  lodging for the footprint and `Compute` drops the rest (as a block's garage door without a ramp is dropped), on the server and the client alike. Left out at the real buildings: the hotel's 3
  and 4 (staff office; a piece of the outline no wing of the plan covers) and the hostel's 3. Kept: hotel 0 and 1 (lobby), 2 (conference room), 5 (lounge); hostel 0 and 1 (lobby), 2 (corridor). Their steps have a stair's
  risers (`LodgingRules.RiserMax`, 0.18 m, more of them than the ordinary three of 0.3 m): a body is 0.32 m round on a floor of at most 66 degrees, so it walks up 0.19 m and must jump 0.3 m, which no
  bot does. `--furconinside --real` prints the table and fails on
  a door the plan does not open; it reads the tiles through `CachingChunkSource`, as the game does: without its floor lift (#2271) the sills, the steps and the list of doors were others. Protocol 119, `ConRules` 4.
- **Meals**: served in the hotel's dining hall and in the hostel's canteen (both `ConDining`; one programme row, read as "dining room and hostel canteen", `ProgrammeItem.Where`); seated there in a meal window (`MealRules.Window`: breakfast, lunch, dinner, the fondue and raclette evenings) for 6 s:
  `Eat(peer)` gives the `meal` stamp (6 Batzen), a `TellMeal` with the `Fed` buff (240 s) and the dish's name; Halloween dinner is pumpkin soup.
  Fondue pots start at the hall's tables (`PotTables` knows `ConDining`, `TogetherService` accepts `FurconService.InDining`); they are not limited to the Thursday
  and Saturday evenings, the programme only lists them.
- **Bar**: `ServeDrink(peer, kind)` (any peer id, bots included, alcohol-free only for them): `DrinkRules` (three alcohol-free, three cocktails at 8-12 %, 200 ml,
  free, one per 20 min, only in a bar window, within 2.2 m of the counter); the cocktails go through `AlcoholService.ServeDrink`. Client: E at the counter
  talks to the **barman** (`FurconHost`, a marmot in a teal polo in place of the venue's plain clerk): he greets, and his menu opens at the right of the view (`Ui/SidePicker`,
  `ui/side-picker`: wheel, D-pad, arrows or Use pick, E orders, Esc / B or walking off leaves), with each drink's strength, the wait and the keys. Served, the menu shuts and he pours,
  says so and slides a glass over; refused, he shakes his head and says why. `TellBar(peer, kind, line)` tells everyone a drink served (so guests see it) and the asker alone a refusal;
  the owner reads its wait from it (`MyDrinkWait`). `FurconService.AskDrink` is an `AnyPeer` RPC and the answer a `TellText`. Both `TellHeat`, `TellMeal`, `TellText` and `AskDrinkRpc`
  came with the programme's protocol (119).
- **Hosts keep their place** (playtest of 23 Dec 2026, "the dj is comming closer but drift away from the platine"): `AsideOf`, the barman's step aside of a guest, had no lower bound and
  moved the DJ too, so a guest to his left drew him out of his booth, his hands on nothing. The barman's step is now held within `Span`; the DJ's feet never move, and he looks at a guest with
  his head (`SkinnedFigure.SetGaze`) and a little shoulder (`PatronPoser.Twist`). The booth's platters were 0.7 m from his shoulder, his arm 0.5 m long: they and he are
  nearer now, he bends a little, and each hand is laid on `InteriorNode.PlatterAt`, which the mesh draws from as well. `KeepsTheirPlace` in `--furconbar` and `--furconsongs` holds
  both to it at every `Turns`, guests near and far on both sides.
- **Checks**: `--furconinside --systems ui` (boxes, an L, a courtyard and bent outlines: rooms, widths, den spacing, seats, stage, spots, fans, dorms, validator, mesh; SVG plans in `test_output/furconinside/`;
  `--real --chunks <tiles> [--plans name]`: the two real buildings, their wings, doors and storeys, one SVG a floor in `test_output/furcon/interiors/`),
  `--furconcheck` (the insides section: places, heat, fan, stamp, meal, bar on synthetic plans through `FurconInteriors.Override`), `tools/furconnetcheck.sh`
  (net: `TellHeat` per tenth, the bar's refusal as a toast), `FurconInsideTests` (tier 0). `--furconbar` (the barman, his menu by real input events, an order, a refusal; windowed
  through `tools/probe.sh` it keeps pictures), `tools/furconhostnetcheck.sh` (a second player sees the drink handed over).
- **Gaps**: the hostel's terrace stairs and door (phase 3 needs a door spot in the footprint code); the stage's apron is clear but has no stage lights;
  the real tiles were not planned here (no real-size run of the hotel: see `tests/TO-TEST-BY-HUMAN.md`).

- **Furniture (step 4, `InteriorGenerator.ConRooms.cs`, `ConRules` 3)**: dining and conference tables are 2.4 x 0.9 m, top at 0.78 m (`ConTableLen/Dep/H`), with `ConChair`s
  (a new piece: legs, seat top 0.46 m, `ChairSeats` knows it) every 0.6 m on both long sides, the seat 0.345 m from the table edge; the dining hall lays tables in rows 1.2 m apart
  (`BanquetTables`, with or without a chair at the ends, whichever seats more), the conference room is one long table. Seated hands rest 0.33 m ahead of the hip and 0.67 m up (`SeatedFigure.Lap`):
  the old `TableSet` drew a 0.16 m deep top with the chair 0.22 m from it, so they went into it; nothing shared was changed. Real hotel: seats are about one per 2.6 m2 of hall (1.2 m aisles), no longer 100
  (`--furconinside` holds 0.38 seats a m2).
  A `ServingCounter` stands before each kitchen-to-dining hatch (`ServeAtHatch`, 1.4 m of queue kept clear on the hall's side, the cook's way on the kitchen's); the lobby holds the shop till (`Shop != None`),
  never the ballroom; lounges and the lobby have seating islands (`Island`: sofa, low table, armchairs turned to it, rug); bedrooms have bed, nightstands, wardrobe, desk with chair, a nook from 30 m2;
  dorm bunks keep a 0.7 m way in beside each (`ConDorm`, kept free for good in `blocked`). **Fixture rule** (`InteriorValidator.Fixtures`, run by `Validate` for con buildings only):
  back within 0.15 m of the wall behind, floor in front free (`Use`), not before a door or the stairs, a hatch counter only at a hatch, every bunk a way in. `TryPlace` applies `Use` to every wall piece of a con room.
- **Lamps**: `RoomLights.LampsOf` is where each light is; the convention's buildings draw a pendant lamp there (`InteriorMeshBuilder.ConLamps`: canopy on the ceiling, rod, shade), out of any ceiling hole.
  The stage rig hangs from the real ceiling (`FurconStage._ceilingY`: rods to the light bar, the ball, the spot, the truss), not a storey's height under a two-storey ballroom's roof.
  `--furconshots <dir>` (windowed through `tools/probe.sh`) writes pictures of the rooms.

## Outdoors (phase 3)

- **Where** (`TerraceLayout`, plain C#): read off the real tiles once with a survey probe (since removed, the LV95 ratchet counts its arithmetic) (a map of ground and solids
  round the hostel, `test_output/furcon/`). The hostel's solid is a 50 x 12 m bar (EGID 1397537); WEST of it is a flat shelf (about 1049 m, no solids) over a cliff, so the
  terrace faces the valley: frame origin (-82, 64) m east/north of the hotel's point, +X (away from the hostel) turned 250 deg. East of the hostel the ground rises steeply.
  `FurconPlaces.Defaults` now place Terrace, Pool and Campfire from it (they were provisional). The terrain cannot be dug, so the deck (20 x 12 m) is a stone plinth with a
  plank top 0.15 m over the highest ground under it, and the pool a **tub standing on the deck** (8 x 4 m water, rim 1 m wide, 1.6 m high, a ramp up to its hostel-side
  end). **Default taken: 1.5 m of water, not 1.3**, because the swim code only swims at 1.35 m under the feet (`swimming` note).
- **No door from the common room**: a terrace door needs `Footprint.Extra`/`ComputeDoors` and door baselines (#498); the terrace is reached on foot round the building.
  A sign interact is future work. Logged in `furcon-questions`.
- **Water** (`WaterField.IWaterVolume`, `AddVolume`, `IsWarm`): `TryGetStill` asks the volumes first (an empty list costs nothing), scale 0, so swimmers, waders and mantles
  work through the reading they already use; lakes and rivers are untouched (`--swimcheck`, `swimnetcheck.sh` green). `PoolBasin` (a node on the tub, level read off its
  transform each call) is the volume, `Warm` is true (there are no cold-water effects in the game to switch off). `Audio/Surfaces` reads the terrain directly and does not hear the pool.
- **Soak**: `SoakRules` (wet 0..1, soaked at 0.6, dry under 0.2; 3 s in, 3 min dry in the open, 20 s by a fan or the terrace's heat lamp). The server (`FurconService.Outside.cs` `SoakStep`,
  beside the insides' tick) soaks a suit whose body is `PoseSwim` over the pool's rectangle; it sets `FootPlayer.Soaked` directly on a body it owns (offline, a bot) else tells the owner
  (`TellSoaked`), whose body replicates `Soaked` on change (`OnChangeProperties`). `ApplySoak` sets the `fur_wet` **instance uniform** on the figure once on change (and on a new
  figure), the suit's material being shared (`avatar.gdshaderinc` darkens the albedo 38 % and smooths the fur). Bots never enter the pool (gap).
- **Campfire**: `FurconTerrace` owns a `CampfireNode` ring spot, lit while the programme's campfire item runs (checked once a second, the node swapped lit/ashes), four log seats
  (`ChairSeats.AddSeat`, the existing sit). No sausages: `SechseGame`'s grill is tied to the pyre. The heat lamp is a post with a warm head (no light).
- **Walk** (`WalkRoute`, `WalkPath`, `WalkRun` in `FurconWalkRules.cs`; server `FurconService.Outside.cs`): route points are metres from the hotel's point, ground-sampled and kept 3 m off
  the solids with an A* over the survey (hotel square -> village core (stop) -> back -> viewpoint above Reuti (stop) -> back, about 1060 m, 2 stops). It is a pure polyline;
  `ProjectNear` tells two legs over one ground apart. The lead is a **clock-derived marker** (`FurconWalkLead`: a logo flag, a line of text, E to join): the server sends `TellWalk` only on
  a state change (set off, wait, stop, leave, join, finish) with the lead's metres and whether it moves; clients read the place off their own clock. It sets off once someone has joined,
  waits for a member more than 30 m behind, stands 25 s at each stop. Joining: E (`ServeJoinWalk`, within 15 m); the night walk hands out a Torch (and a Lampion on Halloween nights).
  Members standing within 14 m at both stops and within 28 m of the end get the `walk` stamp (8 Batzen). Stops are photo spots (`PhotoSpots.Festival`, three rows kept out of the 30 `Curated`).
  A **group photo** (`ItemController` -> `FurconWalkLead.OnPhoto` -> `ReportGroupPhoto`) at a stop pays one Batzen per suit in frame past the first (`WalkRules.PhotoBonus`, once per stop).
- **Torch / lantern**: the existing `ItemId.Torch` and `Lampion`, held-item replicated; one `OmniLight3D` on the hand, shadow off. No new pumpkin-lantern item (the Halloween night walk gets
  the lampion): future work if wanted.
- **Wire** (protocol 119): `FootPlayer.Soaked`, `TellSoaked`, `TellWalk`, `AskJoinWalkRpc`, `AskGroupPhotoRpc`.
- **Checks**: `FurconOutsideTests` (tier 0: frame, soak and drying, the route, the lead's run, the group photo); `--furconoutside` (quick tier, fixture: terrace, pool level, swim, soak, drying
  by the lamp, campfire window, walk join and completion, stamp, group photo, night walk torch); `tools/furconoutnetcheck.sh` (net: A soaked in the pool, B sees `Soaked`, the wet fur, then dry, and A's torch);
  `--swimcheck` and `swimnetcheck.sh` stay green.
- **Gaps**: no `.uid` files committed for the new scripts (Godot makes them on the next editor import); the real-tile pictures are in `test_output/furcon/` (not committed); the terrace was sited from
  the raster and not walked on in real size (`tests/TO-TEST-BY-HUMAN.md`); no bot lead; no invite kind for the walk.

## Stage (phase 4)

The ballroom's main stage (`FurconPlace.Stage`), the Saturday dance contest, the Friday puppet show and the parties. Server-authoritative; the client dresses the room.

- **Pure files** (linked into the unit tests, `FurconStageTests`): `FurconStageRules.cs` (`StageGeo`: the stage piece's frame, `OnStage` = deck plus the 4 m apron, booth, stand and light-head places;
  `ContestRules`, `Contestant`, `ContestRun`; `PartyRules`) and `FurconPuppets.cs` (`PuppetTimeline`: a 76 s script, two puppets, `Of(who, t)` / `Curtain(t)` / `Subtitle(t)`, nothing sent per frame).
  `ConPlaces.StageOf(layout)` reads the stage and its ballroom from a stored plan.
- **Contest** (`FurconService.Stage.cs`): `ServeContestSignUp(peer)` and `ServeContestCheer(peer)` (bots allowed; the plan's `ServeContestVote` is the cheer). The first entry opens 40 s of
  sign-ups (or six entries), the server shuffles the order from a seed, each turn is 45 s plus a 4 s changeover. Score = cheers x 10 (a bot's cheer is 0.5) + style x 6, style = 70 % the share of the
  turn spent dancing on the stage or its apron (the dancer's replicated `DanceId` sampled once a second) + 30 % variety (three distinct dances). One cheer per voter per turn, voter in the ballroom,
  not for oneself. Bots may enter, are ranked but **never placed or paid**. Top three humans with a score above zero get 40/25/15 Batzen (`contest` game) and a rosette item (530 gold, 531 silver,
  532 bronze); a turn danced for a third of its samples gets 5. The Halloween edition adds **spookiest suit**: the suit wearer with the most cheers who did not win (+10 Batzen, item 533).
  The round runs on **real seconds on the shared clock** and may overrun the programme window (a sky hour is a minute of real time); one sign-up per peer per programme item.
- **Puppet show**: when the item runs and a human stands in the ballroom the server fixes `ShowStart` on the shared clock (15 s ahead, repeats 25 s after the last while the item runs) and tells
  everyone (`TellShow`, on change). Every client reads curtain, poses and subtitle from `SharedNow - ShowStart`; a line's voice plays once as its time passes (a late joiner misses the earlier ones).
  Watching 85 % of it from the ballroom gives the `show` stamp (10 Batzen, once a day; counted in seconds of the shared clock, not in steps: a slow server steps less often). Voices are synthesised babble per cue (`FurconStageSounds`, `[SoundShowcase("Puppet show")]`).
- **Parties**: the **concert stack was not reused**: `StagePlan`, DMX universes and `ConcertRig` are bound to a stadium tile. `FurconStage` hangs a venue-style rig instead: four light heads with
  sweeping coloured beams, a mirror ball, all rigid nodes turned from `PartyRules` on the shared clock, lit during a party item or a contest turn; a spotlight follows the dancer. Music is the
  **server's song** (`FurconService.Music.cs`, below; the rat beat unless something is queued) on a `RadioSpeaker`, served to indoor dancing through `FurconStage.Music` in
  `RadioManager.NearestMusic`; silent in a world without the beat CD.
  The end party's **fireworks** are put on the books by `FestivalService.ShowOf` when the sky crosses 02:00 on day 5 (`PartyRules.FireworksStarts`) and launch from the site's middle (the hotel),
  not exactly the station square (the existing `Fireworks` launch point). No NPC crowd (gap).
- **Client** (`FurconStage.cs`, a child of the hotel's interior node via `InteriorNode.AddCon`; also buildable alone with `FurconStage.AddTo(node, layout)` for a probe): the booth
  (`FurconStageModels`: frame, two curtain halves scaled in X, Murmel the marmot and Zottel the goat as rigid nodes eased from the timeline), light heads, ball, spot, sign-up stand with a floating
  label, speaker. `FurconStageHud`: the contest line, the results card, the subtitle (only while standing in the ballroom). E at the stand signs up; E elsewhere in the room cheers
  (`InteractionFor` / `TryUse`, in the interior prompt chain and `FootPlayer`'s use chain). Rows in `xr/vr-action-map` (the VR cheer is the pad fallback: no raised-arms gesture exists) and `bots/bot-capability-map`.
- **Wire** (protocol 119): `TellContest` (one message per change and peer, with that peer's signed-up and cheered flags), `TellShow` (the start, 0 for none), `AskSignUpRpc`, `AskCheerRpc`.
- **Checks**: `FurconStageTests` (tier 0); `--furconstage` (quick, fixture, a warped shared clock `FurconService.SharedNow`: sign-up, order, cheers once, bots at half, places, rosette, Batzen, show poses,
  curtain, voices, stamp once a day, party lights and speaker, the fireworks hour); `tools/furconstagenetcheck.sh` (net: a server with `--furconstageroom`, a synthetic ballroom round the origin; A and B
  sign up, B sees A as the dancer and dancing, each cheer counts once, both place; then the show: both read the same puppet poses at the same shared instant, the server stamps both).
  Pictures: `--furconstage --furconphoto --pscene show|contest` into `test_output/furcon/`. Models in the viewer under "Furcon", sounds under "Puppet show".
- **Gaps**: the server's ballroom for checks is synthetic (the dedicated server builds no interiors); no NPC crowd; no VR gesture for the cheer; a bot dancer needs its own intent to dance;
  the fireworks start from the hotel's point; the contest and show were not seen in real size on the real hotel plan (`tests/TO-TEST-BY-HUMAN.md`).


## Dealers and meets (phase 5)

- **Who owns what (read first)**: **Batzen are the server's** (the festival wallet in the player's progress, `FestivalBook`; `FestivalRules.Spend` takes only held ones, `Earned`, the cap counter, is not touched by a
  sale); **a player's items are the client's** (`user://inventory*.json`; the server can neither see nor take one). A table sale therefore cannot be one server step over both, so the design is **escrow**: the seller's
  client takes the item from its own pack and asks the server to list it (`DenPut`); the server holds the goods on the table (`DenKeeper`) and in a persisted ledger (`FurconBook.Held`, progress section `furcon`);
  a refused listing is answered with the request's number and **the client puts the item back itself** (the server never grants for a refusal: that would let a modified client mint items). Goods come back by the
  server's item grant when a line is taken back, the table given up, the den closes, the owner leaves; a ledger entry for a player not on a table is returned when their progress loads (a restart, a reconnect).
  A **purchase** is one synchronous server step over what the server owns: quantity, table claimed, den open, not your own, both adventuring, buyer near, line exists, **the price the buyer saw equals the price now**,
  stock, wallets, the long total, buyer's funds, seller's room (no overflow), ledger; then Batzen buyer to seller and the item granted to the buyer. Accepted limits: a modified client can list an item it does
  not hold; a crash between the client's removal and the server's accept loses that item; per-item data (photos) cannot be listed.
- **Pure rules** (`FurconDenRules.cs`, `FurconMeetRules.cs`, linked in the unit project): `DenGoods` (the five stalls), `DenRules` (hours, price 1-500, 6 lines of up to 20, reach, price ladder, `BuyFromStall`),
  `DenKeeper` over `IDenWorld` (claim, put, reprice, take, free, buy, sweep, drop, return held), `FurconBook`, `MeetRules` (14 themes, 12 places, starts now/+1/+2/+3 h, 15 real minutes, 6 open, 8 going), `MeetBoard`.
  `FurconDenTests`: 45 cases, among them a **conservation property test** (random claims, listings, buys, price changes, take-backs, disconnects, closings and restarts over five players; Batzen constant, every
  unit in a pack or on the ledger, a table equals its owner's ledger, one table each).
- **Server** (`FurconService.Den.cs`, `.Meets.cs`, ticked from `InsideStep`): `ServeDen(peer, op, a, b, c, d, out text)` for all den requests (`DenClaim`, `DenFree`, `DenPut`, `DenTake`, `DenBuy`, `DenBuyStall`,
  `DenReprice`), rate limited to 8 a second; `ServeOpenMeet / ServeJoinMeet / ServeLeaveMeet / ServeCancelMeet`; `DenStep` (once a second: first sight of a peer returns what the den held for them, the den closing or
  an owner leaving clears the tables, meets expire). **Wire (protocol 119)**: `AskDenRpc` (one op-coded request with a nonce), `TellDenResult` (nonce, ok, text, the peer's Batzen), `TellDen` (the tables and
  lines, one message a change and peer, with the peer's own table and Batzen), `AskMeetRpc`, `TellMeets` (the board with that peer's own flags). No text from a player travels: every choice is an index.
- **Stalls**: stall 1 con shirts (30 Batzen), 2 badges (6), 3 art prints (15), 4 marmot plush (20), 5 the Halloween corner (Halloween shirt, 30, only on a Halloween edition); stalls 6-8 are empty desks. New
  items `ConShirt` 534, `ConBadge` 535, `ArtPrint` 536, `HalloweenShirt` 538 (the plush is the arcade's existing `PlushMarmot`); the shirts are garments (`GarmentStyle.Convention`, Top codes 29 and 30 (28 and 29 before main's rose sweatshirt took 28: a worn shirt in a film recorded before shows as the sweatshirt or the other shirt), kept out
  of loot pools), the badge and the print keepsakes held in the hand (`FurconDenModels.AppendWare`). Models in the viewer under "Furcon": the dealer's stall and the folded shirts.
- **Client**: `FurconDenDress` (a child of the hotel's interior node via `InteriorNode.AddCon`: stall boards and wares, a card and the goods on each claimed table, rebuilt only when a table's lines change) and
  `FurconDen` (a `CanvasLayer`: at a stall E buys; at a free table E claims; at someone's table E buys the line picked and Use steps the line; at your own table E puts the item in your hand on it at the price picked
  (Use steps a ladder 1, 2, 3, 5 ... 200), empty-handed E takes the newest line back and with none left gives the table up; a glass panel with the lines and your Batzen). A pack-room check before a buy, the
  pack's own removal and restore on a refusal. The **meet board** is in the Journal's Festival page under the programme (`FurconJournal.AddMeets`: Join / Leave, the form, Cancel my meet) so a mouse, a pad
  and a VR hand all reach it; `MeetsChanged` rebuilds the page. Rows in `xr/vr-action-map` and `bots/bot-capability-map`. **InviteService was not used** (one-shot asks, no list to look at).
- **Checks**: `FurconDenTests` (tier 0); `--furcondealers` (quick, fixture: a synthetic hotel built as the real interior node, the client's own E and list through `FurconDen.LocateOverride`: closed hours, stalls,
  the Halloween corner, a claim, a listing, take-back, give-up, a refused listing returned, the meet board with a bot, the table cleared at closing time; with `--furconphoto` in a window it also writes
  `test_output/furcon/den_stalls.png` and `den_table.png`); `tools/furcondealersnetcheck.sh` (net: a server with `--furcondealersroom`, a synthetic hall round the origin and 100 check Batzen a peer; A sells and B
  buys: a stale price refused, the new price taken, the last unit, a third buy refused, A cannot buy from A, wallets and packs agree, a stall, a meet opened by one and joined by the other).
- **Gaps**: the dealers are not bodies (a still figure behind each stall's desk, `FurconDenDress.DealerZ`, in the seller's strip; no idle, no server body); bots browse and join meets but never trade or propose; one unit per press; the net check's hall is synthetic (the dedicated server builds no
  interiors); a meet does not start anything at its place (it is a notice board); real-size look of the hall is in `tests/TO-TEST-BY-HUMAN.md`.

## Bots (phase 6)

Server-run guests (`FurconBrain`, an `IBotBrain` on the bot framework, `bots/bot-capability-map` rows) fill the site while a human is near. Pure rules: `FurconBotRules`; the manager: `FurconService.Bots.cs`.

- **Head count** (`Population`): 30 at the dance contest, the puppet show and the parties, 26 dealers, 22 walks/campfire/bar, 20 meals, 14 lounges/hike/pool/meet, 6 at night. **Capped at 16 by default** (`FurconBotRules.DefaultCap`, see the cost below); `--furconbotcount 30` brings the whole table, `--nofurconbots` turns it off. 4 in 5 wear a fursuit (`Fursuits.ForSeed`), the fifth plain clothes; no aliens.
- **Only while seen**: bots exist only while a human is within 120 m of the site. They appear 2 a second at a hidden spot (terrace or station square, never the village: its spot is inside a building) at least 70 m from every visitor, and a surplus or a leaving crowd walks home (`Leaving`) and is freed only beyond 90 m of every visitor. Nobody pops in or out in sight.
- **Errands** (weights by the programme, `ErrandFor`): stroll and photo pose, rest (in a conference room: seated at its table), drink and eat (`ServeDrink`/`Eat`, seated from `ChairSeats`; one in three eats in the hostel's canteen, `MealAt`), stall browse (`ServeBrowse`, from the aisle, looking at the desk), join a meet (`ServeJoinMeet`), dance at parties, contest sign-up/dance/cheer, audience at the puppet show, campfire (seated round the fire), the bot-led night walk when no human leads, lounge in the hotel or hostel. Heat sends them indoors or to the lounge. **Pool: never** (no safe water path for a server body; documented default).
- **Rules, each with a unit test** (`FurconBotTests`, `FurconStageTests`, `FurconDenTests`): a bot is never paid Batzen (`Award` returns 0 for peer <= 0, the wallet never moves), never wins or earns a rosette (`ContestRun.Standings` never places a bot), its cheer weighs 0.5, never opens a meet or claims a table, and leaves a reserve for humans: at most 4 bot contestants and always 2 of the 6 places free, 2 meet places free (`BotReserve`).
- **The new rooms, walked for real**: `--furconbots --botwalk` (real tiles, `--furconbotcount 30`, `--botwalk-gather` s) walks the player's own body from each building's main door to every public room, both
  stairs on every floor and one bedroom or dorm a floor, opening shut inner doors as E does, and out again. `--botreal` counts the rooms bots stood in (`--botreal-hour/-day/-seconds`) and fails on a guest behind
  a desk or a bot out of the world. Faults only the real site showed (all in `bots/interiors`): a stoop of 0.3 m steps no body walks up; a bot beside the steps pressing on their end; 45 s for
  a walk of any length inside; and every errand picking the same nearest door it had just failed to reach (`FurconBrain._badDoors`, 10 minutes); and the bots' surface
  never joined the floors (a half flight facing down, the engine's path search limit). Result: 40 of 40 rooms in the hotel (6 floors, 1103 m) and 19 of 19 in the hostel (3 floors, 397 m) on foot.
  `--furconinside --real` asks the same of the walkable surface for every room in seconds.
- **The way in stays clear** (`ConWayIn`, 4.5 m): no furniture in front of a street door that opens into a lounge (in a small lobby it would push the reception desk out). A sofa 1.7 m inside the hotel's lounge door stopped anyone walking straight in (`--botdoor`).
- **The real runs, 30 bots** (Dec 17 2026): contest hour 24 entries by 6 doors, ballroom, conference, den, lounges, lobby and common room visited; dinner (`--botreal-day 2 --botreal-hour 19`) 3 ate in the canteen, 2 in the dining
  hall; bar (`-day 1 -hour 21.5`) drinks served. With a party on it also sends one to the DJ; `--botreal-force` has an admin start the party at an hour without one (`-day 2 -hour 14.5`). At those two hours `--botreal` ends FAILED on "a bot stood in the real ballroom": it expects one at any hour and nothing is on there then. Door crowds (`--botdoor`) den, party and contest: ok.
- **Pictures at the real buildings**: `--furconshots <dir> --real` through `tools/probe.sh`, `--style cartoon`, `--chunks X:/UnitSportSwitzerland/terrain_chunks`: lobby from the door, corridor, stairs and each room of both plans.
- **Hands and tables**: `--furconinside` prints them. Standing still against a 0.78 m top the figure reaches 0.08 m ahead at that height and the body stops 0.32 m off the edge, so the hands stay 0.24 m clear
  (0.12 m in a walking step pressed against it); seated, the wrists rest 0.67 m up, under the top.
- **Interiors, plainly**: on the real hotel and hostel (tiles `X:`, `--furconbots --botreal`, 500 s game time) bots enter through the street doors, walk and linger in the lobby, hall, dining room, ballroom, dealers' hall and the hostel common room (first one inside after 44 s; 20 inside at once). Bots' errands stay on the ground floor (nothing of the programme is upstairs), though the surface leads everywhere; doors are found by `PickDoor` with a tried-door list, and a bot that cannot open one gives up the errand. Village streets are slow (`BotSkills.MoveTo` is a straight walk with wall following); a wedged bot is rescued by the director's short hop.
- **Checks**: `--furconbots` (quick tier, synthetic hotel from `FurconBotsRoom`), `tools/furconbotsnetcheck.sh` (net: a remote client sees suited bots at 2+ activities, a bot contestant performs and the human wins, no bot wallet changes, the crowd leaves with the human), `--furconbots --botreal --frame flat --chunks X:/...` (real interiors, by hand), pictures `--furconbots --botphoto ballroom|terrace` into `test_output/furcon/bots_*.png`, cost `tools/furconbotsperf.sh N`.
- **Cost, measured** (Windows, Ryzen 5 5600X, RTX 2080 Ti, Cartoon style, flat fixture, dedicated server plus a windowed client at the crowd, 120 s, `tools/furconbotsperf.sh`):

  | bots (clean runs, 150 s measured) | busy p50 | p99 | max | frames over 50 ms |
  |---|---|---|---|---|
  | 16 convention (default), 2 runs | 7.0 / 7.3 ms | 14.3 / 15.8 ms | 384 / 620 ms | 15 / 20 |
  | 30 convention, 2 runs | 12.0 / 12.1 ms | 24.9 / 24.7 ms | 487 / 376 ms | 27 / 23 |
  | 30 **ordinary** (`--bots 30`) on `main`, 2 runs | 12.5 / 12.4 ms | 29.9 / 36.8 ms | 349 / 311 ms | 84 / 105 |

  One run each earlier: 0 bots 0.98 / 1.78 ms p50 / p99, 14 bots 6.4 / 15.3, 20 bots 8.2 / 17.2. Traffic out grows from 64 KB/s (16) to 119 KB/s (30).
  **It is the framework's normal cost, not ours** (`dotnet-trace`, share of wall time, 30 convention / 30 ordinary bots): Godot's `MultiplayerApi.Poll` 39 / 39 % (most of it inside
  the engine), the bodies' physics frame 20 / 22 %, their process frame 20 / 18 %, collision patches 7 / 7 %, **`FurconService` 0.2 / 0.3 %**, the brains 0.003 ms a bot. What makes
  the poll dear is not known: the on-change properties of the body's main synchronizer are not it (checked at 10 Hz instead of every frame: 11.8 / 24.4 ms, no change).
  So the lever is the head count: 16 is the most that keeps p99 under 16 ms. With 30 suited bots the client holds 60 fps (p50 16.1, p99 31.6 ms, 204 draws, GPU 4.4-4.6 ms).
  To measure again: `tools/furconbotsperf.sh N`, with nothing else running.
  **Offline** the player's own process runs the bots, so the same 30 cost it three times the main thread's time of none: causes, fixes and numbers in `bots/server-cost` (Offline).
- **The freezes of the 14:43 run (p99 68 ms, 214 frames over 50 ms) were the machine, not the server**: its bursts at t = 160-180 and 200-220 s are the seconds in which another
  worktree's `dotnet` builds ran. Seven clean runs of 30 bots never repeated them (p99 24.2-25.9 ms, 20-37 slow frames). What is left:
  the first join and the first bots (300-500 ms, once, on `main` too), and a few frames of 50-130 ms in which the main thread got only a fraction of the time as CPU: it waited, on
  what is not known. Two runs had one `bots` job of 131 and 139 ms beside a bot's new errand; it did not come back while it was timed, so its cause is **unknown**. Compare wall time with
  the thread's CPU time (`GetThreadTimes`) before looking for slow code.
- **Dancers stand on the dance floor**: `FurconBotRules.DanceSpot` gives each bot a grid spot inside the plan's `DanceFloor` (turned with it, 1.2 m apart, 0.7 m from the edge), by
  door or in the synthetic room alike; a plan without one falls back to a spot about the room. Before, a 7 m disc round the room's centre put many beside it.
- **The hotel's door with a crowd** (the owner could not get in, playtest of 16 December 2026). Four causes:
  1. A playtest reset made from inside the hotel put the body on the square but left its `InteriorKey`, so no street door let the player in again for the rest of the session.
     `InteriorManager.BeforeMove` now drops the indoor state of a player who is no longer in the interiors' space, whoever moved them.
  2. Offline the bots' bodies move on the player's peer, and `BeforeMove`/`AfterMove` ran for them on the local player's state (the bodies let through, the interior stood in): a bot in the
     doorway kept the player out. They are the local player's alone now; a bot goes through by `BotPass` (`bots/interiors`).
  3. Bots were solid to each other and all came back to one point 0.8 m inside the sill, where the arrivals appear. A bot on a visit (`FootPlayer.PassingDoor`, set by `BotVisit`) and any
     other body now pass through each other; the local player passes through every bot at a street door and anywhere in a convention building (`InteriorManager.BotGivesWay`, by place, so it holds
     for the remote copies on a client). Players stay solid to each other. Each bot keeps to its right in the doorway, steps aside after four tries without headway and gives a walk in up after twelve.
  4. A bot just out went straight in again. It walks 6-11 m off the door and waits 15-30 s (`FurconBrain.VisitOver`).
  The falls "through the world indoors" beside the door were the same crowd shoving bots out through the hole: one past the sill is now crossed out.
  The side door `2658_1176_185_4` that was always locked is gone: see "Street doors" above.
  Checks: `tools/botdoorcrowdcheck.sh` (net tier: a client among 12 remote bots at a shop door of the town fixture), `--botindoorsolo --botdoorcrowd` (quick tier, offline, 30 bots), and by hand on the `X:` tiles `--furconbots --botdoor` (all four events).
- **The con desk registers** (`FurconService.Desk.cs`, #2342): until then the desk was furniture with no prompt and nothing behind it. E at the desk of either lobby: a toast of welcome with what is on now, the
  convention badge in the pack, once an edition (the mark `conbadge` in the festival record on the server, as the Jazz pass); asked again, at either desk, "You are registered already". The server judges the place
  (`FurconInteriors.AtDesk`, 2.6 m, a lobby's desk only: a dealer's stall is the same piece). The prompt says which of the two it is. Checks: `--furconcheck`, `tools/furconnetcheck.sh` (refused from the grass), and by
  hand on the `X:` tiles `tools/furcondeskcheck.sh` (a client, or `MODE=offline`): the door, the walk to both desks, the key, the answer, and `/tp` to bots inside and outside.
- **Gaps**: ground floor only; no pool; bots never trade; real-tile checks are by hand, not in the tiers; the pictures show bots queueing along walls at the edge of the lit area.

## Phase 7a: what was sound and what was not

- **Protocol**: main took 105 to 118 (held faces, the story, ranges, flights, NPC talk, coasters, cutscenes, air traffic, the concert mix, old photos, airport fleet), so all of ours (programme, outdoors, stage, den and meets, the con doors, the con desk) is 119. No item, building, garment or room id clashed.
- `FootPlayer.Soaked` is in the movie recorder's tracks (`ActorIo`, slot 31). A new on-change property always needs its row there (`--moviecheck`).
- Each probe has a scratch folder of its own (`AdventureService.ScratchDir`): `furconcheck`, `furconoutsidecheck`, `furconstagecheck`, `furconbotscheck`, `furcondealerscheck`.
- **Z-fighting**: the dealer's stall, its board, the badge, the art print and the plush had faces 0 to 6 mm apart, hidden by baseline rows: fixed, rows gone. The rows left are
  shared geometry, the same on main: the display figure's hair and the print tee's chest (`Con shirt` = `Black band tee`, `Halloween con shirt` = `Olive army T-shirt` + `Pastel heart
  tee`), the folded shirt item (3 cm2 like every tee), the fire's ashes (`CampfireNode`).
- **"Failed even alone" was the RAM guard**: the phase 6 logs of botcheck, botindoorcheck, botindoorsolo, brbotcheck and brsquadcheck all read `only 1.1-1.5 GB free: killing`: they had
  not run. Read the `[guard]` lines of a log before calling a failure a regression. Run alone with the memory free, all pass on both trees.
- **`botindoorsolo.sh` is flaky in real time**: "the bot went into a building" failed 2 of 9 runs on the branch and 0 of 9 on main, while ten seeds each in fixed game time passed 20 of 20; the
  seed that failed passed its three repeats with the same build. A bot that gives up its first two doors runs out of the check's time; our code is not on an ordinary bot's way to a door. Seen again Dec 17 2026 (1 of 4 in fixed time): the same seeds with the doorstep targets of before gave the same results, the failing seed included; it is `BotSkills.MoveTo`'s wall following outdoors.
- **`togethernetcheck.sh` is flaky on `main` too**, in two ways nothing of ours is in: Lea's campfire is "too steep" when Tom spawned 0.65 m to her right (the third-person camera
  looks past her shoulder and the aim hits him), and the hand slips to an 8 m rope during the walk ("8,0 m from Lea"). Both were seen on both sides.
- **Failing on `main` as well** (Dec 15 2026): `--setupcheck` (two lunar rovers), `--moviecheck` (TrackLegs), the four `--zfightcheck` shards (94 models, the same 94).

## Phase 7b: polish and finish

- **The stage rule**: the contest turn neither sends nor checks the dancer on the deck. The dancing score counts the deck plus a 4 m apron (`StageGeo.OnStage`), the HUD and the turn
  message say "dance on the stage or the floor before it", bots stand on the apron (never teleported), and a human can jump onto the 0.5 m deck (jump 4.2 m/s). Human, bot, HUD and rules agree.
- **The puppet booth** is on the stage only for the show (`FurconStage.Look`: the show's start, the programme's PuppetShow item, or no festival); contest and party nights have a bare stage.
- **Ballroom dressing** (`FurconStageModels.BallroomDressing`, `[Showcase("Furcon")]`): bunting along the walls and across, a lighting truss with lamp cans. It uses the Interior
  material with `Room(...)` vertex colours (the prop material rendered black inside interiors: PropColors carry alpha 0/1 for the prop shader, the interior shader reads alpha as lit/light).
  Built once, never rebuilt. `PartyVeil`: a dark blue unlit film shown on party and contest turns, so the room dims and the lights read. It hangs 1.2 cm before the walls as drawn (`WallInset`, 6 cm inside the room's lines; at 3 cm they hid it), is seen from inside only and open at every doorway and window, and draws before every other see-through thing (render priority -2), so labels and beams keep their light. `--furconstage` measures it against the drawn walls; pictures: `--furconstage --furconphoto --pscene party [--pfrom corridor|doorway|exit|window]`.
- **Pots** (`FurconService.PotTableAt`, `TogetherService.ConPotTableAt`): a fondue or raclette pot is only allowed at the dining hall's table on a pot evening (day 2 fondue, day 4 raclette).
- **The terrace fire is a Fire station** (`FurconTerrace.CookFireNear`, `CraftStations`): the existing toast and potato recipes cook at the lit ring.
- **Pictures**: `--furconstage --furconphoto --pscene show|contest [--pdist m] [--pstagehud]`, `--furconbots --botphoto ballroom [--pback --pch --pcx]`, `--furcondealers --furconphoto [--pdist m]`,
  `--furcondealers --furconhostelphoto`, `--furconoutside --furconphoto` (HUD hidden in all of them).
  The ballroom, the stage and the stalls are in the real generated interior. The three styles were looked at: Cartoon, PS1 and Realistic read the same (signs, bunting, stage, terrace, pool,
  fursuit); Realistic is darker at night (the fire and the lit windows carry it) and its fox muzzle is grey. Nothing was black or unreadable.
- **Real site** (`--frame flat`, X: tiles): `--furconoutside` passes on it with "the arch, the flags and the terrace stand on the ground (10/10)", deck 0.47 m over the ground.
  The hotel and hostel doors at real size were not walked: by hand (`tests/TO-TEST-BY-HUMAN.md`).
- **Playtest**: `furcon-*` in `FurconScenarios.cs` (4 on the fixture, set up by `--playtest-smoke`; 7 real-site ones, launch line in the file's header), see `general/playtest`.
- **Known gaps**: no door from the common room to the terrace (needs `Footprint.Extra` and the door baselines), no sausages at the fire (no such item or recipe exists), bot name
  labels pile up in a crowded room (`BotTag`, a 60 m Label3D for every bot, no convention-specific rule), the ballroom's ceiling is plain grey under the dressing, the hotel and
  hostel doors on the real tiles are unwalked.
- **`togethernetcheck.sh`, 16 runs each, alternating, nothing else running (Dec 15 2026; both trees at `main` b3bec7272 + ours)**: the branch passed **13 of 16** (3 failed), `main`
  passed **12 of 16** (3 failed, 1 run ended with no RESULT line). Causes read from the logs: "Too steep for a fire" (Lea's aim hits Tom) on 1 branch run and 2 `main` runs; "8,0 m from Lea" on
  2 `main` runs (one with both); the two other branch failures (a party invite that never reached Tom; the pot at the fire not starting a table) are in the two runs with the most
  main-thread stalls of all (73 and 84 `[stall]` lines of 1-3 s, other runs 0-45), but runs with 45 stalls passed: **their cause is not known and the counts do not say it is the
  machine or that it is not ours**. The branch touches the pot-table helper (`TogetherService.Pots`) and `FootPlayer`; both failing steps are the party and fire flows, not the dining-hall path
  it changed. The counts alone (13/16 against 12/16) show no difference between the trees. Logs: `test_output/furcon/tn_logs` (gitignored).
- **MeshScratch draws turned half way round** (`Build()` emits `(-x, y, -z)`): a mesh built from a scratch is shown with `FurconStageModels.Mount` (a half turn back) or its authored X and Z are read as negated. The flag pole's arm, the arch and the lounge fan showcase had skipped it (the cloth hung on the side away from the arm); the cobwebs spread out of their corners. All mounted now. The arch carries the event's name (`FurconBrand.Name`, one `Label3D` a face, the back turned half way round and its logo moved and its texture turned so nothing reads mirrored).

## Playtest starts on the real tiles (#2342)

The `furcon-real-*` scenarios start on the station square (`FurconPlaces.SquareOf`, about 2658854 / 1176029), facing the hotel (the hostel one: the hostel), never at `StationOf`: that point is inside the cable car station's shell. Checked headless on `X:` tiles (`--playtest --playtest-smoke --playtest-only furcon-real`, with a temporary raycast probe): all seven on the ground (within 1 cm of the terrain, a floor under the feet), open sky above, no wall within 6 m. The check-only festival (`--festival test`) puts the site elsewhere, so the real scenarios launch without it.

## The dance party, playtest of 18 Dec 2026 (session `20261218_001527`, scenario `furcon-real-ballroom-party`)

- **Lights** (note 1, "the light projector doesn't move really"): the four heads leant 0.25-0.75 rad *back* over the deck and their 5 m cones ended in the air, so their
  ends crept round under the light bar and nothing on the floor moved. Now they lean out over the floor before the stage and sweep it (since 22 Dec 2026 over a patch of the
  dance floor, below), and each head carries a `SpotLight3D` (no shadow, its colour the beam's) that lays a moving pool of colour on the floor and the dancers.
  `PartyRules.FloorSpot` is where a beam lands; `--furconstage` reads
  `FurconStage.BeamOnFloor` (every spot past the stage's front, each moves over 1.2 m in a sweep of 1.8 s). Picture: `--furconstage --furconphoto --pscene party --ptwice`.
- **Music** (note 2, "the sound is too far on the scene"): the speaker stood at the puppet booth's place at the back of the deck with a boombox's falloff (full within 3 m,
  a quarter at 12 m). It now plays from over the DJ booth (`FurconStage.MusicFrom`; the stage's front edge in a plan without a booth) at full volume within half the
  room's diagonal (`MusicFull`, 12.5 m in the real ballroom), heard to twice that plus 20 m; walls still muffle it outside (`Hearing`). `Music(point)` offers the dance
  anywhere in the ballroom, whatever the distance to the speaker.
- **Dance floor** (note 3, "could be bigger and occupy all the place"): was 9 x 4.6 m in the real 22.5 x 11.1 m ballroom. `ConBallroom` now places the DJ booth and
  speakers first, beside the stage (its own wall, else the walls next to it, as near its end as they fit), then the floor as the biggest rectangle in the room less a
  1.2 m ring along the walls (`DanceRing`: the benches and a way past them), 0.6 m off every piece and off the doors' clearances; it may cover the stage's apron (paint on the
  floor: the contest's dancer has it all the same). Real hotel: 16.6 x 8.7 m, 76 % of the floor off the stage and its apron. The apron had been 4 m wide for a stage
  on the back wall (`fx != 0` with `sin(pi)` = 1e-16): now by the turns. `ConRules` 6. `--furconinside` fails under 50 % or with the booth past the floor's middle.
- **Dancers' facing** (note 4, "people look in weird directions when dancing"): a dancing bot never set `FaceYaw`, so it kept the way it had walked in. `FurconBrain.Dance`
  faces the stage's middle (the floor's in a plan without a stage) with a seeded turn of up to 14 degrees (`FurconBotRules.DanceTurn`); the body turns by
  `SquareToView`, its `Rotation` replicates. `--furconbots`: every dancer within 40 degrees; `tools/furconbotsnetcheck.sh`: the remote copies of the bots standing before
  the stage face it on the client. The player's own dancer keeps the facing they give it (third person: where they last walked).
- **Exit signs** (note 7, "you should put exit signs to indicate the closed exit", read as the nearest exit): `ConExitSigns` hangs the green running man
  (`FurnitureType.ExitSign`, the cinema's piece, already in the model viewer) over every street door inside and, in each public room of the ground floor (lobby, corridors,
  ballroom, dining, bar, den, lounge, conference), over the doorway that is the fewest rooms from a street door: following them leads out. Placed last, on the wall over
  the doorway, they take no floor. No door of the plan is shut: a street door the plan does not open is left out of the building (see "Street doors"), so there is no
  shut exit to mark; upper floors have none (nothing of the programme is there). `--furconinside` fails on a street door or a public room without one.
- **Doors to the rooms** (playtest of 22 Dec 2026, note 7): every doorway of the hotel has a leaf that shuts by itself, and a room behind shut doors is not drawn; the ballroom
  has the same self-closing pairs, not held open. See `terrain/room-doors`.

## The stage, playtest of 22 Dec 2026 (session `20261222_224656`)

- **The puppets** (note 8, "I see no puppet"): the show ran, its booth stood 0.8 m behind the ballroom's wall. A furniture piece's `W` and `D` are its **own** width and depth
  whichever way it is turned; `StageGeo.Of`, `ConBallroom` (the apron) and `ConPlaces` (the stage's front) swapped them for a stage turned 1 or 3, as the real hotel's is (every
  hotel the checks plan from a box has it at the back wall). The light bar, the sign-up stand, the spotlight and `OnStage` were off with it. `ConRules` 8: stored plans are planned again.
  Checks: `--furconinside` (every mesh of the stage node in the room, the booth on the deck) and `--furconstage` (in sight before, during, after, and for a room built in the
  middle of the show) both use `InteriorGenerator.BallroomAlone`, a ballroom of the real one's size with its stage at the end; pictures with `--furconphoto --pturned`.
- **The lights** (note 1, "light spot go through walls"): a head swung a radian either way whatever stood there, its cone had one fixed length and its light went 2 m past that, without
  a shadow: at the ends of a sweep all three went out through the side walls. `PartyRules.Patch` is now the part of the dance floor a head reaches, less what its pool spreads, and
  `FloorSpot` moves inside it (same tempo). `LightPool.Of` is the exact ellipse a round beam lays on the floor: the cone is one unit mesh whose node is **sheared** so that its foot is
  that ellipse, flat on the floor (nothing rebuilt), the `SpotLight3D` has the same half angle and ends 1 m past the pool's far edge (inside the slab, not in the room below), its
  energy making up for the nearer end. The contest's spotlight is 15 degrees instead of 24 and ends at the floor behind the dancer. Checks: `FurconStageTests` (a minute of
  every pool on the floor), `--furconstage` (`FurconStage.Leaks`: foot, light and range read off the nodes, stage turned 2 and 3).
- **The song** (note 6, "bots dance too soon, there isn't any song at all; when the contest starts we are at the end of the song"): each client counted one endless loop of the rat beat
  from the shared clock's zero, so a turn began wherever the loop was. The server now says which CD plays since when (`StageMusic`, pure; `FurconService.Music.cs`, once a second) and
  tells every peer on change and one that loads later (`TellSong(cd, start)`): at a party songs follow one another, a contest turn starts one **from its beginning at the turn's
  start** and it lasts the turn and the changeover (`StageMusic.Shortest`, 49 s), otherwise the room is silent. `FurconService.QueueSong(cdId)` puts a CD of the library next (five wait at most).
  A bot dances only while `SongId >= 0`, and its dance errand ends with the party: the early dancers were the party's, still on theirs. Checks: `FurconStageTests`, `--furconstage`
  (each turn), `--furconbots` (nobody dances in silence), `tools/furconstagenetcheck.sh` (each turn on both clients; scene `party`: a client that joins in the middle of a song).
- **The radio at the front** (note 4): nothing stood there. The hotel is a restaurant in the venue data (its sign is over the door), so `VenueMusic.AtDoor` hung a live station over its street
  door; the log has `listening to SRF 1` each time the player was in front of it. No room of the convention plays one, so a door of a convention building has none now (`DoorSpot.Landmark`).
- **Frame time** (21.4 ms of GPU on average against 7.6 ms in session `20261218_001527`): not the lights. The slow part is the first 690 s, the player hovering outside the hotel with
  the same draws and triangles while the GPU time swung between 18 and 60 ms (something else had the card); in the ballroom with the party on it was 8.4-9.3 ms, the same place without
  the party 7.1 ms, the party before the spotlights 6.0-7.7 ms. The whole party costs 1-3 ms. The four lights alone, on and off in turns in one room (`--furconstage --furconphoto
  --pscene party --plightcost`): 4.01 against 3.86 ms at 1280 x 720.

## A song from the DJ, playtest of 22 Dec 2026 (note 5)

"I would like to be able to suggest songs with a mini game to decide if the DJ will play it or not."

- **Ask**: at a dance party (never while the contest or the puppet show is on: no prompt then) E at the booth opens the songs in `Ui/SidePicker`, E on one asks. The list is the
  shared CD library as every radio has it, less what is under 49 s (`FurconService.Askable`), "on now" and "waiting" marked; a player's own CDs are not in it.
- **Play for it** (`FurconDj`, `SongAudition`): about ten seconds at the song's tempo, four counts in, then a paw on each beat with gaps, coming round on a record to the needle; Use or
  jump on each. The song asked for is in the DJ's headphones (below), from a bar about a third in.
  Windows and points are the Guggenmusik's (`GuggenRules`), 55 % is enough. Esc / B or walking off is a no.
- **The server decides** (`FurconService.Songs.cs`, `SongRules`, pure): in the ballroom before the booth, a party on, no contest or show, the CD known and not on or waiting, one audition and
  one waiting song a player, three asked songs waiting at most, 45 s after a no and 180 s after a yes. It draws the seed, keeps the start, grades the taps itself, and refuses what no hand
  played: sent before the song could be through or long after, out of order, two within 50 ms, every paw off by the same millisecond. A program that jitters its taps still passes.
  Good enough but overtaken (the contest opened meanwhile) costs no wait.
- **The DJ's headphones** (playtest of 23 Dec 2026: "i didn't understood why it put the music fully instead may be you should maybe make im visually giving me his headphone"): he wears a pair
  (`FurconPhones`), and while someone plays for a song they have it on: lifted off his head, held out over the decks, over to theirs in `SongRules.Handover` (1 s, "Here, take my headphones. Tap
  along!"), and back the same way at the end, on giving up, walking off, a knock-down or a lost line. In first person and VR they come at one's face and are then drawn where one's own head is
  (mirrors, others), out of the eye's way.
  - **One pair, one wearer**: `FurconService.PhonesWearer` is whoever's audition runs (a bot's id is negative), told by `TellPhones(peer)` on a change and to a peer that loads later (protocol 122).
    Another player is told to wait ("Someone has my headphones on. You're next!", no wait added); a visitor gets them from a bot, whose audition just ends. `TakeBack`, once a second and at each
    ask, ends an audition whose player is gone, down, off the booth or 15 s late, at the price of giving up.
  - **The beat does not move**: the first count comes after the handover and the song in the headphones starts as much earlier, so taps are still seconds from the first count. The answer reaches the
    server a second later than before, inside `Late`; what is sent before the song could be through is refused as ever.
  - **It sounds like headphones**: only this player hears it, at a radio's middling level with no distance law (`Loud`; before, a 60 m full-volume zone at the ear clamped it to the loudest there
    is). The room's own song plays on, untouched, `RadioSpeaker.Under` them: about 20 dB down and cut at 600 Hz. The engine's distance filter does nothing within the full-volume zone, so
    `Muffle` shrinks the zone to just short of the ears. Both ease over 0.45 s, on and off. The panel says "In the DJ's headphones: only you hear it".
  - **They fit any head** (`Avatar/HeadsetFit`): measured once a look on its mesh at rest: the cups over the ears or a suit's cheeks, the band as high as what stands in its plane, leaned back until
    nothing tall is in the way, so before it are a suit's ears and over it a hat's brim. Two meshes in three nodes, placed and scaled, never rebuilt; in the viewer under Furcon, "Headphones" and
    "Headphones worn".
- **An admin at the music** (the events page, below): while it is stopped the DJ takes no song ("The music is off for now. Ask me when it's back!") and no bot goes to ask
  (`ErrandContext.MusicOff`); a song on that is skipped or stopped leaves the asked list at once (`SongStep`), so whoever asked may ask again. Those still waiting keep their turn.
- **Heard by all**: a yes goes to `QueueSong` (above, "The stage"): it plays from its beginning when the song on ends. `TellRequests(cds, names)` tells every peer, and one that loads later, whose
  songs are on or waiting; the room reads "Now playing ..., asked for by ..." and the DJ (`FurconHost.Dj`, a raccoon who nods to the beat) says whose it is.
- **RPCs**: `AskSongRpc(cd)`, `SongTapsRpc(taps)` (any peer), `TellAudition(cd, seed)`, `TellDj(peer, yes, line, wait)` (a yes to all, a no to the asker), `TellRequests`, `TellPhones(peer)`.
- **Bots**: the errand `BotErrandKind.Song` (about one in thirty at a party) goes through `ServeSongAsk` / `ServeSongTaps`; one bot in 15 minutes, only while nobody's asked song waits and nobody plays. It has the headphones on meanwhile, as a visitor.
- **Use** of the held item is held back by `FootPlayer.GameBusy` (`HandsTaken`), not by `ItemController.ActivePlayer` returning null: that falls back to the camera's own player, so a "takes Use" game still used the item.
- **Checks**: `FurconSongTests` (tier 0), `--furconsongs` (real input; windowed it keeps pictures), `tools/furconhostnetcheck.sh` scene `dj` (forged and rushed answers refused; B, and C who joins late,
  have the song in the speaker at the shared clock's second; B sees the headphones on A and not on the DJ, C comes in while B has them on and sees that).

## The events page (playtest of 22 Dec 2026, note 3: "you should add a dashboard as an admin to manage events")

- **Where**: Esc / Start, **Events** (`Ui/EventsScreen`), shown when `Permissions.AdminTools` (alone offline, or a server's admin, never in a match); `/event` alone opens it too.
  No new key; keyboard, pad and VR laser as on every page. It closes when the rights go. `/event list | start | end <contest|show|party|fireworks> | next | normal | go | turn |
  song skip|stop|play|queue <CD> [confirm]` does the same from the chat and the server's console.
- **What it does**: starts and ends the four events (dance contest, puppet show, party, fireworks), skips to the ballroom's next one, closes the contest's sign-ups, ends a turn, skips / stops /
  queues songs (`QueueSong`), goes back to the programme, starts and stops any occasion (`OccasionManager.RunCommand`, as `/occasion`), and teleports to a place (`/go`: a room by the square
  before the hotel or the hostel's terrace). The rest of the day's programme (meals, walks, the den) is listed with its state and how many are there, not controlled.
- **Overrides** (`FurconOverrides`, pure): laid over the programme's `NowIndex` in `FurconService.Overlaid`, so `State` already holds them when it is sent and everything that reads it (stage,
  music, HUD, bots) follows with no wire of its own. The programme, the sky clock and the shared clock are never touched. One event by hand at a time; it leads, and the programme's own in
  the ballroom waits for it. It ends by an admin's word, after 30 real minutes (`ForcedSeconds`), or when the programme reaches the same event, which then takes over. An event of the
  programme ended by hand stays ended until its hours are over; the next sky day has it again. **Back to the programme** clears everything, except the song queue.
  Nothing is saved: a restarted server keeps to the programme.
- **No prizes out of time**: an extra contest round shows its places but gives no Batzen, no rosette and does not use up the programme's one entry; an extra show gives no stamp, extra
  fireworks no watcher's credit (`FestivalService.HandShow`; the closing evening's own show takes over from one started by hand). Entrants are told.
- **Asked first** (`EventRules.Question`, decided by the server): a round with entrants, three or more other visitors in the ballroom, stopping an occasion. The people in the room and
  the entrants get a line, never the admin who did it. A round thrown away gives its entrants their entry back.
- **Security**: `AskEventRpc` / `AskBoardRpc` check the sender with `ChatManager.IsAdminPeer` (`FurconService.IsAdmin`), the act's range, the argument, the id's length, the festivals'
  ten requests a second; a refusal is logged. The board goes only to an admin who asks (once a second while the page is up).
- **Fireworks** already in the air stop with the show (`Fireworks.Cancelled`).
- **Enter in menus**: Godot leaves a button's Enter unhandled, so the chat opened behind the pause menu and took the focus before the release. `ChatUi` ignores it while a menu is up.
- Checks: `FurconOverridesTests`; `--furcondashboard` (quick: every button by focus and Enter; `--dashshot <name>` windowed for pictures in `test_output/dashboard`);
  `tools/furcondashboardnetcheck.sh` (net: a plain client's forged requests refused, what the admin does seen by it, rights taken away); `--furconbots` (the crowd comes and goes).

## Dancing yourself (playtest of 23 Dec 2026, note 3: "i can't dance when music is playing")

- **What was wrong**: indoors E danced only to the chess type beat (the church's rule), so the hint was there with one song and gone with the next, and `DanceAllowed` ended the dance.
- **The rule** (`FootPlayer.DanceMusic.cs`, one for the prompt, E and `DanceAllowed`): outdoors any music heard; indoors any music in a room with a dance floor
  (`InteriorManager.OnDanceFloor`: a `FurnitureType.DanceFloor` on that storey in the room the feet are in: the ballroom, a club), the chess type beat alone in every other room.
  A door, the DJ, the stage or a seat in reach keeps E (`InteriorManager.Offers`). An item in the hand is no matter, as outdoors.
- **Between two songs** the beat is gone for up to a second (the server says the next one once a second): the dance eases out of its last step and into the new song, `DanceId` stays.
- The DJ's headphones (`FurconDj.Phones`) are no `RadioManager` music: an audition neither starts nor feeds a dance.
- Check: `--furcondance` (quick). `--furcondance speed`, windowed: what singing and the phone cost a frame.
