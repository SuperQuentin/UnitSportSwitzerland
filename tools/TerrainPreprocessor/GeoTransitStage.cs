using System.Globalization;
using System.IO.Compression;
using System.Text;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// Timetabled buses for a region built from OSM (#2229, Ontario P7a: London Transit): a GTFS feed's lines into the region's
/// <c>transit_lines.json</c> (<see cref="TransitLineFile"/>, the same file and model as the Swiss <c>--transit</c>).
/// <para>
/// Where the Swiss stage moves an OSM <c>route=bus</c> relation onto swissTLM3D's road lines, a feed with
/// <c>shapes.txt</c> already draws each trip's path: a pattern's route is the shape most of its trips run, as Earth
/// positions, and the game maps it onto the leaves' lanes in plan (<c>Traffic.MapBusLines</c>), as it maps a Swiss route.
/// Each stop is placed on the shape in order (the nearest point past the last stop's), on the side its platform stands.
/// The timetable is <see cref="Gtfs.Hour"/>'s representative weekday hour, unchanged. Heights: the leaves' ground under each
/// point (the game takes a lane only within a few metres of the route's height), the geoid plus <see cref="GroundAboveGeoidM"/>
/// off the leaves.
/// </para>
/// <code>
/// --cube-gtfs --cube-out REGION --gtfs ZIP --agency NAME [--lines 01,02,...] [--date yyyymmdd] [--hour 12]
/// </code>
/// A line leaving the built leaves keeps its longest run of stops on them (at least <see cref="MinStops"/>), the rest cut away with
/// their times (<see cref="Gtfs.KeepStops"/>).
/// </summary>
public static partial class GeoTransitStage
{
    public static bool Wants(IReadOnlyList<string> args) => args.Contains("--cube-gtfs");

    /// <summary>A pattern is kept when at least this many stops in a row lie on the built leaves.</summary>
    public const int MinStops = 5;

    /// <summary>London's ground above the geoid, roughly (240–290 m): a route point's height off the leaves.</summary>
    public const double GroundAboveGeoidM = 260;

