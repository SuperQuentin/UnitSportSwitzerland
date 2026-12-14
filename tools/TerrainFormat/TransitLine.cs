using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnitSport.Terrain.Format;

/// <summary>How a line's vehicles run (#2064): buses on the roads, trams on their tracks (#2070); trolleybuses and trains later (#1107, #2063).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TransitMode>))]
public enum TransitMode : byte
{
    /// <summary>On our roads: the route along TLM road lines.</summary>
    Bus = 0,
    /// <summary>On the tram tracks (#2070): the route along TLM's tram tracks, each the way its trams run (<see cref="TramTracks"/>).</summary>
    Tram = 1,
    /// <summary>
    /// A lake boat (#379, CGN): the route over the water from berth to berth (<see cref="BoatRoute"/>), at the still level. Its
    /// period is the line's own headway (often over an hour), its day <see cref="TransitLine.ServiceFromS"/> to
    /// <see cref="TransitLine.ServiceToS"/>.
    /// </summary>
    Boat = 2,
    /// <summary>
    /// A train (#76): S-Bahn/R, RE and IR lines on the rail network. Its route is a corridor along swissTLM3D's railway axes
    /// (a double track's centre line), not a track: the runtime picks the tracks inside it, each stop's platform by
    /// <see cref="TransitStop.Station"/> and <see cref="TransitStop.Platform"/>. A line crossing the region's edge keeps its stops
    /// inside it (the longest run of them), its trips starting at the first.
    /// </summary>
    Train = 3,
}

/// <summary>
/// One public transport line (#2064): its public number and name, and the timetable of one representative weekday hour,
/// repeated all day with a period of <see cref="PeriodS"/> (the Taktfahrplan, #72). Plain data shared by the build tools
/// (the GTFS step writes it, <see cref="TransitLineFile"/>) and the game (the timetabled bus driver reads it): no Godot.
///
/// <para>
/// A line has one or more <see cref="Patterns"/>: a direction's route along our roads and its stops (the two directions
/// of a town line, a short-turn). Each <see cref="TransitTrip"/> runs one pattern. Places are Earth positions
/// (<see cref="EcefPos"/>, WGS84 metres; <c>GlobalPos.FromEcef</c> in the game), never LV95 metres or tile keys (G2).
/// </para>
/// </summary>
public sealed class TransitLine
{
    /// <summary>A stable id, unique among the region's lines: the operator's short name and the number, e.g. <c>tpg-8</c>.</summary>
    public string Id { get; set; } = "";

    /// <summary>What the line is called on its vehicles and at its stops: the number, e.g. <c>8</c>.</summary>
    public string Number { get; set; } = "";

    /// <summary>The line's long name, typically its two termini (<c>OMS - Veyrier-Tournettes</c>); may be empty.</summary>
    public string Name { get; set; } = "";

    /// <summary>The operator's name (GTFS agency), e.g. <c>Transports publics genevois</c>.</summary>
    public string Operator { get; set; } = "";

    public TransitMode Mode { get; set; } = TransitMode.Bus;

    /// <summary>
    /// A bus line run by trolleybuses (#1107): its OSM route is a <c>route=trolleybus</c> relation, so its buses run only under
    /// the wires RoadGen strings along <c>trolley_wire=yes</c> roads. False for a diesel line and every tram.
    /// </summary>
    public bool Trolleybus { get; set; }

    /// <summary>
    /// The line's colour, <c>#RRGGBB</c> (badges, the debug views): GTFS <c>route_color</c>, else the OSM relation's
    /// <c>colour</c>, else one picked from the number (<see cref="TransitColours.Fallback"/>).
    /// </summary>
    public string Colour { get; set; } = "";

    /// <summary>The number's colour on <see cref="Colour"/>, <c>#RRGGBB</c>: GTFS <c>route_text_color</c>, else black or white, whichever reads.</summary>
    public string TextColour { get; set; } = "";

    /// <summary>
    /// The trips repeat with this period (s): one hour. A trip at <see cref="TransitTrip.StartS"/> also runs StartS + k * PeriodS.
    /// A sparse line (a boat, #379) repeats at its own headway instead, e.g. 5 400 s for a boat every 90 minutes.
    /// </summary>
    public int PeriodS { get; set; } = 3600;

