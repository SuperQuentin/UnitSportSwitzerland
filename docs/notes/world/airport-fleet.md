# The airports' aircraft: types and airline colours (#2637)

- **A type is a row**, `src/Airports/Fleet/FleetTable.cs` (`AircraftType`, plain C#, unit tested): lengths, doors, sills, gear,
  engines, wing. `FleetShape` works the surfaces out of it, `FleetMeshBuilder` draws it, `AirlinerRig.CreateFleet(type, scheme)`
  moves it (same node names as the A320's model, so flaps, gear, fans, lamps and doors work as they do there).
  A new type: one row, and its code in `AircraftTypes.Nearest` leaves the relative's line. It is then in the model viewer by itself.
- **Which types**: by the movements of the recorded weeks at YXU, GVA and ZRH. 18 rows; every other designator goes to the nearest
  relative (`AircraftTypes.Nearest`: as many engines in the same place, then the nearest size), never one larger than its stand
  letter (`FleetTests`). `AircraftTypes.For(AircraftKind)` always answers.
- **`AircraftDress`** is what whoever draws a flight asks: `Of(flight)`, or `Of(type, airline)` from what goes over the wire
  (`AirlineSchemes.CodeOf(flight)`: the operator by callsign when it paints its own aircraft, else the seller).
- **`FleetShape.Sill(door)`**: the middle of a door's sill on the skin, node space, **true metres** (not Swiss grid ones). Stairs and
  jet bridges dock there. A long aircraft stands nose down: `Sill` is the first door's, `SillAft` the last one's, straight between
  (0.4 to 1.1 m on the widebodies). A walkable type is level, or its deck would slope: each is at the middle of its two (±0.19 m).
- **Ways up**: the airport's stairs reach 2.4 to 5.6 m, every type but four. Those (Saab, Dash 8, both CRJs) have `OwnStairs`: the
  first door folds down with steps on it, on the same door bit as any other (`AirlinerLook.Doors`).
- **Airline colours**: `AirlineSchemes`, by ICAO code: the real name in the game's own font, the colours, **no logo and no copied
  lettering** (owner's rule). Fin in one to three bands, `Rear` for a fuselage painted under the fin, `Line` under the windows.
  Unknown: white, grey fin, no name.
- **Cost**: meshes are built once per (type, scheme) and shared; every scheme is vertex colour under the figures' one material, plus
  one glass. Nothing rebuilds. `Far(type, scheme)` + `FarGear(type)`: one mesh each, no moving parts, for traffic in the distance.
- **Lettering** (`FleetMeshBuilder.Titles`): `TextMesh` triangles cut at the skin's rows and laid flat 14 mm out of each facet
  (8 mm is where `--zfightcheck` begins to see a fight). Windows and the flight deck's glass of a closed type are dark pieces *of*
  the skin, not plates on it, for the same reason.
- **Boarding**: `Walkable` types have a cabin (`FleetCabin`: model, deck and seats from one layout) and a `RideKind`
  (`Airliner.KindOf(type)`): the A319, A320 and A321 (and their neos), the 737-800, the A220, the Embraer 175, 195 and 195-E2 (#3275). Their
  flight deck is a shut wall and they are not in the vehicle picker. All the others
  cannot be entered; the airport's stairs stand at two of their doors, drawn open (`Boarding`, #3154).
- **One more walkable type** (#3275): in its row `Walkable`, `Abreast` and one `Sill` (no `SillAft`); a `RideKind` appended with a protocol
  number of its own, for an older build has no ride for it; a line in `Airliner.Airport` with its `AirlinerSpec`; its size in `Interest`; the
  range in `DiscoveryRules`. Doors are two pairs, the stairs' at 0 and 2: pairs between them that nobody boards by go in `Exits`, drawn shut (the
  A321's). With 2 and 3 abreast the aisle is off the middle (`FleetCabin.AisleX`). `FleetTests` measures seats, walls, aisle and doors.
  A wide one needs two aisles, which `FleetCabin` does not lay out.
- **The cabin's look** (#3344, `FleetMeshBuilder.Cabin`, `Bins`): one rule for every walkable type, vertex colours in the body's one mesh. Backs 6 cm
  apart with one dark board through a whole side behind them, a pale cover over the head's end, the back darker than the cushion; bins with a
  lower edge, a door every second row and the rows' numbers in strokes (`SeatPlan.Name`'s row). **Paints stay under 0.8**: daylight
  fills the cabin as it does the open, and more comes out plain white. The light is two strips in `Finish.Lamp`, the figures' material
  showing a colour as it is, day and night; no light node.
- **Nobody flies them** (#3344): the pilots' places are the crew's, on its way or parked (`FootPlayer.CrewsSeat`, `Airliner.IsAirports`); no hint
  offers the wheel, E and F do not give it, and the server refuses it (`PassengerService.Drivable`).
- **Nothing of the outside is in a cabin** (#3097): the fin, the tailplane, the wing's box and the belly's bulge are lofts of
  `FleetShape.Outside`, drawn by the mesh builder and measured by `FleetTests` against the cabin's room (`Cabin`, `InCabin`). The fin's
  root goes down into the tail behind the cabin's rear wall only; over the cabin it ends between ceiling and skin. A new walkable
  type is measured by itself; a new outer part near the cabin goes in `Outside`.
- **The A320 players fly (`RideKind.A320`, `A320Layout`, its live cockpit) is untouched**: an airline's is this builder's, so that it has
  titles and colours like the others. `FleetTests` holds its row to `A320Layout`'s numbers.

## Where the numbers are from

The makers' public airport planning documents, numbers only (read December 2026): Airbus Aircraft Characteristics A319, A321, A330,
A340-200/-300, A350, A380 (2026 revisions) and A220 (BD500-3AB48-13800-00); Boeing D6-58325-7 (737), D6-58328 (767), D6-58329-2
(777); Embraer APM-2259 (175), APM-1997 (195), APM-5824 (195-E2); Bombardier CSP A-020 (CRJ200), C-020 (CRJ900); De Havilland
PSM 1-84-13 (Dash 8-400). The Saab 340B has none: its maker's data sheet and EASA TCDS A.068; its gear is the commonly given one.
Measured off drawings by eye, so good to 0.3 m or so: nacelle diameters and lengths, the CRJ200's and the Saab's doors. Wing root,
sweep and tip chords are ours, set so that the span and the main wheels come out right. The 195-E2's sills are the 195's.
