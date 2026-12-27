using System;
using System.Linq;

namespace UnitSport.Airports.Flights;

// Plain C# (linked into the unit tests).

/// <summary>A departure as its destination has it (#2935): for who is aboard it is one flight, in the books of two airports it is two.</summary>
public static class OnwardFlight
{
    /// <summary>About how fast a flight gets there from lifting off to touching down, m/s, and the minutes it takes besides.</summary>
    private const double Pace = 205, Besides = 9;
    /// <summary>Two books may not agree by more than this, hours.</summary>
    private const double Apart = 4;

    private const string From = " from ";
    /// <summary>The destination's book does not have it.</summary>
    public static bool MadeUp(Flight arrival) => arrival.Id.Contains(From, StringComparison.Ordinal);

    public static double Metres(double lat1, double lon1, double lat2, double lon2)
    {
        double r = Math.PI / 180, a = Math.Pow(Math.Sin((lat2 - lat1) * r / 2), 2) + Math.Cos(lat1 * r) * Math.Cos(lat2 * r) * Math.Pow(Math.Sin((lon2 - lon1) * r / 2), 2);
        return 2 * 6_371_008.8 * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    /// <summary>When a departure touches down elsewhere, by the distance.</summary>
    public static DateTime Lands(Flight departure, AirportInfo home) =>
        departure.Runway.AddMinutes(Besides).AddSeconds(Metres(home.Lat, home.Lon, departure.Other.Lat, departure.Other.Lon) / Pace);

    /// <summary>
    /// The arrival a departure is at the airport it goes to: that airport's own of the same callsign from there, else one made up, with no
    /// stand yet. The same on every peer.
    /// </summary>
    /// <param name="there">The destination's book, null while it has none.</param>
    /// <param name="belts">Its reclaim belts.</param>
    public static Flight Arrival(Flight departure, AirportInfo home, AirportInfo at, FlightPlanBook? there, int belts)
    {
        var lands = Lands(departure, home);
        var its = there?.Between(lands.AddHours(-Apart), lands.AddHours(Apart))
            .Where(f => f is { Arrives: true, Cancelled: false } && f.Callsign == departure.Callsign && f.Other.Icao == home.Icao)
            .MinBy(f => Math.Abs((f.Runway - lands).TotalMinutes));
        // (what flies is what left: two books may have made up different types)
        if (its != null) return its with { Aircraft = departure.Aircraft, Airline = departure.Airline };
        const int taxi = 7;
        var blocks = lands.AddMinutes(taxi);
        return departure with
        {
            Id = at.Icao + From + departure.Id, Direction = FlightDirection.Arrival, Other = home, Border = FlightRules.Border(at.Country, home.Country),
            Scheduled = blocks, Blocks = blocks, Taxi = taxi, LocalScheduled = TimeOnly.FromDateTime(blocks), Cancelled = false, Turn = null,
            Stand = null, Gate = null, FirstDesk = 0, Desks = 0, Belt = belts > 0 ? 1 + FlightRules.Hash(departure.Callsign) % belts : 0,
        };
    }
}
