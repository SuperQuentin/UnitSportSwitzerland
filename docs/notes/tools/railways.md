# Railways

- **Railways**: `tlm_oev_eisenbahn` carries gauge (`objektart` Normalspur/Schmalspur),
  `anzahl_spuren`, `zahnradbahn` (rack), `standseilbahn` (funicular), `ausser_betrieb`
  and `auf_strasse`. Rendered as a ballast ribbon plus real rail geometry
  (`RoadMeshBuilder.AppendRails`) at 1.435 m / 1.0 m gauge, doubled for two-track lines.
  Sleepers are a shader stripe, not geometry — at 0.65 m spacing they would cost tens of
  thousands of triangles per km for a few pixels.
- **Separate tracks (#2063, `docs/plans/rail-network.md`)**: TLM draws every track as a row of its own. The axis row of a
  double-track line (`achse_dkm` Wahr, `anzahl_spuren` 2, read as `DoubleTrack`) is ONE of the two tracks; the other is its own
  row ~3.8 m off (CH medians: standard gauge 3.8 m, metre gauge 4.0 m; base tunnels: the other tube tens of metres off).
  Drawing the axis as two tracks +-2.2 m put a phantom pair on every double-track line (D:'s Lausanne tiles: 31% of drawn track
  on top of another, TLM's own rows 3%). The network stage's `Network/RailTracks` (before anything reads the lines; not trams,
  not funiculars): an axis with a parallel rail 2.5-6.5 m off (5% of its 5 m samples) or within 60 m (30%) is one track
  (`DoubleTrack` cleared, 4.6/3.6 m width); a row whose nearest parallel rail is mostly an axis is its partner; a lone axis gets
  a generated partner where another line's track ends beside its own ends (snapped onto them), else keeps the doubled drawing.
  Direction of running: left-hand, so a track with its partner on its right runs along its drawing (`RoadRail.Running` +1).
  Ballast half-widths cut halfway to a close parallel track. Written as section `RATR` (`RoadRail`, `road-format-v3`); the
  renderer cuts the ballast, `LaneEdge.Running` starts AI trains the right way. Rails also run through every switch now (a
  junction cap trimmed both tracks at each switch: Lausanne 15 tiles 3,842 -> 3,591 junctions, drawn rail 53 -> 62 km).
  Check: `RoadGen --rail-check --chunks DIR [--tiles e0-e1,n0-n1]`: drawn tracks on top of another (parallel within 2.8 m, 30 m
  clear of segment ends) against the same tiles with each source row as one track; fails past 0.5 points more. Lausanne 15
  tiles rewritten: 7.78% = 7.78%; D:'s: 31.2% vs 3.2%. Stats line `separate tracks (#2063)` in the rewrite log (Lausanne: 51 axes,
  49 partners within 6.5 m, 2 further off, none generated, 105 tracks with a direction, 1.5 s).
- **Sources (#2063 phase 3)**: each rail row now carries its TLM key (uuid, part, along-line metre: `RoadExtractor` reads
  `uuid`, `anschlussgleis` -> `RoadAttrFlags2.RailSiding`). The network stage (`TileRewriter.WithSource`) takes the
  `osm_rail.tsv` row covering a track most (`osm-overlay`): role from OSM `service` (yard, siding, spur, crossover) else `usage`
  (main, branch, industrial) else TLM's siding flag, `maxKmh` from `maxspeed`, the track number from `railway:track_ref`, flag
  `Osm`; and a stable `TrackId` (FNV-1a 64 of uuid and part; a generated partner the axis' with a mark). `RATR` records grew to
  20 B (track number index, track id) with a string table after the pairs; phase 2 readers skip both. The stage log's second
  `separate tracks` line counts OSM matches, numbers, speeds and roles. Debug view `railsource` (`core/debug-menu`).
- **Rails embedded in the road (#124)**: the network stage (`tools/RoadGen/Network/RailRoadOverlap.cs`)
  cuts every ground-level rail (not bridge, tunnel or funicular) where its centreline runs inside a
  carriageway (class Lane or wider, or Platz; untrimmed lines at the #117 planned width and shifted plan, so junction areas count and a
  rail meets the road where it is drawn). That
  piece is flagged ATTR `Embedded`: no ballast, no raised rails
  (`RoadMeshBuilder` skips it), `RailGroove` paint per rail instead (light steel 0.2 m line, the rail head: a dark one vanished in the asphalt; gauge and
  track offsets). The road's own
  paint is cut out of the track zone (outer rail + 0.5 m; a dashed line resumes on its next dash).
  The piece runs on past the road until the ballast's collision core (half its width + 0.3 m)
  clears every carriageway (at most 15 m more): at an oblique crossing a shorter piece let the
  ballast line pull the road edge 13 cm down (seen from a remote car in MP; now smooth). So the
  grooves cross a few metres of flattened verge. Heights: the embedded piece is at the road's height in the file (the collision road blend reads
  it: no bump); the ballast line meets it `RailTop` (0.16 m) lower and blends back to its own
  height over 8 m, so the raised rails (line + 0.18) end flush with the grooves (road + 0.02).
  `LaneGraph` sinks embedded edges by the same 0.16, so a train (lift 0.2) rolls on the grooves.
  Check: `<godot> --path . -- --chunks <dir> --at E,N --trafficcheck[,out.png] --crossing` spawns
  a train on the rail at E,N and fails unless every unit over it has its wheels within 5 cm of the
  groove paint (Martigny 2573090.4,1106156.2: worst 2.2 cm). Rails have their own graph layers
  (`TileRewriter.RailLayer`): before, a level crossing was a road junction that trimmed both
  lines, leaving the track a gap (Martigny-Sion: 46 fewer junctions). TLM `auf_strasse` -> ATTR `OnStreet` (1.5 m wider
  tolerance); a run on such a line or longer than 25 m counts as street running, else a level
  crossing. Self-check: `RoadGen --format-check`.
  - Martigny-Sion (513 tiles): 28 level crossings (360 m), 16 street-running runs (425 m),
    90 groove lines, 25 road lines cut (#114 integration, on the planned widths and Swiss
    paint: 28 crossings, 354 m, 8 road lines cut). TLM `auf_strasse` there: 1,797 m, almost all industrial
    sidings (`anschlussgleis`) in Sion yards 10-70 m from any TLM road, so they keep ballast; only
    235 m lie in a carriageway, among them the metre-gauge Martigny line (~2572200/1106080).
    No OSM `railway=tram` in the region. One height blend is cut by a tile seam (the neighbour's
    piece of the line does not see the run; a small step there).
- **Switches (#2063 phase 4, `Network/RailSwitches`, section `RNOD`, `RoadSwitch`)**: on the tracks as written, where three
  track ends meet (TLM splits a track where another leaves it): the two most opposite legs are trunk and straight, the trunk
  facing away from the third (diverging); hand = its side. Radius from the diverging leg's offset at 10 and 25 m, y = theta s +
  s^2/2R; where TLM draws the leg as a straight diagonal (no credible curvature, 150-5000 m) from its angle 1:n, R = 2.3 n^2
  (Swiss turnouts: 1:9 190 m ... 1:33 2,500 m); speed from the SBB table (`RoadSwitch.DivergingSpeed`, from 90% of each radius).
  Frog where the centres are a gauge + 0.07 m apart. OSM's switch node (along the trunk/straight line, 35 m back to 5 m ahead,
  2 m across) gives kind, ref and toe. Four legs: two straight pairs a diamond or the slip OSM names, one facing three a three-way
  switch; a track end is a buffer stop only where OSM maps one. Records are made in the block frame, handed out by `TileCut`,
  moved by `LeafRecords`, legs tied to the tile's segments (`ResolveSwitchLegs`). `SwitchId` from the legs' track ids.
  Lausanne 15 tiles: 289 turnouts, 10 three-way, 6 diamonds, 14 double slips, 59 buffer stops; radii mostly 400-650 m.
  `RoadGen --switch-check [--min 85]`: OSM switches on heavy rail matched one to one within 35 m of a node or toe: 89.7%
  (median 0.3 m), 81.5% of the same kind. TLM draws a crossover's two switches as one four-way node, so ~90% is its ceiling.
  Trains: `LaneGraph.Switches` (`SwitchSite`: legs' roles and chords 20 m out, `LegOf`, `Allows`); `Traffic.NextTrack` takes
  only legal moves at a recorded switch (trunk to straight/diverging and back; a diamond's pairs; a slip's far side), the 45 deg
  rule elsewhere. Rendering the switch is #2087's (`RoadTile.Switches`).
- **Stations and platforms (#2063 phase 5, `Network/RailPlatforms`, sections `RSTN`/`RPLT`, `RoadStation`/`RoadPlatform`)**:
  stations from TLM `tlm_oev_haltestelle` "Haltestelle Bahn" within 30 m of a `verkehrsmittel` Bahn row (TerrainPreprocessor
  `--rail-stations` -> `<temp>/rail_stations.tsv`; trams and the metro, also "Haltestelle Bahn", left to #1057), id from the ATLAS
  number. OSM `platform`/`platform_edge` ways and multipolygon relations' outer rings (`osm_rail_nodes.tsv`, outline column;
  `covered`/`shelter` tags -> Covered) within
  250 m of a station (its name first): outline sampled every 1 m, an edge where it runs parallel (20 deg) to a written track within
  2.5 m over 15 m or a quarter of its length; From/To the outline projected on the track, offset the median near-side distance, at least 1.60 m (metre gauge 1.25 m: rough
  outlines lie closer than a train's half width, Lausanne's down to 1.16 m); a
  line is a 4 m platform away from its nearest track; edges facing each other an island. A station with none: generated 150 m x
  3.5 m side platforms beside each track within 60 m that has a direction of running (else the nearest), away from its partner,
  1.70 m off (metre gauge 1.35 m); never over a track (left out when tracks stand on both sides) nor over a stretch another
  platform holds (two TLM stops of one station share). Heights 0.55 / 0.35 m unless OSM tags one; the top is the track line +
  0.18 + height. Edges tied per finished tile (`ResolvePlatformEdges`: From/To along the tile's segment, past its ends where the
  platform runs into the next tile). Measured on Lausanne (15 tiles, with the relations): 6 stations, 10 OSM platforms (8 islands, 8 covered), none generated,
  21 edges; OSM offset measured median 1.58 m (p10 1.25, p90 1.84), 8 edges moved out to the least offset; 19 of 21 edges within
  0.5 m of their outline (samples p50 0.18 m, p90 0.54 m); every station with an edge (one sharing a neighbour's). Lausanne
  (8501120): platforms 1/70, 3/4, 5/6, 7/8, all islands. Before the relations were read, 4 OSM and 3 generated.
  `RoadGen --platform-check [--list]`: every station has an edge (its own, or a neighbour's within 150 m), OSM edges against their
  outline. Debug view `platforms`.
- **Signals (#2063 phase 6, `Network/RailSignals`, section `RSIG`, `RailSignal`)**, after the platforms, on the written tracks
  (nodes and moves as the switches': ends within 0.3 m, a leg on within 60 deg of straight):
  - per platform edge and direction an **exit** signal 20 m before the platform track's first switch past its far end (20 m
    past the platform where none comes within 500 m; none toward a buffer stop), and **entry** signals walked back through the
    throat over every legal branch until 300 m pass with no switch (or 1.5 km, or the data's edge): 50 m outside the branch's
    outermost switch, 100 m before the platform with none; a branch running into another of the station's platform tracks, or
    onto a siding, yard, spur or industrial track, has none. Both directions on every platform track. One signal per piece,
    facing and 30 m.
  - **block** signals on tracks with a direction of running (a double track's), facing it, at along-line metre 750 + k x 1,500
    of the track's keys (so tiles and blocks agree), none within 600 m of a station signal of the same facing or 100 m of a
    switch. A single track has none: its block runs station to station.
  - OSM `railway=signal` with `main` or `combined` and a facing (`osm_rail_nodes.tsv`, the facing turned into the TLM row's
    drawing) within 3 m of a track and 150 m of a generated signal of the same facing on the same track (pieces joined through
    plain nodes) takes its place, kind (Combined) and `ref`, one to one, nearest first.
  - Ids: `RailSignal.IdOf(trackId, along-line metre, facing)`. Mast side away from the partner (as the train sees it), else
    left; 2.6 m (metre gauge 2.2 m) from the centre. Tied per finished tile (`ResolveRailSignals`: segment, metres, facing).
  - **No block records in the tiles**: a single track's block is longer than a block's 1 km halo; the game builds blocks over
    the loaded rail graph (`world/traffic-trains`).

