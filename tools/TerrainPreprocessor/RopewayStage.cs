using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// <c>--ropeways</c> (#3383): every lift of Switzerland for people, as the game builds its stations: swissTLM3D's line (its ends
/// are the game's own, so each is found again exactly), what OpenStreetMap says of it, the ground under each end and whether the
/// station there is a closed hall. Written to <c>ropeways.json.gz</c>, which the game embeds, with a survey of every one of them.
/// <para>
/// <c>TerrainPreprocessor --ropeways src/World/Ropeways/ropeways.json.gz --osm switzerland.osm.pbf --tlm swisstlm3d.gpkg
/// --survey ropeways.csv [--ground-cache heights.tsv]</c>. The ground comes from swisstopo's public profile service
/// (swissALTI3D), kept in the cache file so that a second run asks for nothing.
/// </para>
/// </summary>
public static class RopewayStage
{
    /// <summary>A line and an aerialway are one lift when both their ends lie this near, m (<see cref="RopewayInfoIndex.Match"/>).</summary>
    private const double Reach = 60;
    /// <summary>A footprint this near an end is that station's, m.</summary>
    private const double StationReach = 3;

    public static bool Wants(IReadOnlyList<string> args) => args.Contains("--ropeways");

    /// <summary>One line of swissTLM3D, bottom first, its features joined.</summary>
    private sealed class Line
    {
        public required string Class;
        public required List<(double E, double N, double Z)> P;
        public bool Service, Disused;
        public double[] Arc = [];
        public double Length => Arc[^1];
        public RopewayInfo? Osm;
        /// <summary>How it was found in OSM: its own aerialway, several in a row, or none.</summary>
        public string Found = "none";
        public readonly Station[] Ends = [new(), new()];
        public int Twins;
        /// <summary>Between the two cables where the map draws both, m; whether people stand between a cable car's tracks.</summary>
        public double Gap;
        public bool Island;
        /// <summary>The one track people reach (0 right, 1 left), where neither the outside of both nor the middle has room.</summary>
        public int? Only;

        public void Measure()
        {
            if (P[^1].Z < P[0].Z) P.Reverse();
            Arc = new double[P.Count];
            for (int i = 1; i < P.Count; i++) Arc[i] = Arc[i - 1] + Flat(P[i - 1], P[i]);
        }

        public (double E, double N, double Z) End(int end) => end == 0 ? P[0] : P[^1];

        /// <summary>The flat way up the line at an end.</summary>
        public (double E, double N) Way(int end)
        {
            var (a, b) = end == 0 ? (P[0], P[1]) : (P[^2], P[^1]);
            double d = Math.Max(1e-6, Flat(a, b));
            return ((b.E - a.E) / d, (b.N - a.N) / d);
        }
    }

    private sealed class Station
    {
        public string Building = "";
        public double Off = double.NaN, Long, Wide;
        public bool Closed;
        public double Ground = double.NaN, Fall = double.NaN;
        /// <summary>The cable on a mast out of the station, NaN without one, and the least a carrier then has under it on its way in, m.</summary>
        public double Mast = double.NaN, Clear = double.NaN;
        /// <summary>To the nearest end of another lift, m.</summary>
        public double Other = double.NaN;
        /// <summary>How far past the end people may stand between the tracks of an <see cref="Line.Island"/>, NaN: far enough.</summary>
        public double Room = double.NaN;
    }

    private static double Flat((double E, double N, double Z) a, (double E, double N, double Z) b) => Dist(a.E, a.N, b.E, b.N);
    private static double Dist(double ea, double na, double eb, double nb) => Math.Sqrt((ea - eb) * (ea - eb) + (na - nb) * (na - nb));

