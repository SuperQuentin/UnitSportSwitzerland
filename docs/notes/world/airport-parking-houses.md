# Parking houses of several floors (#3398)

A car park of the map with two floors or more is built so that one drives in, parks on any floor and walks out, at every airport by
one rule. The map gives the outline and the number of floors; the inside is ours. The rest of the street side: [[airport-landside]].

- **`ParkHouses.Of`** (pure, `src/Airports/Landside`) plans one: rows along its long walls, one straight ramp from floor to floor in the same
  place, an aisle beside it and one across at either end, bays, columns, stairs, and the shortest way in from a *public* street
  (`StreetReach.Public`). It answers a `SiteParkHouse`, or why there is none (`no room for a ramp`, `no way in from a public street`).
  That car park stays the survey's closed solid, and no sign leads to it (`LandsidePlan.CanPark`).
- **Floors**: what the map says, but no more than fit under the survey's own roof, 2.8 m each: Zurich's 12 and 13 may count cellars.
- **A strip of 18 m** is the least: a row of bays (5), the aisle (6), the ramp (7). A car turns off the ramp into the aisle in one bend of
  4.1 m only from the ramp's far side, so the ramp is as wide as two lanes and has no wall in its middle.
- **`ParkHouseShape`** is its faces, a few thousand triangles, no texture of its own. **`ParkHouseLeaves`** puts it in the leaf as a building of kind
  `Garage`, all lining, so drawing, collision (the server's too) and the far view are those of any building; the survey's solid goes, a stair
  tower standing in it stays and the decks go round it. The ground under it is lowered and paved.
  Its cells are marked `CubeLeafContent.Floored`, else the paving's grade and the roads' blend lift the ground back through the ground floor;
  only the way in's cells are not, their road has to meet the street. Those are `Laid`: a building site's graded yard (`SitePads`) moves
  neither, one beside Zurich's P2 had buried its door a metre deep. `--terminalgroundcheck` tells of every house's ground and way in. Its bays are the leaf's bays with
  `ParkingBayFlags.Stacked`: the floor counts in a car's slot, or the cars over each other would be one.
- **It is planned as the region is read** (`AirportSites`), and says so: `[airports] LSGG: parking house way/26163660 P51 …: 4 of 4 floors, … bays`.
- **Checks**: `ParkHousesTests` (Geneva, Zurich and London, which are built and why not the others; a drive and a walk through every floor's faces);
  in the game `LEG=house WHERE=… tools/airportjourney.sh` (`--journeyhouse`): up to the top by car, into a bay, down to the street, up the stairs.
- **On foot**: a walker takes slopes and no steps, so the stairs' steps are drawn and a slope over their edges (`ParkHouseShape.Slopes`,
  solid, not drawn, added in `LeafCollision`) carries who climbs them. The gate is the wall's place nearest to the stairs with a clear strip as
  far as an aisle (a bay in it is kept free on the ground floor), with a sloped slab outside down to the ground.
- **Lamps**: a row of tubes under the deck over every aisle, on day and night. `ParkHouseShape` puts its faces in the open first, then those under
  a deck, then the bays' lines there, then the lamps, and `Building.Indoors` counts the last three: the mesh marks them (`BuildingMeshBuilder.LampLitFlag`, `LampFlag`) and the
  shader gives them one even light. Street paint would be as grey as the floor in it, so only the top floor's lines are paint. The cars there have none of it: they are lit by the sun and the night like any other.
- **Low detail**: its far shadow cascade is too coarse for 2.45 m under a deck and drew stripes of sun on the covered floors past 10 m; there
  the mesh marks those floors `ShadedFlag` and Cartoon turns them from the sun.
