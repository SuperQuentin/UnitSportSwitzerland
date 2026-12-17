using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using Godot;

namespace UnitSport.PaintArena;

// Plain C#, no Godot nodes: linked into the unit tests (docs/plans/paint-arena-phase2.md section 2).

/// <summary>What a splat is: its radius comes from the kind (<see cref="PaintWire.RadiusCm"/>), so the wire carries no size.</summary>
public enum PaintKind : byte { Drip, Impact, Burst, Charge0, Charge1, Charge2, Charge3, ChargeDrip }

/// <summary>
/// A splat as the wire carries it: centre in whole arena-local centimetres, kind and team (no seed: <see cref="ToSplat"/> hashes it from
/// these fields, so a splat predicted on a client and the one the server confirms are the same cells).
/// </summary>
public readonly record struct PackedSplat(int X, int Y, int Z, PaintKind Kind, PaintTeam Team)
{
    public Splat ToSplat() => new(X, Y, Z, PaintWire.RadiusCm(Kind), Team, PaintWire.SeedOf(this));

    /// <summary>Quantised to the wire's centimetres and clamped to its range.</summary>
    public static PackedSplat At(Vector3 local, PaintKind kind, PaintTeam team)
    {
        var p = PaintPoint.At(local);
        return new(p.X, p.Y, p.Z, kind, team);
    }
}

/// <summary>An arena-local point in whole centimetres: x 13 bits, y 10, z 12 (-40.96 to 40.95 m east, -2.56 to 7.67 m up, -20.48 to 20.47 m south).</summary>
public readonly record struct PaintPoint(int X, int Y, int Z)
{
    public const int MinX = -4096, MaxX = 4095, MinY = -256, MaxY = 767, MinZ = -2048, MaxZ = 2047;

    public static PaintPoint At(Vector3 local) => new(
        Math.Clamp((int)MathF.Round(local.X * 100f), MinX, MaxX),
        Math.Clamp((int)MathF.Round(local.Y * 100f), MinY, MaxY),
        Math.Clamp((int)MathF.Round(local.Z * 100f), MinZ, MaxZ));

    public Vector3 ToVector() => new(X * 0.01f, Y * 0.01f, Z * 0.01f);

    internal ulong Bits() => (ulong)(uint)(X - MinX) | (ulong)(uint)(Y - MinY) << 13 | (ulong)(uint)(Z - MinZ) << 23;

    internal static PaintPoint FromBits(ulong v) => new((int)(v & 0x1FFF) + MinX, (int)((v >> 13) & 0x3FF) + MinY, (int)((v >> 23) & 0xFFF) + MinZ);
}

/// <summary>A shot leaves a muzzle (client to server): <c>Dir</c> is the direction after spread, <c>Charge</c> 0 for the marker, else 1..255 of the full charge.</summary>
/// <summary><c>Edge</c> is the shooter's dive-edge counter at the shot (<see cref="PaintPose.Edge"/>): it orders the shot with the replicated pose, see <see cref="PaintRules.ShotEdge"/>.</summary>
public readonly record struct FireMsg(ushort Seq, PaintPoint Muzzle, short DirX, short DirY, byte Charge, byte Edge = 0)
{
    public static FireMsg Make(ushort seq, Vector3 muzzle, Vector3 dir, float charge, byte edge = 0)
    {
        PaintWire.EncodeDir(dir, out short a, out short b);
        return new(seq, PaintPoint.At(muzzle), a, b, PaintWire.ChargeByte(charge), edge);
    }

    public Vector3 Dir => PaintWire.DecodeDir(DirX, DirY);
    public float ChargeValue => Charge / 255f;
}

/// <summary>Another player's shot, for drawing only (server to the other entrants).</summary>
public readonly record struct ShotMsg(byte Shooter, PaintPoint Muzzle, short DirX, short DirY, byte Charge);

