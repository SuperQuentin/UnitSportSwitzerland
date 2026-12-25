using System.Text;

namespace UnitSport.Terrain.Format;

/// <summary>
/// Binary encode/decode of .road tile files. Shared by the preprocessor and the game.
///
/// Layout (little-endian):
///   header 24 B: magic u32, version u16, flags u16 (<see cref="RoadTileFlags"/>, 0 before v3),
///                tileE i32, tileN i32, segmentCount u32, junctionCount u32 (0 in v1)
///   per segment: class u8, surface u8, flags u16, width f32, pointCount u16, pad u16,
///                then pointCount * 3 f32 (x, y=altitude, z) local to the tile NW corner
///   v2+, after the segments —
///   per junction: class u8, layer i8, vertexCount u16, indexCount u16, pad u16,
///                 then vertexCount * 3 f32, then indexCount u16
///   v3, after the junctions —
///   sectionCount u32, then per section: tag u32 (FourCC), byteLength u32, payload.
///   A reader skips tags it does not know, so adding a section needs no version bump.
///   Sections and their payloads: docs/notes/tools/road-format-v3.md.
/// </summary>
public static class RoadCodec
{
    /// <summary>Pre-#116b payloads: still read, written only for the format self-check.</summary>
    public static readonly uint TagAttributes = FourCC("ATTR");
    public static readonly uint TagPaint = FourCC("PANT");
    /// <summary>#116b: distinct attribute records once, a varint index per segment.</summary>
    public static readonly uint TagAttributePalette = FourCC("ATR2");
    /// <summary>#116b: a style palette, lines along a segment by reference, other geometry quantised.</summary>
    public static readonly uint TagPaintCompact = FourCC("PNT2");
    public static readonly uint TagPointProps = FourCC("PPRP");
    public static readonly uint TagLinearProps = FourCC("LPRP");
    public static readonly uint TagAreaProps = FourCC("APRP");
    /// <summary>#349: signalised junctions and their fixed-time plans (<see cref="RoadSignal"/>).</summary>
    public static readonly uint TagSignals = FourCC("SGNL");
    /// <summary>#353: the lanes of each approach with a pocket or traffic lights (<see cref="RoadApproach"/>).</summary>
    public static readonly uint TagApproaches = FourCC("LANE");

    /// <summary>#818: transitions, each over one segment, with the lines along their strips (<see cref="RoadTransition"/>).</summary>
    public static readonly uint TagTransitions = FourCC("TRNS");

    /// <summary>Marked parking bays (#499).</summary>
    public static readonly uint TagParking = FourCC("PARK");

    /// <summary>#818 phase 5 (#709): lane-to-lane paths through junction cores (<see cref="RoadJunctionPath"/>).</summary>
    public static readonly uint TagJunctionPaths = FourCC("JPTH");

    /// <summary>#979: the pairs of movements that set each signal group's green start (<see cref="RoadConflictPair"/>).</summary>
    public static readonly uint TagConflictPairs = FourCC("CPAR");

    /// <summary>#1037: the overhead structures over wide approaches and their heads (<see cref="SignalOverhead"/>).</summary>
    public static readonly uint TagOverheads = FourCC("OVHD");

    /// <summary>#1052: overhead lines over electrified rail (<see cref="RoadCatenary"/>).</summary>
    public static readonly uint TagCatenary = FourCC("CTNY");

    /// <summary>#1110: gantries with lane signs over approaches, their heads embedded where lit (<see cref="SignGantry"/>).</summary>
    public static readonly uint TagGantries = FourCC("GNTY");

    /// <summary>#2063: per-track rail attributes (<see cref="RoadRail"/>).</summary>
    public static readonly uint TagRail = FourCC("RATR");

    /// <summary>#2231: the control at segment ends where they meet a junction (<see cref="RoadEndControl"/>): stops, first to arrive, turn on red, timed bans.</summary>
    public static readonly uint TagJunctionControl = FourCC("JCTL");

    /// <summary>#2242: the street names on the tile's name blades (<see cref="RoadTile.Names"/>).</summary>
    public static readonly uint TagNames = FourCC("STNM");

    /// <summary>#2771: the streets' official names (<see cref="RoadAttributes.Name"/>), each once, and an index per segment.</summary>
    public static readonly uint TagStreetNames = FourCC("SNAM");

    /// <summary>#2063 phase 4: switches, crossings and buffer stops (<see cref="RoadSwitch"/>).</summary>
    public static readonly uint TagSwitches = FourCC("RNOD");

    /// <summary>#2063 phase 5: railway stations (<see cref="RoadStation"/>).</summary>
    public static readonly uint TagStations = FourCC("RSTN");

    /// <summary>#2063 phase 5: railway platforms (<see cref="RoadPlatform"/>).</summary>
    public static readonly uint TagPlatforms = FourCC("RPLT");

    /// <summary>#2063 phase 6: railway signals (<see cref="RailSignal"/>).</summary>
    public static readonly uint TagRailSignals = FourCC("RSIG");

    /// <summary>#2196: motorway signs round the interchanges (<see cref="MotorwaySign"/>).</summary>
    public static readonly uint TagMotorwaySigns = FourCC("MWSG");

    /// <summary>
    /// #2482: the rules profile an LV95 tile was built under (<see cref="RoadTile.Profile"/>), written only in a .road file
    /// (<see cref="Encode"/>) and only when it is not Switzerland, so a Swiss tile keeps its bytes; a leaf's profile is its
    /// leaf's (<see cref="CubeLeaf.Profile"/>), never this. Payload: version u8 (1), profile u8 (<see cref="RulesProfileId"/>).
    /// </summary>
    public static readonly uint TagProfile = FourCC("RPRF");

    private static uint FourCC(string s) => BitConverter.ToUInt32(Encoding.ASCII.GetBytes(s));

    /// <param name="legacySections">Write the pre-#116b ATTR and PANT payloads (format self-check only).</param>
    public static void Encode(RoadTile tile, Stream output, bool legacySections = false)
    {
        using (var w = new BinaryWriter(output, Encoding.ASCII, leaveOpen: true))
        {
            w.Write(RoadFormat.Magic);
            w.Write(RoadFormat.Version);
            w.Write((ushort)tile.Flags);
            w.Write(tile.Id.E);
            w.Write(tile.Id.N);
        }
        EncodeBody(tile, output, legacySections, profile: true);
    }

