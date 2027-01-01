# Street ground: setts, paving, covers and grates (#2276, street life S9)

All in the tile's road mesh and the road shader, built when the tile loads, never per frame.

- **Where old town is** (`StreetGround.OldTownCells`): S1's settlement class (#2252, #2296), the tile's `SettlementMap`
  (25 m cells), its `OldTown` cells with holes filled (a cell with 5 of 8 old-town neighbours, one pass: a square classed
  centre keeps its setts). `RoadMeshBuilder.Build(..., places:)` takes the map: the chunk build reads the tile's buildings
  for it just before the road mesh (the caching source keeps the decoded tile for the building stage, and the map is
  cached per tile), the earth frame's stand-in tile its own buildings. No map (fixtures, the bridge showcase, `--roadperf`):
  no old town. Narrow kerbed street metres that get setts, the old stand-in (100 m cells with 1500 m of narrow streets
  within 300 m) against S1:
  - Geneva 2500_1117 1698 -> 2819 m, 2499_1117 1429 -> 1278, 2499_1116 (Plainpalais) 1093 -> 316;
  - Lausanne 2538_1152 2473 -> 3834, 2537_1152 219 -> 1589;
  - Riddes 146 -> 0. Hermance (2507_1128) stays asphalt: S1 classes it a village, not a small old town (its old share
    and density fall short).
- **What a way gets** (`StreetGround.Of`): a Square way (at grade) paving stones; a narrow kerbed street in an old-town cell
  (at its middle point) setts; else asphalt as before. Junction caps the same from their class and centroid. Sidewalk tops
  get paving stones in an old town and on flush paving (`RoadStreetBuilder`: `Side.Paved`, area props by their first vertex).
- **Drawn by** `shaders/body/road.gdshaderinc`, uv2.x styles 10 (paving 0.6 x 0.4 m), 11 (setts 0.2 m), on world axes
  (`pattern_xz`, so also on the earth frame), running bond, a shade per stone, joints faded by `fwidth` before they alias.
- **Covers and grates** (`StreetFittings`): small quads 12 mm over the road, styles 12/13, pulled toward the eye like paint
  (`paint_depth_bias`), discarded once under 6 px. Kerbed streets at grade at least 3 m wide: a cover every 35-55 m in a
  lane (sides by turns, the middle under 5 m), a grate in the gutter of each side with a sidewalk every 18-28 m; nothing within
  4 m of a segment's end. Spacing from a hash of tile and segment index: the same on every build and peer. Counts per km²:
  Geneva 2500_1117 309 covers / 677 grates, Lausanne 2538_1152 272 / 697, Hermance 2507_1128 34 / 86.
- **Not used:** OSM `surface=sett|cobblestone|paving_stones` and `highway=pedestrian` areas. No `surface` tag reaches the
  Swiss tiles (`OsmOverlay.TagKeys`, `RoadSurface` is Paved/Natural/Unknown); they need RoadGen and a tile rebuild (a
  follow-up, `RoadAttrFlags2` has free bits).
- **Check:** model viewer `--modelsonly "street ground"` (old-town lanes, a town street, a square; `--modelslook 0,0,0,12`
  for a close look). Aimed shots: pick a cover or a sett lane's position from the tile with `StreetFittings.Append` /
  `StreetGround.Of` in a scratch console (both run without the engine) and stand a few metres short of it.

## Ground by settlement class (#2388, S17)

