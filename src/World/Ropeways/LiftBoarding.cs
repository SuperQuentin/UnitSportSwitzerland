using System;
using System.Runtime.CompilerServices;

namespace UnitSport.World.Ropeways;

/// <summary>
/// Where a chairlift or a drag lift is got on and off (#3383), out of its stations' plans (<see cref="LiftStationPlan"/>):
/// metres along the way up from the bottom end, and to the right of the cable. Riders come from the right: through gates in
/// a row along the line, then sideways to their seat's mark. Kept with the line, so asking allocates nothing.
/// </summary>
public sealed class LiftLoading
{
    /// <summary>From a gate's leaf to whoever waits before it, m.</summary>
    public const float LeafGap = 0.3f;

    /// <summary>The loading line: riders stand on it, the chair takes them there.</summary>
    public float Load { get; }
    /// <summary>The unloading line, where riders stand up.</summary>
    public float Unload { get; }
    /// <summary>Where whoever does nothing is let go, on the slope past the top bull wheel.</summary>
    public float Exit { get; }
    /// <summary>Whether there are gates (a drag lift has none: one waits at the front of its queue).</summary>
    public bool Gated { get; }
    /// <summary>Where one waits for each place, facing the line.</summary>
    public LiftSpot[] Waits { get; }
    /// <summary>How far to the right of the cable the gates' leaves are, or what one passes to be at the loading place.</summary>
    public float Leaf { get; }
    /// <summary>The loading carpet, and its speed up the line, m/s.</summary>
    public LiftRect? Carpet { get; }
    public float Belt { get; }
    /// <summary>The longest way from where one waits to one's mark, m.</summary>
    public float Walk { get; }

    private static readonly ConditionalWeakTable<LiftProfile, LiftLoading> Kept = new();

    public static LiftLoading Of(RopewayLine line)
    {
        if (!Kept.TryGetValue(line.Profile, out var at)) Kept.AddOrUpdate(line.Profile, at = new LiftLoading(line));
        return at;
    }

    private LiftLoading(RopewayLine line)
    {
        LiftStationPlan bottom = LiftStationPlan.Of(line, false), top = LiftStationPlan.Of(line, true);
        Load = (float)bottom.Loading[0].Q;
        Unload = (float)top.Unloading[0].Q;
        Exit = line.Length + (top.Exit is { } way ? way.Start.Up + 2.5f : 5f);
        Gated = bottom.Gates.Count > 0;
        Waits = new LiftSpot[LiftBoarding.Places(line)];
        for (int i = 0; i < Waits.Length; i++)
        {
            Waits[i] = Gated ? bottom.Gates[i] : bottom.Queue!.At(i);
            Walk = Math.Max(Walk, MathF.Sqrt(Sq(Waits[i].Right - LiftBoarding.Across(line, i)) + Sq(Waits[i].Up - Load)));
        }
        Leaf = Waits[0].Right - LeafGap;
        Carpet = bottom.Carpet;
        Belt = bottom.CarpetSpeed;
    }

    private static float Sq(float x) => x * x;

    /// <summary>The place whose waiting spot is nearest to somebody <paramref name="along"/> and <paramref name="across"/>.</summary>
    public int WaitAt(float along, float across)
    {
        int best = 0;
        float near = float.MaxValue;
        for (int i = 0; i < Waits.Length; i++)
        {
            float d = Sq(Waits[i].Right - across) + Sq(Waits[i].Up - along);
            if (d < near) (near, best) = (d, i);
        }
        return best;
    }

    /// <summary>Whether somebody is past the gates already, at the loading place.</summary>
    public bool Inside(float along, float across) => MathF.Abs(across) < Leaf && MathF.Abs(along - Load) < 3f;
}

/// <summary>
/// The rules of getting on a chair or a drag lift's bar (#3383), all a function of the lift's own time, so that every peer
/// has the same gates, bars and riders with nothing sent but who sits where. Pure.
/// </summary>
public static class LiftBoarding
{
    /// <summary>Between two seats of a chair, or the two sides of a T-bar, m.</summary>
    public const float SeatPitch = LiftStationPlan.SeatPitch;
    /// <summary>How fast one walks or slides from the gate to the loading line, m/s: at ease, and when the chair is near.</summary>
    public const float Walk = 1.5f, Hurry = 2.2f;
    /// <summary>
    /// The way in is clear when the previous chair is this far past the loading line, m: it has its riders, and whoever comes
    /// from the side is not there before it has gone.
    /// </summary>
    public const float ClearPast = 0.1f;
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
        line.Kind != RopewayKind.Chair && Places(line) == 1 ? 0.35f   // beside the rod
        : (place - (Places(line) - 1) * 0.5f) * SeatPitch;

