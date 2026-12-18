# Ground anywhere on Earth: sources by latitude and longitude (#2195)

Ontario P1 (`docs/plans/ontario-london.md`): the cube build's heights from a source that knows nothing of LV95. The
Swiss and neighbour sources (`--in`, `--dem`, `--rgealti`) are unchanged and still pick their leaves through
`FrameDriver.LeavesUnderLv95`; the new ones pick theirs in their own grid.

## Projections (`tools/TerrainFormat/GeoProjections.cs`)

- `TransverseMercatorSource` (Krüger series to n⁶, Karney; UTM by `Utm(zone, north, datum)`) and
  `LambertConformalSource` (EPSG 9802, two standard parallels): `ISourceProjection`s that take lat/lon in and out.
- `GeoDatum`: `Wgs84`, `Nad83Csrs`, `Etrs89` all used as WGS84 (they differ from it by under 2 m and by plate
  motion; the cube's leaves are WGS84). **Original `Nad83` is refused** (`SourceCrs.FromEpsg(26917)` throws and names
  `epsg:2958` / `utm:17n:csrs`): it is 1–1.5 m off CSRS in Ontario and needs an NTv2 grid PROJ does not have here;
  P0 found the Ontario DTM labelled 26917 while holding CSRS data. A real NAD83 source would need that grid first.
- `SourceCrs.Parse`: `epsg:NNNN` (3979, the CSRS UTM codes 2955–2962/3154–3160/3761 for zones 7–22N, 326zz/327zz,
  25828–25838), `utm:17n:csrs`, `tm:lat0,lon0,k0,fe,fn:datum`, `lcc:lat1,lat2,lat0,lon0,fe,fn:datum`.
- `Egm2008SeaLevel`: the sea level of a source in CGVD2013 or any EGM2008 height (the embedded 0.25° grid), an
  `IGriddedSeaLevel` so `LeafTransform` reads it per point: as a smooth plane-wide function its grid kink at 43° N
  broke the frames' shared edges (`--cube-check`'s "frame ground on edges shared across frames"). London: −36 m.
  Not handled: a source across the antimeridian.
- `GeoProjectionTests`: PROJ reference points (3979, 2958, 32617, 32717, 25832) both ways within 1 mm.

## HRDEM by COG windows (`tools/MapCore/CogWindow.cs`, `Hrdem.cs`; MapSetup `--hrdem`)

```
dotnet tools/MapSetup/bin/Release/net9.0/MapSetup.dll --hrdem 42.925,-81.31,43.03,-81.19 \
  --hrdem-out E:/UnitSportSwitzerland/data/ontario/hrdem [--hrdem-products dtm,dsm] \
  [--hrdem-collection hrdem-mosaic-1m] [--hrdem-margin 1500] [--yes]
```

- CanElevation's STAC (`datacube.services.geo.ca/stac/api`) finds the items under the box; the mosaic is the
  default (it already holds the newest project per pixel). Each item's COG (BigTIFF, 512 px LZW tiles, 36–111 GB
  whole) is read **only over the box plus the margin**: the IFD by ranges, then only the rows of the tile offset and
  count arrays the window needs, then the tiles in merged runs (gap ≤ 64 KB), 16 in parallel, 6 retries.
- Resumable: each tile lands in `<out>/<collection>/.cache/<item>-<product>/<r>_<c>.tile` (`.part` then renamed);
  a rerun skips tiles already there at their size. The window is then written as a tiled BigTIFF of the copied
  compressed tiles (no re-encoding, GDAL opens it, EPSG and nodata kept), a `.json` sidecar (source URL, item date,
  CRS, CGVD2013, tiles, bytes, licence: Open Government Licence – Canada), and the cache deleted.