    public static int Run(IReadOnlyList<string> args)
    {
        string? Arg(string name) => args.Contains(name) && args.ToList().IndexOf(name) + 1 is var i && i < args.Count ? args[i] : null;
        if (Arg("--ropeways") is not { } outFile || Arg("--osm") is not { } pbf || Arg("--tlm") is not { } tlm)
        {
            Console.Error.WriteLine("--ropeways <ropeways.json.gz> requires --osm <switzerland.osm.pbf> --tlm <swisstlm3d.gpkg> [--survey file.csv] [--ground-cache file.tsv]");
            return 2;
        }
        var sw = Stopwatch.StartNew();
        int jobs = Math.Clamp(Environment.ProcessorCount / 4, 1, 8);
        using var conn = GeoPackageReader.Open(tlm);
        var lines = Read(conn);
        Console.WriteLine($"ropeways: {lines.Count} lines in swissTLM3D ({sw.Elapsed.TotalSeconds:F0} s)");
        var osm = PisteStage.LoadAerialways(pbf, jobs, (45.7, 47.9, 5.8, 10.6), GeoInput.NoGround);
        Console.WriteLine($"ropeways: {osm.Count} aerialways in OSM ({sw.Elapsed.TotalSeconds:F0} s)");
        foreach (var line in lines) Find(line, osm);
        lines = Untwinned(lines);
        foreach (var line in lines)
            for (int end = 0; end < 2; end++) Building(conn, line, end);
        foreach (var line in lines)
            for (int end = 0; end < 2; end++)
            {
                var at = line.End(end);
                line.Ends[end].Other = lines.Where(o => o != line).SelectMany(o => new[] { o.End(0), o.End(1) }).Min(o => Flat(o, at));
            }
        Console.WriteLine($"ropeways: {lines.Count} lifts, their stations' buildings read ({sw.Elapsed.TotalSeconds:F0} s)");
        Ground(lines, Arg("--ground-cache"));
        Islands(conn, lines);
        Console.WriteLine($"ropeways: the ground at their ends ({sw.Elapsed.TotalSeconds:F0} s)");

        var index = new RopewayInfoIndex { Ropeways = lines.Select(Info).ToList() };
        using (var gz = new GZipStream(File.Create(outFile), CompressionLevel.SmallestSize))
            gz.Write(Encoding.UTF8.GetBytes(index.ToJson()));
        if (Arg("--survey") is { } survey) Survey(lines, survey);
        foreach (var kind in lines.GroupBy(l => TypeOf(l)).OrderByDescending(g => g.Count()))
            Console.WriteLine($"  {kind.Key,-12} {kind.Count(),5}  in OSM {kind.Count(l => l.Osm != null),5}  closed ends {kind.Sum(l => l.Ends.Count(e => e.Closed)),4}  mid-stations {kind.Count(l => l.Osm?.Stations != null),3}");
        Console.WriteLine($"ropeways: {outFile}, {new FileInfo(outFile).Length / 1024} KB ({sw.Elapsed.TotalSeconds:F0} s)");
        return 0;
    }

    // ---- swissTLM3D --------------------------------------------------------------------------

    /// <summary>
    /// The lines for people. Goods ropes (<c>Transportseil</c>) carry nobody, conveyors (<c>Foerderband</c>) and building lifts are no
    /// ropeways. Features of one class that share an end are one line, as the game joins them (<c>RopewayJoin</c>).
    /// </summary>
    private static List<Line> Read(SqliteConnection conn)
    {
        var pieces = new List<Line>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "select objektart, betriebsbahn, ausser_betrieb, geom from tlm_oev_uebrige_bahn where objektart in ('Luftseilbahn', 'Gondelbahn', 'Sesselbahn', 'Skilift') and geom is not null order by rowid";
        using (var r = cmd.ExecuteReader())
            while (r.Read())
                foreach (var part in GeoPackageReader.ParseLines((byte[])r[3]))
                    if (part.Count >= 2)
                        pieces.Add(new Line
                        {
                            Class = r.GetString(0), Service = r[1] as string == "Wahr", Disused = r[2] as string == "Wahr",
                            P = Enumerable.Range(0, part.Count).Select(i => (part.E[i], part.N[i], part.Z[i])).ToList(),
                        });
        var lines = new List<Line>();
        while (pieces.Count > 0)
        {
            var line = pieces[0];
            pieces.RemoveAt(0);
            for (int i = 0; i < pieces.Count; i++)
            {
                var o = pieces[i];
                if (o.Class != line.Class) continue;
                // the piece turned so that it goes on from this line's last point, or leads to its first
                if (Flat(o.P[^1], line.P[^1]) < 0.5 || Flat(o.P[0], line.P[0]) < 0.5) o.P.Reverse();
                if (Flat(o.P[0], line.P[^1]) < 0.5) line.P.AddRange(o.P.Skip(1));
                else if (Flat(o.P[^1], line.P[0]) < 0.5) line.P.InsertRange(0, o.P.SkipLast(1));
                else continue;
                line.Service |= o.Service;
                line.Disused |= o.Disused;
                pieces.RemoveAt(i);
                i = -1;
            }
            line.Measure();
            if (line.Length >= 30) lines.Add(line);
        }
        return lines;
    }

    private static bool Goes(string tlm, string osm) => tlm switch
    {
        "Sesselbahn" => osm is "chair_lift" or "mixed_lift",
        "Skilift" => osm is "drag_lift" or "t-bar" or "j-bar" or "platter" or "rope_tow" or "magic_carpet",
        _ => osm is "cable_car" or "gondola" or "mixed_lift",
    };