    /// <summary>The place whose mark is nearest to somebody standing <paramref name="across"/> m to the right of the cable.</summary>
    public static int PlaceAt(RopewayLine line, float across) =>
        Math.Clamp((int)MathF.Round(across / SeatPitch + (Places(line) - 1) * 0.5f), 0, Places(line) - 1);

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
    public static bool OnLoadingLine(RopewayLine line, LiftLoading at, float along, float across) =>
        along >= at.Load - (at.Carpet != null ? 1.8f : 1f) && along <= at.Load + 1f
        && MathF.Abs(across) <= Across(line, Places(line) - 1) + 0.35f;

    /// <summary>Whether somebody stands on the loading carpet.</summary>
    public static bool OnCarpet(LiftLoading at, float along, float across) => at.Carpet is { } belt && belt.Contains(across, along);

    /// <summary>
    /// How far round a carrier is when it touches somebody standing <paramref name="along"/>: the front of a chair's bench
    /// at the back of the knees, a bar at the hip.
    /// </summary>
    public static double TakesAt(RopewayLine line, float along) => Math.Max(0, along - (line.Kind == RopewayKind.Chair ? 0.25 : Ahead(line)));

    /// <summary>How far a rider's body is ahead of the carrier's middle, m: a bar pushes from behind, a tow's handle is beside the hip.</summary>
    public static float Ahead(RopewayLine line) => line.Kind switch { RopewayKind.Chair => 0f, RopewayKind.RopeTow => 0.04f, _ => 0.2f };

    /// <summary>Whether a carrier has come to somebody standing <paramref name="along"/>, and has not gone past.</summary>
    public static bool Takes(RopewayLine line, int carrier, float along, double time)
    {
        double q = RopewayMotion.Loop(line, carrier, time), from = TakesAt(line, along);
        return q >= from && q < from + Missed;
    }

    /// <summary>Seconds from the previous carrier clearing the way in to the last moment one may set off through the gate.</summary>
    public static double OpenFor(RopewayLine line, LiftLoading at)
    {
        var p = line.Profile;
        double between = p.Interval + p.TimeAt(TakesAt(line, at.Load)) - p.TimeAt(at.Load + ClearPast);
        double open = between - at.Walk / Hurry;
        // it always shuts between two carriers, and always opens
        return Math.Clamp(open, Math.Min(ShortestOpen, p.Interval * 0.4), p.Interval * 0.7);
    }

    /// <summary>
    /// How far open the gates are, 0 to 1. They open when the previous carrier has cleared the way in and shut when somebody
    /// setting off now would no longer reach the loading line before the next one. A closed lift's stay shut.
    /// </summary>
    public static float Gates(RopewayLine line, LiftLoading at, double time, bool open)
    {
        if (!open) return 0;
        double since = SinceCleared(line, at, time);
        return (float)Math.Clamp(Math.Min(since, OpenFor(line, at) + Swing - since) / Swing, 0, 1);
    }

    private static double SinceCleared(RopewayLine line, LiftLoading at, double time) =>
        line.Profile.Interval - RopewayMotion.NextAt(line, at.Load + ClearPast, time).Wait;