    /// <summary>
    /// The line's service day on the sky's clock (#379), seconds past midnight: its first departure and its last arrival that
    /// day (past 86 400: after midnight). Both 0: not given, the runtime's own hours (a town line's 05:30-00:30).
    /// </summary>
    public int ServiceFromS { get; set; }

    /// <summary>The end of <see cref="ServiceFromS"/>'s day: the last trip's arrival, seconds past midnight.</summary>
    public int ServiceToS { get; set; }

    /// <summary>Where the timetable hour comes from, for a person reading the file (feed, date, hour); not used by the game.</summary>
    public string Source { get; set; } = "";

    public List<TransitPattern> Patterns { get; set; } = new();

    /// <summary>The trips of the one hour, sorted by pattern then start.</summary>
    public List<TransitTrip> Trips { get; set; } = new();
}

/// <summary>
/// One way a line's vehicles run (#2064): the ordered path along our roads from the first stop to the last, and the stops
/// on it. A line's two directions are two patterns.
/// </summary>
public sealed class TransitPattern
{
    /// <summary>What the vehicles show in front, usually the last stop (GTFS <c>trip_headsign</c>).</summary>
    public string Headsign { get; set; } = "";

    /// <summary>The path, first stop to last, in driving order; <see cref="TransitRoutePoint.DistanceM"/> grows from 0 at the first point.</summary>
    public List<TransitRoutePoint> Route { get; set; } = new();

    /// <summary>The stops in the order they are served, their <see cref="TransitStop.DistanceM"/> non-decreasing along <see cref="Route"/>.</summary>
    public List<TransitStop> Stops { get; set; } = new();

    /// <summary>
    /// How well each stretch of the route lies on our roads (#2064, the debug views draw the bad ones red): consecutive,
    /// covering 0..<see cref="LengthM"/>.
    /// </summary>
    public List<TransitRouteSpan> Spans { get; set; } = new();

    /// <summary>The route's length (m): the last point's distance, 0 without a route.</summary>
    [JsonIgnore]
    public double LengthM => Route.Count == 0 ? 0 : Route[^1].DistanceM;

    /// <summary>
    /// The place <paramref name="distanceM"/> along the route (clamped to it), straight between the points, and the
    /// direction of travel there (a unit ECEF vector; zero for a route of one point).
    /// </summary>
    public (EcefPos Pos, EcefPos Forward) PointAt(double distanceM)
    {
        if (Route.Count == 0) return (default, default);
        if (Route.Count == 1) return (Route[0].Pos, default);
        double d = Math.Clamp(distanceM, 0, LengthM);
        // the last point at or before d (binary search on the cumulative distances)
        int lo = 0, hi = Route.Count - 2;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) >> 1;
            if (Route[mid].DistanceM <= d) lo = mid; else hi = mid - 1;
        }
        var a = Route[lo];
        var b = Route[lo + 1];
        double span = b.DistanceM - a.DistanceM;
        double t = span > 1e-9 ? (d - a.DistanceM) / span : 0;
        var delta = b.Pos - a.Pos;
        double len = delta.Length;
        var fwd = len > 1e-9 ? new EcefPos(delta.X / len, delta.Y / len, delta.Z / len) : default;
        return (new EcefPos(a.Pos.X + delta.X * t, a.Pos.Y + delta.Y * t, a.Pos.Z + delta.Z * t), fwd);
    }
}

/// <summary>
/// A point on a pattern's route (#2064): an Earth position at road height (the road's surface, LHN95 converted) and its
/// distance along the route from the first point (m, the sum of the chords before it).
/// </summary>
public readonly record struct TransitRoutePoint(EcefPos Pos, double DistanceM);

/// <summary>How a stretch of a route was found (#2064): on a road line of ours, across a gap in the OSM route, or off every road.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TransitMatch>))]
public enum TransitMatch : byte
{
    /// <summary>Moved onto one of our road lines.</summary>
    Matched = 0,
    /// <summary>Straight across a gap in the OSM route (a way missing from it or the extract): a guess.</summary>
    Bridged = 1,
    /// <summary>The OSM way with no road line of ours beside it: the bus would leave the road.</summary>
    OffRoad = 2,
}

/// <summary>A stretch of a route, <see cref="FromM"/> to <see cref="ToM"/> along it, and how it was found.</summary>
public readonly record struct TransitRouteSpan(double FromM, double ToM, TransitMatch Match);

