namespace UnitSport.Terrain.Format;

/// <summary>Platform record flags (#2063 phase 5).</summary>
[Flags]
public enum PlatformFlags : ushort
{
    None = 0,
    /// <summary>Its outline came from OpenStreetMap (ODbL).</summary>
    Osm = 1 << 0,
    /// <summary>No source drew it: generated beside a station's track.</summary>
    Generated = 1 << 1,
    /// <summary>Tracks on both of its sides.</summary>
    Island = 1 << 2,
    /// <summary>Roofed over (OSM <c>covered=yes</c> or <c>shelter=yes</c>); a generated platform never is.</summary>
    Covered = 1 << 3,
}

/// <summary>Which side of its segment's drawing (looking along it, from its first point) a platform edge stands on.</summary>
public enum PlatformSide : byte { Left = 1, Right = 2 }

/// <summary>
/// One edge of a platform against a track: the tile's <see cref="Segment"/> (-1 when the track is in another tile), its
/// <see cref="TrackId"/> (the <c>RATR</c> track id, the same in every tile), the <see cref="Side"/> of the segment's drawing the
/// platform stands on, <see cref="From"/>/<see cref="To"/> metres along that segment from its first point (past its ends, below 0 or
/// above its length, where the platform runs on into the next tile's piece of the track; with no segment, metres along the track's
/// whole line as the stage planned it), <see cref="Offset"/> from the track centre to the platform edge (m), and the track's number
/// (<see cref="Ref"/>, from <c>RATR</c>).
/// </summary>
public readonly record struct PlatformEdge(int Segment, ulong TrackId, PlatformSide Side, float From, float To, float Offset, string? Ref);

/// <summary>
/// A railway platform (#2063 phase 5, section <c>RPLT</c>, <c>docs/plans/rail-network.md</c>), in the tile holding its outline's
/// middle; tile-local (x east, y up, z south).
/// <list type="bullet">
/// <item><see cref="Outline"/>: the whole platform as a closed ring of x, y, z triples (the last point the first), y the track
/// line's height under each point: OSM's outline, a 4 m wide platform drawn away from the track from an OSM line, or a generated
/// 3.5 m one. A renderer slopes its last 6 m beyond the edges' <c>From</c>/<c>To</c> down to the ground.</item>
/// <item>The top stands at the track line + 0.18 m (the rail top) + <see cref="Height"/>: OSM's <c>height</c>, else 0.55 m on
/// standard gauge, 0.35 m on metre gauge.</item>
/// <item><see cref="Edges"/>: where it meets its tracks (an island two, one per side); each edge's <c>Side</c> is relative to its
/// segment's drawing.</item>
/// <item><see cref="StationId"/> and <see cref="StationName"/>: its station's (a copy of the name: the station is often in another
/// tile, and tiles are built alone). <see cref="Ref"/>: OSM's <c>ref</c> (the platform's track numbers, "1/2").</item>
/// </list>
/// </summary>
public sealed class RoadPlatform
{
    public ulong StationId { get; init; }
    public required string StationName { get; init; }
    public string? Ref { get; init; }
    public float Height { get; init; }
    public PlatformFlags Flags { get; init; }
    public required float[] Outline { get; set; }
    public required PlatformEdge[] Edges { get; set; }

    public const byte SectionVersion = 1;

    /// <summary>Rail top above the track line (m): a platform's top is this plus <see cref="Height"/> over the line.</summary>
    public const float RailTop = 0.18f;

    public bool Has(PlatformFlags f) => (Flags & f) != 0;

    /// <summary>
    /// <c>version u8</c>, <c>count varint</c>, per record: stationId u64, stationName, ref (strings, empty none), height f32, flags u16,
    /// outline points varint then x y z f32 each, edges u8, per edge segment zigzag varint, trackId u64, side u8, from to offset f32,
    /// ref (a string, empty none).
    /// </summary>
    public static void Write(BinaryWriter w, IReadOnlyList<RoadPlatform> platforms)
    {
        w.Write(SectionVersion);
        w.Write7BitEncodedInt(platforms.Count);
        foreach (var p in platforms)
        {
            w.Write(p.StationId);
            w.Write(p.StationName);
            w.Write(p.Ref ?? "");
            w.Write(p.Height);
            w.Write((ushort)p.Flags);
            w.Write7BitEncodedInt(p.Outline.Length / 3);
            for (int i = 0; i + 2 < p.Outline.Length; i += 3)
            {
                w.Write(p.Outline[i]);
                w.Write(p.Outline[i + 1]);
                w.Write(p.Outline[i + 2]);
            }
            w.Write(checked((byte)p.Edges.Length));
            foreach (var e in p.Edges)
            {
                w.Write7BitEncodedInt((e.Segment << 1) ^ (e.Segment >> 31));
                w.Write(e.TrackId);
                w.Write((byte)e.Side);
                w.Write(e.From);
                w.Write(e.To);
                w.Write(e.Offset);
                w.Write(e.Ref ?? "");
            }
        }
    }

    /// <summary>Null for a section of another version (the caller skips it); edges' segments past the tile's count become -1.</summary>
    public static List<RoadPlatform>? Read(BinaryReader r, int segmentCount)
    {
        if (r.ReadByte() != SectionVersion) return null;
        var result = new List<RoadPlatform>();
        for (int n = r.Read7BitEncodedInt(); n > 0; n--)
        {
            ulong station = r.ReadUInt64();
            string name = r.ReadString(), @ref = r.ReadString();
            float height = r.ReadSingle();
            var flags = (PlatformFlags)r.ReadUInt16();
            var outline = new float[r.Read7BitEncodedInt() * 3];
            for (int i = 0; i < outline.Length; i++) outline[i] = r.ReadSingle();
            var edges = new PlatformEdge[r.ReadByte()];
            for (int i = 0; i < edges.Length; i++)
            {
                int z7 = r.Read7BitEncodedInt();
                int seg = (z7 >> 1) ^ -(z7 & 1);
                ulong track = r.ReadUInt64();
                var side = (PlatformSide)r.ReadByte();
                float from = r.ReadSingle(), to = r.ReadSingle(), offset = r.ReadSingle();
                string er = r.ReadString();
                edges[i] = new PlatformEdge(seg >= 0 && seg < segmentCount ? seg : -1, track, side, from, to, offset, er.Length == 0 ? null : er);
            }
            result.Add(new RoadPlatform
            {
                StationId = station, StationName = name, Ref = @ref.Length == 0 ? null : @ref, Height = height, Flags = flags,
                Outline = outline, Edges = edges,
            });
        }
        return result;
    }
}