/// <summary>A hit the shooter's client saw: shot <c>Seq</c>, the victim, where it touched, and the arc's age in 1/60 s steps.</summary>
public readonly record struct ClaimMsg(ushort Seq, byte Victim, PaintPoint Point, byte Age);

/// <summary>What the server tells a player about itself: the last shot it accepted, health and tank (0..100), protection in tenths of a second, alive.</summary>
public readonly record struct VitalsMsg(ushort LastSeq, byte Health, byte Tank, byte Protected, bool Alive);

public readonly record struct ResyncMsg(byte Match, uint LastSplat);
public readonly record struct CheckMsg(uint Splat, uint Checksum);
public readonly record struct DownMsg(byte Victim, byte Attacker, uint TimeMs);
public readonly record struct UpMsg(byte Victim, byte Spawn, uint TimeMs);
public readonly record struct HitTold(byte Victim, byte Damage, ushort Seq);

public readonly record struct PaintPlayerStat(byte Slot, PaintTeam Team, int Painted, ushort Hits, ushort Downs);

/// <summary>The end of a match: scoring cells per team, and each player's tally.</summary>
public sealed record PaintFinal(int CellsA, int CellsB, PaintPlayerStat[] Players);

/// <summary>
/// The body's replicated state as one int, on change (team 2 bits, dive, in paint, climbing, wall direction 2 bits, trigger held, charging,
/// alive, match slot 3 bits), and above them the view's pitch in 6 bits (<see cref="PaintRemote.EncodeAim"/>: the others' copy of the figure aims its arms
/// with it; a steady aim changes nothing). <see cref="TryUnpack"/> refuses a value that sets any other bit or names no team.
/// </summary>
public readonly record struct PaintPose(PaintTeam Team, bool Dive, bool InPaint, bool Climbing, int WallDir, bool Trigger, bool Charging, bool Alive, int Slot, int Edge = 0)
{
    public const int AimShift = 13, AimBits = 6, EdgeShift = AimShift + AimBits, EdgeBits = 4;

    /// <summary>The dive-edge counter carried above the aim: one more each time the body goes under or comes up (mod 16), 0 on entering a match.</summary>
    public static int EdgeOf(int bits) => (bits >> EdgeShift) & ((1 << EdgeBits) - 1);

    /// <summary>The pose's own 13 bits with the view's pitch step <paramref name="aim"/> (0..63) above them.</summary>
    public static int WithAim(int bits, int aim) => (bits & ~(((1 << AimBits) - 1) << AimShift)) | (Math.Clamp(aim, 0, (1 << AimBits) - 1) << AimShift);

    /// <summary>The pitch step carried above the pose (see <see cref="PaintRemote.DecodeAim"/>).</summary>
    public static int AimOf(int bits) => (bits >> AimShift) & ((1 << AimBits) - 1);

    public int Pack() => (int)Team | (Dive ? 1 << 2 : 0) | (InPaint ? 1 << 3 : 0) | (Climbing ? 1 << 4 : 0) | (WallDir & 3) << 5
        | (Trigger ? 1 << 7 : 0) | (Charging ? 1 << 8 : 0) | (Alive ? 1 << 9 : 0) | (Slot & 7) << 10 | (Edge & ((1 << EdgeBits) - 1)) << EdgeShift;

    public static bool TryUnpack(int bits, out PaintPose pose)
    {
        pose = default;
        if ((uint)bits >= 1u << EdgeShift + EdgeBits || (bits & 3) == 3) return false;
        pose = new((PaintTeam)(bits & 3), (bits & 1 << 2) != 0, (bits & 1 << 3) != 0, (bits & 1 << 4) != 0, (bits >> 5) & 3,
            (bits & 1 << 7) != 0, (bits & 1 << 8) != 0, (bits & 1 << 9) != 0, (bits >> 10) & 7, EdgeOf(bits));
        return true;
    }
}

