# OSM import fixtures (#2090)

Small OpenStreetMap extracts (about 1 km² each) for `RoadGen --design-osm-check` and `OsmImportTests`: each must import,
validate and build (`DesignBuild.Run`) with no junction planner falling back.

| File | Place | What it exercises |
|---|---|---|
| `geneva-rive.json` | Geneva, Cours de Rive (46.2010, 6.1535) | signalised junctions, trams 12 and 17 in the street, crossings, sidewalks mapped separately |
| `zurich-langstrasse.json` | Zurich Kreis 4 (47.3770, 8.5240) | a residential grid, one-way streets, trams on Stauffacher- and Badenerstrasse |
| `sion-etoile.json` | Sion, Carrefour de l'Etoile (46.2282, 7.3573) | roundabouts split per arm, buildings |
| `conthey-a9.json` | A9 exit 25 Conthey (46.2128, 7.2966) | motorway carriageways, links, buildings |

**Licence**: © OpenStreetMap contributors, available under the Open Database License 1.0
(https://www.openstreetmap.org/copyright, https://opendatacommons.org/licenses/odbl/1-0/). These files are extracts of the
OSM database (a derived database under ODbL 4.4) and stay under the ODbL; see `docs/notes/tools/osm-odbl-licence.md`.
Fetched from the Overpass API on 2026-11-29 (each file's `osm3s.timestamp_osm_base` gives the data's date).

**Remake** them with `node tools/RoadGen/Design/Osm/fixtures/fetch.mjs [name ...]`: it fetches each box (500 m either way of the
point) with the web app's own query (`tools/traffic-web/src/import/overpass.ts`) and keeps only what the importer reads (its
tags, the nodes in the box and one beyond, buildings whose centre is in the box; Geneva and Zurich without buildings, to keep
them small: `NO_BUILDINGS=geneva-rive,zurich-langstrasse`). The data changes, so a remake can change the check's numbers.
