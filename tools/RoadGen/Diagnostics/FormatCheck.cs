namespace UnitSport.Tools.RoadGen.Diagnostics;

using System.Buffers.Binary;
using UnitSport.Terrain.Format;

/// <summary>
/// <c>--format-check</c>: the .road codec against itself. A v3 tile with every layer round-trips
/// byte for byte; the same bytes cut back to a v2 and a v1 file still decode (no attributes, no
/// layers); an unknown section is skipped. Non-zero exit on any failure.
/// </summary>
public static class FormatCheck
{
    public static bool Run(Action<string> log)
    {
        int failures = 0;
        void Check(bool ok, string what)
        {
            log($"  {(ok ? "ok  " : "FAIL")} {what}");
            if (!ok) failures++;
        }

        var tile = Sample();
        byte[] v3 = Encode(tile);
        var back = Decode(v3);
        Check(Encode(back).AsSpan().SequenceEqual(v3), "v3 round trip is byte-identical");
        Check(back.Version == 3 && back.Flags == tile.Flags, "v3 header version and flags");
        Check(back.Segments.Select(s => s.Attributes).SequenceEqual(tile.Segments.Select(s => s.Attributes)),
            "per-segment attributes");
        Check(back.Paint.Count == 3 && back.Paint[1].Indices.SequenceEqual(tile.Paint[1].Indices)
              && back.Paint[0].Dash == 3f && back.Paint.Zip(tile.Paint).All(x => x.First.Vertices.SequenceEqual(x.Second.Vertices)),
            "paint layer (PNT2): geometry and a line along a segment");
        Check(back.Paint[2].Segment == back.Segments[0] && back.Paint[2].From == 1.5f && back.Paint[2].Offset == -1.25f,
            "paint line along a segment decodes as a reference");

        // the pre-#116b ATTR and PANT payloads still decode to the same tile
        var legacy = Decode(Encode(tile, legacy: true));
        Check(legacy.Segments.Select(s => s.Attributes).SequenceEqual(tile.Segments.Select(s => s.Attributes))
              && legacy.Paint.Count == 3 && legacy.Paint.Zip(tile.Paint).All(x => x.First.Vertices.SequenceEqual(x.Second.Vertices)
                  && x.First.Indices.SequenceEqual(x.Second.Indices) && x.First.Dash == x.Second.Dash),
            "old ATTR and PANT payloads still decode");
        Check(back.PointProps.SequenceEqual(tile.PointProps), "point props");
        Check(back.LinearProps.Count == 1 && back.LinearProps[0].Points.SequenceEqual(tile.LinearProps[0].Points),
            "linear props");
        Check(back.AreaProps.Count == 2 && back.AreaProps[0].Height == 0.12f
              && back.AreaProps[1].Type == AreaPropType.ParkingPad && back.AreaProps[1].Height == 0,
            "area props, a car park pad among them");
        // the PARK order is a wire contract: a dormant vehicle's slot is an index into it (#499)
        Check(back.Parking.SequenceEqual(tile.Parking)
              && back.Parking[1].Flags.HasFlag(ParkingBayFlags.Disabled)
              && back.Parking[1].Width == ParkingBay.DisabledWidth,
            "parking bays (PARK), in order, flags and widths kept");

        // v2: the same bytes up to the end of the junctions, version 2, header flags zero
        int v2Length = RoadFormat.HeaderSize
            + tile.Segments.Sum(s => 12 + s.Points.Length * 4)
            + tile.Junctions.Sum(j => 8 + j.Vertices.Length * 4 + j.Indices.Length * 2);
        var v2 = v3[..v2Length];
        BinaryPrimitives.WriteUInt16LittleEndian(v2.AsSpan(4), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(v2.AsSpan(6), 0);
        var old = Decode(v2);
        Check(old.Version == 2 && old.Segments.Count == tile.Segments.Count && old.Junctions.Count == 1
              && old.Segments.All(s => s.Attributes == default) && old.Paint.Count == 0,
            "v2 file decodes: geometry kept, attributes default, no layers");
        Check(old.Segments[0].Points.SequenceEqual(tile.Segments[0].Points), "v2 geometry unchanged");

        // v1: no junctions, count word zero
        int v1Length = RoadFormat.HeaderSize + tile.Segments.Sum(s => 12 + s.Points.Length * 4);
        var v1 = v3[..v1Length];
        BinaryPrimitives.WriteUInt16LittleEndian(v1.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(v1.AsSpan(6), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(v1.AsSpan(20), 0);
        var oldest = Decode(v1);
        Check(oldest.Version == 1 && oldest.Junctions.Count == 0 && oldest.Segments.Count == tile.Segments.Count,
            "v1 file decodes");

        // a section a newer writer added: tag unknown here, skipped by its length
        var withUnknown = new byte[v3.Length + 12];
        v3.CopyTo(withUnknown, 0);
        int countAt = v2Length;
        BinaryPrimitives.WriteUInt32LittleEndian(withUnknown.AsSpan(countAt),
            BinaryPrimitives.ReadUInt32LittleEndian(v3.AsSpan(countAt)) + 1);
        BinaryPrimitives.WriteUInt32LittleEndian(withUnknown.AsSpan(v3.Length), 0x5A5A5A5A);
        BinaryPrimitives.WriteUInt32LittleEndian(withUnknown.AsSpan(v3.Length + 4), 4);
        BinaryPrimitives.WriteUInt32LittleEndian(withUnknown.AsSpan(v3.Length + 8), 0xDEADBEEF);
        Check(Encode(Decode(withUnknown)).AsSpan().SequenceEqual(v3), "unknown section skipped");

        // paint (#116): dash runs, and a centre dash that keeps its phase across a tile seam
        var runs = RoadPaintGeometry.Runs(new RoadPaint
        {
            Shape = PaintShape.Polyline, Dash = 6, Gap = 3, Vertices = [0, 0, 0, 30, 0, 0],
        });
        Check(runs.Count == 4 && runs[0][3] == 6 && runs[1][0] == 9 && runs[3][0] == 27 && runs[3][3] == 30,
            "paint dash runs");
        Check(PaintSeamIsContinuous(), "paint dashes continue across a tile seam, no stub at a dead end");
        Check(PaintFollowsCrossSection(), "paint on the cross-section's lanes, no centre line on a narrow road");
        Check(RailCrossingIsEmbedded(), "level crossing: rail embedded at road height, blended back, grooves, road paint cut");
        Check(TransitionRoundTrips(out string why), "transition (TRNS): byte-identical round trip, widths, a line along a boundary rebuilt, a newer version skipped" + why);
        Check(ExplicitSectionRoundTrips(out string whyExplicit), "explicit cross section (#2113): its text round trips, its street's TRNS (parking, tram, median strips) byte-identical, widths exact, kerbs on the line's middle" + whyExplicit);
        Check(JunctionPathRoundTrips(out string whyPath), "junction path (JPTH): byte-identical round trip, ends and points kept, a newer version skipped" + whyPath);
        Check(SwitchRoundTrips(out string whySwitch), "switches (RNOD, #2063 phase 4): byte-identical round trip, legs and their segments, a ref, a leg past the tile's segments read as -1, a newer version skipped" + whySwitch);
        Check(StationRoundTrips(out string whyStation), "stations and platforms (RSTN, RPLT, #2063 phase 5): byte-identical round trip, names, refs, flags, the outline, edges and their segments, an edge past the tile's segments read as -1, newer versions skipped" + whyStation);
        Check(RailSignalRoundTrips(out string whySignal), "rail signals (RSIG, #2063 phase 6): byte-identical round trip, every field, a stable id, a segment past the tile's read as -1, a newer version skipped" + whySignal);
        Check(MotorwaySignRoundTrips(out string whyMotorway), "motorway signs (MWSG, #2196): byte-identical round trip, every field, accents and lists kept, a newer version skipped" + whyMotorway);
        Check(RailRoundTrips(out string whyRail), "rail attributes (RATR, #2063): byte-identical round trip, shared records, track numbers and ids, a segment without one, a newer version skipped, a phase 2 section read" + whyRail);

        log(failures == 0 ? "format check passed" : $"format check: {failures} failure(s)");
        return failures == 0;
    }

    /// <summary>
    /// A 40 m segment under a transition (#818): a car lane each way, a pocket closing from 3 m at 20 m to nothing at 40 m on
    /// the right, a dashed line between the pocket and the lane beside it. The bytes round trip, the decoder rebuilds the line's
    /// vertices on the boundary, and a TRNS of a version this build does not know is skipped whole (the paint without it stays).
    /// </summary>
    private static bool TransitionRoundTrips(out string why)
    {
        why = "";
        var seg = new RoadSegment
        {
            Class = RoadClass.Road, Surface = RoadSurface.Paved, Width = 6, Points = [100, 0, 500, 120, 0, 500, 140, 0, 500],
            Attributes = new RoadAttributes(RoadAttrFlags.InTransition | RoadAttrFlags.Urban, LanesForward: 1, LanesBackward: 1, WidthCm: 600),
        };
        var t = new RoadTransition
        {
            Segment = seg, Stations = [0, 20, 40], Centre = [0, 0, 0], Anchor = 1,
            Strips =
            [
                new RoadTransitionStrip { Kind = StripKind.CarLane, Id = 2, Travel = -1, Widths = [3, 3, 3] },
                new RoadTransitionStrip { Kind = StripKind.CarLane, Id = 3, Travel = 1, Moves = SignalMoves.Through, Widths = [3, 3, 3] },
                new RoadTransitionStrip { Kind = StripKind.CarLane, Id = 120, Travel = 1, Moves = SignalMoves.Right, Widths = [3, 3, 0] },
            ],
        };
        var tile = new RoadTile { Id = new TileId(2600, 1200), Segments = [seg], Flags = RoadTileFlags.Network };
        tile.Transitions.Add(t);
        tile.Paint.Add(RoadPaint.AlongTransition(t, 2, PaintType.WhiteDashed, Meshing.PaintEmitter.White, 0.15f, 3, 3, 0, 0, 30));
        tile.Paint.Add(RoadPaint.AlongSegment(seg, PaintType.WhiteSolid, Meshing.PaintEmitter.White, 0.15f, 0, 0, -2.8));
        byte[] bytes = Encode(tile);
        var back = Decode(bytes);
        if (!Encode(back).AsSpan().SequenceEqual(bytes)) { why = ": not byte-identical"; return false; }
        if (back.Transitions.Count != 1 || back.Transitions[0].Segment != back.Segments[0]) { why = ": transition lost"; return false; }
        var bt = back.Transitions[0];
        if (!bt.Strips.Zip(t.Strips).All(x => x.First.Widths.SequenceEqual(x.Second.Widths) && x.First.Id == x.Second.Id && x.First.Moves == x.Second.Moves))
        { why = ": widths differ"; return false; }
        var line = back.Paint.FirstOrDefault(p => p.Transition == bt);
        if (line is null || !line.Vertices.SequenceEqual(tile.Paint[0].Vertices)) { why = ": line not rebuilt alike"; return false; }
        // the boundary between the through lane and the pocket: 3 m right of the drawing (z grows south: right of east is +z)
        if (Math.Abs(line.Vertices[2] - 503) > 1e-4 || Math.Abs(line.Vertices[^3] - 130) > 1e-3) { why = ": line not on the boundary"; return false; }
        if (Math.Abs(bt.SpanAt(2, 30).To - 4.5f) > 1e-4) { why = ": span between stations"; return false; }
        // a newer TRNS: its version byte bumped, skipped whole
        int at = FindTag(bytes, RoadCodec.TagTransitions);
        var newer = (byte[])bytes.Clone();
        newer[at + 8]++;
        var skipped = Decode(newer);
        if (skipped.Transitions.Count != 0 || skipped.Paint.Count != 1) { why = ": a newer version not skipped"; return false; }
        return true;
    }

    /// <summary>
    /// An explicit cross section (#2113): sidewalk 2.5, parking 2.0, lane back 3.0, median 1.5, tram 6.0, lane forward 3.25, bike lane 1.5,
    /// verge 0.75, sidewalk 2.0. Its text parses back to itself; its street's constant transition round trips byte for byte with the new
    /// strip kinds, every width to the centimetre, the carriageway's kerbs half its width either side of the drawn line, and the
    /// side record a reader without the section gets (sidewalks, verge, the edge bike lane, a kerb) as the strips say.
    /// </summary>
    private static bool ExplicitSectionRoundTrips(out string why)
    {
        why = "";
        var x = new ExplicitSection(
        [
            new(StripKind.Sidewalk, 250), new(StripKind.Parking, 200), new(StripKind.CarLane, 300, -1), new(StripKind.Hatch, 150),
            new(StripKind.Tram, 600), new(StripKind.CarLane, 325, 1, SignalMoves.Through | SignalMoves.Right), new(StripKind.BikeLane, 150, 1),
            new(StripKind.Verge, 75), new(StripKind.Sidewalk, 200),
        ]);
        if (ExplicitSection.Parse(x.Text) is not { } y || !y.Equals(x) || y.Text != x.Text) { why = $": text \"{x.Text}\" does not parse back"; return false; }
        if (Math.Abs(x.CarriagewayWidth - 17.25f) > 1e-4 || x.LanesForward != 1 || x.LanesBackward != 1 || x.OneWay != 0) { why = ": width or lanes"; return false; }
        var left = x.Side(right: false);
        var right = x.Side(right: true);
        if (left.SidewalkDm != 25 || left.Bike != BikeKind.None || left.KerbCm != 12 || right.SidewalkDm != 20 || right.VergeDm != 8
            || !right.HasLane || right.BikeDm != 15) { why = $": sides {left} {right}"; return false; }
        var seg = new RoadSegment
        {
            Class = RoadClass.Road, Surface = RoadSurface.Paved, Width = x.CarriagewayWidth, Points = [100, 0, 500, 160, 0, 500],
            Attributes = new RoadAttributes(RoadAttrFlags.InTransition | RoadAttrFlags.Urban, LanesForward: 1, LanesBackward: 1, WidthCm: 1725,
                Left: left, Right: right, Explicit: x),
        };
        var t = Rewrite.TileRewriter.ExplicitTransition(seg, x);
        var tile = new RoadTile { Id = new TileId(2600, 1200), Segments = [seg], Flags = RoadTileFlags.Network | RoadTileFlags.Bikes };   // (the bike fields planned: kept)
        tile.Transitions.Add(t);
        tile.Paint.Add(RoadPaint.AlongTransition(t, 3, PaintType.WhiteSolid, Meshing.PaintEmitter.White, 0.15f, 0, 0, 0, 0, double.PositiveInfinity));
        byte[] bytes = Encode(tile);
        var back = Decode(bytes);
        if (!Encode(back).AsSpan().SequenceEqual(bytes)) { why = ": not byte-identical"; return false; }
        if (back.Segments[0].Attributes.Explicit is not null) { why = ": the record carries the section (it must not: TRNS does)"; return false; }
        var bt = back.Transitions.Single();
        for (int k = 0; k < x.Strips.Count; k++)
            if (bt.Strips[k].Kind != x.Strips[k].Kind || Math.Abs(bt.Strips[k].Widths[0] - x.Strips[k].Width) > 1e-4 || Math.Abs(bt.Strips[k].Widths[1] - x.Strips[k].Width) > 1e-4)
            { why = $": strip {k} came back as {bt.Strips[k].Kind} {bt.Strips[k].Widths[0]}"; return false; }
        var (kl, kr) = bt.CarriagewayAt(30);
        if (Math.Abs(kl + 8.625f) > 0.006f || Math.Abs(kr - 8.625f) > 0.006f) { why = $": kerbs at {kl}, {kr}"; return false; }
        if (bt.Anchor != 5 || !bt.Strips[1].InCarriageway || !bt.Strips[4].InCarriageway) { why = ": anchor or carriageway"; return false; }
        return true;
    }

    /// <summary>
    /// A junction path (#818 phase 5): a cap between two segments, a left turn from the west road's end (its lane 1.5 m right of
    /// a driver arriving) to the north road's (1.5 m left of a driver arriving there, the departing lane). The bytes round trip,
    /// the ends and points stay within a centimetre, a path whose cap the tile lacks is left out, and a newer version is skipped.
    /// </summary>
    private static bool JunctionPathRoundTrips(out string why)
    {
        why = "";
        var west = new RoadSegment { Class = RoadClass.Road, Surface = RoadSurface.Paved, Width = 6, Points = [100, 0, 500, 190, 0, 500] };
        var north = new RoadSegment { Class = RoadClass.Road, Surface = RoadSurface.Paved, Width = 6, Points = [200, 0, 490, 200, 0, 400] };
        var cap = new RoadJunction { Class = RoadClass.Road, Vertices = [190, 0, 497, 203, 0, 497, 203, 0, 490, 190, 0, 503], Indices = [0, 1, 2, 0, 2, 3] };
        var path = new RoadJunctionPath
        {
            Junction = cap, From = new JunctionPathEnd(190, 0.01f, 500, 1.5f), To = new JunctionPathEnd(200, 0.03f, 490, -1.5f), Move = SignalMoves.Left,
            Signal = 0, Group = 2, Width = 3, ToWidth = 3.25f, Points = [190, 0.01f, 501.5f, 195.12f, 0.02f, 499.7f, 198.5f, 0.03f, 490],
        };
        var tile = new RoadTile { Id = new TileId(2600, 1200), Segments = [west, north], Junctions = [cap], Flags = RoadTileFlags.Network };
        tile.JunctionPaths.Add(path);
        byte[] bytes = Encode(tile);
        var back = Decode(bytes);
        if (!Encode(back).AsSpan().SequenceEqual(bytes)) { why = ": not byte-identical"; return false; }
        if (back.JunctionPaths.Count != 1) { why = ": path lost"; return false; }
        var p = back.JunctionPaths[0];
        if (p.Junction != back.Junctions[0]) { why = ": cap not resolved"; return false; }
        static bool Near(JunctionPathEnd a, JunctionPathEnd b) =>
            Math.Abs(a.X - b.X) < 0.006f && Math.Abs(a.Y - b.Y) < 0.006f && Math.Abs(a.Z - b.Z) < 0.006f && Math.Abs(a.Offset - b.Offset) < 0.006f;
        if (!Near(p.From, path.From) || !Near(p.To, path.To) || p.Move != SignalMoves.Left || p.Group != 2 || Math.Abs(p.ToWidth - 3.25f) > 1e-4)
        { why = ": fields differ"; return false; }
        if (p.Points.Length != path.Points.Length || p.Points.Zip(path.Points).Any(x => Math.Abs(x.First - x.Second) > 0.006f)) { why = ": points moved"; return false; }
        var orphan = new RoadTile { Id = tile.Id, Segments = [west, north], Flags = RoadTileFlags.Network };
        orphan.JunctionPaths.Add(path);
        if (Decode(Encode(orphan)).JunctionPaths.Count != 0) { why = ": a path to a missing cap kept"; return false; }
        int at = FindTag(bytes, RoadCodec.TagJunctionPaths);
        var newer = (byte[])bytes.Clone();
        newer[at + 8]++;
        if (Decode(newer).JunctionPaths.Count != 0) { why = ": a newer version not skipped"; return false; }
        return true;
    }

    /// <summary>
    /// Three tracks and a road (#2063): two tracks of a double-track line (partners, opposite running, ballast cut toward each
    /// other) and a station track sharing the first's record shape; the road carries none. Byte-identical, each segment its own
    /// record back, and a RATR of a version this build does not know is skipped whole (no records, the tile still reads).
    /// </summary>
    private static bool RailRoundTrips(out string why)
    {
        why = "";
        var left = new RoadRail(RailRole.Main, 1, RailFlags.PartnerRight | RailFlags.Osm, 2, 120, 230, 190, "3", 0x1234_5678_9ABC_DEF0UL);
        var right = new RoadRail(RailRole.Main, -1, RailFlags.PartnerLeft | RailFlags.Generated, 2, 120, 190, 230);
        RoadSegment Track(float z, RoadRail? rail) => new()
        {
            Class = RoadClass.Railway, Width = 4.6f, Points = [0, 400, z, 500, 401, z], Rail = rail,
        };
        var road = new RoadSegment { Class = RoadClass.Road, Surface = RoadSurface.Paved, Width = 6, Points = [0, 400, 600, 500, 400, 600] };
        var tile = new RoadTile
        {
            Id = new TileId(2600, 1200), Flags = RoadTileFlags.Network,
            Segments = [Track(500, left), road, Track(503.8f, right), Track(520, left)],
        };
        byte[] bytes = Encode(tile);
        var back = Decode(bytes);
        if (!Encode(back).AsSpan().SequenceEqual(bytes)) { why = ": not byte-identical"; return false; }
        if (back.Segments[0].Rail != left || back.Segments[1].Rail is not null || back.Segments[2].Rail != right || back.Segments[3].Rail != left)
        { why = ": records differ"; return false; }
        int at = FindTag(bytes, RoadCodec.TagRail);
        var newer = (byte[])bytes.Clone();
        newer[at + 8]++;
        var skipped = Decode(newer);
        if (skipped.Segments.Any(x => x.Rail is not null) || skipped.Segments.Count != 4) { why = ": a newer version not skipped"; return false; }
        // a phase 2 section (10 B records, no track numbers after the pairs) still reads
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            w.Write((byte)1); w.Write((byte)10); w.Write7BitEncodedInt(1);
            w.Write((byte)RailRole.Main); w.Write((sbyte)-1); w.Write((ushort)RailFlags.PartnerLeft); w.Write((byte)2); w.Write((byte)0);
            w.Write((ushort)190); w.Write((ushort)230);
            w.Write7BitEncodedInt(1); w.Write7BitEncodedInt(0); w.Write7BitEncodedInt(0);
        }
        ms.Position = 0;
        var old = RoadRail.Read(new BinaryReader(ms), 1);
        if (old is null || old[0] is not { Running: -1, BallastLeftCm: 190, TrackRef: null, TrackId: 0 } || ms.Position != ms.Length)
        { why = ": a phase 2 section did not read"; return false; }
        return true;
    }

    /// <summary>A left turnout and a buffer stop (#2063 phase 4) over two tracks: the bytes round trip, the legs keep their segments.</summary>
    private static bool SwitchRoundTrips(out string why)
    {
        why = "";
        RoadSegment Track(float z0, float z1) => new() { Class = RoadClass.Railway, Width = 4.6f, Points = [500, 400, z0, 600, 400, z1] };
        var tile = new RoadTile { Id = new TileId(2600, 1200), Flags = RoadTileFlags.Network, Segments = [Track(500, 500), Track(500, 480)] };
        tile.Switches.Add(new RoadSwitch
        {
            Kind = SwitchKind.Turnout, Hand = SwitchHand.Left, X = 500, Y = 400, Z = 500, DirX = 1, DirZ = 0, ToeM = 3.5f, FrogM = 21.25f,
            RadiusM = 300, DivergingKmh = 40, SwitchId = 0xFEDC_BA98_7654_3210UL, OsmId = 123456789L, Ref = "W12",
            Legs = [new(SwitchLegRole.Trunk, -1, false, 480, 400, 500), new(SwitchLegRole.Straight, 0, true, 520, 400, 500),
                new(SwitchLegRole.Diverging, 1, true, 520, 400, 496)],
        });
        tile.Switches.Add(new RoadSwitch { Kind = SwitchKind.BufferStop, X = 600, Y = 400, Z = 500, DirX = 1, Legs = [new(SwitchLegRole.Trunk, 0, false, 580, 400, 500)] });
        byte[] bytes = Encode(tile);
        var back = Decode(bytes);
        if (!Encode(back).AsSpan().SequenceEqual(bytes)) { why = ": not byte-identical"; return false; }
        if (back.Switches.Count != 2) { why = ": switches lost"; return false; }
        var t = back.Switches[0];
        if (t is not { Kind: SwitchKind.Turnout, Hand: SwitchHand.Left, DivergingKmh: 40, Ref: "W12", OsmId: 123456789L, SwitchId: 0xFEDC_BA98_7654_3210UL }
            || t.Legs.Length != 3 || t.Legs[0].Segment != -1 || t.Legs[2] is not { Segment: 1, AtStart: true, FarZ: 496 })
        { why = ": fields differ"; return false; }
        // fewer segments than a leg names: the leg reads as -1
        var cut = Decode(bytes) is var d && d.Segments.Count == 2 ? RoadSwitch.Read(new BinaryReader(new MemoryStream(bytes, FindTag(bytes, RoadCodec.TagSwitches) + 8, bytes.Length - FindTag(bytes, RoadCodec.TagSwitches) - 8)), 1) : null;
        if (cut is null || cut[0].Legs[2].Segment != -1) { why = ": a leg past the tile's segments kept"; return false; }
        int at = FindTag(bytes, RoadCodec.TagSwitches);
        var newer = (byte[])bytes.Clone();
        newer[at + 8]++;
        if (Decode(newer).Switches.Count != 0) { why = ": a newer version not skipped"; return false; }
        return true;
    }

    /// <summary>A station and an island platform with two edges (#2063 phase 5) over two tracks: the bytes round trip, every field kept.</summary>
    private static bool StationRoundTrips(out string why)
    {
        why = "";
        RoadSegment Track(float z) => new() { Class = RoadClass.Railway, Width = 4.6f, Points = [400, 400, z, 600, 400, z] };
        var tile = new RoadTile { Id = new TileId(2600, 1200), Flags = RoadTileFlags.Network, Segments = [Track(500), Track(510)] };
        ulong id = RoadStation.IdOf(8501120, "Lausanne", 2537874.08, 1152046.97);
        tile.Stations.Add(new RoadStation { Name = "Lausanne", Number = 8501120, X = 500, Y = 400, Z = 505, StationId = id });
        tile.Stations.Add(new RoadStation { Name = "Halt", X = 1, Y = 2, Z = 3, StationId = RoadStation.IdOf(0, "Halt", 2600001, 1199997) });
        tile.Platforms.Add(new RoadPlatform
        {
            StationId = id, StationName = "Lausanne", Ref = "3/4", Height = 0.55f, Flags = PlatformFlags.Osm | PlatformFlags.Island | PlatformFlags.Covered,
            Outline = [450, 400, 501.7f, 550, 400, 501.7f, 550, 400, 508.3f, 450, 400, 508.3f, 450, 400, 501.7f],
            Edges = [new(0, 0x1234_5678_9ABC_DEF0UL, PlatformSide.Right, 50, 150, 1.7f, "3"), new(1, 42, PlatformSide.Left, -5, 105, 1.7f, null)],
        });
        tile.Platforms.Add(new RoadPlatform { StationId = 7, StationName = "Halt", Height = 0.35f, Flags = PlatformFlags.Generated, Outline = [], Edges = [new(-1, 9, PlatformSide.Left, 0, 150, 1.35f, null)] });
        byte[] bytes = Encode(tile);
        var back = Decode(bytes);
        if (!Encode(back).AsSpan().SequenceEqual(bytes)) { why = ": not byte-identical"; return false; }
        if (back.Stations.Count != 2 || back.Platforms.Count != 2) { why = ": records lost"; return false; }
        if (back.Stations[0] is not { Name: "Lausanne", Number: 8501120, Z: 505 } s || s.StationId != id || back.Stations[1].Number != 0) { why = ": station fields differ"; return false; }
        if (id == 0 || id == back.Stations[1].StationId || id != RoadStation.IdOf(8501120, "elsewhere", 0, 0)) { why = ": station ids not stable"; return false; }
        var p = back.Platforms[0];
        if (p is not { StationName: "Lausanne", Ref: "3/4", Height: 0.55f } || !p.Has(PlatformFlags.Island) || !p.Has(PlatformFlags.Covered) || p.Outline.Length != 15
            || p.Edges.Length != 2 || p.Edges[0] is not { Segment: 0, TrackId: 0x1234_5678_9ABC_DEF0UL, Side: PlatformSide.Right, From: 50, To: 150, Ref: "3" }
            || p.Edges[1] is not { Segment: 1, From: -5, Ref: null } || back.Platforms[1] is not { Ref: null, Flags: PlatformFlags.Generated, Outline.Length: 0 })
        { why = ": platform fields differ"; return false; }
        // fewer segments than an edge names: the edge reads as -1
        int at = FindTag(bytes, RoadCodec.TagPlatforms);
        var cut = RoadPlatform.Read(new BinaryReader(new MemoryStream(bytes, at + 8, bytes.Length - at - 8)), 1);
        if (cut is null || cut[0].Edges[1].Segment != -1 || cut[0].Edges[0].Segment != 0) { why = ": an edge past the tile's segments kept"; return false; }
        var newer = (byte[])bytes.Clone();
        newer[at + 8]++;
        newer[FindTag(bytes, RoadCodec.TagStations) + 8]++;
        var skipped = Decode(newer);
        if (skipped.Platforms.Count != 0 || skipped.Stations.Count != 0 || skipped.Segments.Count != 2) { why = ": a newer version not skipped"; return false; }
        return true;
    }

    /// <summary>Two rail signals (#2063 phase 6): the bytes round trip, every field kept, ids stable.</summary>
    private static bool RailSignalRoundTrips(out string why)
    {
        why = "";
        RoadSegment Track(float z) => new() { Class = RoadClass.Railway, Width = 4.6f, Points = [400, 400, z, 600, 400, z] };
        var tile = new RoadTile { Id = new TileId(2600, 1200), Flags = RoadTileFlags.Network, Segments = [Track(500), Track(510)] };
        ulong id = RailSignal.IdOf(0x1234_5678_9ABC_DEF0UL, 1234.4, 1);
        tile.RailSignals.Add(new RailSignal
        {
            X = 450, Y = 400, Z = 500, DirX = 1, DirZ = 0, Kind = RailSignalKind.Combined, Role = RailSignalRole.Entry, Side = PlatformSide.Left,
            Offset = RailSignal.StandardOffset, Segment = 1, Along = 50, Facing = 1, TrackId = 0x1234_5678_9ABC_DEF0UL, Name = "D68",
            SignalId = id, OsmId = 206927132, StationId = 77, Flags = RailSignalFlags.Osm,
        });
        tile.RailSignals.Add(new RailSignal { X = 1, Y = 2, Z = 3, DirX = 0, DirZ = -1, Kind = RailSignalKind.Block, Role = RailSignalRole.Block, Side = PlatformSide.Right,
            Offset = RailSignal.MetreOffset, Segment = -1, Along = -3, Facing = -1, TrackId = 9, Name = "Bk 2.3", SignalId = RailSignal.IdOf(9, 2250, -1), Flags = RailSignalFlags.Generated });
        byte[] bytes = Encode(tile);
        var back = Decode(bytes);
        if (!Encode(back).AsSpan().SequenceEqual(bytes)) { why = ": not byte-identical"; return false; }
        if (back.RailSignals.Count != 2) { why = ": records lost"; return false; }
        if (back.RailSignals[0] is not { X: 450, Z: 500, DirX: 1, Kind: RailSignalKind.Combined, Role: RailSignalRole.Entry, Side: PlatformSide.Left, Segment: 1, Along: 50, Facing: 1,
                TrackId: 0x1234_5678_9ABC_DEF0UL, Name: "D68", OsmId: 206927132, StationId: 77, Flags: RailSignalFlags.Osm } a || a.SignalId != id
            || back.RailSignals[1] is not { Kind: RailSignalKind.Block, Segment: -1, Along: -3, Facing: -1, Name: "Bk 2.3", Offset: RailSignal.MetreOffset })
        { why = ": fields differ"; return false; }
        if (id == 0 || id != RailSignal.IdOf(0x1234_5678_9ABC_DEF0UL, 1233.6, 1) || id == RailSignal.IdOf(0x1234_5678_9ABC_DEF0UL, 1234, -1)) { why = ": ids not stable"; return false; }
        int at = FindTag(bytes, RoadCodec.TagRailSignals);
        var cut = RailSignal.Read(new BinaryReader(new MemoryStream(bytes, at + 8, bytes.Length - at - 8)), 1);
        if (cut is null || cut[0].Segment != -1) { why = ": a segment past the tile's kept"; return false; }
        var newer = (byte[])bytes.Clone();
        newer[at + 8]++;
        var skipped = Decode(newer);
        if (skipped.RailSignals.Count != 0 || skipped.Segments.Count != 2) { why = ": a newer version not skipped"; return false; }
        return true;
    }

    /// <summary>Two motorway signs (#2196): the bytes round trip, every field kept, UTF-8 names, a newer version skipped.</summary>
    private static bool MotorwaySignRoundTrips(out string why)
    {
        why = "";
        var tile = new RoadTile { Id = new TileId(2505, 1139), Flags = RoadTileFlags.Network, Segments = [new RoadSegment { Class = RoadClass.Motorway, Width = 11f, Points = [0, 400, 500, 1000, 400, 500] }] };
        tile.MotorwaySigns.Add(new MotorwaySign
        {
            Signal = MotorwaySignal.ExitAdvance, Language = SignLanguage.French, Side = 1, X = 450, Y = 401.5f, Z = 507, Heading = 1.25f, Bottom = 2,
            Distance = 500, Number = "11", Name = "Nyon", Exit = ["Nyon", "St-Cergue"], Through = ["Gland"], ThroughRefs = ["1"],
        });
        tile.MotorwaySigns.Add(new MotorwaySign
        {
            Signal = MotorwaySignal.LaneSigns, Language = SignLanguage.German, X = 10, Y = 2, Z = 3, EndX = 40, EndY = 2.5f, EndZ = 4, Heading = -3f, Bottom = 5.2f,
            Name = "Villars-Sainte-Croix", Exit = ["Genève", "Lausanne-Sud"], ExitRefs = ["1"], Through = ["Simplon"], ThroughRefs = ["9"], ExitAlong = 7.5f, ThroughAlong = 20,
        });
        byte[] bytes = Encode(tile);
        var back = Decode(bytes);
        if (!Encode(back).AsSpan().SequenceEqual(bytes)) { why = ": not byte-identical"; return false; }
        if (back.MotorwaySigns.Count != 2) { why = ": records lost"; return false; }
        if (back.MotorwaySigns[0] is not { Signal: MotorwaySignal.ExitAdvance, Language: SignLanguage.French, Side: 1, X: 450, Y: 401.5f, Z: 507, Heading: 1.25f,
                Bottom: 2, Distance: 500, Number: "11", Name: "Nyon", Overhead: false } a
            || !a.Exit.SequenceEqual(["Nyon", "St-Cergue"]) || !a.Through.SequenceEqual(["Gland"]) || !a.ThroughRefs.SequenceEqual(["1"]) || a.ExitRefs.Count != 0
            || back.MotorwaySigns[1] is not { Signal: MotorwaySignal.LaneSigns, EndX: 40, EndY: 2.5f, EndZ: 4, Bottom: 5.2f, ExitAlong: 7.5f, ThroughAlong: 20, Overhead: true } b
            || b.Exit[0] != "Genève" || !b.ExitRefs.SequenceEqual(["1"]) || !b.ThroughRefs.SequenceEqual(["9"]))
        { why = ": fields differ"; return false; }
        int at = FindTag(bytes, RoadCodec.TagMotorwaySigns);
        var newer = (byte[])bytes.Clone();
        newer[at + 8]++;
        var skipped = Decode(newer);
        if (skipped.MotorwaySigns.Count != 0 || skipped.Segments.Count != 1) { why = ": a newer version not skipped"; return false; }
        return true;
    }

    private static int FindTag(byte[] bytes, uint tag)
    {
        for (int i = 0; i + 4 <= bytes.Length; i++)
            if (BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i)) == tag) return i;
        return -1;
    }

