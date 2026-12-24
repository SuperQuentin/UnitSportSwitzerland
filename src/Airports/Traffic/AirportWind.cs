using System;
using UnitSport.Airports.Flights;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Traffic;

// Plain C# (linked into the unit tests).

/// <summary>
/// The wind at an airport (#2606). The game has no weather model with a wind, so it is made by rule from the airport's code and
/// the time: slow swings round the prevailing westerly, some hours of calm, the same for every peer that asks.
/// </summary>
public static class AirportWind
{
    /// <summary>Where it blows from, degrees from true north, and how hard, m/s.</summary>
    public static (double From, double Speed) At(string airport, DateTime now)
    {
        double h = (now - DateTime.UnixEpoch).TotalHours;
        double a = Noise(airport + ".dir", h / 9) - 0.5, b = Noise(airport + ".turn", h / 31) - 0.5, s = Noise(airport + ".speed", h / 6);
        double from = 250 + 150 * a + 330 * b;
        return ((from % 360 + 360) % 360, 9 * s * s);
    }

    /// <summary>How much of it blows against a movement on this heading; negative is from behind.</summary>
    public static double Head((double From, double Speed) wind, double heading) => wind.Speed * Math.Cos((wind.From - heading) * Math.PI / 180);

    public static double Cross((double From, double Speed) wind, double heading) => Math.Abs(wind.Speed * Math.Sin((wind.From - heading) * Math.PI / 180));

    /// <summary>Smooth between random values at whole numbers, 0..1.</summary>
    private static double Noise(string seed, double t)
    {
        double i = Math.Floor(t), f = t - i;
        f = f * f * (3 - 2 * f);
        double V(double k) => FlightRules.Hash(FormattableString.Invariant($"{seed}.{k:0}")) % 10007 / 10006.0;
        return V(i) * (1 - f) + V(i + 1) * f;
    }

    /// <summary>
    /// How well a runway end suits a wind: nothing from behind beyond five knots, little from the side, then the longer and the
    /// better equipped one, a head wind counting for something.
    /// </summary>
    public static double Score(SiteRunway r, RunwayEnd end, (double From, double Speed) wind)
    {
        double head = Head(wind, end.Heading), cross = Cross(wind, end.Heading), length = end.Threshold.DistanceTo(end == r.A ? r.B.At : r.A.At);
        double score = Math.Clamp((length - 1200) / 600, 0, 3) + (r.Approach == RunwayApproach.Precision ? 1 : 0) + Math.Clamp(head, -5, 5) * 0.4;
        if (head < -2.6) score -= 10 - head;
        if (cross > 12) score -= 5 + cross - 12;
        return score;
    }
}
