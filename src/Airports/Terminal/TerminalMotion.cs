namespace UnitSport.Airports.Terminal;

/// <summary>
/// Where a terminal's machines are at a moment of the shared clock: nobody sends anything, and every player, bot and the
/// server ride the same lift. A lift goes up and down by itself, waiting with its doors open on each floor.
/// </summary>
public static class TerminalMotion
{
    /// <summary>Seconds a lift stands with its doors open, and what they take to slide.</summary>
    public const float LiftWait = 9, LiftDoors = 1.6f;
    public const float LiftSpeed = 1.2f;
    /// <summary>Metres a second of an escalator along its slope and of a travelator (EN 115: 0.5, 0.65 on the flat).</summary>
    public const float EscalatorSpeed = 0.5f, TravelatorSpeed = 0.65f;

    /// <summary>Seconds from one floor to the other, doors shut.</summary>
    public static float LiftRide(float rise) => rise / LiftSpeed + 1.5f;
    public static float LiftPeriod(float rise) => 2 * (LiftWait + 2 * LiftDoors + LiftRide(rise));

    /// <summary>A lift's cabin over its lower floor, and how far its doors are open (0..1), the same leaf on the landing it stands at.</summary>
    public static (float Y, float Open) Lift(double clock, float rise, int index)
    {
        float period = LiftPeriod(rise), half = period / 2;
        // the lifts of one building take turns
        double t = (clock + index * 0.37 * period) % period;
        if (t < 0) t += period;
        bool above = t >= half;
        float s = (float)(above ? t - half : t);
        float open = Math.Min(s / LiftDoors, (2 * LiftDoors + LiftWait - s) / LiftDoors);
        if (open >= 0) return (above ? rise : 0, Math.Min(1, open));
        float u = Math.Clamp((s - 2 * LiftDoors - LiftWait) / LiftRide(rise), 0, 1);
        u = u * u * (3 - 2 * u);
        return (rise * (above ? 1 - u : u), 0);
    }

    /// <summary>What a cabin's doors take to slide, seconds, and its speed at the most, metres a second.</summary>
    public const float ShuttleDoors = 1.2f, ShuttleSpeed = 14;

    /// <summary>
    /// Seconds from one departure to the next of a cabin to another building (#2977), and of them those it stands: half a minute for a
    /// building near by, a minute for a far one. Both go into a minute, so the clock's seconds alone say where it is.
    /// </summary>
    public static (int Period, int Stands) Shuttle(TerminalPassage way) => way.Metres > TerminalNorms.FarDock ? (60, 22) : (30, 14);

    /// <summary>
    /// A cabin at a second of the clock: how far its doors are open (0..1), how much of the ride is over (0 while it stands), and the
    /// metres of tunnel gone by. There is one at each end, and they change places: who gets in at one end gets out at the other.
    /// </summary>
    public static (float Open, float Ride, float Gone) Shuttle(double seconds, TerminalPassage way)
    {
        var (period, stands) = Shuttle(way);
        double t = (seconds + way.Offset) % period;
        if (t < 0) t += period;
        if (t < stands) return ((float)Math.Clamp(Math.Min(t, stands - t) / ShuttleDoors, 0, 1), 0, 0);
        double ride = period - stands, u = (t - stands) / ride;
        return (0, (float)u, (float)(ride * ShuttleSpeed * 0.6 * u * u * (3 - 2 * u)));
    }

    /// <summary>The number of the ride a cabin is on, or waits for, at a second of the clock.</summary>
    public static long ShuttleRide(double seconds, TerminalPassage way) => (long)Math.Floor((seconds + way.Offset) / Shuttle(way).Period);

    /// <summary>Milliseconds from its doors being shut to the middle of the ride, where people change places.</summary>
    public static int HalfRide(TerminalPassage way) => Shuttle(way) is var (period, stands) ? (period - stands) * 500 : 0;

    /// <summary>The next time a cabin stands with its doors open and there is this long left to get in, milliseconds counted from any full minute.</summary>
    public static (int Open, int Shut) NextShuttle(int from, TerminalPassage way, int left)
    {
        var (period, stands) = Shuttle(way);
        const int doors = (int)(ShuttleDoors * 1000);
        int p = period * 1000, at = ((from + way.Offset * 1000) % p + p) % p, open = from - at + doors, shut = from - at + stands * 1000 - doors;
        if (shut - Math.Max(from, open) < left) (open, shut) = (open + p, shut + p);
        return (open, shut);
    }

    /// <summary>The part of a step's pitch a moving stair has gone, 0..1.</summary>
    public static float Phase(double clock, float pitch, float speed)
    {
        double p = clock * speed / pitch;
        return (float)(p - Math.Floor(p));
    }
}
