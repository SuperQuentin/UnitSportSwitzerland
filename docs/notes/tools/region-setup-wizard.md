# Region setup wizard

- **Two projects since #515**: `tools/MapCore/` (net8 library, `UnitSport.Map`) holds everything that
  is not a user interface — `CountryData`, `Selection`, `LocalState`, `Paths`, `Stats`, `Planner`/`Step`,
  `StepRun` — and is referenced by **both** the terminal tool and the game's own map screen.
  `tools/MapSetup/` is only the terminal UI on top of it (`Program`, `MapView`, `Bake`, `Snapshot`).
  A step reports through `IStepProgress` (`SpectreProgress` in the terminal tool) rather than a
  Spectre `ProgressTask`, which is what lets the game drive the same steps.
  `switzerland.bin` lives in `tools/MapCore/` and is an **embedded resource** of that assembly, so the
  game reads it with no data path or export filter involved; `CountryData.LoadPreferringFile` still
  prefers a loose copy, which is what `--bake` writes.
- **The Earth leaves are the default build** (#2680, `Layers.Cube | CubeOnly`), for the wizard, `--layers` and the game: only
  `--frame flat` reads the LV95 tiles. `--layers ...,lv95` builds both, `lv95-only` the old tiles alone (`cube` and
  `cube-only` still parse, and mean the default). `--pick-tiles` keeps showing and writing LV95 tiles.
  - **Old `mapsetup.json`** (no `Version`): same selection and layers, now for the leaves (`SetupState.Load`).
  - **Ready** (`LeafCoverage`): every leaf under a tile is on disk and no run stopped over it (`LeavesStarted`). `LeavesDone`
    holds the layers a run put in: asking for one more builds the tile again. Leaves from elsewhere (a copied region) have no
    entry and count as whole.
  - **What a run rewrites** (`CubeWork`): the stages take one LV95 box, the tiles to build plus 450 m, so those that choose a
    leaf by its centre choose the ones the heights stage chose by touch. Finished tiles that share a leaf get their sources
    again (heights, building sheets), downloaded if gone. A tile in the box with only its heights on disk is marked unfinished.
  - **The time estimate** of the road network follows how built-up the tiles are (`Planner.NetworkSeconds`,
    `CountryData.BuiltDensity`: megabytes of building sheet per km²): a km² of Geneva takes over twenty times one of the Alps. It
    is rough, and low on a busy machine. The building sheets and the nationwide POI scan cost minutes for any selection.
  - `--cube` drops the kept water surface (`water_surface`) of the leaves it rebuilds, else the water stage would carve
    their old ground back. The places of a region built before are merged into the new `places.json`: the GWR on disk may
    cover the new canton alone.
- **Downloads are C#, not Python, since #515**: `MapCore/SwissDownload` talks to the swisstopo STAC
  API itself for **swissALTI3D tiles, swissTLM3D and GWR** (`AltiAsync`, `TlmAsync`, `GwrAsync`),
  with `swiss_data.py`'s own parallel jobs, byte-range fetches for big files, `.part` resume and
  SHA-256 verification against `checksum:multihash`. It shares that tool's per-directory
  `.swiss_data_manifest.json` byte for byte, so a machine that has used either one never
  re-downloads the other's files. TLM picks the **latest release** by `datetime` and prefers
  `.gpkg.zip`; GWR is not STAC at all but one zip per canton at
  `public.madd.bfs.admin.ch/<canton>.zip`, with no published checksum, so its skip decision falls
  back to size/ETag/Last-Modified. **swissBUILDINGS3D** (#564) tells per-sheet items from the one
  nationwide asset by how much of the country the item spans, keeps only sheets whose **LV95
  footprint** really touches the wanted tiles (its lon/lat bbox is tens of metres too big on every
  side, which would pull in the neighbours), and takes the newest year of each sheet. **OSM** is not
  STAC at all: the newest dated `switzerland-YYMMDD.osm.pbf` on Geofabrik's index, never `-latest`,
  which has answered with a redirect to itself. Nothing in the pipeline shells out to Python any
  more; `swiss_data.py` stays as the standalone tool.
- **The preprocessor runs in-process since #515**: it targets net8 (like the game) and
  `Preprocessor.RunAsync` runs the same argument-driven pipeline as its CLI, so neither the game nor
  this tool needs a .NET SDK or a subprocess to build a tile; `StepRun.Tool` calls it directly and
  `IPreprocessorLog` replaces scraping stdout. Verified by output identity: the same four tiles
  built in-process and by the old net9 CLI are byte for byte identical. RoadGen is still a
  subprocess (top-level statements, no library seam) and its step is skipped in practice, so a
  rootless `Paths` fails it with a clear reason rather than inventing a path.
- **Region setup wizard**: `dotnet run --project tools/MapSetup` (`tools/MapSetup/`, Spectre.Console).
  Terminal map of CH (raw 24-bit ANSI, half-block pixels) to select tiles (rectangle, brush, town +
  radius, canton), an estimate table (download / disk / time per step), then it chains the whole
  pipeline below as subprocesses. Every step skips when its output exists, and the state lives in
  `terrain_chunks_temp/mapsetup*.json`. The map comes from the committed
  `tools/MapCore/switzerland.bin` (per-km tile: zip size, survey year, canton, max elevation;
  places; buildings sheets; nationwide file sizes). `--bake` rebuilds it from STAC +
  swissBOUNDARIES3D. Non-interactive: `--town X --radius km | --canton VS | --bbox E0,N0,E1,N1 |
  --tiles-file f | --resume`, `--layers`, `--plan-only`, `--yes`. The tile-list plumbing it relies
  on: `swiss_data.py --tiles-file/--progress-json`, TerrainPreprocessor
  `--features-only --tiles-file` and `--places-only` (places without re-running roads, which
  would strip junctions), RoadGen `--tiles-file --skip-rewritten`, and `export_buildings.py --src`
  (per-sheet zips).
- **Downloads are explicit (#1580)**: the plan lists what a run would fetch and its size (also under
  `--plan-only`). A `--yes` run that would download anything stops before starting (exit 1) unless
  `--download` is given; `--no-download` skips every download step and builds what is already here.
  The interactive "Go?" is the consent itself. A `--bbox` or `--canton` takes every missing tile in
  the selection, whatever the layers, so a selection meant to rebuild uses `--tiles-file` or `--no-download`.
- **The map as a selector for other tools**: `--pick-tiles FILE` opens the same map with an empty
  selection, writes the picked tiles that are **built** (one `E-N` per line) and exits: 0 with a
  file, 1 when the user quit or nothing picked is built. It saves no state, so `--resume` still
  continues the last real selection. `--keys "..."` (the `--snapshot` key script) replays keys
  instead of reading the terminal, for checks. Used by `tools/rebuild-map.sh` (`commands`).
- **Storage location**: `--pick-location` or "Storage location..." under "Go?" lists the repo's
  folders, every ready drive (`<drive>/UnitSportSwitzerland/{data,terrain_chunks}`, free space
  shown) and a typed folder, then asks whether to move the source data, the built tiles or both.
  Saved in `terrain_location.json`, which the game and the server read too
  (`docs/notes/terrain/data-location.md`).
