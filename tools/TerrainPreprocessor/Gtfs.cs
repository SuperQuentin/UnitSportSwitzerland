using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// The Swiss static GTFS feed (#2064, opentransportdata.swiss <c>timetable-YYYY-gtfs2020</c>, free, no account): one line's
/// trips, stop times, stops and service days read from the zip as it is (<see cref="Read"/>, streaming: <c>stop_times.txt</c>
/// is 3.7 GB), and one representative hour of it (<see cref="Hour"/>, pure). The feed has no <c>shapes.txt</c> (checked on
/// the 2026-11-25 feed): the route comes from OSM (<see cref="BusRoute"/>). Times are whole minutes in the Swiss feed.
/// </summary>
public static class Gtfs
{
    public sealed record Stop(string Id, string Name, double Lat, double Lon, string Parent, string Platform = "")
    {
        /// <summary>The stop place a platform belongs to (the parent station without GTFS's <c>Parent</c> prefix), else itself.</summary>
        public string Place => Parent.Length == 0 ? Id : Parent.StartsWith("Parent", StringComparison.Ordinal) ? Parent[6..] : Parent;
    }

    public sealed record Trip(string Id, string Route, string Service, string Headsign, string Direction);

    /// <summary>One call at a stop: seconds after midnight of the service day (past 86,400 after midnight).</summary>
    public readonly record struct StopTime(int Seq, int Arrive, int Depart, string Stop);

    /// <summary>A <c>calendar.txt</c> row: the weekdays (Monday first) and the dates (yyyymmdd) it runs between.</summary>
    public sealed record Service(string Id, bool[] Days, int Start, int End);

    /// <summary>One line's part of the feed.</summary>
    public sealed class LineFeed
    {
        public string Agency = "", ShortName = "", LongName = "";
        /// <summary>GTFS <c>route_color</c> / <c>route_text_color</c> when the feed has them (the Swiss feed has neither column), <c>#RRGGBB</c>.</summary>
        public string Colour = "", TextColour = "";
        public List<Trip> Trips = new();
        public Dictionary<string, List<StopTime>> Times = new();
        public Dictionary<string, Stop> Stops = new();
        public Dictionary<string, Service> Services = new();
        /// <summary><c>calendar_dates.txt</c> for the line's services: (service, date) → added (true) or removed.</summary>
        public Dictionary<(string Service, int Date), bool> Exceptions = new();
    }

    // ---- the hour (pure, what the tests exercise) -----------------------------------------------

    /// <summary>Whether <paramref name="service"/> runs on <paramref name="date"/> (yyyymmdd): its exception if any, else its weekday in its range.</summary>
    public static bool Runs(LineFeed feed, string service, int date)
    {
        if (feed.Exceptions.TryGetValue((service, date), out bool added)) return added;
        if (!feed.Services.TryGetValue(service, out var s) || date < s.Start || date > s.End) return false;
        var d = DateTime.ParseExact(date.ToString(CultureInfo.InvariantCulture), "yyyyMMdd", CultureInfo.InvariantCulture);
        return s.Days[((int)d.DayOfWeek + 6) % 7];
    }

    /// <summary><c>HH:MM:SS</c> as seconds; the hour may pass 24.</summary>
    public static int Seconds(string t)
    {
        var p = t.Split(':');
        return int.Parse(p[0], CultureInfo.InvariantCulture) * 3600 + int.Parse(p[1], CultureInfo.InvariantCulture) * 60
            + (p.Length > 2 ? int.Parse(p[2], CultureInfo.InvariantCulture) : 0);
    }

    /// <summary>One direction's pattern in the hour: its stops (the platforms most of its trips use) and its trips.</summary>
    public sealed record HourPattern(string Direction, string Headsign, List<Stop> Stops, List<HourTrip> Trips);

    /// <summary>A trip of the hour: its start past the hour (s) and per stop the arrival and departure after the start.</summary>
    public sealed record HourTrip(string Id, int StartS, int[] ArriveS, int[] DepartS, string Headsign = "");

    /// <summary>The hour: one pattern per direction, and what was left out.</summary>
    public sealed record HourResult(List<HourPattern> Patterns, int TripsRunning, int TripsInHour, int TripsOtherPattern);

