namespace UnitSport.Terrain.Format;

/// <summary>What a rail signal shows (#2063 phase 6): a main signal, a distant one (the next main's aspect ahead), both on one mast, or a block signal on the open line.</summary>
public enum RailSignalKind : byte { Main = 1, Distant = 2, Combined = 3, Block = 4 }

/// <summary>What a rail signal guards: a station's way in, a platform track's way out, or the next block on the open line.</summary>
public enum RailSignalRole : byte { Entry = 1, Exit = 2, Block = 3 }

/// <summary>Rail signal record flags.</summary>
[Flags]
public enum RailSignalFlags : ushort
{
    None = 0,
    /// <summary>OpenStreetMap's signal took the generated one's place (its position, kind and name; ODbL).</summary>
    Osm = 1 << 0,
    /// <summary>Placed by the rules alone.</summary>
    Generated = 1 << 1,
}

/// <summary>
/// A railway signal (#2063 phase 6, section <c>RSIG</c>, <c>docs/plans/rail-network.md</c>), in the tile holding its point;
/// tile-local like every road record (x east, y up, z south).
/// <list type="bullet">
/// <item><see cref="X"/>, <see cref="Y"/>, <see cref="Z"/>: on the track's centre line where it applies (y the track line's height;
/// the rail top is 0.18 m above). <see cref="DirX"/>/<see cref="DirZ"/>: the unit direction of travel of the trains it faces (its
/// lamps look back along it, at the coming train).</item>
/// <item>The mast stands <see cref="Offset"/> m from the track centre on <see cref="Side"/> of that direction (a
/// <see cref="PlatformSide"/>: Left or Right as the train sees it): away from the track's partner on a double track, left on a
/// single one (Swiss left-hand running).</item>
/// <item><see cref="Segment"/>: the tile's rail segment it stands on (-1 when that is another tile's), <see cref="Along"/> metres
/// from its first point, <see cref="Facing"/> +1 for trains running along its drawing, -1 against. <see cref="TrackId"/>: the
/// <c>RATR</c> track's.</item>
/// <item><see cref="Name"/>: OSM's <c>ref</c>, else a generated one (entry A/B, exit C/D with the track number, a block signal its
/// line km). <see cref="SignalId"/>: the same in every tile and rebuild (<see cref="IdOf"/>). <see cref="StationId"/>: the
/// <see cref="RoadStation"/>'s for entry and exit signals, 0 for block signals.</item>
/// </list>
/// The tiles hold no block records: a block is the track from one signal to the next of its direction, and a single track's runs
/// station to station, often longer than a block's halo, so blocks are built at runtime over the loaded rail graph.
/// </summary>
public sealed class RailSignal
{
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public float DirX { get; set; }
    public float DirZ { get; set; }
    public RailSignalKind Kind { get; init; }
    public RailSignalRole Role { get; init; }
    public PlatformSide Side { get; init; }
    public float Offset { get; init; }
    public int Segment { get; set; } = -1;
    public float Along { get; set; }
    public sbyte Facing { get; set; }
    public ulong TrackId { get; init; }
    public string Name { get; init; } = "";
    public ulong SignalId { get; init; }
    public long OsmId { get; init; }
    public ulong StationId { get; init; }
    public RailSignalFlags Flags { get; init; }

    public const byte SectionVersion = 1;

    /// <summary>The mast's distance from the track centre (m), standard gauge and metre gauge.</summary>
    public const float StandardOffset = 2.6f, MetreOffset = 2.2f;

    /// <summary>
    /// <c>version u8</c>, <c>count varint</c>, per record: x y z dirX dirZ f32, kind role side u8, offset f32, segment zigzag varint,
    /// along f32, facing i8, trackId u64, name (a string), signalId u64, osmId i64, stationId u64, flags u16.
    /// </summary>
    public static void Write(BinaryWriter w, IReadOnlyList<RailSignal> signals)
    {
        w.Write(SectionVersion);
        w.Write7BitEncodedInt(signals.Count);
        foreach (var s in signals)
        {
            w.Write(s.X);
            w.Write(s.Y);
            w.Write(s.Z);
            w.Write(s.DirX);
            w.Write(s.DirZ);
            w.Write((byte)s.Kind);
            w.Write((byte)s.Role);
            w.Write((byte)s.Side);
            w.Write(s.Offset);
            w.Write7BitEncodedInt((s.Segment << 1) ^ (s.Segment >> 31));
            w.Write(s.Along);
            w.Write(s.Facing);
            w.Write(s.TrackId);
            w.Write(s.Name);
            w.Write(s.SignalId);
            w.Write(s.OsmId);
            w.Write(s.StationId);
            w.Write((ushort)s.Flags);
        }
    }

    /// <summary>Null for a section of another version (the caller skips it); a segment past the tile's count becomes -1.</summary>
    public static List<RailSignal>? Read(BinaryReader r, int segmentCount)
    {
        if (r.ReadByte() != SectionVersion) return null;
        var result = new List<RailSignal>();
        for (int n = r.Read7BitEncodedInt(); n > 0; n--)
        {
            float x = r.ReadSingle(), y = r.ReadSingle(), z = r.ReadSingle(), dx = r.ReadSingle(), dz = r.ReadSingle();
            var kind = (RailSignalKind)r.ReadByte();
            var role = (RailSignalRole)r.ReadByte();
            var side = (PlatformSide)r.ReadByte();
            float offset = r.ReadSingle();
            int z7 = r.Read7BitEncodedInt();
            int seg = (z7 >> 1) ^ -(z7 & 1);
            float along = r.ReadSingle();
            sbyte facing = r.ReadSByte();
            ulong track = r.ReadUInt64();
            string name = r.ReadString();
            ulong id = r.ReadUInt64();
            long osm = r.ReadInt64();
            ulong station = r.ReadUInt64();
            var flags = (RailSignalFlags)r.ReadUInt16();
            result.Add(new RailSignal
            {
                X = x, Y = y, Z = z, DirX = dx, DirZ = dz, Kind = kind, Role = role, Side = side, Offset = offset,
                Segment = seg >= 0 && seg < segmentCount ? seg : -1, Along = along, Facing = facing, TrackId = track, Name = name,
                SignalId = id, OsmId = osm, StationId = station, Flags = flags,
            });
        }
        return result;
    }

    /// <summary>
    /// The stable id: FNV-1a 64 of the track id, the along-line metre (rounded to 1 m, from the track's line keys, so every tile and
    /// rebuild agrees) and the facing; never 0.
    /// </summary>
    public static ulong IdOf(ulong trackId, double alongLineM, int facing)
    {
        ulong h = 14695981039346656037UL;
        void Byte(byte b) { h ^= b; h *= 1099511628211UL; }
        for (int b = 0; b < 8; b++) Byte((byte)(trackId >> (8 * b)));
        long m = (long)Math.Round(alongLineM);
        for (int b = 0; b < 8; b++) Byte((byte)(m >> (8 * b)));
        Byte((byte)(facing >= 0 ? 1 : 2));
        return h == 0 ? 1 : h;
    }
}