    /// <summary>
    /// The key-free body (#1505, G2 B1): everything after the header's tile id, from the segment count
    /// on. The .road file is its 16-byte head (magic, version, flags, tile E, N) and then this, byte for
    /// byte as before the split; a cube leaf's road section (<see cref="LeafRoads"/>) is this alone,
    /// compressed, its version and flags in the leaf's section table. Inside a leaf every position is in
    /// the leaf's anchor frame (<see cref="CubeKey.Anchor"/>: x east, y up, z south, metres from the
    /// cell centre on the ellipsoid, y ENU up and not altitude), not tile-local from the NW corner.
    /// </summary>
    /// <param name="profile">Write the tile's rules profile when not Swiss (<see cref="TagProfile"/>): a .road file's, never a leaf's.</param>
    public static void EncodeBody(RoadTile tile, Stream output, bool legacySections = false, bool profile = false)
    {
        using var w = new BinaryWriter(output, Encoding.ASCII, leaveOpen: true);
        w.Write((uint)tile.Segments.Count);
        w.Write((uint)tile.Junctions.Count);

        foreach (var seg in tile.Segments)
        {
            w.Write((byte)seg.Class);
            w.Write((byte)seg.Surface);
            w.Write((ushort)seg.Flags);
            w.Write(seg.Width);
            w.Write(checked((ushort)seg.PointCount));
            w.Write((ushort)0);
            WriteFloats(w, seg.Points);
        }

        foreach (var junction in tile.Junctions)
        {
            w.Write((byte)junction.Class);
            w.Write(junction.Layer);
            w.Write(checked((ushort)junction.VertexCount));
            w.Write(checked((ushort)junction.Indices.Length));
            w.Write((ushort)0);
            WriteFloats(w, junction.Vertices);
            foreach (ushort i in junction.Indices) w.Write(i);
        }

        // ---- v3 sections. Attributes always; the layers only when they hold something.
        var sections = new List<(uint Tag, byte[] Payload)>();
        if (legacySections)
        {
            sections.Add((TagAttributes, Section(s => WriteLegacyAttributes(s, tile))));
            if (tile.Paint.Count > 0) sections.Add((TagPaint, Section(s => WriteLegacyPaint(s, tile))));
        }
        else
        {
            sections.Add((TagAttributePalette, Section(s => WriteAttributePalette(s, tile))));
            if (PaintOutsideTransitions(tile).Count > 0) sections.Add((TagPaintCompact, Section(s => WritePaint(s, tile))));
        }
        if (tile.PointProps.Count > 0)
            sections.Add((TagPointProps, Section(s =>
            {
                s.Write((uint)tile.PointProps.Count);
                s.Write((ushort)RoadPointProp.RecordSize);
                s.Write((ushort)0);
                foreach (var p in tile.PointProps)
                {
                    s.Write((byte)p.Type);
                    s.Write(p.Variant);
                    s.Write((ushort)p.Flags);
                    s.Write(p.X);
                    s.Write(p.Y);
                    s.Write(p.Z);
                    s.Write(p.Heading);
                    s.Write(p.Height);
                }
            })));
        if (tile.LinearProps.Count > 0)
            sections.Add((TagLinearProps, Section(s =>
            {
                s.Write((uint)tile.LinearProps.Count);
                foreach (var p in tile.LinearProps)
                {
                    s.Write((byte)p.Type);
                    s.Write(p.Variant);
                    s.Write((ushort)p.Flags);
                    s.Write(p.Thickness);
                    s.Write(p.Param);
                    s.Write(checked((ushort)p.PointCount));
                    s.Write((ushort)0);
                    WriteFloats(s, p.Points);
                }
            })));
        if (tile.AreaProps.Count > 0)
            sections.Add((TagAreaProps, Section(s =>
            {
                var areas = tile.AreaProps.SelectMany(FitAreaProp).ToList();
                s.Write((uint)areas.Count);
                foreach (var p in areas)
                {
                    s.Write((byte)p.Type);
                    s.Write(p.Variant);
                    s.Write((ushort)p.Flags);
                    s.Write(p.Height);
                    s.Write(checked((ushort)(p.Vertices.Length / 3)));
                    s.Write(checked((ushort)p.Indices.Length));
                    WriteFloats(s, p.Vertices);
                    foreach (ushort i in p.Indices) s.Write(i);
                }
            })));

        if (tile.Signals.Count > 0)
            sections.Add((TagSignals, Section(s => RoadSignal.Write(s, tile.Signals))));
        if (tile.Approaches.Count > 0)
            sections.Add((TagApproaches, Section(s => RoadApproach.Write(s, tile.Approaches))));
        if (tile.Transitions.Count > 0)
            sections.Add((TagTransitions, Section(s => RoadTransition.Write(s, tile.Transitions, tile.Segments, tile.Paint))));
        if (tile.Parking.Count > 0)
            sections.Add((TagParking, Section(s => ParkingBay.Write(s, tile.Parking))));
        if (tile.JunctionPaths.Count > 0)
            sections.Add((TagJunctionPaths, Section(s => RoadJunctionPath.Write(s, tile.JunctionPaths, tile.Junctions))));
        if (tile.Signals.Any(s => s.ConflictPairs.Count > 0))
            sections.Add((TagConflictPairs, Section(s => RoadConflictPair.Write(s, tile.Signals))));
        if (tile.CatenarySupports.Count > 0 || tile.CatenaryWires.Count > 0)
            sections.Add((TagCatenary, Section(s => RoadCatenary.Write(s, tile.CatenarySupports, tile.CatenaryWires))));
        if (tile.Signals.Any(s => s.Overheads.Count > 0))
            sections.Add((TagOverheads, Section(s => SignalOverhead.Write(s, tile.Signals))));
        if (tile.Signals.Any(s => s.Gantries.Count > 0))
            sections.Add((TagGantries, Section(s => SignGantry.Write(s, tile.Signals))));
        if (tile.Segments.Any(x => x.Rail is not null))
            sections.Add((TagRail, Section(s => RoadRail.Write(s, tile.Segments))));
        if (tile.Segments.Any(x => x.Attributes.StartControl is not null || x.Attributes.EndControl is not null))
            sections.Add((TagJunctionControl, Section(s => RoadEndControl.Write(s, tile.Segments))));
        if (tile.Switches.Count > 0)
            sections.Add((TagSwitches, Section(s => RoadSwitch.Write(s, tile.Switches))));
        if (tile.Stations.Count > 0)
            sections.Add((TagStations, Section(s => RoadStation.Write(s, tile.Stations))));
        if (tile.Platforms.Count > 0)
            sections.Add((TagPlatforms, Section(s => RoadPlatform.Write(s, tile.Platforms))));
        if (tile.RailSignals.Count > 0)
            sections.Add((TagRailSignals, Section(s => RailSignal.Write(s, tile.RailSignals))));
        if (tile.MotorwaySigns.Count > 0)
            sections.Add((TagMotorwaySigns, Section(s => MotorwaySign.Write(s, tile.MotorwaySigns))));
        if (tile.Names.Count > 0)
            sections.Add((TagNames, Section(s => WriteNames(s, tile.Names))));
        if (tile.Segments.Any(x => x.Attributes.Name is not null))
            sections.Add((TagStreetNames, Section(s => WriteStreetNames(s, tile.Segments))));
        if (profile && tile.Profile != RulesProfileId.Switzerland)
            sections.Add((TagProfile, Section(s => { s.Write((byte)1); s.Write((byte)tile.Profile); })));

        w.Write((uint)sections.Count);
        foreach (var (tag, payload) in sections)
        {
            w.Write(tag);
            w.Write((uint)payload.Length);
            w.Write(payload);
        }
    }

