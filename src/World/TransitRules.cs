using System;
using System.Buffers.Binary;
using UnitSport.Core;

namespace UnitSport.World;

/// <summary>What a transit vehicle is (#2105). New kinds go at the end: the byte is on the wire.</summary>
public enum TransitKind : byte { Bus = 0, Tram = 1, Steamer = 2, Train = 3, Test = 255 }

/// <summary>A stop of a line: its name and where the vehicle stands there (its doors on the platform, a landing's berth).</summary>
public sealed record ServiceStop(string Name, GlobalPos At);

/// <summary>A line a server-run vehicle serves (#2105): its kind, its name, its stops in order.</summary>
public sealed record ServiceLine(TransitKind Kind, string Name, ServiceStop[] Stops);

/// <summary>
/// A transit vehicle's doors and dwell, the server's (#2105, <c>docs/plans/transit-boarding.md</c> section 3): pure, tier-0
/// tested (<c>TransitRulesTests</c>).
/// <list type="bullet">
/// <item><b>Driving</b>: doors shut. <see cref="Arrive"/> at a stop (standing) starts <b>Opening</b>.</item>
/// <item><b>Opening</b> <see cref="OpenAfter"/> s after standing (the bus kneels meanwhile), then <b>Open</b> until the
/// departure time (at least <see cref="MinDwell"/>).</item>
/// <item>Someone on a door step holds it Open, at most <see cref="HoldMax"/> s past its time.</item>
/// <item><b>Closing</b> for <see cref="ClosingFor"/> s (the chime), the doors shut at its end; someone stepping onto a door
/// step, or a door button, opens them again (back to Open, the hold counted from the departure time).</item>
/// <item><b>Ready</b>: doors shut, nobody on a step: the vehicle may leave (<see cref="MayLeave"/>). <see cref="Depart"/>
/// goes back to Driving.</item>
/// </list>
/// A door button while it drives does nothing: a server vehicle's doors are its own.
/// </summary>
public sealed class TransitDwell
{
    public enum Phase : byte { Driving = 0, Opening = 1, Open = 2, Closing = 3, Ready = 4 }

    public const double OpenAfter = 1.0, MinDwell = 8.0, HoldMax = 10.0, ClosingFor = 2.0;

    public Phase State { get; private set; } = Phase.Driving;
    public int Stop { get; private set; } = -1;
    public double DepartAt { get; private set; }
    private double _since, _closingAt;

    /// <summary>Whether the doors are open (or opening onto their stop: the leaves move; closing they still are).</summary>
    public bool DoorsOpen => State is Phase.Open or Phase.Closing;
    public bool Closing => State == Phase.Closing;
    public bool MayLeave => State == Phase.Ready;

    /// <summary>Standing at <paramref name="stop"/> at <paramref name="now"/>, to leave at <paramref name="departAt"/> (at least <see cref="MinDwell"/> after the doors open).</summary>
    public void Arrive(int stop, double now, double departAt)
    {
        Stop = stop;
        State = Phase.Opening;
        _since = now;
        DepartAt = Math.Max(departAt, now + OpenAfter + MinDwell);
    }

    /// <summary>Leaving its stop: doors shut, driving.</summary>
    public void Depart() => State = Phase.Driving;

    /// <summary>A step at <paramref name="now"/>: <paramref name="onStep"/> whether anyone (a rider, a player outside) is on a door step. True when the phase changed.</summary>
    public bool Step(double now, bool onStep)
    {
        var was = State;
        switch (State)
        {
            case Phase.Opening:
                if (now - _since >= OpenAfter) State = Phase.Open;
                break;
            case Phase.Open:
                bool held = onStep && now < DepartAt + HoldMax;
                if (now >= DepartAt && !held) { State = Phase.Closing; _closingAt = now; }
                break;
            case Phase.Closing:
                if (onStep) State = Phase.Open;
                else if (now - _closingAt >= ClosingFor) State = Phase.Ready;
                break;
            case Phase.Ready:
                if (onStep) { State = Phase.Open; }
                break;
        }
        return State != was;
    }

    /// <summary>A door button pressed: during a dwell it opens the doors again (until the departure time, or a moment past it); driving, nothing. True when it did.</summary>
    public bool Button(double now)
    {
        if (State is Phase.Driving or Phase.Opening or Phase.Open) return false;
        State = Phase.Open;
        // a button past the departure time keeps them open a few seconds, not for good
        if (now > DepartAt) DepartAt = Math.Min(now + 3.0, DepartAt + HoldMax);
        return true;
    }
}

/// <summary>
/// Which stops a timetabled bus on the boarding contract stands at (#2105 B2, <c>docs/plans/transit-boarding.md</c> section 3):
/// pure, tier-0 tested. Its first stop and its terminus always; any other only when a rider asked for it or someone waits there
/// (within <see cref="WaitRadius"/> of the pole, not walking away); otherwise it goes through at most at <see cref="PassSpeed"/>.
/// </summary>
public static class StopRules
{
    /// <summary>How near the stop's pole a waiting player stands (m, flat).</summary>
    public const double WaitRadius = 15;

