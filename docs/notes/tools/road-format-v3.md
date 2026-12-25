# `.road` format v3 (#115)

- **Shape**: every v2 byte unchanged (header, segments, junctions), then `sectionCount u32` and
  sections `tag u32 (FourCC) + byteLength u32 + payload`. A reader skips unknown tags by length,
  so a later issue adds a section (turn lanes, ...) with no version bump and old game builds
  still load the file. v1/v2 decode as before (attributes all zero, no layers).
  Code: `tools/TerrainFormat/RoadFormat.cs` (types), `RoadCodec.cs`; self-check
  `RoadGen --format-check`.
- **Header flags word** (reserved before v3): `Osm` (1) = some segment carries OSM attributes,
  the tile is an ODbL derived database; `Network` (2) = written by the network stage. A v3 tile
  without `Network` is raw extractor output, the only valid stage input.
- **Record size** (#120): 32 B, the 24 below plus per side `shiftStartCm, shiftEndCm u16` (left
  then right): the side starts that far out from the ribbon's edge, linear along the segment (a
  turn lane's widening lies between). Readers accept 24 and skip anything past what they know.
- **`ATR2`** (always, #116b; replaces `ATTR`, which readers still accept): `distinct varint`
  (7-bit, `BinaryWriter.Write7BitEncodedInt`), `recordSize u8` (24; readers skip a longer
  record's tail), the distinct records, then one varint index per segment. Record layout = the
  `ATTR` record below. Region: 2.25 -> 0.37 KB/tile raw (most segments share a few records).
- **Bus lanes** (#1107, `bus-lanes`): the ATTR record's last pad u16 (offset 22) holds each side's bus lane width in dm (left low
  byte, right high), `RoadAttrFlags` bits 13/14 a lane running against its side's usual way, bit 15 `BusOnly`; zero without one.
- **`ATTR`** (always): `count u32` (= segments), `recordSize u16` (24; readers skip a longer
  record's tail), pad u16, then per segment, in drawing direction:
  `flags u16` (`RoadAttrFlags`: Urban, Roundabout, Osm, Tram, YieldAtStart, YieldAtEnd,
  OwnerFederal, OwnerCanton, OnStreet = TLM `auf_strasse` rail, Embedded = rail piece inside a
  carriageway, #124 `railways`, PavedBed = tram track laid in town paving, #119), `oneWay i8` (+1 with drawing, -1 against, 0 both/unknown),
  `layer i8` (TLM `stufe`, else bridge +1 / tunnel -1), `lanesFwd u8`, `lanesBwd u8` (per
  direction; a one-way segment has all its lanes in its travel direction; 0 = none/unknown),
  `priority u8` (high nibble `verkehrsbedeutung` rank 0..3, OSM highway where TLM has none; low
  nibble 12 - class), pad u8, `widthCm u16` (paved carriageway width, = `RoadSegment.Width`, both
  decided by the network stage: rules in `road-widths-lanes-oneway`; lanes lie inside it by
  `RoadCrossSection`), left and right side 6 B each: `sidewalkDm, bikeKind, bikeDm, kerbCm,
  vergeDm, pad`, pad u16.
- **`RPRF`** rules profile (#2482): written only by `RoadCodec.Encode` (a whole `.road` file, never a leaf's body: a leaf has
  its profile) and only when the tile's `Profile` is not Switzerland: version u8 (1), `RulesProfileId` u8. Read into
  `RoadTile.Profile`, so a tile built under other rules (the signal test region's Ontario zone, `signal-test-region`; any
  `--rules` run) tells the game, on every peer, which rules hold there. Swiss tiles carry none: their bytes are unchanged.
- **`PNT2`** paint (#116b; replaces `PANT`, still read): `styleCount varint`, styles of 19 B
  (`shape, type, variant u8, rgba u32, width, dash, gap f32`), `count varint`, per primitive a
  varint `style * 2 + kind`. Kind 1, a line **along a segment** of the tile: `segment varint,
  offset zigzag-varint mm, from varint cm, to varint cm (0 = to the end)`; the decoder rebuilds
  the vertices with `RoadPaintGeometry.Along` (segment line offset like the ribbon edges, bridge
  lift, cut, 2 cm Douglas-Peucker), the same call the network stage made, so the game draws the
  stage's exact vertices (`RoadGen --rewrite` re-decodes every tile: "0 decoded differently").
  Kind 0, geometry (rail grooves, #121 teeth and give-way lines, anything not along a segment):
  `vertexCount, indexCount varint`, xyz as zigzag-varint mm deltas from the previous vertex
  (first from 0), varint indices. In memory a referenced line is a `RoadPaint` with `Segment`
  set (`RoadPaint.AlongSegment`); a reference to a segment the tile no longer holds is written
  as geometry. Region: PANT 1.03 -> 0.09 KB/tile raw, 0.74 -> 0.06 deflated.
- **`PANT`** paint (#116, pre-#116b, still read): `count u32`, per primitive `shape u8` (0 polyline ribboned at runtime,
  1 triangle list), `type u8` (`PaintType`: WhiteSolid, WhiteDashed, YellowDashed, YellowSolid,
  SharkTooth, Arrow, BikeSymbol, StopLine, GiveWayLine, RailGroove, Hatch), `variant u8`
  (arrow bits Left/Straight/Right), pad, `rgba u32`, `width f32`, `dash f32`, `gap f32`,
  `vertexCount u16`, `indexCount u16`, xyz f32 vertices, u16 indices. Tile-local, heights on the
  surface painted (a bridge deck's included: + `BridgeLift` 0.15). Colour sRGB. A polyline's
  dash pattern starts with a dash at its first vertex (the writer phases it by where it starts
  the line, `road-markings`); `dash` 0 = solid. Written by `PaintEmitter` (#116): white lines
  and `RailGroove` (#124, one line per rail of an embedded piece, colour 0x9A9893); #120/#121/#123
  add types through the same layer.
- **`PPRP`** point props (#121 yield sign, #122 roundabout sign): `count u32`, `recordSize u16`,
  pad, records of 24 B (#1057: type 9 `TramStop`, a tram stop sign beside its track, facing its trams): `type u8, variant u8, flags u16 (Solid), x, y (foot), z, heading
  (rad about +Y, 0 = -Z), height f32`.
- **`LPRP`** linear props (#125 retaining walls fill/cut, #126 Guardrail/Fence/MedianDouble):
  `count u32`, per prop `type u8, variant u8, flags u16, thickness f32, param f32 (type-specific,
  e.g. post spacing), pointCount u16, pad u16`, then x, y (foot), z, height f32 per point. A
  wall run whose height varies along it is one prop.
  Retaining walls (#125, `road-embankments-walls`): `RetainingWallFill`/`Cut`, points every 2 m
  on the FACE line, y = foot, height = top - foot; the solid lies on the LEFT of the point order,
  `thickness` (3 m) deep, open air on the right (a fill wall runs with its road on its left, a cut
  wall with it on its right); `flags` Solid; `variant` 0 generated, 1 a surveyed TLM wall stands
  there (frees the ground, not drawn). A railing on a wall (#126) goes on the face line at the top.
  Region: 2,933 walls, +1.5 KB/tile raw (+2.9 %).
- **Sidewalks (#119, `urban-streets`)**: ATTR `Urban`, per side `sidewalkDm` and `kerbCm` (12, 0 =
  flush) are written by `StreetPlanner`; a segment is split wherever a side's sidewalk changes.
- **Bike infrastructure (#120, `bike-infrastructure`)**: per side `bikeKind` (`Lane` painted in
  the carriageway, `Track` path at sidewalk height, `TrackMid` halfway down), `bikeDm`, `vergeDm`
  (grass between carriageway and path) and `bufferDm` (grass between path and sidewalk; the side's
  former pad byte, older readers skip it); `RoadStreetSection` lays the bands out. Paint:
  `YellowDashed` lane and path lines, `BikeSymbol` as a 1 m line along the segment (`Width` = size
  across, `Variant` 1 = reversed, glyph built by `RoadPaintGeometry.BikeSymbol`), `BikeCrossing`
  (12) a wide red polyline across a junction. A line offset past the carriageway edge lies on
  that side's profile.
- **`APRP`** area props (#122 island, splitter island; #119 junction-corner sidewalk, written by
  `CornerPlanner`: height = kerb, Solid when kerbed):
  `count u32`, per prop `type u8, variant u8, flags u16, height f32 (raise above the vertices,
  e.g. 0.12 kerb), vertexCount u16, indexCount u16`, xyz vertices, u16 indices.
- **`SGNL`** traffic lights (#349/#350): `RoadSignal` in `SignalPlan.cs`, rules in `traffic-signals`. #1057: group kind 6 `Tram` (tram bar heads), pole flag 32 `Tram` (the pole carrying them); older readers draw nothing for them.
- **`LANE`** lanes per approach (#353, `RoadApproach.cs`): one record per approach with a #123
  left pocket (lights or not), a #348 right pocket, or lights, in the junction's home tile.
  `count u32, version u8` (1; a reader skips a version it does not know, a build before #353 the
  tag), per record `x, y, z f32` (the stop line's middle as `SGNL` stores it, else the middle of
  the approach lanes at the pocket's stop bar), `heading f32` (the arm's outward heading, as
  `SignalArm`), `signal i16` (index into the tile's `SGNL` records, -1 none), `arm u8` (plan arm),
  `banned u8` (`SignalMoves` an OSM restriction forbids), `laneCentre f32` (the original lane's
  centre right of the segment's centre line), `laneCount u8`, lanes left to right of 18 B:
  `offset, fullFrom, taperFrom, stopBehind f32, moves u8, kind u8` (offset right of the original
  lane at the line; full width from `fullFrom` m before the line; opens or starts moving at
  `taperFrom`; stops `stopBehind` behind the line, a bike box 4 m, an advanced bike line -3 m;
  `Car`, `Bike` or `Tram`, #1057: where a tram track crosses the line, `tram-approaches`). Geneva: 815 records, +1.46 KB/tile raw, 0.75 deflated alone. Tier 0:
  `TerrainFormatTests.Road_lane_section_*`.
- **`TRNS`** transitions (#818, `RoadTransition.cs`, `junction-planner`): `version u8` (1; a reader skips a version it does not
  know, a build before #818 the tag), `count varint`, per transition `segment varint` (a whole segment of the tile, flagged
  `RoadAttrFlags.InTransition` = 1 << 12), `stationCount varint`, stations as varint cm deltas from the segment's first point (plan
  metres, the first 0, the last its length), the centre line's offset per station (zigzag cm, right of the drawing), `anchor
  varint` (strips before it stack out left of the centre line), `stripCount varint`, per strip left to right along the drawing
  `kind u8` (`StripKind`), `id varint`, `travel i8` (+1 along the drawing), `moves u8`, `flags u8` (SharedWithBikes), its width
  per station (varint cm); then `lineCount varint`, per line `type u8, rgba u32, width, dash, gap f32, boundary varint` (the
  strip on its right), `offset zigzag mm, from varint cm, to varint cm (0 = to the end)`: a polyline the decoder rebuilds with
  `RoadPaintGeometry.AlongTransition` and appends to the tile's paint (so they come back after PNT2's; `PaintInFileOrder`). The
  game builds the piece from it (`SegmentSections`: carriageway edges and bands per point, kerb heights and the path's kind
  from the segment's sides); an older build ignores both and draws the plain street. Self-check `--format-check`. A street
  with an explicit cross section (#2113, `roadgen-design-model`) is a transition of two stations, its strips constant; its
  `StripKind`s include `Parking` (8) and `Tram` (9), in the carriageway with no traffic, and `BusLane` (10, #1107) (an older build reading one draws asphalt).
- **`JPTH`** junction paths (#818 phase 5, #709, `RoadJunctionPath.cs`, `junction-planner`): `version u8` (1; skipped whole when
  unknown), `count varint`, per path `junction varint` (the core's cap in the tile), its two ends (`x, y, z, offset` zigzag cm: where
  the arm's road meets the mouth on its centreline, tile-local, possibly just past the tile's edge, and the lane's offset right of
  a driver arriving on that arm), `move u8`, `kind u8` (car, bike, path, tram: #1057, its ends on the track's line, `tram-approaches`), `signal zigzag` (the SGNL record, -1 without lights), `group
  u8`, `width, toWidth varint cm`, `pointCount varint`, points as zigzag cm (the first absolute, then deltas). Ends are positions,
  not segments, so a path reaches a road in the next tile; the game ties them to road ends by position, as road ends to each other.
- **`CPAR`** conflict lines and pairs (#979, `RoadConflictPair.cs`, `traffic-signals`), after `JPTH`: `version u8` (2; skipped
  whole when another), `count varint`, per line (every movement the timing took, once) `signal varint` (the SGNL record), `group,
  mover u8` (car, bike, walker), `clearSpeed, enterSpeed, amber, length f32`, points (`count varint`, `x y z f32` tile-local, from
  its stop line, simplified to 5 cm); `count varint`, per pair `signal varint, ending line, starting line varint` (indices in that
  signal's lines), `clear, enter, time f32`. Only for the debug view's trails and movers; the plan holds the timing.
- **`SNAM`** official street names (#2771, `street-signs`): `version u8` (1; skipped whole when another, and the tile's
  `StreetNames` flag dropped), `count varint`, each distinct name a varint byte count and its UTF-8, then a varint per segment (0
  none, else the name's place plus one). In memory `RoadAttributes.Name`, so every cut and copy of a piece keeps it. The
  header flag `StreetNames` (bit 3) says the names were looked up: a street without one has none.
- **`RATR`** rail attributes (#2063, `RoadRail.cs`, `railways`): `version u8` (1; skipped whole when another), `recordSize u8`
  (10; readers skip a longer record's tail), `distinct varint`, records of `role u8` (`RailRole`), `running i8` (+1 along the
  drawing, -1 against, 0 both), `flags u16` (`RailFlags`: PartnerLeft/Right, Generated, Bidirectional, Osm, InStation),
  `lineTracks u8`, `maxKmh u8`, `ballastLeftCm, ballastRightCm u16`; then `count varint` pairs (segment index, record index)
  for the segments carrying one. In memory `RoadSegment.Rail`. Self-check in `--format-check`. Phase 3: the record is 20 B
  (`trackRef u16` index into a string table, 0xFFFF none; `trackId u64`), and after the pairs `count varint` strings (the
  track numbers); a 10 B reader skips both.
- **`RNOD`** switches (#2063 phase 4, `RoadSwitch.cs`, `railways`): `version u8` (1), `count varint`, per record kind, hand u8;
  x y z, dirX dirZ (unit, from the trunk into the switch along the straight route), toe, frog, radius, gauge f32; divergingKmh u8;
  switchId u64; osmId i64; ref string; legs u8, per leg role u8, segment zigzag varint (-1: in another tile), atStart u8, far x y z.
- **`RSTN`** railway stations (#2063 phase 5, `RoadStation.cs`, `railways`), in the tile holding the point: `version u8` (1),
  `count varint`, per record name string, number i32 (ATLAS/DiDok, 0 generated), x y z f32 (y the nearest track line), stationId u64
  (FNV-1a 64 of the number, or of the name and the LV95 position rounded to 10 m; `RoadStation.IdOf`).
- **`RPLT`** platforms (#2063 phase 5, `RoadPlatform.cs`), in the tile holding the outline's middle: `version u8` (1), `count varint`,
  per record stationId u64, stationName string (a copy: the station is often in another tile), ref string (empty none), height f32
  (m above the rail top: the top is the track line + 0.18 + height), flags u16 (Osm, Generated, Island, Covered), outline points
  varint then x y z each (the whole platform, a closed ring, y the track line under it; a renderer slopes its last 6 m beyond the
  edges' From/To), edges u8, per edge segment zigzag varint (-1: in another tile), trackId u64 (`RATR`'s), side u8 (Left 1 / Right
  2 of the segment's drawing), from, to (m along the segment from its first point; past its ends where the platform runs on into
  the next tile's piece; with -1 along the track's whole line), offset (track centre to edge, m) f32, ref string (the track number).
- **`RSIG`** rail signals (#2063 phase 6, `RailSignal.cs`, `railways`), in the tile holding the point: `version u8` (1), `count
  varint`, per record x y z dirX dirZ f32 (on the track centre; dir the trains it faces run), kind role side u8 (Main 1, Distant 2,
  Combined 3, Block 4; Entry 1, Exit 2, Block 3; mast Left 1 / Right 2 as the train sees it), offset f32 (centre to mast), segment
  zigzag varint (-1: in another tile), along f32 (m from its first point), facing i8 (+1 along its drawing), trackId u64, name
  string, signalId u64, osmId i64, stationId u64 (0 block), flags u16 (Osm, Generated). No block records: built at runtime.
- **Varying along a link** (a sidewalk width per sample, OSM lanes changing mid-line): the
  stage splits the segment; attributes are per segment. Segments already meet end to end at
  tile seams and junction trims.
- **Size** (Martigny-Sion, 513 tiles, with OSM): 49.5 -> 51.8 KB/tile raw (+4.6 %), on the
  wire (deflate Fastest, net8 as the game) 39.0 -> 39.3 KB/tile (+0.7 %): the 24 B record is
  mostly zeros. Worst tile x1.83 (a tile of almost only short segments). Budget: +10 % raw.
- **Size after #116b** (513 tiles, net8 `RoadGen --rewrite --dry-run`; KB/tile raw / deflated alone):

  | Part | before | after |
  |---|---|---|
  | v2 bytes (header, segments, junctions) | 49.54 / 39.04 | 49.54 / 39.04 |
  | ATTR -> ATR2 | 2.25 / 0.21 | 0.37 / 0.13 |
  | PANT -> PNT2 | 1.03 / 0.74 | 0.09 / 0.06 |
  | LPRP (#125 walls, untouched) | 1.52 / 1.33 | 1.52 / 1.33 |
  | whole tile | 54.3 (+9.6 %) / 41.4 | 51.5 (+4.0 %) / 40.6 |

  The per-part line is printed by `--rewrite` ("parts"). Next target: LPRP (floats, deflates badly).
