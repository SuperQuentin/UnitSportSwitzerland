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

    /// <summary>The part of a step's pitch a moving stair has gone, 0..1.</summary>
    public static float Phase(double clock, float pitch, float speed)
    {
        double p = clock * speed / pitch;
        return (float)(p - Math.Floor(p));
    }
}