    /// <summary>
    /// What OSM says of a line: the aerialway with its two ends (its own family first), or several one after the other along it,
    /// which meet at its mid-stations.
    /// </summary>
    private static void Find(Line line, List<RopewayInfo> osm)
    {
        var (a, b) = (line.P[0], line.P[^1]);
        double Off(RopewayInfo r) => Math.Min(Math.Max(Dist(r.E0, r.N0, a.E, a.N), Dist(r.E1, r.N1, b.E, b.N)), Math.Max(Dist(r.E0, r.N0, b.E, b.N), Dist(r.E1, r.N1, a.E, a.N)));
        var own = osm.Where(r => Off(r) <= Reach).OrderBy(r => Goes(line.Class, r.Type) ? 0 : 1).ThenBy(Off).FirstOrDefault();
        if (own != null)
        {
            line.Osm = Dist(own.E0, own.N0, a.E, a.N) <= Dist(own.E1, own.N1, a.E, a.N) ? own : Turned(own);
            line.Found = Goes(line.Class, own.Type) ? "own" : "own, another kind";
            return;
        }
        var along = new List<(double From, double To, RopewayInfo Info)>();
        foreach (var r in osm.Where(r => Goes(line.Class, r.Type)))
        {
            var (s0, d0) = Along(line, r.E0, r.N0);
            var (s1, d1) = Along(line, r.E1, r.N1);
            if (d0 > 40 || d1 > 40 || Math.Abs(s1 - s0) < 30) continue;
            along.Add(s0 < s1 ? (s0, s1, r) : (s1, s0, Turned(r)));
        }
        along.Sort((x, y) => x.From.CompareTo(y.From));
        var chain = new List<(double From, double To, RopewayInfo Info)>();
        foreach (var part in along)
            if (chain.Count == 0 ? part.From <= Reach : Math.Abs(part.From - chain[^1].To) <= Reach) chain.Add(part);
        if (chain.Count < 2 || chain[^1].To < line.Length - Reach) return;
        line.Found = $"{chain.Count} in a row";
        var infos = chain.Select(c => c.Info).ToList();
        line.Osm = infos[0] with
        {
            Minutes = infos.All(i => i.Minutes > 0) ? infos.Sum(i => i.Minutes) : 0,
            Seats = infos.Max(i => i.Seats),
            Name = string.Join(" - ", infos.Select(i => i.Name).Where(n => n.Length > 0).Distinct()),
            Stations = [.. chain.SelectMany(c => (c.Info.Stations ?? []).Select(s => Math.Round(c.From + s, 1)).Append(c.To)).SkipLast(1).Select(s => (float)Math.Round(s, 1))],
            Pylons = infos.Any(i => i.Pylons != null) ? [.. chain.SelectMany(c => (c.Info.Pylons ?? []).Select(p => (float)Math.Round(c.From + p, 1)))] : null,
        };
    }

    private static RopewayInfo Turned(RopewayInfo r)
    {
        double length = Dist(r.E0, r.N0, r.E1, r.N1);
        float[]? Back(float[]? at) => at?.Select(s => (float)Math.Round(Math.Max(0, length - s), 1)).Reverse().ToArray();
        return r with { E0 = r.E1, N0 = r.N1, E1 = r.E0, N1 = r.N0, Stations = Back(r.Stations), Pylons = Back(r.Pylons) };
    }

    /// <summary>How far along a line the place nearest a point is, and how far off the line the point.</summary>
    private static (double S, double Off) Along(Line line, double e, double n)
    {
        (double S, double Off) best = (0, double.MaxValue);
        for (int i = 1; i < line.P.Count; i++)
        {
            var (a, b) = (line.P[i - 1], line.P[i]);
            double de = b.E - a.E, dn = b.N - a.N, l2 = de * de + dn * dn;
            double t = l2 < 1e-9 ? 0 : Math.Clamp(((e - a.E) * de + (n - a.N) * dn) / l2, 0, 1);
            double off = Dist(e, n, a.E + de * t, a.N + dn * t);
            if (off < best.Off) best = (line.Arc[i - 1] + Math.Sqrt(l2) * t, off);
        }
        return best;
    }

    /// <summary>
    /// One lift drawn as its two cables is one: the first is kept, as <c>RopewayJoin.MergeTwins</c> does. Two lifts OSM tells apart stay.
    /// </summary>
    private static List<Line> Untwinned(List<Line> lines)
    {
        var kept = new List<Line>();
        foreach (var line in lines)
        {
            var twin = kept.FirstOrDefault(k => k.Class == line.Class && k.Osm?.Name == line.Osm?.Name && k.Osm?.Type == line.Osm?.Type
                && Flat(k.P[0], line.P[0]) <= 40 && Flat(k.P[^1], line.P[^1]) <= 40);
            if (twin != null)
            {
                twin.Twins++;
                twin.Gap = Math.Max(twin.Gap, Along(twin, line.P[line.P.Count / 2].E, line.P[line.P.Count / 2].N).Off);
            }
            else kept.Add(line);
        }
        return kept;
    }

    // ---- the stations ------------------------------------------------------------------------

