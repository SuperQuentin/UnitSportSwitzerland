using System;
using Godot;
using UnitSport.Airports.Terminal;

namespace UnitSport.Airports.Bridges;

// Plain C# (linked into the unit tests).

/// <summary>
/// What a bridge was last told, on the flights' clock (<c>AirTraffic.Clock</c>, seconds): to the aircraft from then on, or back. The
/// controller gives no order before the one before is carried out, so an order and the clock are all a peer needs, whenever it comes.
/// </summary>
public readonly record struct BridgeOrder(double At, bool Out)
{
    /// <summary>Whether it is right at the door at a moment, open.</summary>
    public bool Docked(double now, double seconds) => Out && now >= At + seconds;
    /// <summary>Whether it is out of the way at a moment.</summary>
    public bool Away(double now, double seconds) => !Out && now >= At + seconds;
}

/// <summary>
/// How a jet bridge moves (#424), a pure function of its plan, its dock and the time since it was told: it swings and stretches to just
/// off the door, comes straight in, then hood, flap and door follow one another. Back is the same backwards.
/// </summary>
public static class BridgeMotion
{
    /// <summary>Straight in to the door; the hood; the flap; the door, s. The door is shut before anything else moves on the way back.</summary>
    public const float In = 9, Hood = 3, Flap = 2.5f, Door = 2;
    /// <summary>The cab's mean speed on the way, m/s, and the least and most the way takes, s.</summary>
    public const float Speed = 0.42f, Least = 12, Most = 75;

    /// <summary>The seconds the way itself takes, by the stand's usual aircraft: the same on every peer, to the half second.</summary>
    public static float Way(BridgePlan p)
    {
        var (a, b) = (p.Parked, p.Usual.Off);
        float swing = MathF.Abs(Wrap(b.Yaw - a.Yaw)) * MathF.Max(a.Length, b.Length), stretch = MathF.Abs(b.Length - a.Length);
        return MathF.Round(Math.Clamp((swing + stretch) / Speed, Least, Most) * 2) / 2;
    }

    /// <summary>From being told until it is at the door, open; and until it is back.</summary>
    public static float Seconds(BridgePlan p) => Way(p) + In + Hood + Flap + Door;

    /// <summary>Where it is, <paramref name="since"/> seconds after it was told.</summary>
    public static BridgePose At(BridgePlan p, in BridgeDock dock, bool outward, double since)
    {
        float way = Way(p), all = way + In + Hood + Flap + Door;
        float t = (float)Math.Clamp(outward ? since : all - since, 0, all);
        if (t <= way) return Between(p.Parked, dock.Off, Ease(t / way));
        t -= way;
        if (t <= In) return Between(dock.Off, dock.At, Ease(t / In));
        t -= In;
        return dock.At with { Hood = Ease(Math.Min(1, t / Hood)), Flap = Ease(Math.Clamp((t - Hood) / Flap, 0, 1)), Door = Ease(Math.Clamp((t - Hood - Flap) / Door, 0, 1)) };
    }

    /// <summary>Its order as a pose; one that was told nothing waits.</summary>
    public static BridgePose At(BridgePlan p, in BridgeDock dock, BridgeOrder? order, double now) =>
        order is { } o ? At(p, dock, o.Out, now - o.At) : p.Parked;

    /// <summary>Between two poses, the short way round.</summary>
    public static BridgePose Between(in BridgePose a, in BridgePose b, float u) => new(a.Yaw + Wrap(b.Yaw - a.Yaw) * u, a.Length + (b.Length - a.Length) * u,
        a.Y + (b.Y - a.Y) * u, a.CabYaw + Wrap(b.CabYaw - a.CabYaw) * u);

    public static float Ease(float u) => u * u * (3 - 2 * u);

    public static float Wrap(float a)
    {
        const float turn = 2 * MathF.PI;
        a -= MathF.Round(a / turn) * turn;
        return a;
    }

    /// <summary>
    /// Where a bridge has to stand for a door, or null when it cannot: too near or far, too steep, turned too much, or the way round the
    /// nose. <paramref name="play"/>: a little past the limits the rule keeps, for an aircraft that is not the usual one.
    /// </summary>
    public static BridgeDock? Dock(BridgePlan p, in BridgeSill sill, float play = 0)
    {
        var off = Pose(p, sill, BridgeSize.BackOff);
        var at = Pose(p, sill, 0);
        return Fits(p, off, play) && Fits(p, at, play) ? new BridgeDock(off, at) : null;
    }

    /// <summary>What keeps a bridge from a door it cannot dock at.</summary>
    internal static string Misfit(BridgePlan p, in BridgeSill sill)
    {
        var at = Pose(p, sill, 0);
        return at.Length < p.Shortest ? "the door is too near" : at.Length > p.Longest ? "the door is too far"
            : MathF.Abs(at.Y - p.RotundaY) > (at.Length - 2 * BridgeSize.Hinge) * BridgeSize.Slope ? "too steep"
            : MathF.Abs(Wrap(at.CabYaw - at.Yaw)) > BridgeSize.CabSwing ? "the door is on the aircraft's far side" : "the tunnel would turn back past its own link";
    }

    private static BridgePose Pose(BridgePlan p, in BridgeSill sill, float off)
    {
        var way = sill.Edge + sill.Out * (BridgeSize.CabOut + off) - p.Rotunda;
        return new BridgePose(Turn.Facing(way), way.Length(), sill.Y + BridgeSize.AboveSill, Turn.Facing(-sill.Out));
    }

    /// <summary>Whether the parts reach that far, that steeply and turn that much.</summary>
    public static bool Fits(BridgePlan p, in BridgePose at, float play = 0) =>
        at.Length >= p.Shortest && at.Length <= p.Longest
        && MathF.Abs(at.Y - p.RotundaY) <= (at.Length - 2 * BridgeSize.Hinge) * (BridgeSize.Slope + play * 0.025f)
        && MathF.Abs(Wrap(at.Yaw - Turn.Facing(p.LinkOut))) <= BridgeSize.Swing && MathF.Abs(Wrap(at.CabYaw - at.Yaw)) <= BridgeSize.CabSwing;
}