/// <summary>A line serving a stop (#2064): its id, number and colours, for the stop's badges.</summary>
public readonly record struct TransitStopLine(string Line, string Number, string Colour, string TextColour);

/// <summary>
/// A stop on a pattern (#2064). <see cref="DistanceM"/> is where the vehicle's front stops, along the pattern's route;
/// <see cref="Pos"/> is the stop sign's place (beside the road on <see cref="Side"/>), for a reader that has no route.
/// </summary>
public sealed class TransitStop
{
    /// <summary>The GTFS stop id of the stop place (the parent station's id when the feed has one, e.g. <c>8587387</c>).</summary>
    public string Id { get; set; } = "";

    /// <summary>The stop's public name, e.g. <c>Genève, Plainpalais</c>.</summary>
    public string Name { get; set; } = "";

    /// <summary>
    /// The platform or quay letter (GTFS <c>platform_code</c>, e.g. <c>A</c>); a train's track number (<c>3</c>, <c>70</c>,
    /// <c>3AB</c>); empty when the feed has none.
    /// </summary>
    public string Platform { get; set; } = "";

    /// <summary>
    /// The stop place's ATLAS (DiDok) number (GTFS <c>didok</c>, e.g. 8501120 for Lausanne), the number swissTLM3D and the rail
    /// tiles' stations (<c>RSTN</c>) carry; 0 when the feed has none (#76).
    /// </summary>
    public int Station { get; set; }

    /// <summary>The GTFS id of the platform the buses use (<c>ch:1:sloid:...</c>), beside the stop place's <see cref="Id"/>.</summary>
    public string PlatformId { get; set; } = "";

    /// <summary>
    /// Every line in the file serving this stop place (<see cref="Id"/>), this one included, sorted by number
    /// (<see cref="TransitLineFile.Link"/>).
    /// </summary>
    public List<TransitStopLine> Lines { get; set; } = new();

    /// <summary>OSM's <c>shelter</c> tag on the stop's platform node (<c>highway=bus_stop</c> / <c>public_transport=platform</c>): <c>yes</c>, <c>no</c>, or empty when unknown.</summary>
    public string Shelter { get; set; } = "";

    /// <summary>OSM's <c>bench</c> tag on the same node: <c>yes</c>, <c>no</c>, or empty when unknown.</summary>
    public string Bench { get; set; } = "";

    /// <summary>How busy the stop place is: departures an hour from it, all lines in the file and both ways (<see cref="TransitLineFile.Link"/>).</summary>
    public int DeparturesPerHour { get; set; }

    /// <summary>Where along the pattern's route the vehicle's front stops (m).</summary>
    public double DistanceM { get; set; }

    /// <summary>Which side of the road the stop is on, seen in the direction of travel: +1 right (the usual), -1 left.</summary>
    public int Side { get; set; } = 1;

    /// <summary>The stop sign's place (the platform's, from GTFS <c>stops</c>, when it lies beside the route).</summary>
    public EcefPos Pos { get; set; }
}

/// <summary>
/// One trip of the representative hour (#2064): which pattern it runs, when it leaves its first stop (seconds past the
/// hour, 0..PeriodS), and the arrival and departure at every stop of the pattern as seconds after that start. Offsets may
/// run past the end of the hour: a trip that starts at :55 is still on its way at :10.
/// </summary>
public sealed class TransitTrip
{
    /// <summary>Index into <see cref="TransitLine.Patterns"/>.</summary>
    public int Pattern { get; set; }

    /// <summary>Departure from the first stop, seconds past the hour (0..PeriodS - 1).</summary>
    public int StartS { get; set; }

    /// <summary>Arrival at each stop of the pattern, seconds after <see cref="StartS"/> (0 at the first).</summary>
    public int[] ArriveS { get; set; } = Array.Empty<int>();

    /// <summary>Departure from each stop, seconds after <see cref="StartS"/>; never before the arrival there.</summary>
    public int[] DepartS { get; set; } = Array.Empty<int>();

    /// <summary>Where it goes, for the vehicle's destination sign and the countdowns: GTFS <c>trip_headsign</c>, else its last stop's name.</summary>
    public string Headsign { get; set; } = "";

    /// <summary>The GTFS trip it was taken from, for a person checking it; empty for a made-up trip.</summary>
    public string GtfsTripId { get; set; } = "";