    /// <summary>
    /// A 200 m two-way road cut at a seam after 100 m: west half at x 900..1000 of its tile
    /// (station 0), east half at x 0..100 of the next (station 100). Painted where
    /// (station mod 9) &lt; 3 (rural Leitlinie 3 m / 6 m).
    /// </summary>
    private static bool PaintSeamIsContinuous()
    {
        RoadSegment Seg(float x0) => new()
        {
            Class = RoadClass.Road, Surface = RoadSurface.Paved, Width = 6,
            Points = [x0, 0, 500, x0 + 50, 0, 500, x0 + 100, 0, 500],
        };
        var west = new List<RoadPaint>();
        var east = new List<RoadPaint>();
        Meshing.PaintEmitter.Emit(Seg(900), 0, west);
        Meshing.PaintEmitter.Emit(Seg(0), 100, east);
        west.RemoveAll(p => p.Type != PaintType.WhiteDashed);   // the edge lines are solid
        east.RemoveAll(p => p.Type != PaintType.WhiteDashed);
        var painted = west.SelectMany(RoadPaintGeometry.Runs).Select(r => (r[0] - 900, r[^3] - 900))
            .Concat(east.SelectMany(RoadPaintGeometry.Runs).Select(r => (r[0] + 100, r[^3] + 100))).ToList();
        for (double u = 0.25; u < 200; u += 0.5)
        {
            bool expected = u % 9 < 3;   // rural Leitlinie 3 m / 6 m; the last dash (198..200) is 2 m, over 40 %
            if (painted.Any(r => u >= r.Item1 && u <= r.Item2) != expected) return false;
        }
        return true;
    }