    public static RoadTile Decode(Stream input)
    {
        using var r = new BinaryReader(input, Encoding.ASCII, leaveOpen: true);
        uint magic = r.ReadUInt32();
        if (magic != RoadFormat.Magic)
            throw new InvalidDataException($"Bad road magic 0x{magic:X8}");
        ushort version = r.ReadUInt16();
        if (version < RoadFormat.MinReadableVersion || version > RoadFormat.Version)
            throw new InvalidDataException($"Unsupported road version {version}");
        ushort headerFlags = r.ReadUInt16();   // reserved before v3
        var tileFlags = version >= 3 ? (RoadTileFlags)headerFlags : RoadTileFlags.None;

        var id = new TileId(r.ReadInt32(), r.ReadInt32());
        return DecodeBody(input, version, tileFlags, id);
    }

    /// <summary>
    /// Reads what <see cref="EncodeBody"/> wrote: the <paramref name="version"/> and
    /// <paramref name="headFlags"/> come from the .road head or a leaf's section table, the
    /// <paramref name="id"/> is the LV95 tile's (default inside a leaf, which keys by its cube key).
    /// The stream must be seekable (sections are skipped by position).
    /// </summary>
    public static RoadTile DecodeBody(Stream input, ushort version, RoadTileFlags headFlags, TileId id = default)
    {
        if (version < RoadFormat.MinReadableVersion || version > RoadFormat.Version)
            throw new InvalidDataException($"Unsupported road version {version}");
        var tileFlags = version >= 3 ? headFlags : RoadTileFlags.None;
        using var r = new BinaryReader(input, Encoding.ASCII, leaveOpen: true);
        uint count = r.ReadUInt32();
        // v1 wrote a zero here, so a v1 file simply reports no junctions
        uint junctionCount = r.ReadUInt32();

        var raw = new List<(RoadClass, RoadSurface, RoadFlags, float, float[])>((int)count);
        for (uint i = 0; i < count; i++)
        {
            var cls = (RoadClass)r.ReadByte();
            var surface = (RoadSurface)r.ReadByte();
            var flags = (RoadFlags)r.ReadUInt16();
            float width = r.ReadSingle();
            int pointCount = r.ReadUInt16();
            r.ReadUInt16();
            raw.Add((cls, surface, flags, width, ReadFloats(r, pointCount * 3)));
        }

        var junctions = new List<RoadJunction>((int)junctionCount);
        for (uint j = 0; j < junctionCount; j++)
        {
            var cls = (RoadClass)r.ReadByte();
            sbyte layer = r.ReadSByte();
            int vertexCount = r.ReadUInt16();
            int indexCount = r.ReadUInt16();
            r.ReadUInt16();
            var vertices = ReadFloats(r, vertexCount * 3);
            junctions.Add(new RoadJunction
            {
                Class = cls, Layer = layer, Vertices = vertices, Indices = ReadIndices(r, indexCount),
            });
        }

        RoadAttributes[]? attributes = null;
        List<(int Paint, int Segment)>? references = null;
        List<RoadTransition.Raw>? transitions = null;
        List<RoadJunctionPath.Raw>? junctionPaths = null;
        RoadRail?[]? rails = null;
        List<(int Segment, bool AtEnd, RoadEndControl Control)>? controls = null;
        string?[]? streetNames = null;
        var tile = new RoadTile
        {
            Id = id, Segments = new List<RoadSegment>((int)count), Junctions = junctions,
            Version = version, Flags = tileFlags,
        };

        if (version >= 3)
        {
            uint sectionCount = r.ReadUInt32();
            for (uint s = 0; s < sectionCount; s++)
            {
                uint tag = r.ReadUInt32();
                long length = r.ReadUInt32();
                long end = input.Position + length;
                if (tag == TagAttributes)
                {
                    uint n = r.ReadUInt32();
                    int recordSize = r.ReadUInt16();
                    r.ReadUInt16();
                    if (n != count || recordSize < RoadAttributes.BaseRecordSize)
                        throw new InvalidDataException($"Bad attribute section ({n} records of {recordSize} B for {count} segments)");
                    attributes = new RoadAttributes[n];
                    for (int i = 0; i < n; i++) attributes[i] = ReadAttributes(r, recordSize);
                }
                else if (tag == TagAttributePalette)
                {
                    int distinct = r.Read7BitEncodedInt();
                    int recordSize = r.ReadByte();
                    if (recordSize < RoadAttributes.BaseRecordSize)
                        throw new InvalidDataException($"Bad attribute palette record size {recordSize}");
                    var palette = new RoadAttributes[distinct];
                    for (int i = 0; i < distinct; i++) palette[i] = ReadAttributes(r, recordSize);
                    attributes = new RoadAttributes[count];
                    for (int i = 0; i < count; i++) attributes[i] = palette[r.Read7BitEncodedInt()];
                }
                else if (tag == TagPaintCompact)
                {
                    references = ReadPaint(r, tile.Paint);
                }
                else if (tag == TagPaint)
                {
                    uint n = r.ReadUInt32();
                    for (uint i = 0; i < n; i++)
                    {
                        var shape = (PaintShape)r.ReadByte();
                        var type = (PaintType)r.ReadByte();
                        byte variant = r.ReadByte();
                        r.ReadByte();
                        uint rgba = r.ReadUInt32();
                        float width = r.ReadSingle(), dash = r.ReadSingle(), gap = r.ReadSingle();
                        int vertexCount = r.ReadUInt16(), indexCount = r.ReadUInt16();
                        tile.Paint.Add(new RoadPaint
                        {
                            Shape = shape, Type = type, Variant = variant, Rgba = rgba,
                            Width = width, Dash = dash, Gap = gap,
                            Vertices = ReadFloats(r, vertexCount * 3), Indices = ReadIndices(r, indexCount),
                        });
                    }
                }
                else if (tag == TagPointProps)
                {
                    uint n = r.ReadUInt32();
                    int recordSize = r.ReadUInt16();
                    r.ReadUInt16();
                    for (uint i = 0; i < n; i++)
                    {
                        tile.PointProps.Add(new RoadPointProp(
                            (PointPropType)r.ReadByte(), r.ReadByte(), (PropFlags)r.ReadUInt16(),
                            r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
                        Skip(r, recordSize - RoadPointProp.RecordSize);
                    }
                }
                else if (tag == TagLinearProps)
                {
                    uint n = r.ReadUInt32();
                    for (uint i = 0; i < n; i++)
                    {
                        var type = (LinearPropType)r.ReadByte();
                        byte variant = r.ReadByte();
                        var flags = (PropFlags)r.ReadUInt16();
                        float thickness = r.ReadSingle(), param = r.ReadSingle();
                        int pointCount = r.ReadUInt16();
                        r.ReadUInt16();
                        tile.LinearProps.Add(new RoadLinearProp
                        {
                            Type = type, Variant = variant, Flags = flags, Thickness = thickness,
                            Param = param, Points = ReadFloats(r, pointCount * 4),
                        });
                    }
                }
                else if (tag == TagAreaProps)
                {
                    uint n = r.ReadUInt32();
                    for (uint i = 0; i < n; i++)
                    {
                        var type = (AreaPropType)r.ReadByte();
                        byte variant = r.ReadByte();
                        var flags = (PropFlags)r.ReadUInt16();
                        float height = r.ReadSingle();
                        int vertexCount = r.ReadUInt16(), indexCount = r.ReadUInt16();
                        tile.AreaProps.Add(new RoadAreaProp
                        {
                            Type = type, Variant = variant, Flags = flags, Height = height,
                            Vertices = ReadFloats(r, vertexCount * 3), Indices = ReadIndices(r, indexCount),
                        });
                    }
                }
                else if (tag == TagSignals)
                {
                    if (RoadSignal.Read(r) is { } signals) tile.Signals.AddRange(signals);
                    else input.Position = end;   // a newer section version: skipped whole
                }
                else if (tag == TagApproaches)
                {
                    if (RoadApproach.Read(r) is { } approaches) tile.Approaches.AddRange(approaches);
                    else input.Position = end;
                }
                else if (tag == TagTransitions)
                {
                    transitions = RoadTransition.Read(r);
                    if (transitions is null) input.Position = end;   // a newer section version: skipped whole
                }
                else if (tag == TagConflictPairs)
                {
                    // after SGNL in the file: the signals are read by now
                    if (!RoadConflictPair.Read(r, tile.Signals)) input.Position = end;
                }
                else if (tag == TagCatenary)
                {
                    if (!RoadCatenary.Read(r, tile.CatenarySupports, tile.CatenaryWires)) input.Position = end;
                }
                else if (tag == TagOverheads)
                {
                    // after SGNL in the file: the signals are read by now
                    if (!SignalOverhead.Read(r, tile.Signals)) input.Position = end;
                }
                else if (tag == TagGantries)
                {
                    // after SGNL in the file: the signals are read by now
                    if (!SignGantry.Read(r, tile.Signals)) input.Position = end;
                }
                else if (tag == TagJunctionPaths)
                {
                    junctionPaths = RoadJunctionPath.Read(r);
                    if (junctionPaths is null) input.Position = end;   // a newer section version: skipped whole
                }
                else if (tag == TagSwitches)
                {
                    if (RoadSwitch.Read(r, (int)count) is { } switches) tile.Switches.AddRange(switches);
                    else input.Position = end;   // a newer section version: skipped whole
                }
                else if (tag == TagStations)
                {
                    if (RoadStation.Read(r) is { } stations) tile.Stations.AddRange(stations);
                    else input.Position = end;   // a newer section version: skipped whole
                }
                else if (tag == TagPlatforms)
                {
                    if (RoadPlatform.Read(r, (int)count) is { } platforms) tile.Platforms.AddRange(platforms);
                    else input.Position = end;   // a newer section version: skipped whole
                }
                else if (tag == TagProfile)
                {
                    if (r.ReadByte() == 1) tile.Profile = (RulesProfileId)r.ReadByte();
                    input.Position = end;   // a newer version: skipped whole (the tile reads as Swiss)
                }
                else if (tag == TagMotorwaySigns)
                {
                    if (MotorwaySign.Read(r) is { } motorwaySigns) tile.MotorwaySigns.AddRange(motorwaySigns);
                    else input.Position = end;   // a newer section version: skipped whole
                }
                else if (tag == TagRailSignals)
                {
                    if (RailSignal.Read(r, (int)count) is { } signals) tile.RailSignals.AddRange(signals);
                    else input.Position = end;   // a newer section version: skipped whole
                }
                else if (tag == TagNames)
                {
                    if (ReadNames(r) is { } names) tile.Names.AddRange(names);
                    else input.Position = end;   // a newer section version: skipped whole
                }
                else if (tag == TagStreetNames)
                {
                    streetNames = ReadStreetNames(r, (int)count);
                    if (streetNames is null)   // a newer section version: skipped whole, the names as if never looked up
                    {
                        input.Position = end;
                        tile.Flags &= ~RoadTileFlags.StreetNames;
                    }
                }
                else if (tag == TagJunctionControl)
                {
                    controls = RoadEndControl.Read(r);
                    if (controls is null) input.Position = end;   // a newer section version: skipped whole
                }
                else if (tag == TagRail)
                {
                    rails = RoadRail.Read(r, (int)count);
                    if (rails is null) input.Position = end;   // a newer section version: skipped whole
                }
                else if (tag == TagParking)
                {
                    if (ParkingBay.Read(r) is { } bays) tile.Parking.AddRange(bays);
                    else input.Position = end;   // a newer section version: skipped whole
                }
                if (input.Position > end)
                    throw new InvalidDataException($"Road section 0x{tag:X8} overran its length");
                Skip(r, (int)(end - input.Position));   // unknown tag, or a longer future record
            }
        }

        // junction control (#2231) onto its segments' attributes
        if (controls is not null && attributes is not null)
            foreach (var (si, atEnd, control) in controls)
            {
                if (si >= attributes.Length) throw new InvalidDataException($"JCTL on segment {si} of {attributes.Length}");
                attributes[si] = atEnd ? attributes[si] with { EndControl = control } : attributes[si] with { StartControl = control };
            }
        if (streetNames is not null && attributes is not null)   // #2771
            for (int i = 0; i < attributes.Length; i++)
                if (streetNames[i] is { } name) attributes[i] = attributes[i] with { Name = name };
        for (int i = 0; i < raw.Count; i++)
        {
            var (cls, surface, flags, width, points) = raw[i];
            tile.Segments.Add(new RoadSegment
            {
                Class = cls, Surface = surface, Flags = flags, Width = width, Points = points,
                Attributes = attributes is null ? default
                    : (tile.Flags & RoadTileFlags.Bikes) != 0 ? attributes[i] : WithoutBikes(attributes[i]),
                Rail = rails?[i],
            });
        }
        if (references is not null)
            foreach (var (pi, si) in references)
            {
                if (si >= tile.Segments.Count) throw new InvalidDataException($"Paint references segment {si} of {tile.Segments.Count}");
                var p = tile.Paint[pi];
                tile.Paint[pi] = RoadPaint.AlongSegment(tile.Segments[si], p.Type, p.Rgba, p.Width, p.Dash, p.Gap, p.Offset, p.From, p.To, p.Variant);
            }
        // transitions (#818) and their lines, rebuilt on their segments as the network stage built them
        foreach (var tr in transitions ?? [])
        {
            if (tr.Segment >= tile.Segments.Count) throw new InvalidDataException($"Transition on segment {tr.Segment} of {tile.Segments.Count}");
            var t = new RoadTransition { Segment = tile.Segments[tr.Segment], Stations = tr.Stations, Centre = tr.Centre, Anchor = tr.Anchor, Strips = tr.Strips };
            tile.Transitions.Add(t);
            foreach (var l in tr.Lines)
                tile.Paint.Add(RoadPaint.AlongTransition(t, l.Boundary, l.Type, l.Rgba, l.Width, l.Dash, l.Gap, l.Offset, l.From, l.To));
        }
        // junction paths (#818 phase 5) on the tile's caps
        if (junctionPaths is not null) tile.JunctionPaths.AddRange(RoadJunctionPath.Resolve(junctionPaths, tile.Junctions));
        return tile;
    }

    /// <summary>The tile's paint in the order a decoder gives it back: PNT2's, then each transition's lines (<c>TRNS</c>).</summary>
    public static List<RoadPaint> PaintInFileOrder(RoadTile tile)
    {
        var order = PaintOutsideTransitions(tile);
        if (tile.Transitions.Count == 0) return order;
        order = order.ToList();
        foreach (var t in tile.Transitions) order.AddRange(tile.Paint.Where(p => ReferenceEquals(p.Transition, t)));
        return order;
    }

    /// <summary>The tile's paint but the lines along its own transitions (those go into <c>TRNS</c>).</summary>
    private static List<RoadPaint> PaintOutsideTransitions(RoadTile tile)
    {
        if (tile.Transitions.Count == 0) return tile.Paint;
        var mine = new HashSet<RoadTransition>(tile.Transitions, ReferenceEqualityComparer.Instance);
        return tile.Paint.Where(p => p.Transition is null || !mine.Contains(p.Transition)).ToList();
    }

    private static void WriteLegacyAttributes(BinaryWriter s, RoadTile tile)
    {
        s.Write((uint)tile.Segments.Count);
        s.Write((ushort)RoadAttributes.RecordSize);
        s.Write((ushort)0);
        foreach (var seg in tile.Segments) WriteAttributes(s, seg.Attributes);
    }

    /// <summary>The most triangles one area prop can carry: its index count is a <c>u16</c>.</summary>
    private const int MaxAreaTriangles = ushort.MaxValue / 3;

    /// <summary>
    /// An area prop as the format can hold it (#850): itself when its vertex and index counts fit their
    /// <c>u16</c>s, else parts of at most <see cref="MaxAreaTriangles"/> whole triangles each, every
    /// part with only the vertices it uses, re-indexed, and the prop's type, variant, flags and height.
    /// A town's sidewalks can be one prop of 100 000 indices. The game finds a prop's outline (its kerb
    /// faces, the terrain blend) as the edges only one of its triangles uses, so a part is made of whole
    /// pieces (triangles joined by shared edges) and no cut adds an outline; only a single piece too big
    /// for one prop is cut, in triangle order.
    /// </summary>
    internal static IEnumerable<RoadAreaProp> FitAreaProp(RoadAreaProp p)
    {
        if (p.Vertices.Length / 3 <= ushort.MaxValue && p.Indices.Length <= ushort.MaxValue)
        {
            yield return p;
            yield break;
        }
        int triangles = p.Indices.Length / 3;
        // pieces: triangles joined by a shared edge
        var parent = new int[triangles];
        for (int t = 0; t < triangles; t++) parent[t] = t;
        int Find(int t)
        {
            while (parent[t] != t) t = parent[t] = parent[parent[t]];
            return t;
        }
        var edgeOwner = new Dictionary<uint, int>();
        for (int t = 0; t < triangles; t++)
            for (int k = 0; k < 3; k++)
            {
                ushort a = p.Indices[t * 3 + k], b = p.Indices[t * 3 + (k + 1) % 3];
                uint edge = a < b ? (uint)a << 16 | b : (uint)b << 16 | a;
                if (edgeOwner.TryGetValue(edge, out int other)) parent[Find(t)] = Find(other);
                else edgeOwner.Add(edge, t);
            }
        // pieces in the order of their first triangle, packed into parts
        var pieces = new Dictionary<int, List<int>>();
        var order = new List<List<int>>();
        for (int t = 0; t < triangles; t++)
        {
            int root = Find(t);
            if (!pieces.TryGetValue(root, out var piece)) { pieces.Add(root, piece = new List<int>()); order.Add(piece); }
            piece.Add(t);
        }
        var part = new List<int>();
        foreach (var piece in order)
        {
            if (part.Count + piece.Count > MaxAreaTriangles && part.Count > 0)
            {
                yield return AreaPart(p, part);
                part.Clear();
            }
            for (int i = 0; i < piece.Count; i += MaxAreaTriangles)
            {
                int n = Math.Min(MaxAreaTriangles, piece.Count - i);
                part.AddRange(piece.GetRange(i, n));
                if (part.Count == MaxAreaTriangles) { yield return AreaPart(p, part); part.Clear(); }
            }
        }
        if (part.Count > 0) yield return AreaPart(p, part);
    }

    /// <summary>The triangles <paramref name="triangles"/> of <paramref name="p"/> as a prop of their own.</summary>
    private static RoadAreaProp AreaPart(RoadAreaProp p, List<int> triangles)
    {
        var remap = new Dictionary<ushort, ushort>();
        var vertices = new List<float>();
        var indices = new ushort[triangles.Count * 3];
        for (int k = 0; k < indices.Length; k++)
        {
            ushort old = p.Indices[triangles[k / 3] * 3 + k % 3];
            if (!remap.TryGetValue(old, out ushort now))
            {
                now = (ushort)remap.Count;
                remap.Add(old, now);
                vertices.Add(p.Vertices[old * 3]);
                vertices.Add(p.Vertices[old * 3 + 1]);
                vertices.Add(p.Vertices[old * 3 + 2]);
            }
            indices[k] = now;
        }
        return new RoadAreaProp
        {
            Type = p.Type, Variant = p.Variant, Flags = p.Flags, Height = p.Height,
            Vertices = vertices.ToArray(), Indices = indices,
        };
    }

    private static void WriteLegacyPaint(BinaryWriter s, RoadTile tile)
    {
        s.Write((uint)tile.Paint.Count);
        foreach (var p in tile.Paint)
        {
            s.Write((byte)p.Shape);
            s.Write((byte)p.Type);
            s.Write(p.Variant);
            s.Write((byte)0);
            s.Write(p.Rgba);
            s.Write(p.Width);
            s.Write(p.Dash);
            s.Write(p.Gap);
            s.Write(checked((ushort)(p.Vertices.Length / 3)));
            s.Write(checked((ushort)p.Indices.Length));
            WriteFloats(s, p.Vertices);
            foreach (ushort i in p.Indices) s.Write(i);
        }
    }

    /// <summary>ATR2: <c>distinct varint, recordSize u8</c>, the distinct 24 B records, then a varint index per segment.</summary>
    private static void WriteAttributePalette(BinaryWriter s, RoadTile tile)
    {
        var index = new Dictionary<RoadAttributes, int>();
        var order = new List<RoadAttributes>();
        // the end controls (#2231) are JCTL's and the name (#2771) SNAM's, not the record's: segments differing only there share it
        static RoadAttributes Key(RoadAttributes a) => a.StartControl is null && a.EndControl is null && a.Name is null ? a
            : a with { StartControl = null, EndControl = null, Name = null };
        foreach (var seg in tile.Segments)
            if (index.TryAdd(Key(seg.Attributes), order.Count)) order.Add(Key(seg.Attributes));
        s.Write7BitEncodedInt(order.Count);
        s.Write((byte)RoadAttributes.RecordSize);
        foreach (var a in order) WriteAttributes(s, a);
        foreach (var seg in tile.Segments) s.Write7BitEncodedInt(index[Key(seg.Attributes)]);
    }

    private readonly record struct PaintStyle(PaintShape Shape, PaintType Type, byte Variant, uint Rgba, float Width, float Dash, float Gap);

    /// <summary>
    /// PNT2 (#116b). <c>styleCount varint</c>, styles of 19 B (<c>shape, type, variant u8, rgba u32,
    /// width, dash, gap f32</c>); <c>count varint</c>, then per primitive <c>style * 2 + kind</c>
    /// varint and: kind 1, a line along a segment: <c>segment varint, offset zigzag mm, from varint
    /// cm, to varint cm (0 = to the end)</c>, the decoder rebuilds its vertices
    /// (<see cref="RoadPaintGeometry.Along"/>); kind 0, geometry: <c>vertexCount, indexCount varint</c>,
    /// xyz as zigzag varint mm deltas from the previous vertex (the first from 0), indices varint.
    /// </summary>
    private static void WritePaint(BinaryWriter s, RoadTile tile)
    {
        var segments = new Dictionary<RoadSegment, int>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < tile.Segments.Count; i++) segments[tile.Segments[i]] = i;
        var styles = new Dictionary<PaintStyle, int>();
        var order = new List<PaintStyle>();
        int StyleOf(RoadPaint p)
        {
            var key = new PaintStyle(p.Shape, p.Type, p.Variant, p.Rgba, p.Width, p.Dash, p.Gap);
            if (!styles.TryGetValue(key, out int k)) { styles[key] = k = order.Count; order.Add(key); }
            return k;
        }
        var paint = PaintOutsideTransitions(tile);
        var ids = paint.Select(StyleOf).ToArray();

        s.Write7BitEncodedInt(order.Count);
        foreach (var st in order)
        {
            s.Write((byte)st.Shape); s.Write((byte)st.Type); s.Write(st.Variant);
            s.Write(st.Rgba); s.Write(st.Width); s.Write(st.Dash); s.Write(st.Gap);
        }
        s.Write7BitEncodedInt(paint.Count);
        for (int k = 0; k < paint.Count; k++)
        {
            var p = paint[k];
            // a reference to a segment this tile does not hold (replaced since) falls back to geometry
            if (p.Segment is { } seg && p.Shape == PaintShape.Polyline && segments.TryGetValue(seg, out int si))
            {
                s.Write7BitEncodedInt(ids[k] * 2 + 1);
                s.Write7BitEncodedInt(si);
                WriteZigzag(s, (int)Math.Round(p.Offset * 1000.0));
                s.Write7BitEncodedInt((int)Math.Round(p.From * 100.0));
                s.Write7BitEncodedInt(float.IsPositiveInfinity(p.To) ? 0 : Math.Max(1, (int)Math.Round(p.To * 100.0)));
                continue;
            }
            s.Write7BitEncodedInt(ids[k] * 2);
            s.Write7BitEncodedInt(p.Vertices.Length / 3);
            s.Write7BitEncodedInt(p.Indices.Length);
            long x = 0, y = 0, z = 0;
            for (int i = 0; i + 2 < p.Vertices.Length; i += 3)
            {
                long qx = Mm(p.Vertices[i]), qy = Mm(p.Vertices[i + 1]), qz = Mm(p.Vertices[i + 2]);
                WriteZigzag(s, checked((int)(qx - x))); WriteZigzag(s, checked((int)(qy - y))); WriteZigzag(s, checked((int)(qz - z)));
                (x, y, z) = (qx, qy, qz);
            }
            foreach (ushort i in p.Indices) s.Write7BitEncodedInt(i);
        }
    }

    private static long Mm(float v) => (long)Math.Round(v * 1000.0);

    /// <summary>Reads PNT2 into <paramref name="into"/>; returns the lines along a segment, rebuilt once the segments are read.</summary>
    private static List<(int Paint, int Segment)> ReadPaint(BinaryReader r, List<RoadPaint> into)
    {
        int styleCount = r.Read7BitEncodedInt();
        var styles = new PaintStyle[styleCount];
        for (int i = 0; i < styleCount; i++)
            styles[i] = new PaintStyle((PaintShape)r.ReadByte(), (PaintType)r.ReadByte(), r.ReadByte(), r.ReadUInt32(),
                r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        var references = new List<(int, int)>();
        int n = r.Read7BitEncodedInt();
        for (int k = 0; k < n; k++)
        {
            int head = r.Read7BitEncodedInt();
            var st = styles[head >> 1];
            if ((head & 1) != 0)
            {
                int segment = r.Read7BitEncodedInt();
                float offset = ReadZigzag(r) / 1000f;
                float from = (float)(r.Read7BitEncodedInt() / 100.0);
                int to = r.Read7BitEncodedInt();
                references.Add((into.Count, segment));
                into.Add(new RoadPaint
                {
                    Shape = st.Shape, Type = st.Type, Variant = st.Variant, Rgba = st.Rgba, Width = st.Width, Dash = st.Dash, Gap = st.Gap,
                    Offset = offset, From = from, To = to == 0 ? float.PositiveInfinity : (float)(to / 100.0), Vertices = [],
                });
                continue;
            }
            int vertexCount = r.Read7BitEncodedInt(), indexCount = r.Read7BitEncodedInt();
            var v = new float[vertexCount * 3];
            long x = 0, y = 0, z = 0;
            for (int i = 0; i < v.Length; i += 3)
            {
                x += ReadZigzag(r); y += ReadZigzag(r); z += ReadZigzag(r);
                v[i] = (float)(x / 1000.0); v[i + 1] = (float)(y / 1000.0); v[i + 2] = (float)(z / 1000.0);
            }
            var indices = new ushort[indexCount];
            for (int i = 0; i < indexCount; i++) indices[i] = checked((ushort)r.Read7BitEncodedInt());
            into.Add(new RoadPaint
            {
                Shape = st.Shape, Type = st.Type, Variant = st.Variant, Rgba = st.Rgba, Width = st.Width, Dash = st.Dash, Gap = st.Gap,
                Vertices = v, Indices = indices,
            });
        }
        return references;
    }

    private static void WriteZigzag(BinaryWriter w, int v) => w.Write7BitEncodedInt((v << 1) ^ (v >> 31));

    private static int ReadZigzag(BinaryReader r)
    {
        uint u = (uint)r.Read7BitEncodedInt();
        return (int)(u >> 1) ^ -(int)(u & 1);
    }

    public static void WriteAttributes(BinaryWriter w, RoadAttributes a)
    {
        // #1107: a bus lane's travel as two flag bits (only where it is not the side's usual way), its width in the pad word
        var flags = a.Flags & ~(RoadAttrFlags.BusLeftAlong | RoadAttrFlags.BusRightAgainst);
        if (a.Left.HasBusLane && a.Left.BusTravel > 0) flags |= RoadAttrFlags.BusLeftAlong;
        if (a.Right.HasBusLane && a.Right.BusTravel < 0) flags |= RoadAttrFlags.BusRightAgainst;
        w.Write((ushort)flags);
        w.Write(a.OneWay);
        w.Write(a.Layer);
        w.Write(a.LanesForward);
        w.Write(a.LanesBackward);
        w.Write(a.Priority);
        w.Write((byte)a.More);   // #1107: the pad byte older readers skip
        w.Write(a.WidthCm);
        WriteSide(w, a.Left);
        WriteSide(w, a.Right);
        // the pad word older readers skip: each side's bus lane width (#1107), 0 = none
        w.Write((ushort)((a.Left.HasBusLane ? a.Left.BusDm : 0) | (a.Right.HasBusLane ? a.Right.BusDm : 0) << 8));
        // #120: each side's shift off the ribbon's edge, after the 24 B older readers stop at
        w.Write(a.Left.ShiftStartCm); w.Write(a.Left.ShiftEndCm);
        w.Write(a.Right.ShiftStartCm); w.Write(a.Right.ShiftEndCm);
        // #2523: the zone and the limits, after the 32 B older readers stop at
        w.Write((byte)a.Zone); w.Write(a.SpeedForward); w.Write(a.SpeedBackward); w.Write((byte)a.Paving);   // #2282: the paving in the spare byte
    }

    private static void WriteSide(BinaryWriter w, RoadSide s)
    {
        w.Write(s.SidewalkDm);
        w.Write((byte)s.Bike);
        w.Write(s.BikeDm);
        w.Write(s.KerbCm);
        w.Write(s.VergeDm);
        w.Write(s.BufferDm);   // #120; a pad byte before, so older readers ignore it
    }

    /// <summary>One record of <paramref name="recordSize"/> bytes: the base 24, the side shifts when present, the rest skipped.</summary>
    public static RoadAttributes ReadAttributes(BinaryReader r, int recordSize)
    {
        var flags = (RoadAttrFlags)r.ReadUInt16();
        sbyte oneWay = r.ReadSByte(), layer = r.ReadSByte();
        byte fwd = r.ReadByte(), bwd = r.ReadByte(), priority = r.ReadByte();
        var more = (RoadAttrFlags2)r.ReadByte();
        ushort width = r.ReadUInt16();
        var left = ReadSide(r);
        var right = ReadSide(r);
        ushort bus = r.ReadUInt16();
        if (bus != 0)
        {
            byte leftBus = (byte)(bus & 0xFF), rightBus = (byte)(bus >> 8);
            if (leftBus > 0) left = left with { BusDm = leftBus, BusTravel = (sbyte)((flags & RoadAttrFlags.BusLeftAlong) != 0 ? 1 : -1) };
            if (rightBus > 0) right = right with { BusDm = rightBus, BusTravel = (sbyte)((flags & RoadAttrFlags.BusRightAgainst) != 0 ? -1 : 1) };
        }
        flags &= ~(RoadAttrFlags.BusLeftAlong | RoadAttrFlags.BusRightAgainst);
        int read = RoadAttributes.BaseRecordSize;
        if (recordSize >= RoadAttributes.ShiftRecordSize)
        {
            left = left with { ShiftStartCm = r.ReadUInt16(), ShiftEndCm = r.ReadUInt16() };
            right = right with { ShiftStartCm = r.ReadUInt16(), ShiftEndCm = r.ReadUInt16() };
            read = RoadAttributes.ShiftRecordSize;
        }
        var zone = RoadZone.None;
        byte speedFwd = 0, speedBwd = 0;
        var paving = RoadPaving.Unknown;
        if (recordSize >= RoadAttributes.RecordSize)
        {
            zone = (RoadZone)r.ReadByte();
            if (zone > RoadZone.Pedestrian) zone = RoadZone.None;
            speedFwd = r.ReadByte(); speedBwd = r.ReadByte();
            // #2282: the paving (0 in every tile before it)
            paving = (RoadPaving)r.ReadByte();
            if (paving > RoadPaving.Paving) paving = RoadPaving.Unknown;
            read = RoadAttributes.RecordSize;
        }
        Skip(r, recordSize - read);
        return new RoadAttributes(flags, oneWay, layer, fwd, bwd, priority, width, left, right, more,
            Zone: zone, SpeedForward: speedFwd, SpeedBackward: speedBwd, Paving: paving);
    }

    /// <summary>A record from before #120: OSM's cycleway tags, never planned, are not drawn (<see cref="RoadTileFlags.Bikes"/>).</summary>
    private static RoadAttributes WithoutBikes(RoadAttributes a)
    {
        static RoadSide Clear(RoadSide s) => s.Bike == BikeKind.None && s.BikeDm == 0 ? s
            : s with { Bike = BikeKind.None, BikeDm = 0, VergeDm = 0, BufferDm = 0 };
        return a with { Left = Clear(a.Left), Right = Clear(a.Right) };
    }

    private static RoadSide ReadSide(BinaryReader r)
    {
        return new RoadSide(r.ReadByte(), (BikeKind)r.ReadByte(), r.ReadByte(), r.ReadByte(), r.ReadByte(), r.ReadByte());
    }

    private static byte[] Section(Action<BinaryWriter> write)
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true)) write(w);
        return ms.ToArray();
    }

    private static void WriteFloats(BinaryWriter w, float[] values)
    {
        foreach (float v in values) w.Write(v);
    }

    private static float[] ReadFloats(BinaryReader r, int n)
    {
        var bytes = r.ReadBytes(n * 4);
        if (bytes.Length != n * 4) throw new EndOfStreamException();
        var values = new float[n];
        Buffer.BlockCopy(bytes, 0, values, 0, bytes.Length);   // every target is little-endian
        return values;
    }

    private static ushort[] ReadIndices(BinaryReader r, int n)
    {
        var bytes = r.ReadBytes(n * 2);
        if (bytes.Length != n * 2) throw new EndOfStreamException();
        var values = new ushort[n];
        Buffer.BlockCopy(bytes, 0, values, 0, bytes.Length);
        return values;
    }

    private static void Skip(BinaryReader r, int n)
    {
        if (n > 0 && r.ReadBytes(n).Length != n) throw new EndOfStreamException();
    }

    private const byte StreetNamesVersion = 1;

    /// <summary>
    /// <c>SNAM</c> (#2771): <c>version u8, count varint</c>, each distinct name a varint byte count and its UTF-8, then a varint
    /// per segment: 0 for none, else the name's place in the list plus one.
    /// </summary>
    private static void WriteStreetNames(BinaryWriter w, List<RoadSegment> segments)
    {
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        var names = new List<string>();
        foreach (var s in segments)
            if (s.Attributes.Name is { } n && index.TryAdd(n, names.Count + 1)) names.Add(n);
        w.Write(StreetNamesVersion);
        WriteNameList(w, names);
        foreach (var s in segments) w.Write7BitEncodedInt(s.Attributes.Name is { } n ? index[n] : 0);
    }

    private static string?[]? ReadStreetNames(BinaryReader r, int segments)
    {
        if (r.ReadByte() != StreetNamesVersion) return null;
        var names = ReadNameList(r);
        var of = new string?[segments];
        for (int i = 0; i < segments; i++)
        {
            int k = r.Read7BitEncodedInt();
            if (k < 0 || k > names.Count) throw new InvalidDataException($"SNAM names {k} of {names.Count} on segment {i}");
            of[i] = k == 0 ? null : names[k - 1];
        }
        return of;
    }

    private const byte NamesVersion = 1;

    /// <summary><c>STNM</c> (#2242): <c>version u8, count varint</c>, each name a varint byte count and its UTF-8.</summary>
    private static void WriteNames(BinaryWriter w, List<string> names)
    {
        w.Write(NamesVersion);
        WriteNameList(w, names);
    }

    private static void WriteNameList(BinaryWriter w, List<string> names)
    {
        w.Write7BitEncodedInt(names.Count);
        foreach (var name in names)
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(name);
            w.Write7BitEncodedInt(bytes.Length);
            w.Write(bytes);
        }
    }

    private static List<string>? ReadNames(BinaryReader r) => r.ReadByte() == NamesVersion ? ReadNameList(r) : null;

    private static List<string> ReadNameList(BinaryReader r)
    {
        int n = r.Read7BitEncodedInt();
        var names = new List<string>(n);
        for (int i = 0; i < n; i++) names.Add(System.Text.Encoding.UTF8.GetString(r.ReadBytes(r.Read7BitEncodedInt())));
        return names;
    }
}
