# Buildings anywhere on Earth: footprints, a surface model and context (#2218, Ontario P3)

London's buildings on the cube leaves from open data that carries no heights and almost no use:
`GeoBuildings` (footprints, heights, use) -> `FranceBuildings.BuildFootprints` (the BD TOPO builder's walls and
roofs, one `Footprint` record a building) -> each leaf's `Buildings`. Cube-only; nothing in the LV95 build.

```
TerrainPreprocessor --cube-buildings --cube-out <leaves with heights> --temp DIR \
  --odb <ODB gpkg> --osm-pbf <PBF> --geo-dsm <DSM tif> --geo-dtm <DTM tif> --cube-geo-box S,W,N,E [--jobs N]
```

## Footprints

- OSM `building=*` areas (`OsmAreas`: ways and multipolygons in the box ± 0.05°, a JSON cache in `<temp>/osm`,
  `osm_areas_v<CacheVersion>_*.json`; bump `CacheVersion` when `KeptTags` changes) and Statistics Canada's Open
  Database of Buildings (ODB v3, its `odb` table, WGS84, exterior rings only).
- **OSM wins**: an ODB footprint is dropped when its centre lies in an OSM building or an OSM building's centre lies
  in it; an ODB address is carried to the OSM building that replaced it.
- London box (42.925–43.03 N, 81.31–81.19 W): 111,652 footprints, 67,907 OSM, 44,737 ODB alone, 65,000 ODB under OSM.

## Heights: DSM − DTM inside the footprint (`GeoBuildings.Heights`, pure, `GeoFeatureTests`)

- Samples on the DSM's 1 m grid at least 1 m inside the edge (`ShrinkM`; all samples when none are).
- Eave the 10th percentile, ridge the 90th (P0's survey); a roof is pitched when ridge − eave ≥ `FranceBuildings.MinPitch`,
  flat over 1,500 m² (plant on big roofs), flat when OSM says `roof:shape=flat`.
- Clamped to the use's `Range` (wall min/max, most rise): trees over small houses read 15 m (5 % of footprints).
- Median under 2 m (`BareM`): built after the 2017 survey, the use's default wall and ridge.
- OSM `building:levels` bounds the wall (2.6–3.6 m a storey). Floors = (wall − 0.5) / 3.
- London: 81,772 pitched, 29,880 flat, 5,572 bare (5 %, P0 guessed 1 %: sheds under trees read bare too), 27,023 clamped.
  Walls (p10/p50/p90): houses 3.3/4.1/6.1 m (many 1–1½ storey houses; P0's 6.1 m was tagged 2-storey ones),
  apartments 5.5/6.6/14.5, commercial 3.0/4.9/8.1. `CubeBuildingStage.GeoReport` prints the table by kind.

## Use (`GeoBuildings.Classify`), in order

1. OSM tags on the building (`FromTags`: `building=house|apartments|retail|church|garage|shed|...`, `amenity`, `shop`,
   `office`); `building=yes` (96 %) says nothing.
2. A POI inside the footprint (place of worship, school, shop...), the highest ranked.
3. Under 20 m² a shed (`Annex`); under 70 m² with no ODB address, outside commercial or civic land, a garage.
4. The land use it stands in (`UseOfArea`, the highest priority): commercial, industrial, farm (a house when small and
   addressed), civic, sacral, leisure (under 60 m² an annex); residential under 350 m² a house (apartments when its
   DSM median reads 9 m or more), larger apartments.
5. No land use: size and height alone (house, apartments, commercial under 1,500 m², industrial above).
- London: land use + size 62,523, shed by size 32,405, outbuilding without address 8,957, OSM tag 3,205,
  land use 2,714, size 1,489, POI 359.
- `Egid` 0 and `YearBuilt` 0: ODB and OSM carry neither; P6's looks pick from `Kind`, `Floors`, pitched or flat.

## Roof winding (fixed here, French too)

- Godot's front face is clockwise seen from the front, so a drawn roof's right-hand normal points **down** (as
  swissBUILDINGS3D's TIN roofs are stored) and a wall's points into the building. `FranceBuildings` built every roof
  with its right-hand normal up and appended it as built: from above every BD TOPO and London roof was a back face,
  culled, and the buildings stood as walls with no roof. Now built and checked up (`FacesUp`), appended with two
  corners swapped (`AddRoof`). `FeatureSpaceTests.Footprint_roofs_face_up_and_walls_out_as_Godot_draws_them`.
- The ring's winding is also checked in the owner tile's own frame (`LocalSignedArea`, `Stats.Reversed`): 0 rings in
  London, Geneva and Annemasse; it guards a frame whose plane would be seen mirrored.

## Numbers (Dec 12 2026, 428 leaves in 4 frames)

- 87–199 s (OSM's two PBF passes 84 s on a cold cache), peak 2.4–4.6 GB, 2.95 M triangles, 24.3 MB.
- `--cube-check`: buildings in 412 leaves, the base's lowest corner above the mesh 0 over 1 m, the highest corner
  under the foundation 0; 3 corners past the data's edge.