    /// <summary>The start as a whole minute past the hour (rounded down).</summary>
    [JsonIgnore]
    public int StartMinute => StartS / 60;

    /// <summary>Seconds from start to the arrival at the last stop.</summary>
    [JsonIgnore]
    public int DurationS => ArriveS.Length == 0 ? 0 : ArriveS[^1];
}

/// <summary>
/// The timetable's arithmetic on a line (#2064), plain so that every client (and later the server) computes the same
/// schedule from the same clock: which runs of a trip are under way at a moment, and where the timetable puts them.
/// </summary>
public static class TransitSchedule
{
    /// <summary>
    /// The seconds since the start of the run of <paramref name="trip"/> that is (or was last) under way at
    /// <paramref name="secondsOfDay"/> (the timetable clock's seconds, whatever clock the runtime runs it on): in [0, PeriodS). With the trip
    /// longer than the period, an earlier run may also still be under way: add k * PeriodS for it.
    /// </summary>
    public static double SinceStart(TransitLine line, TransitTrip trip, double secondsOfDay)
    {
        double p = line.PeriodS;
        double s = (secondsOfDay - trip.StartS) % p;
        return s < 0 ? s + p : s;
    }

    /// <summary>
    /// Where the timetable puts a trip <paramref name="sinceStartS"/> seconds after its start (m along its pattern's
    /// route): at a stop between its arrival and departure, straight in time between the departure from one stop and the
    /// arrival at the next; at the first stop before 0, at the last after the end. -1 when the pattern has no stops.
    /// </summary>
    public static double ScheduledDistance(TransitPattern pattern, TransitTrip trip, double sinceStartS)
    {
        var stops = pattern.Stops;
        int n = Math.Min(stops.Count, Math.Min(trip.ArriveS.Length, trip.DepartS.Length));
        if (n == 0) return -1;
        if (sinceStartS <= trip.DepartS[0]) return stops[0].DistanceM;
        for (int i = 0; i + 1 < n; i++)
        {
            double dep = trip.DepartS[i], arr = trip.ArriveS[i + 1];
            if (sinceStartS <= arr)
            {
                double t = arr > dep ? (sinceStartS - dep) / (arr - dep) : 1;
                return stops[i].DistanceM + (stops[i + 1].DistanceM - stops[i].DistanceM) * Math.Clamp(t, 0, 1);
            }
            if (sinceStartS <= trip.DepartS[i + 1]) return stops[i + 1].DistanceM;
        }
        return stops[n - 1].DistanceM;
    }

    /// <summary>The index of the next stop the trip has not yet left at <paramref name="sinceStartS"/>, or the stop count past the last departure.</summary>
    public static int NextStop(TransitTrip trip, double sinceStartS)
    {
        for (int i = 0; i < trip.DepartS.Length; i++)
            if (sinceStartS < trip.DepartS[i]) return i;
        return trip.DepartS.Length;
    }
}

/// <summary>
/// The region's transit lines on disk (#2064): <c>transit_lines.json</c> in the chunks folder, beside <c>airports.json</c>.
/// Written by <c>TerrainPreprocessor --transit</c>; Earth positions only, so the LV95 and cube builds write the same file.
/// </summary>
public sealed class TransitLineFile
{
    public const string FileName = "transit_lines.json";

    /// <summary>Bumped on any change a reader must know about.</summary>
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;

    public List<TransitLine> Lines { get; set; } = new();

    private static readonly JsonSerializerOptions Options = new()
    {
        TypeInfoResolver = TerrainJsonContext.Default,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        Converters = { new EcefJson() },
    };

    public string ToJson() => JsonSerializer.Serialize(this, TerrainJson.Info<TransitLineFile>(Options));

    /// <summary>The file's lines; throws on a newer version or a file that does not parse.</summary>
    public static TransitLineFile FromJson(string json)
    {
        var f = JsonSerializer.Deserialize(json, TerrainJson.Info<TransitLineFile>(Options)) ?? new TransitLineFile();
        if (f.Version > CurrentVersion)
            throw new InvalidDataException($"{FileName} version {f.Version}, this build reads up to {CurrentVersion}");
        return f;
    }

    public void Write(string path) => File.WriteAllText(path, ToJson());

