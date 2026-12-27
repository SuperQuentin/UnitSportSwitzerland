using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Airports.Ramp;

namespace UnitSport.Airports.People;

// Plain C# (linked into the unit tests).

/// <summary>
/// Up the stairs that stand at an aircraft, from the ground before them to a step inside its door (#3102). Everybody climbs at one speed, so
/// those who go one behind the other stay so.
/// </summary>
public sealed class StairsWay
{
    /// <summary>Over the ground while one climbs, m/s, and off the middle at most for somebody who plays.</summary>
    public const float Speed = 0.5f, Aside = 0.3f;

    /// <summary>In whatever frame they were given in; Y is up.</summary>
    public readonly Vector3[] Points;
    /// <summary>Over the ground, m.</summary>
    public readonly float Length;
    public Vector3 Foot => Points[0];
    public float Seconds => Length / Speed;

    public StairsWay(params Vector3[] points)
    {
        Points = points;
        for (int i = 1; i < points.Length; i++) Length += Flat(points[i] - points[i - 1]);
    }

    private static float Flat(Vector3 v) => MathF.Sqrt(v.X * v.X + v.Z * v.Z);

    /// <summary>The place so many metres on from the foot, and the way up there.</summary>
    public (Vector3 At, Vector3 Ahead) Along(float gone)
    {
        for (int i = 1; i < Points.Length; i++)
        {
            var d = Points[i] - Points[i - 1];
            float far = Flat(d);
            if (gone <= far || i == Points.Length - 1) return (Points[i - 1] + d * Math.Clamp(gone / Math.Max(0.01f, far), 0, 1), new Vector3(d.X, 0, d.Z) / Math.Max(0.01f, far));
            gone -= far;
        }
        return (Points[^1], Vector3.Forward);
    }
}

/// <summary>When the buses' passengers sit down in the aircraft and get up from their seats: as they come to it and go from it (#3102).</summary>
public static class BusSeats
{
    /// <summary>From the bus's door up to the seat, and from the seat down to it, s.</summary>
    public const double Way = 45;

    /// <summary>When the k-th of a bus passes its door at the aircraft, s of the clock: as those between bus and stairs are drawn.</summary>
    public static double Passes(BusTrip t, int k)
    {
        var (from, to) = t.Visit.Arrives ? t.In : (t.Out.From, t.Out.From + (t.Out.To - t.Out.From) * 0.7);
        return from + (k + 0.5) * (to - from) / Math.Max(1, t.People);
    }

    /// <summary>For so many people the cabin shows of all in the buses: when the first, the second... sits, or gets up. Null: no bus.</summary>
    /// <param name="late">How far behind the airport's clock a bus is, s: somebody held it up. Null: none is.</param>
    public static double[]? Of(FlightBuses? buses, int people, Func<BusTrip, double>? late = null)
    {
        if (buses == null || buses.Trips.Count == 0) return null;
        var all = new List<double>();
        foreach (var t in buses.Trips)
        {
            double off = (t.Visit.Arrives ? -Way : Way) + (late?.Invoke(t) ?? 0);
            for (int k = 0; k < t.People; k++) all.Add(Passes(t, k) + off);
        }
        if (all.Count == 0) return null;
        all.Sort();
        var l = new double[people];
        for (int i = 0; i < people; i++) l[i] = all[Math.Min(all.Count - 1, (int)((i + 0.5) / people * all.Count))];
        return l;
    }
}
