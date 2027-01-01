# Cadastral land cover (#3565, optional)

`tools/TerrainPreprocessor/Cadastre/`: `CadastreGeoPackage : ICadastreCover` reads the land cover of the official
cadastral survey (DM.01-AV-CH / MOpublic) from a GeoPackage a person fetched by hand. **Off by default, the tool
downloads nothing, and it was only tested on synthetic files** (`CadastreCoverTests`), never on a canton's data.

## Fetching a file by hand

1. Check the canton below and read its terms. Attribution is usually required, and built tiles sent to players may
   be a redistribution of the data.
2. On <https://geodienste.ch/services/av> choose the canton and the GeoPackage download in LV95, by hand, once: no
   script, no bulk loop over cantons. Keep the file outside the repo.
3. `dotnet run --project tools/TerrainPreprocessor -c Release -- --cadastre-check FILE --canton XX [--cube-box minE,minN,maxE,maxN]`
   prints areas per class and what is skipped, and writes nothing. Exit 2 bad arguments, 3 refused canton.

## Access per canton

AV topic of <https://geodienste.ch/info/services.json> (`publication_data`, `opendata_terms_data`), read 2027-01-01.
`CantonPolicy` allows only the "free" ones.

| Access | Cantons |
|---|---|
| Free, attribution required | AG, AI, BE, BL, BS, FR, GE, GR, SZ, TG, TI, UR, VS (some communes only), ZG |
| Free | AR, GL, SH, SO, ZH |
| Free, no open data terms stated | SG |
| Refused: approval needed | JU (the canton states under 10 ha is free), LU, NW, OW |
| Refused: approval and paid contract | NE |
| Refused: approval, order at viageo.ch | VD |

The manifest attribution is `source: official cadastral survey, canton XX`. **Unverified**: no canton's own wording
was read; each canton's `terms_of_use_data` link in services.json has it.

## What is read

Only the `LCSF` layer: a class column (`Art` German, `Genre` French, `Genere` Italian, the field names of the
geodienste.ch WFS schema; `Bodenbedeckungsart` of DMAV) and the geometry, in EPSG:2056, with its R-tree. Parcels
(`RESF`), EGRID and owners are never read. Polygons keep holes; arcs are stroked to 0.1 m.

Values (`CadastreClasses`, from the DM.01 models in German, French and Italian and the DMAV value table; dotted
paths, case and accents ignored): buildings and standing or flowing water are skipped; road, sidewalk, railway and
other paved -> PavedArea; traffic island -> TownPaving; airfield -> Runway; basin -> Pool; garden -> Park; field,
meadow, pasture, other greened -> Open; vines -> Vineyard; other intensive -> Orchard; moor, reed -> Wetland;
closed forest -> Forest; wooded pasture -> OpenForest; other wooded -> Woodland; rock, glacier, scree, quarry as
named; other bare ground -> LooseRock. Anything else is skipped and counted (sanitised).

**Unverified**: which spelling geodienste.ch writes in a real GeoPackage (enumeration name or a translated text),
and its table and geometry column names. A first real file is checked with `--cadastre-check`; unknown values show
there and go into `CadastreClasses`.

## Limits on the file

Read only, immutable URI, no extensions, `trusted_schema` off, SQLite limits; real tables only (no view, no other
virtual table); names from the file are matched against constants, never put into SQL. A geometry is 8 MB, 1000
parts, 5000 rings and 500,000 points at most, coordinates inside LV95; a bad one is skipped and counted. A layer
without its R-tree or not in LV95 is refused.
