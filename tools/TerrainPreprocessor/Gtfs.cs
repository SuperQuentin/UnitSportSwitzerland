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
    public sealed record Stop(string Id, string Name, double Lat, double Lon, string Parent, string Platform = "", int Didok = 0)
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
        /// <summary>GTFS <c>route_type</c> of its route rows (<c>700</c> bus, <c>900</c> tram, ...); <c>feed_info</c>'s start date (yyyymmdd).</summary>
        public string RouteType = "";
        public int FeedStart;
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
    public static HourResult Hour(LineFeed feed, int date, int hour) => Window(feed, date, hour * 3600, hour * 3600 + 3600);

    /// <summary>
    /// <see cref="Hour"/> over any window of the service day, from <paramref name="from"/> to <paramref name="to"/> seconds
    /// past midnight: a boat line's whole day (#379), its trips' starts past <paramref name="from"/>.
    /// </summary>
    public static HourResult Window(LineFeed feed, int date, int from, int to)
    {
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

    /// <summary>One line of <see cref="ReadMany"/>: its agency (<c>agency_id</c> or name) and <c>route_short_name</c>.</summary>
    public readonly record struct LineKey(string Agency, string ShortName)
    {
        /// <summary><c>agency:number</c>, the agency's id or name before the last colon.</summary>
        public static LineKey Parse(string s)
        {
            int c = s.LastIndexOf(':');
            if (c <= 0 || c == s.Length - 1) throw new FormatException($"a line is agency:number, not {s}");
            return new LineKey(s[..c].Trim(), s[(c + 1)..].Trim());
        }

        public override string ToString() => $"{Agency}:{ShortName}";
    }

    /// <summary>The line <paramref name="shortName"/> of <paramref name="agency"/>: <see cref="ReadMany"/> for one; throws when the feed has none.</summary>
    public static LineFeed Read(string zipPath, string agency, string shortName, Action<string> log) =>
        ReadMany(zipPath, [new LineKey(agency, shortName)], log)[0]
        ?? throw new InvalidDataException($"GTFS: agency {agency} has no line {shortName}");

    /// <summary>
    /// Lines from the feed zip, each by its agency (<c>agency_id</c>, or name) and <c>route_short_name</c>: every route row of
    /// that name (the Swiss feed has one per variant), their trips, those trips' stop times (one streaming pass over
    /// <c>stop_times.txt</c> for all of them), stops, calendar and exceptions; null for a line the feed does not have. The
    /// lines share one stop, calendar and exception table (each holds what any of them uses). <see cref="LineFeed.FeedStart"/>
    /// from <c>feed_info.txt</c>.
    /// </summary>
    public static List<LineFeed?> ReadMany(string zipPath, IReadOnlyList<LineKey> lines, Action<string> log)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        int feedStart = 0;
        foreach (var r in Rows(zip, "feed_info.txt"))
            if (int.TryParse(r.GetValueOrDefault("feed_start_date"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int d)) feedStart = d;
        var agencies = Rows(zip, "agency.txt").Select(r => (Id: r["agency_id"], Name: r["agency_name"])).ToList();
        var feeds = new LineFeed?[lines.Count];
        var stops = new Dictionary<string, Stop>(StringComparer.Ordinal);
        var services = new Dictionary<string, Service>(StringComparer.Ordinal);
        var exceptions = new Dictionary<(string, int), bool>();
        var agencyOf = new string?[lines.Count];
        for (int i = 0; i < lines.Count; i++)
        {
            var a = agencies.FirstOrDefault(x => x.Id == lines[i].Agency || string.Equals(x.Name, lines[i].Agency, StringComparison.OrdinalIgnoreCase));
            if (a.Id is null) { log($"  GTFS: no agency {lines[i].Agency}"); continue; }
            agencyOf[i] = a.Id;
            feeds[i] = new LineFeed { Agency = a.Name, ShortName = lines[i].ShortName, FeedStart = feedStart, Stops = stops, Services = services, Exceptions = exceptions };
        }
        var routeLine = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var r in Rows(zip, "routes.txt"))
            for (int i = 0; i < lines.Count; i++)
            {
                if (feeds[i] is not { } feed || r["agency_id"] != agencyOf[i] || r["route_short_name"] != lines[i].ShortName) continue;
                routeLine[r["route_id"]] = i;
                feed.RouteType = r.GetValueOrDefault("route_type", "");
                if (feed.LongName.Length == 0) feed.LongName = r["route_long_name"];
                if (feed.Colour.Length == 0) feed.Colour = Terrain.Format.TransitColours.Normalise(r.GetValueOrDefault("route_color"));
                if (feed.TextColour.Length == 0) feed.TextColour = Terrain.Format.TransitColours.Normalise(r.GetValueOrDefault("route_text_color"));
            }
        for (int i = 0; i < lines.Count; i++)
            if (feeds[i] is not null && !routeLine.ContainsValue(i)) { log($"  GTFS: {feeds[i]!.Agency} has no line {lines[i].ShortName}"); feeds[i] = null; }
        var tripLine = new Dictionary<string, int>(StringComparer.Ordinal);
        var serviceIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in Rows(zip, "trips.txt"))
            if (routeLine.TryGetValue(r["route_id"], out int i) && feeds[i] is { } feed)
            {
                feed.Trips.Add(new Trip(r["trip_id"], r["route_id"], r["service_id"], r["trip_headsign"], r["direction_id"]));
                tripLine[r["trip_id"]] = i;
                serviceIds.Add(r["service_id"]);
            }
        log($"  GTFS: {string.Join(", ", feeds.OfType<LineFeed>().Select(f => $"{f.ShortName} ({f.Trips.Count:N0} trips)"))}; reading their stop times...");
        var stopIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (trip, f) in Scan(zip, "stop_times.txt", tripLine.Keys.ToHashSet(StringComparer.Ordinal)))
        {
            // trip_id, arrival_time, departure_time, stop_id, stop_sequence
            var st = new StopTime(int.Parse(f["stop_sequence"], CultureInfo.InvariantCulture), Seconds(f["arrival_time"]), Seconds(f["departure_time"]), f["stop_id"]);
            var times = feeds[tripLine[trip]]!.Times;
            if (!times.TryGetValue(trip, out var list)) times[trip] = list = new();
            list.Add(st);
            stopIds.Add(st.Stop);
        }
        foreach (var r in Rows(zip, "stops.txt"))
            if (stopIds.Contains(r["stop_id"]))
                stops[r["stop_id"]] = new Stop(r["stop_id"], r["stop_name"],
                    double.Parse(r["stop_lat"], CultureInfo.InvariantCulture), double.Parse(r["stop_lon"], CultureInfo.InvariantCulture), r["parent_station"], r.GetValueOrDefault("platform_code", ""),
                    int.TryParse(r.GetValueOrDefault("didok", ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out int didok) ? didok : 0);
        foreach (var r in Rows(zip, "calendar.txt"))
            if (serviceIds.Contains(r["service_id"]))
                services[r["service_id"]] = new Service(r["service_id"],
                    new[] { "monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday" }.Select(d => r[d] == "1").ToArray(),
                    int.Parse(r["start_date"], CultureInfo.InvariantCulture), int.Parse(r["end_date"], CultureInfo.InvariantCulture));
        foreach (var (service, f) in Scan(zip, "calendar_dates.txt", serviceIds))
            exceptions[(service, int.Parse(f["date"], CultureInfo.InvariantCulture))] = f["exception_type"] == "1";
        log($"  GTFS: {tripLine.Count:N0} trips, {stopIds.Count} platforms, {services.Count} services, {exceptions.Count:N0} exception days (feed from {feedStart})");
        return feeds.ToList();
    }

    /// <summary>A lines file (<c>docs/data/transit_lines.txt</c>): <c>agency:number</c> per line, <c>#</c> to the end of a line a comment.</summary>
    public static List<Gtfs.LineKey> ReadList(string path) =>
        File.ReadLines(path).Select(l => (l.IndexOf('#') is var h && h >= 0 ? l[..h] : l).Trim()).Where(l => l.Length > 0).Select(Gtfs.LineKey.Parse).ToList();

    /// <summary>
    /// The mode and OSM <c>route</c> value of a GTFS <c>route_type</c>: bus for 700-799 and 3, tram for 900-999 and 0, a boat for
    /// 4, 1000-1099 and 1200, a train for 2 and 100-117 but 116 (rack railways wait for the metre-gauge lines, #76); null for any other.
    /// </summary>
    public static (Terrain.Format.TransitMode Mode, string OsmRoute)? ModeOf(string routeType) =>
        int.TryParse(routeType, NumberStyles.Integer, CultureInfo.InvariantCulture, out int t)
            ? t is 3 or (>= 700 and < 800) ? (Terrain.Format.TransitMode.Bus, "bus")
            : t is 0 or (>= 900 and < 1000) ? (Terrain.Format.TransitMode.Tram, "tram")
            : t is 4 or (>= 1000 and < 1100) or 1200 ? (Terrain.Format.TransitMode.Boat, "ferry")
            : t is 2 or (>= 100 and <= 117 and not 116) ? (Terrain.Format.TransitMode.Train, "train")
            : null
            : null;

    /// <summary>
    /// The pattern with only the stops where <paramref name="keep"/> has a value, its trips' times with them; a trip that loses its
    /// first stop starts at the first one kept (its offsets from there, its start past the hour moved on, within the hour).
    /// </summary>
    public static (HourPattern, List<T>, List<TPlaced?>) KeepStops<T, TPlaced>(HourPattern p, List<T> stops, List<TPlaced?> keep) where TPlaced : struct
    {
        var idx = Enumerable.Range(0, keep.Count).Where(i => keep[i] is not null).ToArray();
        var trips = p.Trips.Select(t =>
        {
            int shift = t.DepartS[idx[0]];
            return t with
            {
                StartS = (t.StartS + shift) % 3600,
                ArriveS = idx.Select(i => i == idx[0] ? 0 : t.ArriveS[i] - shift).ToArray(),
                DepartS = idx.Select(i => t.DepartS[i] - shift).ToArray(),
            };
        }).OrderBy(t => t.StartS).ToList();
        return (p with { Stops = idx.Select(i => p.Stops[i]).ToList(), Trips = trips }, idx.Select(i => stops[i]).ToList(), idx.Select(i => keep[i]).ToList());
    }

    /// <summary>
    /// A representative weekday of a feed starting on <paramref name="feedStart"/> (yyyymmdd): the first Tuesday five weeks
    /// after it, past the Christmas holidays when the Swiss timetable year starts in December; 0 stays 0.
    /// </summary>
    public static int TypicalDate(int feedStart)
    {
        if (feedStart <= 0) return 0;
        var d = DateTime.ParseExact(feedStart.ToString(CultureInfo.InvariantCulture), "yyyyMMdd", CultureInfo.InvariantCulture).AddDays(35);
        while (d.DayOfWeek != DayOfWeek.Tuesday) d = d.AddDays(1);
        return int.Parse(d.ToString("yyyyMMdd", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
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
