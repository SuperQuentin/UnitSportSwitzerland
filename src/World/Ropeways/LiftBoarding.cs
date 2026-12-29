using System;

namespace UnitSport.World.Ropeways;

/// <summary>
/// Where a chairlift or a drag lift is got on and off (#3383), metres along the way up from the bottom end (negative:
/// behind the bull wheel). The one place these numbers come from.
/// </summary>
/// <param name="Load">The loading line: riders stand on it, the chair takes them there.</param>
/// <param name="Gate">The boarding gates, which let riders out towards the loading line.</param>
/// <param name="Unload">The unloading line, where riders stand up.</param>
/// <param name="Exit">Where the way off ends, past the top bull wheel.</param>
/// <param name="Gated">Whether there are gates (a drag lift has none: one waits at the same place).</param>
/// <param name="Carpet">Whether a loading carpet runs from the gates to the loading line.</param>
public readonly record struct LiftLoading(float Load, float Gate, float Unload, float Exit, bool Gated, bool Carpet)
{
    public static LiftLoading Of(RopewayLine line)
    {
        bool chair = line.Kind == RopewayKind.Chair;
        // a carpet lets a fixed grip run faster, and helps fill the wide detachable ones
        bool carpet = chair && line.Seats >= (line.Detachable ? 6 : 4);
        return new LiftLoading(2f, chair ? -3.2f : -2.4f, line.Length - 3f, line.Length + 5f, chair, carpet);
    }
}

/// <summary>
/// The rules of getting on a chair or a drag lift's bar (#3383), all a function of the lift's own time, so that every peer
/// has the same gates, bars and riders with nothing sent but who sits where. Pure.
/// </summary>
public static class LiftBoarding
{
    /// <summary>Between two seats of a chair, m, and between the two sides of a T-bar.</summary>
    public const float SeatPitch = 0.6f, BarPitch = 0.7f;
    /// <summary>How fast one is taken to walk or slide from the gate to the loading line, m/s, and the belt's speed.</summary>
    public const float Walk = 1.5f, Belt = 0.7f;
    /// <summary>The previous chair has cleared the way in when it is this far up the line, m.</summary>
    public const float ClearAt = 0.3f;
    /// <summary>Seconds a gate takes to swing, and the shortest it opens for.</summary>
    public const double Swing = 0.4, ShortestOpen = 1.2;
    /// <summary>A seat is asked for this long before its chair comes, s.</summary>
    public const double ClaimAhead = 3;
    /// <summary>One faster than this is passing by, not waiting for a chair, m/s.</summary>
    public const float FastestLoading = 4f;
    /// <summary>A chair that has gone this much past a rider has missed them, m.</summary>
    public const float Missed = 1.2f;
    private const double BarAfter = 5, BarBefore = 7, BarTakes = 1.6;
    /// <summary>How quickly a rider standing still gets up to the carrier's speed, 1/s.</summary>
    private const double Pull = 3;

    /// <summary>Whether it is got on this way: all but the cabins, which one walks into.</summary>
    public static bool Loads(RopewayLine line) => !line.Cabin;

    public static bool IsDrag(RopewayLine line) => line.Kind is RopewayKind.TBar or RopewayKind.RopeTow;

    /// <summary>How many one carrier takes.</summary>
    public static int Places(RopewayLine line) => Math.Clamp(line.Seats, 1, line.Kind == RopewayKind.Chair ? 8 : 2);

    /// <summary>A place's distance to the right of the cable, m.</summary>
    public static float Across(RopewayLine line, int place) =>
        line.Kind != RopewayKind.Chair && Places(line) == 1 ? BarPitch / 2   // beside the rod
        : (place - (Places(line) - 1) * 0.5f) * (line.Kind == RopewayKind.Chair ? SeatPitch : BarPitch);

    /// <summary>The place whose mark is nearest to somebody standing <paramref name="across"/> m to the right of the cable.</summary>
    public static int PlaceAt(RopewayLine line, float across)
    {
        float pitch = line.Kind == RopewayKind.Chair ? SeatPitch : BarPitch;
        return Math.Clamp((int)MathF.Round(across / pitch + (Places(line) - 1) * 0.5f), 0, Places(line) - 1);
    }

    /// <summary>
    /// The free place nearest to the wanted one, or -1 when all are taken (<paramref name="taken"/>: a bit each).
    /// Of two as near, the lower.
    /// </summary>
    public static int NearestFree(int wanted, int places, int taken)
    {
        for (int d = 0; d < places; d++)
        {
            if (wanted - d >= 0 && wanted - d < places && (taken & 1 << (wanted - d)) == 0) return wanted - d;
            if (wanted + d < places && wanted + d >= 0 && (taken & 1 << (wanted + d)) == 0) return wanted + d;
        }
        return -1;
    }

    /// <summary>Whether somebody <paramref name="along"/> and <paramref name="across"/> stands where the carriers take people.</summary>
    public static bool OnLoadingLine(RopewayLine line, in LiftLoading at, float along, float across) =>
        along >= at.Load - (at.Carpet ? 1.8f : 1f) && along <= at.Load + 1f
        && MathF.Abs(across) <= Across(line, Places(line) - 1) + 0.35f;

