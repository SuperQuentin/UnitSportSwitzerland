namespace UnitSport.Terrain.Format;

// Plain C#, no Godot: read by the game's clock (World/LocalHours) and by the rules profile's table.

/// <summary>When a zone's summer time runs.</summary>
public enum DstRule : byte
{
    /// <summary>No summer time.</summary>
    None,
    /// <summary>
    /// The EU's (Directive 2000/84/EC; Switzerland since 1981): from the last Sunday of March to the last Sunday of
    /// October, changing at 01:00 UTC both ways.
    /// </summary>
    European,
    /// <summary>
    /// The United States' and Canada's since 2007 (Ontario's Time Act, R.S.O. 1990 c. T.9): from the second Sunday of
    /// March at 02:00 standard time to the first Sunday of November at 02:00 summer time, local both ways.
    /// </summary>
    NorthAmerican,
}

/// <summary>
/// A civil time zone as a rule (#2216): its IANA name, its standard offset and its summer-time rule. Computed here, not
/// through <see cref="TimeZoneInfo"/>: on Windows an IANA name is found only through ICU, and a .NET with invariant
/// globalisation (a trimmed or phone export) finds none (<c>TimeZoneNotFoundException</c>), so every host and peer
/// gets the same hour from these rules. The rules hold for the years the game plays in (from 2007); the unit tests
/// compare them with the host's zone database where it has one.
/// </summary>
/// <param name="Iana">The IANA name (<c>Europe/Zurich</c>, <c>America/Toronto</c>).</param>
/// <param name="Place">The word a clock face says (<c>Swiss</c>, <c>Toronto</c>): "21:30 Toronto time".</param>
/// <param name="StandardMinutes">The standard offset from UTC, minutes (60, -300).</param>
/// <param name="Dst">The summer-time rule; summer time is an hour ahead of standard.</param>
/// <param name="StandardAbbrev">The standard time's abbreviation (CET, EST).</param>
/// <param name="SummerAbbrev">The summer time's (CEST, EDT).</param>
public sealed record CivilZone(string Iana, string Place, int StandardMinutes, DstRule Dst, string StandardAbbrev, string SummerAbbrev)
{
    public static readonly CivilZone Zurich = new("Europe/Zurich", "Swiss", 60, DstRule.European, "CET", "CEST");
    public static readonly CivilZone Toronto = new("America/Toronto", "Toronto", -300, DstRule.NorthAmerican, "EST", "EDT");

    /// <summary>Summer time is on at this UTC instant.</summary>
    public bool InSummerTime(DateTime utc)
    {
        switch (Dst)
        {
            case DstRule.European:
                return utc >= LastSunday(utc.Year, 3).AddHours(1) && utc < LastSunday(utc.Year, 10).AddHours(1);
            case DstRule.NorthAmerican:
            {
                // 02:00 local standard time, 02:00 local summer time
                var start = NthSunday(utc.Year, 3, 2).AddHours(2).AddMinutes(-StandardMinutes);
                var end = NthSunday(utc.Year, 11, 1).AddHours(2).AddMinutes(-(StandardMinutes + 60));
                return utc >= start && utc < end;
            }
            default:
                return false;
        }
    }

    /// <summary>The offset from UTC at this UTC instant, minutes.</summary>
    public int OffsetMinutes(DateTime utc) => StandardMinutes + (InSummerTime(utc) ? 60 : 0);

    /// <summary>The offset from UTC at this UTC instant, hours.</summary>
    public double OffsetHours(DateTime utc) => OffsetMinutes(utc) / 60.0;

    /// <summary>The abbreviation in force at this UTC instant (EST or EDT).</summary>
    public string Abbrev(DateTime utc) => InSummerTime(utc) ? SummerAbbrev : StandardAbbrev;

    /// <summary>This zone's wall clock at a UTC instant.</summary>
    public DateTime ToLocal(DateTime utc) => DateTime.SpecifyKind(utc.AddMinutes(OffsetMinutes(utc)), DateTimeKind.Unspecified);

    /// <summary>
    /// The UTC instant of <paramref name="hour"/> (0..24, this zone's wall clock) on <paramref name="date"/>. An hour the
    /// spring change skips is read as standard time (02:30 becomes 03:30 summer time); an hour the autumn change repeats
    /// is its first, summer-time, occurrence.
    /// </summary>
    public DateTime ToUtc(DateOnly date, double hour)
    {
        var wall = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(hour);
        if (Dst == DstRule.None) return wall.AddMinutes(-StandardMinutes);
        // try summer time first: the instant it gives is in summer time, or it is standard time
        var summer = wall.AddMinutes(-(StandardMinutes + 60));
        return InSummerTime(summer) ? summer : wall.AddMinutes(-StandardMinutes);
    }

    private static DateTime LastSunday(int year, int month)
    {
        var last = new DateTime(year, month, DateTime.DaysInMonth(year, month), 0, 0, 0, DateTimeKind.Utc);
        return last.AddDays(-(int)last.DayOfWeek);
    }

    private static DateTime NthSunday(int year, int month, int n)
    {
        var first = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Utc);
        int toSunday = ((int)DayOfWeek.Sunday - (int)first.DayOfWeek + 7) % 7;
        return first.AddDays(toSunday + 7 * (n - 1));
    }
}