- Sizes before downloading, and a question unless `--yes` (#1580's rule).
- London (box above): DTM and DSM, 2 files, 1,915 MB in 75 s; the DTM 15,872 × 17,408 px (913 MB, LZW as stored:
  P0's GDAL clip was deflate, smaller). Bit-identical to P0's GDAL clip on the blocks compared.

## The cube build (`--geo-dem`, `--cube-geo-box`, `--cube-geo-points`)

```
tools/TerrainPreprocessor --cube --cube-out <dir> \
  --geo-dem E:/UnitSportSwitzerland/data/ontario/hrdem/hrdem-mosaic-1m/8_1-mosaic-1m-dtm.tif \
  --cube-geo-box 42.925,-81.31,43.03,-81.19 --jobs 10 --cube-check [--cube-geo-points ref.csv]
```

- `GeoDem` (`tools/TerrainPreprocessor/GeoDem.cs`): float GeoTIFFs (a file or a folder, `.cache` skipped) in one
  grid, the EPSG from the geokeys unless `GRID@PATH` names it (`epsg:2958@<Ontario DTM>`), `,dz` after the path.
  Read by `TiffFloat` (tiled or striped, LZW/deflate, predictors; a sparse tile reads as nodata, as GDAL does),
  1 GB LRU of blocks. `EllipsoidalHeight(lat, lon)` = bilinear sample + dz + the sea level's undulation.
- **Coverage in its own grid**: `Leaves(level, box)` probes every 50 m of the file's lattice where it has data and
  keeps the leaves of the probes inside the box. Whole leaves: they reach past the box by up to a leaf. Probes miss a
  sliver at the box's edge narrower than 50 m (one of 20,000 reference points fell there).
- `CubeHeightSource` holds `Geo` beside `Swiss`: with only geo sources the heights are exact per vertex
  (`CubeResampler.GeoHeights`), with both the Swiss path runs first and geo fills its NaNs. The work frames' sea level
  is the first geo source's (EGM2008) when there is no Swiss source.
- `--cube-geo-points CSV` (lat, lon, height above the source's datum): `--cube-check` measures the mesh against
  them (`GeoPointCheck`, bar |median| < 1 cm). Made with GDAL/PROJ by sampling pixel centres of an independent DTM.

## London's numbers (P1)

- 428 leaves at level 14 in 4 frames (face 4, F4/L9/86_60, 87_60, 86_61, 87_61), 49.8 MB (114 KB a leaf), 43–90 s
  at `--jobs 10` (0.88 CPU-s a leaf), peak 1.5 GB; leaf choice 3–46 s (disk cache).
- `--cube-check` PASS: shared edges 0 differ, mesh vs rigorous median 2.5 mm (max 5 mm), frame ground vs sources
  median 2.9 mm, across frames 0.0 % over.
- Against independent DTMs: the 2017 Lake Erie lidar project (1 m, CGVD2013, 19,999 points) median −0.01 cm,
  |d| median 0.43 cm, p99 3.5 cm; the Ontario DTM (0.5 m, `epsg:2958`, 5,000 points) median 0.04 cm, |d| median
  1.2 cm, p99 22 cm (its own resampling at breaklines).

## In the game

`--frame earth --leaves <dir> --at 42.9849,-81.2453` (`core/teleport`: lat,lon spawns). Outside Switzerland the
`cube_global` pyramid has only its global levels (0–4, ETOPO); the fill and `LeafBlend` hand over to it at the
leaves' edge (`terrain/fill-on-pyramid`). The game finds the pyramid beside `--chunks`: point `--chunks` at an empty
folder next to a `cube_global` (a junction to D:'s) so the LV95 fill does not stretch from Switzerland to Ontario.

Two things the globe did only off Switzerland, found by the first hand check (PR #2198, an 800 m look from a height):
- **Valley lakes past the near leaves.** `Globe.Build` takes a leaf vertex 20 m (`GlobeGround.BedM`) under the coarser
  level for a lake's bed and floods it (#298). Over Switzerland that level is 13, built from the region; round London
  it is ETOPO's level 4, a sample every ~1.2 km, and every lidar valley lay under it: ragged water sheets in a band
  round the region, with white strips along its edge. Beds are taken only under level `GlobeGround.BedLevel` (9, the
  pyramid's region levels) or finer (`FillFromAncestors` says which level it read).
- **A green square.** Leaves with no cover (heights alone) were painted the palette's meadow (`EarthWorld.ColourAt`),
  while the globe paints the land round them from the photo (`GlobeGround.OwnPalette` is 0 past Switzerland's box).
  They now take the globe's photo palette (`Globe.PhotoOver`), as the far leaves already did.
- A faint dashed line where the near leaves meet the globe's patches was the globe's skirts lit as rock, in
  Switzerland too: fixed in #2222 (`terrain/globe-geomorph`).
- The user's shot was salmon all over, near leaves included: likely the light in that session, not the ground (not reproduced); a
  run with the same settings (`--detail High --horizon 150 --rings 10 --fog on --farband auto`) draws a clear day.

Measured in P1 (Cartoon, `--date 2027-07-15 --time 13`, `--occasion none --weather clear`):
- `GROUND=1 AT=43.02,-81.20 tools/earthcheck.sh` (`GROUND`: leaves of heights alone expect no roads): 441 of 441 rays
  on the ground (worst 0.0 cm), the ball at −1.4 cm, 4.5 km north-east out of the region into the fill with the ground
  never missing and 0.00 cm across the re-anchor: **ok**.
- A car (`--ride car:0,90 --at 43.025,-81.195 --heading 45`) off the region's edge: 2.5 km, stayed on the surface; its
  two hard knocks (−10 m/s, −8° pitch) are at 580 m and 1,070 m along the line, where the DTM itself rises 3.5 m in
  20 m and 2 m in 10 m (road embankments kept in the bare-earth model; a ride inside the region meets the same), not
  at the hand-over. A ride in the fill alone hit one of the fill's generated objects after 34 s; its ground was
  continuous.
- `--slopewalk --at 42.9838,-81.2565` (the Thames at the Forks): 25° up 7 m and 40° up 10.4 m, the floor never lost,
  feet within 13 cm of the drawn ground: ok. Downtown (`42.9849,-81.2453`) has no 25° slope within 150 m.
- The ground at `--at 42.9849,-81.2453` from a car (`--ride car:0,25,<png>` in a window): bare rolling grass, no step at a leaf edge.
- The fresh worktree needs `git lfs pull` (the shipped `assets/bodies/earth` pyramid and fonts are LFS) and an import
  before a run: without them the globe throws "not a cube bundle (CUBB)".
