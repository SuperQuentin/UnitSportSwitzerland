using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using UnitSport.Terrain.Format;
using UnitSport.World.Ropeways;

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
        /// <summary>A small cable car (<see cref="RopewayInfo.Small"/>) by its closed stations' buildings, where nobody noted its places; and one whose closed stations hold no platforms but the one between its tracks.</summary>
        public bool Tight, Between;
        public bool Small => TypeOf(this) == "cable_car" && (Osm?.Seats is > 0 and var seats ? seats <= RopewayLine.SmallSeats : Tight);
        /// <summary>A cable car's tracks apart, m.</summary>
        public double Tracks => Math.Max(Gap, !Small ? 8 : Island ? 6 : 4.5);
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
        /// <summary>The station building beside the end that makes it closed (<see cref="Halls"/>), "" without one.</summary>
        public string Beside = "";
        /// <summary>The map's own end, how far before it a drag lift turns, m, and a point in each shed that goes (<see cref="RopewayInfo.Back0"/>, <see cref="RopewayInfo.Down0"/>).</summary>
        public (double E, double N)? Map;
        public double Back;
        public List<double> Down = [];
        public double Ground = double.NaN, Fall = double.NaN;
        /// <summary>The cable on a mast out of the station, NaN without one, and the least a carrier then has under it on its way in, m.</summary>
        public double Mast = double.NaN, Clear = double.NaN;
        /// <summary>To the nearest end of another lift, m.</summary>
        public double Other = double.NaN;
        /// <summary>How far past the end people may stand between the tracks of an <see cref="Line.Island"/>, NaN: far enough.</summary>
        public double Room = double.NaN;
        /// <summary>The queue's place and length as the ground and the neighbours leave them (<c>LiftStationPlan</c>); the one side of a gondola's station.</summary>
        public int Turn;
        /// <summary>A closed end's hall, its outer faces (right, up the line), and its doors where the usual ones lead nowhere (<see cref="RopewayInfo.Hall0"/>).</summary>
        public LiftRect? Hall;
        public float[]? Doors;
        /// <summary>How far on the carriers go through the rest of the building (<see cref="RopewayInfo.Ahead0"/>).</summary>
        public double Ahead;
        /// <summary>Everywhere along its walls a door leads out and in: for <see cref="Entrances"/>.</summary>
        public List<(LiftWall Wall, float At)> Spots = [];
        /// <summary>Its building is too large to go and leaves no room: the hall is cut out of it all the same, or nobody could use the lift.</summary>
        public bool Forced;
        /// <summary>The control cabin's place (<c>LiftStationPlan.BoothPlaces</c>).</summary>
        public int Booth;
        /// <summary>Which of <see cref="LiftLanding.Places"/> a traveller lands at.</summary>
        public int Land;
        /// <summary>Which of <see cref="LiftLanding.Signs"/> its travel sign stands at.</summary>
        public int Sign;
        public double Lane = double.NaN;
        public int? Side;
        /// <summary>The highest deck of its ways and the highest edge of its platform over the ground, m.</summary>
        public double Deck = double.NaN, Edge = double.NaN;
        /// <summary>What stands round it, as seen from it (right, past): walls that stay, and other lifts' carriers.</summary>
        public List<(double Right, double Past)[]> Walls = [], Others = [];
    }

    private static double Flat((double E, double N, double Z) a, (double E, double N, double Z) b) => Dist(a.E, a.N, b.E, b.N);
    private static double Dist(double ea, double na, double eb, double nb) => Math.Sqrt((ea - eb) * (ea - eb) + (na - nb) * (na - nb));

    public static int Run(IReadOnlyList<string> args)
    {
        string? Arg(string name) => args.Contains(name) && args.ToList().IndexOf(name) + 1 is var i && i < args.Count ? args[i] : null;
        if (Arg("--ropeways") is not { } outFile || Arg("--osm") is not { } pbf || Arg("--tlm") is not { } tlm)
        {
            Console.Error.WriteLine("--ropeways <ropeways.json.gz> requires --osm <switzerland.osm.pbf> --tlm <swisstlm3d.gpkg> [--gwr <data.sqlite>] [--survey file.csv] [--ground-cache file.tsv]");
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
        var gone = Halls(conn, Arg("--gwr"), lines);
        if (Arg("--gwr") == null) Console.WriteLine("ropeways: no --gwr, so a cable car's station beside its end is not told from a neighbour's house: left open");
        Ground(lines, Arg("--ground-cache"));
        // a closed end that gets no hall goes open, and an open one is in its neighbours' way: until nothing changes
        for (int pass = 0; pass < 8; pass++)
        {
            foreach (var station in lines.SelectMany(l => l.Ends)) { station.Walls.Clear(); station.Others.Clear(); }
            Around(conn, lines, gone);
            Islands(conn, lines);
            if (!Fit(conn, lines, gone)) break;
        }
        Ground(lines, Arg("--ground-cache"));   // (some end a little earlier now)
        Entrances(conn, lines, Arg("--ground-cache"));
        Sides(lines);
        Queues(lines, Arg("--ground-cache"));
        Landings(conn, lines, gone, Arg("--ground-cache"));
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
        bool hall = false;
        using var cmd = GeoPackageReader.BboxQuery(conn, "tlm_bauten_gebaeude_footprint", "geom", ["objektart"], at.E - 5, at.N - 5, at.E + 5, at.N + 5);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            string kind = r.GetString(0);
            if (kind is "Lagertank" or "Hochkamin" or "Kuehlturm" or "Lueftungsschacht" or "Mauer gross") continue;
            foreach (var ring in GeoPackageReader.ParsePolygons((byte[])r[1]))
            {
                double off = Off(ring, at.E, at.N);
                bool roofed = kind is "Offenes Gebaeude" or "Flugdach" or "Im Bau";
                // a hall all round the end is the station, also where the map has a roof over it as well (Fiesch)
                bool deep = !roofed && line.Class != "Sesselbahn" && off <= -4 && Holds(line, end, ring);
                if (hall ? !deep : off > best && !deep) continue;
                hall |= deep;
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
    /// <summary>The game's own <c>LiftLeaves.Longest</c>: a building over an open end is taken down when it is no longer than this, m.</summary>
    private const double Taken = 34;

    /// <summary>A building smaller than this is a lift's station only when the register says so, m².</summary>
    private const double Shed = 50;

    /// <summary>Chairlifts seen from the air (SWISSIMAGE) to turn in the open beside a building: they turn before its wall, as a drag lift does.</summary>
    private static readonly HashSet<string> SeenOpen = ["Calmut-Flyer", "Cuolm Val-Flyer", "Les Masses", "Bruchegg", "Plaun - Crap Sogn Gion"];

    /// <summary>What a lift's building is called in the register or on the map.</summary>
    private static readonly System.Text.RegularExpressions.Regex Lifts = new(
        @"seilb|seilh|station|bahn|funivi|filovi|telef[eé]r|t[eé]l[eé]ph|t[eé]l[eé]cab|gondel|stazione|cabina", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// A cable car's end with a walled building where its platform would be, or in its cabins' way, is in a closed station (#3383): that
    /// building is the station, which the cable ends before or beside. Not one that is plainly something else (the federal register's
    /// homes, hotels and restaurants, garages, farms, churches; the map's inns), unless it is called a lift's, and not one the game takes down
    /// for an open end, this one's or another lift's. A closed end takes nothing down, so this goes on until nothing changes.
    /// A gondola's or a chairlift's end is closed the same way by a building its carriers turn through. A shed in the way of an open end goes, and
    /// a drag lift, which nobody boards indoors, turns before the wall of a larger building.
    /// </summary>
    /// <param name="gwr">The register; without it only what is taken down is worked out.</param>
    /// <returns>The buildings the game takes down, by <see cref="Part"/>.</returns>
    private static HashSet<string> Halls(SqliteConnection conn, string? gwr, List<Line> lines)
    {
        var cars = lines.Where(l => TypeOf(l) == "cable_car").ToList();
        var walls = new Dictionary<string, (GeoPackageReader.Ring Ring, string Kind, string Name, string Use)>();
        var near = new Dictionary<(Line, int), List<string>>();
        foreach (var line in lines)
            for (int end = 0; end < 2; end++)
            {
                var at = line.End(end);
                const double reach = 20;
                var list = near[(line, end)] = [];
                using var cmd = GeoPackageReader.BboxQuery(conn, "tlm_bauten_gebaeude_footprint", "geom", ["objektart", "uuid", "name", "nutzung"], at.E - reach, at.N - reach, at.E + reach, at.N + reach);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    if (r.GetString(0) is "Offenes Gebaeude" or "Flugdach") continue;
                    int part = 0;
                    foreach (var ring in GeoPackageReader.ParsePolygons((byte[])r[4]))
                    {
                        string key = Part(r[1] as string, part++);
                        walls[key] = (ring, r.GetString(0), r[2] as string ?? "", r[3] as string ?? "");
                        list.Add(key);
                    }
                }
            }

        // the register's entries in them
        var cells = new HashSet<(int, int)>();
        foreach (var line in lines)
            for (int end = 0; end < 2; end++)
                for (int i = -1; i <= 1; i++)
                    for (int k = -1; k <= 1; k++) cells.Add(((int)(line.End(end).E / 200) + i, (int)(line.End(end).N / 200) + k));
        var entries = new List<(double E, double N, int Class, string Name)>();
        if (gwr != null)
        {
            using var db = new SqliteConnection($"Data Source={gwr};Mode=ReadOnly");
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "select GKODE, GKODN, GKLAS, GBEZ from building where GKODE is not null and GKODN is not null";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                double e = r.GetDouble(0), n = r.GetDouble(1);
                if (cells.Contains(((int)(e / 200), (int)(n / 200)))) entries.Add((e, n, r.IsDBNull(2) ? 0 : r.GetInt32(2), r[3] as string ?? ""));
            }
        }
        // plainly something else: a home, an inn, a garage, a farm, a church
        var house = new HashSet<string>();
        var size = walls.ToDictionary(w => w.Key, w => Area(w.Value.Ring));
        var byCell = entries.ToLookup(e => ((int)(e.E / 50), (int)(e.N / 50)));
        IEnumerable<(double E, double N, int Class, string Name)> In(GeoPackageReader.Ring ring)
        {
            double e0 = double.MaxValue, e1 = double.MinValue, n0 = double.MaxValue, n1 = double.MinValue;
            for (int i = 0; i < ring.Count; i++)
                (e0, e1, n0, n1) = (Math.Min(e0, ring.Xyz[i * 3]), Math.Max(e1, ring.Xyz[i * 3]), Math.Min(n0, ring.Xyz[i * 3 + 1]), Math.Max(n1, ring.Xyz[i * 3 + 1]));
            for (int i = (int)(e0 / 50); i <= (int)(e1 / 50); i++)
                for (int k = (int)(n0 / 50); k <= (int)(n1 / 50); k++)
                    foreach (var entry in byCell[(i, k)])
                        if (Off(ring, entry.E, entry.N) <= 0) yield return entry;
        }
        var other = walls.ToDictionary(w => w.Key, w =>
        {
            var inside = In(w.Value.Ring).ToList();
            if (inside.Any(e => Lifts.IsMatch(e.Name) || e.Class == 1241)) return false;
            // 1110-1130 homes, 1211-1212 hotels and inns, 1242 garages, 1271-1273 and 1276-1278 farms, churches, monuments
            if (w.Value.Kind is not ("Gebaeude" or "Hochhaus" or "Im Bau") || w.Value.Use != "" || inside.Any(e => e.Class is >= 1110 and <= 1130 or 1211 or 1212 or 1242 or >= 1271 and <= 1273 or >= 1276 and <= 1278)) return house.Add(w.Key);
            // a shed nobody says anything of proves no hall (Urdenbahn's top: two of them on an open frame)
            return size[w.Key] < Shed;
        });
        (double, double)[] From(Line line, int end, GeoPackageReader.Ring ring) => [.. Enumerable.Range(0, ring.Count).Select(i => Seen(line, end, ring.Xyz[i * 3], ring.Xyz[i * 3 + 1]))];
        bool Turns(Line line, int end, string key) => Turn(line) is var t && Share([From(line, end, walls[key].Ring)], t.R0, 0, t.R1, t.P1) > Slight;

        int closed = 0, halls = 0;
        var gone = new HashSet<string>();
        for (bool changed = true; changed;)
        {
            changed = false;
            gone.Clear();
            foreach (var line in lines)
                for (int end = 0; end < 2; end++)
                {
                    if (line.Ends[end].Closed) continue;
                    var at = line.End(end);
                    foreach (string key in near[(line, end)])
                    {
                        var ring = walls[key].Ring;
                        if (Off(ring, at.E, at.N) > 0) continue;
                        double e0 = double.MaxValue, e1 = double.MinValue, n0 = double.MaxValue, n1 = double.MinValue;
                        for (int i = 0; i < ring.Count; i++)
                            (e0, e1, n0, n1) = (Math.Min(e0, ring.Xyz[i * 3]), Math.Max(e1, ring.Xyz[i * 3]), Math.Min(n0, ring.Xyz[i * 3 + 1]), Math.Max(n1, ring.Xyz[i * 3 + 1]));
                        if (Roof(line.Ends[end]) == true || Dist(e0, n0, e1, n1) <= Taken) gone.Add(key);
                    }
                }
            if (gwr == null) break;
            foreach (var line in cars)
                for (int end = 0; end < 2; end++)
                {
                    var station = line.Ends[end];
                    if (station.Closed) continue;
                    foreach (string key in near[(line, end)])
                    {
                        if (gone.Contains(key) || other[key]) continue;
                        var ring = walls[key].Ring;
                        List<(double, double)[]> seen = [From(line, end, ring)];
                        double half = line.Small ? 1.2 : 2.2, side = Side(line);
                        if (!Laid(line, true).Skip(1).Append((-side - half, -half, half, half)).Any(b => Share(seen, b.Item1, b.Item2, b.Item3, b.Item4) > Slight)) continue;
                        string name = In(ring).Where(e => e.Name != "").Select(e => e.Name).FirstOrDefault() ?? "";
                        (station.Closed, station.Beside, changed) = (true, name == "" ? "a walled building" : name, true);
                        closed++;
                        break;
                    }
                }
            foreach (var line in lines.Where(l => TypeOf(l) is "gondola" or "mixed_lift" || TypeOf(l) == "chair_lift" && !SeenOpen.Contains(l.Osm?.Name ?? "")))
                for (int end = 0; end < 2; end++)
                {
                    var station = line.Ends[end];
                    if (station.Closed || near[(line, end)].Find(key => !gone.Contains(key) && !house.Contains(key) && size[key] >= Shed && Turns(line, end, key)) is not { } hall) continue;
                    string name = In(walls[hall].Ring).Select(e => e.Name).FirstOrDefault(n => n != "") ?? "";
                    (station.Closed, station.Beside, changed) = (true, name == "" ? "a walled building" : name, true);
                    halls++;
                }
        }
        int sheds = 0, back = 0;
        var left = new List<string>();
        if (gwr != null)
            foreach (var line in lines.Where(l => TypeOf(l) != "cable_car"))
                for (int end = 0; end < 2; end++)
                {
                    var station = line.Ends[end];
                    if (station.Closed) continue;
                    var at = line.End(end);
                    string where = $"{line.Osm?.Name ?? "no name"} {(end == 0 ? "bottom" : "top")} {at.E:0} {at.N:0}";
                    var inWay = near[(line, end)].Where(key => !gone.Contains(key) && Turns(line, end, key)).ToList();
                    foreach (string key in inWay.Where(k => size[k] < Shed && !house.Contains(k)).ToList())
                    {
                        var (e, n) = Within(walls[key].Ring);
                        station.Down.AddRange([Math.Round(e, 1), Math.Round(n, 1)]);
                        gone.Add(key);
                        inWay.Remove(key);
                        sheds++;
                    }
                    if (inWay.Count == 0) continue;
                    string what = string.Join(", ", inWay.Select(k => (house.Contains(k) ? "a house: " : "") + (In(walls[k].Ring).Select(e => e.Name).FirstOrDefault(n => n != "") ?? walls[k].Use) + $" {size[k]:0} m²"));
                    if (Cabins(line) || TypeOf(line) == "chair_lift" && !SeenOpen.Contains(line.Osm?.Name ?? "") || inWay.Exists(house.Contains)) { left.Add($"{where} ({what})"); continue; }
                    var stays = near[(line, end)].Where(k => !gone.Contains(k)).Select(k => From(line, end, walls[k].Ring)).ToList();
                    var t = Turn(line);
                    double by = Enumerable.Range(1, 30).Select(i => i * 0.5).FirstOrDefault(d => d < line.Length - 40 && Share(stays, t.R0, -d - 1, t.R1, t.P1 - d + 0.4) <= 0);
                    if (by == 0) { left.Add($"{where} ({what}, over 15 m)"); continue; }
                    back++;
                    Shorten(line, end, by);
                }
        Console.WriteLine($"ropeways: {halls} gondola and chairlift ends closed for the building their carriers turn through, {sheds} sheds in the way go, {back} ends of drag lifts and of chairlifts seen to be open turn before a building; left as they are: {string.Join("; ", left)}");
        Console.WriteLine($"ropeways: {closed} cable car ends closed for the station building beside them");
        return gone;
    }

    /// <summary>
    /// A hall's first door leads out onto the ground, not into a slope: where the terrain before it is higher than the floor by more than a step, the
    /// door goes where it is not, the nearest such place along the walls. Where there is none it goes where the ground is lowest, and the game cuts a
    /// way in (<c>LiftLeaves.Rise</c>).
    /// </summary>
    private static void Entrances(SqliteConnection conn, List<Line> lines, string? cache)
    {
        const int cell = 4;
        const double step = 0.3;
        var halls = (from line in lines from end in new[] { 0, 1 } where line.Ends[end].Hall != null && !double.IsNaN(line.Ends[end].Ground) select (Line: line, End: end, Plan: Final(line, end))).ToList();
        static (int, int, int, int) Box(LiftRect a) => ((int)Math.Floor((a.Right0 - 9) / cell), (int)Math.Ceiling((a.Right1 + 9) / cell), (int)Math.Floor((a.Up0 - 9) / cell), (int)Math.Ceiling((a.Up1 + 9) / cell));
        static (double E, double N) On(LiftStationPlan plan, float right, float up)
        {
            var p = plan.InWorld(new LiftSpot(right, up, 0, 0, 1));
            return (p.E, p.N);
        }
        IEnumerable<(double, double)> Grid(LiftStationPlan plan)
        {
            var (r0, r1, u0, u1) = Box(plan.Hall!.Area);
            for (int r = r0; r <= r1; r++) for (int u = u0; u <= u1; u++) yield return On(plan, r * cell, u * cell);
        }
        var known = Heights(halls.SelectMany(h => Grid(h.Plan)), cache);
        int blocked = 0, better = 0, shut = 0;
        var cuts = new List<(double Rise, string Where)>();
        foreach (var (line, end, plan) in halls)
        {
            var station = line.Ends[end];
            double Ground(float right, float up)
            {
                int r0 = (int)Math.Floor(right / cell), u0 = (int)Math.Floor(up / cell);
                double r = right / cell - r0, u = up / cell - u0;
                double At(int a, int b) { var p = On(plan, a * cell, b * cell); return known.TryGetValue(Key(p.E, p.N), out double z) ? z - station.Ground - plan.Hall!.Floor : 0; }
                return (At(r0, u0) * (1 - r) + At(r0 + 1, u0) * r) * (1 - u) + (At(r0, u0 + 1) * (1 - r) + At(r0 + 1, u0 + 1) * r) * u;
            }
            // a road lies on a bank of its own or cut into the slope: the ground there is as high as the road
            var roads = new List<(double E, double N, double Z, double Half)>();
            using (var cmd = GeoPackageReader.BboxQuery(conn, "tlm_strassen_strasse", ["kunstbaute", "objektart"], line.End(end).E - 45, line.End(end).N - 45, line.End(end).E + 45, line.End(end).N + 45))
            {
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    if (r[0] as string is { } built && (built.Contains("Tunnel") || built.Contains("Bruecke") || built.Contains("Unterf"))) continue;
                    double half = (r[1] as string) switch { "Autobahn" => 6, "10m Strasse" => 5, "8m Strasse" => 4, "6m Strasse" => 3, "4m Strasse" => 2, "3m Strasse" => 1.5, _ => 0 };
                    if (half == 0) continue;
                    foreach (var part in GeoPackageReader.ParseLines((byte[])r[2]))
                        for (int i = 1; i < part.Count; i++)
                            for (int k = 0, n = Math.Max(1, (int)Dist(part.E[i - 1], part.N[i - 1], part.E[i], part.N[i])); k <= n; k++)
                                roads.Add((part.E[i - 1] + (part.E[i] - part.E[i - 1]) * k / n, part.N[i - 1] + (part.N[i] - part.N[i - 1]) * k / n, part.Z[i - 1] + (part.Z[i] - part.Z[i - 1]) * k / n, half + 1));
                }
            }
            double Road(float right, float up)
            {
                if (roads.Count == 0) return double.MinValue;
                var at = On(plan, right, up);
                return roads.Where(w => Dist(w.E, w.N, at.E, at.N) < w.Half).Select(w => w.Z - station.Ground - plan.Hall!.Floor).DefaultIfEmpty(double.MinValue).Max();
            }
            // the highest and the middle ground from 1 to 6 m before it, over the floor
            (double High, double Mean) Before(LiftSpot sill)
            {
                var all = (from d in new[] { 1f, 2f, 3f, 4f, 5f, 6f } from a in new[] { -1f, 0f, 1f } select sill.Moved(sill.FaceRight * d + sill.FaceUp * a, sill.FaceUp * d - sill.FaceRight * a) into p select Math.Max(Ground(p.Right, p.Up), Road(p.Right, p.Up))).ToList();
                return (all.Max(), all.Average());
            }
            // a second door only where one can go through it
            if (plan.Hall!.Doors is { Count: > 1 } all && plan.Exit == null && all.Any(d => Before(d.Sill).High > step) && all.Where(d => Before(d.Sill).High <= step).ToList() is { Count: > 0 } open)
            {
                var was = station.Doors;
                float Wall(LiftDoor d) => (float)(d.Sill.FaceRight > 0 ? LiftWall.Right : d.Sill.FaceRight < 0 ? LiftWall.Left : d.Sill.FaceUp == plan.Past ? LiftWall.Behind : LiftWall.Line);
                station.Doors = [.. open.SelectMany(d => new[] { Wall(d), MathF.Round(d.Sill.FaceRight != 0 ? d.Sill.Up : d.Sill.Right, 1), d.Passage })];
                var made = Final(line, end);
                if (made.Hall!.Leads(made, made.Hall.Doors[0])) { shut++; if (Before(all[0].Sill).High > step) { blocked++; better++; } continue; }
                station.Doors = was;
            }
            var doors = plan.Hall!.Doors;
            if (doors.Count == 0 || Before(doors[0].Sill).High is var rise && rise <= step) continue;
            blocked++;
            string where = FormattableString.Invariant($"{line.Osm?.Name ?? "no name"} {(end == 0 ? "bottom" : "top")} {line.End(end).E:0} {line.End(end).N:0}");
            // (a door skiers leave by straight on stays theirs, and one at the end of a passage has nowhere else to go)
            if (plan.Exit == null && doors[0].Passage == 0)
            {
                var h = plan.Hall.Area;
                LiftSpot Sill(LiftWall wall, float at) => wall switch
                {
                    LiftWall.Right => new LiftSpot(h.Right1, at, 0, 1, 0), LiftWall.Left => new LiftSpot(h.Right0, at, 0, -1, 0), LiftWall.Line => new LiftSpot(at, end == 0 ? h.Up1 : h.Up0, 0, 0, end == 0 ? 1 : -1), _ => new LiftSpot(at, end == 0 ? h.Up0 : h.Up1, 0, 0, end == 0 ? -1 : 1),
                };
                double Cost((LiftWall Wall, float At) p)
                {
                    var sill = Sill(p.Wall, p.At);
                    var (high, mean) = Before(sill);
                    // where a way in has to be cut, not through a neighbour
                    var far = sill.Moved(sill.FaceRight * (float)(high / 0.3), sill.FaceUp * (float)(high / 0.3));
                    var way = LiftRect.Between(sill.Right - 2 * Math.Abs(sill.FaceUp), sill.Up - 2 * Math.Abs(sill.FaceRight), far.Right + 2 * Math.Abs(sill.FaceUp), far.Up + 2 * Math.Abs(sill.FaceRight));
                    double walls = high <= step ? 0 : Share(station.Walls, way.Right0, end == 0 ? -way.Up1 : way.Up0, way.Right1, end == 0 ? -way.Up0 : way.Up1);
                    return (high <= step ? Math.Max(0, -mean) : 100 + 10 * high + 100 * walls) + (p.Wall == LiftWall.Line ? 50 : 0) + 0.3 * Dist(sill.Right, sill.Up, doors[0].Sill.Right, doors[0].Sill.Up);
                }
                var was = station.Doors;
                foreach (var spot in station.Spots.OrderBy(Cost))
                {
                    var high = Before(Sill(spot.Wall, spot.At)).High;
                    if (high > rise - 0.5) continue;
                    station.Doors = [(float)spot.Wall, MathF.Round(spot.At, 1), 0];
                    var made = Final(line, end);
                    if (made.Hall!.Leads(made, made.Hall.Doors[0])) { rise = high; better++; break; }
                    station.Doors = was;
                }
            }
            if (rise > step) cuts.Add((rise, where));
        }
        Console.WriteLine(FormattableString.Invariant($"ropeways: the ground before the first door is higher than the floor at {blocked} of {halls.Count} halls, {better} doors moved, {shut} have one door less; {cuts.Count} still get a way in cut: {string.Join("; ", cuts.OrderByDescending(c => c.Rise).Select(c => FormattableString.Invariant($"{c.Where} {c.Rise:0.0} m")))}"));
    }

    /// <summary>
    /// Where one who travels to a cable car or a gondola lands (<see cref="LiftLanding.Places"/>): the first place that is free of buildings, halls,
    /// decks and roads, else of all but roads. Where a ramp or steps lead down from the way in, the one nearest to 2 m beyond their foot.
    /// </summary>
    private static void Landings(SqliteConnection conn, List<Line> lines, HashSet<string> gone, string? cache)
    {
        const double reach = 75, body = 0.4;
        var halls = (from line in lines from end in new[] { 0, 1 } where line.Ends[end].Hall != null select (At: line.End(end), Plan: Final(line, end))).Where(h => h.Plan.Hall != null).ToList();
        // the ways off every station with cabins, over the ground along each of them
        const int cell = 3, cells = 15;
        var starts = (from line in lines where Cabins(line) from end in new[] { 0, 1 } let plan = Final(line, end)
                      select (Line: line, End: end, Plan: plan, Ways: plan.Walks((_, _) => 0).Select(w => (w.Start, w.Width)).ToList())).ToList();
        static LiftSpot On(LiftSpot start, float s, float across) => start.Moved(start.FaceRight * s + start.FaceUp * across, start.FaceUp * s - start.FaceRight * across);
        (double E, double N) Asked(LiftStationPlan plan, (LiftSpot Start, float Width) way, int i, int side) => plan.InWorld(On(way.Start, i * cell, side * way.Width / 2)) is var p ? (p.E, p.N) : default;
        var known = Heights(from s in starts from way in s.Ways from i in Enumerable.Range(0, cells + 1) from side in new[] { -1, 1 } select Asked(s.Plan, way, i, side), cache);
        var walks = new Dictionary<(Line, int), List<LiftWalk>>();
        foreach (var s in starts)
        {
            double floor = s.Line.Ends[s.End].Ground;
            float Ground(float right, float up)
            {
                (float Off, double Z) best = (float.MaxValue, 0);
                foreach (var way in s.Ways)
                {
                    float r = right - way.Start.Right, u = up - way.Start.Up, along = r * way.Start.FaceRight + u * way.Start.FaceUp, across = r * way.Start.FaceUp - u * way.Start.FaceRight;
                    float off = Math.Max(Math.Abs(across) - way.Width / 2, -along);
                    if (off >= best.Off) continue;
                    double i = Math.Clamp(along / cell, 0, cells - 1e-3), t = Math.Clamp(across / way.Width + 0.5, 0, 1);
                    double At(int k, int side) => known.TryGetValue(Asked(s.Plan, way, k, side) is var p ? Key(p.E, p.N) : default, out double z) ? z - floor : 0;
                    int i0 = (int)i;
                    best = (off, (At(i0, -1) * (1 - t) + At(i0, 1) * t) * (1 - (i - i0)) + (At(i0 + 1, -1) * (1 - t) + At(i0 + 1, 1) * t) * (i - i0));
                }
                return (float)best.Z;
            }
            walks[(s.Line, s.End)] = s.Plan.Walks(Ground);
        }
        // how far a deck goes along a way, m; 0 where it lies on the ground
        static float Decked(LiftWalk walk) => Enumerable.Range(0, walk.Decked.Count).Where(i => walk.Decked[i]).Select(i => walk.Places[i + 1].S).DefaultIfEmpty(0).Max();
        int ends = 0, moved = 0, stairs = 0;
        var signs = new List<(double E, double N)>();
        var tight = new List<string>();
        int onPath = 0, uneven = 0;
        var wanted = new List<(Station Station, string Where, (double E, double N) End, (double E, double N) Land, List<(double E, double N)> Posts, Func<(double E, double N), bool> Built, Func<(double E, double N), bool> Driven, Func<(double E, double N), bool> Walked)>();
        var road = new List<string>();
        var none = new List<string>();
        foreach (var line in lines.Where(Cabins))
            for (int end = 0; end < 2; end++)
            {
                var plan = Final(line, end);
                var spots = LiftLanding.Places(plan);
                var places = spots.Select(p => plan.InWorld(p)).Select(p => (p.E, p.N)).ToList();
                if (places.Count == 0) continue;
                ends++;
                var station = line.Ends[end];
                var at = line.End(end);
                var map = station.Map ?? (at.E, at.N);
                var near = halls.Where(h => Flat(h.At, at) < 2 * reach).Select(h => h.Plan).ToList();
                bool InHall(double e, double n, double slack) => near.Exists(h => h.FromWorld(e, n) is var q && (h.Hall!.Area.Contains(q.Right, q.Up, (float)slack)
                    || h.Hall.Doors.Any(d => d.Passage > 0 && LiftHall.Way(d).Contains(q.Right, q.Up, (float)slack))));
                var decks = starts.Where(s => Flat(s.Line.End(s.End), at) < 2 * reach).SelectMany(s => walks[(s.Line, s.End)].Select(w => (s.Plan, Walk: w, Far: Decked(w)))).Where(d => d.Far > 0).ToList();
                bool OnDeck(double e, double n) => decks.Exists(d =>
                {
                    var q = d.Plan.FromWorld(e, n);
                    float r = q.Right - d.Walk.Start.Right, u = q.Up - d.Walk.Start.Up, along = r * d.Walk.Start.FaceRight + u * d.Walk.Start.FaceUp, across = r * d.Walk.Start.FaceUp - u * d.Walk.Start.FaceRight;
                    return along > -0.5f && along < d.Far + 0.5f && Math.Abs(across) < d.Walk.Width / 2 + 0.6f;
                });
                var walls = new List<(double, double)[]>();
                using (var cmd = GeoPackageReader.BboxQuery(conn, "tlm_bauten_gebaeude_footprint", "geom", ["objektart", "uuid"], at.E - reach, at.N - reach, at.E + reach, at.N + reach))
                using (var r = cmd.ExecuteReader())
                    while (r.Read())
                    {
                        // (what stands on posts only is left out where it is the station's own: the game takes that down)
                        bool roof = r.GetString(0) is "Offenes Gebaeude" or "Flugdach";
                        int part = 0;
                        foreach (var ring in GeoPackageReader.ParsePolygons((byte[])r[2]))
                        {
                            if (gone.Contains(Part(r[1] as string, part++))) continue;
                            var on = Enumerable.Range(0, ring.Count).Select(i => (Right: ring.Xyz[i * 3], Past: ring.Xyz[i * 3 + 1])).ToArray();
                            double e0 = on.Min(p => p.Right), e1 = on.Max(p => p.Right), n0 = on.Min(p => p.Past), n1 = on.Max(p => p.Past);
                            // the station's own solid goes (LiftLeaves): an open one's by where the lift ends, a hall's by how much of it the hall covers
                            if (station.Hall == null && Inside(on, map.Item1, map.Item2) && (roof || Dist(e0, n0, e1, n1) <= Taken)) continue;
                            int all = 0, held = 0;
                            for (double e = e0 + 0.25; e < e1; e += 0.5)
                                for (double n = n0 + 0.25; n < n1; n += 0.5)
                                    if (Inside(on, e, n)) (all, held) = (all + 1, held + (InHall(e, n, 0) ? 1 : 0));
                            if (held > all * 0.55) continue;
                            walls.Add(on);
                        }
                    }
                var ways = new List<(double E, double N, double Half)>();
                var paths = new List<(double E, double N, double Half)>();
                foreach (string table in new[] { "tlm_oev_eisenbahn", "tlm_strassen_strasse" })
                {
                    using var cmd = GeoPackageReader.BboxQuery(conn, table, ["kunstbaute", "objektart"], at.E - reach, at.N - reach, at.E + reach, at.N + reach);
                    using var r = cmd.ExecuteReader();
                    while (r.Read())
                    {
                        if (r[0] as string is { } built && (built.Contains("Tunnel") || built.Contains("Bruecke") || built.Contains("Unterf"))) continue;
                        double half = table == "tlm_oev_eisenbahn" ? 2.2 : (r[1] as string) switch { "Autobahn" => 6, "10m Strasse" => 5, "8m Strasse" => 4, "6m Strasse" => 3, "4m Strasse" => 2, "3m Strasse" => 1.5, _ => 0 };
                        // (a path is no place to be run over, but no place for a sign either)
                        var into = half == 0 ? paths : ways;
                        if (half == 0) half = (r[1] as string)?.StartsWith("1m") == true ? 0.5 : 1;
                        foreach (var part in GeoPackageReader.ParseLines((byte[])r[2]))
                            for (int i = 1; i < part.Count; i++)
                                for (int k = 0, n = Math.Max(1, (int)(Dist(part.E[i - 1], part.N[i - 1], part.E[i], part.N[i]) / 0.5)); k <= n; k++)
                                    into.Add((part.E[i - 1] + (part.E[i] - part.E[i - 1]) * k / n, part.N[i - 1] + (part.N[i] - part.N[i - 1]) * k / n, half));
                    }
                }
                // an open station's platform, this one's or the next lift's
                var open = starts.Where(s => s.Plan.Hall == null && Flat(s.Line.End(s.End), at) < 2 * reach).Select(s => s.Plan).ToList();
                bool OnPlatform(double e, double n) => open.Exists(o => o.FromWorld(e, n) is var q && o.Bounds.Contains(q.Right, q.Up, (float)body));
                bool BuiltAt((double E, double N) p) => InHall(p.E, p.N, body) || OnPlatform(p.E, p.N) || OnDeck(p.E, p.N) || new[] { (0d, 0d), (body, 0), (-body, 0), (0, body), (0, -body) }
                    .Any(o => walls.Exists(w => Inside(w, p.E + o.Item1, p.N + o.Item2)));
                bool DrivenAt((double E, double N) p) => ways.Exists(w => Dist(w.E, w.N, p.E, p.N) < w.Half + body);
                bool Built(int i) => BuiltAt(places[i]);
                bool Driven(int i) => DrivenAt(places[i]);
                var free = Enumerable.Range(0, places.Count).Where(i => !Built(i)).ToList();
                // (the first way is the one people come in by)
                if (walks[(line, end)].FirstOrDefault() is { } first && Decked(first) is > 0 and var far)
                {
                    stairs++;
                    var foot = On(first.Start, far + LiftLanding.Before, 0);
                    free = [.. free.OrderBy(i => Math.Round(Dist(spots[i].Right, spots[i].Up, foot.Right, foot.Up), 1))];
                }
                string where = FormattableString.Invariant($"{line.Osm?.Name ?? "no name"} {(end == 0 ? "bottom" : "top")} {at.E:0} {at.N:0}");
                if (free.Count == 0) { none.Add(where); continue; }
                List<(double E, double N)> Posts(int i) => [.. LiftLanding.Signs(spots[i]).Select(p => plan.InWorld(p)).Select(p => (p.E, p.N))];
                // (and where a sign finds room beside whoever lands)
                int clear = free.FindIndex(i => !Driven(i) && Posts(i).Exists(p => !BuiltAt(p) && !DrivenAt(p)));
                if (clear < 0) clear = free.FindIndex(i => !Driven(i));
                if (clear < 0) road.Add(where);
                station.Land = free[Math.Max(clear, 0)];
                if (station.Land > 0) moved++;
                // its sign: chosen below, once the ground at every place it could stand is known
                bool WalkedAt((double E, double N) p) => paths.Exists(w => Dist(w.E, w.N, p.E, p.N) < w.Half + 0.5);
                wanted.Add((station, where, map, places[station.Land], Posts(station.Land), BuiltAt, DrivenAt, WalkedAt));
            }
        // (whoever stands at the cable's end unlocks the travel point by its sign, within 60 m: TravelNetwork.UnlockRadius)
        // the signs: clear of what stands there and of the next lift's, off the roads and the paths, on a level with who lands, and near before far
        var levels = Heights(wanted.SelectMany(w => w.Posts.Append(w.Land)), cache);
        foreach (var w in wanted)
        {
            double Z((double E, double N) p) => levels.TryGetValue(Key(p.E, p.N), out double z) ? z : 0;
            double Off(int i) => Math.Abs(Z(w.Posts[i]) - Z(w.Land));
            double Cost(int i) => (w.Built(w.Posts[i]) || signs.Exists(o => Dist(o.E, o.N, w.Posts[i].E, w.Posts[i].N) < 1.5) ? 10000 : 0)
                + (w.Driven(w.Posts[i]) ? 1000 : 0) + (Dist(w.Posts[i].E, w.Posts[i].N, w.End.E, w.End.N) > 57 ? 500 : 0) + (w.Walked(w.Posts[i]) ? 10 : 0) + Math.Max(0, Off(i) - 0.7) * 20 + i * 0.01;
            int sign = Enumerable.Range(0, w.Posts.Count).MinBy(Cost);
            if (Cost(sign) >= 1000) tight.Add(w.Where);
            else if (w.Walked(w.Posts[sign])) onPath++;
            if (Off(sign) > 1.2) uneven++;
            w.Station.Sign = sign;
            signs.Add(w.Posts[sign]);
        }
        Console.WriteLine($"ropeways: travellers land at {ends} stations, {moved} at another place than right before the way in, {stairs} have a ramp or steps there; {road.Count} still on a road: {string.Join("; ", road)}; {none.Count} in a building: {string.Join("; ", none)}");
        Console.WriteLine($"ropeways: {signs.Count} travel signs beside them, {onPath} on a footpath, {uneven} more than 1.2 m higher or lower, {tight.Count} on a road or in the way: {string.Join("; ", tight)}");
    }

    /// <summary>A line ends that much earlier than the map has it (<see cref="RopewayInfo.Back0"/>).</summary>
    private static void Shorten(Line line, int end, double by)
    {
        if (by <= 0) return;
        var station = line.Ends[end];
        var at = line.End(end);
        station.Map ??= (at.E, at.N);
        station.Back += by;
        var (p, z) = (At(line, end, by), HeightAt(line, end, by));
        double cut = end == 0 ? by : line.Length - by;
        if (end == 0) line.P = [(p.E, p.N, z), .. line.P.Where((_, i) => line.Arc[i] > cut + 0.01)];
        else line.P = [.. line.P.Where((_, i) => line.Arc[i] < cut - 0.01), (p.E, p.N, z)];
        line.Measure();
    }

    /// <summary>What the carriers sweep where they turn, clear of a wall that merely touches a wide one's edge.</summary>
    private static (double R0, double R1, double P1) Turn(Line line)
    {
        var (r0, _, r1, p1) = Laid(line, false)[0];
        double in_ = Cabins(line) || TypeOf(line) == "chair_lift" ? 0.5 : 0;
        return (r0 + in_, r1 - in_, p1);
    }

    private static double Area(GeoPackageReader.Ring ring)
    {
        double area = 0;
        for (int i = 0, k = ring.Count - 1; i < ring.Count; k = i++)
            area += (ring.Xyz[k * 3] - ring.Xyz[0]) * (ring.Xyz[i * 3 + 1] - ring.Xyz[1]) - (ring.Xyz[i * 3] - ring.Xyz[0]) * (ring.Xyz[k * 3 + 1] - ring.Xyz[1]);
        return Math.Abs(area) / 2;
    }

    /// <summary>The place farthest inside a footprint, of a grid over it.</summary>
    private static (double E, double N) Within(GeoPackageReader.Ring ring)
    {
        double e0 = double.MaxValue, e1 = double.MinValue, n0 = double.MaxValue, n1 = double.MinValue;
        for (int i = 0; i < ring.Count; i++)
            (e0, e1, n0, n1) = (Math.Min(e0, ring.Xyz[i * 3]), Math.Max(e1, ring.Xyz[i * 3]), Math.Min(n0, ring.Xyz[i * 3 + 1]), Math.Max(n1, ring.Xyz[i * 3 + 1]));
        return (from i in Enumerable.Range(1, 19) from k in Enumerable.Range(1, 19) select (E: e0 + (e1 - e0) * i / 20, N: n0 + (n1 - n0) * k / 20)).MinBy(p => Off(ring, p.E, p.N));
    }

    /// <summary>One ring of a footprint, by its feature.</summary>
    private static string Part(string? uuid, int part) => $"{uuid}/{part}";

    /// <summary>Whether a ring goes round all the carriers' room at an end: as wide as they are, 11 m along the line.</summary>
    private static bool Holds(Line line, int end, GeoPackageReader.Ring ring)
    {
        var (r0, _, r1, _) = Laid(line, false)[0];
        int held = 0, all = 0;
        for (double right = r0; right <= r1 + 0.01; right += (r1 - r0) / 8)
            for (double up = -3; up <= 5; up++, all++)
            {
                var p = Probe(line, end, (end == 0 ? up : -up, right));
                if (Off(ring, p.E, p.N) <= 0) held++;
            }
        return held >= all * 0.95;
    }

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
        if (!Cabins(line))
        {
            // the small level part of a chairlift with the chairs' way round beside it, or of a drag lift
            var (left, right, to) = TypeOf(line) == "chair_lift" ? (-6.0, 3.0, 3.5) : (-1.5, 1.8, 2.8);
            return [.. from up in new[] { -to, 0, to } from across in new[] { left, (left + right) / 2, right } select (up, across)];
        }
        double along = TypeOf(line) is "gondola" or "mixed_lift" ? 9 : 5;
        return [(0, 0), (along, 0), (-along, 0), (0, 5), (0, -6), (along, 5), (along, -6), (-along, 5), (-along, -6)];
    }

    private static (long, long) Key(double e, double n) => ((long)Math.Round(e * 10), (long)Math.Round(n * 10));

    /// <summary>The ground's height at each of these places, from the cache file or, once, from swisstopo.</summary>
    private static Dictionary<(long, long), double> Heights(IEnumerable<(double E, double N)> places, string? cache)
    {
        var known = new Dictionary<(long, long), double>();
        if (cache != null && File.Exists(cache))
            foreach (var row in File.ReadLines(cache))
            {
                var f = row.Split('\t');
                known[(long.Parse(f[0], CultureInfo.InvariantCulture), long.Parse(f[1], CultureInfo.InvariantCulture))] = double.Parse(f[2], CultureInfo.InvariantCulture);
            }
        var asked = places.Where(p => !known.ContainsKey(Key(p.E, p.N))).DistinctBy(p => Key(p.E, p.N)).ToList();
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        foreach (var some in asked.Chunk(400))
        {
            string line = "{\"type\":\"LineString\",\"coordinates\":[" + string.Join(",", (some.Length > 1 ? some : [some[0], (some[0].E + 1, some[0].N)]).Select(p => FormattableString.Invariant($"[{p.E:F1},{p.N:F1}]"))) + "]}";   // (a line has two points)
            var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["geom"] = line, ["sr"] = "2056", ["nb_points"] = "2", ["distinct_points"] = "true" });
            using var answer = http.PostAsync("https://api3.geo.admin.ch/rest/services/profile.json", form).GetAwaiter().GetResult();
            answer.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(answer.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            foreach (var p in json.RootElement.EnumerateArray())
                known[Key(p.GetProperty("easting").GetDouble(), p.GetProperty("northing").GetDouble())] = p.GetProperty("alts").GetProperty("COMB").GetDouble();
        }
        if (cache != null && asked.Count > 0)
            File.WriteAllLines(cache, known.OrderBy(k => k.Key).Select(k => FormattableString.Invariant($"{k.Key.Item1}\t{k.Key.Item2}\t{k.Value}")));
        return known;
    }

    /// <summary>How far apart a lift's two sides run, as <c>RopewayLine.Side</c> has it, m.</summary>
    private static double Side(Line line) => Math.Max(line.Gap, TypeOf(line) switch
    {
        "cable_car" => line.Tracks, "gondola" or "mixed_lift" => 4.5, "chair_lift" => Math.Max(4.5, (line.Osm?.Seats is > 0 and var seats ? seats : 4) * 0.6 + 1.5), "rope_tow" or "magic_carpet" => 1, _ => 1.5,
    });

    /// <summary>The way-up cable is so far to the right of the map's line, which runs in the middle of the two, m (<c>RopewayLine.Lay</c>).</summary>
    private static double Beside(Line line) => line.Gap > 0 ? 0 : Side(line) / 2;

    /// <summary>The way-up cable's end, where a station's frame has its origin (<c>LiftStationPlan</c>).</summary>
    private static (double E, double N) Foot(Line line, int end)
    {
        var at = line.End(end);
        var (de, dn) = line.Way(end);
        return (at.E + dn * Beside(line), at.N - de * Beside(line));
    }

    /// <summary>A place of an end's frame on the map.</summary>
    private static (double E, double N) Probe(Line line, int end, (double Up, double Right) p)
    {
        var at = Foot(line, end);
        var (de, dn) = line.Way(end);
        return (at.E + de * p.Up + dn * p.Right, at.N + dn * p.Up - de * p.Right);
    }

    private static void Ground(List<Line> lines, string? cache)
    {
        var known = Heights(from line in lines from end in new[] { 0, 1 } from p in Probes(line).Select(p => Probe(line, end, p)).Concat(Span(line, end).Select(s => Under(line, end, s))) select p, cache);
        foreach (var line in lines)
            for (int end = 0; end < 2; end++)
            {
                var heights = Probes(line).Select(p => Probe(line, end, p)).Select(p => known.GetValueOrDefault(Key(p.E, p.N), double.NaN)).ToArray();
                // a drag lift stands on the snow as it lies; ground is only ever built up for the others
                line.Ends[end].Ground = TypeOf(line) is "chair_lift" || Cabins(line) ? heights.Max() : heights.OrderBy(h => h).ElementAt(heights.Length / 2);
                line.Ends[end].Fall = heights.Max() - heights.Min();
            }
        foreach (var line in lines)
            for (int end = 0; end < 2; end++)
                Clear(line, end, Span(line, end).Select(s => Under(line, end, s) is var p ? known.GetValueOrDefault(Key(p.E, p.N), double.NaN) : 0).ToArray());
    }

    // ---- the way in and out of a station ---------------------------------------------------------

    /// <summary>A carrier of a type below its grip, its lowest part included, and how far its platform reaches, m; no carrier hangs from a drag lift.</summary>
    private static (double Below, double Cable, float Platform) Carrier(string type) => type switch
    {
        "gondola" or "mixed_lift" => (3.25, 3.4, RopewayCable.GondolaPlatform), "cable_car" => (4.6, 4.7, 0), "chair_lift" => (2.8, 2.8, RopewayCable.ChairPlatform), _ => (0, 0, -1),
    };

    /// <summary>A place under the way-up cable, so many metres from an end.</summary>
    private static (double E, double N) Under(Line line, int end, double s)
    {
        var (at, foot, p) = (line.End(end), Foot(line, end), At(line, end, s));
        return (p.E + foot.E - at.E, p.N + foot.N - at.N);
    }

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
        var at = Foot(line, end);
        var (de, dn) = line.Way(end);
        double up = (e - at.E) * de + (n - at.N) * dn;
        return ((e - at.E) * dn - (n - at.N) * de, end == 0 ? -up : up);
    }

    /// <summary>The rectangles of a station as <c>LiftStationPlan</c> lays it out (right, past): the carriers' way, and where people walk.</summary>
    private static List<(double R0, double P0, double R1, double P1)> Laid(Line line, bool people)
    {
        string type = TypeOf(line);
        bool cabins = Cabins(line);
        double side = Side(line), half = type == "cable_car" ? line.Small ? 1.2 : 2.2 : type == "chair_lift" ? 2 : cabins ? 1.05 : 0.6;
        double far = type == "cable_car" ? line.Small ? 1.5 : 2.2 : side / 2 + half;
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
                                var here = Probe(line, end, (up, right));
                            var p = Seen(other, o, here.E, here.N);
                                if (theirs.Exists(t => p.Right > t.R0 && p.Right < t.R1 && p.Past > t.P0 && p.Past < t.P1)) return true;
                            }
                }
            return false;
        }
        bool Walled(Line line, int end) => Laid(line, true).Skip(1).Any(b => Share(line.Ends[end].Walls, b.R0, b.P0, b.R1, b.P1) > Slight);
        foreach (var line in cars) (line.Island, line.Only) = (false, null);
        foreach (var line in cars) line.Island = line.Between || OnRails(line, 0) || OnRails(line, 1);
        foreach (var line in cars.Where(l => !l.Island)) line.Island = InWay(line, 0) || InWay(line, 1);
        // where another lift's carriers or a railway take the middle too, the one track whose outer side is free at both ends
        bool Free(Line line, int end, (double R0, double P0, double R1, double P1) b, bool rail)
        {
            if (rail && rails[(line, end)].Any(p => p.Right > b.R0 - clear && p.Right < b.R1 + clear && p.Past > b.P0 - clear && p.Past < b.P1 + clear)) return false;
            if (Share(line.Ends[end].Walls, b.R0, b.P0, b.R1, b.P1) > Slight) return false;
            var at = line.End(end);
            foreach (var other in lines)
                for (int o = 0; o < 2; o++)
                {
                    if (other == line || Flat(other.End(o), at) > 40) continue;
                    var way = Laid(other, false)[0];
                    for (double right = b.R0 + 0.25; right < b.R1; right += 0.5)
                        for (double past = b.P0 + 0.25; past < b.P1; past += 0.5)
                        {
                            double up = end == 0 ? -past : past;
                            var here = Probe(line, end, (up, right));
                            var p = Seen(other, o, here.E, here.N);
                            if (p.Right > way.R0 && p.Right < way.R1 && p.Past > way.P0 && p.Past < way.P1) return false;
                        }
                }
            return true;
        }
        // how far behind an end people may stand between the tracks: before a railway, before another lift's carriers
        double Room(Line line, int end)
        {
            double middle = -Side(line) / 2;
            double room = rails[(line, end)].Where(p => p.Past > 0 && Math.Abs(p.Right - middle) < 2.2).Select(p => p.Past - clear).DefaultIfEmpty(99).Min();
            for (double past = 2.3; past < Math.Min(room, 12); past += 0.25)
                if (!Free(line, end, (middle - 1.8, past, middle + 1.8, past + 0.3), false)) return past;
            return room;
        }
        // a neighbour's walls where the platform would stand outside the tracks: between them, if there is room for that at both ends
        foreach (var line in cars.Where(l => !l.Island))
            if (Walled(line, 0) || Walled(line, 1))
            {
                line.Island = true;
                if (Room(line, 0) >= 5.3 && Room(line, 1) >= 5.3 || Outer(line, 0, 0) && Outer(line, 1, 0) || Outer(line, 0, 1) && Outer(line, 1, 1)) continue;
                line.Island = false;
                Console.WriteLine($"ropeways: walls on the platform of {line.Osm?.Name} at {line.P[0].E:0} {line.P[0].N:0}, no other place for it");
            }
        // the platform with the ways to it, and the control cabin behind it
        bool Outer(Line line, int end, int track)
        {
            double side = Side(line), half = line.Small ? 1.2 : 2.2, far = line.Small ? 1.5 : 2.2;
            double On(double m) => track == 0 ? m : -side - m;
            (double, double, double, double) Box(double from, double p0, double to, double p1) => (Math.Min(On(from), On(to)), p0, Math.Max(On(from), On(to)), p1);
            return Free(line, end, Box(half, -far, half + 8, far), true) && Free(line, end, Box(half + 0.5, far, half + 2.9, far + 2.7), true);
        }
        foreach (var line in cars.Where(l => l.Island))
        {
            for (int end = 0; end < 2; end++)
                if (Room(line, end) is var room and < 12) line.Ends[end].Room = room;
            // 5.3 m: the platform's end and one step out of it
            if (!(line.Ends[0].Room < 5.3) && !(line.Ends[1].Room < 5.3)) continue;
            for (int track = 0; track < 2 && line.Only == null; track++)
                if (Outer(line, 0, track) && Outer(line, 1, track)) line.Only = track;
            if (line.Only == null) Console.WriteLine($"ropeways: no free way to {line.Osm?.Name} at {line.P[0].E:0} {line.P[0].N:0}, left with the platform between its tracks");
            else line.Island = false;
        }
        foreach (var line in cars.Where(l => l.Only != null)) (line.Ends[0].Room, line.Ends[1].Room) = (double.NaN, double.NaN);
        Console.WriteLine($"ropeways: of {cars.Count} cable cars {cars.Count(l => l.Island)} are boarded between their tracks, {cars.Count(l => l.Only != null)} on one track alone");
    }

    // ---- the halls -------------------------------------------------------------------------------

    /// <summary>A hall may be this much larger than its building on a side, m, where nothing else stands.</summary>
    private const double Larger = 3;
    /// <summary>And this much where the building is too large to go for an open station: without a hall nobody could use the lift.</summary>
    private const double LargerInLarge = 6;
    /// <summary>And this much for a large cable car or a gondola where nothing else stands: those are known for their closed stations.</summary>
    private const double LargerAlone = 12;
    /// <summary>So much of such a hall may stand in a neighbour, cut out of it, and so much on a road, where no other lift ends near.</summary>
    private const double InNeighbour = 0.3, OnRoad = 0.05;
    /// <summary>The same where another lift ends near by: their halls are set apart afterwards.</summary>
    private const double BesideLift = 0.13;
    /// <summary>The longest passage from a hall through the rest of its building, m.</summary>
    private const float LongestPassage = 30;
    /// <summary>The longest and widest hall, m: a larger building keeps the rest.</summary>
    private const double Longest = 30;

    /// <summary>
    /// The closed ends' halls (R6): each as large as its building, no less than <see cref="LiftHall.Needs"/>, up to <see cref="Larger"/> outside
    /// it where no neighbour, road or railway is. A cable car nobody noted the places of is small where only a small one fits; the platform
    /// goes between the tracks where only that fits. An end that still has no room goes open and its building goes, or, where that is too large
    /// to go, stays as it is.
    /// </summary>
    /// <returns>Whether an end went open or a line changed its size: what stands round the stations is then to be read again.</returns>
    private static bool Fit(SqliteConnection conn, List<Line> lines, HashSet<string> gone)
    {
        const double reach = 35;
        bool changed = false;
        int halls = 0, opened = 0, small = 0, between = 0, moved = 0, cut = 0, passages = 0;
        var stay = new List<string>();
        var both = new List<string>();
        var shut = new List<string>();
        var ahead = new List<string>();
        var ends = (from line in lines from end in new[] { 0, 1 } where line.Ends[end].Closed && Turning(line) select (Line: line, End: end)).ToList();
        static bool Turning(Line line) => Cabins(line) || TypeOf(line) == "chair_lift";
        // what is round each: walled buildings, and points along roads and railways, right and past
        var round = new Dictionary<(Line, int), (List<(string Key, GeoPackageReader.Ring Ring, (double Right, double Past)[] Seen)> Rings, List<(double Right, double Past, double Half)> Ways)>();
        foreach (var (line, end) in ends)
        {
            var at = line.End(end);
            var rings = new List<(string, GeoPackageReader.Ring, (double, double)[])>();
            var ways = new List<(double, double, double)>();
            using (var cmd = GeoPackageReader.BboxQuery(conn, "tlm_bauten_gebaeude_footprint", "geom", ["objektart", "uuid"], at.E - reach, at.N - reach, at.E + reach, at.N + reach))
            using (var r = cmd.ExecuteReader())
                while (r.Read())
                {
                    if (r.GetString(0) is "Offenes Gebaeude" or "Flugdach") continue;
                    int part = 0;
                    foreach (var ring in GeoPackageReader.ParsePolygons((byte[])r[2]))
                    {
                        string key = Part(r[1] as string, part++);
                        if (!gone.Contains(key)) rings.Add((key, ring, [.. Enumerable.Range(0, ring.Count).Select(i => Seen(line, end, ring.Xyz[i * 3], ring.Xyz[i * 3 + 1]))]));
                    }
                }
            foreach (var (table, half) in new[] { ("tlm_oev_eisenbahn", 2.2), ("tlm_strassen_strasse", 2.0) })
            {
                using var cmd = GeoPackageReader.BboxQuery(conn, table, ["kunstbaute"], at.E - reach, at.N - reach, at.E + reach, at.N + reach);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    if (r[0] as string is { } built && (built.Contains("Tunnel") || built.Contains("Bruecke") || built.Contains("Unterf") || built.Contains("Galerie"))) continue;
                    foreach (var part in GeoPackageReader.ParseLines((byte[])r[1]))
                        for (int i = 1; i < part.Count; i++)
                        {
                            if (!double.IsNaN(line.Ends[end].Ground) && Math.Abs(part.Z[i] - line.Ends[end].Ground) > 6) continue;
                            int n = Math.Max(1, (int)(Dist(part.E[i - 1], part.N[i - 1], part.E[i], part.N[i]) / 0.5));
                            for (int k = 0; k <= n; k++)
                            {
                                var p = Seen(line, end, part.E[i - 1] + (part.E[i] - part.E[i - 1]) * k / n, part.N[i - 1] + (part.N[i] - part.N[i - 1]) * k / n);
                                ways.Add((p.Right, p.Past, half));
                            }
                        }
                }
            }
            round[(line, end)] = (rings, ways);
        }

        // the least hall of an end as its line is now, and the building it stands for; null where there is no room for it
        (LiftRect Need, int Turn, int Own)? Room(Line line, int end, bool asked = false)
        {
            var (rings, ways) = round[(line, end)];
            var t = Turn(line);
            int own = -1;
            double most = 0.02;
            for (int i = 0; i < rings.Count; i++)
                if (Share([rings[i].Seen], t.R0, -6, t.R1, t.P1) is var share && share > most) (most, own) = (share, i);
            if (own < 0) return null;
            var ring = rings[own].Seen;
            (double r0, double r1, double p0, double p1) = (ring.Min(p => p.Right), ring.Max(p => p.Right), ring.Min(p => p.Past), ring.Max(p => p.Past));
            (LiftRect, int, int)? best = null;
            bool large = Across(rings[own].Ring) > Taken;
            bool known = Cabins(line) && !line.Tight && line.Osm?.Seats > (TypeOf(line) == "cable_car" ? RopewayLine.SmallSeats : 0);
            double over = known ? LargerAlone : large ? LargerInLarge : Larger, least = double.MaxValue;
            (LiftRect, int, int)? forced = null;
            bool alone = known && !ends.Exists(o => o != (line, end) && Flat(o.Line.End(o.End), line.End(end)) < 25);
            for (int turn = 0; turn < (line.Island || line.Only != null || end == 1 && !Cabins(line) ? 1 : 2); turn++)
            {
                var need = LiftHall.Needs(Plan(line, end, turn, double.NaN));
                double by = Math.Max(Math.Max(r0 - need.Right0, need.Right1 - r1), (end == 0 ? -need.Up0 : need.Up1) - p1);
                var (walls, roads) = Hit(line, end, need, own, large || known);
                double hit = walls + roads;
                if (hit + turn * 0.02 < least) (forced, least) = ((need, turn, own), hit + turn * 0.02);
                if (by >= over - (turn > 0 ? 0.5 : 0) || hit > 0.02 && !(known && walls <= (alone ? InNeighbour : BesideLift) && roads <= OnRoad)) continue;
                (best, over) = ((need, turn, own), Math.Max(by, 0));
            }
            return best ?? (line.Ends[end].Forced ? forced : null);
        }
        // how much of a hall stands on something outside its building
        (double Walls, double Roads) Hit(Line line, int end, LiftRect a, int own, bool large)
        {
            var (rings, ways) = round[(line, end)];
            // (the map draws a large building in parts, wall to wall)
            var part = rings.Select((o, i) => i == own || large && Touch(rings[own].Ring, o.Ring)).ToList();
            var (p0, p1) = end == 0 ? (-a.Up1, -a.Up0) : (a.Up0, a.Up1);
            int all = 0, hit = 0, road = 0;
            for (double right = a.Right0 + 0.25; right < a.Right1; right += 0.5)
                for (double past = p0 + 0.25; past < p1; past += 0.5, all++)
                {
                    if (rings.Where((_, i) => part[i]).Any(o => Inside(o.Seen, right, past))) continue;
                    if (rings.Where((_, i) => !part[i]).Any(o => Inside(o.Seen, right, past))) hit++;
                    else if (ways.Exists(w => Dist(w.Right, w.Past, right, past) < w.Half)) road++;
                }
            return (hit / (double)Math.Max(1, all), road / (double)Math.Max(1, all));
        }

        foreach (var line in ends.Select(e => e.Line).Distinct().ToList())
        {
            var mine = ends.Where(e => e.Line == line).Select(e => e.End).ToList();
            int Fits() => mine.Count(end => Room(line, end) != null);
            if (TypeOf(line) == "cable_car")
            {
                // as it is; the platform between the tracks; small, both ways
                bool free = line.Only == null && !line.Island, unknown = !(line.Osm?.Seats > 0) && !line.Tight;
                var was = (line.Tight, line.Island);
                (int Fit, bool Tight, bool Island) best = (-1, false, false);
                foreach (bool tight in unknown ? new[] { false, true } : [line.Tight])
                {
                    foreach (bool island in free ? new[] { false, true } : [line.Island])
                    {
                        (line.Tight, line.Island) = (tight, island);
                        if (Fits() is var n && n > best.Fit) best = (n, tight, island);
                    }
                    if (best.Fit == mine.Count) break;
                }
                (line.Tight, line.Island) = (best.Tight, best.Island);
                if (line.Tight && !was.Tight) (changed, small) = (true, small + 1);
                if (line.Island && !was.Island) (line.Between, changed, between) = (true, true, between + 1);
            }
            else if (Cabins(line))
                foreach (int end in mine)
                {
                    line.Ends[end].Side = null;
                    foreach (int? side in new int?[] { null, 0, 1 })
                    {
                        line.Ends[end].Side = side;
                        if (Room(line, end) != null) break;
                        line.Ends[end].Side = null;
                    }
                }
        }
        // the ends without one go open
        foreach (var (line, end) in ends)
        {
            if (Room(line, end) != null) continue;
            var station = line.Ends[end];
            var (rings, _) = round[(line, end)];
            var t = Turn(line);
            var inWay = rings.Where(o => Share([o.Seen], t.R0, -6, t.R1, t.P1) > Slight).ToList();
            string where = $"{line.Osm?.Name ?? "no name"} {(end == 0 ? "bottom" : "top")} {line.End(end).E:0} {line.End(end).N:0}";
            if (inWay.Exists(o => Across(o.Ring) > Taken)) 
            {
                if (station.Forced) stay.Add(where);
                else (station.Forced, changed, cut) = (true, true, cut + 1);
                continue;
            }
            (station.Closed, station.Hall, station.Beside, changed) = (false, null, "", true);
            foreach (var o in inWay)
            {
                var (e, n) = Within(o.Ring);
                station.Down.AddRange([Math.Round(e, 1), Math.Round(n, 1)]);
                gone.Add(o.Key);
            }
            opened++;
        }
        Console.WriteLine($"ropeways: of {ends.Count} closed ends {opened} have no room for a hall and go open, {cut} get one cut out of a building too large to go, {small} cable cars of unknown size are small, {between} have their platform between the tracks for it");
        if (changed) return true;

        // two lifts that end in one place, one going on from the other or side by side: both a little earlier, as little as sets their halls (and their
        // cabins) apart; where nothing does, the smaller one goes open
        (LiftRect Need, int Turn, int Own)? RoomAt(Line line, int end, double by)
        {
            var was = round[(line, end)];
            round[(line, end)] = ([.. was.Rings.Select(o => (o.Key, o.Ring, o.Seen.Select(p => (p.Right, p.Past + by)).ToArray()))], [.. was.Ways.Select(w => (w.Right, w.Past + by, w.Half))]);
            var room = Room(line, end);
            round[(line, end)] = was;
            return room;
        }
        double Over((Line Line, int End) a, LiftRect at, (Line Line, int End) b, LiftRect on)
        {
            int all = 0, hit = 0;
            for (double right = at.Right0 + 0.2; right < at.Right1; right += 0.4)
                for (double up = at.Up0 + 0.2; up < at.Up1; up += 0.4, all++)
                {
                    var p = Probe(a.Line, a.End, (up, right));
                    var q = Seen(b.Line, b.End, p.E, p.N);
                    if (on.Contains((float)q.Right, (float)(b.End == 0 ? -q.Past : q.Past))) hit++;
                }
            return hit / (double)Math.Max(1, all);
        }
        LiftRect Moved(LiftRect a, int end, double by) => end == 0 ? a with { Up0 = a.Up0 + (float)by, Up1 = a.Up1 + (float)by } : a with { Up0 = a.Up0 - (float)by, Up1 = a.Up1 - (float)by };
        var apart = new List<string>();
        for (int i = 0; i < ends.Count; i++)
            for (int k = i + 1; k < ends.Count; k++)
            {
                var (a, b) = (ends[i], ends[k]);
                if (a.Line == b.Line || !a.Line.Ends[a.End].Closed || !b.Line.Ends[b.End].Closed || Flat(a.Line.End(a.End), b.Line.End(b.End)) > 60) continue;
                if (Room(a.Line, a.End) is not { } ra || Room(b.Line, b.End) is not { } rb || Over(a, ra.Need, b, rb.Need) <= 0.002 && Over(b, rb.Need, a, ra.Need) <= 0.002) continue;
                const double step = 0.5, most = 12;
                var tried = new Dictionary<(int, bool), LiftRect?>();
                LiftRect? At(bool second, int n)
                {
                    if (tried.TryGetValue((n, second), out var known)) return known;
                    var (line, end) = second ? b : a;
                    return tried[(n, second)] = line.Length < 150 + n * step ? null : RoomAt(line, end, n * step) is { } room ? Moved(room.Need, end, n * step) : null;
                }
                (int A, int B)? best = null;
                for (int sum = 1; sum <= 2 * most / step && best == null; sum++)
                    foreach (int n in Enumerable.Range(0, sum + 1).OrderBy(n => Math.Abs(2 * n - sum)))
                    {
                        if (n * step > most || (sum - n) * step > most || At(false, n) is not { } ha || At(true, sum - n) is not { } hb) continue;
                        if (Over(a, ha, b, hb) > 0.002 || Over(b, hb, a, ha) > 0.002) continue;
                        best = (n, sum - n);
                        break;
                    }
                changed = true;
                string both2 = $"{a.Line.Osm?.Name} / {b.Line.Osm?.Name}";
                if (best is { } by)
                {
                    Shorten(a.Line, a.End, by.A * step);
                    Shorten(b.Line, b.End, by.B * step);
                    apart.Add(FormattableString.Invariant($"{both2} {by.A * step:0.0} and {by.B * step:0.0} m"));
                }
                else
                {
                    var less = (a.Line.Osm?.Seats ?? 0) <= (b.Line.Osm?.Seats ?? 0) ? a : b;
                    var station = less.Line.Ends[less.End];
                    (station.Closed, station.Hall, station.Beside) = (false, null, "");
                    apart.Add($"{both2}: {less.Line.Osm?.Name} goes open");
                }
            }
        if (apart.Count > 0) Console.WriteLine($"ropeways: {apart.Count} pairs of halls in one place set apart: {string.Join("; ", apart)}");
        if (changed) return true;

        // as large as the building: out from the least one while that is in it, clear of the next lift's
        var needs = ends.Select(o => (o.Line, o.End, Room: Room(o.Line, o.End))).Where(o => o.Room != null).ToDictionary(o => (o.Line, o.End), o => o.Room!.Value);
        foreach (var ((line, end), (need, turn, own)) in needs)
        {
            var station = line.Ends[end];
            var (rings, _) = round[(line, end)];
            var ring = rings[own].Seen;
            var others = needs.Where(o => o.Key != (line, end) && Flat(o.Key.Line.End(o.Key.End), line.End(end)) < 70).Select(o => o.Value.Need is var a && o.Key.Line.Ends[o.Key.End].Hall is { } h ? (o.Key, h) : (o.Key, a)).Select(o => (o.Key, Item2: o.Item2.Grown(0.4f)))   // (a hand's width between two)
                .Select(o => new[] { (o.Item2.Right0, o.Item2.Up0), (o.Item2.Right1, o.Item2.Up0), (o.Item2.Right1, o.Item2.Up1), (o.Item2.Right0, o.Item2.Up1) }
                    .Select(c => Probe(o.Key.Line, o.Key.End, (c.Item2, c.Item1))).Select(p => Seen(line, end, p.E, p.N)).ToArray()).ToList();
            double Of(List<(double, double)[]> what, LiftRect a) => Share(what, a.Right0, end == 0 ? -a.Up1 : a.Up0, a.Right1, end == 0 ? -a.Up0 : a.Up1);
            string where = $"{line.Osm?.Name ?? "no name"} {(end == 0 ? "bottom" : "top")} {line.End(end).E:0} {line.End(end).N:0}";
            if (Of(others, need) > 0.01) both.Add(where + " (the next lift's hall)");
            // on the line's side no farther than the climbing cable has the roof over it
            float front = (float)(TypeOf(line) == "cable_car" ? 8 : (Cabins(line) ? RopewayCable.GondolaPlatform : RopewayCable.ChairPlatform) + 4);
            var hall = need;
            const float step = 0.5f;
            for (bool grew = true; grew;)
            {
                grew = false;
                foreach (var (next, strip) in new[]
                {
                    (hall with { Right1 = hall.Right1 + step }, hall with { Right0 = hall.Right1, Right1 = hall.Right1 + step }), (hall with { Right0 = hall.Right0 - step }, hall with { Right1 = hall.Right0, Right0 = hall.Right0 - step }),
                    (hall with { Up1 = hall.Up1 + step }, hall with { Up0 = hall.Up1, Up1 = hall.Up1 + step }), (hall with { Up0 = hall.Up0 - step }, hall with { Up1 = hall.Up0, Up0 = hall.Up0 - step }),
                })
                {
                    if (next.Width > Math.Max(Longest, need.Width) || next.Depth > Math.Max(Longest, need.Depth) || (end == 0 ? next.Up1 > front && next.Up1 > hall.Up1 : -next.Up0 > front && next.Up0 < hall.Up0)) continue;
                    if (Of([ring], strip) < 0.8 || Of(others, strip) > 0) continue;
                    (hall, grew) = (next, true);
                    break;
                }
            }
            static float Cm(float v) => MathF.Round(v, 1);
            // (never less than it needs)
            hall = new LiftRect(MathF.Floor(hall.Right0 * 10) / 10, MathF.Floor(hall.Up0 * 10) / 10, MathF.Ceiling(hall.Right1 * 10) / 10, MathF.Ceiling(hall.Up1 * 10) / 10);
            (station.Hall, station.Turn, station.Doors) = (hall, turn, null);
            halls++;
            // a door leads out: not into the rest of a larger building, nor into a neighbour
            // (the map's parts of a building, wall to wall, are one in the game: it goes whole or stays)
            var part = rings.Select((o, i) => i == own || Touch(rings[own].Ring, o.Ring)).ToList();
            bool whole = Of([.. rings.Where((_, i) => part[i]).Select(o => o.Seen)], hall) * hall.Width * hall.Depth > 0.6 * rings.Where((_, i) => part[i]).Sum(o => Area(o.Ring));
            var standing = rings.Where((_, i) => !part[i] || !whole).Select(o => o.Seen).ToList();
            var walls = standing.Concat(others).ToList();
            bool Free(LiftDoor d)
            {
                var a = d.Sill.Moved(d.Sill.FaceRight * 1.2f, d.Sill.FaceUp * 1.2f);
                return Of(walls, LiftRect.Between(a.Right - 0.9f, a.Up - 0.9f, a.Right + 0.9f, a.Up + 0.9f)) <= 0;
            }
            var on = Hit(line, end, need, own, true);
            if (on.Walls + on.Roads > 0.02) both.Add($"{where} ({on.Walls:P0} in a neighbour, {on.Roads:P0} on a road)");
            var plan = Plan(line, end, Info(line) with { Back0 = null, Back1 = null, Doors0 = null, Doors1 = null });
            var usual = plan.Hall!;
            // what of the building stands on before the carriers' way out
            var mouth = usual.Openings.First(o => o.Kind == LiftOpens.Mouth);
            {
                double far = 0, face = end == 0 ? hall.Up1 : -hall.Up0;
                for (double d = 0.5; d <= 60 && d < far + 2; d += 0.5)   // (on from the hall without a gap)
                    for (double r = mouth.From + 0.2; r < mouth.To; r += 0.5)
                        if (standing.Exists(w => Inside(w, r, -(face + d)))) { far = d; break; }
                station.Ahead = far >= 1 ? far : 0;
                if (far >= 1) ahead.Add(FormattableString.Invariant($"{where} {far:0.0} m"));
            }
            // one gets on from it: not into a corner behind the queue's rails or the control cabin
            bool Inward(LiftDoor d) => usual.Leads(plan, d);
            var spots = (from wall in new[] { LiftWall.Right, LiftWall.Behind, LiftWall.Left, LiftWall.Line } let side = wall is LiftWall.Right or LiftWall.Left
                         from i in Enumerable.Range(0, 60) let at = (side ? hall.Up0 : hall.Right0) + 1.8f + i * 0.5f where at < (side ? hall.Up1 : hall.Right1) - 1.8f
                         let door = new LiftDoor(wall switch { LiftWall.Right => new LiftSpot(hall.Right1, at, 0, 1, 0), LiftWall.Left => new LiftSpot(hall.Right0, at, 0, -1, 0), LiftWall.Line => new LiftSpot(at, end == 0 ? hall.Up1 : hall.Up0, 0, 0, end == 0 ? 1 : -1), _ => new LiftSpot(at, end == 0 ? hall.Up0 : hall.Up1, 0, 0, end == 0 ? -1 : 1) }, LiftHall.DoorWide)
                         where (wall != LiftWall.Line || at < mouth.From - 2.5f || at > mouth.To + 2.5f) && Inward(door) select (Wall: wall, At: at, Door: door)).ToList();
            station.Spots = [.. spots.Where(p => Free(p.Door)).Select(p => (p.Wall, p.At))];
            if (usual.Doors.All(Free)) continue;
            var picked = new List<(LiftWall Wall, float At, float Passage)>();
            // (beside the carriers' way out only where the ground leaves no other: Entrances)
            foreach (var d in usual.Doors)
            {
                var free = spots.Where(p => p.Wall != LiftWall.Line && Free(p.Door) && !picked.Exists(q => q.Wall == p.Wall && Math.Abs(q.At - p.At) < 4)).OrderBy(p => Math.Abs(p.Door.Sill.Right - d.Sill.Right) + Math.Abs(p.Door.Sill.Up - d.Sill.Up));
                foreach (var spot in free.Take(1)) picked.Add((spot.Wall, spot.At, 0));
            }
            if (picked.Count == 0)
            {
                // straight through the rest of the building, the shortest way, not through the next lift's hall
                var ways = from p in spots where p.Wall != LiftWall.Line from length in Enumerable.Range(2, (int)LongestPassage - 1)
                           let far = p.Door with { Sill = p.Door.Sill.Moved(p.Door.Sill.FaceRight * length, p.Door.Sill.FaceUp * length), Passage = length }
                           where Free(far) && Of(others, LiftHall.Way(far)) <= 0
                           orderby length, Math.Abs(p.Door.Sill.Right - usual.Doors[0].Sill.Right) + Math.Abs(p.Door.Sill.Up - usual.Doors[0].Sill.Up) select (p.Wall, p.At, (float)length);
                foreach (var way in ways.Take(1)) { picked.Add(way); passages++; }
            }
            if (picked.Count == 0) { shut.Add(where); continue; }
            float[] Told() => [.. picked.SelectMany(p => new[] { (float)p.Wall, Cm(p.At), p.Passage })];
            // the queue follows the doors: one it then stands before goes, as long as another is left
            for (int i = picked.Count - 1; i >= 0 && picked.Count > 1; i--)
            {
                var then = Plan(line, end, Info(line) with { Back0 = null, Back1 = null, Doors0 = end == 0 ? Told() : null, Doors1 = end == 1 ? Told() : null });
                if (!then.Hall!.Leads(then, then.Hall.Doors[i])) picked.RemoveAt(i);
            }
            station.Doors = Told();
            bool Leads()
            {
                var made = Plan(line, end, Info(line) with { Back0 = null, Back1 = null, Doors0 = end == 0 ? Told() : null, Doors1 = end == 1 ? Told() : null });
                return made.Hall!.Leads(made, made.Hall.Doors[0]);
            }
            if (!Leads())
            {
                // the queue moved with the door and took the way to it: any other place, one after the other
                bool found = false;
                foreach (var spot in spots.Where(p => p.Wall != LiftWall.Line && Free(p.Door)).OrderBy(p => Math.Abs(p.Door.Sill.Right - usual.Doors[0].Sill.Right) + Math.Abs(p.Door.Sill.Up - usual.Doors[0].Sill.Up)))
                {
                    picked = [(spot.Wall, spot.At, 0)];
                    if (found = Leads()) break;
                }
                if (!found) shut.Add(where + " (into a corner)");
                station.Doors = Told();
            }
            moved++;
        }
        Console.WriteLine($"ropeways: {halls} halls, {moved} with their doors in another place, {passages} with a passage out; no hall: {stay.Count}: {string.Join("; ", stay)}");
        Console.WriteLine($"ropeways: halls that need a look, {both.Count}, for the next lift's hall in the same place or their doors: {string.Join("; ", both)}");
        Console.WriteLine($"ropeways: at {ahead.Count} halls the carriers go on through the rest of the building: {string.Join("; ", ahead)}");
        Console.WriteLine($"ropeways: no door leads out of {shut.Count} halls: {string.Join("; ", shut)}");
        foreach (var kind in needs.Keys.GroupBy(o => TypeOf(o.Line)))
            Console.WriteLine($"  {kind.Key,-12} {kind.Count(),4} halls, {kind.Average(o => o.Line.Ends[o.End].Hall!.Value.Width):0.0} by {kind.Average(o => o.Line.Ends[o.End].Hall!.Value.Depth):0.0} m on average");
        return false;

        static bool Touch(GeoPackageReader.Ring a, GeoPackageReader.Ring b)
        {
            int near = 0;
            for (int i = 0; i < b.Count; i++) if (Math.Abs(Off(a, b.Xyz[i * 3], b.Xyz[i * 3 + 1])) < 0.5) near++;
            for (int i = 0; i < a.Count; i++) if (Math.Abs(Off(b, a.Xyz[i * 3], a.Xyz[i * 3 + 1])) < 0.5) near++;
            return near >= 2;
        }

        static double Across(GeoPackageReader.Ring ring)
        {
            double e0 = double.MaxValue, e1 = double.MinValue, n0 = double.MaxValue, n1 = double.MinValue;
            for (int i = 0; i < ring.Count; i++)
                (e0, e1, n0, n1) = (Math.Min(e0, ring.Xyz[i * 3]), Math.Max(e1, ring.Xyz[i * 3]), Math.Min(n0, ring.Xyz[i * 3 + 1]), Math.Max(n1, ring.Xyz[i * 3 + 1]));
            return Dist(e0, n0, e1, n1);
        }
    }

    // ---- the neighbours, and the ways on foot -----------------------------------------------------

    /// <summary>How much of a rectangle may lie in a wall all the same: the map's outlines are no better than that.</summary>
    private const double Slight = 0.04;

    private static bool Inside((double Right, double Past)[] ring, double right, double past)
    {
        bool inside = false;
        for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
            if ((ring[j].Past > past) != (ring[i].Past > past) && right < (ring[i].Right - ring[j].Right) * (past - ring[j].Past) / (ring[i].Past - ring[j].Past) + ring[j].Right) inside = !inside;
        return inside;
    }

    /// <summary>The part of a rectangle (right, past) that lies in one of these.</summary>
    private static double Share(List<(double Right, double Past)[]> rings, double r0, double p0, double r1, double p1)
    {
        int all = 0, hit = 0;
        for (double right = r0 + 0.2; right < r1; right += 0.4)
            for (double past = p0 + 0.2; past < p1; past += 0.4, all++)
                if (rings.Exists(ring => Inside(ring, right, past))) hit++;
        return hit / (double)Math.Max(1, all);
    }

    /// <summary>
    /// What stands round every open station: the walled buildings that stay in the game (open ones are roofs on posts, hardly any of them
    /// solid there), so not the one the game takes down for the station (<c>LiftLeaves</c>), and the ways of other lifts' carriers.
    /// </summary>
    private static void Around(SqliteConnection conn, List<Line> lines, HashSet<string> gone)
    {
        const double reach = 35;
        foreach (var line in lines)
            for (int end = 0; end < 2; end++)
            {
                var station = line.Ends[end];
                if (station.Closed) continue;
                var at = line.End(end);
                using var cmd = GeoPackageReader.BboxQuery(conn, "tlm_bauten_gebaeude_footprint", "geom", ["objektart", "uuid"], at.E - reach, at.N - reach, at.E + reach, at.N + reach);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    if (r.GetString(0) is "Offenes Gebaeude" or "Flugdach") continue;
                    int part = 0;
                    foreach (var ring in GeoPackageReader.ParsePolygons((byte[])r[2]))
                    {
                        if (gone.Contains(Part(r[1] as string, part++))) continue;
                        var seen = Enumerable.Range(0, ring.Count).Select(i => Seen(line, end, ring.Xyz[i * 3], ring.Xyz[i * 3 + 1])).ToArray();
                        station.Walls.Add(seen);
                    }
                }
                foreach (var other in lines)
                    for (int o = 0; o < 2; o++)
                    {
                        if (other == line || Flat(other.End(o), at) > 40) continue;
                        var (r0, p0, r1, p1) = Laid(other, false)[0];
                        station.Others.Add([.. new[] { (r0, p0), (r1, p0), (r1, p1), (r0, p1) }.Select(c => Probe(other, o, (o == 0 ? -c.Item2 : c.Item2, c.Item1))).Select(p => Seen(line, end, p.E, p.N))]);
                    }
            }
    }

    /// <summary>A gondola's platform with a neighbour's walls on one side of it: people get on and off on the other.</summary>
    private static void Sides(List<Line> lines)
    {
        int one = 0;
        foreach (var line in lines.Where(l => TypeOf(l) is "gondola" or "mixed_lift"))
            for (int end = 0; end < 2; end++)
            {
                var station = line.Ends[end];
                if (station.Closed) continue;
                var (left, _, right, far) = Laid(line, false)[0];
                double r = Share(station.Walls, right, -RopewayCable.GondolaPlatform, right + 3, far), l = Share(station.Walls, left - 3, -RopewayCable.GondolaPlatform, left, far);
                if (r <= Slight && l <= Slight) continue;
                if (r > Slight && l > Slight) Console.WriteLine($"ropeways: walls on both sides of {line.Osm?.Name}'s {(end == 0 ? "bottom" : "top")} at {line.End(end).E:0} {line.End(end).N:0}");
                else (station.Side, one) = (r > Slight ? 1 : 0, one + 1);
            }
        Console.WriteLine($"ropeways: {one} gondola stations have people on one side alone");
    }

    /// <summary>The highest a queue's deck should stand over the ground, m.</summary>
    private const double High = 1.5;

    /// <summary>
    /// Where each open station's queue goes, and how long it is: the usual place at its usual length if the ground is near enough there and
    /// nothing stands in it, else another place, else shorter. At the top of a chairlift the exit alone, as long as it is free.
    /// </summary>
    private static void Queues(List<Line> lines, string? cache)
    {
        var open = (from line in lines from end in new[] { 0, 1 } where !line.Ends[end].Closed && !double.IsNaN(line.Ends[end].Ground) select (Line: line, End: end)).ToList();
        int Turns(Line line, int end) => line.Island || line.Only != null || line.Ends[end].Side != null ? 1 : 3;
        // the ground round each, every 4 m
        const int cell = 4, half = 6;
        var known = Heights(open.SelectMany(o => from i in Enumerable.Range(-half, 2 * half + 1) from k in Enumerable.Range(-half, 2 * half + 1) where Asked(o.Line, o.End, i * cell, k * cell) select Probe(o.Line, o.End, (i * cell, k * cell))), cache);
        // what no way can reach is not asked for
        bool Asked(Line line, int end, double up, double right)
        {
            double past = end == 0 ? -up : up;
            return Cabins(line) ? past > -10 && right is > -21 and < 17 : end == 1 ? past > -6 && (Math.Abs(right) < 9 || past < 13 && TypeOf(line) == "chair_lift") : right > -9 && (right > -1 || Math.Abs(past) < 9);
        }
        // what each builds stands in its neighbours' way: the platforms first, then the queues as they are chosen
        void Built(Line line, int end, LiftRect a)
        {
            foreach (var (other, o) in open)
            {
                if (other == line || Flat(other.End(o), line.End(end)) > 40) continue;
                other.Ends[o].Others.Add([.. new[] { (a.Right0, a.Up0), (a.Right1, a.Up0), (a.Right1, a.Up1), (a.Right0, a.Up1) }
                    .Select(c => Probe(line, end, (c.Item2, c.Item1))).Select(p => Seen(other, o, p.E, p.N))]);
            }
        }
        double Taken(Line line, int end, LiftRect a)
        {
            double p0 = end == 0 ? -a.Up1 : a.Up0, p1 = end == 0 ? -a.Up0 : a.Up1;
            var station = line.Ends[end];
            return Math.Max(0, Share(station.Walls, a.Right0, p0, a.Right1, p1) - Slight) + Math.Max(0, Share(station.Others, a.Right0, p0, a.Right1, p1) - Slight);
        }
        foreach (var (line, end) in open) Built(line, end, Plan(line, end, 0, double.NaN).Bounds);
        int turned = 0, shorter = 0;
        foreach (var (line, end) in open)
        {
            var station = line.Ends[end];
            float Ground(float right, float up)
            {
                double i = Math.Clamp(up / cell, -half, half - 1e-3), k = Math.Clamp(right / cell, -half, half - 1e-3);
                int i0 = (int)Math.Floor(i), k0 = (int)Math.Floor(k);
                double At(int a, int b) => known.TryGetValue(Key(Probe(line, end, (a * cell, b * cell)).E, Probe(line, end, (a * cell, b * cell)).N), out double z) ? z - station.Ground : 0;
                return (float)((At(i0, k0) * (1 - (k - k0)) + At(i0, k0 + 1) * (k - k0)) * (1 - (i - i0)) + (At(i0 + 1, k0) * (1 - (k - k0)) + At(i0 + 1, k0 + 1) * (k - k0)) * (i - i0));
            }
            bool exit = end == 1 && !Cabins(line);
            double[] lengths = exit ? [double.NaN, 6, 3] : line.Only != null || station.Side != null ? [double.NaN, 3] : line.Island ? [double.NaN] : Cabins(line) ? [double.NaN, 5, 3] : [double.NaN, 6, 4];
            (double Bad, int Turn, double Long, double Deck) best = (double.MaxValue, 0, double.NaN, 0);
            foreach (double length in lengths)
                for (int turn = 0; turn < Turns(line, end) && best.Bad > 0; turn++)
                {
                    var plan = Plan(line, end, turn, length);
                    double walls = 0, deck = 0;
                    foreach (var walk in plan.Walks(Ground))
                    {
                        walls += Taken(line, end, walk.Area);
                        deck = Math.Max(deck, walk.Highest);
                    }
                    double bad = walls * 100 + Math.Max(0, deck - High);
                    if (exit && turn > 0 && !plan.Graded) continue;   // on the snow one goes where one likes
                    if (bad < best.Bad - 0.05 || bad == 0) best = (bad, turn, length, deck);
                }
            (station.Turn, station.Lane, station.Deck) = (best.Turn, best.Long, best.Deck);
            if (best.Turn > 0) turned++;
            if (!double.IsNaN(best.Long)) shorter++;
            var b = Plan(line, end, best.Turn, best.Long).Bounds;
            foreach (var walk in Plan(line, end, best.Turn, best.Long).Walks(Ground)) Built(line, end, walk.Area);
            station.Edge = 0;
            if (!Plan(line, end, best.Turn, best.Long).Graded) continue;
            for (int i = 0; i <= 4; i++)
                for (int k = 0; k <= 4; k++) station.Edge = Math.Max(station.Edge, -Ground(b.Right0 + b.Width * i / 4, b.Up0 + b.Depth * k / 4));
        }
        // the control cabins last, clear of all that, their own station's too
        int moved = 0, usual = 0;
        var stuck = new List<string>();
        foreach (var (line, end) in open)
        {
            var station = line.Ends[end];
            var plan = Plan(line, end, station.Turn, station.Lane);
            var own = plan.Walks((_, _) => 0).Select(w => w.Area).Append(plan.Bounds).ToList();
            var bad = plan.BoothPlaces.Select((b, i) => Taken(line, end, b.Area) + (i > 0 && own.Exists(a => a.Overlaps(b.Area)) ? 10 : 0)).ToList();
            if (bad[0] > 0) usual++;
            station.Booth = bad.IndexOf(bad.Min());
            if (station.Booth > 0) moved++;
            if (bad.Min() > 0) stuck.Add($"{line.Osm?.Name ?? "no name"} {(end == 0 ? "bottom" : "top")} {bad.Min():0.00}");
            Built(line, end, plan.BoothPlaces[station.Booth].Area);
        }
        Console.WriteLine($"ropeways: {usual} control cabins would stand in a wall or in another lift's way, {moved} moved, {stuck.Count} still do: {string.Join("; ", stuck)}");
        var hit = open.Where(o => TypeOf(o.Line) != "cable_car" && Turn(o.Line) is var c && Share(o.Line.Ends[o.End].Walls, c.R0, 0, c.R1, c.P1) > Slight).ToList();
        Console.WriteLine($"ropeways: at {hit.Count} ends the carriers turn through a neighbour's wall: {string.Join("; ", hit.Select(o => $"{o.Line.Osm?.Name ?? "no name"} {TypeOf(o.Line)} {(o.End == 0 ? "bottom" : "top")} {o.Line.End(o.End).E:0} {o.Line.End(o.End).N:0}"))}");
        Console.WriteLine($"ropeways: of {open.Count} open stations {turned} have their queue in another place, {shorter} a shorter queue or exit");
        foreach (var kind in open.GroupBy(o => TypeOf(o.Line) is var t && t is "chair_lift" or "cable_car" or "gondola" ? t + (o.End == 0 ? ", bottom" : ", top") : "drag lifts" + (o.End == 0 ? ", bottom" : ", top")))
            Console.WriteLine($"  {kind.Key,-20} {kind.Count(),5}  deck over 1.5 m {kind.Count(o => o.Line.Ends[o.End].Deck > 1.5),4}, 3 m {kind.Count(o => o.Line.Ends[o.End].Deck > 3),4}  edge over 1.5 m {kind.Count(o => o.Line.Ends[o.End].Edge > 1.5),4}, 3 m {kind.Count(o => o.Line.Ends[o.End].Edge > 3),4}");
        foreach (var (what, height) in new (string, Func<Station, double>)[] { ("a way's deck", s => s.Deck), ("a platform's edge", s => s.Edge) })
            Console.WriteLine($"ropeways: {what} is over 1.5 m high at {open.Count(o => height(o.Line.Ends[o.End]) > 1.5)} of them, over 3 m at {open.Count(o => height(o.Line.Ends[o.End]) > 3)}, over {LiftWalk.TooHigh} m at {open.Count(o => height(o.Line.Ends[o.End]) > LiftWalk.TooHigh)}");
    }

    /// <summary>A station as the game lays it out with this queue, without a hall.</summary>
    private static LiftStationPlan Plan(Line line, int end, int turn, double length)
    {
        var info = Info(line) with { Back0 = null, Back1 = null, Hall0 = null, Hall1 = null };   // these are the line's points already
        info = end == 0 ? info with { Turn0 = turn, Long0 = double.IsNaN(length) ? null : (float)length } : info with { Turn1 = turn, Long1 = double.IsNaN(length) ? null : (float)length };
        return Plan(line, end, info);
    }

    /// <summary>The station as the game builds it.</summary>
    private static LiftStationPlan Final(Line line, int end) => Plan(line, end, Info(line) with { Back0 = null, Back1 = null });   // these are the line's points already

    private static LiftStationPlan Plan(Line line, int end, RopewayInfo info)
    {
        var model = new RopewayLine(line.Class switch { "Sesselbahn" => RopewayKind.Chair, "Skilift" => RopewayKind.TBar, _ => RopewayKind.Gondola },
            [.. line.P.Select(p => p.E)], [.. line.P.Select(p => p.N)], [.. line.P.Select(p => (float)p.Z)]) { TwinGap = (float)line.Gap };
        model.Apply(info);
        return LiftStationPlan.Of(model, end == 1);
    }

    private static bool Cabins(Line line) => TypeOf(line) is "gondola" or "mixed_lift" or "cable_car";

    // ---- out ---------------------------------------------------------------------------------

    private static string TypeOf(Line line) => line.Osm?.Type ?? line.Class switch
    {
        "Luftseilbahn" => "cable_car", "Gondelbahn" => "gondola", "Sesselbahn" => "chair_lift", _ => "drag_lift",
    };

    private static float[]? Walls(Station s) => s is { Closed: true, Hall: { } h } ? [h.Right0, h.Up0, h.Right1, h.Up1] : null;

    private static bool? Roof(Station s) => !s.Closed && s.Off <= 0 && s.Building is "Offenes Gebaeude" or "Flugdach" ? true : null;

    private static RopewayInfo Info(Line line)
    {
        static float? Metres(double z) => double.IsNaN(z) ? null : (float)Math.Round(z, 1);
        var (a, b) = (line.Ends[0].Map ?? (line.P[0].E, line.P[0].N), line.Ends[1].Map ?? (line.P[^1].E, line.P[^1].N));
        return (line.Osm ?? new RopewayInfo(0, 0, 0, 0, TypeOf(line), 0, 0, null, "")) with
        {
            E0 = Math.Round(a.E, 1), N0 = Math.Round(a.N, 1), E1 = Math.Round(b.E, 1), N1 = Math.Round(b.N, 1),
            Access = line.Disused ? "disused" : line.Service ? "private" : line.Osm?.Access,
            Ground0 = Metres(line.Ends[0].Ground), Ground1 = Metres(line.Ends[1].Ground),
            Mast0 = Metres(line.Ends[0].Mast), Mast1 = Metres(line.Ends[1].Mast),
            Closed0 = line.Ends[0].Closed ? true : null, Closed1 = line.Ends[1].Closed ? true : null,
            Roof0 = Roof(line.Ends[0]), Roof1 = Roof(line.Ends[1]),
            Island = line.Island ? true : null, Only = line.Only, Room0 = Metres(line.Ends[0].Room), Room1 = Metres(line.Ends[1].Room),
            Turn0 = line.Ends[0].Turn > 0 ? line.Ends[0].Turn : null, Turn1 = line.Ends[1].Turn > 0 ? line.Ends[1].Turn : null,
            Back0 = line.Ends[0].Back > 0 ? (float)line.Ends[0].Back : null, Back1 = line.Ends[1].Back > 0 ? (float)line.Ends[1].Back : null,
            Down0 = line.Ends[0].Down.Count > 0 ? [.. line.Ends[0].Down] : null, Down1 = line.Ends[1].Down.Count > 0 ? [.. line.Ends[1].Down] : null,
            Booth0 = line.Ends[0].Booth > 0 ? line.Ends[0].Booth : null, Booth1 = line.Ends[1].Booth > 0 ? line.Ends[1].Booth : null,
            Long0 = Metres(line.Ends[0].Lane), Long1 = Metres(line.Ends[1].Lane), Side0 = line.Ends[0].Side, Side1 = line.Ends[1].Side,
            Next = line.P.Count > 2 && (Cabins(line) || line.Ends.Any(s => Walls(s) != null)) ? [.. new[] { line.P[1].E, line.P[1].N, line.P[^2].E, line.P[^2].N }.Select(v => Math.Round(v, 1))] : null,
            Gap = line.Gap > 0 && (Cabins(line) || line.Ends.Any(s => Walls(s) != null)) ? (float)Math.Round(line.Gap, 1) : null,
            Land0 = line.Ends[0].Land > 0 ? line.Ends[0].Land : null, Land1 = line.Ends[1].Land > 0 ? line.Ends[1].Land : null,
            Sign0 = line.Ends[0].Sign > 0 ? line.Ends[0].Sign : null, Sign1 = line.Ends[1].Sign > 0 ? line.Ends[1].Sign : null,
            Ahead0 = line.Ends[0].Hall != null && line.Ends[0].Ahead > 0 ? (float)line.Ends[0].Ahead : null, Ahead1 = line.Ends[1].Hall != null && line.Ends[1].Ahead > 0 ? (float)line.Ends[1].Ahead : null,
            Small = line.Tight ? true : null, Hall0 = Walls(line.Ends[0]), Hall1 = Walls(line.Ends[1]), Doors0 = line.Ends[0].Hall != null ? line.Ends[0].Doors : null, Doors1 = line.Ends[1].Hall != null ? line.Ends[1].Doors : null,
        };
    }

    /// <summary>One row per lift: the acceptance list for its stations. <c>odd</c> says what may need a look.</summary>
    private static void Survey(List<Line> lines, string file)
    {
        var csv = new StringBuilder("e,n,tlm_class,type,name,osm,access,length_m,rise_m,minutes,seats,capacity,detachable,bubble,heating,twins,mid_stations,pylons,vertices");
        foreach (string end in new[] { "bottom", "top" })
            csv.Append($",{end}_station,{end}_building,{end}_long_m,{end}_wide_m,{end}_cable_above_ground_m,{end}_ground_fall_m,{end}_mast_m,{end}_least_under_carrier_m,{end}_next_lift_m,{end}_queue,{end}_queue_m,{end}_deck_m,{end}_platform_edge_m");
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
                if (s.Beside != "") odd.Add($"{where}: closed for {s.Beside.Replace("\"", "")} beside it");
                if (s.Back > 0) odd.Add($"{where}: ends {F(s.Back)} m before the map's end");
                if (s.Down.Count > 0) odd.Add($"{where}: {s.Down.Count / 2} shed(s) taken down");
                if (cable is < 1 or > 12) odd.Add($"{where}: cable {F(cable)} m above the ground");
                if (s.Clear < 0.3) odd.Add($"{where}: only {F(s.Clear)} m under a carrier");
                if (line.Only is { } only && end == 0) odd.Add("boarded on the " + (only == 0 ? "right" : "left") + " track alone");
                if (line.Island && end == 0) odd.Add("boarded between the tracks");
                if (s.Room < 6) odd.Add($"{where}: only {F(s.Room)} m free behind it");
                if (s.Side is { } one) odd.Add($"{where}: on the {(one == 0 ? "right" : "left")} side alone");
                if (s.Deck > 3) odd.Add($"{where}: a deck {F(s.Deck)} m high");
                if (s.Edge > 3) odd.Add($"{where}: a platform's edge {F(s.Edge)} m high");
                if (s.Fall > 4) odd.Add($"{where}: steep ground");
                if (s.Other < 15) odd.Add($"{where}: another lift {F(s.Other)} m away");
                if (s.Building == "" && line.Class is "Gondelbahn" or "Luftseilbahn" && s.Building == "") odd.Add($"{where}: no building");
                if (s.Hall is { } h) odd.Add($"{where}: a hall {F(h.Width)} by {F(h.Depth)} m{(s.Doors != null ? ", its doors moved" : "")}");
                cells.AddRange([s.Closed ? s.Hall != null ? "hall" : "closed" : "open", s.Building, F(s.Long), F(s.Wide), F(cable), F(s.Fall), F(s.Mast - s.Ground), F(s.Clear), F(s.Other), s.Closed ? "" : s.Turn.ToString(CultureInfo.InvariantCulture), F(s.Lane), F(s.Deck), F(s.Edge)]);
            }
            csv.AppendLine(string.Join(",", cells) + ",\"" + string.Join("; ", odd) + "\"");
        }
        File.WriteAllText(file, csv.ToString());
        static string F(double v) => double.IsNaN(v) ? "" : v.ToString("0.#", CultureInfo.InvariantCulture);
    }
}