    public static int Run(IReadOnlyList<string> args)
    {
        string? region = null, gtfs = null, agency = null, lines = null;
        int date = 0, hour = 12;
        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--cube-gtfs": break;
                case "--cube-out": region = args[++i]; break;
                case "--gtfs": gtfs = args[++i]; break;
                case "--agency": agency = args[++i]; break;
                case "--lines": lines = args[++i]; break;
                case "--date": date = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--hour": hour = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
                default: Console.Error.WriteLine($"--cube-gtfs: unknown option {args[i]}"); return 2;
            }
        }
        if (region == null || gtfs == null || agency == null)
        {
            Console.Error.WriteLine("--cube-gtfs --cube-out REGION --gtfs ZIP --agency NAME [--lines 01,02,...] [--date yyyymmdd] [--hour 12]");
            return 2;
        }
        using var zip = ZipFile.OpenRead(gtfs);
        var shortNames = lines?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList()
            ?? Rows(zip, "routes.txt").Select(r => r["route_short_name"]).Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList();
        var shapeOf = Rows(zip, "trips.txt").ToDictionary(r => r["trip_id"], r => r.GetValueOrDefault("shape_id", ""), StringComparer.Ordinal);
        var shapes = new Dictionary<string, List<(int Seq, double Lat, double Lon)>>(StringComparer.Ordinal);
        foreach (var r in Rows(zip, "shapes.txt"))
        {
            if (!shapes.TryGetValue(r["shape_id"], out var l)) shapes[r["shape_id"]] = l = new();
            l.Add((int.Parse(r["shape_pt_sequence"], CultureInfo.InvariantCulture), double.Parse(r["shape_pt_lat"], CultureInfo.InvariantCulture),
                double.Parse(r["shape_pt_lon"], CultureInfo.InvariantCulture)));
        }
        var heights = new RegionHeights(region);
        int level = heights.Leaves.Count > 0 ? heights.Leaves[0].Level : 14;
        var built = heights.Leaves.ToHashSet();
        bool OnLeaves(double lat, double lon) => built.Contains(CubeKey.FromLatLon(lat, lon, level));
        var tiles = new Dictionary<CubeKey, CubeTile?>();
        // the leaf mesh's ellipsoidal height at a point (bilinear between its lattice vertices), null off the leaves
        double? Ground(double lat, double lon)
        {
            var (f, u, v) = CubeSphere.FromLatLon(lat, lon);
            var leaf = CubeKey.FromFace(f, u, v, level);
            if (!tiles.TryGetValue(leaf, out var t)) tiles[leaf] = t = built.Contains(leaf) ? heights.Read(leaf) : null;
            if (t == null) return null;
            int last = t.Side - 1;
            double x = Math.Clamp((u - leaf.U0) / leaf.Size * last, 0, last), y = Math.Clamp((v - leaf.V0) / leaf.Size * last, 0, last);
            int i = Math.Min((int)x, last - 1), j = Math.Min((int)y, last - 1);
            double fx = x - i, fy = y - j;
            return (t.HeightAt(i, j) * (1 - fx) + t.HeightAt(i + 1, j) * fx) * (1 - fy) + (t.HeightAt(i, j + 1) * (1 - fx) + t.HeightAt(i + 1, j + 1) * fx) * fy;
        }

        if (heights.Leaves.Count > 0)
        {
            var mid = CubeSphere.ToGeodetic(heights.Leaves[0].Face, heights.Leaves[0].U0 + heights.Leaves[0].Size / 2, heights.Leaves[0].V0 + heights.Leaves[0].Size / 2);
            Console.WriteLine($"  ground at a leaf's middle ({mid.LatDeg:F5}, {mid.LonDeg:F5}): {Ground(mid.LatDeg, mid.LonDeg):F2} m ellipsoidal");
        }
        var keys = shortNames.Select(s => new Gtfs.LineKey(agency, s)).ToList();
        var feeds = Gtfs.ReadMany(gtfs, keys, Console.WriteLine);
        var result = new List<TransitLine>();
        for (int k = 0; k < keys.Count; k++)
        {
            if (feeds[k] is not { } feed) continue;
            int day = date > 0 ? date : Gtfs.TypicalDate(feed.FeedStart);
            var hr = Gtfs.Hour(feed, day, hour);
            var line = BuildLine(keys[k], feed, hr, shapeOf, shapes, OnLeaves, $"{Path.GetFileName(gtfs)} {day} {hour:00}:00", out string? why, Console.WriteLine, Ground);
            if (line == null) { Console.WriteLine($"  line {keys[k].ShortName}: left out ({why})"); continue; }
            result.Add(line);
            Console.WriteLine($"  line {line.Number}: {line.Patterns.Count} patterns, {line.Trips.Count} trips in the hour, "
                + string.Join("; ", line.Patterns.Select(p => $"{p.Headsign} {p.Stops.Count} stops {p.LengthM / 1000:F1} km")));
        }
        string path = Path.Combine(region, TransitLineFile.FileName);
        var existing = File.Exists(path) ? TransitLineFile.FromJson(File.ReadAllText(path)) : new TransitLineFile();
        foreach (var l in result) { existing.Lines.RemoveAll(x => x.Id == l.Id); existing.Lines.Add(l); }
        existing.Lines.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        TransitLineFile.Link(existing.Lines);
        existing.Version = TransitLineFile.CurrentVersion;
        existing.Write(path);
        var back = TransitLineFile.FromJson(File.ReadAllText(path));
        bool ok = result.Count > 0 && result.All(l => back.Lines.Any(b => b.Id == l.Id && b.Trips.Count == l.Trips.Count && b.Patterns.Count == l.Patterns.Count));
        Console.WriteLine($"[transit] {result.Count} of {keys.Count} lines, {result.Sum(l => l.Trips.Count)} trips an hour -> {path}; read back {(ok ? "PASS" : "FAIL")}");
        return ok ? 0 : 1;
    }

    /// <summary>One line: each direction's pattern on its trips' shape, the stops on it in order, the hour's trips. Null and why when a pattern cannot be placed.</summary>
    public static TransitLine? BuildLine(Gtfs.LineKey key, Gtfs.LineFeed feed, Gtfs.HourResult hr, IReadOnlyDictionary<string, string> shapeOf,
        IReadOnlyDictionary<string, List<(int Seq, double Lat, double Lon)>> shapes, Func<double, double, bool> onLeaves, string source, out string? why,
        Action<string>? cutLog = null, Func<double, double, double?>? ground = null)
    {
        why = null;
        if (hr.Patterns.Count == 0) { why = "no trip in the hour"; return null; }
        var line = new TransitLine
        {
            Id = $"{Gtfs.Slug(feed.Agency)}-{key.ShortName}", Number = key.ShortName.TrimStart('0') is { Length: > 0 } n ? n : key.ShortName,
            Operator = feed.Agency, Mode = TransitMode.Bus,
            Colour = feed.Colour.Length > 0 ? feed.Colour : TransitColours.Fallback(key.ShortName), TextColour = feed.TextColour,
            Source = $"{source}; route: the feed's shapes",
        };
        if (line.TextColour.Length == 0) line.TextColour = TransitColours.TextOn(line.Colour);
        for (int pi = 0; pi < hr.Patterns.Count; pi++)
        {
            var hp = hr.Patterns[pi];
            // the shape most of the pattern's trips run
            var shapeId = hp.Trips.Select(t => shapeOf.GetValueOrDefault(t.Id, "")).Where(s => s.Length > 0)
                .GroupBy(s => s).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => g.Key).FirstOrDefault();
            if (shapeId == null || !shapes.TryGetValue(shapeId, out var raw) || raw.Count < 2) { why = $"pattern {pi}: no shape"; return null; }
            var shape = raw.OrderBy(p => p.Seq).Select(p => (p.Lat, p.Lon)).ToList();
            var placed = PlaceStops(shape, hp.Stops.Select(s => (s.Lat, s.Lon)).ToList());
            // a stop off the shape or off the leaves is cut, its times with it; a line leaving the region keeps its longest run of
            // stops inside it (as a train does), never a jump across what is not built
            var inside = placed.Select((p, i) => p is { } q && q.OffsetM <= StopReachM && onLeaves(hp.Stops[i].Lat, hp.Stops[i].Lon)).ToList();
            var (runFrom, runLen) = LongestRun(inside);
            var keep = placed.Select((p, i) => i >= runFrom && i < runFrom + runLen ? p : null).ToList();
            if (runLen < MinStops)
            {
                int offShape = placed.Count(p => p is not { } q || q.OffsetM > StopReachM);
                why = $"pattern {pi} to {hp.Headsign}: {runLen} stops in a row on the leaves of {hp.Stops.Count} ({offShape} off the shape)";
                return null;
            }
            if (runLen < hp.Stops.Count) cutLog?.Invoke($"  line {key.ShortName} pattern {pi}: stops {runFrom + 1}-{runFrom + runLen} of {hp.Stops.Count} on the leaves");
            var (p2, _, keep2) = Gtfs.KeepStops(hp, hp.Stops, keep);
            double first = keep2[0]!.Value.AlongM, last = keep2[^1]!.Value.AlongM;
            var route = Cut(shape, first, last);
            var pattern = new TransitPattern { Headsign = p2.Headsign };
            double d = 0;
            for (int i = 0; i < route.Count; i++)
            {
                if (i > 0) d += Metres(route[i - 1], route[i]);
                pattern.Route.Add(new TransitRoutePoint(Ecef(route[i].Lat, route[i].Lon, ground), Math.Round(d, 2)));
            }
            pattern.Spans.Add(new TransitRouteSpan(0, Math.Round(d, 2), TransitMatch.Matched));
            for (int s = 0; s < p2.Stops.Count; s++)
            {
                var q = keep2[s]!.Value;
                pattern.Stops.Add(new TransitStop
                {
                    Id = p2.Stops[s].Place, Name = p2.Stops[s].Name, PlatformId = p2.Stops[s].Id, Platform = p2.Stops[s].Platform,
                    DistanceM = Math.Round(Math.Clamp(q.AlongM - first, 0, d), 2), Side = q.Side,
                    Pos = Ecef(p2.Stops[s].Lat, p2.Stops[s].Lon, ground),
                });
            }
            line.Patterns.Add(pattern);
            foreach (var t in p2.Trips)
                line.Trips.Add(new TransitTrip { Pattern = pi, StartS = t.StartS, ArriveS = t.ArriveS, DepartS = t.DepartS, GtfsTripId = t.Id, Headsign = t.Headsign });
        }
        line.Name = string.Join(" - ", line.Patterns.Select(p => p.Headsign).Reverse());
        line.Trips.Sort((a, b) => a.Pattern != b.Pattern ? a.Pattern.CompareTo(b.Pattern) : a.StartS.CompareTo(b.StartS));
        return line;
    }

    private static EcefPos Ecef(double lat, double lon, Func<double, double, double?>? ground) =>
        new GeoPoint(lat, lon, ground?.Invoke(lat, lon) ?? (Egm2008.Available ? Egm2008.Undulation(lat, lon) : -36) + GroundAboveGeoidM).ToEcef();

    private static IEnumerable<Dictionary<string, string>> Rows(ZipArchive zip, string name)
    {
        var entry = zip.GetEntry(name) ?? throw new InvalidDataException($"GTFS: no {name}");
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8, true, 1 << 20);
        var header = Gtfs.Split(reader.ReadLine() ?? "");
        string? l;
        while ((l = reader.ReadLine()) != null)
        {
            if (l.Length == 0) continue;
            var f = Gtfs.Split(l);
            var row = new Dictionary<string, string>(header.Count, StringComparer.Ordinal);
            for (int i = 0; i < header.Count; i++) row[header[i]] = i < f.Count ? f[i].Trim() : "";
            yield return row;
        }
    }
}
