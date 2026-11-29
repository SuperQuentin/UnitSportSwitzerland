using System;
using System.Buffers.Binary;
using Godot;

namespace UnitSport.Net;

/// <summary>
/// The server traffic's packets (#2062 P3, <c>docs/plans/server-traffic.md</c>): pure, tier-0 tested (<c>TrafficWireTests</c>).
/// One packet is one block: a header, then records of one kind.
/// <list type="bullet">
/// <item><b>States</b> (unreliable, many a second): where each vehicle is. Positions follow
/// <c>net/positions-on-the-wire</c>'s rule for a list of points: an ECEF anchor (three doubles and its body) in the header,
/// each vehicle's offset in floats in the east-up-south axes at the anchor (<c>OriginFrame.AnchorAt</c>: the same axes on
/// every peer), its heading in <c>Rotation.Y</c>'s sense in those axes (0 = north), its slope, its speed along the heading.
/// <see cref="StateBytes"/> a vehicle.</item>
/// <item><b>Spawns</b> (reliable): what a vehicle is, once, before its first state: kind, look, seed (the model's own
/// draws), the group it belongs to (a train's or tram's sections) and its place in it, its length.</item>
/// <item><b>Despawns</b> (reliable): ids the peer drops.</item>
/// </list>
/// Ids are the server's (a counter, never a position or a tile key). A state whose id the peer has no spawn for is skipped.
/// </summary>
public static class TrafficWire
{
    public const byte Version = 1;

    public enum Block : byte { States = 1, Spawns = 2, Despawns = 3 }

    /// <summary>What a vehicle is drawn as. New kinds go at the end (the byte is on the wire).</summary>
    public enum Kind : byte { Car = 0, Van = 1, Train = 2, Tram = 3, Walker = 4, Rider = 5, Bus = 6 }

    [Flags]
    public enum Flags : byte
    {
        None = 0,
        /// <summary>Waiting on purpose (a red, a gap, a stop): a race pilot does not take its path as where it goes.</summary>
        Holding = 1,
        /// <summary>Making way for a racer (pulled over, slowing): a racer may pass it anywhere it fits.</summary>
        Yielding = 2,
        /// <summary>Its brake lamps are lit.</summary>
        Braking = 4,
        /// <summary>Moved, not driven, since the last state (a re-placement): the peer snaps instead of easing.</summary>
        Jumped = 8,
    }

    /// <summary>A vehicle's state, in the anchor's frame.</summary>
    /// <param name="Offset">Metres from the anchor, east-up-south at the anchor.</param>
    /// <param name="Yaw">Radians, <c>Rotation.Y</c>'s sense in the anchor's axes (0 = north, +pi/2 = west).</param>
    /// <param name="Pitch">Radians, nose up positive (the road's slope).</param>
    /// <param name="Speed">m/s along the heading (negative backing up).</param>
    public readonly record struct State(uint Id, Vector3 Offset, float Yaw, float Pitch, float Speed, Flags Flags);

    /// <summary>What a vehicle is (sent once, before its first state).</summary>
    /// <param name="Look">The model's index in its kind's catalogue (a paint, a livery, clothes).</param>
    /// <param name="Seed">The model's own draws (a walker's hair, a rider's bike).</param>
    /// <param name="Group">The train or tram it is a section of (0: none), and its place in it (<paramref name="Section"/>, 0 at the head).</param>
    /// <param name="Length">Metres, to the centimetre.</param>
    public readonly record struct Spawn(uint Id, Kind Kind, ushort Look, uint Seed, uint Group, byte Section, float Length);

    /// <summary>A block's header: when its states were taken (server clock), and the anchor of its offsets.</summary>
    public readonly record struct Header(Block Block, double Time, double X, double Y, double Z, byte Body, int Count);

