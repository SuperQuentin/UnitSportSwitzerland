# Commands

- Preprocess: `dotnet run --project tools/TerrainPreprocessor -c Release -- --in ressources/data/swiss_chunks --out terrain_chunks --verify --dump-png terrain_chunks_png`
  `--in` is recursive and repeatable (sources on any drive/share), `--jobs` defaults to all cores,
  `--io-jobs` (4) caps concurrent source reads. **One pass, no parse cache**: `TerrainBuild`
  reduces each tile straight to its interior vertices plus 16 KB of perimeter *partial sums*
  (`<temp>/E_N.edge`); a tile is written once every tile around it has published its partials, so
  the old 50 GB pass-1 `.raw` cache and its single-threaded, lock-per-cell pass 2 are gone.
  Output is byte-identical to the old pipeline (checked on all 6,699 tiles). Incremental: tiles
  with a valid `.terr` + `.edge` and an unchanged source (size + mtime) are skipped, and only the
  seams of their new neighbours are refreshed from the existing `.terr`. `--force` re-parses,
  `--fresh` drops tiles from earlier runs. Numbers are read by a fixed-point scanner
  (`mantissa / 10^d` is one correctly rounded division, i.e. the same double `Utf8Parser` gives);
  the tool targets net8.0 (SDK 9 pinned by `global.json`; the zlib-ng inflate comes with the SDK 9 build).
- Tile fingerprint (#924): `dotnet run --project tools/TerrainPreprocessor -c Release -- --out terrain_chunks --manifest-hash`
  adds each manifest tile's content hash (`hash`: SHA-256 over every `<kind>_E_N.*` file of the
  tile, 16 hex digits, `TileFingerprint`) and the region files' (`shared`: horizon, places,
  landings, airports) to `manifest.json` (`manifestVersion` 2; a version-1 manifest still loads,
  with no hashes). Reads the tiles only. Every preprocessor pass that writes tiles ends with it
  (`--no-hash` skips that), and MapSetup's last step runs it after RoadGen; incremental through
  `<chunks>_temp/tile_hashes.tsv` (size + mtime per file): the first pass over the 2,698-tile map
  reads its 10 GB, later ones only stat. The trailer director records the hashes of the tiles each
  film touches (`trailer/render-pins`).
- Coarse companion tiles (needed once for a region built before they existed; a normal build
  emits them): `dotnet run --project tools/TerrainPreprocessor -c Release -- --out terrain_chunks --coarse --jobs 8`
  — 6,699 tiles in 10 s, 3,207 MB read -> 33 MB written, every tile verified bit-identical.
- Far horizon (needed once for a region built before it existed; a normal build and `--coarse` emit
  it): `dotnet run --project tools/TerrainPreprocessor -c Release -- --out terrain_chunks --horizon --jobs 8`
- Lake and river beds + the `.water` level layer (#298, `bathymetry`; also runs at the end of every
  `--cover` pass): `dotnet run --project tools/TerrainPreprocessor -c Release -- --out terrain_chunks --water --bathy ressources/data/bathy3d [--dump-png DIR] [--png-crop E,N[,size]]`
  (without `--bathy` every bed is synthetic; re-runnable, the level is read back from `.water`).
  Survey download: `python tools/swiss_data.py swissbathy3d --bbox E0 N0 E1 N1`.