    /// <summary>
    /// The trips of the line running on <paramref name="date"/> that leave their first stop within the hour from
    /// <paramref name="hour"/>:00. Per direction (GTFS <c>direction_id</c>) the stop sequence most of them run (by stop
    /// place, so a platform change does not split it) is the pattern; trips running another one (a short turn, a detour)
    /// are left out and counted. Each stop is the platform most of the pattern's trips call at. Directions sorted by id.
    /// </summary>
    public static HourResult Hour(LineFeed feed, int date, int hour)
    {
        int from = hour * 3600, to = from + 3600;
        int running = 0, inHour = 0, other = 0;
        var byDirection = new SortedDictionary<string, List<(Trip Trip, List<StopTime> Times)>>(StringComparer.Ordinal);
        foreach (var trip in feed.Trips)
        {
            if (!Runs(feed, trip.Service, date) || !feed.Times.TryGetValue(trip.Id, out var times) || times.Count < 2) continue;
            running++;
            var sorted = times.OrderBy(t => t.Seq).ToList();
            int start = sorted[0].Depart;
            if (start < from || start >= to) continue;
            inHour++;
            if (!byDirection.TryGetValue(trip.Direction, out var list)) byDirection[trip.Direction] = list = new();
            list.Add((trip, sorted));
        }
        var patterns = new List<HourPattern>();
        foreach (var (dir, trips) in byDirection)
        {
            string Key(List<StopTime> t) => string.Join('|', t.Select(x => feed.Stops.TryGetValue(x.Stop, out var s) ? s.Place : x.Stop));
            var main = trips.GroupBy(t => Key(t.Times)).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).First();
            other += trips.Count - main.Count();
            var chosen = main.OrderBy(t => t.Times[0].Depart).ThenBy(t => t.Trip.Id, StringComparer.Ordinal).ToList();
            int n = chosen[0].Times.Count;
            var stops = new List<Stop>();
            for (int i = 0; i < n; i++)
            {
                string platform = chosen.GroupBy(t => t.Times[i].Stop).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).First().Key;
                stops.Add(feed.Stops.TryGetValue(platform, out var s) ? s : new Stop(platform, platform, double.NaN, double.NaN, ""));
            }
            var hourTrips = chosen.Select(t =>
            {
                int s0 = t.Times[0].Depart;
                return new HourTrip(t.Trip.Id, s0 - from, t.Times.Select(x => x.Arrive - s0).ToArray(), t.Times.Select(x => Math.Max(x.Arrive, x.Depart) - s0).ToArray(),
                    t.Trip.Headsign.Length > 0 ? t.Trip.Headsign : stops[^1].Name);
            }).ToList();
            string headsign = chosen.GroupBy(t => t.Trip.Headsign).OrderByDescending(g => g.Count()).First().Key is { Length: > 0 } h ? h : stops[^1].Name;
            patterns.Add(new HourPattern(dir, headsign, stops, hourTrips));
        }
        return new HourResult(patterns, running, inHour, other);
    }

    /// <summary>An operator's name as an id part: the capitals of its words (<c>Transports Publics Genevois</c> → <c>tpg</c>), lower case.</summary>
    public static string Slug(string name)
    {
        var caps = new string(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => char.IsUpper(w[0])).Select(w => w[0]).ToArray());
        return (caps.Length >= 2 ? caps : new string(name.Where(char.IsLetterOrDigit).Take(8).ToArray())).ToLowerInvariant();
    }

    // ---- reading the zip -------------------------------------------------------------------------

    /// <summary>
    /// The line <paramref name="shortName"/> (<c>route_short_name</c>) of the agency <paramref name="agency"/> (its
    /// <c>agency_id</c>, or its name) from the feed zip: every route row of that name (the Swiss feed has one per variant),
    /// their trips, those trips' stop times (one streaming pass over <c>stop_times.txt</c>), stops, calendar and exceptions.
    /// </summary>
    public static LineFeed Read(string zipPath, string agency, string shortName, Action<string> log)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var feed = new LineFeed { ShortName = shortName };
        string? agencyId = null;
        foreach (var r in Rows(zip, "agency.txt"))
            if (r["agency_id"] == agency || string.Equals(r["agency_name"], agency, StringComparison.OrdinalIgnoreCase))
                (agencyId, feed.Agency) = (r["agency_id"], r["agency_name"]);
        if (agencyId is null) throw new InvalidDataException($"GTFS: no agency {agency}");
        var routes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in Rows(zip, "routes.txt"))
            if (r["agency_id"] == agencyId && r["route_short_name"] == shortName)
            {
                routes.Add(r["route_id"]);
                if (feed.LongName.Length == 0) feed.LongName = r["route_long_name"];
                if (feed.Colour.Length == 0) feed.Colour = Terrain.Format.TransitColours.Normalise(r.GetValueOrDefault("route_color"));
                if (feed.TextColour.Length == 0) feed.TextColour = Terrain.Format.TransitColours.Normalise(r.GetValueOrDefault("route_text_color"));
            }
        if (routes.Count == 0) throw new InvalidDataException($"GTFS: agency {feed.Agency} has no line {shortName}");
        var services = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in Rows(zip, "trips.txt"))
            if (routes.Contains(r["route_id"]))
            {
                feed.Trips.Add(new Trip(r["trip_id"], r["route_id"], r["service_id"], r["trip_headsign"], r["direction_id"]));
                services.Add(r["service_id"]);
            }
        log($"  GTFS: {feed.Agency} line {shortName}: {routes.Count} route rows, {feed.Trips.Count:N0} trips; reading their stop times...");
        var tripIds = feed.Trips.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        var stopIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (trip, f) in Scan(zip, "stop_times.txt", tripIds))
        {
            // trip_id, arrival_time, departure_time, stop_id, stop_sequence
            var st = new StopTime(int.Parse(f["stop_sequence"], CultureInfo.InvariantCulture), Seconds(f["arrival_time"]), Seconds(f["departure_time"]), f["stop_id"]);
            if (!feed.Times.TryGetValue(trip, out var list)) feed.Times[trip] = list = new();
            list.Add(st);
            stopIds.Add(st.Stop);
        }
        foreach (var r in Rows(zip, "stops.txt"))
            if (stopIds.Contains(r["stop_id"]))
                feed.Stops[r["stop_id"]] = new Stop(r["stop_id"], r["stop_name"],
                    double.Parse(r["stop_lat"], CultureInfo.InvariantCulture), double.Parse(r["stop_lon"], CultureInfo.InvariantCulture), r["parent_station"], r.GetValueOrDefault("platform_code", ""));
        foreach (var r in Rows(zip, "calendar.txt"))
            if (services.Contains(r["service_id"]))
                feed.Services[r["service_id"]] = new Service(r["service_id"],
                    new[] { "monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday" }.Select(d => r[d] == "1").ToArray(),
                    int.Parse(r["start_date"], CultureInfo.InvariantCulture), int.Parse(r["end_date"], CultureInfo.InvariantCulture));
        foreach (var (service, f) in Scan(zip, "calendar_dates.txt", services))
            feed.Exceptions[(service, int.Parse(f["date"], CultureInfo.InvariantCulture))] = f["exception_type"] == "1";
        log($"  GTFS: {feed.Times.Values.Sum(l => l.Count):N0} stop times at {feed.Stops.Count} platforms, {feed.Services.Count} services, {feed.Exceptions.Count:N0} exception days");
        return feed;
    }

    /// <summary>Every row of a feed file, by column name.</summary>
    private static IEnumerable<Dictionary<string, string>> Rows(ZipArchive zip, string name)
    {
        var entry = zip.GetEntry(name) ?? throw new InvalidDataException($"GTFS: no {name}");
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8, true, 1 << 20);
        var header = Split(reader.ReadLine() ?? "");
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            if (line.Length == 0) continue;
            var f = Split(line);
            var row = new Dictionary<string, string>(header.Count, StringComparer.Ordinal);
            for (int i = 0; i < header.Count; i++) row[header[i]] = i < f.Count ? f[i] : "";
            yield return row;
        }
    }

    /// <summary>The rows whose first column is in <paramref name="keys"/>, the rest skipped on their first field alone (fast for 3.7 GB).</summary>
    private static IEnumerable<(string Key, Dictionary<string, string> Row)> Scan(ZipArchive zip, string name, HashSet<string> keys)
    {
        var entry = zip.GetEntry(name) ?? throw new InvalidDataException($"GTFS: no {name}");
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8, true, 1 << 20);
        var header = Split(reader.ReadLine() ?? "");
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            var span = line.AsSpan();
            int comma = span.IndexOf(',');
            if (comma < 0) continue;
            var first = span[..comma];
            if (first.Length >= 2 && first[0] == '"' && first[^1] == '"') first = first[1..^1];
            if (!keys.Contains(first.ToString())) continue;
            var f = Split(line);
            var row = new Dictionary<string, string>(header.Count, StringComparer.Ordinal);
            for (int i = 0; i < header.Count; i++) row[header[i]] = i < f.Count ? f[i] : "";
            yield return (f[0], row);
        }
    }

    /// <summary>One CSV line: fields in double quotes may hold commas and doubled quotes.</summary>
    public static List<string> Split(string line)
    {
        var fields = new List<string>();
        var sb = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else sb.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { fields.Add(sb.ToString()); sb.Clear(); }
            else if (c != '﻿') sb.Append(c);
        }
        fields.Add(sb.ToString());
        return fields;
    }
}