    // version u8, block u8, body u8, count u16, time f64, anchor 3 x f64
    public const int HeaderBytes = 1 + 1 + 1 + 2 + 8 + 24;
    // id u32, flags u8, pitch i8, offset 3 x f32, yaw u16, speed i16 (cm/s)
    public const int StateBytes = 4 + 1 + 1 + 12 + 2 + 2;
    // id u32, kind u8, look u16, seed u32, group u32, section u8, length u16 (cm)
    public const int SpawnBytes = 4 + 1 + 2 + 4 + 4 + 1 + 2;
    public const int DespawnBytes = 4;

    /// <summary>The most records one block carries: a packet stays under a 1,200-byte MTU unfragmented.</summary>
    public const int MaxPacket = 1200;
    public static readonly int MaxStates = (MaxPacket - HeaderBytes) / StateBytes;
    public static readonly int MaxSpawns = (MaxPacket - HeaderBytes) / SpawnBytes;
    public static readonly int MaxDespawns = (MaxPacket - HeaderBytes) / DespawnBytes;

    /// <summary>The fastest a state can carry (m/s): ±327 m/s at 1 cm/s, past any train.</summary>
    public const float MaxSpeed = 327.67f;

    public static int Size(Block block, int count) => HeaderBytes + count * block switch
    {
        Block.States => StateBytes, Block.Spawns => SpawnBytes, _ => DespawnBytes,
    };

    private static void WriteHeader(Span<byte> to, Block block, double time, double x, double y, double z, byte body, int count)
    {
        if (count > ushort.MaxValue) throw new ArgumentOutOfRangeException(nameof(count));
        to[0] = Version;
        to[1] = (byte)block;
        to[2] = body;
        BinaryPrimitives.WriteUInt16LittleEndian(to[3..], (ushort)count);
        BinaryPrimitives.WriteDoubleLittleEndian(to[5..], time);
        BinaryPrimitives.WriteDoubleLittleEndian(to[13..], x);
        BinaryPrimitives.WriteDoubleLittleEndian(to[21..], y);
        BinaryPrimitives.WriteDoubleLittleEndian(to[29..], z);
    }

    /// <summary>The header of a packet, or null if it is not one of ours (wrong version, unknown block, short).</summary>
    public static Header? ReadHeader(ReadOnlySpan<byte> from)
    {
        if (from.Length < HeaderBytes || from[0] != Version || from[1] is < 1 or > 3) return null;
        var block = (Block)from[1];
        int count = BinaryPrimitives.ReadUInt16LittleEndian(from[3..]);
        if (from.Length < Size(block, count)) return null;
        return new Header(block, BinaryPrimitives.ReadDoubleLittleEndian(from[5..]), BinaryPrimitives.ReadDoubleLittleEndian(from[13..]),
            BinaryPrimitives.ReadDoubleLittleEndian(from[21..]), BinaryPrimitives.ReadDoubleLittleEndian(from[29..]), from[2], count);
    }

    // ---- states ----

    /// <summary>Writes a states block into <paramref name="to"/> (at least <see cref="Size"/> bytes); returns its length.</summary>
    public static int WriteStates(Span<byte> to, double time, double x, double y, double z, byte body, ReadOnlySpan<State> states)
    {
        WriteHeader(to, Block.States, time, x, y, z, body, states.Length);
        int at = HeaderBytes;
        foreach (var s in states)
        {
            var r = to[at..];
            BinaryPrimitives.WriteUInt32LittleEndian(r, s.Id);
            r[4] = (byte)s.Flags;
            r[5] = (byte)(sbyte)Mathf.Clamp(Mathf.RoundToInt(s.Pitch / (Mathf.Pi / 2f) * 127f), -127, 127);
            BinaryPrimitives.WriteSingleLittleEndian(r[6..], s.Offset.X);
            BinaryPrimitives.WriteSingleLittleEndian(r[10..], s.Offset.Y);
            BinaryPrimitives.WriteSingleLittleEndian(r[14..], s.Offset.Z);
            BinaryPrimitives.WriteUInt16LittleEndian(r[18..], YawToWire(s.Yaw));
            BinaryPrimitives.WriteInt16LittleEndian(r[20..], (short)Mathf.Clamp(Mathf.RoundToInt(s.Speed * 100f), -32767, 32767));
            at += StateBytes;
        }
        return at;
    }