    /// <summary>
    /// What is wrong with a line (empty when nothing): a pattern with fewer than two points or stops, distances that go
    /// back, a stop off its route or a side other than ±1, a trip on no pattern, starting outside the period, with a time
    /// per stop missing, a departure before its arrival or a time going back.
    /// </summary>
    /// <summary>
    /// Fills every stop's <see cref="TransitStop.Lines"/> and <see cref="TransitStop.DeparturesPerHour"/> across
    /// <paramref name="lines"/> (by stop place id), and each line's missing colours; run on the whole file before writing it.
    /// </summary>
    public static void Link(List<TransitLine> lines)
    {
        var serving = new Dictionary<string, SortedDictionary<string, TransitStopLine>>(StringComparer.Ordinal);
        var departures = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            if (line.Colour.Length == 0) line.Colour = TransitColours.Fallback(line.Number);
            if (line.TextColour.Length == 0) line.TextColour = TransitColours.TextOn(line.Colour);
            var badge = new TransitStopLine(line.Id, line.Number, line.Colour, line.TextColour);
            foreach (var p in line.Patterns)
                foreach (var s in p.Stops)
                {
                    if (!serving.TryGetValue(s.Id, out var set)) serving[s.Id] = set = new(StringComparer.Ordinal);
                    set[$"{line.Number.PadLeft(6)}|{line.Id}"] = badge;
                }
            double perHour = 3600.0 / Math.Max(1, line.PeriodS);
            foreach (var t in line.Trips)
            {
                if (t.Pattern < 0 || t.Pattern >= line.Patterns.Count) continue;
                var stops = line.Patterns[t.Pattern].Stops;
                // every stop it leaves from: all but the last
                for (int i = 0; i + 1 < stops.Count; i++)
                    departures[stops[i].Id] = departures.GetValueOrDefault(stops[i].Id) + perHour;
            }
        }
        foreach (var line in lines)
            foreach (var p in line.Patterns)
                foreach (var s in p.Stops)
                {
                    s.Lines = serving[s.Id].Values.ToList();
                    s.DeparturesPerHour = (int)Math.Round(departures.GetValueOrDefault(s.Id));
                }
    }

    public static List<string> Validate(TransitLine line)
    {
        var problems = new List<string>();
        if (line.Id.Length == 0) problems.Add("no id");
        if (line.PeriodS <= 0) problems.Add($"period {line.PeriodS} s");
        for (int p = 0; p < line.Patterns.Count; p++)
        {
            var pat = line.Patterns[p];
            if (pat.Route.Count < 2) problems.Add($"pattern {p}: {pat.Route.Count} route points");
            if (pat.Stops.Count < 2) problems.Add($"pattern {p}: {pat.Stops.Count} stops");
            for (int i = 1; i < pat.Route.Count; i++)
                if (pat.Route[i].DistanceM < pat.Route[i - 1].DistanceM) { problems.Add($"pattern {p}: route distance goes back at point {i}"); break; }
            for (int i = 0; i < pat.Spans.Count; i++)
                if (pat.Spans[i].ToM < pat.Spans[i].FromM || (i > 0 && Math.Abs(pat.Spans[i].FromM - pat.Spans[i - 1].ToM) > 0.01))
                { problems.Add($"pattern {p}: spans not consecutive at {i}"); break; }
            for (int s = 0; s < pat.Stops.Count; s++)
            {
                var st = pat.Stops[s];
                if (st.DistanceM < -0.01 || st.DistanceM > pat.LengthM + 0.01) problems.Add($"pattern {p}: stop {s} {st.Name} at {st.DistanceM:F1} m, off the {pat.LengthM:F1} m route");
                if (s > 0 && st.DistanceM < pat.Stops[s - 1].DistanceM) problems.Add($"pattern {p}: stop {s} {st.Name} before the one before it");
                if (st.Side is not (1 or -1)) problems.Add($"pattern {p}: stop {s} side {st.Side}");
            }
        }
        for (int t = 0; t < line.Trips.Count; t++)
        {
            var trip = line.Trips[t];
            if (trip.Pattern < 0 || trip.Pattern >= line.Patterns.Count) { problems.Add($"trip {t}: pattern {trip.Pattern}"); continue; }
            int n = line.Patterns[trip.Pattern].Stops.Count;
            if (trip.StartS < 0 || trip.StartS >= line.PeriodS) problems.Add($"trip {t}: starts at {trip.StartS} s");
            if (trip.ArriveS.Length != n || trip.DepartS.Length != n) { problems.Add($"trip {t}: {trip.ArriveS.Length}/{trip.DepartS.Length} times for {n} stops"); continue; }
            for (int s = 0; s < n; s++)
            {
                if (trip.DepartS[s] < trip.ArriveS[s]) problems.Add($"trip {t}: leaves stop {s} before it arrives");
                if (s > 0 && trip.ArriveS[s] < trip.DepartS[s - 1]) problems.Add($"trip {t}: arrives at stop {s} before it left the one before");
            }
        }
        return problems;
    }

    /// <summary>The lines of <c>transit_lines.json</c> in <paramref name="chunksDir"/>, or an empty list when there is none.</summary>
    public static List<TransitLine> Load(string chunksDir)
    {
        string p = Path.Combine(chunksDir, FileName);
        return File.Exists(p) ? FromJson(File.ReadAllText(p)).Lines : new List<TransitLine>();
    }

    /// <summary>An ECEF point as <c>[x, y, z]</c>, millimetres (3 decimals): a route of 2,000 points stays small.</summary>
    private sealed class EcefJson : JsonConverter<EcefPos>
    {
        public override EcefPos Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
        {
            if (r.TokenType != JsonTokenType.StartArray) throw new JsonException("ECEF point: expected [x, y, z]");
            r.Read(); double x = r.GetDouble();
            r.Read(); double y = r.GetDouble();
            r.Read(); double z = r.GetDouble();
            r.Read();
            if (r.TokenType != JsonTokenType.EndArray) throw new JsonException("ECEF point: expected 3 numbers");
            return new EcefPos(x, y, z);
        }

        public override void Write(Utf8JsonWriter w, EcefPos v, JsonSerializerOptions o)
        {
            w.WriteStartArray();
            w.WriteNumberValue(Math.Round(v.X, 3));
            w.WriteNumberValue(Math.Round(v.Y, 3));
            w.WriteNumberValue(Math.Round(v.Z, 3));
            w.WriteEndArray();
        }
    }
}

