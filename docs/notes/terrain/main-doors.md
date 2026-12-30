# A main door at its register entrance (#3267)

- **The rule** (`BuildingFootprint.Entrances.cs`, `MainAtEntrance`): on the Earth's leaves a building's main door stands where the register
  has its entrance, not at the wall that looks best at the nearest street vertex. `EstateRule.Mark(..., mains: true)` hands every building
  its own entrances from the leaf's address section, less those an estate block took (`estate-entrances`); the wall is `FacadeRuns.WallOf`'s,
  4 m of reach, the same rule as the estates'. Of several entrances: the one whose wall looks best at the street, then the nearest to the old door.
- **On a window's axis** (`DoorWindows.Places`, unit-tested): the nearest window column's middle within the 4 m, from the same runs, rows and pitch the
  mesh bakes; a door over 1.5 m may take a pier it fits without touching a window. The windows it touches go away whole (`terrain/windows`).
- **A block of flats keeps its street's shops:** whether its ground floor holds shops is asked at the door aimed at the street, not at a courtyard entrance.
- **A block keeps the street's door** where the entrance would leave it under half its shop fronts or the door without a room behind it: a block's ground
  floor is planned from its main door's wall, and an entrance on a short end left one stairwell and no shops (`Compute` in `BuildingFootprint.Entrances.cs`).
- **It must be able to stand there:** ground, stilts, courtyard, wall height and climb as for any door, and it may open onto no carriageway and
  against no other building (`OpensOnto`, 0.6 m before the wall). Else the next place along the same wall, 4 m at most, else the old door.
- **Unchanged:** the flat map, estate blocks, vehicle doors, works, landmarks, custom interiors (in the game, so every peer knows them), a leaf
  without an address section. **A layout approved on the website follows the register too:** only the server knows it, and server and client
  must place the same door. Its way in moves to the wall of the room behind the real door (`MoveDrawnEntry`; a drawn front door on another wall gives way; `--houselayoutcheck` walks the door round two houses).
- **Server and client agree** because both read the points off the leaf itself: `LeafStand` prints them (`[maindoors] <leaf>: ...`),
  `tools/maindoornetcheck.sh` compares every leaf both made.
- **Stored plans** were renewed once (`InteriorLayout.CurrentVersion` 56), and are again when an entrance moves (`FactsOf`).
- **Count it:** `--shopfrontsurvey,OUT --reasons --maindoors --leaves DIR --tiles E_N,...` (before and after on the same leaves, FAIL on any new door
  on a road, against a building, in water or over the stoop; `--egids a,b` names buildings, `--rooms` plans every building whose door moved: 0 main doors without a doorway; it also counts windows cut by a main door's frame, windows covered per building and buildings left without a shop front). The old rule in a run: `--no-register-doors`.
- **People and cameras placed at a door by hand do not move with it.** On any map that has addresses for Bettmeralp and Brig (a server's full
  map), the doors of the Beiz and of the Fotolabor can move away from the story's people (`adventure/story-cast`). The story's test leaves
  (`data/aletsch`) have no address section, so they do not show it.