    /// <summary>The <paramref name="i"/>-th state of a states block (its header read first).</summary>
    public static State ReadState(ReadOnlySpan<byte> from, int i)
    {
        var r = from[(HeaderBytes + i * StateBytes)..];
        return new State(BinaryPrimitives.ReadUInt32LittleEndian(r),
            new Vector3(BinaryPrimitives.ReadSingleLittleEndian(r[6..]), BinaryPrimitives.ReadSingleLittleEndian(r[10..]), BinaryPrimitives.ReadSingleLittleEndian(r[14..])),
            YawFromWire(BinaryPrimitives.ReadUInt16LittleEndian(r[18..])),
            (sbyte)r[5] / 127f * (Mathf.Pi / 2f),
            BinaryPrimitives.ReadInt16LittleEndian(r[20..]) / 100f,
            (Flags)r[4]);
    }

    /// <summary>A heading in 65,536 steps of the turn (0.0055°).</summary>
    public static ushort YawToWire(float yaw)
    {
        double turn = yaw / (2 * Math.PI);
        turn -= Math.Floor(turn);
        return (ushort)((int)Math.Round(turn * 65536) & 0xFFFF);
    }

    /// <summary>A heading off the wire, in (-pi, pi].</summary>
    public static float YawFromWire(ushort v)
    {
        double a = v / 65536.0 * 2 * Math.PI;
        return (float)(a > Math.PI ? a - 2 * Math.PI : a);
    }

    // ---- spawns and despawns ----

    public static int WriteSpawns(Span<byte> to, double time, ReadOnlySpan<Spawn> spawns)
    {
        WriteHeader(to, Block.Spawns, time, 0, 0, 0, 0, spawns.Length);
        int at = HeaderBytes;
        foreach (var s in spawns)
        {
            var r = to[at..];
            BinaryPrimitives.WriteUInt32LittleEndian(r, s.Id);
            r[4] = (byte)s.Kind;
            BinaryPrimitives.WriteUInt16LittleEndian(r[5..], s.Look);
            BinaryPrimitives.WriteUInt32LittleEndian(r[7..], s.Seed);
            BinaryPrimitives.WriteUInt32LittleEndian(r[11..], s.Group);
            r[15] = s.Section;
            BinaryPrimitives.WriteUInt16LittleEndian(r[16..], (ushort)Mathf.Clamp(Mathf.RoundToInt(s.Length * 100f), 0, ushort.MaxValue));
            at += SpawnBytes;
        }
        return at;
    }

    public static Spawn ReadSpawn(ReadOnlySpan<byte> from, int i)
    {
        var r = from[(HeaderBytes + i * SpawnBytes)..];
        return new Spawn(BinaryPrimitives.ReadUInt32LittleEndian(r), (Kind)r[4], BinaryPrimitives.ReadUInt16LittleEndian(r[5..]),
            BinaryPrimitives.ReadUInt32LittleEndian(r[7..]), BinaryPrimitives.ReadUInt32LittleEndian(r[11..]), r[15],
            BinaryPrimitives.ReadUInt16LittleEndian(r[16..]) / 100f);
    }

    public static int WriteDespawns(Span<byte> to, double time, ReadOnlySpan<uint> ids)
    {
        WriteHeader(to, Block.Despawns, time, 0, 0, 0, 0, ids.Length);
        int at = HeaderBytes;
        foreach (uint id in ids) { BinaryPrimitives.WriteUInt32LittleEndian(to[at..], id); at += DespawnBytes; }
        return at;
    }

    public static uint ReadDespawn(ReadOnlySpan<byte> from, int i) => BinaryPrimitives.ReadUInt32LittleEndian(from[(HeaderBytes + i * DespawnBytes)..]);
}
