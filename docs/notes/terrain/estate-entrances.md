# Entrances of housing estates (#3145)

- **The dressing** (`src/Terrain/EstateEntrance.cs`): fixed glass beside and over a stairwell's door, a bell panel, letterboxes.
  The door, its step, the canopy and the plinth stay in the building mesh (`BuildingMeshBuilder.Estate.cs`); this is a shared
  mesh per `Shape` (`StopFurniture.Part` boxes), with no collision, that leaves the door's opening free.
- **One property switches it all on:** `DoorSpot.Entrance` (a `Shape`, null on every other door). It glazes the shut leaf in the
  mesh (`AppendDoor`), adds the wall panel, and moves the house number over the bells (`StreetSignBuilder.DoorOf`,
  `SignDoor.NumberAt`). The leaf that swings is `DoorLeaf.Create(..., glazed: true)`: the ordinary leaf's size, hinge and
  collision, only its mesh differs. Placing must pass it through the layout's entrance to `InteriorManager`.
- **The wall panel** (`AppendEntrancePanel`, in the building mesh, so no window vanishes as one walks up): the shader's window
  grid knows no doors, so the panel runs on past every window it touches, folded shutters included (usually one or two, three
  at the very worst). Its window sizes (`GlassLo`, `ShutterLo`, `WindowHead`) are copies of building.gdshaderinc's `wlo`, `whi`.
- **The door's glass is tinted for the building's material** (`PaneOnBuilding`), which draws the same colour greener than the
  dressing's; measured in Cartoon by day.
- **Which form** (`EstateEntrance.Form.cs`, pure, `EstateEntranceFormTests`): `Choose` takes the fullest form that fits the wall left
  between the neighbours, the wall's ends and shop fronts, then the fewest windows taken, then the least shift. It may move the
  door up to 1.5 m from the register's point: the panel is 3.9 m wide and a grid column 3.2 m, so a door placed blindly takes two
  windows two times in three, one moved about 1 m takes one. Letterboxes: two flats a landing (the tiles do not hold the
  number of flats), 12 at most; every estate block has over five storeys, so all get 12.
- **Counted** (`--estatedoors` writes `<out>.forms.tsv`; 77 tiles, Dec 2026, 1,494 of the 1,592 front entrances, 98 matched no wall
  run of the window grid): whole form 76.4 % where the register has the door, 86.3 % with the move; side glass 5.1 %, bells 0.9 %,
  none 7.6 % (100 of 114 stand in a shop's front). Two windows taken: 784 -> 121 entrances. Next entrance on a wall: median 15.8 m.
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
