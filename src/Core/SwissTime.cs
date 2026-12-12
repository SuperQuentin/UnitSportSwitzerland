using System;
using UnitSport.Terrain.Format;

namespace UnitSport.Core;

// Plain C# (linked into the unit tests).

/// <summary>
/// Swiss civil time (<c>Europe/Zurich</c>) to UTC, for the ephemeris (#1430, H6): the game's hour is
/// a clock on a Swiss wall, the sun's place is computed in UTC. CET is UTC+1, CEST UTC+2 from the
/// last Sunday of March to the last Sunday of October, changing at 01:00 UTC both ways (the EU rule
/// Switzerland follows since 1981). The rule is <see cref="CivilZone.Zurich"/>'s, computed rather than
/// through <c>TimeZoneInfo</c>, whose zone database is not on every platform the game exports to (#2216).
/// </summary>
public static class SwissTime
{
    /// <summary>The UTC instant of <paramref name="hour"/> (0..24, local civil time) on <paramref name="date"/>.</summary>
    public static DateTime ToUtc(DateOnly date, double hour) => CivilZone.Zurich.ToUtc(date, hour);

    /// <summary>Hours ahead of UTC at this UTC instant: 2 in summer time, 1 otherwise.</summary>
    public static int Offset(DateTime utc) => CivilZone.Zurich.OffsetMinutes(utc) / 60;

    /// <summary>Summer time is on at this UTC instant.</summary>
    public static bool InSummerTime(DateTime utc) => CivilZone.Zurich.InSummerTime(utc);
}
