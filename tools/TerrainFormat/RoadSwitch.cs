namespace UnitSport.Terrain.Format;

/// <summary>What a rail node is (#2063 phase 4).</summary>
public enum SwitchKind : byte { Turnout = 0, ThreeWay = 1, SingleSlip = 2, DoubleSlip = 3, Diamond = 4, BufferStop = 5 }

/// <summary>A turnout's diverging side, seen from its toe looking along the trunk into it.</summary>
public enum SwitchHand : byte { None = 0, Left = 1, Right = 2 }

/// <summary>A leg's part in its node.</summary>
public enum SwitchLegRole : byte { Trunk = 0, Straight = 1, Diverging = 2, Other = 3 }

/// <summary>
/// One leg of a rail node: its role, the tile's segment that starts or ends at the node (-1 when the leg's segment lies in
/// another tile), whether that segment starts there, and its point 20 m out (tile-local), so it can be drawn without the segment.
/// </summary>
public readonly record struct SwitchLeg(SwitchLegRole Role, int Segment, bool AtStart, float FarX, float FarY, float FarZ);

/// <summary>
/// A switch, crossing or buffer stop (#2063 phase 4, section <c>RNOD</c>, <c>docs/plans/rail-network.md</c>), in the tile holding
/// its node; tile-local like every road record (x east, y up, z south). The node is swissTLM3D's split point, where the legs'
/// segments meet (the rails run on through it uncut). <see cref="DirX"/>/<see cref="DirZ"/>: the unit direction from the trunk
/// into the switch along the straight route (a buffer stop: the track's direction into the stop). The toe stands
/// <see cref="ToeM"/> back from the node along the trunk (OSM's switch node where one is near, else the node); the frog
/// <see cref="FrogM"/> on along the straight leg, where the two track centres are a gauge plus a rail head apart. A diamond or
/// slip has four legs, two straight routes: legs 0-1 and 2-3. <see cref="SwitchId"/> is the same in every tile and rebuild.
/// </summary>
public sealed class RoadSwitch
{
    public SwitchKind Kind { get; init; }
    public SwitchHand Hand { get; init; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public float DirX { get; set; }
    public float DirZ { get; set; }
    public float ToeM { get; init; }
    public float FrogM { get; init; }
    public float RadiusM { get; init; }
    public byte DivergingKmh { get; init; }
    public float Gauge { get; init; } = 1.435f;
    public ulong SwitchId { get; init; }
    public long OsmId { get; init; }
    public string? Ref { get; init; }
    public required SwitchLeg[] Legs { get; set; }

    public const byte SectionVersion = 1;

    /// <summary>
    /// <c>version u8</c>, <c>count varint</c>, per record: kind, hand u8; x y z, dirX dirZ, toe, frog, radius, gauge f32;
    /// divergingKmh u8; switchId u64; osmId i64; ref (a string, empty none); legs u8, per leg role u8, segment zigzag varint,
    /// atStart u8, far x y z f32.
    /// </summary>
    public static void Write(BinaryWriter w, IReadOnlyList<RoadSwitch> switches)
    {
        w.Write(SectionVersion);
        w.Write7BitEncodedInt(switches.Count);
        foreach (var s in switches)
        {
            w.Write((byte)s.Kind);
            w.Write((byte)s.Hand);
            foreach (float f in (ReadOnlySpan<float>)[s.X, s.Y, s.Z, s.DirX, s.DirZ, s.ToeM, s.FrogM, s.RadiusM, s.Gauge]) w.Write(f);
            w.Write(s.DivergingKmh);
            w.Write(s.SwitchId);
            w.Write(s.OsmId);
            w.Write(s.Ref ?? "");
            w.Write(checked((byte)s.Legs.Length));
            foreach (var l in s.Legs)
            {
                w.Write((byte)l.Role);
                w.Write7BitEncodedInt((l.Segment << 1) ^ (l.Segment >> 31));
                w.Write(l.AtStart);
                w.Write(l.FarX);
                w.Write(l.FarY);
                w.Write(l.FarZ);
            }
        }
    }

    /// <summary>Null for a section of another version (the caller skips it); legs' segments past the tile's count become -1.</summary>
    public static List<RoadSwitch>? Read(BinaryReader r, int segmentCount)
    {
        if (r.ReadByte() != SectionVersion) return null;
        var result = new List<RoadSwitch>();
        for (int n = r.Read7BitEncodedInt(); n > 0; n--)
        {
            var kind = (SwitchKind)r.ReadByte();
            var hand = (SwitchHand)r.ReadByte();
            float x = r.ReadSingle(), y = r.ReadSingle(), z = r.ReadSingle(), dx = r.ReadSingle(), dz = r.ReadSingle();
            float toe = r.ReadSingle(), frog = r.ReadSingle(), radius = r.ReadSingle(), gauge = r.ReadSingle();
            byte kmh = r.ReadByte();
            ulong id = r.ReadUInt64();
            long osm = r.ReadInt64();
            string @ref = r.ReadString();
            var legs = new SwitchLeg[r.ReadByte()];
            for (int i = 0; i < legs.Length; i++)
            {
                var role = (SwitchLegRole)r.ReadByte();
                int z7 = r.Read7BitEncodedInt();
                int seg = (z7 >> 1) ^ -(z7 & 1);
                bool atStart = r.ReadBoolean();
                legs[i] = new SwitchLeg(role, seg >= 0 && seg < segmentCount ? seg : -1, atStart, r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            }
            result.Add(new RoadSwitch
            {
                Kind = kind, Hand = hand, X = x, Y = y, Z = z, DirX = dx, DirZ = dz, ToeM = toe, FrogM = frog, RadiusM = radius,
                Gauge = gauge, DivergingKmh = kmh, SwitchId = id, OsmId = osm, Ref = @ref.Length == 0 ? null : @ref, Legs = legs,
            });
        }
        return result;
    }

    /// <summary>
    /// The SBB diverging speed for a turnout radius (km/h): R 190 m 30, 300 m 40, 500 m 60, 760 m 80, 1200 m 100, 2500 m 140;
    /// a fitted radius counts as the standard one from 90% of it.
    /// </summary>
    public static byte DivergingSpeed(float radius) => radius switch
    {
        >= 2250 => 140,
        >= 1080 => 100,
        >= 684 => 80,
        >= 450 => 60,
        >= 270 => 40,
        _ => 30,
    };
}