    /// <summary>Whether somebody stands on the loading carpet.</summary>
    public static bool OnCarpet(RopewayLine line, in LiftLoading at, float along, float across) =>
        at.Carpet && along >= CarpetFrom(at) && along <= at.Load && MathF.Abs(across) <= CarpetWidth(line) / 2;

    public static float CarpetFrom(in LiftLoading at) => at.Gate + 0.5f;
    public static float CarpetWidth(RopewayLine line) => Places(line) * SeatPitch + 0.4f;

    /// <summary>
    /// How far round a carrier is when it touches somebody standing <paramref name="along"/>: the front of a chair's bench
    /// at the back of the knees, a bar at the hip.
    /// </summary>
    public static double TakesAt(RopewayLine line, float along) => Math.Max(0, along - (line.Kind == RopewayKind.Chair ? 0.25 : Ahead(line)));

    /// <summary>How far a rider's body is ahead of the carrier's middle, m: a bar pushes from behind.</summary>
    public static float Ahead(RopewayLine line) => line.Kind == RopewayKind.Chair ? 0f : 0.2f;

    /// <summary>Whether a carrier has come to somebody standing <paramref name="along"/>, and has not gone past.</summary>
    public static bool Takes(RopewayLine line, int carrier, float along, double time)
    {
        double q = RopewayMotion.Loop(line, carrier, time), from = TakesAt(line, along);
        return q >= from && q < from + Missed;
    }

    /// <summary>Seconds from the previous carrier clearing the way in to the last moment one may set off through the gate.</summary>
    public static double OpenFor(RopewayLine line, in LiftLoading at)
    {
        var p = line.Profile;
        double between = p.Interval + p.TimeAt(TakesAt(line, at.Load)) - p.TimeAt(ClearAt);
        double open = between - (at.Load - at.Gate) / Pace(at);
        // it always shuts between two carriers, and always opens
        return Math.Clamp(open, Math.Min(ShortestOpen, p.Interval * 0.4), p.Interval * 0.7);
    }

    /// <summary>How fast one gets from the gate to the loading line: on a carpet one walks along with the belt.</summary>
    public static float Pace(in LiftLoading at) => at.Carpet ? Walk + Belt * 0.5f : Walk;

    /// <summary>
    /// How far open the gates are, 0 to 1. They open when the previous carrier has cleared the way in and shut when somebody
    /// setting off now would no longer reach the loading line before the next one. A closed lift's stay shut.
    /// </summary>
    public static float Gates(RopewayLine line, in LiftLoading at, double time, bool open)
    {
        if (!open) return 0;
        double since = SinceCleared(line, time);
        return (float)Math.Clamp(Math.Min(since, OpenFor(line, at) + Swing - since) / Swing, 0, 1);
    }

    private static double SinceCleared(RopewayLine line, double time) =>
        line.Profile.Interval - RopewayMotion.NextAt(line, ClearAt, time).Wait;

    /// <summary>The carrier the open gates let riders out to, and in how many seconds it is at the loading line; the next one while they are shut.</summary>
    public static (int Carrier, double Wait) Served(RopewayLine line, in LiftLoading at, double time)
    {
        int carrier = RopewayMotion.NextAt(line, ClearAt, time).Carrier;
        double reaches = TakesAt(line, at.Load);
        var p = line.Profile;
        double wait = (p.TimeAt(reaches) - Phase(line, carrier, time)) % p.Period;
        return (carrier, wait < 0 ? wait + p.Period : wait);
    }

    /// <summary>How long ago a carrier left the bottom end, s.</summary>
    private static double Phase(RopewayLine line, int carrier, double time)
    {
        var p = line.Profile;
        double t = (time + carrier * p.Interval) % p.Period;
        return t < 0 ? t + p.Period : t;
    }

    /// <summary>
    /// How far down a chair's safety bar is, 0 to 1, with somebody aboard: down once it is out of the station, up again
    /// before the unloading line.
    /// </summary>
    public static float Bar(RopewayLine line, in LiftLoading at, int carrier, double time)
    {
        if (line.Kind != RopewayKind.Chair) return 0;
        var p = line.Profile;
        double phase = Phase(line, carrier, time);
        double down = phase - p.TimeAt(TakesAt(line, at.Load)) - BarAfter, up = p.TimeAt(at.Unload) - BarBefore - phase;
        double x = Math.Clamp(Math.Min(down, up) / BarTakes, 0, 1);
        return (float)(x * x * (3 - 2 * x));
    }

    /// <summary>
    /// How far a rider is behind its place on the carrier, m, while it is pulled up to the carrier's speed: standing still at
    /// the loading line, then swinging back into its place. The seat gives, the bar's rope pays out.
    /// </summary>
    public static float Behind(RopewayLine line, in LiftLoading at, int carrier, double time)
    {
        var p = line.Profile;
        double since = Phase(line, carrier, time) - p.TimeAt(TakesAt(line, at.Load));
        if (since is < 0 or > 4) return 0;
        return (float)(p.StationSpeed * since * Math.Exp(-Pull * since));
    }

    /// <summary>What is left of a gap between where a rider stood and its place, <paramref name="since"/> s after it was taken.</summary>
    public static float Settling(double since) => since <= 0 ? 1 : (float)((1 + 4 * since) * Math.Exp(-4 * since));
}