/// <summary>
/// All packing of the networked paint arena. Every Pack writes little-endian into a caller's span and returns the length (0 when it does
/// not fit); every TryUnpack returns false, never throws and allocates nothing from a length it reads, for input that is too short, too
/// long, names a slot or team that cannot exist, or sets a bit the format keeps zero.
/// </summary>
public static class PaintWire
{
    public const int MaxPlayers = 8;
    public const int SplatSize = 5, FireSize = 13, ShotSize = 11, ClaimSize = 9, VitalsSize = 6, ResyncSize = 5, CheckSize = 8, DownSize = 6, UpSize = 6, HitSize = 4;
    public const int SplatHeader = 5, FinalHeader = 9, FinalPlayerSize = 10;
    /// <summary>The most splats one batch holds (about 20 KB): a longer one is refused, not allocated.</summary>
    public const int MaxBatch = 4096;
    private const int SnapshotHeader = 4;
    /// <summary>What a compressed snapshot may exceed the raw grid by (deflate of random data grows a little).</summary>
    private const int SnapshotSlack = 1024;

    // ---- splats -------------------------------------------------------------------------------------------------

    /// <summary>The radius of a kind, cm: a drip 0.35 m, an impact 0.8 m, a burst 2.5 m, the four charged splashes 1.3 to 2.3 m, a charged drip 0.57 m.</summary>
    public static int RadiusCm(PaintKind kind) => kind switch
    {
        PaintKind.Drip => (int)MathF.Round(PaintTuning.DripRadius * 100f),
        PaintKind.Impact => (int)MathF.Round(PaintTuning.ImpactRadius * 100f),
        PaintKind.Burst => (int)MathF.Round(PaintTuning.SplatBurstRadius * 100f),
        PaintKind.ChargeDrip => (int)MathF.Round((PaintTuning.ChargeDripMin + PaintTuning.ChargeDripMax) * 50f),
        _ => (int)MathF.Round(PaintCharge.SplashRadius(PaintTuning.ChargeMin + (1f - PaintTuning.ChargeMin) * ((int)kind - (int)PaintKind.Charge0) / 3f) * 100f),
    };

    /// <summary>The kind of a charged splash for a charge (0..1): the nearest of the four sizes.</summary>
    public static PaintKind ChargeKind(float charge) => (PaintKind)((int)PaintKind.Charge0 + (int)MathF.Round(PaintCharge.Power(charge) * 3f));

    private static ulong PointBits(int x, int y, int z) => (ulong)(uint)(x - PaintPoint.MinX) | (ulong)(uint)(y - PaintPoint.MinY) << 13 | (ulong)(uint)(z - PaintPoint.MinZ) << 23;

    /// <summary>The seed of a splat's outline: the murmur3 finaliser of its 40 bits, so it costs nothing on the wire.</summary>
    public static ushort SeedOf(in PackedSplat s)
    {
        ulong v = PointBits(s.X, s.Y, s.Z) | (ulong)s.Kind << 35 | (s.Team == PaintTeam.B ? 1UL << 38 : 0);
        v ^= v >> 33; v *= 0xFF51AFD7ED558CCDUL;
        v ^= v >> 33; v *= 0xC4CEB9FE1A85EC53UL;
        v ^= v >> 33;
        return (ushort)v;
    }

    public static int Pack(in PackedSplat s, Span<byte> dst)
    {
        if (dst.Length < SplatSize || s.Team == PaintTeam.None) return 0;
        Write40(dst, PointBits(Math.Clamp(s.X, PaintPoint.MinX, PaintPoint.MaxX), Math.Clamp(s.Y, PaintPoint.MinY, PaintPoint.MaxY), Math.Clamp(s.Z, PaintPoint.MinZ, PaintPoint.MaxZ)) | (ulong)((int)s.Kind & 7) << 35 | (s.Team == PaintTeam.B ? 1UL << 38 : 0));
        return SplatSize;
    }