- **Village yards** (`VillageGround`, applied in `ChunkManager` right after the cover loads):
  - `CoverStage` paves open ground near every street whose urban density reaches `UrbanField.UrbanAt`, and village cores
    reach it.
  - Where S1's map says open country, hamlet, village or mountain village, that `TownPaving` becomes a yard within
    `YardM` (8 m) of a building: gravel, asphalt or grass, hashed per `PatchM` (14 m) LV95 square. Beyond, it becomes grass.
  - `CoverClass.Gravel` (46) is runtime-only.
  - **No paving on a bank** (#2532, S28): a village yard on ground steeper than `YardSlope` (15 %) is grass, and town paving
    steeper than `BankSlope` (25 %), in any place, is grass. The preprocessor paves the banks between a sloping street and the
    houses below it, and they read as grey wedges and slabs at the houses' feet (Saillon, Coinsins, La Tzoumaz). The slope is
    read on the tile's grid over two stored spacings (2 m on a full grid); a remap made from a coarse ring's grid is done
    again when the full grid comes (`Apply(..., grid)`), so the near rings judge the ground the player walks on.
  - **Gap:** the road blend's own cuts and fills are not in that slope. Reading them (a `FloorLift.Walk` per tile) moved
    only a few dozen points per spot and was left out; paving within a metre or two of a road's edge on its shoulder stays.
  - **One cover for a bank** (#3166, earth leaves): on a leaf the slope is the steeper of the bare and the walked ground (the
    blend's shoulders included, closing the gap above), and a town's paved areas, car parks and rest areas turn too, not
    only `TownPaving`. Ground under a road, kerb or sidewalk (`LeafRoadBlend.UnderRoad`) is never a bank. Kept paved: a
    door's foot and a strip along its facade between doors (`DoorFeet`, ±2.8 m), and a car park's or paved area's ground
    within `AccessM` (4 m) of a road. Decided per paved patch (4-connected): mostly steep, no bays, nothing kept, and at
    least `ClearBankPoints` (12) or beside unpaved ground, the patch is grass whole; else a clear bank in it (steep points,
    a one-point fringe opened, grown back one step over ground steeper than `BankEdge`·25 %) of at least 12 points. Then a
    paved point with grass on two opposite or three sides goes too, unless within `LoneDoorM` (2 m) of a door or a way in.
    Floods start only at steep points, so flat paving is never visited.
  - **`--bankcovercheck`** (quick tier): bank points, paved, alternating and single points, grass within 2 m of a door, and
    the cost: main's rule (`VillageGround.MainRule`) and this one run in turn on the same leaves. On 17 Lausanne and Renens
    leaves plus Onex (Dec 29): single points 222 → 97, grass at doors 6,678 → 0, +13.4 ms a leaf (Lausanne +16.6) on the
    loading threads, accepted over the 12 ms bar; about 6 ms door feet, 7 ms the patches.
  - **The cost cut** (#3454): a leaf's door feet are built only from the doors within reach of its rim (`GapM` + 2·`FootM` +
    `LoneDoorM` + 1 m round the lattice's box), the same cover by construction; `VillageGround.AllDoors` turns it off for the
    check, which compares the two point for point ("changed by the cost cuts", 0 on 19 leaves). The patches already ran only
    where a leaf has a steep point. On the 19 leaves (Dec 30, a busy PC: main's rule 30.6 against 27.1): +16.1 ms a leaf,
    about +14 scaled, Lausanne +19.0 (about +15.4 scaled); accepted.
- **The lawn edge** (#3454, earth leaves, `CoverEdges`): paving (`TownPaving`, `PavedArea`, car parks, rest areas) against a
  lawn (`Open`, `Park`, `Allotment`, `Cemetery`) is a line: neither side averages the other's colour into its vertices, so the
  mesh's interpolation alone fades them over one cell (~1.2 m). Every other pair (paving against gravel, a field, forest
  floor, rock, water) keeps the old average. Vertex colours only, no shader. On a leaf's rim only the neighbours along the
  rim count, which the leaf beside it has too, so the styles without jitter (Cartoon) draw a shared edge point alike: 8 of
  11,286 shared points differ (main's rule: 1,636), all beside one of the 282 points whose cover the per-leaf bank rule
  decided differently (none in the tiles' own cover). `--soft-paving-edge` draws the old average, for pictures in turn.
  `--bankcovercheck` lists where paving meets a park, a garden or grass in a town or village (25 m squares) and counts the
  seams; `--coverdump E,N;E,N` prints the tile's own and the drawn cover round a point. What reads as a wide fade in a
  picture is usually the bank rule's ragged grass patches (2-8 cells), each edge still one cell.
  - The copy is cached against the source's array, so the source's cache keeps the raw cover.
- **Town street forecourts** (`TerrainMeshBuilder.ForecourtM` 3 m, `ForecourtRise` 1:8):
  - on `RoadAttrFlags.Urban` streets the cut slope starts 3 m past the edge, and the reach grows by as much;
  - this ended the mounds against facades on hillside streets;
  - it is in the shared blend, so collision, the server and the floor lift all see it.
- **`--no-groundbyclass`** turns both off.
- **Earth leaves** (#2676): `VillageGround.OnLeaf` remaps a leaf's cover on its own lattice in `LeafStand.Make` (settlement and
  footprints from its stand-in, slopes from its bare ground, patches by the cube face's lattice so they run on across a leaf's
  edge); `EarthWorld` draws and answers `LeafStand.Cover`. **Gap:** the globe's far leaves keep the raw cover.

## OSM first (#2282)

- **What OSM says wins:** `StreetGround.Osm` reads the road record's `Paving` (overlay v10's `surface`, `tools/osm-overlay`):
  setts, paving or asphalt, before every stand-in (an old town's setts, an Engadin lane's setts, a square's paving). Asphalt
  even in an old town. Only for streets, lanes, ways, links and squares at grade: a motorway, a ramp, a bridge's deck and a
  tunnel keep their own. A sidewalk beside an OSM sett or paving street is paved too.
- **A pedestrian zone** (`RoadZone.Pedestrian`, OSM `highway=pedestrian`) with no surface is paving stones, unless the
  old town gives it setts.
- **A junction's cap** takes the OSM ground of an arm of its own class (`ArmGround`: the dominant arm, as its tint).
- **Older tiles** carry `Unknown` and draw as before. An Engadin lane OSM paves keeps no kerbs, but takes OSM's ground.
- **Not done:** OSM's pedestrian *areas* (`area=yes` polygons, `place=square`) are not matched to TLM lines; TLM's
  `Platz` lines stay the squares (paving).
- `--no-osm-surface` draws the stand-in alone (before/after shots).

## The town paving graded (#2673, S37)

- **Why:** the preprocessor's `TownPaving` lies on the raw terrain beside a street's level band. Measured headless on earth
  leaves, it swelled by 1-3 m (Renens 293 cm, Servette 192) and stood as bare banks at the band's edge (wedges, 2-2.8 m).
- **What:** `PavingGrade` (pure, `src/Terrain`, `PavingGradeTests`) on a lattice of walked heights.
  - A paved point with a facade within 6 m grades evenly from the nearest street's edge (its band height) to the facade's
    foot. The foot keeps its height: doors, steps and the buildings' feet do not move.
  - Open paving, with no facade that near, goes to the least-squares plane through the paved and road ground within 10 m,
    and no point moves more than 50 cm.
  - Two 3x3 passes take out the seams where the nearest source changes.
- **Where:** `LeafPaving.Grade` in `LeafCollision.Prepare`, on the bare vertices before `LeafStand.Make`. So the collision,
  the stand-in grid (doors, furniture, the village dressing, the street's people) and the drawn ground (`prepared.Bare`)
  all start from it, on the server and on every client.
  - A leaf reads 20 m (`MarginM`) of its eight neighbours' heights, cover and buildings from the leaf store, so two leaves
    grade a shared edge alike. Within 10 m of a leaf's edge lay 0-28 % of the humps, so fading toward the edge would have
    left too many of them.
  - A neighbour the store lacks, or one on another cube face, is missing ground: the grade fades out toward it (2 m held, 8 m fade).
- **Followers:** `prepared.PavingLift` (vertex to metres) moves the leaf's own trees, which carry the preprocessor's heights.
  Everything planned on the stand-in grid, and what is placed by a ray on the collision, follows by itself. `StadiumLeaves`
  and `TerminalGround` read the raw heights: a stadium or a terminal on graded paving is off by the move.
  - Parked cars (`DormantVehicles.PavingLift`, `EarthWorld.PavingAt`): a slot rises by `PavingGrade.SlotRise`, how far
    the highest ground under the car's box moved (the grade at its origin would leave a car on a hump 70 cm up); a goods
    vehicle by the lift at its origin. A tile whose leaf has not streamed in is filled again, ungraded after 30 tries.
  - Saved structures and placed objects: a save from before the grade follows it once on load under the earth frame
    (`pavingGraded` in the file): a structure rigidly by the most a grounded foot rose, an object by the grade under it.
    A patch left ungraded round them would make the grade depend on saves, which clients do not have.
    Before that one rewrite the untouched file is kept beside it as `<name>.json.pregrade` (`PavingSaves`, never overwritten;
    no copy, no move), and one log line says how many moved and the most any moved. With `--nopavinggrade` or in the flat
    world nothing moves and the file is not marked (`PavingSavesTests`).
- **Cover after:** `VillageGround.OnLeaf` (#2676) reads the graded slopes, so town paving still steeper than 25 % becomes a
  grass bank.
- **Flat frame:** not graded (the flat runtime goes at D3, #1500). The call would go where a flat tile's heights are
  dequantised, before `ComputeRoadBlend`.
- **Cost:** 100-190 ms a paved leaf on its worker. `[earth] leaves prepared:` in the log every 50 leaves gives the whole
  preparation and the grade's share.
- **Switch:** `--nopavinggrade` turns it off, every peer alike: the way back, and the "before" of a pair of pictures.
- **Left, later:** the facades' feet along the wall (smoothed between doors) and low walls on the banks over 25 %, never
  before a door. Most of the humps over 25 cm left after the grade are at feet.