/// <summary>Line colours (#2064): a fallback by number, and the text colour that reads on one.</summary>
public static class TransitColours
{
    // saturated, distinct, readable with white or black text
    private static readonly string[] Palette =
        ["#E2001A", "#0069B4", "#009B3A", "#F39200", "#8E3A80", "#00A0C6", "#C8102E", "#6CB33F", "#F5C400", "#7B5BA6", "#E5007D", "#00857C"];

    /// <summary>A colour for a line with none: picked from the number (the same number, the same colour, on every machine).</summary>
    public static string Fallback(string number)
    {
        uint h = 2166136261;
        foreach (char c in number) h = (h ^ c) * 16777619;
        return Palette[h % (uint)Palette.Length];
    }

    /// <summary>Black or white, whichever has the better contrast on <paramref name="hex"/> (<c>#RRGGBB</c>, relative luminance).</summary>
    public static string TextOn(string hex)
    {
        if (Parse(hex) is not var (r, g, b)) return "#FFFFFF";
        static double Lin(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        double l = 0.2126 * Lin(r) + 0.7152 * Lin(g) + 0.0722 * Lin(b);
        return (l + 0.05) / 0.05 > 1.05 / (l + 0.05) ? "#000000" : "#FFFFFF";
    }

    /// <summary>A colour as <c>#RRGGBB</c> from GTFS (<c>RRGGBB</c>) or OSM (<c>#RRGGBB</c>, <c>#RGB</c>); empty when it is neither (a name).</summary>
    public static string Normalise(string? value)
    {
        var v = (value ?? "").Trim().TrimStart('#');
        if (v.Length == 3 && v.All(Uri.IsHexDigit)) v = string.Concat(v.Select(c => new string(c, 2)));
        return v.Length == 6 && v.All(Uri.IsHexDigit) ? "#" + v.ToUpperInvariant() : "";
    }

    private static (double R, double G, double B)? Parse(string hex)
    {
        var v = Normalise(hex);
        if (v.Length == 0) return null;
        int x = Convert.ToInt32(v[1..], 16);
        return (((x >> 16) & 255) / 255.0, ((x >> 8) & 255) / 255.0, (x & 255) / 255.0);
    }
}

/// <summary>
/// Makes a line in code (#2064), for tests and probes: a pattern from a path, its stops by distance, and trips by start
/// and run times. <c>new TransitLineBuilder("t-1", "1").Pattern("B", path).Stop("A", 0).Stop("B", 400).Trip(0, 120, (0, 30), (90, 90)).Build()</c>.
/// </summary>
public sealed class TransitLineBuilder
{
    private readonly TransitLine _line;
    private TransitPattern? _current;