- Landings and jetties (#377, `world/landings`; also after every water pass given `--tlm`):
  `dotnet run --project tools/TerrainPreprocessor -c Release -- --out terrain_chunks --tlm <tlm.gpkg> --landings [--landings-file <path>]`
  (reads the built `.terr`/`.water`/`.road`, writes `landings.json`; under a second).
- Tram stops (#1057, `tram-approaches`): `dotnet run --project tools/TerrainPreprocessor -c Release -- --out <chunks> --tlm <tlm.gpkg> --tram-stops`
- Railway stations (#2063 phase 5, `railways`): `dotnet run --project tools/TerrainPreprocessor -c Release -- --out <chunks> --tlm <tlm.gpkg> --rail-stations`
  (into `<chunks>_temp/rail_stations.tsv`, read by the rewrite beside `osm_rail_nodes.tsv`; seconds); check `RoadGen --platform-check --chunks DIR [--tiles] [--list]`.
  writes `<chunks>_temp/tram_stops.tsv` (TLM stops within 25 m of a tram track); the next `RoadGen --rewrite` stands their signs.
- Airports (#422, `world/airports`): `dotnet run --project tools/TerrainPreprocessor -c Release -- --out terrain_chunks --tlm <tlm.gpkg> --osm <data>/osm/switzerland-YYMMDD.osm.pbf --airports [--airports-file <path>]`
  (reads the manifest, `.terr`, `.bldg` and the PBF, writes `airports.json`; seconds; the game: `--airports <file>` tries one out).
- Buildings export (needs GDAL, install: `gdal-setup`): `python tools/export_buildings.py --bbox 2578500 1108500 2586500 1115500`
- Features: `dotnet run --project tools/TerrainPreprocessor -c Release -- --out terrain_chunks --features-only --tlm <tlm.gpkg> --route-keys ressources/data/routes/route_keys.sqlite --cover --buildings ressources/data/buildings3d/buildings.gpkg --gwr ressources/data/gwr/data.sqlite`
- Roads preprocessing: `dotnet run --project tools/TerrainPreprocessor -c Release -- --out terrain_chunks --roads-only --tlm ressources/data/tlm3d/SWISSTLM3D_2026_LV95_LN02.gpkg --route-keys ressources/data/routes/route_keys.sqlite`
- Rebuild a built map, whole or an area, from the source data on disk:
  `tools/rebuild-map.sh <what> [area] [--force] [--dry-run]` (VS Code: `data: rebuild all`,
  `data: rebuild roads and signals`; bash, so Windows runs it through Git Bash). `what`: `all`
  (terrain, OSM overlay, roads, buildings, cover, water, landings, places, airports), `roads`
  (roads, then cover, trees, water, landings), `roads-only` (no cover pass), `osm` (the OSM overlay
  first, then as `roads`). `area`: none = it asks (what the tasks do), `pick` = the map selector of
  the region setup wizard (`MapSetup --pick-tiles FILE`: built tiles only, saves no MapSetup
  state), `all`, a box `E0,N0,E1,N1` or a point `E,N,radiusKm`, in LV95 metres or km tile
  numbers; it becomes a `--tiles-file` in `<chunks>_temp`. Paths come from
  `terrain_location.json`, or `UNITSPORT_CHUNKS` / `UNITSPORT_DATA`. What it decides by itself:
  - terrain is whole-map only (the source tiles decide what is built), incremental unless `--force`;
  - the OSM overlay is **always for the whole map**: the file is replaced, so one made for an area
    would drop OSM data everywhere else. `all` uses OSM (overlay, airports) only when a
    `switzerland-*.osm.pbf` was downloaded, since OSM is opt-in (`osm-odbl-licence`);
  - every cover pass gets `--bathy` when `<data>/bathy3d` exists: without it the water pass
    replaces the surveyed lake beds with synthetic ones;
  - buildings: `buildings_ch.gpkg`, else the sheet zips (newest flight per sheet), else
    `mapsetup_selection.gpkg`;
  - not rebuilt: photos, French features (it warns when `.road.swiss` files exist), route keys.
- Road network stage (junctions + v3 attributes): runs by itself at the end of any road
  extraction. To rerun it alone (e.g. after a new OSM overlay), from the kept raw input:
  `dotnet run --project tools/RoadGen -c Release -- --rewrite --chunks terrain_chunks`
  (`--temp DIR` if not `<chunks>_temp`, `--dry-run` to measure only, `--tiles "E,N;E,N"` to
  limit, `--skip-rewritten` / `--force` for rewritten tiles with no raw input, `--debug-street
  E,N` to trace the street and corner decisions near a point)
- Street review (#119, `urban-streets`): `RoadGen --street-svg E,N [--size M] --chunks DIR --svg
  FILE` (plan view), `--dump-street E,N --chunks DIR`, `--street-check` (self-check), `--kerb-check --chunks DIR [--at E,N]
  [--list]` (every zebra and bike crossing meets only sloped kerbs, #711).
- Place index: `dotnet run --project tools/TerrainPreprocessor -c Release -- --out terrain_chunks --features-only --places --gwr ressources/data/gwr/data.sqlite --tlm <tlm.gpkg>`
  (`--tlm` adds named summits and passes; without it the index is towns only). This also
  re-runs roads and the network stage; `--places-only` skips them.
  writes `places.json`; **Tab** in game opens the teleport search (`PlaceSearchUi`). A
  municipality is placed at its **densest 500 m GWR cell**, not its centroid — communes
  stretch up the hillside, so the centroid of Riddes lands on the mountain above it.
- French features for a box (needs the terrain built there already; merges into existing tiles):
  `dotnet run --project tools/TerrainPreprocessor -c Release -- --out terrain_chunks --france 6.21,46.26,6.27,46.30`
- Cover only, for a few tiles (after editing `docs/data/cover_overrides.json`; run from the repo
  root): `dotnet run --project tools/TerrainPreprocessor -c Release -- --out terrain_chunks --cover-only --tlm <tlm.gpkg> --tiles-file tiles.txt`
  (`tiles.txt`: one `E-N` per line). Skips the road stage. It rewrites the tile's `.trees` too;
  the tree road mask comes from the raw roads in `<chunks>_temp/roads_raw/` plus the final
  `.road` tile (`trees-masked-off-road-corridors`), so the scatter is the same as the full build's.
- `--photos` (with `--out`, optional `--tiles-file`, `--io-jobs`, `--force`): SWISSIMAGE aerial photo per tile
  for Realistic+, from swisstopo's WMS (`docs/notes/styles/swissimage.md`).
