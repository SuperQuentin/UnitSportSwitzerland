using System;
using UnitSport.Terrain.Format;

namespace UnitSport.Airports.Flights;

// Plain C# (linked into the unit tests and tools/FlightService).

/// <summary>The civil zones an airport's schedule may be in: the rules' own, no host zone database (<see cref="CivilZone"/>).</summary>
public static class FlightZones
{
    public static CivilZone? Find(string iana)
    {
        foreach (var z in new[] { CivilZone.Zurich, CivilZone.Toronto }) if (z.Iana == iana) return z;
        return null;
    }

    /// <summary>The UTC instant of a local wall minute (which may be past midnight, either way) of a day.</summary>
    public static DateTime Utc(CivilZone zone, DateOnly day, int minute)
    {
        int days = (int)Math.Floor(minute / 1440.0);
        // hours in a double lose the last ticks: back to the whole minute
        var t = zone.ToUtc(day.AddDays(days), (minute - days * 1440) / 60.0);
        return new DateTime((t.Ticks + TimeSpan.TicksPerMinute / 2) / TimeSpan.TicksPerMinute * TimeSpan.TicksPerMinute, DateTimeKind.Utc);
    }
}
