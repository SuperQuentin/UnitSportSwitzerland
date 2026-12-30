# Village dressing (#2267, Street life S10)

Villages read as villages from the lane: gardens, frontages, woodpiles, farmyards and the church square, laid per tile in the
chunk build from the tile's own buildings, doors and roads.

## Where it runs

- `src/Terrain/Village/`: `VillageSense` (settlement from S1's class, region), `VillagePlan` (the pure plan), `VillagePieces` (meshes and
  collision boxes), `VillageBuilder` (the chunk build's call, the canton lookup, the farms' tractors), `VillageShowcase` (model
  viewer, category "Village"), `VillageSurvey` (`--villagesurvey`).
- `TileDressing` (`src/Terrain/TileDressing.cs`, #2676) plans, collides and draws it, with the vineyards, for both ground
  pipelines: `ChunkManager.StartBuild` after the doors are known (`doors`, or the collision build's `linkDoors`), and an earth
  leaf's stand-in (see "On the earth world"). The mesh is cut into 4 x 4 cells of 250 m (by where each piece stands), each its own `ChunkNode.SetVillage`
  instance with the prop material, drawn to `VillageBuilder.DrawToM` (300 m) plus the cell's half diagonal from its middle;
  near field only (stride <= `MaxHoleStride`). One tile-wide instance does not work: Godot measures a visibility range to the
  instance's middle, up to 700 m from a piece at the tile's edge, so the first cut drew nothing near a tile's corner. The solid pieces' faces join `siteFaces`, so a
  collision build makes them wherever it runs: the dedicated server's round bots too (`bots/server-collision`).
- A pure function of the tile (buildings, their plan boxes from `BuildingTypes`, the main doors, the road tile, the drawn ground,
  the canton): every peer lays the same pieces, no new format and no region rebuild. It is not baked into tiles because it
  follows the doors, which are themselves computed at runtime.
- The realistic styles draw hedges, stone walls, garden trees and patches their own way (#2885, `styles/realistic-plants`).
- `--novillage` turns it off (before/after shots, frame-time comparisons).

## On the earth world (#2676)

- `LeafStand.Make` plans it on the leaf's stand-in tile with the leaf's collision, on every peer alike; `EarthWorld.Furnish`
  draws that same plan (`LeafStand.Dressing`). Its faces go with the ground (`SiteFaces`), both ways round: a patch collides
  front faces only, a flat tile's road cells both.
- **The leaf's own ground only** (`Leaves/TileArea`): a leaf is a ~610 m quad inside its 1 km stand-in square, and past it the
  grid is a filled-in copy of the edge's heights where the next leaf lays its own pieces. Every "inside the tile" test of the
  plan asks `VillageInput.Area`; an LV95 tile's is the whole square, as before.
- **Paths lie on the leaf's drawn mesh** (`Leaves/LeafSurface`, #2570's rule): `EarthWorld.Furnish` hands `TileDressing.Draw` the
  drawn vertices' own triangles. Not the stand-in grid with a road blend, as on a flat tile: that grid is the walked ground,
  resampled and quantised, its roads blended in already.
- `tools/earthdresscheck.sh` (stops `village`, `vineyard`): the server and a client meet the planned solid faces with rays from
  their fronts, and must print the same hash of the plan. Dec 25 2026: Chéserex 592 of 592 faces on the server and 598 of 598
  on the client, the Corniche 115 of 115 and 125 of 125. `DRESSTIME=1000` on a machine under load.
- **Frame time** (Dec 24 2026, Chéserex from 14 m up, 1600x900, High, before/after launches): GPU 4.1 ms both, 607 draws
  before and 595 after, 15.60 M primitives before and 15.64 M after, median frame 12.5 and 12.1 ms on a busy machine (noise).
- **Where it lies**: the canton is the leaf's one canton (`BuildingPlace.TileCanton`, #2697: most of its buildings'; with no
  building, by its anchor), region and the communes' flags go by the LV95 tile the leaf's anchor lies in
  (`TileArea.PlaceOf`), never by the stand-in's name, and the region's ground height is taken above sea level (a leaf's heights
  stand on the ellipsoid, ~50 m more).
- **Swiss places only**: a tile whose rules profile has another street look (Ontario, which exists on leaves alone) is left bare.
- The village ground (`street-ground`, `VillageGround.OnLeaf`) is remapped on the leaf's own lattice (`LeafStand.Cover`), what
  the ground is drawn and asked with. The globe's far leaves keep the raw cover.

## The settlement (S1's class, #2285)

`VillageSense.Of(map, at)` reads S1's `SettlementMap` (`docs/notes/world/settlement-class.md`). The map's 25 m cells are far
finer than a village, so it votes over the 7 x 7 cells round the point (175 m), not the one cell:

- **town**: at least 4 cells of city residential, centre or old town, and more than half the window's built cells
  (open country left out). Nothing is laid.
- **village**: else, from 3 cells of village, mountain village, suburb or town. Suburbs count as villages: their villas have
  the hedges and fences.
- **open**: else (hamlets and fields).

Open and village differ only in the church square (villages only) and bridge flagpoles (#2278). So the one change a player sees
at an edge is town against the rest, and the vote keeps it from flipping house by house. Measured against the old count
(±300 m, 420 buildings) on D: tiles:
- Geneva's and Lausanne's houses in the centre and old town were "village" by count and are town now;
- Riddes' villa quarter (suburb) stays dressed;
- Jussy and La Tzoumaz's chalets (the `ovronnaz-chalets` spot) are unchanged;
- part of 2508_1143, a residential core S1 classes as city residential, is now left alone.

Only houses, farm buildings and churches are dressed: a town's blocks of flats never get a garden, whatever the class says. So a
villa suburb reads as a village and gets hedges and fences, which is what a Swiss villa suburb has. On the 626 D: tiles most
building tiles read as village; a city centre reads as town.

## Regions

`VillageSense.RegionOf(canton, tile, ground)`:

- Valais: VS.
- Jura: JU and NE; also VD, BE, SO, BL and AG north-west of a line from Vallorbe to Aarau and above 650 m (so the Plateau towns
  at the Jura's foot stay Plateau).
- Plateau: everything else.

- Mountain (#2283, S11): outside the Jura, wherever `RegionalLooks.MountainVillage` dresses the buildings as chalets or
  Ticino stone (the same stand-in, so the two agree; Riddes on the valley floor stays Valais, Isérables and La Tzoumaz are
  Mountain). `--no-mountain` turns it off.

What the region changes:

- the frontage mix (`FrontKind`): no picket fences or railings on walls in the Valais (dry-stone walls, larch rail fences,
  some hedges), dry-stone walls first in the Jura, hedges and pickets first on the Plateau;
- the woodpile share (Valais 60 %, Jura 45 %, Plateau 30 %);
- a farm's frontage: rail fences on the Plateau, the region's mix elsewhere.

## The plan, per house

1. **Frontage.**
   - The fence line is found by sphere-tracing from the main door outward until the carriageway's edge is 1.6 m away
     (`FenceToRoad`).
   - None if the door is under 2.5 m from the edge (a house at the street), or no edge comes within 25 m.
   - The line turns to the street's own direction where that is close to the door's facade.
   - It runs each way from a gate gap (1.2 m; 3.5 m for a farm yard) and stops at:
     - the plot's edge: the Voronoi midpoint to the next house, sheds and garages having no plot;
     - another building's box;
     - the carriageway;
     - the tile's edge;
     - 14 m.
   - Every other door whose way straight out crosses the run gets a gate too (#3267): a second door of the house, a neighbour's
     (`Crossings`; a stretch under 1 m beside a gate is left out). Before, the fence ran across them.
   - It is cut into pieces of at most 2.5 m (hedges and walls 4 m), each standing on its own ground.
   - The type is by region and the building's hash; 10-15 % of houses have none.
2. **Garden**, on free (1 m from buildings, 3 m from the carriageway), level (0.7 m), in-plot spots beside and behind the house:
   - a 3 x 4.5 m vegetable patch (45 %);
   - one to three fruit trees (60 %);
   - a laundry line (20 %).
3. **Walls.**
   - A woodpile against a side wall (the regional share).
   - A bench beside the door (30 %).
   - A flag beside the door (12 %): the Swiss flag, or the canton's for 40 % of them (`CantonFlags`, shared with the castles).
4. **Farm building:**
   - a tractor spot 7 m out from the barn door (55 %, see below), only where the ground under the tractor rises at most
     `PropSlope` (15 %, #2532): the tractor is not tilted to the ground, so on a bank it hung with its downhill wheels in the
     air (Epesses). On the audit's tiles 26 tractors became 19; the dormant fleet loses the same spots;
   - the yard's frontage;
   - three to six round bales along a side wall, wrapped or straw, a third standing on end;
   - a woodpile against the house end;
   - sometimes a flag.
5. **Village church** (sacral, in a village): a granite trough fountain with its stock and spout 6-14 m out from the door, and a
   linden 7 m beside it. There is no fountain data in the pipeline, so this is the village's fountain; S6 (sidewalk clutter)
   skips fountains.

## Mountain villages (#2283, S11)

- Frontages: dry-stone walls 30 %, larch rail fences 45 %, hedges 5 %, none 20 %; stone walls in Valais grey.
- Woodpiles on 75 % of houses, along the side wall's whole depth (less 0.8 m, up to 7 m), 1.95 m high and 0.6 m deep
  (`WoodTall`, variant bit 4): the winter's wood stacked under the eave.
- Granaries (farm buildings up to 50 m² in plan) stand bare: no tractor, bales or woodpile.
- `Alleys`: on every stretch of the road tile inside the village (the settlement stand-in at its middle):
  - a footpath (`Path`) climbing 15 % or more gets `Steps`: treads of about 32 cm as wide as the path, set into it: each
    tread level with the ramp at its back edge, so the first riser starts on the path below and the last tread meets the path
    above flush; treads and risers only, never a box (4 triangles a step), not collided;
  - a lane, minor road, track or path at least 2 m long gets a `RetainingWall` on a side where the drawn ground 2.2 m past
    the edge is 1 m or more below the road (a parapet from the low ground to 0.5 m over the road) or 1.6 m past it is 1 m or
    more above (the bank's face from the road up to the ground behind, at most 2.5 m), 0.3 m off the edge, collided (boxes a
    metre long, stepped up its grade).
  - The wall climbs with its stretch (`WallVariant`: height and rise) and is cut to its longest run whose centreline keeps
    `WallClear` (0.28 m) from every street's **and footpath's** edge (`RoadReach(paths: true)`), 1.5 m at least. The first
    alley shot had level boxes along steep stretches and a lane's wall across a footpath branching off it: they read as
    blocks dropped on the path.
  - Dry stone like a house's rubble plinth: staggered courses of stones 0.5-0.9 m long, each its own shade, over dark joints,
    on both faces (a parapet shows its back from below), a sloped cap.
- Isérables (2585_1112): 338 step stretches, 864 wall stretches, 130 k vertices, plan 22 ms; La Tzoumaz 272 and 460;
  2584_1110, La Tzoumaz's centre (first noted as Ovronnaz), 239 and 368 (plan 117 ms: the slowest tile).

## Plot edges along the streets (#2461, S23)

S10's frontage (above) is laid from a house's main door, so a house whose door is off the street, one set back more than
`FrontReach`, and every block of flats (not a candidate) left village roads running straight into lawn (audit round 2 at
Chéserex, Bretigny and Jussy). `VillagePlan.Edges` (`VillagePlan.Edges.cs`) walks the streets instead, after the houses, farms,
squares and mountain alleys:

- Streets: major, road, minor and lane, not tracks, paths, bridges or tunnels. Each side is sampled every 0.5 m on the line
  1.6 m past the street's outer edge (`FenceToRoad`: the mown verge), the same line S10's frontage stands on.
- A sample belongs to a plot when the nearest main building on its side of the street (by its middle; the nearest overall
  was often the house across the street, which left most of the audit spots bare) is a house, a block of flats, or an
  unmatched building (`Other`, 60-400 m², nearly always a house in a village); its box within 30 m (`EdgeOwnerReach`), no
  street between, and its front at least `FrontMin` back from the line (a house at the street has none). Nothing in a town (the settlement vote), over another street's edge (junctions,
  the inside of a bend), within `BuildingClear` of a building, or within 1.3 m of a frontage already laid (S10's pieces and gate
  posts, mountain retaining walls, the pass's own earlier runs). A run goes on from the previous piece of its street side
  (a bend is many short pieces: without that each piece's own cover cut the next one's start, a dashed hedge). A building
  is near by its box first, then by its own footprint triangles (an L-shaped block's box fills the lawn in its open corner);
  a building with no plot is boxed by `VillageInput.Shapes`, the chunk build's oriented boxes, never its axis-aligned bounds.
- Runs of one plot get that plot's own frontage: the kind and colour S10 gives the house (same hash), so they meet; the
  region's 10-25 % of plots with none stay open. Runs under 1 m are dropped.
- Gaps: every door of the tile (`VillageInput.Doors`, the chunk build's doors) whose way out reaches the line within
  `FrontReach` leaves a gap there: `Gate` for a person's door, `YardGate` for a vehicle door. Gate posts stand where a run
  reaches a gap (square to the street); a house's gate gets a letterbox beside it (70 %, `Letterbox`, collided post).
- Drives and paths (`Drive`, not collided): an unlinked garage's or barn's door gets a 3 m drive, gravel or asphalt (45 %),
  straight out to the street's edge in pieces of at most 2 m, each on its own ground and climbing with it; a house's or a
  block's front door gets a 1.2 m gravel path. A garage with its own link (#558: a pavement or a stub road) keeps it.
- Farms get no plot edges: a yard stays open, and S10 already gives it its frontage.
- `--noplotedges` turns the pass off (before/after shots).

## Every door reaches its street (#2570, S31)

Audit round 4 found village houses rising from raw grass: S23 gives a way only to an unlinked garage's door and a house's main
door, straight out, so side doors, doors facing a yard or a footpath, every door of a block of flats and every barn's person
door opened onto lawn, and a house's front was lawn up to its wall. `VillagePlan.Ways.cs` adds, inside `Edges`, before the
street walk (so the runs leave the new ways a gate):

- **Forecourt:** a house's or a block's main door gets a gravel or asphalt (30 %) apron (`Drive` piece) 4 m along the facade
  and 2.2 m out (`ForecourtWidth`, `ForecourtDepth`), its path starting 0.4 m under its outer edge (`ForecourtOverlap`; the
  forecourt is drawn 2 cm higher, `DriveOver`, so the join is one surface with no seam or corner). Only on ground that falls at
  most 0.3 m across it (`ForecourtFall`: no wedge on a bank), off every building and the street (its middle too, #3305: a door in
  a 3 m lane has the forecourt's outer edge past it).
- **A way for every other door** (people's doors of houses, flats and farm buildings; in a town only where its ground is a bank
  steeper than `VillageGround.BankSlope`, which S28 leaves grass: Saillon's old village is a town by the vote): from 0.9 m out (past the
  stoop) straight out where that reaches a street's or a footpath's edge, else to the nearest point of one (`RoadReach` with
  paths, `Nearest`) within 10 m (`WayMax`). When that point lies more than 35° off straight out (`LandingTurnDeg`) the way first
  leaves the door square, a 1.5 m landing (`Landing`, drawn over the turn), then turns: a way never sets off sideways along the
  facade from beside the stoop (the review's Saillon #193, whose flight read as starting at the house's corner). Where a wall
  or a fence leaves no room for the landing, the way goes straight to the edge. A forecourt's path leaves it square, under it,
  from its front or from the end the edge lies toward, and turns more than 10° (`CourtTurnDeg`) only at a landing's end (the
  landing drawn between the two, `DriveMid`), so
  path and forecourt never meet at an angle. A main door's forecourt is laid even when no way reaches a street from it (a
  yard's door: an apron, not lawn to the sill). Never turning
  back into its own house (its direction at most a little behind the door's), 0.4 m clear of every
  building, crossing no frontage laid already. A 1.2 m path in pieces of at most 2 m, each on its own ground; a piece climbing
  `StepsGrade` (15 %) or more is stone steps (`Steps` with `StepsRamp`), from the highest ground across the flight at either end
  (no ramp under a bank falling across it). Where it crosses the plot edges' line it adds a gate gap.
- **An estate block's stairwells** get slab paths of their own, in towns too, before these ways (`EstateWays`, `terrain/estate-entrances`).
- **On the ground, not on slabs** (the review): every `Drive` piece (S23's drives and paths too) is drawn as a lattice of at most
  1 m cells 5 cm over the drawn ground at each point (`VillagePieces.Draped`, `Geo.Ground`: the stride-1 mesh's own triangles
  with the road blend at the mesh's clearance, `FloorLift.Walk.Surface`), with a 20 cm kerb down into it, so a
  cross-fall or a dip shows no thick side. A forecourt instead is level, as one is built (`Pad`): 7 cm over the highest
  ground under it, with a stone retaining kerb down into the ground on every side, as tall as the ground falls there (the
  review's Epesses courtyard drops under its forecourt: a deliberate kerb, not a slab's side). A door's steps drawn on the ground are stone blocks (`SteppedBlocks`): each tread
  stays 4 cm over the ground under its whole width (raised where the bank bulges, never below the tread under it), its riser and
  cheeks going down into the ground. The model viewer and the collision targets have no ground: they draw the flat slab.
  A door farther than 10 m from any street or footpath keeps its lawn: most such doors face a back garden.
- **Door steps collide as their ramp** (a quad along the treads' noses, `Geo.Surface`), on the server too (site faces): a
  walker climbs them, a car rolls over them. A footpath's steps (S11) still do not collide (their path's ramp is the ground).
- **Returns:** a plot-edge run that stops in the grass (not against a building, a gate, a way or another run) closes its
  front yard back to its own house in the same frontage: square to the street as far in as the house's front (at most 14 m,
  `ReturnMax`), then along the house's front line to its wall (at most 20 m, `ReturnAlong`); a leg is laid only where its line is
  clear of other buildings, streets, the doors' ways and the gates. Collided like every frontage. Every collision box
  (`Geo.Solid`) has no bottom face since the review: each reaches the ground or below it, so nothing meets it from underneath.
- **Bots:** nothing new to use. Ways and forecourts are flat (not collided); door steps are a ramp a bot's `WalkControls`
  climbs like the ground; the returns are frontage, walked round like S23's (`bots/bot-capability-map`, village dressing row).
- `--nodoorways` turns S31 off (before/after shots; S23 as it was).

## Tractors

`DormantVehicles.Farms` is the fleet's farm provider:

- It runs on tiles with a farm building outside towns (`VillageBuilder.HasFarm`).
- It reads the grid and computes the farm buildings' own footprints (the same main door `ComputeDoors` gives the chunk build),
  then parks a farm tractor of the catalogue at the plan's `Tractor` spot, facing the barn.
- The slot is named `farm{E}_{N}_{index}`, ordinal 0.
- It is woken, driven and collided like any dormant vehicle.

## Collision

Boxes where a player walks or drives into them:

- fences, hedges, walls, gate posts;
- woodpiles, bales;
- the fountain and its stock;
- benches, fruit-tree trunks, the linden's trunk, laundry posts.

A door's steps (#2570) collide as their ramp. Not collided: vegetable patches and flags (walked through), drives, paths and
forecourts (flat on the ground), a footpath's steps. The faces go through `ChunkNode.SplitByCell` like a site's shell.

## Cost (626 D: tiles, `--villagesurvey`)

- Pieces: 276k on 581 tiles. Hedges 52k, pickets 52k, fruit trees 36k, rail fences 28k, gates 26k.
- Plan: 39 ms a tile on a worker thread. The doors are the chunk build's own and are not counted.
- Draw: 11 ms.
- The densest villa-suburb tiles are worst: about 200k vertices and 32k collision triangles, plan 60 ms, draw 35 ms.
- First cut, before the doors were shared and the pieces trimmed: plan 111 ms (worst 762), 770k vertices worst.
- What made it cheap:
  - The road index lists a piece only in cells within 10 m of it.
  - The walk toward the street is sphere-traced (it used 0.25 m steps).
  - Pickets, rails and slats are quads, not boxes.
  - Fruit and beans are crossed quads.
  - The woodpile's log ends sit on a 0.34 m grid.

## Checks

- `VillageDressingTests` (unit): a village street's fences and gates, frontages stopping halfway, a house at the street, a town
  left alone, the church square, determinism, regions, which pieces collide.
- `--villagesurvey [--tiles ...] [--villagedump]`: real tiles, per tile and in all; the dump prints fountain, bale and tractor
  positions for cameras.
- Before/after shots: `--novillage`.
