using System;
using System.Collections.Generic;
using System.Linq;

namespace UnitSport.Airports.Flights;

// Plain C# (linked into the unit tests and tools/FlightService).

/// <summary>
/// The clock flights follow, as the server states it and every peer holds it: enough to work out "now" and the game mode's sky
/// history from the shared clocks alone. Immutable: a change makes another one.
/// </summary>
/// <param name="PinnedBase">With a pinned date (<c>--date</c>), the UTC instant of simulated second 0; null: the server's real UTC.</param>
/// <param name="Day">The server's date: which side of a summer-time change the sky's hour is read on.</param>
/// <param name="Sky">The sky's clock since the server started, oldest first (<see cref="SkyAnchor"/>).</param>
public sealed record FlightClock(FlightClockMode Mode, DateTime? PinnedBase, DateOnly Day, IReadOnlyList<SkyAnchor> Sky)
{
    /// <summary>A sky set this far, in its own minutes, from where its clock would be was set by someone.</summary>
    private const double Jump = 10;
    private const int MostAnchors = 200;

    public DateTime Now(double serverUnix, double simSeconds) =>
        Mode == FlightClockMode.Game ? GameTimeline.Instant(simSeconds / 60)
        : PinnedBase is { } b ? b.AddSeconds(simSeconds) : DateTime.UnixEpoch.AddSeconds(serverUnix);

    /// <summary>
    /// The clock after a look at the sky: itself while the sky runs as said, else with a new anchor. The days go on being counted,
    /// so a <c>/time set</c> goes to the nearest such hour.
    /// </summary>
    public FlightClock Watch(double simMinutes, double skyHour, double minutesPerDay)
    {
        if (Sky.Count == 0) return this with { Sky = [new SkyAnchor(simMinutes, skyHour * 60, minutesPerDay)] };
        var a = Sky[^1];
        double due = a.Sky + (a.MinutesPerDay > 0 ? (simMinutes - a.Sim) * 1440 / a.MinutesPerDay : 0);
        double off = ((skyHour * 60 - due + 720) % 1440 + 1440) % 1440 - 720;
        if (Math.Abs(off) < Jump && Math.Abs(minutesPerDay - a.MinutesPerDay) < 0.01) return this;
        var l = Sky.Append(new SkyAnchor(simMinutes, due + off, minutesPerDay));
        return this with { Sky = [.. l.Skip(Math.Max(0, Sky.Count + 1 - MostAnchors))] };
    }

    /// <summary>Minutes from the sky's Swiss hour to an airport's wall clock.</summary>
    public double SkyToLocal(Terrain.Format.CivilZone zone)
    {
        var noon = Terrain.Format.CivilZone.Zurich.ToUtc(Day, 12);
        return zone.OffsetMinutes(noon) - Terrain.Format.CivilZone.Zurich.OffsetMinutes(noon);
    }
}
