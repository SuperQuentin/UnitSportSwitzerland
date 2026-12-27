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

## Looking at it without the game

- `RoadSignPlan` is the whole planning without the engine, for the world, `--landsideplans` and the tests.
- `AirportRealSignsTests` runs it over Zurich, Geneva and London with their regions' roads (`fixtures/airports/airport_roads_ICAO.json.gz`: the roads
  near the ways in, the kerbs and the car parks, points thinned to 15 cm, coordinates in decimetres as steps). It names the way in and the place where the
  signs lose a driver. A region built again may need the files made again: `LandsideReader.ReadRoads` over the region, thinned.