    /// <summary>
    /// A 10.5 m two-lane motorway carriageway drawn east (x 0..100 at z 500): driven with the
    /// drawing, 0.20 m edge lines just outside the lanes (inner margin 0.5 m on the left, 2.5 m
    /// shoulder on the right), one dash between the lanes; driven against it, the same mirrored. A 5 m two-way
    /// road gets no centre line, a 6 m rural one a centre line and Randlinien 0.225 m in, a 6 m town one the centre line only.
    /// </summary>
    private static bool PaintFollowsCrossSection()
    {
        RoadSegment Seg(RoadClass c, float width, sbyte oneWay, byte lanes) => new()
        {
            Class = c, Surface = RoadSurface.Paved, Width = width,
            Points = [0, 0, 500, 50, 0, 500, 100, 0, 500],
            Attributes = new RoadAttributes(OneWay: oneWay, LanesForward: lanes),
        };
        // drawn east: right of the drawing is south, +z
        float[] Offsets(RoadSegment seg)
        {
            var paint = new List<RoadPaint>();
            Meshing.PaintEmitter.Emit(seg, 0, paint);
            return paint.Select(p => p.Vertices[2] - 500).Distinct().OrderBy(z => z).ToArray();
        }
        static bool Near(float[] a, params float[] b) =>
            a.Length == b.Length && a.Zip(b).All(x => Math.Abs(x.First - x.Second) < 1e-3f);

        float w = RoadCrossSection.OneWayWidth(RoadClass.Motorway, 2);
        var town = Seg(RoadClass.Road, 6, 0, 0);
        town = new RoadSegment { Class = town.Class, Surface = town.Surface, Width = 6, Points = town.Points,
            Attributes = new RoadAttributes(RoadAttrFlags.Urban) };
        return Near(Offsets(Seg(RoadClass.Motorway, w, 1, 2)), -4.875f, -1f, 2.875f)   // #2192: a motorway Randlinie is 0.25 m
            && Near(Offsets(Seg(RoadClass.Motorway, w, -1, 2)), -2.875f, 1f, 4.875f)
            && Offsets(Seg(RoadClass.Road, 5, 0, 0)).Length == 0
            && Near(Offsets(Seg(RoadClass.Road, 6, 0, 0)), -2.775f, 0f, 2.775f)
            && Near(Offsets(town), 0f);
    }

