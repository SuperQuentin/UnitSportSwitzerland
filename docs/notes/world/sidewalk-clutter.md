# Sidewalk clutter (#2297, S6 of #2250)

Benches, litter bins, Robidogs, bike racks with parked bikes, bollards at zebras, planters, poster columns
(Litfasssäulen), advertising pillars, grey utility cabinets and yellow post boxes. They stand on S1's kerb
slots (`world/kerb-slots`) by settlement class.

## Where

`StreetClutterPlan.Plan(roads, buildings, rawDoors)`:

1. Builds its own `KerbSlots.FromTile(roads, SettlementMap.For(..), grid.Near)`.
2. Blocks every raw door (`BlockDoor`) and every street light's foot (0.7 m).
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
- **Room.** A bench needs about a 2.8 m sidewalk (0.6 m out from the kerb, 1.2 m walkway left). A bike rack
  needs a 3 m one (0.8 m walkway). Small pieces fit on 2 m.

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

- `[Showcase("World", "Sidewalk clutter")]`, 14 entries (`StreetClutterShowcase`).
- `StreetClutterTests` (the rules on a synthetic street, linked with `StreetClutter.cs`): density by class,
  mountain villages, old-town lanes and squares, clearance, zebra bollards, determinism, and every piece
  drawing and colliding as declared.
