# Traffic walkers (#1033)

Pedestrians on the shared base (`traffic-modes`): local and cosmetic per client, not replicated. A walker is a 0.5 x 1.7 x 0.4 m
collision box (`WalkerLook`, 1.35 m/s +-25 %, times its people's pace) drawn as people since #2253 (below); the blocky
`TrafficModeMeshBuilder.Walker` (#1147) stays in the model viewer only. **On by default** since #2253: `GameSettings.TrafficWalkers`
120 (phone 20, standalone headset 12, the test profile 0), the count of a city centre at its busiest hour; a settings file saved
while they were off by default is given the default once (`WalkersPeople` marker). 0..300 in Settings, `--walkers N`.
In the test world walkers come only from its sidewalk generators, whatever the setting (#1134, `traffic-generators`).
Files: `World/LaneGraph.Walkers.cs` (the graph), `World/Traffic.Walkers.cs` (the rules), `World/TrafficProbe.Walkers.cs` (the check),
`World/Traffic.WalkerFigures.cs` (the people, LOD, spawns by place), `World/WalkerPlaces.cs` (busy by place and hour),
`Avatar/StreetPeople.cs` (looks, skins, far frames, who carries which bag), `Avatar/HumanMeshBuilder.Bags.cs` (the bags).

## People (#2253, street life S2)

- **Who**: `StreetPeople.Adult(i)` (40 looks) and `Child(i)` (8): `Appearance.ForSeed` bodies, a fifth older (grey hair, felt hat
  more often, 0.78 pace), catalogue garments for the shapes (tee, polo, long sleeve, hoodie, field jacket; jeans, shorts, two
  skirts; sneakers, boots; beanie, felt hat; glasses, shades) recoloured in street colours by `HumanPalette.TopTint/BottomTint/
  HatTint` (read by the clothing's `Cols.Of` only while `HumanMeshBuilder.Skin` builds that look; a player's clothes have none).
  Heights by node scale (0.9-1.08; children 0.55-0.7): the rig is everyone's, so a child's legs are posed at `speed / scale`
  (no-slip).
- **Bags** (#2693, `StreetBag`): daypack, roll-top, hiking pack (rare), school satchel (children), crossbody, messenger,
  shoulder tote, handbag, paper and cloth shopping bags, belt bag. Just over half the adults and most children carry one,
  drawn from a hash of its own (`BagOf` gives a kind's colours). A bag is **part of the look** (`FigureLook.Bag`), built into
  the skin like a garment: worn ones laid on the figure's own trunk (`Torso.Surface`: every build), their body on one trunk
  bone, straps on the trunk's; carried ones in the right fist (`HandGrip.Case`) on a bone of their own that hangs upright,
  the carrying arm out past the thigh and swinging less (`ApplyCarry`, in `PoseStride`). So the far frames have them too.
  Whoever borrows a street look (airport travellers, café and bar guests, the luggage model) takes them off (`StreetPeople.Unbagged`). Check: `--skincheck bags` (behind the back, in the grip,
  upright, above ground, outside the trunk, on every build). Models: "Street bags, worn" and "Street bags, builds".
  Author space faces +Z with +X the figure's **left** (the mesh is turned half a turn): authored facing -Z, packs were on the chest.
- **Groups**: a walker is one person or two (`DressWalker`, from its habit): pairs 10 % in a village to 25 % in a centre, a
  grown-up with a child 7 %; side by side 0.6 m apart (a child 0.45) on a walkway 1.8 m wide or a crossing, else one behind.
  The two never share a look (#2331, `WalkerPairs`): the partner's is any other, and a look standing in for one not built
  yet (`PickLook`, one built a frame) is never the partner's; in a session's first frames that fallback made twins.
- **Drawn** (`DrawWalkers`, after the step): within 40 m a `SkinnedFigure` posed by its bones (`PoseStride`, every tick within
  15 m, 12 Hz further; standing posed once); the near range shrinks while more than 28 figures are in it. Past it a flipbook of
  baked frames (`StreetPeople.Frame`: 4 stride frames and one standing, baked once per look from a posed figure) on a plain
  mesh, no skinning, no shadow, the mesh swapped only on a new frame. Nothing past 180 m.
- **Built once**: each look's skin and frames are kept by `StreetPeople` (the shared skin cache empties at 128, this one never),
  at most one new skin or bake a frame (`PickLook` takes a built look meanwhile).
- **How many, where** (`WalkerPlaces`, built with the walk graph on the worker): each 100 m cell with a walkway takes the mean
  busy-ness of S1's settlement class (#2252, #2285) at its 16 25 m points: old town and centre 1, city residential 0.45, suburb
  0.2, village 0.2, mountain village 0.14, hamlet 0.05 (S32, #2571: 0.12 put nobody in view in a village), open country 0 (`WalkerPlaces.BusyOf`). The traffic reads the 3 x 3
  tiles' buildings for it (`Traffic.PlacesAround`, flat frame only). Where no map was read (the earth frame's leaves, a tile
  with no buildings) the old stand-in: the cell's sidewalk metres, a quarter of its footpaths and its crossings (lit 30, zebra
  20, unmarked 8), busy = ((3 x 3 sum - 500) / 4000)^0.8. They spawn
  20 m out while the view fills, then 30-120 m, and go past 170 m: at 50-160 m and 60 a Geneva street showed one or two people. The
  view wants `setting x BusyAround(160 m) x AtHour(local hour)` (next to none 0-5 h, commutes, lunch and 17 h the busiest), and
  spawns pick near edges by length x class weight x (0.03 + busy) (`PickWalkerSpot`). The log's `walker places` line says how
  many cells came from S1's map. The cells follow the graph's edges through origin shifts and turns.
- **`--walkerlog`**: a `[walkers]` line every 5 s from drawn traffic (walkers and people, within 50 m, the nearest, drawn
  skinned and far, the busy read, the near range): what a shot run saw.

## The walk graph (`LaneGraph.BuildWalks`, worker thread, 3 x 3 km about the view's tile)

- **Sidewalks**: one edge per side of every car road with `SidewalkDm > 0`, on the sidewalk's middle (width/2 + shift + path and
  grass before it, `RoadStreetSection.For`'s bands), at kerb height. A side with no sidewalk but a separated path (`HasTrack`):
  the path's middle (walkers share it with riders). `Class` stays the road's class (spawn weight 1).
- **Paths**: TLM `Path` (weight 0.4) and `Track` (0.1) centrelines.
- **Village lanes** (#2620, `LaneWalkway`): each side of a local street (Road, Minor, Lane, ground level) with no sidewalk and
  no path, where S1's class at its middle is Village, MountainVillage or Hamlet: a walkway 0.45 m in from the tarmac's edge, on
  the tarmac (clear of the house and garden walls, hedges and fences beside it), points every 2 m, stretches whose point or edge
  lies in a building footprint left out (`BuildingFootprints`, from the same buildings files as the settlement map), runs under
  4 m dropped. Spawn weight 0.3. A loose end ties first to another lane walkway within 12 m over the junction's tarmac (the tie
  is on the lane too), then as any stray end. Unmarked crossings, verge stubs and lit lines tie to lane walkways as to
  sidewalks. Tagged `LaneGraph.LaneWalkOf(edge)` (its outer side). Only where a settlement map was read: none on earth leaves.
- **Lit crossings**: each lit junction's `CPAR` walker lines (`SignalSite.Lines`, `Mover == Walker`), each with its pedestrian
  group; a two-stage crossing's halves (#1030) are two lines and two groups, joined across their island by an island link
  (`WalkCrossing.Island`). A walker line runs on past the sidewalk over the paths beside it: each end is cut back to where the line
  passes nearest a walkway (within 6 m) and tied there.
- **Zebras without lights**: read off the tile paint (a `YellowSolid` triangles paint whose quads are ~3 x 0.5 m bars,
  `TileRewriter.EmitCrossing`), skipped within 3 m of a lit line. Where each crosses the cars' road edges (`ZebraHits`).
- **Ties**: a crossing's end to the nearest walkway beyond the kerb; a stray end (a sidewalk stopping at a junction corner or a
  tile seam, a path ending beside a street) to the nearest walkway within 30 m (paths 10 m) the link reaches **without crossing a
  carriageway** (any car edge, junction path or connector of the roads graph), never the other side of its own street.
- **Verge walkways**: a lit crossing whose kerb has no walkway within 6 m (a junction out of town, J7 of the signal test region)
  gets a 40 m walkway out along its arm, away from the junction (shortened before any road it would cross), so walkers reach it.
- Crossing edges are `Connector` (no spawns) and found by `LaneGraph.CrossingOf(edge)` (a weak table).
- **Unmarked crossings** (the user's choice): at a junction mouth with neither lights nor a zebra within 30 m, straight over a
  side arm (class Minor or lower, or giving way there; not divided) 3 m back from its mouth, sidewalk to sidewalk, at most 14 m,
  over that road only (`WalkCrossing.Unmarked`). The cars do not yield there.

## Rules (`StepWalker`)

- Looks 4 m ahead for the next crossing. **Lit**: goes only on its group's green, and not if the green ends before it would be on
  it plus 2.5 s (`LastGreen`); else stands 0.6 m back from the kerb (`Holding`). Once cleared, too close to stop at a walker's pace,
  it goes. On a two-stage crossing it stands on the island (at most half its width back) for the second half's group.
- **Zebra**: claims it (`WalkCrossing.Claimed`, the traffic clock) while it stands at it or is on it; waits only for a car on it
  or coming too fast to stop at 4 m/s2 (`CarAtZebra`). **Cars** (`ZebraWait`, one line in `StepCar`): a claimed zebra on their
  legs within 50 m makes them stop short of its 3 m band unless already too close to stop.
- **Unmarked**: no claim; the walker waits until no car is on it, within 8 m of it moving, too fast to stop, or reaching it
  sooner than its walk over plus 2 s (`CarAtZebra` with a gap).
- **Permissive turns** (#1046): the cars wait for walkers on the crossing through the shared crossers (`CrosserComing`), no
  walker code.
- Its line across the walkway: a little right of the middle, spread by its habit over the width, eased at 0.6 m/s.

- **Village lanes** (#2620, `Traffic.LaneWalkers.cs`): a lane walker with a car coming at it within 16 m (from ahead or
  behind, until its tail is past) steps out to the tarmac's edge (its side at the edge, never past it: a wall may stand
  there) and stands. A car meeting one either way within 30 m moves over to pass with 1 m between the bodies (0.4 m past one
  standing aside), at most 20 km/h (10 past one aside), crawling while not yet over; over the centreline only with no car
  coming the other way within 45 m, else at most its left side on the centreline. With no such room it waits 3 m short. The
  rule is in `StepCar` and `StepWalker`, so it is the same in every traffic that has walkers (a server sim has none until
  server traffic P4). Cars may pull left (a negative `Pull`) only for this.

## Check

`--trafficcheck --mover walker [--at E,N] [--walkers-near N]`: every 5 s a `walkers:` line (village lanes: walkers on them, cars that moved over, walkers that stood aside, car-seconds waiting and the longest wait, seconds side by side under 0.15 m; fails past a 20 s wait or 2 s under 0.15 m; live, waiting, onto lit crossings,
on red, on the clearance amber, waits at a red kerb / on an island / at a zebra, zebras crossed, car-seconds stood for zebras,
unmarked crossed and waits for a gap, car-seconds at turns for walkers). With `--at` it also spawns walkers within 60 m of it (2 a second). Fails on a step onto a lit crossing at
red. A walker cleared on green may reach the crossing in the pedestrian group's clearance amber (counted apart: the lights run
on the simulated clock, the walkers on the frame's; at `--fixed-fps` the two drift).

Measured (PR #1065, headless `--fixed-fps 60`):

- Signal test region, J7 (`--at 2917500,1322500 --traffic 150 --dense --seconds 120 --walkers 120`): walk graph 368 edges (38 lit
  crossings, 2 islands, 5 unmarked); 159 onto lit crossings, 0 on red, 125 waits at a red kerb, 20 on J7's east island, cars stood
  at a turn for walkers 153 s.
- Geneva rewrite (`D:/UnitSportSwitzerland/test1030/new5/chunks`, `--at 2499916,1118335 --walkers 200`): walk graph 22 751 edges
  (8 366 sidewalks, 1 456 paths, 670 lit crossings with 16 islands, 41 zebras, 488 unmarked, 104 crossings left out with no
  walkway at an end); 101 onto lit crossings, 0 on red, 14 zebras crossed with cars standing 78 s for them, 28 unmarked crossed,
  5 waits for a gap. Car tick cost 3.6 ms mean without walkers, 4.0 ms with 200 massed at `--at` (same machine, back to back;
  `FollowCrossers` skips all when no crosser is in a lane).
- **Three-stage crossings over a tram reservation** (#1176, `tools/traffic-signals`): the carriageway parts and the middle stage
  over the tracks are lit crossings joined across their islands as #1030's halves; an unlit middle stage (group 255 in the
  signal's lines) is a `WalkCrossing.TramYield`: the walker waits on the island for a gap in the trams (`TramAtCrossing`). The
  probe counts unlit stages crossed, waits for the trams, and fails on a walker stepping on with a tram within its braking
  distance. Test region (180 s, 150 walkers, 10 trams): J19 172 lit crossings, 9 island waits, 0 on red; J20 49 unlit stages
  crossed, 6 waits for the trams, 0 stepped on with a tram near; trams 0 on red at both.
  After #1179 (refuges, bounded waits, walkers never stepping on at red): J19 193 lit crossings, 0 on red, 62 island waits; J20
  43 unlit stages crossed, 9 waits for the trams, 0 on red; J7 unchanged (0 on red).
