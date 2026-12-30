# Town blocks filed as sheds, garages or works (#2385, #2672)

- **Symptom (street-look audit):** long street walls, two to five storeys tall, with no window or door. Seen at Geneva old town and Pâquis, Nyon Grand-Rue, Carouge, Lutry and Lausanne old town.
- **Cause:** swissBUILDINGS3D often draws a whole block as one solid, and the GWR record matched to it is a minor one inside: an annex (GKLAS 1274), a garage (1242) or a works (1251). Their EGIDs are 9-digit (28…, 295…). The kind then blanks every wall:
  - `BuildingMeshBuilder.Storeys` gives an annex, works, barn or building site 0 storeys, so it gets no window grid;
  - a garage wears the garage-wall stripe (`GarageWallFlag`).
- **Rule (`src/Terrain/TownBlocks.cs`):** in S1's town classes (CityResidential, CityCentre, OldTown), an Annex, Garage, Industrial or Agricultural solid at least `MinWallM` (7 m) tall is read as `BuildingKind.Other`. It then gets storeys, windows and doors, and flats inside when big (`InteriorLayout` 44).
  - It runs as the tile loads, in `CachingChunkSource` before the floor lift. Generated tiles are skipped.
  - The probes that call `FloorLift.Apply` by hand call it first.
  - Lower ones keep their kind: Lutry's and Nyon's 6 m garage rows. Outside towns nothing changes.
  - Turn it off with `--no-townblocks`.
- **Blocks of houses outside towns (#2672):** Coppet's Grand-Rue (a Village cell) was one 26 m solid filed as an annex, covering
  the GWR entrances of twelve houses. Outside towns, a minor solid 7 m+ tall whose footprint holds the entrances of **two or
  more other buildings** reads as `Other` too. No shape rule: none kept barns blank (the best caught 62 % of block metres with
  8 % real sheds and works).
  - An entrance counts when it is on the footprint, or within 1.5 m of it when no solid covers it (the nearest takes it). It
    must belong to another EGID, and a sub-numbered door ("33.1", a fifth of the register: a house's garage or shed) does not
    count; without that rule six of ten random blocks were a house's annexes or a row of garage boxes.
  - The rule is Godot-free, in `tools/TerrainFormat/TownBlockRule.cs`; `TownBlocks` passes to it. Only cadastre records
    (`Egid != 0`) are read: generated houses keep their kind.
  - Flat tiles: `CachingChunkSource` loads the tile's `addr_*.adr` only when the tile has a candidate. Every peer reads the same
    files, so storeys and doors agree.
  - Earth: a leaf with its own address section (#2708) runs the rule at load with it (`LeafStand.Make`, #2837), as a flat tile
    does with its file. The section is part of the leaf, so server and clients agree with no wait. A leaf without one does not
    fetch the LV95 files for this: its ground and collision are made in the same step, and a lost fetch would hold them up. Such a leaf keeps the reading it has.
    The leaf build (`--cube-buildings` with `--gwr`, `CubeBuildingStage.ReadBlocks`) runs
    the blocks-of-houses rule per leaf (`TownBlockRule.ApplyOnLeaf`, the entrances in the leaf's frame) and writes `Other`
    into those records; it reads no settlement map, and `Other` is not a minor kind, so the game's pass keeps them. The town
    rule and the barns read the place, so they run in the game: `LeafStand.Make` calls `TownBlocks.Apply` on the stand-in's
    buildings (before the sites and doors), with whatever map the stand-in has (#2697 plans the LV95 classes in the leaf;
    sample them after `TownBlockRule.Apply` on the LV95 tile, since the kinds feed the map). Leaves built before #2672
    and without an address section get only the town rule.
  - Survey (Dec 23, D: 626 tiles, street-facing runs >= 8 m with no opening): 175.9 -> 140.2 km of 1,609 km; Village
    25.4 -> 19.9 %, Hamlet 35.7 -> 33.1 %, open country 53 -> 36 %; town classes unchanged. 655 solids read; random ten:
    eight house rows, two works complexes holding other works' doors (Lancy, Morges).
    Open country (only 30.7 km of street wall): 9 solids read, none a barn; two EPFL campus solids (Ecublens) carry 4.6 of
    its 5.2 km. The address tiles do not say what a door's building is (dwelling or works), so works complexes that
    hold other works' doors read too; telling them apart needs the class in the address tiles (a format change).
  - `--wallwhy` prints a building's filed kind and its count of other buildings' entrances.
- **Homes under a minor record (#3305):** 802 plain solids of 7 m or more hold dwellings in the register. Anywhere outside a town, an
  annex, works or garage of 7 m+ with a **residential door** (class 11xx) on its **own footprint** reads as `Other`
  (`ReadsHome`, `HomeDoors`). A door beside it, within the 1.5 m of the blocks' rule, does not count: as often the neighbour's.
  A works of more than 600 m² a door stays a works (`HomeWorksM2`: a caretaker's door on a 7,356 m² hall).
  Barns stay, and the village "garages" read as barns with them; so do annexes with only their own street door.
  Only the game's pass runs it, not the leaf build. A stored interior plan notices the changed kind by itself (`InteriorLayout.FactsOf`).
- **The dwellings decide where the leaf knows them (#3305, step 2):** `Building.Dwellings`, the register's dwellings of every standing
  record under the solid's roof, known when `BuildingTile.RegisterDwellings` is set (leaves built since; older ones go by the door alone).
  - two or more: a home without any door (`ReadsDwellings`), barns and garages too, up to 600 m² of footprint each, 200 m² for a barn or a
    garage (over that the farmhouse at one end has them, and most of the wall is the barn's). Asked before the barn rule.
  - one: the door decides as above. None: it stays what it is, whatever door is on it.
  - Expected from the register over the 1,564 leaves: 155 more homes (59 works, 43 barns, 36 annexes, 17 garages), and step 1's 21
    without dwellings go back to plain. To be counted on the built leaves.
- **Probe:** `--wallwhy E,N[,radius][,out.txt] --chunks …`. For each building near a point, it lists what each wall carries to the facade shader: no storeys, too short a run, garage stripe, castle, or N storeys. It also gives the walked ground at the walls' feet relative to the ground floor.
- **Follow-ups:**
  - A preprocessor fix: match a block to its dominant GWR record, not a minor one inside it. That needs a tile rebuild.
  - The leaves on D: need a rebuild of their buildings layer for #2672's blocks to show on earth (one run with the rest).
  - #2423 (done): on a sloping street, the floor lift's plinth under the ground floor is a stone base with cellar vents, or semi-basement windows in towns (`floor-lift`).
