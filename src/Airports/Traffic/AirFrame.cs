using System;
using UnitSport.Airports.Flights;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Traffic;

// Plain C# (linked into the unit tests).

/// <summary>
/// An aircraft as air traffic moves it (#2606): its size and its speeds. The reference point is the ground between the main
/// wheels, as the drawn models have it. Until phase 12 brings more types every flight is drawn as an A320, so the frame is the
/// A320's, smaller for the types that stand on smaller stands: what is kept apart is what is drawn.
/// </summary>
/// <param name="Scale">How large the drawn A320 is.</param>
public sealed record AirFrame(double Scale)
{
    /// <summary>The A320's own numbers (<c>A320Layout</c>, <c>AirlinerCatalog</c>).</summary>
    private const double A320Span = 35.8, A320Nose = 17.6, A320Tail = 19.97, A320Wheelbase = 12.64;

    public double Span => A320Span * Scale;
    /// <summary>The nose's tip ahead of the main wheels, the tail behind them.</summary>
    public double Nose => A320Nose * Scale;
    public double Tail => A320Tail * Scale;
    /// <summary>The nose wheel ahead of the main wheels.</summary>
    public double Wheelbase => A320Wheelbase * Scale;
    public double Length => Nose + Tail;

    /// <summary>
    /// The front left door, by the reference point: its middle ahead, the sill's outer edge to the left, and the sill over the ground (as
    /// <c>AirstairsDock.LocalSill</c> reads it from the model's deck). What a jet bridge is fitted to (#424).
    /// </summary>
    public (double Ahead, double Side, double Sill) Door => (13.2 * Scale, 2.125 * Scale, 3.3 * Scale);

    /// <summary>Over the threshold, when the nose comes up, and the climb, m/s.</summary>
    public double Landing { get; init; } = 69;
    public double Rotate { get; init; } = 74;
    public double Climb { get; init; } = 92;
    /// <summary>The runway a take-off is given at least, when there is a choice, m.</summary>
    public double TakeOffRun { get; init; } = 2200;

    /// <summary>One can walk aboard: it is drawn at its full size.</summary>
    public bool Walkable => Scale == 1;

    private static readonly AirFrame Large = new(1), Medium = new(0.66) { Landing = 60, Rotate = 62, Climb = 82, TakeOffRun = 1500 },
        Small = new(0.41) { Landing = 50, Rotate = 52, Climb = 70, TakeOffRun = 1100 };

    public static AirFrame For(AircraftKind kind) => For((AircraftCode)kind.Size);

    public static AirFrame For(AircraftCode size) => size switch { AircraftCode.A => Small, AircraftCode.B => Medium, _ => Large };

    /// <summary>The largest aircraft of a code letter, as (span, length): what a stand and its neighbours must have room for.</summary>
    public static (double Span, double Length) Largest(AircraftCode code) => code switch
    {
        AircraftCode.A => (15, 16),
        AircraftCode.B => (24, 27),
        AircraftCode.C => (36, 40),
        AircraftCode.D => (52, 55),
        < AircraftCode.F => (65, 70),
        _ => (80, 74),
    };
}

/// <summary>An aircraft's plan outline somewhere, as three boxes (fuselage, wing, tailplane), to ask whether two would touch.</summary>
public readonly struct Footprint
{
    private readonly struct Box
    {
        public readonly double X, Y, Along, Across;
        public Box(double x, double y, double along, double across) => (X, Y, Along, Across) = (x, y, along, across);
    }

    public readonly double X, Y, Radius;
    private readonly double _dx, _dy;
    private readonly Box _fuselage, _wing, _tail;

    /// <param name="x">The main wheels' place, m.</param>
    /// <param name="heading">Radians clockwise from north.</param>
    /// <param name="margin">Kept free all round, m.</param>
    /// <param name="stretch">Kept free ahead and behind besides, m (the step between two samples).</param>
    public Footprint(AirFrame f, double x, double y, double heading, double margin = 0, double stretch = 0)
        : this(f.Span, f.Nose, f.Tail, x, y, heading, margin, stretch) { }

    public Footprint(double span, double nose, double tail, double x, double y, double heading, double margin, double stretch)
    {
        (X, Y) = (x, y);
        (_dx, _dy) = (Math.Sin(heading), Math.Cos(heading));
        double length = nose + tail;
        Box At(double ahead, double along, double across) => new(x + Math.Sin(heading) * ahead, y + Math.Cos(heading) * ahead, along / 2 + margin + stretch, across / 2 + margin);
        // swept wings: a deep box inboard would be right, one box of the tip's depth is on the safe side of nothing but itself
        _fuselage = At((nose - tail) / 2, length, length * 0.105);
        _wing = At(length * 0.02, length * 0.24, span);
        _tail = At(-tail + length * 0.07, length * 0.13, span * 0.35);
        Radius = Math.Sqrt(Math.Max(nose, tail) * Math.Max(nose, tail) + span * span / 4) + margin + stretch;
    }

    public bool Touches(in Footprint o)
    {
        double dx = X - o.X, dy = Y - o.Y, reach = Radius + o.Radius;
        if (dx * dx + dy * dy > reach * reach) return false;
        return Any(_fuselage, o) || Any(_wing, o) || Any(_tail, o);
    }

    private bool Any(in Box b, in Footprint o) => Hits(b, o._fuselage, o) || Hits(b, o._wing, o) || Hits(b, o._tail, o);

    private bool Hits(in Box a, in Box b, in Footprint o)
    {
        // two boxes are apart when they are along one of the four sides' directions
        double rx = b.X - a.X, ry = b.Y - a.Y;
        double c = Math.Abs(_dx * o._dx + _dy * o._dy), s = Math.Abs(_dx * o._dy - _dy * o._dx);
        if (Math.Abs(rx * _dx + ry * _dy) >= a.Along + b.Along * c + b.Across * s) return false;
        if (Math.Abs(rx * _dy - ry * _dx) >= a.Across + b.Along * s + b.Across * c) return false;
        if (Math.Abs(rx * o._dx + ry * o._dy) >= b.Along + a.Along * c + a.Across * s) return false;
        return Math.Abs(rx * o._dy - ry * o._dx) < b.Across + a.Along * s + a.Across * c;
    }

    /// <summary>Whether something round stands in the way of the fuselage and the engines, or, when it is tall, of any part.</summary>
    public bool Touches(double x, double y, double radius, bool tall)
    {
        double dx = X - x, dy = Y - y, reach = Radius + radius;
        if (dx * dx + dy * dy > reach * reach) return false;
        return In(_fuselage, x, y, radius, 4) || tall && (In(_wing, x, y, radius, 0) || In(_tail, x, y, radius, 0));
    }

    private bool In(in Box b, double x, double y, double radius, double wider)
    {
        double rx = x - b.X, ry = y - b.Y;
        return Math.Abs(rx * _dx + ry * _dy) < b.Along + radius && Math.Abs(rx * _dy - ry * _dx) < b.Across + wider + radius;
    }
}
