# Sidewalk clutter (#2297, S6 of #2250)

Benches, litter bins, Robidogs, bike racks with parked bikes, bollards at zebras, planters, poster columns
(Litfasssäulen), advertising pillars, grey utility cabinets and yellow post boxes. They stand on S1's kerb
slots (`world/kerb-slots`) by settlement class.

## Where

`StreetClutterPlan.Plan(roads, buildings, rawDoors, trees, swiss)`:

1. Builds its own `KerbSlots.FromTile(roads, SettlementMap.For(..), grid.Near)`.
2. Blocks every raw door (`BlockDoor`) and every street light's foot (0.7 m). A door with a glazed front
   (`VenueFront.Has`) also blocks its strip (`BlockFront`): 1.6 m deep along its span (`FrontDepth`, the shop's goods
   and window), a venue's 3.6 m deep and 2 m longer (`TerraceDepth`, `TerraceExtra`, its terrace).
3. Calls `StreetClutter.Place`.

It never takes from `StreetLightPlan`'s cached allocator, which is shared.

Pure on every peer: the doors are the ones from before `DoorWarden`, as for the lamps. It is cached per tile, like the lamps.

`StreetClutter.Place`:

- **Bollards first.** Each zebra (yellow bars side by side, found as the allocator finds them) gets two
  bollards at each end. They stand on the sidewalk 35 cm in from its edge, half a metre past the bars'
  sides, in town classes only (old town, centre, residential, suburb).
- **Then every kind in `Order`**, the bulkiest first, along the car streets (spacing `Spacing(kind, class)`)
  and on squares (`SquareSpacing`, benches, bins and planters in town).
- **Density.** A centre gets every kind. A residential quarter gets fewer, plus Robidogs. Suburbs and
  villages get a few. A mountain village gets a bench and a bin only. Hamlets and open country get nothing.
- **Old towns.** A chain narrower than 7 m whose middle is `OldTown` is a lane and gets nothing. An old
  town's wider streets are treated as a centre's.
- **Benches** (#2314) face the street with their back to the buildings, only where the kerb runs straight 2.4 m either
  side (`SlotRequest.Straight`), and block a circle past each end so no cabinet, post box or bin stands within about a metre; `Clear` 0.5 keeps the
  road tile's own props (pay machines, stop furniture) as far off. Decals (posters, slots, seams) sit 1 cm off their face (`--zfightcheck "Sidewalk clutter"`).
- **At the back edge** (#2371): every kind but the zebras' bollards and the bike racks (`AtKerb`, in the kerb's
  furniture strip with the lamps and trees, bikes square to the kerb; corrals on parking bays are S3's) stands against the sidewalk's far edge
  (`FromBack(kind)`, its half-depth and a hand: a bench 0.4 m, a post box 0.25 m)
  facing the street, the walkway between it and the kerb. A bench's back is to the wall or the fence. Where there
  is no wall the back edge still holds. A village road with no sidewalk: the verge's outer side (`VergeBack` 1.6 m out).
  Squares keep `FromKerb`: a square has no back edge of its own. The lamps and street trees (S1, S5) stay at the kerb.
  Ground-floor windows of houses are not avoided: the plan has no window positions, only doors and fronts.
- **Room.** A bench needs about a 2.5 m sidewalk (1.3 m with a sitter's feet, `BenchReach`, and a 1.2 m walkway).
  A bike rack needs a 3 m one (0.8 m walkway). Small pieces fit on 2 m.

- **Off the road as drawn** (#3280): `KerbSlots` knows a street's plain width only, so where a transition widens it (a turn
  pocket, a merged median) or a core reaches further, a slot could lie on the asphalt: a Robidog stood on a lane in London. Every piece's
  foot (`StreetClutter.HalfSize`, 9 points) is asked against `RoadSurfaces` (RoadGen's own `CarriagewayIndex` and the
  crosswalks, yellow or white): 0.25 m off the road, 1 m off a crosswalk. A slot refused slides along the kerb, else is
  left out. On an earth leaf a piece also keeps 2 m inside the leaf (`EdgeClear`): a road just past the edge is the next leaf's, and
  the plan reads its own leaf only, so every peer places the same. A stand-in until the plan sees
  a margin of its neighbours' roads, as the paving grade already sees 20 m of their ground (#2673). A rack at the kerb and a zebra's bollards keep off the road alone; corrals stand in their bays.
- **Kinds left out in Ontario** (`StandsIn(kind, look)`, #3336): Robidogs, poster columns, advertising pillars and the zebras' bollards
  (its ladders keep the zebra's paint type). Bollards mapped in OSM (`barrier=bollard`) come with the road's own props and stay.
- **Ontario's own** (#3336): `Plan` and `Place` take the leaf's `StreetLook` (rules profile) and every `ClutterItem` carries it (`Look`).
  The post box is Canada Post's red one, standing on the ground and solid (`Solid(item)`), without logo or lettering; half the utility
  cabinets are the power company's green. Everything else is drawn as in Switzerland.
- **Count**: `--straycheck --leaves <store>` (`docs/notes/farming/cows.md`); `--clutteronroad` places as before.

Not placed here, because they exist already:

- stop shelters with their bench and bin (RoadGen `StopFurniture`, the slots already avoid stops);
- café tables, chairs, parasols and planters at venues (`VenueTerraces`);
- shop dressing at shop doors (`ShopDress`);
- fountains and village benches (`terrain/village-dressing`).

Bike corrals (#2374) are planned here too: after `Place`, `BikeCorrals.AddTo` puts two `BikeRack`s in every kerbside bay RoadGen
gave to bicycles (`ParkingBayKind.Bicycle`). They are drawn, collided and cached with the rest. `KerbSlots` keeps 3.3 m clear round
a corral (`CorralClear`). Rules: `tools/kerbside-parking`, section "Bike corrals".

## Drawing and cost

- One prop mesh per 125 m cell (`StreetClutterPlan.Build`, `VillagePieces.Geo`, the style kit's prop
  material), built once on the tile worker.
- `ChunkNode.SetStreetClutter` draws each cell to `LodPolicy.StreetClutterToM` past its middle and its half
  diagonal: VeryLow none, Low 140 m, default 200 m, High 260 m.
- Earth leaves plan it in `LeafStand.Make` and draw it in `EarthWorld.Furnish`.
- Nothing runs per frame.
- `--noclutter` turns it off for a before/after comparison. `--clutterlog` prints each tile's counts by
  kind and every piece's place (`[clutterat] kind E N frontX frontZ`).

## Collision

- Solid: benches, bins, racks, bollards, planters, columns, pillars and cabinets (`StreetClutter.Solid`).
  The Robidog and post box on their thin posts are passed through.
- Their boxes join the tile's site faces in `ChunkManager` (client path and server/link path) and
  `LeafStand.ExtraFaces`, so the server builds them round bots too.
- The collision matrix has them under `Street/` (`--collidecheck --targets Street/`).

## Bots and sitting

Walkers have no sit intent, and `ChairSeats` only seats node-based terrace pieces. So a baked bench is not
a seat yet, for players or bots. The follow-up is a seat registry for baked pieces (tile node plus local
seat spots, read by `ChairSeats.At`).

## Model viewer and tests

- `[Showcase("World", "Sidewalk clutter")]`, 16 entries (`StreetClutterShowcase`).
- `StreetClutterTests` (the rules on a synthetic street, linked with `StreetClutter.cs`): density by class,
  mountain villages, old-town lanes and squares, clearance, zebra bollards, determinism, and every piece
  drawing and colliding as declared.