    public static bool TryUnpack(ReadOnlySpan<byte> src, out PackedSplat s)
    {
        s = default;
        if (src.Length != SplatSize) return false;
        ulong v = Read40(src);
        if ((v >> 39) != 0) return false;
        var p = PaintPoint.FromBits(v);
        s = new(p.X, p.Y, p.Z, (PaintKind)((v >> 35) & 7), (v & 1UL << 38) != 0 ? PaintTeam.B : PaintTeam.A);
        return true;
    }

    /// <summary>A batch: match id, the number of its first splat, then the splats. 0 when it does not fit or holds more than <see cref="MaxBatch"/>.</summary>
    public static int PackSplats(byte match, uint first, ReadOnlySpan<PackedSplat> splats, Span<byte> dst)
    {
        int need = SplatHeader + splats.Length * SplatSize;
        if (splats.Length > MaxBatch || dst.Length < need) return 0;
        dst[0] = match;
        BinaryPrimitives.WriteUInt32LittleEndian(dst[1..], first);
        for (int i = 0; i < splats.Length; i++) if (Pack(splats[i], dst[(SplatHeader + i * SplatSize)..]) == 0) return 0;
        return need;
    }

    /// <summary>Checks a whole batch (its length a whole number of splats, none malformed); read them one by one with <see cref="SplatAt"/>.</summary>
    public static bool TrySplats(ReadOnlySpan<byte> data, out byte match, out uint first, out int count)
    {
        match = 0; first = 0; count = 0;
        if (data.Length < SplatHeader || (data.Length - SplatHeader) % SplatSize != 0) return false;
        int n = (data.Length - SplatHeader) / SplatSize;
        if (n > MaxBatch) return false;
        for (int i = 0; i < n; i++)
            if (!TryUnpack(data.Slice(SplatHeader + i * SplatSize, SplatSize), out PackedSplat _)) return false;
        match = data[0];
        first = BinaryPrimitives.ReadUInt32LittleEndian(data[1..]);
        count = n;
        return true;
    }

    /// <summary>The <paramref name="i"/>th splat of a batch <see cref="TrySplats"/> accepted.</summary>
    public static PackedSplat SplatAt(ReadOnlySpan<byte> data, int i)
    {
        TryUnpack(data.Slice(SplatHeader + i * SplatSize, SplatSize), out PackedSplat s);
        return s;
    }

    // ---- directions: an octahedral map into two int16, pure arithmetic, so every machine decodes the same ---------

    public static void EncodeDir(Vector3 d, out short a, out short b)
    {
        float sum = MathF.Abs(d.X) + MathF.Abs(d.Y) + MathF.Abs(d.Z);
        if (sum < 1e-6f) { a = 0; b = 0; return; }
        float x = d.X / sum, y = d.Y / sum;
        if (d.Z < 0f) (x, y) = ((1f - MathF.Abs(y)) * Sign(x), (1f - MathF.Abs(x)) * Sign(y));
        a = (short)Math.Clamp((int)MathF.Round(x * 32767f), -32767, 32767);
        b = (short)Math.Clamp((int)MathF.Round(y * 32767f), -32767, 32767);
    }

    public static Vector3 DecodeDir(short a, short b)
    {
        float x = a / 32767f, y = b / 32767f, z = 1f - MathF.Abs(x) - MathF.Abs(y);
        if (z < 0f) (x, y) = ((1f - MathF.Abs(y)) * Sign(x), (1f - MathF.Abs(x)) * Sign(y));
        var v = new Vector3(x, y, z);
        return v.LengthSquared() < 1e-9f ? Vector3.Forward : v.Normalized();
    }

    private static float Sign(float v) => v >= 0f ? 1f : -1f;

    public static byte ChargeByte(float charge) => (byte)Math.Clamp((int)MathF.Round(charge * 255f), 0, 255);

    // ---- the fixed-size messages ---------------------------------------------------------------------------------

