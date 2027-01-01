# Terrain engines: classic and realistic (#3565)

One command builds a region's Earth leaves with a chosen engine. An engine is an ordered list of passes with options;
both write the same `.cubl` leaves, so the game does not change.

## Command (tools/terrain.sh -> tools/TerrainEngine -> MapCore)

    tools/terrain.sh plan  --town Sion --radius 1 --engine realistic
    tools/terrain.sh build --bbox E0,N0,E1,N1 --engine classic [--set trees.minHeight=5] [--download] [--yes]
    tools/terrain.sh engines | list | clean <name>

- Region: `--town` + `--radius` (km), `--bbox` (LV95 metres, whole km), `--tiles-file`. At most 400 km² unless `--max-km2`.
- `--data DIR` country-wide sources (read only), `--surface DIR` the swissSURFACE3D raster folder, `--out DIR` the regions root,
  `--name` (default `<town or box>-<engine>`), `--jobs`, `--no-cache`.
- Exit codes: 0 done, 1 failed, 2 bad arguments, 3 refused by a safety check.

## Passes, in order

| Pass | Classic | Realistic | Command |
|---|---|---|---|
| heights, buildings | yes | yes | `--cube`, `--cube-buildings` |
| pads | | yes | `--cube-grade pads` |
| roads, sources, places, network | yes | yes | as `tools/build-swiss-region.sh` |
| heightcheck | | yes | the heights to 1 cm, before anything moves them |
| cover | yes | yes | as today |
| townground | | yes | `--cube-grade town`, which has to know the lakes and rivers: after cover, before water |
| water, covernet | yes | yes | as today |
| surfacecover | | yes | `--cube-surface-cover` (never writes or removes Water) |
| trees | scatter | canopy | `--cube-trees` [`--surface-dsm DIR --alti DIR`] |
| fields, addresses, pistes, files, check | yes | yes | as today |

Classic keeps today's stage order (roads before buildings) and is byte-identical to `build-swiss-region.sh`.

## Contracts between the parts

- `SwissCanopy` (tools/TerrainPreprocessor/SwissCanopy.cs): surface minus ground, LV95, thread-safe reads, at most ~1 GB of cache.

      public sealed class SwissCanopy : IDisposable {
          public SwissCanopy(string dsmDir, IReadOnlyList<string> altiDirs, string cacheDir);
          public bool Covers(double e, double n);
          public float Height(double e, double n);   // m above ground, NaN where either source has nothing
      }

- `ICadastreCover` (tools/TerrainPreprocessor/Cadastre/): polygons of land cover in LV95 by box, already mapped to `CoverClass`.

      public interface ICadastreCover {
          IEnumerable<CadastreArea> AreasIn(double minE, double minN, double maxE, double maxN);
      }
      public sealed record CadastreArea(CoverClass Class, IReadOnlyList<(double E, double N)[]> Rings); // outer first, then holes

- `--cube-grade pads|town --cube-out R --cube-box B [--strength 0..1] [--max-change M] [--cube-temp DIR] [--jobs N]`
- `--cube-surface-cover --cube-out R --cube-box B --surface-dsm DIR --alti DIR [--cadastre FILE --canton XX] [--jobs N]`
- New stages are deterministic (same bytes for any `--jobs`) and keep shared leaf edges bit-identical (`LeafWriter`'s seam rule).

## Safety

- Build in `<root>/.staging/<name>`, run `--cube-check-only`, then publish by rename. The previous build of the same name is kept until the new
  one is in place. Only folders holding our own `terrain_build.json` marker are ever replaced or deleted; never through a link or junction.
- One build per name (lock file with PID). Disk and free memory checked first. A cancelled build leaves the published region as it was.
- Snapshots after the long passes, keyed by the pass's arguments, its sources (size, time), the tool's build and the previous key: a second engine or a
  changed option starts at the first pass that differs.

## Untrusted input (injection)

Everything typed, downloaded or read from a file is data, never code, a path or a URL by itself.

- No shell string is ever built: in-process calls or `ProcessStartInfo.ArgumentList`; `terrain.sh` passes `"$@"` on and evaluates nothing.
- Names match `^[a-z0-9][a-z0-9_-]{0,63}$` (Windows device names refused); every path we write is resolved and must stay under its root.
- A value starting with `-` is never taken as an option's value. Engine files: unknown pass or option is an error, every option has a type and a range.
  An engine file cannot name a program, a path or a URL.
- SQL only with parameters; table and column names from constants, never from the file read.
- Downloads: https only, host allowlist (`data.geo.admin.ch`), redirects checked against it, size cap, checksum, file name from a pattern we match.
- Archives: an entry's name is never used as a path; entry count and unpacked size capped. XML: DTDs and external entities off. JSON depth capped.
- Geometry: finite numbers inside LV95's range, ring and point counts capped. Text from data is stripped of control characters before it is logged.

## Cadastre

Off by default. Offline files only, the person fetches them; the tool has no cadastre download. Canton allowlist (GE, FR, BE, ZH and the other cantons
geodienste.ch lists as freely available); VD, NE, JU, LU, NW, OW refused. Land cover only: parcels (`RESF`), EGRID and owners are never read.
Built tiles sent to players may be a redistribution: read the canton's terms first. Tested on synthetic samples only.

## Measured at the end

Sion 2596000,1119000,2598000,1121000, both engines: classic's digest against `build-swiss-region.sh`, `--cube-check`, steps and slopes between road and
facade, trees against the canopy, build time (target: realistic at most 1.5 x classic), pictures from the same viewpoints.
