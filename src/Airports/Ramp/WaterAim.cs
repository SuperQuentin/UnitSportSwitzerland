using System;

namespace UnitSport.Airports.Ramp;

/// <summary>
/// Where a driven fire engine's water goes (#3163): how far round from ahead (+ the left) and how far out it comes down, in the ten bits its pose has for it.
/// </summary>
public static class WaterAim
{
    /// <summary>The furthest round to either side, rad, and the reach, m: a roof monitor of 6,000 l/min throws some 80 m, without wind.</summary>
    public const float Round = 1.9f, Nearest = 9, Furthest = 72;
    private const int Turns = 63, Reaches = 15;

    public static int Pack(float yaw, float far)
    {
        int turn = (int)MathF.Round((Math.Clamp(yaw, -Round, Round) + Round) / (2 * Round) * (Turns - 1));
        int reach = (int)MathF.Round((Math.Clamp(far, Nearest, Furthest) - Nearest) / (Furthest - Nearest) * Reaches);
        return turn | reach << 6;
    }

    public static (float Yaw, float Far) Of(int aim) => (Math.Min(aim & 63, Turns - 1) / (float)(Turns - 1) * 2 * Round - Round, Nearest + (aim >> 6 & 15) / (float)Reaches * (Furthest - Nearest));
}