    public static int Pack(in FireMsg m, Span<byte> dst)
    {
        if (dst.Length < FireSize) return 0;
        BinaryPrimitives.WriteUInt16LittleEndian(dst, m.Seq);
        Write40(dst[2..], m.Muzzle.Bits());
        BinaryPrimitives.WriteInt16LittleEndian(dst[7..], m.DirX);
        BinaryPrimitives.WriteInt16LittleEndian(dst[9..], m.DirY);
        dst[11] = m.Charge;
        dst[12] = m.Edge;
        return FireSize;
    }

    public static bool TryUnpack(ReadOnlySpan<byte> src, out FireMsg m)
    {
        m = default;
        if (src.Length != FireSize || src[12] >= 1 << PaintPose.EdgeBits || !TryPoint(src[2..], out var p)) return false;
        m = new(BinaryPrimitives.ReadUInt16LittleEndian(src), p, BinaryPrimitives.ReadInt16LittleEndian(src[7..]), BinaryPrimitives.ReadInt16LittleEndian(src[9..]), src[11], src[12]);
        return true;
    }

    public static int Pack(in ShotMsg m, Span<byte> dst)
    {
        if (dst.Length < ShotSize || m.Shooter >= MaxPlayers) return 0;
        dst[0] = m.Shooter;
        Write40(dst[1..], m.Muzzle.Bits());
        BinaryPrimitives.WriteInt16LittleEndian(dst[6..], m.DirX);
        BinaryPrimitives.WriteInt16LittleEndian(dst[8..], m.DirY);
        dst[10] = m.Charge;
        return ShotSize;
    }

    public static bool TryUnpack(ReadOnlySpan<byte> src, out ShotMsg m)
    {
        m = default;
        if (src.Length != ShotSize || src[0] >= MaxPlayers || !TryPoint(src[1..], out var p)) return false;
        m = new(src[0], p, BinaryPrimitives.ReadInt16LittleEndian(src[6..]), BinaryPrimitives.ReadInt16LittleEndian(src[8..]), src[10]);
        return true;
    }

    public static int Pack(in ClaimMsg m, Span<byte> dst)
    {
        if (dst.Length < ClaimSize || m.Victim >= MaxPlayers) return 0;
        BinaryPrimitives.WriteUInt16LittleEndian(dst, m.Seq);
        dst[2] = m.Victim;
        Write40(dst[3..], m.Point.Bits());
        dst[8] = m.Age;
        return ClaimSize;
    }

    public static bool TryUnpack(ReadOnlySpan<byte> src, out ClaimMsg m)
    {
        m = default;
        if (src.Length != ClaimSize || src[2] >= MaxPlayers || !TryPoint(src[3..], out var p)) return false;
        m = new(BinaryPrimitives.ReadUInt16LittleEndian(src), src[2], p, src[8]);
        return true;
    }

    public static int Pack(in VitalsMsg m, Span<byte> dst)
    {
        if (dst.Length < VitalsSize || m.Health > 100 || m.Tank > 100) return 0;
        BinaryPrimitives.WriteUInt16LittleEndian(dst, m.LastSeq);
        dst[2] = m.Health; dst[3] = m.Tank; dst[4] = m.Protected; dst[5] = (byte)(m.Alive ? 1 : 0);
        return VitalsSize;
    }

    public static bool TryUnpack(ReadOnlySpan<byte> src, out VitalsMsg m)
    {
        m = default;
        if (src.Length != VitalsSize || src[2] > 100 || src[3] > 100 || src[5] > 1) return false;
        m = new(BinaryPrimitives.ReadUInt16LittleEndian(src), src[2], src[3], src[4], src[5] == 1);
        return true;
    }

    public static int Pack(in ResyncMsg m, Span<byte> dst)
    {
        if (dst.Length < ResyncSize) return 0;
        dst[0] = m.Match;
        BinaryPrimitives.WriteUInt32LittleEndian(dst[1..], m.LastSplat);
        return ResyncSize;
    }

    public static bool TryUnpack(ReadOnlySpan<byte> src, out ResyncMsg m)
    {
        m = default;
        if (src.Length != ResyncSize) return false;
        m = new(src[0], BinaryPrimitives.ReadUInt32LittleEndian(src[1..]));
        return true;
    }