    /// <summary>Walking away from the pole faster than this (m/s) is not waiting.</summary>
    public const double LeavingSpeed = 1.0;

    /// <summary>How fast a bus passes a stop it does not serve (m/s): 25 km/h through the stop's zone.</summary>
    public const double PassSpeed = 7.0;

    /// <summary>The stop's zone a passing bus slows for (m either side of its pole).</summary>
    public const double PassZone = 25;

    /// <summary>Whether stop <paramref name="stop"/> of a line whose last is <paramref name="last"/> is served.</summary>
    public static bool Serves(int stop, int last, bool requested, bool waiting) => stop <= 0 || stop >= last || requested || waiting;

    /// <summary>
    /// Whether a player <paramref name="dx"/>, <paramref name="dz"/> m from the pole (flat), moving at <paramref name="vx"/>,
    /// <paramref name="vz"/> m/s, waits there: near enough, and not walking off.
    /// </summary>
    public static bool Waiting(double dx, double dz, double vx, double vz)
    {
        double d = Math.Sqrt(dx * dx + dz * dz);
        if (d > WaitRadius) return false;
        if (d < 1e-3) return true;
        return (dx * vx + dz * vz) / d < LeavingSpeed;
    }
}

/// <summary>
/// A transit vehicle's record for every peer (#2105): what its line, next stop, doors and seats are, for the HUD and the
/// displays. Pure, tier-0 tested; <see cref="Pack"/> / <see cref="Unpack"/> are its wire form (sent reliably on change, with
/// the vehicle's node name beside it).
/// </summary>
public readonly record struct TransitRecord(TransitKind Kind, string Line, byte NextStop, TransitDwell.Phase Doors, bool StopRequested,
    short DelaySeconds, double DepartAt, byte[] Seats)
{
    public const byte Version = 1;
    public const int MaxSeats = 2040;

    /// <summary>Whether seat <paramref name="i"/> is taken (a player or, later, an NPC).</summary>
    public bool Taken(int i) => i >= 0 && i / 8 < Seats.Length && (Seats[i / 8] & (1 << (i % 8))) != 0;

    public static byte[] SeatBits(int count) => new byte[(Math.Clamp(count, 0, MaxSeats) + 7) / 8];

    public byte[] Pack()
    {
        var name = System.Text.Encoding.UTF8.GetBytes(Line);
        if (name.Length > 255) Array.Resize(ref name, 255);
        var buf = new byte[1 + 1 + 1 + name.Length + 1 + 1 + 1 + 2 + 8 + 1 + Seats.Length];
        int at = 0;
        buf[at++] = Version;
        buf[at++] = (byte)Kind;
        buf[at++] = (byte)name.Length;
        name.CopyTo(buf, at); at += name.Length;
        buf[at++] = NextStop;
        buf[at++] = (byte)Doors;
        buf[at++] = (byte)(StopRequested ? 1 : 0);
        BinaryPrimitives.WriteInt16LittleEndian(buf.AsSpan(at), DelaySeconds); at += 2;
        BinaryPrimitives.WriteDoubleLittleEndian(buf.AsSpan(at), DepartAt); at += 8;
        buf[at++] = (byte)Seats.Length;
        Seats.CopyTo(buf, at);
        return buf;
    }

    /// <summary>The record, or null if the bytes are not one (another version, cut short).</summary>
    public static TransitRecord? Unpack(ReadOnlySpan<byte> b)
    {
        if (b.Length < 3 || b[0] != Version) return null;
        int at = 1;
        var kind = (TransitKind)b[at++];
        int n = b[at++];
        if (b.Length < at + n + 1 + 1 + 1 + 2 + 8 + 1) return null;
        string line = System.Text.Encoding.UTF8.GetString(b.Slice(at, n)); at += n;
        byte next = b[at++];
        var doors = (TransitDwell.Phase)b[at++];
        bool asked = b[at++] != 0;
        short delay = BinaryPrimitives.ReadInt16LittleEndian(b[at..]); at += 2;
        double depart = BinaryPrimitives.ReadDoubleLittleEndian(b[at..]); at += 8;
        int seats = b[at++];
        if (b.Length < at + seats) return null;
        return new TransitRecord(kind, line, next, doors, asked, delay, depart, b.Slice(at, seats).ToArray());
    }

    public bool SameAs(TransitRecord o) => Kind == o.Kind && Line == o.Line && NextStop == o.NextStop && Doors == o.Doors
        && StopRequested == o.StopRequested && DelaySeconds == o.DelaySeconds && DepartAt == o.DepartAt && Seats.AsSpan().SequenceEqual(o.Seats);
}
