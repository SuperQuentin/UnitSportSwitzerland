# Airport road signs at a real airport: which road serves a kerb, which one goes into a car park

The basics are in [[airport-landside]] ("Road signs"). This is what Zurich taught (#3096), as rules for every airport.

- **A kerb and its road are two surveys'** (OpenStreetMap's kerb, swissTLM3D's road), at Zurich up to 20 m apart. `AccessRoutes.Along`: the kerb's
  road is the one that runs along it, within 6 m, else 12, else 25 (`KerbReach`), never a link that crosses it. Before, a 4 m link between two
  decks was Terminal 2's "kerb road" and Terminal 1 had none, so all 9 ways in were lost.
- **A car park's way in** (`SearchArea`), in this order: a road inside it; its own closed lanes' mouth; a road that **ends** within 10 m of it and goes
  nowhere else; one that comes within 6 m on the ground; the road beside it. Never a road no way in can reach (a stub drawn in the car park,
  joined to nothing), nor a link of under 15 m
  that joins only bridges at both ends (`Aloft`: it is as high as they are). The leaves say one thing of such a link, the game another: `KerbRoads` marks it
  a bridge near a terminal, so plans made from the raw leaves alone do not prove it. Run `--landsideplans` too.
- **Not every way in comes to the same entrance**: those the first search leaves are searched again among themselves.
- **`Past`**: a way in that begins on another one, beyond the turning to a car park. Whoever drives there passed the sign, so it is not counted as missing.
- **No sign stands on a bridge.** Where the road before a junction is one, a board goes on the post that stands before the bridge and speaks of
  the same junction; else the metres free before it are tried one step after another (`Shifts`).
- **Nobody turns round** at a junction, nor over links of under 6 m in all (`Turns`): at Geneva such a turn before the terminal was planned and no arrow could say it.
- **One joint sign, whatever its road**: `Through` looks for the one that stands already on every road before the junctions, as the plain signs do. It
  looked on the last only, and Geneva had one P11 for each way in, eight in a row.

## Read one after the other, off all paving, in clear view (#3386)

- **In a row**: along one road the next sign stands 2 s of driving further (`InARow`: motorway 66 m, main road 34 m, street 26 m). Before a motorway's exit, told
  twice, further words go on the posts that stand there, on every one of them or on none (`Aboard`): three boards on a post, three car parks on a board.
  A way to a car park first takes any post that speaks of its junction (`_share`), and gets posts of its own only where it would be lost by that. What is too close
  after all that (`TooClose`) becomes one post or moves along the road (`Spread`), only if every way is still led by its signs.
- **Height**: over the road, not over the foot (`RouteSign.Lift`): beside a ramp up to a bridge the foot is on the bank, behind the wall and railing that hid the board.
- **Paving**: a road's `Width` is not all that is paved. Exit lanes are `RoadTile.Transitions`, side shifts and turn lanes apart (`AreaPropType.Pavement`);
  `LandsideReader` reads them into `AccessPaving`. A board is up to 7 m wide: its edges count too, not its middle only (`RoadBoard`, one size for plan and mesh).
- **In view** (`AccessSight`): from four eyes over the last 60 m, or `InARow` where that is shorter, six points of the board are free of the ground (every 5 m
  beside large roads) and of railings and walls (`RoadTile.LinearProps`). A place in view is taken first, any free one after that: a sign half hidden beats none.
  The ground of every cell is read from the leaf it lies in (`LandsideReader.ReadGround`), not from the road's: a bank across a leaf's edge was unknown,
  unknown ground hides nothing, and Zurich's first motorway board stood behind a ramp's railing while the test passed. It now also fails on unknown ground
  at the foot of a sign beside a large road. Streets, minor roads and lanes are not checked for a clear view (no ground is read beside them).
- **Trees** (#3543) hide a board too (`AccessTree`, read from the leaf by `EarthLeaves.WoodsOf`, those beside large roads): a trunk, a fir's cone, a round
  crown, a little wider than any style draws them. `View` has three steps: a clear place first, then one with only a tree before it, any free one last.
  So a wood along a road never brings back a board behind a railing. The kerb's own street trees (`StreetTreeLayout`, planned as a street is drawn),
  buildings and vehicles are not looked at. Everybody who plans a world's signs needs the same `AirportRoadSigns.WoodsOf`, or they plan others.

## Looking at it without the game

- `RoadSignPlan` is the whole planning without the engine, for the world, `--landsideplans` and the tests.
- `AirportRealSignsTests` runs it over Zurich, Geneva and London with their regions' roads (`fixtures/airports/airport_roads_ICAO.json.gz`: the roads
  near the ways in, the kerbs and the car parks, points thinned to 15 cm, coordinates in decimetres as steps). It names the way in and the place where the
  signs lose a driver. A region built again may need the files made again: `LandsideReader.ReadRoads` over the region, thinned.
- What is not a road in those files (lanes, ground, railings, walls and trees) comes from `--landsideplans REGION --landsidefixture tests/UnitSportSwitzerland.Tests/fixtures/airports`;
  it writes nothing where the region's roads are not the file's. `AirportSignRowsTests` reads them.