    public static int Pack(in CheckMsg m, Span<byte> dst)
    {
        if (dst.Length < CheckSize) return 0;
        BinaryPrimitives.WriteUInt32LittleEndian(dst, m.Splat);
        BinaryPrimitives.WriteUInt32LittleEndian(dst[4..], m.Checksum);
        return CheckSize;
    }

    public static bool TryUnpack(ReadOnlySpan<byte> src, out CheckMsg m)
    {
        m = default;
        if (src.Length != CheckSize) return false;
        m = new(BinaryPrimitives.ReadUInt32LittleEndian(src), BinaryPrimitives.ReadUInt32LittleEndian(src[4..]));
        return true;
    }

    public static int Pack(in DownMsg m, Span<byte> dst)
    {
        if (dst.Length < DownSize || m.Victim >= MaxPlayers || m.Attacker >= MaxPlayers) return 0;
        dst[0] = m.Victim; dst[1] = m.Attacker;
        BinaryPrimitives.WriteUInt32LittleEndian(dst[2..], m.TimeMs);
        return DownSize;
    }

    public static bool TryUnpack(ReadOnlySpan<byte> src, out DownMsg m)
    {
        m = default;
        if (src.Length != DownSize || src[0] >= MaxPlayers || src[1] >= MaxPlayers) return false;
        m = new(src[0], src[1], BinaryPrimitives.ReadUInt32LittleEndian(src[2..]));
        return true;
    }

    public static int Pack(in UpMsg m, Span<byte> dst)
    {
        if (dst.Length < UpSize || m.Victim >= MaxPlayers) return 0;
        dst[0] = m.Victim; dst[1] = m.Spawn;
        BinaryPrimitives.WriteUInt32LittleEndian(dst[2..], m.TimeMs);
        return UpSize;
    }

    public static bool TryUnpack(ReadOnlySpan<byte> src, out UpMsg m)
    {
        m = default;
        if (src.Length != UpSize || src[0] >= MaxPlayers) return false;
        m = new(src[0], src[1], BinaryPrimitives.ReadUInt32LittleEndian(src[2..]));
        return true;
    }

    public static int Pack(in HitTold m, Span<byte> dst)
    {
        if (dst.Length < HitSize || m.Victim >= MaxPlayers) return 0;
        dst[0] = m.Victim; dst[1] = m.Damage;
        BinaryPrimitives.WriteUInt16LittleEndian(dst[2..], m.Seq);
        return HitSize;
    }

    public static bool TryUnpack(ReadOnlySpan<byte> src, out HitTold m)
    {
        m = default;
        if (src.Length != HitSize || src[0] >= MaxPlayers) return false;
        m = new(src[0], src[1], BinaryPrimitives.ReadUInt16LittleEndian(src[2..]));
        return true;
    }

    // ---- the end of the match ------------------------------------------------------------------------------------