    /// <summary>
    /// #124: a 6 m road at 10 m crossed square by a rail at 9 m. The rail piece inside the road
    /// is embedded at 10 m out to where the 4.6 m ballast clears the road by 0.3 m (12 m), the ballast line meets it at 9.84 m and is back at 9 m
    /// 8 m further out, two
    /// grooves are painted and the road's centre dash leaves the track zone free.
    /// </summary>
    private static bool RailCrossingIsEmbedded()
    {
        var id = new TileId(2600, 1200);
        var road = new RoadSegment
        {
            Class = RoadClass.Road, Surface = RoadSurface.Paved, Width = 6,
            Points = [400, 10, 500, 600, 10, 500],
        };
        var rail = new RoadSegment
        {
            Class = RoadClass.Railway, Width = 4.6f, Points = [500, 9, 400, 500, 9, 600],
        };
        var lines = new List<Network.CrossSectionPlanner.Line>
        {
            new() { Tile = id, Segment = road, Write = true },
            new() { Tile = id, Segment = rail, Write = true },
        };
        Network.CrossSectionPlanner.Plan(lines, null, new Network.CrossSectionPlanner.Stats());
        var overlap = new Network.RailRoadOverlap(lines, new Network.RailRoadOverlap.Tally());
        var plan = new List<Geometry.Vec2> { new(id.MinE + 500, id.MaxN - 400), new(id.MinE + 500, id.MaxN - 600) };
        var pieces = overlap.Split(plan, _ => 9f, rail, count: true);
        if (pieces is null || pieces.Count(p => p.Embedded) != 1) return false;
        var inside = pieces.Single(p => p.Embedded);
        double length = Geometry.Polyline.Length(inside.Plan);
        if (Math.Abs(length - 12) > 0.6 || inside.Height.Any(h => Math.Abs(h - 10) > 1e-3)) return false;
        if (pieces[0].Height[0] != 9f || pieces[^1].Height[^1] != 9f) return false;
        // continuous: each piece starts where the last one ended; the ballast line meets the road
        // RailTop lower, so the raised rails' heads are flush with the grooves
        for (int i = 1; i < pieces.Count; i++)
            if (pieces[i].Plan[0] != pieces[i - 1].Plan[^1]
                || Math.Abs(pieces[i].Height[0] - pieces[i - 1].Height[^1]) - (pieces[i].Embedded != pieces[i - 1].Embedded ? Network.RailRoadOverlap.RailTop : 0) is > 1e-4f or < -1e-4f)
                return false;

        var paint = new List<RoadPaint>();
        Meshing.PaintEmitter.Emit(road, 0, paint);
        overlap.EmitGrooves(inside, rail, id, paint);
        if (paint.Count(p => p.Type == PaintType.RailGroove) != 2) return false;
        overlap.ClearTrackZones(paint, id);
        return paint.Where(p => p.Type != PaintType.RailGroove)
            .All(p => Enumerable.Range(0, p.Vertices.Length / 3).All(i => Math.Abs(p.Vertices[i * 3] - 500) > 1.2f))
            && paint.Any(p => p.Type == PaintType.WhiteDashed);
    }

