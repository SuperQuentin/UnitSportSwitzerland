# Lane furniture: the network stage's last step (#3009)

Street furniture used to be placed from the street's pieces **before** the junction planner's transitions widened them
(pockets, merged medians, bus bays). So poles, lights, blades, totems and signs stood in the new lanes: 970 props more than
0.25 m inside a car lane in London on `main`, 685 with #2944.

## What it does now

The placers (`StreetLook`, the stops, the ramp signs, the car parks, the profile's signs) are unchanged. They place against the
pieces as before; StreetLook only refuses a spot for a building or another prop.

After every key of a block has its point props, `LaneFurniture.ClearPoles` and then `LaneFurniture.Clear` (in
`TileRewriter.cs`, before the key loop that writes the tiles) see the **final** carriageway, one `CarriagewayIndex`
(`TileRewriter.Carriageway.cs`):
- plain pieces out to their kerbs (half width + shift, as `SegmentSections` builds them: painted bike and bus lanes lie
  inside the width, `RoadCrossSection`; #2440's check and P2's index added them a second time);
- transitions by their strips (`CarriagewayAt`), exact rather than P2's `Max(half, …)`;
- ground-level junction cores;
- **raised ground** over or beside them is ground, whatever lies under it: islands (not a flush mini disc), splitter islands,
  sidewalk corners, grass (`IsGround`). The corners are planned before the step for this (`CornerPlanner.Plan` reads
  nothing the props change).

`Find(x, z)` gives how deep a foot stands on it, the road's height, the street's direction, and the ways off it (the outer
kerbs, raised islands), nearest first.

## The rules (agreed in #3009)

| Role | Who | What happens |
|---|---|---|
| Stays (a named rule) | heads on a signal pole (they follow their pole), PXO assemblies, ticket barriers (across the way in), tram-stop signs (#3016: the platform is what is missing); signal poles marked `Second` (a median's head) or both halves (a two-stage crossing's island) | not moved |
| Repeats (named) | lights, wood poles, hydrants, bollards, stop bins, MAXIMUM signs, car-park P signs, kiosks, cart shelters | sideways, else slid ±1..10 m along the street, else dropped |
| Keeps (everything else) | totems, every sign but MAXIMUM, blades, shelters, benches, stop poles, other signal poles, and any type nobody named | sideways only, across the nearest kerb; never dropped: with no free spot, the first spot off every carriageway (8 m past any kerb, or any island it fits on, nearest first), listed in the report |

`LaneFurnitureTests` goes over every `PointPropType`: a new type fails it until it is decided.

- **Same spot, same move:** props within 15 cm move together (a pole and its blades, OtmSign:6's pairs, the ramps' back-to-back
  ONE WAY plates 12 cm apart, one of them not solid).
- **Stop furniture:** a stop's shelter, bench and bin within 12 m move by the totem's vector where that spot is free.
- **Signal poles:** a pole with an overhead (mast arm, span wire) stays and is listed, since its arm is drawn from that foot.
- **Where a prop may go:** off every carriageway and core, off buildings, off crosswalks plus 1.5 m of waiting room (zebras
  and ladders found in the paint: White or Yellow solid triangles, ≥ 36 vertices, a multiple of 12), and off other props.
  What repeats also keeps 1.5 m off a core (its kerb corners). Driveways are car roads, so the index covers them.
- **Height:** a moved group's foot (its lowest member) goes to the road's height plus the kerb; every member moves by the
  same change, so a plaque or a second blade keeps its height.
- **Threshold:** a foot less than 0.1 m on the road is left alone (`MinDepth`), so Swiss tiles hardly change.

## Car parks (rule 5)

`ParkingPlanner` asks `IParkingGround.OnRoad(e, n, alongE, alongN)` before it places the boom, the kiosk and the P sign. It moves
them up to 12 m further in, or leaves them out, where a road's carriageway lies. The road may be the one the way in leaves, or
one crossing the lot. A mapped driveway that runs along the way in (within 35°) does not count. The last step is only the net.

## Who reads the moved positions

- Wood-pole wires: `OntarioFurniture.Append`, consecutive wired poles, `SameLine`. A sideways move or a drop keeps the line.
- Walkers at stops: `StreetDwellerPlan`, read from the tile.
- Stop boards: `StopBoards.At`, the nearest board within 40 m.
- Buses: stop by the timetable's `StopAt` along the line, not at the totem.

**Blocks:** a 1 km cut built at `--block 8` and `--block 2` (a block edge inside the cut) wrote the same 3,761 props and
poles to 5 cm; a prop in a halo is moved in each block that sees it (the report counts it each time), to the same spot.

The step reports `furniture off the carriageway (#3009): …` in the network report and in the cube stage. Tests:
`LaneFurnitureTests`.
