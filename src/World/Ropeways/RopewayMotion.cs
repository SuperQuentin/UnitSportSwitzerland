using System;

namespace UnitSport.World.Ropeways;

/// <summary>
/// The carriers of a lift as a pure function of the lift's own time (<see cref="LiftRun.TimeAt"/>: the shared clock, unless
/// somebody slowed or stopped it), #912: every peer sees the same chair at the same place with nothing sent. Carrier i is
/// where <see cref="LiftProfile"/> puts one that left the bottom i intervals earlier.
/// <list type="bullet">
/// <item>A loop (chairs, gondolas, T-bars, rope tows): up the line, round the bull wheel, back down the return side.</item>
/// <item>A cable car (#915): two cabins, each on its own track, one going up while the other comes down, waiting
/// <see cref="Dwell"/> s at each station.</item>
/// </list>
/// </summary>
public static class RopewayMotion
{
    /// <summary>A cable car's wait at each station, s.</summary>
    public const float Dwell = 25f;

    public static int Count(RopewayLine line) => line.Profile.Count;

    /// <summary>How long ago carrier <paramref name="i"/> left the bottom end, s, within its round trip.</summary>
    private static double Phase(RopewayLine line, int i, double time)
    {
        var p = line.Profile;
        double t = (time + i * p.Interval) % p.Period;
        return t < 0 ? t + p.Period : t;
    }

    /// <summary>Carrier <paramref name="i"/>'s place on the way round, m from the bottom end (<see cref="LiftProfile"/>).</summary>
    public static float Loop(RopewayLine line, int i, double time) => (float)line.Profile.Where(Phase(line, i, time)).Q;

    /// <summary>How fast carrier <paramref name="i"/> goes, m/s of the lift's own time.</summary>
    public static float Speed(RopewayLine line, int i, double time) => (float)line.Profile.Where(Phase(line, i, time)).Speed;

    /// <summary>How far open carrier <paramref name="i"/>'s doors are, 0 to 1.</summary>
    public static float Doors(RopewayLine line, int i, double time) => line.Only is { } only && i != only ? 0 : line.Profile.Doors(Phase(line, i, time));

    /// <summary>
    /// Where carrier <paramref name="i"/> is: <c>S</c> metres from the bottom along the line, on the return side or the
    /// second track (<c>OnSide</c>), and whether it is on its way up with riders (<c>Up</c>). One going round a bull wheel
    /// is at that end and on neither way; a cabin waiting at either station is not on its way up.
    /// </summary>
    public static (float S, bool OnSide, bool Up) Carrier(RopewayLine line, int i, double time)
    {
        var p = line.Profile;
        double phase = Phase(line, i, time), q = p.Where(phase).Q;
        if (line.Shuttle)
            return ((float)(q <= p.Length ? q : 2 * p.Length - q), i == 1, phase < p.RideTime);
        if (q <= p.Length) return ((float)q, false, true);
        if (q <= p.Length + p.Turn) return ((float)p.Length, true, false);
        return ((float)Math.Max(0, 2 * p.Length + p.Turn - q), true, false);
    }

    /// <summary>
    /// Carrier <paramref name="i"/> as a point, and the flat way it faces (east, north). The return side and the second
    /// track run to the left of the way up. A loop's carrier faces its travel, round the bull wheels too; a cable car's
    /// cabin always faces up its track.
    /// </summary>
    public static (double E, double N, float Alt, float DirE, float DirN, bool Up) Place(RopewayLine line, int i, double time)
    {
        var p = line.Profile;
        double q = line.Shuttle ? 0 : p.Where(Phase(line, i, time)).Q;
        bool top = q > p.Length && q < p.Length + p.Turn, bottom = q > 2 * p.Length + p.Turn;
        if (!line.Shuttle && (top || bottom))
        {
            // half a circle past the end, from one side to the other
            var (e0, n0, alt0, fe, fn) = line.At(top ? line.Length : 0f);
            double a = Math.PI * (top ? q - p.Length : q - 2 * p.Length - p.Turn) / p.Turn;
            double r = line.Side / 2, cos = Math.Cos(a) * (top ? 1 : -1), sin = Math.Sin(a) * (top ? 1 : -1);
            double left = r * (1 - cos), past = r * sin;
            return (e0 + fe * past - fn * left, n0 + fn * past + fe * left, alt0,
                (float)(fe * cos - fn * sin), (float)(fn * cos + fe * sin), false);
        }
        var (s, side, up) = Carrier(line, i, time);
        var (e, n, _, de, dn) = line.At(s);
        if (side) { e -= dn * line.Side; n += de * line.Side; }
        bool faceUp = up || line.Shuttle;
        return (e, n, line.Rail(s), faceUp ? de : -de, faceUp ? dn : -dn, up);
    }

    /// <summary>Seconds of the lift's time until carrier <paramref name="i"/> leaves the bottom end: 0 while it is on its way up.</summary>
    public static double UntilDeparture(RopewayLine line, int i, double time)
    {
        double phase = Phase(line, i, time);
        return phase <= line.Profile.RideTime ? 0 : line.Profile.Period - phase;
    }

    /// <summary>The carrier that leaves the bottom end next, and in how many seconds.</summary>
    public static (int Carrier, double Wait) Next(RopewayLine line, double time) => NextAt(line, 0, time);

    /// <summary>
    /// The next carrier to be <paramref name="q"/> m round (<see cref="LiftProfile"/>) and in how many seconds of the lift's
    /// time: a loading line's next chair, what its gates open for.
    /// </summary>
    public static (int Carrier, double Wait) NextAt(RopewayLine line, double q, double time)
    {
        var p = line.Profile;
        double ahead = (p.TimeAt(q) - time) % p.Period;
        if (ahead < 0) ahead += p.Period;
        int i = Math.Min((int)(ahead / p.Interval), p.Count - 1);
        return (i, ahead - i * p.Interval);
    }

    /// <summary>
    /// The lift's time by which whoever is aboard at <paramref name="time"/> has arrived, when a closed lift may stop: half
    /// a round on a loop; on a cable car, once both cabins stand at a station after the trip under way (or the next, when
    /// they stand there now with people already in them).
    /// </summary>
    public static double EmptyBy(RopewayLine line, double time)
    {
        var p = line.Profile;
        double half = p.Period / 2;
        if (!line.Shuttle) return time + half;
        double phase = time % half;
        if (phase < 0) phase += half;
        return time - phase + p.RideTime + 1 + (phase < p.RideTime ? 0 : half);
    }
}