    private static byte[] Encode(RoadTile tile, bool legacy = false)
    {
        using var ms = new MemoryStream();
        RoadCodec.Encode(tile, ms, legacy);
        return ms.ToArray();
    }

    private static RoadTile Decode(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes);
        var tile = RoadCodec.Decode(ms);
        if (ms.Position != bytes.Length) throw new InvalidDataException("trailing bytes not read");
        return tile;
    }

    private static RoadTile Sample()
    {
        var road = new RoadSegment
        {
            Class = RoadClass.Road, Surface = RoadSurface.Paved, Flags = RoadFlags.Divided | RoadFlags.Bridge, Width = 3.3f,
            Points = [1, 480, 2, 50, 481, 3, 90, 482, 9],
            Attributes = new RoadAttributes(RoadAttrFlags.Urban | RoadAttrFlags.Osm, OneWay: -1, Layer: 1,
                LanesForward: 0, LanesBackward: 2, Priority: 0x28, WidthCm: 650,
                Left: new RoadSide(15, BikeKind.Lane, 15, 12, 5), Right: new RoadSide(20)),
        };
        var tile = Sample(road);
        tile.Paint.Add(RoadPaint.AlongSegment(road, PaintType.WhiteDashed, 0xE0DED1FF, 0.15f, 3, 6, -1.2504, 1.4951, 70.123));
        return tile;
    }

    private static RoadTile Sample(RoadSegment road) => new()
    {
        Id = new TileId(2583, 1113),
        Flags = RoadTileFlags.Network | RoadTileFlags.Osm | RoadTileFlags.Bikes,
        Segments = new()
        {
            road,
            new RoadSegment { Class = RoadClass.Watercourse, Width = 2.5f, Points = [0, 470, 0, 10, 470, 10] },
        },
        Junctions =
        {
            new RoadJunction { Class = RoadClass.Road, Layer = 0, Vertices = [0, 1, 0, 1, 1, 0, 0, 1, 1], Indices = [0, 1, 2] },
        },
        Paint =
        {
            new RoadPaint { Shape = PaintShape.Polyline, Type = PaintType.WhiteDashed, Rgba = 0xF0F0F0FF,
                Width = 0.15f, Dash = 3f, Gap = 6f, Vertices = [1, 480, 2, 50, 481, 3] },
            new RoadPaint { Shape = PaintShape.Triangles, Type = PaintType.Arrow,
                Variant = (byte)(PaintArrow.Left | PaintArrow.Straight), Rgba = 0xFFFFFFFF,
                Vertices = [0, 1, 0, 1, 1, 0, 0, 1, 1, 1, 1, 1], Indices = [0, 1, 2, 2, 1, 3] },
        },
        PointProps = { new RoadPointProp(PointPropType.YieldSign, 0, PropFlags.Solid, 10, 480, 12, 1.5f, 2.2f) },
        LinearProps =
        {
            new RoadLinearProp { Type = LinearPropType.Guardrail, Flags = PropFlags.Solid, Thickness = 0.3f,
                Param = 4f, Points = [0, 480, 0, 0.75f, 10, 481, 0, 0.75f] },
        },
        AreaProps =
        {
            new RoadAreaProp { Type = AreaPropType.Island, Flags = PropFlags.Solid, Height = 0.12f,
                Vertices = [0, 1, 0, 1, 1, 0, 0, 1, 1], Indices = [0, 1, 2] },
            new RoadAreaProp { Type = AreaPropType.ParkingPad, Height = 0,
                Vertices = [20, 479, 20, 25, 479, 20, 25, 479, 25, 20, 479, 25], Indices = [0, 1, 2, 0, 2, 3] },
        },
        // marked bays of a car park (#499, PARK), in the planner's stable order
        Parking =
        {
            new ParkingBay(21.25f, 479f, 22.5f, 1.5708f, ParkingBayKind.Car, ParkingBayFlags.None),
            new ParkingBay(23.75f, 479f, 22.5f, 1.5708f, ParkingBayKind.Car,
                ParkingBayFlags.Disabled | ParkingBayFlags.Shaded),
        },
    };
}
