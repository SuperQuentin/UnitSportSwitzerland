# Buildings

- **Buildings**: swissBUILDINGS3D 3.0 LoD2 TINs, read straight from the published FileGDB zips by
  `FileGdb`/`FileGdbGeometry` (#537, `--buildings-gdb`; no GDAL and no GeoPackage step). Formerly `tools/export_buildings.py` (GDAL, the
  only step needing it) -> `buildings.gpkg` -> `.bldg` per tile. GWR cadastre is joined
  **spatially** (EGID is null in the 3.0 Beta); classification uses GKLAS, not GKAT.
  Roof vs wall is decided per triangle by normal; year built tints tone.
  Solids are **re-seated on our heightfield** (median of a 3x3 footprint sample, base set
  0.8 m below ground): the source foundation block is referenced to swisstopo's terrain,
  not ours, which buried every building by ~3 m and some by over 5 m.
  **Stray faces are dropped first** (`BuildingExtractor.DropStrayFaces`): nationwide, 798
  "single houses" in swissBUILDINGS3D 3.0 span over 200 m (the worst 4.3 km) because their solid
  carries faces far from the building, and some carry a face 300 m below it. Left in, the 3x3
  re-seat sample landed on a distant hillside (shifts of 770 m) and the faces drew slivers across
  the map. A face goes when a vertex is further than max(150 m, 4x the median face distance) from
  the median face centre, or 180 m above/below the median face height. **A far face joined to the near ones corner to
  corner stays** (`SolidStrays`, #2938): distance alone cut the roofs of long buildings (Zurich airport's Dock A lost nearly all of
  it, its cargo hall 5,900 m2); over 103 sheets every real roof is joined and no stray face is. A whole solid that is
  consistently off (164 m in one Geneva batch) is not stray — re-seating is what fixes that.
- **A solid read twice goes** (`SolidTwins`, #3249): the sheets overlap and every sheet touching a batch is read, so a building
  on two sheets came out twice (16 of 90,592 solids on the street rebuild's 1,561 leaves, about 3,000 triangles: z-fighting
  faces). A twin has a kept solid's EGID, plan within 1 m², height within 0.1 m and footprint centre within 0.5 m; its
  triangles may differ (6 of the 16 were cut differently on their two sheets). One EGID's look-alikes metres apart stay, as do
  solids without an EGID. The fuller record (year, storeys, a known kind) stays, then the finer mesh. Both building stages log
  "solids read twice dropped".

- **Which register building tells what a solid is** (`SolidRecord`, #3104): the record nearest the middle of the solid's box names
  it (its EGID, the key of custom interiors, homes and saved doors, does not change). Its kind, storeys, year and period are those of the
  largest standing record (GAREA x the roof's height over its point) under the solid's own roof, where that is at least 1.5 times
  the naming one, a quarter of the solid's plan, and its storeys fit the wall (2.2-5 m each); storeys over 6.5 m of the whole solid (a tower, a street down a slope) are left at 0 for the game to count. A garage, an annex or a barn never
  speaks for a block, nor a works for one with windows. A naming record that is not under the roof (a box is not a footprint), or
  not standing (GSTAT), gives way to whoever is, but a solid with windows only to a works or a barn that covers 60 % of its plan (never to a garage built where the house still drawn stood). What the source names itself (churches, tanks, glasshouses) stays. On the built
  map's 86,520 solids 2,648 are told by another, 923 of them blank or a hall before. So **a solid's EGID need not be the building
  its kind and storeys come from**. `--building-years` (the flat tiles' refresh) goes by the EGID and puts the naming record's year back.
- **The dwellings under each roof are in the record** (`SolidRecord.DwellingsUnder`, #3305): GANZWHG of every standing record under the
  solid's roof, summed, per solid (a merged one holds several EGIDs). Codec: flag 4 in the body's flags word, then one u16 per
  building after the periods block; an older game stops before it. Read by the town-block rule (`terrain/town-blocks`).
  A building copied field by field hands `Dwellings` on, a tile is copied with `BuildingTile.With` (both held by tests).
- **An old house under a merged roof keeps the solid old** (`SolidRecord.OldestUnder`, #3151): where standing dwellings from before
  1919 (GBAUJ, or GBAUP 8011; no garage, annex, barn or works) cover at least half of the register footprint (GAREA) of every standing
  record under the solid's roof, or 35 % in a small place (under `Settlement.TownFromDwellings` within 1 km, #3142), the solid takes
  the oldest one's year (or none) and period 8011; its kind and storeys stay #3104's. Otherwise the old house left no trace on the
  leaf: the game's 60 m old-core guard (`BuildingAges`) never saw it, and the register's periods dated Saillon's, Riddes' and
  Hermance's old rows newer. The C2 log counts them ("kept old by a house from before 1919 under them");
  `UNITSPORT_OLDUNDER_CSV=<file>` writes every candidate with its share.
