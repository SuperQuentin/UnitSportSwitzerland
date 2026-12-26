using System;
using Godot;
using UnitSport.Airports.Terminal;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>
/// A place and a direction on the apron in the frame of the aircraft on the stand: X to its right, Y ahead, from the ground
/// between its main wheels; the heading clockwise from its nose, radians.
/// </summary>
public readonly record struct RampPose(Vector2 At, float Heading)
{
    // PlanMath's: the ways are searched on every peer by itself and must come out the same
    public Vector2 Ahead => new(PlanMath.Sin(Heading), PlanMath.Cos(Heading));
    public Vector2 Right => new(PlanMath.Cos(Heading), -PlanMath.Sin(Heading));
    public RampPose Move(float ahead, float right = 0) => new(right == 0 ? At + Ahead * ahead : At + Ahead * ahead + Right * right, Heading);
    public RampPose Flipped() => new(At, Wrap(Heading + MathF.PI));

    /// <summary>Along an arc: <paramref name="length"/> forward (negative: backward), <paramref name="bend"/> to the right, 1/m.</summary>
    public RampPose Drive(float length, float bend) => Drive(length, bend, Ahead, out _);

    /// <summary>The same for a search, which knows <see cref="Ahead"/> here and wants it there.</summary>
    internal RampPose Drive(float length, float bend, Vector2 ahead, out Vector2 then)
    {
        then = ahead;
        if (MathF.Abs(bend) < 1e-5f) return new RampPose(At + ahead * length, Heading);
        float h = Heading + length * bend, heading = Wrap(h);
        var b = new Vector2(PlanMath.Sin(h), PlanMath.Cos(h));
        then = heading == h ? b : new Vector2(PlanMath.Sin(heading), PlanMath.Cos(heading));
        return new RampPose(At + new Vector2(ahead.Y - b.Y, b.X - ahead.X) / bend, heading);
    }

    public static float Wrap(float a) => a - MathF.Round(a / MathF.Tau) * MathF.Tau;
}

/// <summary>A turned rectangle on the apron.</summary>
public readonly struct RampBox
{
    public readonly Vector2 At, Along;
    public readonly float Half, Across;

    public RampBox(Vector2 at, Vector2 along, float half, float across) => (At, Along, Half, Across) = (at, along, half, across);

    /// <summary>What a thing takes up that stands at a pose, from <paramref name="rear"/> behind it to <paramref name="front"/> ahead.</summary>
    public RampBox(in RampPose p, float rear, float front, float width) : this(p.At, p.Ahead, rear, front, width) { }
    /// <param name="ahead">The pose's own <see cref="RampPose.Ahead"/>.</param>
    internal RampBox(Vector2 at, Vector2 ahead, float rear, float front, float width) : this(at + ahead * ((front - rear) / 2), ahead, (front + rear) / 2, width / 2) { }

    public static RampBox Between(float x0, float x1, float y0, float y1) =>
        new(new Vector2((x0 + x1) / 2, (y0 + y1) / 2), new Vector2(0, 1), MathF.Abs(y1 - y0) / 2, MathF.Abs(x1 - x0) / 2);

    public float Reach => MathF.Sqrt(Half * Half + Across * Across);

    public bool Touches(in RampBox o, float gap)
    {
        var d = o.At - At;
        float reach = Reach + o.Reach + gap;
        if (d.LengthSquared() > reach * reach) return false;
        return !Apart(Along, this, o, d, gap) && !Apart(Side(Along), this, o, d, gap) && !Apart(o.Along, this, o, d, gap) && !Apart(Side(o.Along), this, o, d, gap);
    }

    private static Vector2 Side(Vector2 v) => new(v.Y, -v.X);
    private static bool Apart(Vector2 n, in RampBox a, in RampBox b, Vector2 d, float gap) => MathF.Abs(d.Dot(n)) >= a.On(n) + b.On(n) + gap;
    private float On(Vector2 n) => MathF.Abs(Along.Dot(n)) * Half + MathF.Abs(Side(Along).Dot(n)) * Across;

    public bool Has(Vector2 p)
    {
        var d = p - At;
        return MathF.Abs(d.Dot(Along)) <= Half && MathF.Abs(d.Dot(Side(Along))) <= Across;
    }
}
