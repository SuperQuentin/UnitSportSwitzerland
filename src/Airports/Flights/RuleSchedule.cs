using System;
using System.Collections.Generic;
using System.Linq;

namespace UnitSport.Airports.Flights;

// Plain C# (linked into the unit tests and tools/FlightService).

/// <summary>Which airlines fly from which home with what, learnt from the recorded weeks: what a rule-made schedule draws from.</summary>
public sealed class RouteCatalog
{
    /// <summary>An airline, its home (the airport it is seen at most) and a type it flies.</summary>
    public sealed record Entry(string Callsign, AirlineInfo Airline, AirportInfo Home, string Type, int Weight);

    public IReadOnlyList<Entry> Entries { get; }

    public RouteCatalog(IEnumerable<FlightPack> packs)
    {
        var seen = new Dictionary<(string Airline, string Airport), int>();
        var types = new Dictionary<(string Airline, string Type), int>();
        var airports = new Dictionary<string, AirportInfo>(StringComparer.Ordinal);
        var airlines = new Dictionary<string, AirlineInfo>(StringComparer.Ordinal);
        foreach (var p in packs)
        {
            foreach (var a in p.Airports.Append(p.Airport)) airports.TryAdd(a.Icao, a);
            foreach (var a in p.Airlines) airlines.TryAdd(a.Icao, a);
            foreach (var r in p.Rows)
            {
                string line = r.Callsign[..3];
                if (FlightRules.IsCargo(line) || r.Other.Length == 0) continue;
                int n = r.Days.Count(d => d is not null);
                seen[(line, r.Other)] = seen.GetValueOrDefault((line, r.Other)) + n;
                // a home carrier is at both ends of all its flights; a visitor's own home outweighs one end here
                seen[(line, p.Airport.Icao)] = seen.GetValueOrDefault((line, p.Airport.Icao)) + n - 1;
                types[(line, r.Type)] = types.GetValueOrDefault((line, r.Type)) + n;
            }
        }
        Entries = [.. types.OrderBy(t => t.Key.Airline, StringComparer.Ordinal).ThenBy(t => t.Key.Type, StringComparer.Ordinal)
            .Where(t => airlines.ContainsKey(FlightRules.Seller(t.Key.Airline)) || airlines.ContainsKey(t.Key.Airline))
            .Select(t =>
            {
                string home = seen.Where(s => s.Key.Airline == t.Key.Airline).OrderByDescending(s => s.Value).ThenBy(s => s.Key.Airport, StringComparer.Ordinal).First().Key.Airport;
                return new Entry(t.Key.Airline, airlines.GetValueOrDefault(FlightRules.Seller(t.Key.Airline)) ?? airlines[t.Key.Airline], airports.GetValueOrDefault(home)!, t.Key.Type, t.Value);
            })
            .Where(e => e.Home != null && AircraftKind.Known(e.Type))];
    }
}

/// <summary>
/// A week's schedule for an airport nobody records (#2581), sized by its stands and its runway: airlines that could come, between
/// their home and here, in the morning, midday and evening waves of any airport. The same airport always gets the same week.
/// </summary>
public static class RuleSchedule
{
    /// <summary>Aircraft a stand sees in a day; the share of a day's arrivals by hour (none at night).</summary>
    private const double PerStand = 4;
    private static readonly int[] Waves = [0, 0, 0, 0, 0, 2, 7, 9, 8, 5, 5, 6, 7, 6, 5, 5, 6, 8, 9, 7, 5, 3, 0, 0];

    public static FlightPack Make(AirportInfo airport, string zone, AirportFacilities site, RouteCatalog catalog)
    {
        var fits = new List<(RouteCatalog.Entry Entry, int Weight)>();
        var largest = site.Stands.Length > 0 ? site.Stands.Max(s => s.Size) : StandSize.C;
        foreach (var e in catalog.Entries)
        {
            var kind = AircraftKind.Of(e.Type);
            double km = Distance(airport, e.Home);
            if (kind.Runway > site.RunwayMetres || kind.Size > largest || km > kind.Range || km < 150 || e.Home.Icao == airport.Icao) continue;
            // near homes send more
            fits.Add((e, Math.Max(1, (int)(e.Weight * 1000 / (500 + km)))));
        }
        int turns = fits.Count == 0 ? 0 : Math.Max(2, (int)Math.Round(site.Stands.Count(s => !s.Cargo) * PerStand));
        var rows = new List<FlightRow>();
        var links = new List<TurnLink>();
        var airports = new Dictionary<string, AirportInfo>(StringComparer.Ordinal);
        var airlines = new Dictionary<string, AirlineInfo>(StringComparer.Ordinal);
        long total = fits.Sum(f => (long)f.Weight);
        int waves = Waves.Sum();
        for (int i = 0; i < turns; i++)
        {
            string seed = $"{airport.Icao}.{i}";
            long pick = FlightRules.Hash(seed + ".line") % total;
            var e = fits[0].Entry;
            foreach (var f in fits) { if (pick < f.Weight) { e = f.Entry; break; } pick -= f.Weight; }
            // turn i's place in the day's waves
            double share = (i + 0.5) / turns * waves;
            int hour = 0;
            while (share >= Waves[hour]) share -= Waves[hour++];
            int arrive = (int)(hour * 60 + share / Waves[hour] * 60) / 5 * 5;
            int leave = Math.Min(1435, (arrive + AircraftKind.Of(e.Type).Turnaround + FlightRules.Hash(seed + ".turn") % 5 * 5 + 9) / 5 * 5);
            int number = 300 + FlightRules.Hash(airport.Icao + e.Callsign) % 600 * 10 % 6000 + i % 50 * 2;
            uint days = 0;
            var on = new DayFlown?[7];
            var off = new DayFlown?[7];
            for (int d = 0; d < 7; d++)
            {
                if (FlightRules.Hash($"{seed}.{d}") % 8 == 0) continue;   // not every flight flies every day
                days |= 1u << d;
                int late = FlightRules.Hash($"{seed}.{d}.late") % 100;
                int delay = late < 60 ? late % 5 - 2 : late < 90 ? late - 58 : (late - 85) * 5;
                on[d] = new DayFlown(delay, null, false);
                off[d] = new DayFlown(Math.Max(0, delay - 5), null, false);
            }
            links.Add(new TurnLink(rows.Count, rows.Count + 1, 0, days));
            rows.Add(new FlightRow(FlightDirection.Arrival, FormattableString.Invariant($"{e.Callsign}{number}"), e.Home.Icao, e.Type, arrive, on));
            rows.Add(new FlightRow(FlightDirection.Departure, FormattableString.Invariant($"{e.Callsign}{number + 1}"), e.Home.Icao, e.Type, leave, off));
            airports[e.Home.Icao] = e.Home;
            airlines[e.Airline.Icao] = e.Airline;
        }
        return new FlightPack(FlightPack.Format, airport, zone, FlightSource.Rules, new DateOnly(2026, 12, 14), 7, null, 5, 10, FlightPack.Odbl,
            [.. airlines.Values], [.. airports.Values], [.. rows.Select(FlightPack.Format1)], [.. links.Select(FlightPack.Format1)]);
    }

    /// <summary>Great-circle distance, km.</summary>
    public static double Distance(AirportInfo a, AirportInfo b)
    {
        const double d = Math.PI / 180;
        double h = Math.Pow(Math.Sin((b.Lat - a.Lat) * d / 2), 2) + Math.Cos(a.Lat * d) * Math.Cos(b.Lat * d) * Math.Pow(Math.Sin((b.Lon - a.Lon) * d / 2), 2);
        return 2 * 6371 * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }
}
