# A region's living city from OSM, counts and GTFS (#2229, Ontario P7a)

Three stages fill a region built from OSM (London, Ontario) with what the Swiss build takes from
swissTLM3D, GWR and the SBB/TPG feeds. Each writes a file into the leaf dir, read back by the stage
itself. The game reads them from the leaf folder and from every `regions/<name>/` under it (#2237's layout:
London ships beside Switzerland as `<leaves>/regions/london/`), appended: `Interiors/RegionLiving.Load`
(venues, shops, counts) and `TerrainPaths.FindTransitDirs` (the tiles' `transit_lines.json`, then each region's,
a line id once).

| stage | file | game |
|---|---|---|
| `--cube-living --cube-out R --osm-pbf P --cube-geo-box S,W,N,E --temp T` | `venues.tsv.gz` (VenueStage rows + lat/lon), `shops.tsv.gz` (`ShopPointFormat`), `places.json` | `Venues.Region` (matched by leaf on a stand-in tile), `ShopPoints.Region` (an OSM shop sets a Commercial footprint's `OsmShop`, `ShopTables.TypeOfOsm`), places merged into the place search and `/city` |
| `--cube-counts --cube-out R --counts "FILE\|AADT_FIELD\|SOURCE\|YEAR[\|ROAD_FIELD]" ...` | `traffic_counts.tsv` (`TrafficCountFormat`) | `LaneGraph.AssignCounts`: a lane whose 25/50/75 % points lie within 18 m of a parallel counted stretch takes its AADT; `CarWeight` becomes `TrafficCounts.Weight` (AADT / 60 000, 0.05..1) |
| `--cube-gtfs --cube-out R --gtfs ZIP --agency NAME [--lines ..] [--date ..] [--hour 12]` | `transit_lines.json` (the Swiss `TransitLine` model) | the timetabled bus stack unchanged (#2064); a line outside Switzerland gets livery 1, not TPG's. Runs **before** `--cube-network`, which reads the file for the stops' totems and furniture (#3178) |

## Rules

- POI nodes outside every OSM building are moved into the nearest one within 12 m (`VenueStage.SnapReach`), else dropped.
- Chains (`brand` / `brand:wikidata`) lose their name; a cafe with donut or coffee_shop cuisine is the generic
  "Maple Cup". No real brand names or logos.
- Places: OSM `place=*` nodes and areas with a name, size from `population` or the class.
- Counts: City of London traffic volumes (ArcGIS layer 21, GeoJSON; no year field, 2023 data) and MTO's
  Historical AADT (AADT19) for the 401 and 402. A "Neighbourhood" street over 40 000 is dropped as a typo
  (Cheapside St's 110 000); Adelaide St N's 26 000 is real.
- GTFS: each direction's pattern is `Gtfs.Hour`'s, its route the shape most of its trips run (no OSM
  relation, no road lines), the stops placed on it in order (a loop's second pass keeps its own stops), a
  line leaving the built leaves keeping its longest run of stops (at least 5). Heights are the geoid + 260 m:
  the game maps routes onto lanes in plan.

## London's numbers (Dec 2026)

- OSM v4 cache: 129 009 areas, 3 031 POIs read in 146 s. Written: 730 venues, 1 286 shops, 17 places.
  Against Overpass over the same box (42.925–43.03 N, 81.31–81.19 W): shops 1 189 (OSM 1 192), pharmacies
  without a shop tag 42 (42), places 17 (17).
- Counts: 785 + 830 City stretches, 4 MTO; AADT p50 8 000, p90 30 000, max 72 900 (the 401).
- LTC feed `ltc-google_transit-20261211.zip` (service 2026-11-29 to 2027-02-06, typical day 2027-01-05):
  30 of 38 lines at noon, 163 trips an hour; 6 lines run no noon trip, lines 35 and 36 lie outside P2's box.
  Every stop within 60 m of its shape.

## Open

- Bus hours: `Traffic.BusLocalHourAt`, the zone of the line's first stop (P4's rules profile): London's service day
  and night thinning on Toronto time, on the server too. Under the fixed sun (shots, checks) every zone reads Swiss,
  so `--time` is the hour the buses see.
- Routes stand on the leaf mesh (bilinear on the leaf lattice): `MapBusLine` takes a lane only within 6 m of the
  route's height, and a flat geoid + 260 m left most of London unmapped.
- `--buscheck` at King and Wellington (headless, `--traffic 40`): 59 patterns, 17 buses; 180 s: 31 arrivals, worst
  36.7 s late, none early, none missed, none stuck (the full 600 s killed twice by the guard's free-memory floor).
  961 of 1 835 stops on a mapped piece; the rest past the lane graph round the camera.
- Lines 35/36 and the rest of the cut lines come back with a bigger region.
- A real generic livery (today: the catalog operator's plain one).
