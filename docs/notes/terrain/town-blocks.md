# Town blocks filed as sheds, garages or works (#2385)

- **Symptom (street-look audit):** long street walls, two to five storeys tall, with no window or door. Seen at Geneva old town and Pâquis, Nyon Grand-Rue, Carouge, Lutry and Lausanne old town.
- **Cause:** swissBUILDINGS3D often draws a whole block as one solid, and the GWR record matched to it is a minor one inside: an annex (GKLAS 1274), a garage (1242) or a works (1251). Their EGIDs are 9-digit (28…, 295…). The kind then blanks every wall:
  - `BuildingMeshBuilder.Storeys` gives an annex, works, barn or building site 0 storeys, so it gets no window grid;
  - a garage wears the garage-wall stripe (`GarageWallFlag`).
- **Rule (`src/Terrain/TownBlocks.cs`):** in S1's town classes (CityResidential, CityCentre, OldTown), an Annex, Garage, Industrial or Agricultural solid at least `MinWallM` (7 m) tall is read as `BuildingKind.Other`. It then gets storeys, windows and doors, and flats inside when big (`InteriorLayout` 44).
  - It runs as the tile loads, in `CachingChunkSource` before the floor lift. Generated tiles are skipped.
  - The probes that call `FloorLift.Apply` by hand call it first.
  - Lower ones keep their kind: Lutry's and Nyon's 6 m garage rows. Outside towns nothing changes.
  - Turn it off with `--no-townblocks`.
- **Probe:** `--wallwhy E,N[,radius][,out.txt] --chunks …`. For each building near a point, it lists what each wall carries to the facade shader: no storeys, too short a run, garage stripe, castle, or N storeys. It also gives the walked ground at the walls' feet relative to the ground floor.
- **Follow-ups:**
  - A preprocessor fix: match a block to its dominant GWR record, not a minor one inside it. That needs a tile rebuild.
  - #2423 (done): on a sloping street, the floor lift's plinth under the ground floor is a stone base with cellar vents, or semi-basement windows in towns (`floor-lift`).
