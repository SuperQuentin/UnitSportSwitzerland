# OpenStreetMap overlay (#118)

- **What**: optional build-time input for the road network stage (#115). OSM ways are conflated
  onto swissTLM3D road lines (`tlm_strassen_strasse`) and only their attributes are kept: one-way,
  lanes, width, sidewalks, cycleways, turn lanes, roundabout, tram. TLM geometry, heights,
  bridges and tunnels are never touched. The road network stage reads
  `<temp>/osm_overlay.tsv` when it exists (`OsmOverlayReader`): per output segment it takes the
  row overlapping its along-line interval most (>= half of it) and fills v3 one-way (only where
  the divided-carriageway inference gave none), lanes, width, sidewalks (1.5 m), cycleways
  (lane 1.5 m, track 2 m), roundabout, tram, and a placeholder Urban (sidewalk mapped, or
  `highway` residential/living_street/pedestrian) until #119. Martigny-Sion: 32,808 of 38,386
  road segments, 475 of 513 tiles flagged Osm. Without the file the build has no OSM data.
- **Commands**:
  `TerrainPreprocessor --out <chunks> --tlm <gpkg> --osm-overlay <data>/osm/switzerland-YYMMDD.osm.pbf [--tiles-file f]`
  covers the manifest's tiles (or the tiles file) and writes `<chunks>_temp/osm_overlay.tsv` and
  `osm_overlay_report.txt` (and `osm_nodes.tsv`, below; and `osm_tram_stops.tsv`, #1057: `railway=tram_stop` and tram stop positions, `tram-approaches`). `--osm-check` is the self-check
  (synthetic lines and a synthetic crossroads for the nodes file, exit 1 on failure). `--out` is
  read for its manifest when there is no `--tiles-file`, and for its heights (OSM nodes converted on the built ground, `GeoInput`, #1507); `--temp` sends the output elsewhere.
  MapSetup: `--layers roads,osm` (never implied by `all`); the download is `swiss_data.py osm`.
- **Download gotcha**: Geofabrik's `switzerland-latest.osm.pbf` answered with a 301 to itself
  (2026-09). `swiss_data.py osm` reads the `europe/` index and takes the newest dated
  `switzerland-YYMMDD.osm.pbf`, falling back to `-latest`. MapSetup skips the download when any
  `switzerland-*.osm.pbf` is in `<data>/osm/` (delete it to refresh). The PBF itself is not
  clipped (that needs osmium); the overlay file is the clip, it only holds the region's lines.
- **Reader**: `PbfReader.cs`, no package. OsmSharp 6.2 builds on Linux without GDAL, but read the
  CH extract in 238 s single-threaded and pulls 33 transitive packages (protobuf-net 2.3 and
  netstandard1.x shims). The hand decoder (zlib only, parallel blocks) reads it in ~7 s.
  Gotcha found writing it: `_p += (int)Varint()` reads `_p` before `Varint()` advances it.
- **Matching** (`OsmOverlay.Conflate`): each TLM line is sampled every 5 m; a station takes the
  nearest OSM segment within half the TLM width + 5 m whose heading is within 30 degrees (either
  way round; the sign gives the direction). Runs of one way in one direction are kept when
  >= 15 m or >= half the line; a line is "matched" when kept runs cover >= 50% of it.
  `railway=tram` ways are matched separately and only set the `tram` column.
- **Conflicts** (TLM wins, listed in the report): on a `richtungsgetrennt` line the traffic
  direction is inferred from the partner carriageway (right-hand traffic: the partner lies on
  the left, the way LaneGraph does it). An OSM one-way the other way round, or an OSM two-way
  way on a divided line, is logged and its `oneway` emptied. Most are short runs in
  interchanges; the long ones are a TLM carriageway matched to the OSM way of the other one.
- **Split approaches** (#1760): where OSM draws a street's two directions as two one-way ways (the in and out
  branches round a splitter island before a roundabout, a flared approach) and TLM one undivided line between them,
  a station's nearest way is only one branch. Taking its one-way made the line one-way and cut the other direction
  off (the Versoix roundabout had no exit toward Nyon, so Geneva had no legal way north). `SplitBranch` looks for a
  second parallel one-way whose traffic runs the other way, on the line's other side (each at least 0.5 m off it).
  Such a run is one two-way row (`MergeSplit`): each direction's lanes, turns, speed, bike lanes, destinations and
  side attributes come from the branch that carries it, with no width. Each merge is listed as a conflict ("merged
  two-way"). D: region (825 tiles, 2026-10 extract): 1,304 merges, 37.6 km
  (984 of 30 m or less, 32 over 120 m). The long ones are TLM single lines under an OSM dual carriageway: Geneva's
  `{9F9DC7C0-...}` (6m Strasse, not `richtungsgetrennt`) had -1/+1/-1 along its 295 m as the nearer branch flipped.
  A one-way street beside a parallel one on the same side stays one-way (`--osm-check`'s couplet case). Verifying a
  change like this: `world/lane-query` (a scratch rebuild before/after, then the long drive's route on both).
- **Key for #115**: `uuid` (TLM `tlm_strassen_strasse.uuid`, braces included, unique per row)
  + `part` (index of the LineString inside the MultiLineString, 0 almost always) + `[from_m, to_m]`
  = 2D distance along that part **from its first vertex in TLM drawing order**, 0.1 m. RoadExtractor
  densifies and RoadGen may split or trim lines, so the stage should carry the uuid and the
  source along-line distance on each piece and take the rows overlapping it.
- **File** (`osm_overlay.tsv`, v2 since #711): line 1 `# osm_overlay v2 osm=<pbf> tlm=<gpkg> bbox=...`, line 2
  the header, then one row per interval sorted by uuid (ordinal), part, from_m. Same inputs give
  byte-identical output (checked, 6 and 3 jobs). Columns: `uuid part from_m to_m osm_way dir`
  (`+` OSM drawn like TLM) `highway` (OSM value) `oneway` (`1` with TLM drawing, `-1` against,
  `0` two-way, empty = unknown or dropped by a conflict; `junction=roundabout` and
  `highway=motorway` imply one-way) `lanes lanes_fwd lanes_bwd width` (metres) `sidewalk_left
  sidewalk_right cycleway_left cycleway_right` (OSM values, e.g. `yes/no/separate`,
  `lane/track`) `turn_lanes_fwd turn_lanes_bwd roundabout tram maxspeed_fwd maxspeed_bwd`. Every per-side and
  per-direction column is already in TLM's drawing direction (swapped when `dir` is `-`).
- **`bicycle:lanes`** (v3, #854): `bicycle_lanes_fwd bicycle_lanes_bwd` after `maxspeed_bwd`, the values as OSM has them
  (`:forward`/`:backward`, else `bicycle:lanes` on a one-way, as `turn:lanes`), left to right as the riders see them. The
  junction planner reads where the `designated` lane lies (`junction-planner`: between the through lane and a right pocket,
  or at the kerb). `OsmOverlayReader` reads v1 and v2 too (empty). Existing overlays are v2: regenerate to get it.
- **Trolley wire** (v6, #1107): `trolley_wire` after `bus_right`: `1` for OSM `trolley_wire=yes`, `0` for `no`, empty unknown;
  the reader's `RoadAttrFlags2.TrolleyWire` (`catenary`).
- **Profile** (v7, #2113, `roadgen-design-model`): `profile` after `trolley_wire`, an explicit cross section's strips
  (`ExplicitSection.Text`, e.g. `walk:200|car:300:-|car:325:+|bike:150:+|walk:200`, cm), empty none. Only RoadGen's design compiler
  writes it, and only for a design with a profile; the reader's `Row.Explicit` (sides, width and lanes from it).
- **Zone** (v9, #2523, `street-signs`): `zone` after `parking_right`, the signed zone (`OsmSpeed.Zone`): `20` Begegnungszone
  (`highway=living_street`, `zone:maxspeed=CH:20`), `ped` Fussgängerzone (`highway=pedestrian`), `30` Tempo-30-Zone
  (`zone:maxspeed=CH:30`, older `source:maxspeed`/`maxspeed:type=CH:zone30`, and a plain `maxspeed=30` on a residential or
  unclassified street unless `source:maxspeed=sign`: mappers seldom tag the zone), `50` the built-up area (`CH:urban` there or in
  `zone:traffic`), empty none. The reader's `Row.Zone` goes into the road record's `Zone`, beside the limits per direction
  (`SpeedForward/Backward`, from `maxspeed_fwd/bwd`), both in ATTR's 36-byte record (older tiles: none).
- **Surface** (v10, #2282, `street-ground`): `surface` after `zone`, OSM's `surface` folded into three grounds
  (`OsmSurface.Of`): `sett` (setts, cobbles), `paving` (paving stones, concrete plates, bricks), `asphalt`; empty for the rest
  (concrete, gravel, unknown). The reader's `Row.Paving` goes into the road record's `Paving`, ATTR's last byte (the zone's
  4 B had it spare: the record stays 36 bytes, older tiles read `Unknown`).
- **Kerbside parking** (v8, #2258, `kerbside-parking`): `parking_left parking_right` after `profile` (which the preprocessor
  now writes, empty), in TLM drawing order: one word per side (`OsmOverlay.Parking`: `parking:<side>` with its `:orientation`,
  else the older `parking:lane:<side>`), empty unmapped; the reader's `Row.ParkingLeft/Right`.
- **Bus lanes** (v5, #1107, `bus-lanes`): `bus_left bus_right` after `destination_lanes_bwd`, `+`/`-`/empty: a bus lane on TLM's
  left/right edge, its buses with or against TLM's drawing (`OsmBusLanes`: busway, psv:lanes/bus:lanes, lanes:psv/lanes:bus).
- **`destination`** (v4, #1110, `direction-signs`): `destination_fwd destination_bwd destination_lanes_fwd
  destination_lanes_bwd` after `bicycle_lanes_bwd`, OSM's values (`;` between names, `|` between lanes), per direction as
  `turn:lanes` (`destination` alone follows the way unless it is a one-way the other way). A gantry's signs take them where
  SITG has none. Geneva maps them on motorways and links only (58 ways); CH 4,725 ways, 1,401 with `destination:lanes`.
- **`maxspeed`** (v2, #711): km/h per direction, from `maxspeed:forward`/`:backward`, else `maxspeed`
  (`OsmSpeed.Kmh`: a number, `N mph`, `CH:urban` 50, `CH:rural` 80, `CH:trunk` 100, `CH:motorway` 120,
  `walk` 10; empty for `none`, `signals` or anything else). `OsmOverlayReader` reads a v1 file too
  (`MaxSpeed` 0). Sion test tiles: 1,775 of 3,601 intervals carry one; 93% of the main-road approaches
  with a right turn. Used for right-turn pockets (`unify-junctions`).
- **`turn:lanes`** (#347): `OsmOverlayReader.Row.TurnLanesFwd/Bwd` parse the two columns per lane
  (`RoadGen/Import/TurnLanes.cs`, `TurnMove` flags: left/slight/sharp, through, right/slight/sharp,
  reverse, merge_to_*, `None` for an empty lane or `none`, `Unknown` otherwise). Each list keeps
  OSM's lane order, left to right as the drivers on it see it. Read, not used yet (#348).
- **Numbers**, Martigny-Sion (tiles E 2570-2595, N 1104-1121, 30,085 TLM lines): 8.7 s total
  (OSM read 6.7 s warm cache, 16.5 s cold), peak working set 1.6 GB (server GC). Matched lines:
  motorway 100%, 10m/8m/6m/4m/3m Strasse 98/99/97.5/97.5/95.5%, 2m Weg 85%, 1m Weg 71%,
  Verbindung 28%. One-way intervals on 1,666 lines (1,086 plain one-way streets, 390 roundabout
  lines); lanes on 1,860 lines, sidewalks 668, cycleways 525, turn:lanes 134; 67 conflicts
  (Riddes alone: 6).
- **Ceiling**: every node within one tile of a built tile is held in memory, fine for a region,
  ~2 GB for the whole country (two passes would fix it).
- **Only what the built tiles need** (#678, `tile-region-reads`): the TLM lines and the OSM nodes
  one tile around the built tiles, not the whole box, so a map made of separate areas has no rows
  for the gaps between them. The step prints what it reads and how long each part took.

## Signals, bike boxes, turn restrictions (#347): `osm_nodes.tsv`

- **What**: the same `--osm-overlay` run writes `<temp>/osm_nodes.tsv` (`OsmNodes.cs`) beside the
  overlay: nodes with `highway=traffic_signals` or `crossing=traffic_signals` (pedestrian-only
  signals too), `cycleway[:left|:right|:both]=asl` nodes, and `type=restriction` relations
  (`restriction` or `restriction:motorcar` = `no_left_turn no_right_turn no_straight_on no_u_turn
  only_left_turn only_right_turn only_straight_on`). Nodes and via nodes inside the region box
  only. Nothing reads it yet (#348, #349); `RoadGen/Import/OsmNodesReader.cs` is the reader.
  MapSetup reruns the overlay step when either file is missing.
- **Reader**: `PbfReader.Filter` also keeps chosen tagged nodes (dense `keys_vals`, only turned
  into tags when a wanted key shows up) and chosen relations (members: type, ref, role).
- **Snapping a node**, car ways (`motorway..service`, `busway`, `*_link`) first, then any way:
  1. **overlay row**: rows of the ways through the node; the TLM line passing nearest (within
     half its width + 10 m), the row whose interval holds the projection preferred (30 m slack);
  2. **way geometry**: the way's direction at the node (10 m each side) against the nearest
     parallel TLM line (30 deg, as the conflation). Needed because Geneva splits ways at every
     junction (restrictions require it): the stubs are under the 15 m run rule, so not conflated;
  3. **nearest line**: any TLM line within half its width + 10 m, no direction.
  `junction`: `node` when car ways meet at the node (degree >= 3: 2 per way passing, 1 per way
  ending), else `approach` when the projection is within 30 m of a TLM line end, else `mid`.
  `line_end` and `end_e end_n` name that end (also for `node` within 30 m), for the network stage
  to match its junction node. A TLM line is split at every attribute change, so an end is not
  always a junction. `dir`: `traffic_signals:direction` (else a plain `direction`) translated with
  the way's direction against TLM (row `dir`, or the way-geometry match): `+` faces traffic in TLM
  drawing order, `-` against, `both`, empty = untagged or placed by nearest line. Geneva: 82% of
  the directed approach rows face their `line_end` (the rest: far-side heads, non-junction ends).
- **Restrictions**: via-way relations are dropped and counted. From- and to-way each map to the
  TLM line end nearest the via node within 30 m: by the way's overlay rows (the row's interval
  must reach within 30 m of that end), else by the way's direction leaving the via node against
  the line's direction leaving its end (30 deg). The row sits on the from-line at its end.
- **File** (`osm_nodes.tsv`, v1): line 1 `# osm_nodes v1 osm=<pbf> tlm=<gpkg> bbox=...`, line 2 the
  header, rows sorted by kind, uuid (ordinal), part, along_m, osm_id; byte-identical reruns
  (checked, 16/3 and 16/5 jobs, Debug/Release). Columns: `kind` (`asl|restriction|signal`)
  `osm_id` (node, or relation) `e n` (node / via node, LV95 0.1 m) `uuid part along_m` (from-line
  for a restriction) `junction` (`node|approach|mid|via`) `line_end` (`start|end|` empty) `end_e
  end_n` `dir` `value` (restriction only) `to_uuid to_part to_end` (restriction only) `tags`
  (`k=v;k=v` sorted, of `highway traffic_signals traffic_signals:direction direction crossing
  button_operated traffic_signals:sound traffic_signals:vibration cycleway*`, or `except=` for a
  restriction; a `;` inside a value is written `,`). A node that is both a signal and an asl gives two rows.
- **Report** (`osm_overlay_report.txt`, "OSM nodes"): signals read (highway / crossing-only / with
  a direction), per `junction`, unmatched; asl likewise; restrictions read, mapped, via-way,
  unmatched, other values, outside the region; per value; how each was placed and why the
  overlay row did not do it; TLM lines with turn:lanes.
- **Numbers** (2026-10-01 extract): Geneva, tiles E 2498-2503 N 1115-1120 (36 tiles, more than
  the commune): 2,123 signal nodes (1,100 `highway=traffic_signals`, 1,023 crossing-only, 526 with
  a direction): 24 on a junction node, 2,044 approach, 51 mid-block, 4 unmatched; placed 1,679 by
  row, 411 by way geometry, 29 by nearest line. 43 asl (42 approach). 827 restrictions: 703
  mapped (no_left_turn 302, only_straight_on 200, no_u_turn 75), 3 via-way, 121 unmatched (47
  malformed). turn:lanes on 691 lines. Sion, E 2591-2595 N 1118-1121: 34 signals (17 highway, 4
  with a direction): 9 junction node, 25 approach; 10 asl; 154 restrictions, 105 mapped, 5
  via-way, 43 unmatched; turn:lanes on 69 lines. The OSM read took 20-45 s on a loaded machine,
  as long as main's reader at the same time.

## Rails (#2063 phase 3): `osm_rail.tsv`, `osm_rail_nodes.tsv`

- **What**: the same `--osm-overlay` run ends with `OsmRail.Run` (`tools/TerrainPreprocessor/OsmRail.cs`, its own PBF pass
  and filter, one call line in `OsmOverlay.Run`): OSM `railway=*` tracks (rail, narrow_gauge, light_rail, subway, tram,
  funicular, monorail) conflated onto swissTLM3D's `tlm_oev_eisenbahn` rows, which draw the same tracks (phase 1: 90-95% of
  TLM samples within 0.5 m of an OSM track). Stations every 5 m along the TLM part; the nearest OSM track segment within 1.5 m
  and 20°; runs of one way in one direction kept when 10 m or half the part. TLM geometry is never touched.
- **`osm_rail.tsv`** (v1): `# osm_rail v1 osm=... tlm=... bbox=...`, the header, rows sorted by uuid (ordinal), part, from:
  `uuid part from_m to_m osm_way dir railway usage service track_ref maxspeed electrified gauge name` (keys as the road
  overlay's: metres along the part from its first vertex in TLM drawing order; `dir` `+` OSM drawn like TLM).
- **`osm_rail_nodes.tsv`** (v1): `kind osm_id e n uuid part along_m dir value ref tags outline`. Kinds: `switch` (value
  `railway:switch`, ref `railway:ref`), `signal` (value its kinds: main, distant, combined, ...; `dir` `+`/`-` its facing in
  the TLM row's drawing direction, from `railway:signal:direction` and its OSM way's direction at the node, or `both`),
  `buffer_stop`, `crossing`, `station`; snapped onto the nearest TLM rail row within 3 m (`uuid part along_m`, empty when
  none); `platform` / `platform_edge` ways as an outline `e,n;e,n;...` with `ref` and `height` (value), matched to tracks by
  the network stage (phase 5). Phase 5 also reads platforms mapped as `type=multipolygon` relations (`railway=platform` or
  `public_transport=platform`; Lausanne's, Renens', Prilly-Malley's SBB platforms): a first PBF pass finds them, the second keeps
  their member ways (`KeepWayId`, as `OsmFields`), each outer ring (`OsmFields.JoinRings`) is a `platform` row with the
  relation's id and tags plus `osm_type=relation`; inner rings are ignored. The tags column also keeps `covered` and `shelter`
  (the platform's Covered flag). Lausanne scratch region: 90 platforms, 10 of them relations; 20 s.
- **Report** `osm_rail_report.txt`: TLM km matched per means of transport, each attribute's share of the matched km, nodes per
  kind and how many lie on a TLM row. Lausanne scratch region (63 tiles, 2026-10 extract): Bahn 124.8 km, 90% matched; Metro
  91%; track_ref 49% of matched km, maxspeed 60%, usage 36%, service 40%; 387 switches (345 default, 41 double slips), 245
  signals all with a facing, 96 buffer stops, 80 platforms; 10 s.
- **Read by** RoadGen's `Import/OsmRailReader` (loaded beside the road overlay by `RegionData`), applied in
  `TileRewriter.Tracks` (`railways`): role, speed, track number into `RATR`. `--osm-check` runs `OsmRail.SelfCheck` too.