    /// <summary>
    /// The building an end lies in. <b>Closed</b>: a cabin's station inside a building with walls (swissTLM3D maps an open one as
    /// <c>Offenes Gebaeude</c> or <c>Flugdach</c>) that is wide and long enough for its cabins. Chairs and bars go through no hall:
    /// theirs is open, whatever it is mapped as. Not sure means open.
    /// </summary>
    private static void Building(SqliteConnection conn, Line line, int end)
    {
        var at = line.End(end);
        var station = line.Ends[end];
        double best = StationReach;
        using var cmd = GeoPackageReader.BboxQuery(conn, "tlm_bauten_gebaeude_footprint", "geom", ["objektart"], at.E - 5, at.N - 5, at.E + 5, at.N + 5);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            string kind = r.GetString(0);
            if (kind is "Lagertank" or "Hochkamin" or "Kuehlturm" or "Lueftungsschacht" or "Mauer gross") continue;
            foreach (var ring in GeoPackageReader.ParsePolygons((byte[])r[1]))
            {
                double off = Off(ring, at.E, at.N);
                if (off > best) continue;
                best = off;
                var (de, dn) = line.Way(end);
                double lo = double.MaxValue, hi = double.MinValue, left = double.MaxValue, right = double.MinValue;
                for (int i = 0; i < ring.Count; i++)
                {
                    double e = ring.Xyz[i * 3] - at.E, n = ring.Xyz[i * 3 + 1] - at.N, up = e * de + n * dn, across = e * dn - n * de;
                    (lo, hi, left, right) = (Math.Min(lo, up), Math.Max(hi, up), Math.Min(left, across), Math.Max(right, across));
                }
                (station.Building, station.Off, station.Long, station.Wide) = (kind, off, Math.Round(hi - lo, 1), Math.Round(right - left, 1));
                string type = TypeOf(line);
                bool walls = kind is not ("Offenes Gebaeude" or "Flugdach" or "Im Bau") && off <= 0;
                station.Closed = walls && type switch
                {
                    "cable_car" => station.Long >= 8 && station.Wide >= 6,
                    "gondola" or "mixed_lift" => station.Long >= 8 && station.Wide >= 7,
                    // the cover over a chairlift's drive is up to 10 m wide and may be mapped as a building: only what is wider is a hall,
                    // and one is as long as wide: a building across the line or a very large one is another's, the drive beside it in the open
                    "chair_lift" => station.Long is >= ChairHall and <= 50 && station.Wide >= ChairHall && station.Long >= 0.9 * station.Wide,
                    _ => false,
                };
            }
        }
    }

    private const double ChairHall = 14;

    /// <summary>Metres from a point to a ring's edge, negative inside it.</summary>
    private static double Off(GeoPackageReader.Ring ring, double e, double n)
    {
        bool inside = false;
        double best = double.MaxValue;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
        {
            double ea = ring.Xyz[j * 3], na = ring.Xyz[j * 3 + 1], eb = ring.Xyz[i * 3], nb = ring.Xyz[i * 3 + 1];
            if ((na > n) != (nb > n) && e < (eb - ea) * (n - na) / (nb - na) + ea) inside = !inside;
            best = Math.Min(best, ShootingRangeMatcher.PointToSegment(e, n, ea, na, eb, nb));
        }
        return inside ? -best : best;
    }

    // ---- the ground --------------------------------------------------------------------------

    /// <summary>
    /// Where the ground is read at an end, metres up the line and to the right of it: under its platform (<c>LiftStationPlan</c>).
    /// The platform stands on the highest of them, for no ground is dug away in the game: lower ground is met by its foot.
    /// </summary>
    private static (double Up, double Right)[] Probes(Line line)
    {
        double along = TypeOf(line) is "gondola" or "mixed_lift" ? 9 : 5;
        return [(0, 0), (along, 0), (-along, 0), (0, 5), (0, -6), (along, 5), (along, -6), (-along, 5), (-along, -6)];
    }

    private static void Ground(List<Line> lines, string? cache)
    {
        var known = new Dictionary<(long, long), double>();
        static (long, long) Key(double e, double n) => ((long)Math.Round(e * 10), (long)Math.Round(n * 10));
        if (cache != null && File.Exists(cache))
            foreach (var row in File.ReadLines(cache))
            {
                var f = row.Split('\t');
                known[(long.Parse(f[0], CultureInfo.InvariantCulture), long.Parse(f[1], CultureInfo.InvariantCulture))] = double.Parse(f[2], CultureInfo.InvariantCulture);
            }
        (double E, double N) Probe(Line line, int end, (double Up, double Right) p)
        {
            var at = line.End(end);
            var (de, dn) = line.Way(end);
            return (at.E + de * p.Up + dn * p.Right, at.N + dn * p.Up - de * p.Right);
        }
        var asked = (from line in lines from end in new[] { 0, 1 } from p in Probes(line).Select(p => Probe(line, end, p)).Concat(Span(line, end).Select(s => At(line, end, s))) select p).Where(p => !known.ContainsKey(Key(p.E, p.N))).ToList();
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        foreach (var some in asked.Chunk(400))
        {
            string line = "{\"type\":\"LineString\",\"coordinates\":[" + string.Join(",", some.Select(p => FormattableString.Invariant($"[{p.E:F1},{p.N:F1}]"))) + "]}";
            var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["geom"] = line, ["sr"] = "2056", ["nb_points"] = "2", ["distinct_points"] = "true" });
            using var answer = http.PostAsync("https://api3.geo.admin.ch/rest/services/profile.json", form).GetAwaiter().GetResult();
            answer.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(answer.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            foreach (var p in json.RootElement.EnumerateArray())
                known[Key(p.GetProperty("easting").GetDouble(), p.GetProperty("northing").GetDouble())] = p.GetProperty("alts").GetProperty("COMB").GetDouble();
        }
        if (cache != null && asked.Count > 0)
            File.WriteAllLines(cache, known.OrderBy(k => k.Key).Select(k => FormattableString.Invariant($"{k.Key.Item1}\t{k.Key.Item2}\t{k.Value}")));
        foreach (var line in lines)
            for (int end = 0; end < 2; end++)
            {
                var heights = Probes(line).Select(p => Probe(line, end, p)).Select(p => known.GetValueOrDefault(Key(p.E, p.N), double.NaN)).ToArray();
                line.Ends[end].Ground = heights.Max();
                line.Ends[end].Fall = heights.Max() - heights.Min();
            }
        foreach (var line in lines)
            for (int end = 0; end < 2; end++)
                Clear(line, end, Span(line, end).Select(s => At(line, end, s) is var p ? known.GetValueOrDefault(Key(p.E, p.N), double.NaN) : 0).ToArray());
    }

    // ---- the way in and out of a station ---------------------------------------------------------

    /// <summary>A carrier of a type below its grip, its lowest part included, and how far its platform reaches, m; no carrier hangs from a drag lift.</summary>
    private static (double Below, double Cable, float Platform) Carrier(string type) => type switch
    {
        "gondola" or "mixed_lift" => (3.25, 3.4, RopewayCable.GondolaPlatform), "cable_car" => (4.6, 4.7, 0), "chair_lift" => (2.8, 2.8, RopewayCable.ChairPlatform), _ => (0, 0, -1),
    };

    /// <summary>A place on the map at metres from an end along the line.</summary>
    private static (double E, double N) At(Line line, int end, double s)
    {
        double arc = end == 0 ? s : line.Length - s;
        int i = 1;
        while (i < line.P.Count - 1 && line.Arc[i] < arc) i++;
        double t = (arc - line.Arc[i - 1]) / Math.Max(1e-6, line.Arc[i] - line.Arc[i - 1]);
        var (a, b) = (line.P[i - 1], line.P[i]);
        return (a.E + (b.E - a.E) * t, a.N + (b.N - a.N) * t);
    }

    /// <summary>The height of the map's cable at metres from an end.</summary>
    private static double HeightAt(Line line, int end, double s)
    {
        double arc = end == 0 ? s : line.Length - s;
        int i = 1;
        while (i < line.P.Count - 1 && line.Arc[i] < arc) i++;
        return line.P[i - 1].Z + (line.P[i].Z - line.P[i - 1].Z) * (arc - line.Arc[i - 1]) / Math.Max(1e-6, line.Arc[i] - line.Arc[i - 1]);
    }

    /// <summary>What a carrier has under it on its way, and how far past the level part it has it, m.</summary>
    private const double Need = 0.5, Free = 15;

    /// <summary>The next support after a station as the game takes them: metres from the end and height.</summary>
    private static (double S, double Z) Next(Line line, int end)
    {
        for (int k = 1; k < line.P.Count - 1; k++)
        {
            int i = end == 0 ? k : line.P.Count - 1 - k;
            double s = end == 0 ? line.Arc[i] : line.Length - line.Arc[i];
            if (s > RopewayCable.MastAt + 6 && s < line.Length - RopewayCable.MastAt - 6) return (s, line.P[i].Z);
        }
        var (_, above, platform) = Carrier(TypeOf(line));
        double level = platform > 0 ? platform + RopewayCable.Beyond : RopewayCable.CableCarLevel, there = line.Ends[1 - end].Ground;
        return (line.Length - level, double.IsNaN(there) ? line.End(1 - end).Z : there + above);
    }

    /// <summary>Where the ground is asked under the first span, metres from the end: every 10 m, 200 at most.</summary>
    private static double[] Span(Line line, int end)
    {
        if (Carrier(TypeOf(line)).Platform < 0 || line.Length < 4 * RopewayCable.MastAt) return [];
        double to = Math.Min(200, Next(line, end).S);
        return [.. Enumerable.Range(1, 20).Select(k => k * 10.0).Where(s => s <= to)];
    }

    /// <summary>
    /// The cable comes down to what the platform needs. Where that brings a carrier too near the ground past the platform (it leaves at
    /// the floor's height and has half a metre under it <see cref="Free"/> m on), a mast just out of the station holds the cable up,
    /// no higher than it must be nor than the map has it there; what is then still missing, the platform stands higher, up to a metre.
    /// </summary>
    private static void Clear(Line line, int end, double[] ground)
    {
        var station = line.Ends[end];
        var at = Span(line, end);
        if (at.Length == 0 || double.IsNaN(station.Ground)) return;
        var (below, above, platform) = Carrier(TypeOf(line));
        double low = station.Ground + above, under = 0, level = platform > 0 ? platform + RopewayCable.Beyond : RopewayCable.CableCarLevel;
        var next = Next(line, end);
        double Between(double s, double s0, double z0, double s1, double z1) => z0 + (z1 - z0) * (s - s0) / (s1 - s0) - RopewayCable.Sag((float)(s1 - s0), (float)((s - s0) / (s1 - s0)));
        // how much is missing at the worst place, negative; what a carrier has under it anywhere is in under
        double Least(double? mast)
        {
            double least = double.MaxValue;
            under = double.MaxValue;
            for (int i = 0; i < at.Length; i++)
            {
                double s = at[i], z = s <= level ? low : mast is not { } m ? Between(s, level, low, next.S, next.Z) : s < RopewayCable.MastAt ? Between(s, level, low, RopewayCable.MastAt, m) : Between(s, RopewayCable.MastAt, m, next.S, next.Z);
                // on the station's rail, before it has joined the cable
                if (platform > 0 && s < platform + RopewayCable.RailBend)
                {
                    double t = Math.Max(0, (s - platform) / RopewayCable.RailBend);
                    z = low + (z - low) * t * t * (3 - 2 * t);
                }
                if (s <= level || double.IsNaN(ground[i])) continue;
                double has = z - below - ground[i];
                under = Math.Min(under, has);
                least = Math.Min(least, has - Need * Math.Clamp((s - level) / Free, 0, 1));
            }
            return least;
        }
        double best = Least(null);
        station.Clear = under;
        if (best >= 0) return;
        double from = Between(RopewayCable.MastAt, level, low, next.S, next.Z);
        double most = Math.Max(line.End(end).Z + (next.Z - line.End(end).Z) * RopewayCable.MastAt / next.S, HeightAt(line, end, RopewayCable.MastAt));
        for (double m = from + 0.5; m <= Math.Max(most, from + 0.5); m += 0.5)
        {
            double missing = Least(m);
            if (missing > best) (station.Mast, station.Clear, best) = (m, under, missing);
            if (missing >= 0) return;
        }
        double? mast = double.IsNaN(station.Mast) ? null : station.Mast;
        for (double up = 0.1; up < 1.05; up += 0.1)
        {
            low += 0.1;
            if (Least(mast) is var missing && missing <= best) break;   // it is missing further out, where the platform's height changes nothing
            (station.Ground, station.Clear, best) = (station.Ground + 0.1, under, missing);
            if (best >= 0) return;
        }
    }

    // ---- the room beside the tracks ----------------------------------------------------------------

    /// <summary>A place seen from an end: metres to the right of the way up the line, and past the end.</summary>
    private static (double Right, double Past) Seen(Line line, int end, double e, double n)
    {
        var at = line.End(end);
        var (de, dn) = line.Way(end);
        double up = (e - at.E) * de + (n - at.N) * dn;
        return ((e - at.E) * dn - (n - at.N) * de, end == 0 ? -up : up);
    }

    /// <summary>The rectangles of a station as <c>LiftStationPlan</c> lays it out (right, past): the carriers' way, and where people walk.</summary>
    private static List<(double R0, double P0, double R1, double P1)> Laid(Line line, bool people)
    {
        string type = TypeOf(line);
        double side = Math.Max(line.Gap, type == "cable_car" ? 8 : 4.5), half = type == "cable_car" ? 2.2 : type == "chair_lift" ? 2 : 1.05;
        double far = type == "cable_car" ? 2.2 : side / 2 + half;
        var all = new List<(double, double, double, double)> { (-side - half, -12, half, far) };
        if (!people || type != "cable_car") return all;
        if (line.Island) all.Add((-side / 2 - 1.8, far, -side / 2 + 1.8, far + 3.6));
        else all.AddRange([(-side - half - 3, -far, -side - half, far + 3), (half, -far, half + 3, far + 3), (-side - half, far, half, far + 3), (-side - half - 2.7, far + 3, -side - half - 0.3, far + 6)]);
        return all;
    }

    /// <summary>
    /// The cable cars with no room outside their tracks, for a railway or another lift: they are boarded from between the tracks, at both
    /// ends. Of two that stand in each other's way the shorter goes first; the other one only if that was not enough.
    /// </summary>
    private static void Islands(SqliteConnection conn, List<Line> lines)
    {
        const double clear = 2.2;   // from a railway's middle to a person
        var cars = lines.Where(l => TypeOf(l) == "cable_car").OrderBy(l => l.Length).ToList();
        var rails = new Dictionary<(Line, int), List<(double Right, double Past)>>();
        foreach (var line in cars)
            for (int end = 0; end < 2; end++)
            {
                var at = line.End(end);
                var near = rails[(line, end)] = [];
                using var cmd = GeoPackageReader.BboxQuery(conn, "tlm_oev_eisenbahn", ["kunstbaute"], at.E - 40, at.N - 40, at.E + 40, at.N + 40);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    if (r[0] as string == "Tunnel") continue;
                    foreach (var part in GeoPackageReader.ParseLines((byte[])r[1]))
                        for (int i = 1; i < part.Count; i++)
                        {
                            if (Math.Abs(part.Z[i] - line.Ends[end].Ground) > 6) continue;   // over or under the station
                            int n = Math.Max(1, (int)(Dist(part.E[i - 1], part.N[i - 1], part.E[i], part.N[i]) / 0.5));
                            for (int k = 0; k <= n; k++)
                                near.Add(Seen(line, end, part.E[i - 1] + (part.E[i] - part.E[i - 1]) * k / n, part.N[i - 1] + (part.N[i] - part.N[i - 1]) * k / n));
                        }
                }
            }
        bool OnRails(Line line, int end) => Laid(line, true).Skip(1).Any(b => rails[(line, end)].Any(p => p.Right > b.R0 - clear && p.Right < b.R1 + clear && p.Past > b.P0 - clear && p.Past < b.P1 + clear));
        bool InWay(Line line, int end)
        {
            var at = line.End(end);
            var (de, dn) = line.Way(end);
            foreach (var other in lines)
                for (int o = 0; o < 2; o++)
                {
                    if (other == line || Flat(other.End(o), at) > 40) continue;
                    var theirs = Laid(other, true);
                    foreach (var b in Laid(line, true).Skip(1))
                        for (double right = b.R0 + 0.25; right < b.R1; right += 0.5)
                            for (double past = b.P0 + 0.25; past < b.P1; past += 0.5)
                            {
                                double up = end == 0 ? -past : past;
                                var p = Seen(other, o, at.E + de * up + dn * right, at.N + dn * up - de * right);
                                if (theirs.Exists(t => p.Right > t.R0 && p.Right < t.R1 && p.Past > t.P0 && p.Past < t.P1)) return true;
                            }
                }
            return false;
        }
        foreach (var line in cars) line.Island = OnRails(line, 0) || OnRails(line, 1);
        foreach (var line in cars.Where(l => !l.Island)) line.Island = InWay(line, 0) || InWay(line, 1);
        // where another lift's carriers or a railway take the middle too, the one track whose outer side is free at both ends
        bool Free(Line line, int end, (double R0, double P0, double R1, double P1) b, bool rail)
        {
            if (rail && rails[(line, end)].Any(p => p.Right > b.R0 - clear && p.Right < b.R1 + clear && p.Past > b.P0 - clear && p.Past < b.P1 + clear)) return false;
            var at = line.End(end);
            var (de, dn) = line.Way(end);
            foreach (var other in lines)
                for (int o = 0; o < 2; o++)
                {
                    if (other == line || Flat(other.End(o), at) > 40) continue;
                    var way = Laid(other, false)[0];
                    for (double right = b.R0 + 0.25; right < b.R1; right += 0.5)
                        for (double past = b.P0 + 0.25; past < b.P1; past += 0.5)
                        {
                            double up = end == 0 ? -past : past;
                            var p = Seen(other, o, at.E + de * up + dn * right, at.N + dn * up - de * right);
                            if (p.Right > way.R0 && p.Right < way.R1 && p.Past > way.P0 && p.Past < way.P1) return false;
                        }
                }
            return true;
        }
        // how far behind an end people may stand between the tracks: before a railway, before another lift's carriers
        double Room(Line line, int end)
        {
            double middle = -Math.Max(line.Gap, 8) / 2;
            double room = rails[(line, end)].Where(p => p.Past > 0 && Math.Abs(p.Right - middle) < 2.2).Select(p => p.Past - clear).DefaultIfEmpty(99).Min();
            for (double past = 2.3; past < Math.Min(room, 12); past += 0.25)
                if (!Free(line, end, (middle - 1.8, past, middle + 1.8, past + 0.3), false)) return past;
            return room;
        }
        foreach (var line in cars.Where(l => l.Island))
        {
            double side = Math.Max(line.Gap, 8);
            for (int end = 0; end < 2; end++)
                if (Room(line, end) is var room and < 12) line.Ends[end].Room = room;
            // 5.3 m: the platform's end and one step out of it
            if (!(line.Ends[0].Room < 5.3) && !(line.Ends[1].Room < 5.3)) continue;
            // the platform with the ways to it, and the control cabin behind it
            bool Outer(int end, int track)
            {
                double On(double m) => track == 0 ? m : -side - m;
                (double, double, double, double) Box(double from, double p0, double to, double p1) => (Math.Min(On(from), On(to)), p0, Math.Max(On(from), On(to)), p1);
                return Free(line, end, Box(2.2, -2.2, 10.2, 2.2), true) && Free(line, end, Box(2.7, 2.2, 5.1, 4.9), true);
            }
            for (int track = 0; track < 2 && line.Only == null; track++)
                if (Outer(0, track) && Outer(1, track)) line.Only = track;
            if (line.Only == null) Console.WriteLine($"ropeways: no free way to {line.Osm?.Name} at {line.P[0].E:0} {line.P[0].N:0}, left with the platform between its tracks");
            else line.Island = false;
        }
        foreach (var line in cars.Where(l => l.Only != null)) (line.Ends[0].Room, line.Ends[1].Room) = (double.NaN, double.NaN);
        Console.WriteLine($"ropeways: of {cars.Count} cable cars {cars.Count(l => l.Island)} are boarded between their tracks, {cars.Count(l => l.Only != null)} on one track alone");
    }

    // ---- out ---------------------------------------------------------------------------------

    private static string TypeOf(Line line) => line.Osm?.Type ?? line.Class switch
    {
        "Luftseilbahn" => "cable_car", "Gondelbahn" => "gondola", "Sesselbahn" => "chair_lift", _ => "drag_lift",
    };

    private static RopewayInfo Info(Line line)
    {
        static bool? Roof(Station s) => !s.Closed && s.Off <= 0 && s.Building is "Offenes Gebaeude" or "Flugdach" ? true : null;
        static float? Metres(double z) => double.IsNaN(z) ? null : (float)Math.Round(z, 1);
        var (a, b) = (line.P[0], line.P[^1]);
        return (line.Osm ?? new RopewayInfo(0, 0, 0, 0, TypeOf(line), 0, 0, null, "")) with
        {
            E0 = Math.Round(a.E, 1), N0 = Math.Round(a.N, 1), E1 = Math.Round(b.E, 1), N1 = Math.Round(b.N, 1),
            Access = line.Disused ? "disused" : line.Service ? "private" : line.Osm?.Access,
            Ground0 = Metres(line.Ends[0].Ground), Ground1 = Metres(line.Ends[1].Ground),
            Mast0 = Metres(line.Ends[0].Mast), Mast1 = Metres(line.Ends[1].Mast),
            Closed0 = line.Ends[0].Closed ? true : null, Closed1 = line.Ends[1].Closed ? true : null,
            Roof0 = Roof(line.Ends[0]), Roof1 = Roof(line.Ends[1]),
            Island = line.Island ? true : null, Only = line.Only, Room0 = Metres(line.Ends[0].Room), Room1 = Metres(line.Ends[1].Room),
        };
    }

    /// <summary>One row per lift: the acceptance list for its stations. <c>odd</c> says what may need a look.</summary>
    private static void Survey(List<Line> lines, string file)
    {
        var csv = new StringBuilder("e,n,tlm_class,type,name,osm,access,length_m,rise_m,minutes,seats,capacity,detachable,bubble,heating,twins,mid_stations,pylons,vertices");
        foreach (string end in new[] { "bottom", "top" })
            csv.Append($",{end}_station,{end}_building,{end}_long_m,{end}_wide_m,{end}_cable_above_ground_m,{end}_ground_fall_m,{end}_mast_m,{end}_least_under_carrier_m,{end}_next_lift_m");
        csv.AppendLine(",odd");
        foreach (var line in lines.OrderBy(l => l.P[0].E).ThenBy(l => l.P[0].N))
        {
            var info = Info(line);
            var odd = new List<string>();
            if (line.Found is not ("own" or "none")) odd.Add("osm: " + line.Found);
            if (line.Osm == null && line.Class != "Skilift" && !line.Service) odd.Add("not in osm");
            if (line.Osm?.Stations != null) odd.Add("mid-station");
            var cells = new List<string>
            {
                F(info.E0), F(info.N0), line.Class, info.Type, "\"" + info.Name.Replace("\"", "\"\"") + "\"", line.Found.Replace(",", ""), info.Access ?? "",
                F(line.Length), F(line.P[^1].Z - line.P[0].Z), F(info.Minutes), info.Seats.ToString(CultureInfo.InvariantCulture), info.Capacity?.ToString(CultureInfo.InvariantCulture) ?? "",
                info.Detachable?.ToString() ?? "", info.Bubble?.ToString() ?? "", info.Heating?.ToString() ?? "", line.Twins.ToString(CultureInfo.InvariantCulture),
                (info.Stations?.Length ?? 0).ToString(CultureInfo.InvariantCulture), (info.Pylons?.Length ?? 0).ToString(CultureInfo.InvariantCulture), line.P.Count.ToString(CultureInfo.InvariantCulture),
            };
            for (int end = 0; end < 2; end++)
            {
                var s = line.Ends[end];
                double cable = line.End(end).Z - s.Ground;
                string where = end == 0 ? "bottom" : "top";
                if (cable is < 1 or > 12) odd.Add($"{where}: cable {F(cable)} m above the ground");
                if (s.Clear < 0.3) odd.Add($"{where}: only {F(s.Clear)} m under a carrier");
                if (line.Only is { } only && end == 0) odd.Add("boarded on the " + (only == 0 ? "right" : "left") + " track alone");
                if (line.Island && end == 0) odd.Add("boarded between the tracks");
                if (s.Room < 6) odd.Add($"{where}: only {F(s.Room)} m free behind it");
                if (s.Fall > 4) odd.Add($"{where}: steep ground");
                if (s.Other < 15) odd.Add($"{where}: another lift {F(s.Other)} m away");
                if (s.Building == "" && line.Class is "Gondelbahn" or "Luftseilbahn" && s.Building == "") odd.Add($"{where}: no building");
                cells.AddRange([s.Closed ? "closed" : "open", s.Building, F(s.Long), F(s.Wide), F(cable), F(s.Fall), F(s.Mast - s.Ground), F(s.Clear), F(s.Other)]);
            }
            csv.AppendLine(string.Join(",", cells) + ",\"" + string.Join("; ", odd) + "\"");
        }
        File.WriteAllText(file, csv.ToString());
        static string F(double v) => double.IsNaN(v) ? "" : v.ToString("0.#", CultureInfo.InvariantCulture);
    }
}