    /// <summary>The carrier the open gates let riders out to, and in how many seconds it is at the loading line; the next one while they are shut.</summary>
    public static (int Carrier, double Wait) Served(RopewayLine line, LiftLoading at, double time)
    {
        int carrier = RopewayMotion.NextAt(line, at.Load + ClearPast, time).Carrier;
        double reaches = TakesAt(line, at.Load);
        var p = line.Profile;
        double wait = (p.TimeAt(reaches) - Phase(line, carrier, time)) % p.Period;
        if (wait < 0) wait += p.Period;
        // at the loading line, taking its riders
        return (carrier, wait > p.Period - p.Interval / 2 ? 0 : wait);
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
    public static float Bar(RopewayLine line, LiftLoading at, int carrier, double time)
    {
        if (line.Kind != RopewayKind.Chair) return 0;
        var p = line.Profile;
        double phase = Phase(line, carrier, time);
        double down = phase - p.TimeAt(TakesAt(line, at.Load)) - BarAfter, up = p.TimeAt(at.Unload) - BarBefore - phase;
        double x = Math.Clamp(Math.Min(down, up) / BarTakes, 0, 1);
        return (float)(x * x * (3 - 2 * x));
    }

    /// <summary>A chair's bubble starts to shut this long after the loading line and is open again this long before the unloading line, s; how long it takes.</summary>
    private const double BubbleAfter = BarAfter + BarTakes + 0.4, BubbleBefore = BarBefore + BarTakes + 0.4, BubbleTakes = 2.5;

    /// <summary>
    /// How far shut a chair's bubble is, 0 (behind the backrests) to 1 (over the riders): never while the safety bar moves, shut on the way,
    /// with nobody under it too, so that the seats stay dry, and open in both stations.
    /// </summary>
    public static float Bubble(RopewayLine line, LiftLoading at, int carrier, double time)
    {
        if (line.Kind != RopewayKind.Chair || !line.Bubble) return 0;
        var p = line.Profile;
        double phase = Phase(line, carrier, time), over = p.Length + p.Turn;
        double up = Shut(p.TimeAt(TakesAt(line, at.Load)), p.TimeAt(at.Unload)), down = Shut(p.TimeAt(over), p.TimeAt(over + p.Length));
        double x = Math.Max(up, down);
        return (float)(x * x * (3 - 2 * x));

        double Shut(double from, double to)
        {
            from += BubbleAfter;
            to -= BubbleBefore;
            // not worth it on a very short way
            return to - from < 3 * BubbleTakes ? 0 : Math.Clamp(Math.Min(phase - from, to - phase) / BubbleTakes, 0, 1);
        }
    }

    /// <summary>
    /// How far a drag lift's stem has come over into its rider's hand, 0 to 1: up from where it hung as the pull starts, let go just before
    /// the end.
    /// </summary>
    public static float Lean(RopewayLine line, LiftLoading at, int carrier, double time)
    {
        var p = line.Profile;
        double phase = Phase(line, carrier, time);
        double x = Math.Clamp(Math.Min((phase - p.TimeAt(TakesAt(line, at.Load))) / 0.9, (p.TimeAt(at.Unload) - phase) / 0.4), 0, 1);
        return (float)(x * x * (3 - 2 * x));
    }

    /// <summary>
    /// How far a rider is behind its place on the carrier, m, while it is pulled up to the carrier's speed: standing still at
    /// the loading line, then swinging back into its place. The seat gives, the bar's rope pays out.
    /// </summary>
    public static float Behind(RopewayLine line, LiftLoading at, int carrier, double time)
    {
        var p = line.Profile;
        double since = Phase(line, carrier, time) - p.TimeAt(TakesAt(line, at.Load));
        if (since is < 0 or > 4) return 0;
        return (float)(p.StationSpeed * since * Math.Exp(-Pull * since));
    }

    /// <summary>
    /// Where whoever comes out of a closed station is let go: the clear spot nearest to (0, <paramref name="ahead"/>), to the right and up
    /// the line, m, straight on first and to the sides before back; null when there is none within <paramref name="far"/>.
    /// </summary>
    public static (float Right, float Up)? WayOut(float ahead, float far, Func<float, float, bool> clear)
    {
        if (clear(0, ahead)) return (0, ahead);
        for (float d = 2; d <= far; d += 2)
            for (int k = 0; k < 8; k++)
            {
                // ahead, then 45 degrees to either side, and so on round to straight back
                float turn = (k + 1) / 2 * (k % 2 == 1 ? 1 : -1) * MathF.PI / 4;
                float right = MathF.Sin(turn) * d, up = ahead + MathF.Cos(turn) * d;
                if (clear(right, up)) return (right, up);
            }
        return null;
    }

    /// <summary>What is left of a gap between where a rider stood and its place, <paramref name="since"/> s after it was taken.</summary>
    public static float Settling(double since) => since <= 0 ? 1 : since > 10 ? 0 : (float)((1 + 4 * since) * Math.Exp(-4 * since));
}