    public static byte[] PackFinal(PaintFinal f)
    {
        int n = Math.Min(f.Players.Length, MaxPlayers);
        var b = new byte[FinalHeader + n * FinalPlayerSize];
        BinaryPrimitives.WriteInt32LittleEndian(b, f.CellsA);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), f.CellsB);
        b[8] = (byte)n;
        for (int i = 0; i < n; i++)
        {
            var s = f.Players[i];
            var d = b.AsSpan(FinalHeader + i * FinalPlayerSize);
            d[0] = (byte)(s.Slot & 7); d[1] = (byte)s.Team;
            BinaryPrimitives.WriteInt32LittleEndian(d[2..], s.Painted);
            BinaryPrimitives.WriteUInt16LittleEndian(d[6..], s.Hits);
            BinaryPrimitives.WriteUInt16LittleEndian(d[8..], s.Downs);
        }
        return b;
    }

    public static bool TryUnpackFinal(ReadOnlySpan<byte> src, out PaintFinal? f)
    {
        f = null;
        if (src.Length < FinalHeader) return false;
        int n = src[8];
        if (n > MaxPlayers || src.Length != FinalHeader + n * FinalPlayerSize) return false;
        int a = BinaryPrimitives.ReadInt32LittleEndian(src), b = BinaryPrimitives.ReadInt32LittleEndian(src[4..]);
        if (a < 0 || b < 0) return false;
        var players = new PaintPlayerStat[n];
        for (int i = 0; i < n; i++)
        {
            var d = src[(FinalHeader + i * FinalPlayerSize)..];
            if (d[0] >= MaxPlayers || d[1] is 0 or > 2) return false;
            int painted = BinaryPrimitives.ReadInt32LittleEndian(d[2..]);
            if (painted < 0) return false;
            players[i] = new(d[0], (PaintTeam)d[1], painted, BinaryPrimitives.ReadUInt16LittleEndian(d[6..]), BinaryPrimitives.ReadUInt16LittleEndian(d[8..]));
        }
        f = new(a, b, players);
        return true;
    }

    // ---- the grid ------------------------------------------------------------------------------------------------

    /// <summary>The grid at 2 bits a cell, deflated, after the number of the last splat it holds (what <see cref="TryLoadSnapshot"/> restores).</summary>
    public static byte[] PackSnapshot(uint number, PaintGrid grid)
    {
        var cells = grid.Cells;
        var raw = new byte[(cells.Length + 3) / 4];
        for (int i = 0; i < cells.Length; i++) raw[i >> 2] |= (byte)(cells[i] << ((i & 3) * 2));
        using var ms = new MemoryStream();
        var head = new byte[SnapshotHeader];
        BinaryPrimitives.WriteUInt32LittleEndian(head, number);
        ms.Write(head);
        using (var z = new DeflateStream(ms, CompressionLevel.Fastest, leaveOpen: true)) z.Write(raw);
        return ms.ToArray();
    }

    /// <summary>
    /// Loads a snapshot into <paramref name="grid"/>. False, and the grid untouched, for data that is too large for this grid, does not inflate to
    /// exactly its size, or holds a cell value that is no team. The inflated size is the grid's, never read from the data.
    /// </summary>
    public static bool TryLoadSnapshot(PaintGrid grid, ReadOnlySpan<byte> data, out uint number)
    {
        number = 0;
        int rawLen = (grid.Cells.Length + 3) / 4;
        if (data.Length <= SnapshotHeader || data.Length > SnapshotHeader + rawLen + SnapshotSlack) return false;
        var raw = new byte[rawLen];
        try
        {
            using var z = new DeflateStream(new MemoryStream(data[SnapshotHeader..].ToArray()), CompressionMode.Decompress);
            z.ReadExactly(raw);
            if (z.ReadByte() != -1) return false;
        }
        catch (Exception e) when (e is EndOfStreamException or InvalidDataException) { return false; }
        var cells = new byte[grid.Cells.Length];
        for (int i = 0; i < cells.Length; i++) cells[i] = (byte)((raw[i >> 2] >> ((i & 3) * 2)) & 3);
        if (!grid.Load(cells)) return false;
        number = BinaryPrimitives.ReadUInt32LittleEndian(data);
        return true;
    }

    // ---- helpers -------------------------------------------------------------------------------------------------

    /// <summary>Reads a 5-byte point: the 5 spare bits must be zero.</summary>
    private static bool TryPoint(ReadOnlySpan<byte> src, out PaintPoint p)
    {
        ulong v = Read40(src);
        p = PaintPoint.FromBits(v);
        return (v >> 35) == 0;
    }

    private static void Write40(Span<byte> dst, ulong v)
    {
        for (int i = 0; i < 5; i++) dst[i] = (byte)(v >> (8 * i));
    }

    private static ulong Read40(ReadOnlySpan<byte> src)
    {
        ulong v = 0;
        for (int i = 0; i < 5; i++) v |= (ulong)src[i] << (8 * i);
        return v;
    }
}
