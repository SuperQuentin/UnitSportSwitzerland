# Entrances of housing estates (#3145)

- **The dressing** (`src/Terrain/EstateEntrance.cs`): fixed glass beside and over a stairwell's door, a bell panel, letterboxes.
  The door, its step, the canopy and the plinth stay in the building mesh (`BuildingMeshBuilder.Estate.cs`); this is a shared
  mesh per `Shape` (`StopFurniture.Part` boxes), with no collision, that leaves the door's opening free.
- **Not placed in the world yet**: it is in the model viewer only (Terrain > Estate entrance). Placing it is the next step of #3145.
- **Shapes:** letterboxes on one side of the door, side glass and bells on the other, mirrored or not; without room for the
  letterboxes they stay in the lobby (`Boxes` 0), without room for the glass the bells stand beside the door.
  `BoxesReach` and `GlassReach` say how much wall each side takes.
- **Heights that must agree:** the glass over the door ends under the canopy (`CanopyOverHead` 0.35 m over the door, less the
  0.12 m door frame), the side glass stands on the plinth (`PlinthOverFloor`), which is further out of the wall than the glass
  and would hide it.
- **Sizes:** a letterbox after Swiss Post's leaflet (compartment at least 25 x 35.5 cm, a 10 cm letter part over a 15 cm
  deposit part); the rest is estimated, no 1960s photo with a clear scale was found.
- **Survey:** `--shopfrontsurvey,out.tsv --estatedoors --chunks DIR [--addr DIR]` (`EstateDoorSurvey`): per block, the
  register's entrances, the doors placed, why the others are missing. Address files of version 2 (with the building's class)
  are needed: without the class, merged city blocks count as estates. Dec 2026, 77 tiles: 498 blocks, 2,030 register
  entrances, 1,359 doors; 1,592 entrances are on their block's fullest side. `--plinthcost N` times the plinth: +0.90 %
  triangles over three tiles.
