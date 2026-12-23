using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace UnitSport.Airports.Flights;

// Plain C# (linked into the unit tests and tools/FlightService).

/// <summary><c>/flights [airport] [arrivals | departures]</c>, as text.</summary>
public static class FlightsText
{
    public const string Usage = "Usage: /flights [airport] [arrivals | departures], e.g. /flights GVA departures.";
    public static readonly string[] Ways = ["arrivals", "departures"];
    private const int Lines = 8;

    /// <summary>The airport word and the way asked for; false when a word is neither.</summary>
    public static bool TryParse(string[] args, Func<string, AirportInfo?> find, out AirportInfo? airport, out FlightDirection? way, out string error)
    {
        airport = null;
        way = null;
        error = "";
        foreach (string a in args)
        {
            string w = a.ToLowerInvariant();
            if (w.Length >= 3 && way is null && "arrivals".StartsWith(w, StringComparison.Ordinal)) way = FlightDirection.Arrival;
            else if (w.Length >= 3 && way is null && "departures".StartsWith(w, StringComparison.Ordinal)) way = FlightDirection.Departure;
            else if (airport is null && find(a) is { } found) airport = found;
            else { error = $"No flights are known for '{a}'. {Usage}"; return false; }
        }
        return true;
    }

    /// <summary>The boards now, one line a flight.</summary>
    public static string[] Reply(FlightPlanBook book, DateTime now, FlightClockMode mode, FlightDirection? way = null)
    {
        var l = new List<string>();
        foreach (var d in new[] { FlightDirection.Arrival, FlightDirection.Departure })
        {
            if (way is { } only && only != d) continue;
            var flights = book.Board(d, now, way is null ? Lines : Lines * 2);
            string source = flights.Count == 0 ? "" : flights[0].Source switch
            {
                FlightSource.Live => "live", FlightSource.Recorded => "a recorded week", _ => "made by rule",
            };
            l.Add($"{book.Airport.City} ({(book.Airport.Iata.Length > 0 ? book.Airport.Iata : book.Airport.Icao)}) {(d == FlightDirection.Arrival ? "arrivals" : "departures")}{(source.Length > 0 ? $" ({source})" : ": none in the next day")}");
            l.AddRange(flights.Select(f => Line(f, now, mode)));
        }
        return [.. l];
    }

    public static string Line(Flight f, DateTime now, FlightClockMode mode)
    {
        var s = new StringBuilder();
        s.Append(f.LocalScheduled.ToString("HH:mm", CultureInfo.InvariantCulture)).Append("  ").Append(f.Number).Append("  ")
            .Append(f.Arrives ? "from " : "to ").Append(f.Other.City).Append("  ").Append(f.Aircraft.Code);
        if (f.Gate != null) s.Append("  gate ").Append(f.Gate);
        else if (f.Stand != null) s.Append("  stand ").Append(f.Stand);
        if (f.Arrives && f.Belt > 0) s.Append("  belt ").Append(f.Belt.ToString(CultureInfo.InvariantCulture));
        var status = f.StatusAt(now);
        var known = f.EstimatedAt(now);
        s.Append("  ").Append(Words(status));
        bool ahead = status < FlightStatus.Departed || status == FlightStatus.Expected;
        if (ahead && known != f.Scheduled)
            s.Append(' ').Append(f.LocalScheduled.Add(known - f.Scheduled).ToString("HH:mm", CultureInfo.InvariantCulture));
        // the sky runs faster than the flights: only the minutes left mean something
        if (mode == FlightClockMode.Game && ahead)
            s.Append(" (in ").Append(Math.Max(0, (int)Math.Ceiling((known - now).TotalMinutes)).ToString(CultureInfo.InvariantCulture)).Append(" min)");
        return s.ToString();
    }

    public static string Words(FlightStatus s) => s switch
    {
        FlightStatus.Scheduled => "on time", FlightStatus.CheckIn => "check-in", FlightStatus.GoToGate => "go to gate", FlightStatus.Boarding => "boarding",
        FlightStatus.FinalCall => "final call", FlightStatus.GateClosed => "gate closed", FlightStatus.Departed => "departed", FlightStatus.Airborne => "airborne",
        FlightStatus.Expected => "expected", FlightStatus.Landed => "landed", FlightStatus.Arrived => "arrived", FlightStatus.Baggage => "baggage", _ => "cancelled",
    };
}