    public TransitLineBuilder(string id, string number, string name = "", TransitMode mode = TransitMode.Bus)
    {
        _line = new TransitLine { Id = id, Number = number, Name = name, Mode = mode };
    }

    /// <summary>Starts a pattern along <paramref name="path"/> (driving order); the cumulative distances are the chords'.</summary>
    public TransitLineBuilder Pattern(string headsign, IEnumerable<EcefPos> path)
    {
        _current = new TransitPattern { Headsign = headsign };
        double d = 0;
        EcefPos? prev = null;
        foreach (var p in path)
        {
            if (prev is { } q) d += q.DistanceTo(p);
            _current.Route.Add(new TransitRoutePoint(p, d));
            prev = p;
        }
        _line.Patterns.Add(_current);
        return this;
    }

    /// <summary>
    /// Starts a pattern along a path given in metres east and north of <paramref name="origin"/> on the ellipsoid there
    /// (a flat local frame: fine for a test line of a few km).
    /// </summary>
    public TransitLineBuilder Pattern(string headsign, Geodetic origin, params (double East, double North)[] path)
    {
        var frame = new EnuFrame(origin);
        return Pattern(headsign, path.Select(p => frame.ToEcef(p.East, 0, -p.North)));
    }

    /// <summary>Adds a stop to the last pattern, <paramref name="distanceM"/> along it; its sign's place is the route's there.</summary>
    public TransitLineBuilder Stop(string name, double distanceM, int side = 1, string id = "")
    {
        var p = _current ?? throw new InvalidOperationException("Stop before Pattern");
        p.Stops.Add(new TransitStop { Id = id.Length > 0 ? id : name, Name = name, DistanceM = distanceM, Side = side, Pos = p.PointAt(distanceM).Pos });
        return this;
    }

    /// <summary>A trip on pattern <paramref name="pattern"/> leaving its first stop at <paramref name="startS"/> past the hour, (arrive, depart) per stop after it.</summary>
    public TransitLineBuilder Trip(int pattern, int startS, params (int Arrive, int Depart)[] times)
    {
        _line.Trips.Add(new TransitTrip
        {
            Pattern = pattern,
            StartS = startS,
            Headsign = _line.Patterns[pattern].Headsign,
            ArriveS = times.Select(t => t.Arrive).ToArray(),
            DepartS = times.Select(t => t.Depart).ToArray(),
        });
        return this;
    }

    /// <summary>
    /// Trips on <paramref name="pattern"/> every <paramref name="intervalS"/> from <paramref name="firstS"/> through the
    /// hour, each stop reached <paramref name="runS"/> after leaving the one before and left <paramref name="dwellS"/> later.
    /// </summary>
    public TransitLineBuilder Every(int pattern, int firstS, int intervalS, int runS, int dwellS = 20)
    {
        int n = _line.Patterns[pattern].Stops.Count;
        var times = new (int, int)[n];
        int t = 0;
        for (int i = 0; i < n; i++)
        {
            int arrive = i == 0 ? 0 : t + runS;
            int depart = i == 0 ? 0 : i == n - 1 ? arrive : arrive + dwellS;
            times[i] = (arrive, depart);
            t = depart;
        }
        for (int s = firstS; s < _line.PeriodS; s += intervalS) Trip(pattern, s, times);
        return this;
    }

    public TransitLine Build()
    {
        foreach (var p in _line.Patterns)
            if (p.Spans.Count == 0 && p.Route.Count > 1) p.Spans.Add(new TransitRouteSpan(0, p.LengthM, TransitMatch.Matched));
        TransitLineFile.Link([_line]);
        _line.Trips.Sort((a, b) => a.Pattern != b.Pattern ? a.Pattern.CompareTo(b.Pattern) : a.StartS.CompareTo(b.StartS));
        return _line;
    }
}
