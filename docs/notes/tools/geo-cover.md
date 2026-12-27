# Cover, water, trees and fields anywhere on Earth (#2218, Ontario P3)

London's ground cover, river, canopy and fields on the cube leaves, from Ontario and Canadian open data plus OSM.
Cube-only; the Swiss and French stages are untouched (byte-identical, below). Data on
`E:/UnitSportSwitzerland/data/ontario/` (`ontario-p0` hand-over: OLC, ACI, OHN, HRDEM, the OSM extract).

## Class rasters (`GeoClassRaster`, `TiffFloat`)

- 8-bit unsigned GeoTIFFs (strips or tiles, deflate, predictor 2) read by latitude and longitude, nearest pixel.
- Ontario's GeoHub labels its UTM rasters EPSG:26917 (NAD83); with a pixel of 10 m or more they are taken as
  NAD83(CSRS) UTM 17N (the datums are ~1 m apart) and a note is printed. NAD83 itself stays refused for heights.

## Cover (`--cube-cover`, geo form)

```
TerrainPreprocessor --cube-cover --cube-out REGION --cube-geo-box S,W,N,E --osm-pbf PBF --cube-temp DIR \
  [--land-cover OLC.tif] [--ohn-water waterbody.geojson]... [--ohn-courses watercourse.geojson]... [--geo-dtm DTM.tif]
```

- Base per vertex: Ontario Land Cover v1.0 (15 m, `GeoCover.OlcClass`): forests and treed swamps Forest, sparse
  treed OpenForest, hedge rows Woodland, thicket and shrubland Shrub, bog/fen/marsh Wetland, dunes Sand; the rest
  Open. Impervious (52) is PavedArea inside OSM commercial/retail/industrial land, Open elsewhere (the roads of P2
  pave the streets). OLC's water (41) is not used: OHN draws it exactly.
- Then OSM areas stamped in order (`GeoCover.Layers`: institution, cemetery, park, golf, campsite, leisure,
  allotment, orchard, nursery, vineyard, quarry, landfill, works, forest, scrub, wetland, sand, pitch, pool, surface
  parking, water), outer rings with their holes (`FrameCoverSpace.StampPlane`, even-odd across all rings).
- Then OHN waterbodies (100 polygons: ponds, the Thames' reaches, lakes) as Water.
- Then OHN streams (`Stream`, not `Virtual Flow`): each line moved onto the DTM's channel (the lowest point ±8 m
  across it every 0.5 m, densified to 2 m, smoothed over ±3 points) and stamped as a 4 m band (`GeoCover.Bands`).
  London: 293 streams, 62,483 points moved 122 km in all.
- Last, the airfields' paving (#2580, `AirfieldPaving`): OSM draws runways and taxiways as lines, so their widths come from
  the airport's network (`world/airports`), with the aprons; a gravel runway is Gravel, a grass one nothing. It covers the
  water: a creek under it is in a culvert, whether OHN maps it as a line or as an area (YXU's Pottersburg branch is a `River` waterbody). The network is built here from the extract, before `--airport-sites` writes it.
- Gaps between two paved shapes of a field narrower than half its widest taxiway are paved too (`AirfieldGaps`; YXU: 11.5 m): aprons are
  mapped to the taxiway as it is, the taxiway is as wide as a rule says. A wider gap is an island and stays grass, and so does one with a
  building, a terminal, a car park or an apron's mapped hole in it; water in a gap stays water. Exits with an acute corner get theirs filled.
- The ground under the paving is the terrain model's: the water pass digs only where the cover is Water. YXU at Pottersburg creek (Dec 23
  2026): runway 15/33 changes by at most 1.3 cm per metre, taxiway G 1.6 cm (5 cm in its outer half metre, where the bank begins).
- London: 112.6 M vertices, 7,412 areas, 116 s, peak 4.9 GB. Open 67.7 %, Forest 7.9 %, PavedArea 5.3 %, Park 4.3 %,
  Institution 3.8 %, ParkingPublic 3.6 %, Water 2.1 %, Shrub 2.1 %, Golf 0.9 %, SportsField 0.8 %, Cemetery 0.7 %.

## Water (`--cube-water --water-max-depth 2.0`)

- The cube water stage as for Switzerland, over the cover's Water: no survey, so every bed is `WaterBed`'s synthetic
  one; levels from the leaves' own heights round each body. `--water-max-depth` caps a body's depth (default: none,
  as before): the Thames is a shallow river, 2 m.
- London: 122 bodies, 2.8 km², 219 leaves, 2.3 M wet vertices, 22 s, peak 1.4 GB. `--cube-check`: the still level
  under the bed 0 mm over 1 cm. Shots: the Forks sit in their bed, no sheets over land.

## Trees (`--cube-trees`, canopy form)

```
TerrainPreprocessor --cube-trees --cube-out REGION --cube-temp DIR --geo-dsm DSM.tif --geo-dtm DTM.tif [--land-cover OLC.tif]
```

- `GeoTrees`: crown tops of the canopy height model (DSM − DTM) on each leaf's lattice: a peak over 4 m, the highest
  within 3.5 m, at least 0.8 m over its ring; gaps in a wide crown filled at 2.5 m spacing where 60 % of the ring
  stands over 4 m. Height capped at 40 m.
- Dropped: on a building (its footprint ± 1.5 m, from the leaf's `Buildings`, so buildings run first), on water,
  on the road clearance mask, flat tops (decks, roofs), a peak that is no crown (wires, poles).
- Conifer where OLC says coniferous (21, 31), 40 % of mixed (22, 32, by `TreeSeed`), else deciduous.
- London: 272,024 trees (794 conifers) of 457,626 peaks; 116,220 on buildings, 62,215 no crown, 2,765 flat; 51 s,
  2.4 GB. `--cube-check`: the foot on the mesh, 0 over 1 m.

## Fields (`--cube-fields`, geo form)

- OSM `landuse=farmland|meadow` in the box (no canton gate), the crop from AAFC's Annual Crop Inventory (30 m,
  `GeoCover.AciCrop`): the majority class inside the field when it holds a third of the samples.
- London: 16 fields, 9 with their crop; the box is mostly city (the farmland lies outside it).

## Checks

- Swiss byte-identity (Dec 12 2026): main's base and this branch, the 34-tile Geneva/Annemasse subset of
  `D:/UnitSportSwitzerland/test_b3/buildings/region14`: `--cube-buildings` (swissBUILDINGS3D + GWR), `--cube-cover`,
  `--cube-trees`: every `.cubl` and the manifest the same SHA-256. With `--france` the French roofs now differ on
  purpose (the roof winding fix in `geo-buildings`).
- `--cube --cube-check-only --cube-out <london> --geo-dem <DTM>`: PASS (edges 0 differ, features seated).
- `GeoFeatureTests`: heights rule, tags, land use, OLC and ACI tables, stream bands, an 8-bit class GeoTIFF.
