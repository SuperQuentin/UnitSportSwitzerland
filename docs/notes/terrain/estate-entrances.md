# Entrances of housing estates (#3145)

- **The dressing** (`src/Terrain/EstateEntrance.cs`): the metal round the glass beside and over a stairwell's door, a bell panel, letterboxes.
  The door, the panes, its step, the canopy and the plinth stay in the building mesh (`BuildingMeshBuilder.Estate.cs`); this is a shared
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
- **Where they stand** (`BuildingFootprint.Entrances.cs`): `EstateRule.Mark` hands each block its register entrances
  (`Building.EntrancePoints`: street doors, one a number, no secondary buildings; every copy of a `Building` made after it must
  hand them on). `EstateDoors` puts a door at each, on the wall within 4 m, on the side of the wing with the most of them (a wing's
  stairwells all face one side), at least a stairwell and a flat apart (9.4 m), 16 a block at most, spread along it. They replace
  the generic doors and the main door is one of them, all 1.0 x 2.1 m; a garage's lane keeps its place and the entrances in it go.
- **No door without a doorway behind it.** The first count had 52. Three things keep it at 0: a facade may stand 4 m out from its
  simplified wing (`EstateWingReach`, the same in `EstateDoors` and `TryWings`; 2 m elsewhere), or a balcony wall lost the block its
  whole plan; no entrance goes on a wing too small for a stair, and the block is planned again without such a wing; and the planner
  is asked before a door is kept (`Opening`, as `StreetUnits` is for shops). The outline fit (`MoveEntries`) never locks one.
- **Entrances first, shops share the rest:** `Footprint.RegisterDoors` lets the planner keep every stairwell (one shop or flat
  between two is enough, 12 m elsewhere in a mixed block); the units fill what is left, and their glass ends before the panel
  (`DoorSpot.PanelFrom`/`PanelTo`, read in `OwnDoors`).
- **Checked by** `EstateEntranceFormTests` (what `EstateEntrance.Stairwells` keeps, the planner keeps; 16 spread; a shop's glass clear of
  the panel), `EstateRuleTests` (the points) and `--doorcheck` (`Estates`: whole blocks, plans and the same doors in any register order); `tools/estatedoornetcheck.sh`:
  a client that streams its tiles walks in by a middle stairwell of a Meyrin slab, and both peers print the same entrances.
- **A stored plan knows the block's entrances** (`EstateRule.EntrancePrint` in `InteriorLayout.FactsOf`: their number and places): one
  made before the tile had addresses, or before one moved, is planned again. So is the `DoorLocks` record, which is no player's
  lock but the list of doors the plan gave no doorway.
- **What a player loses when the plan changes:** nothing of their own. There are no player padlocks, homes or beds, and nothing can be
  built indoors. Who logs out indoors wakes on the ground outside (`net/sleepers`). Loot and shop records of another plan
  version are ignored (`LootService`, `ShopLedger`: full again). An item dropped indoors keeps its place, not its room.
- **Letterboxes** hang outside or in the lobby, never both: `EntrancePlan.BoxesOutside`. `EntrancePlan.Glazed` glazes the live leaf.
- **The slab path** (`Village/VillagePlan.Estates.cs`, a `Drive` piece with `DriveSlabs`, no collision): 2 m wide, from under the door's step straight out to
  the nearest paving (car park, square, sidewalk, street, footpath; paved over the path's width, not a patch's frayed edge; on to a street or footpath up to 4 m behind that paving) within 15 m, else 1.5 m out and then turned 15 to 90 degrees; none where
  a building, a frontage or nothing paved is in the way. The paving is read off the cover as walked on (`TileDressing.Plan`'s `ground`), handed in only
  where a tile has an estate. Slabs differ by shade, not by thin joints, which flickered from afar. It knows no tree trunks.
- **An interior drawn by hand** (#3269) keeps the entrances: `DrawnDoors` drops unit doors only, and `Entrances` glazes the drawn plan's
  doorways too (`--doorcheck`, "drawn by hand").
- **Near and far** (`EstateEntrances`, client only): one instance a door, drawn to 90 m and faded over the last 20
  (`--no-entrance-dress` leaves them out). The panes are in the building mesh with `StairGlassFlag` (UV2.y 1.3): from afar a row of
  entrances still reads, and at night they are lit as the windows are, with no light source.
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
  entrances, 1,359 doors before #3145 (410 entrances with a door within 6 m), 1,308 since (1,181); 1,592 entrances are on their block's fullest side. `--plinthcost N` times the plinth: +0.90 %
  triangles over three tiles. `--leaves DIR` counts on the cube leaves the game draws (#3216) instead of the LV95 tiles.
