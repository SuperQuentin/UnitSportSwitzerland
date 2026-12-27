using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Data.Sqlite;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// Shooting ranges (#2407): every swissTLM3D target line (<c>tlm_bauten_sportbaute_lin</c>, <c>Scheibenstand</c>) with the
/// firing line facing it, written to <c>shooting_ranges.tsv.gz</c>, which the game embeds (<c>src/ShootingRange/ShootingRanges.cs</c>).
///
/// <para>
/// swissTLM3D draws the targets and not where the shooters stand. The firing house is a building footprint whose front edge
/// looks at the line (<see cref="ShootingRangeMatcher"/>); the evidence that it is the firing house comes from two more
/// sources: swissTLM3D maps the shooting buildings themselves (<c>nutzung = Schiessstand</c>, named like
/// <c>Frauenfeld Schollenholz 300/50/25m</c>, which also lists the facility's distances) and OpenStreetMap <c>sport=shooting</c>.
/// A line with no convincing house keeps its targets and has no firing line: none is invented.
/// </para>
/// </summary>
public static class ShootingRangeStage
{
    private const double Reach = 430;              // m round a line the footprints are read
    private const double SiteReach = 150;          // m: a mapped shooting building or an OSM feature this near belongs to the line's site
    private const double ClusterGap = 80;          // m between target lines of one facility
    private const double HouseGap = 25;            // m between firing houses of one facility
    private static readonly string[] Skipped = ["Lagertank", "Hochkamin", "Kuehlturm", "Lueftungsschacht", "Unterirdisches Gebaeude", "Verbindungsbruecke", "Im Bau"];

    private sealed record OsmFeature(string Name, double[] E, double[] N, bool Closed)
    {
        public double Distance(double e, double n)
        {
            if (E.Length == 1) return Math.Sqrt((E[0] - e) * (E[0] - e) + (N[0] - n) * (N[0] - n));
            if (Closed && Inside(e, n)) return 0;
            double best = double.MaxValue;
            for (int i = 0; i + 1 < E.Length; i++)
                best = Math.Min(best, ShootingRangeMatcher.PointToSegment(e, n, E[i], N[i], E[i + 1], N[i + 1]));
            return best;
        }

        private bool Inside(double e, double n)
        {
            bool inside = false;
            for (int i = 0, j = E.Length - 1; i < E.Length; j = i++)
                if ((N[i] > n) != (N[j] > n) && e < (E[j] - E[i]) * (n - N[i]) / (N[j] - N[i]) + E[i]) inside = !inside;
            return inside;
        }
    }

    private sealed class Item
    {
        public RangeLine Line;
        public List<RangeBuilding> Near = new();
        public List<FiringCandidate> Candidates = new();
        /// <summary>The line's mapped shooting buildings (<c>nutzung = Schiessstand</c>) round it, and the distances those within reach of its middle list.</summary>
        public List<RangeBuilding> Ranges = new();
        public HashSet<int> Listed = new();
        public string Site = "";
        public bool OsmAtTargets;
        // the pick
        public FiringCandidate? Pick;
        public int Distance;
        public ShootingConfidence Confidence;
        public (double E, double N) FireA, FireB;
        public string Facility = "";
        public string Name = "";
    }

    public static int Run(string tlm, string pbf, string outFile, int jobs)
    {
        var sw = Stopwatch.StartNew();
        var items = ReadLines(tlm);
        Console.WriteLine($"shooting ranges: {items.Count} target lines read ({sw.Elapsed.TotalSeconds:F0} s)");
        var osm = ReadOsm(pbf, jobs);
        Console.WriteLine($"shooting ranges: {osm.Count} OSM sport=shooting features ({sw.Elapsed.TotalSeconds:F0} s)");

        // footprints round each line, shared between lines by uuid
        var cache = new ConcurrentDictionary<string, RangeBuilding?>();
        var conns = new ThreadLocal<SqliteConnection>(() => GeoPackageReader.Open(tlm), true);
        Parallel.For(0, items.Count, new ParallelOptions { MaxDegreeOfParallelism = jobs }, i =>
        {
            var it = items[i];
            it.Near = Footprints(conns.Value!, it.Line, cache);
        });
        foreach (var c in conns.Values) c.Dispose();
        Console.WriteLine($"shooting ranges: {cache.Count} footprints near the lines ({sw.Elapsed.TotalSeconds:F0} s)");

        var controls = new Controls();
        Parallel.For(0, items.Count, new ParallelOptions { MaxDegreeOfParallelism = jobs }, i =>
        {
            var it = items[i];
            it.Candidates = ShootingRangeMatcher.Candidates(it.Line, it.Near);
            controls.Add(true, it.Candidates);
            var rng = new Random(Stable(it.Line.Id));
            for (int k = 0; k < Controls.Draws; k++)
                controls.Add(false, ShootingRangeMatcher.Candidates(it.Line.Rotated(rng.Next(30, 151)), it.Near));
        });
        Console.WriteLine($"shooting ranges: candidates found ({sw.Elapsed.TotalSeconds:F0} s)");

        foreach (var it in items) Evidence(it, osm);
        foreach (var it in items) Choose(it, osm);
        Corroborate(items);
        var records = Build(items, osm);

        records = records.OrderBy(r => r.TargetA.E).ThenBy(r => r.TargetA.N).ThenBy(r => r.Id, StringComparer.Ordinal).ToList();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outFile))!);
        using (var fs = File.Create(outFile))
            ShootingRangeFormat.Write(fs, $"tlm={Path.GetFileName(tlm)} osm={Path.GetFileName(pbf)}", records);

        Console.WriteLine($"shooting ranges: {records.Count} rows -> {outFile} ({sw.Elapsed.TotalSeconds:F0} s)");
        Report(items, records, controls);
        return 0;
    }

    private static List<Item> ReadLines(string tlm)
    {
        using var conn = GeoPackageReader.Open(tlm);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "select uuid, geom from tlm_bauten_sportbaute_lin where objektart = 'Scheibenstand' order by uuid";
        var items = new List<Item>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var lines = GeoPackageReader.ParseLines((byte[])r.GetValue(1));
            if (lines.Count != 1 || lines[0].Count < 2) throw new InvalidDataException($"target line {r.GetString(0)}: {lines.Count} polylines");
            var p = lines[0];
            int last = p.Count - 1;   // a line with a bend is taken end to end: its chord is what the shooters face
            items.Add(new Item { Line = new RangeLine(r.GetString(0), p.E[0], p.N[0], p.Z[0], p.E[last], p.N[last], p.Z[last]) });
        }
        return items;
    }

    private static List<OsmFeature> ReadOsm(string pbf, int jobs)
    {
        static bool Shooting(Dictionary<string, string> t) => t.TryGetValue("sport", out var s) && s.Split(';').Any(v => v.Trim() == "shooting");
        var keys = new HashSet<string> { "sport", "name" };
        var first = PbfReader.Read(pbf, jobs, new PbfReader.Filter
        {
            KeepNode = (_, _) => false, KeepWay = Shooting, WayTags = keys,
            KeepTaggedNode = Shooting, NodeTags = keys, TaggedNodesAnywhere = true,
        });
        var refs = first.Ways.SelectMany(w => w.Refs).ToHashSet();
        var nodes = PbfReader.Read(pbf, jobs, new PbfReader.Filter
        {
            KeepNode = (_, _) => false, KeepNodeId = refs.Contains, KeepWay = _ => false, WayTags = keys,
        }).Nodes;
        var geo = GeoInput.NoGround;
        var list = new List<OsmFeature>();
        foreach (var n in first.TaggedNodes)
        {
            var (e, nn) = geo.ToLv95(n.Lat, n.Lon);
            list.Add(new OsmFeature(n.Tags.GetValueOrDefault("name") ?? "", [e], [nn], false));
        }
        foreach (var w in first.Ways)
        {
            var pts = w.Refs.Where(nodes.ContainsKey).Select(x => geo.ToLv95(nodes[x].Lat, nodes[x].Lon)).ToList();
            if (pts.Count < 2) continue;
            list.Add(new OsmFeature(w.Tags.GetValueOrDefault("name") ?? "", pts.Select(p => p.E).ToArray(), pts.Select(p => p.N).ToArray(),
                w.Refs[0] == w.Refs[^1] && pts.Count >= 4));
        }
        // Switzerland's box only (the extract carries a strip of its neighbours); deterministic order
        list.RemoveAll(f => f.E[0] < 2480000 || f.E[0] > 2840000 || f.N[0] < 1070000 || f.N[0] > 1300000);
        return list.OrderBy(f => f.E[0]).ThenBy(f => f.N[0]).ThenBy(f => f.Name, StringComparer.Ordinal).ToList();
    }

    private static List<RangeBuilding> Footprints(SqliteConnection conn, RangeLine line, ConcurrentDictionary<string, RangeBuilding?> cache)
    {
        var list = new List<RangeBuilding>();
        using var cmd = GeoPackageReader.BboxQuery(conn, "tlm_bauten_gebaeude_footprint", "geom", ["uuid", "objektart", "nutzung", "name"],
            Math.Min(line.AE, line.BE) - Reach, Math.Min(line.AN, line.BN) - Reach, Math.Max(line.AE, line.BE) + Reach, Math.Max(line.AN, line.BN) + Reach);
        using var r = cmd.ExecuteReader();
        var seen = new HashSet<string>();
        while (r.Read())
        {
            string id = r.GetString(0), kind = r.IsDBNull(1) ? "" : r.GetString(1);
            if (Skipped.Contains(kind) || !seen.Add(id)) continue;
            var b = cache.GetOrAdd(id, _ =>
            {
                var rings = GeoPackageReader.ParsePolygons((byte[])r.GetValue(4));
                if (rings.Count == 0 || rings[0].Count < 4) return null;
                var xyz = rings[0].Xyz;
                int n = rings[0].Count;
                return new RangeBuilding(id, kind, !r.IsDBNull(2) && r.GetString(2).Contains("Schiessstand"), r.IsDBNull(3) ? "" : r.GetString(3),
                    Enumerable.Range(0, n).Select(k => xyz[k * 3]).ToArray(), Enumerable.Range(0, n).Select(k => xyz[k * 3 + 1]).ToArray(),
                    Enumerable.Range(0, n).Select(k => xyz[k * 3 + 2]).ToArray());
            });
            if (b != null) list.Add(b);
        }
        // the same order whichever thread read it
        list.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        return list;
    }

    /// <summary>What the site says: the distances its mapped shooting buildings list, their name, and whether OSM maps shooting at the targets.</summary>
    private static void Evidence(Item it, List<OsmFeature> osm)
    {
        double me = (it.Line.AE + it.Line.BE) / 2, mn = (it.Line.AN + it.Line.BN) / 2, reach = SiteReach + it.Line.Length / 2;
        double best = double.MaxValue;
        it.Ranges = it.Near.Where(b => b.Range).ToList();
        foreach (var b in it.Ranges)
        {
            double d = ShootingRangeMatcher.PointToOutline(b, me, mn);
            if (d > reach) continue;
            foreach (int m in ShootingRangeMatcher.ListedDistances(b.Name)) it.Listed.Add(m);
            if (d < best || (d == best && string.CompareOrdinal(b.Name, it.Site) < 0)) { best = d; it.Site = b.Name; }
        }
        it.OsmAtTargets = osm.Any(f => f.Distance(me, mn) <= reach);
    }

    /// <summary>The distances the mapped shooting buildings within <see cref="SiteReach"/> of a point list in their names, with the line's own.</summary>
    private static HashSet<int> ListedNear(Item it, double e, double n)
    {
        var listed = new HashSet<int>(it.Listed);
        foreach (var b in it.Ranges)
            if (ShootingRangeMatcher.PointToOutline(b, e, n) <= SiteReach)
                foreach (int d in ShootingRangeMatcher.ListedDistances(b.Name)) listed.Add(d);
        return listed;
    }

    /// <summary>
    /// What says a candidate is the firing house: <see cref="ShootingConfidence.Mapped"/>, <see cref="ShootingConfidence.Corroborated"/>,
    /// <see cref="ShootingConfidence.Unresolved"/> for the geometry alone (kept until the facility's other lines are heard: it is no better than
    /// the chance rate), null for a distance nothing allows.
    /// </summary>
    private static ShootingConfidence? Tier(Item it, FiringCandidate c, int d, List<OsmFeature> osm)
    {
        var (a, b) = ShootingRangeMatcher.FiringEnds(it.Line, c, d);
        double fe = (a.E + b.E) / 2, fn = (a.N + b.N) / 2;
        var listed = ListedNear(it, fe, fn);
        if (c.Building.Range) foreach (int m in ShootingRangeMatcher.ListedDistances(c.Building.Name)) listed.Add(m);
        bool standard = ShootingRangeMatcher.Standard.Contains(d), says = listed.Contains(d);
        if (!standard && !says) return null;
        // a shooting building of the map is the front edge, and its site lists the distance (or lists none: then a standard one)
        if (c.Building.Range && (listed.Count == 0 ? standard : says)) return ShootingConfidence.Mapped;
        if (says || osm.Any(f => f.Distance(fe, fn) <= SiteReach)) return ShootingConfidence.Corroborated;
        return ShootingConfidence.Unresolved;
    }

    private static void Choose(Item it, List<OsmFeature> osm)
    {
        (ShootingConfidence Tier, double Error, double Overlap, FiringCandidate C, int D)? best = null;
        foreach (int d in ShootingRangeMatcher.Standard.Concat(it.Ranges.SelectMany(r => ShootingRangeMatcher.ListedDistances(r.Name))).Distinct().Order())
        {
            if (ShootingRangeMatcher.Best(it.Candidates, d) is not { } c) continue;
            if (Tier(it, c, d, osm) is not { } tier) continue;
            double err = Math.Abs(c.Distance - d) / ShootingRangeMatcher.Tolerance(d);
            if (best is not { } b || tier > b.Tier || (tier == b.Tier && (err < b.Error - 1e-9 || (Math.Abs(err - b.Error) <= 1e-9 && c.Overlap > b.Overlap))))
                best = (tier, err, c.Overlap, c, d);
        }
        if (best is not { } p) return;
        // matched on one edge, stored over the whole facade it belongs to (the evidence above was weighed at the edge)
        var (u0, u1) = ShootingRangeMatcher.Facade(it.Line, p.C, it.Near);
        it.Pick = p.C with { U0 = u0, U1 = u1, Overlap = u1 - u0 }; it.Distance = p.D; it.Confidence = p.Tier;
        (it.FireA, it.FireB) = ShootingRangeMatcher.FiringEnds(it.Line, it.Pick, p.D);
    }

    /// <summary>
    /// Target lines of one facility lie within <see cref="ClusterGap"/> of each other. A line with only its geometry is
    /// corroborated when a corroborated or mapped line of its facility fires from the same house, or one within
    /// <see cref="HouseGap"/> of it; otherwise it is dropped, for geometry alone is no better than chance (aerial check, note).
    /// Then the facility ids.
    /// </summary>
    private static void Corroborate(List<Item> items)
    {
        var group = Facilities(items, withHouses: false);
        var snapshot = items.Select(i => (i.Confidence, i.Pick)).ToArray();
        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            if (it.Pick == null || it.Confidence != ShootingConfidence.Unresolved) continue;
            for (int j = 0; j < items.Count; j++)
            {
                if (j == i || group[j] != group[i] || snapshot[j].Pick is not { } other || snapshot[j].Confidence < ShootingConfidence.Corroborated) continue;
                if (!ReferenceEquals(other.Building, it.Pick.Building) && ShootingRangeMatcher.Gap(it.Pick.Building, other.Building) > HouseGap) continue;
                it.Confidence = ShootingConfidence.Corroborated;
                break;
            }
            if (it.Confidence == ShootingConfidence.Unresolved) it.Pick = null;
        }
        var final = Facilities(items, withHouses: true);
        var smallest = new Dictionary<int, string>();
        for (int i = 0; i < items.Count; i++)
            if (!smallest.TryGetValue(final[i], out var s) || string.CompareOrdinal(items[i].Line.Id, s) < 0) smallest[final[i]] = items[i].Line.Id;
        for (int i = 0; i < items.Count; i++) items[i].Facility = smallest[final[i]];
    }

    private static int[] Facilities(List<Item> items, bool withHouses)
    {
        var parent = Enumerable.Range(0, items.Count).ToArray();
        int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
        void Union(int a, int b) => parent[Find(a)] = Find(b);
        // a sweep over E keeps it far from n squared
        var order = Enumerable.Range(0, items.Count).OrderBy(i => Math.Min(items[i].Line.AE, items[i].Line.BE)).ToArray();
        for (int a = 0; a < order.Length; a++)
        {
            var x = items[order[a]];
            double xMax = Math.Max(x.Line.AE, x.Line.BE);
            for (int b = a + 1; b < order.Length; b++)
            {
                var y = items[order[b]];
                if (Math.Min(y.Line.AE, y.Line.BE) > xMax + ClusterGap + 1) break;
                bool close = SegmentGap(x.Line, y.Line) <= ClusterGap;
                if (!close && withHouses && x.Pick != null && y.Pick != null)
                    close = ReferenceEquals(x.Pick.Building, y.Pick.Building) || ShootingRangeMatcher.Gap(x.Pick.Building, y.Pick.Building) <= HouseGap && SegmentGap(x.Line, y.Line) <= 2 * SiteReach;
                if (close) Union(order[a], order[b]);
            }
        }
        return Enumerable.Range(0, items.Count).Select(Find).ToArray();
    }

    private static double SegmentGap(RangeLine a, RangeLine b)
    {
        double g = double.MaxValue;
        g = Math.Min(g, ShootingRangeMatcher.PointToSegment(a.AE, a.AN, b.AE, b.AN, b.BE, b.BN));
        g = Math.Min(g, ShootingRangeMatcher.PointToSegment(a.BE, a.BN, b.AE, b.AN, b.BE, b.BN));
        g = Math.Min(g, ShootingRangeMatcher.PointToSegment(b.AE, b.AN, a.AE, a.AN, a.BE, a.BN));
        g = Math.Min(g, ShootingRangeMatcher.PointToSegment(b.BE, b.BN, a.AE, a.AN, a.BE, a.BN));
        return g;
    }

    private static List<ShootingRangeRecord> Build(List<Item> items, List<OsmFeature> osm)
    {
        var list = new List<ShootingRangeRecord>();
        foreach (var it in items)
        {
            var l = it.Line;
            var ta = ShootingPoint.FromLv95(l.AE, l.AN, l.AH);
            var tb = ShootingPoint.FromLv95(l.BE, l.BN, l.BH);
            double me = (l.AE + l.BE) / 2, mn = (l.AN + l.BN) / 2;
            if (it.Pick == null)
            {
                list.Add(new ShootingRangeRecord(l.Id, ta, tb, 0, ShootingSide.None, null, null, it.Facility, ShootingConfidence.Unresolved,
                    NameNear(osm, me, mn), it.Site));
                continue;
            }
            var c = it.Pick;
            double fe = (it.FireA.E + it.FireB.E) / 2, fn = (it.FireA.N + it.FireB.N) / 2;
            string site = c.Building.Range ? c.Building.Name : SiteNear(it, fe, fn);
            list.Add(new ShootingRangeRecord(l.Id, ta, tb, it.Distance, c.Side > 0 ? ShootingSide.Left : ShootingSide.Right,
                ShootingPoint.FromLv95(it.FireA.E, it.FireA.N, c.Z), ShootingPoint.FromLv95(it.FireB.E, it.FireB.N, c.Z),
                it.Facility, it.Confidence, NameNear(osm, fe, fn), site));
        }
        return list;
    }

    /// <summary>The name of the nearest mapped shooting building to the targets' middle or a firing line's, else the line's own site.</summary>
    private static string SiteNear(Item it, double fe, double fn) =>
        it.Ranges.Select(b => (b.Name, D: ShootingRangeMatcher.PointToOutline(b, fe, fn))).Where(x => x.D <= SiteReach)
            .OrderBy(x => x.D).ThenBy(x => x.Name, StringComparer.Ordinal).Select(x => x.Name).FirstOrDefault() ?? it.Site;

    /// <summary>The nearest named OpenStreetMap shooting feature within <see cref="SiteReach"/>, else empty.</summary>
    private static string NameNear(List<OsmFeature> osm, double e, double n) =>
        osm.Where(f => f.Name.Length > 0).Select(f => (f.Name, D: f.Distance(e, n))).Where(x => x.D <= SiteReach)
            .OrderBy(x => x.D).ThenBy(x => x.Name, StringComparer.Ordinal).Select(x => x.Name).FirstOrDefault() ?? "";

    /// <summary>A stable seed from an id (string.GetHashCode changes between runs).</summary>
    private static int Stable(string s)
    {
        uint h = 2166136261;
        foreach (char c in s) h = (h ^ c) * 16777619;
        return (int)(h & 0x7fffffff);
    }

    /// <summary>
    /// How often some building front edge faces a line at a distance, for the real lines and for the same lines turned at
    /// random: the chance rate of a distance (a village has some building at nearly every distance).
    /// </summary>
    private sealed class Controls
    {
        public const int Draws = 3;
        public static readonly int[] Distances = [15, 20, 25, 30, 35, 37, 40, 45, 50, 55, 60, 70, 80, 90, 100, 120, 150, 180, 200, 220, 250, 300, 350];
        public readonly int[] Real = new int[Distances.Length], Turned = new int[Distances.Length];
        public readonly int[] RealBins = new int[84], TurnedBins = new int[84];
        public int RealLines, TurnedLines;

        public void Add(bool real, List<FiringCandidate> cands)
        {
            var hits = real ? Real : Turned;
            lock (hits)
            {
                if (real) RealLines++; else TurnedLines++;
                for (int i = 0; i < Distances.Length; i++)
                    if (cands.Any(c => Math.Abs(c.Distance - Distances[i]) <= ShootingRangeMatcher.Tolerance(Distances[i]))) hits[i]++;
                var bins = real ? RealBins : TurnedBins;
                foreach (int k in cands.Select(c => (int)(c.Distance / 5)).Where(k => k < bins.Length).Distinct()) bins[k]++;
            }
        }
    }

    private static void Report(List<Item> items, List<ShootingRangeRecord> rows, Controls c)
    {
        Console.WriteLine("shooting ranges by distance and confidence:");
        foreach (var g in rows.GroupBy(r => r.DistanceM).OrderBy(g => g.Key))
            Console.WriteLine($"  {g.Key,4} m: {g.Count(),5}  " + string.Join(", ", g.GroupBy(r => r.Confidence).OrderBy(x => x.Key).Select(x => $"{x.Key} {x.Count()}")));
        Console.WriteLine("shooting ranges by confidence: " + string.Join(", ", rows.GroupBy(r => r.Confidence).OrderBy(x => x.Key).Select(x => $"{x.Key} {x.Count()}")));
        Console.WriteLine($"shooting ranges: {items.Count(i => i.Listed.Count > 0)} lines with a mapped shooting building near, {items.Count(i => i.OsmAtTargets)} with OSM sport=shooting near, "
            + $"{rows.Select(r => r.Facility).Distinct().Count()} facilities, {rows.Count(r => r.Name.Length > 0)} named by OSM, {rows.Count(r => r.Site.Length > 0)} with a site name");
        Console.WriteLine("shooting ranges: lines by evidence near (mapped shooting building / OSM): " + string.Join(", ",
            items.GroupBy(i => (Mapped: i.Listed.Count > 0, Osm: i.OsmAtTargets)).OrderBy(g => g.Key)
                .Select(g => $"{(g.Key.Mapped ? "mapped" : "-")}+{(g.Key.Osm ? "osm" : "-")} {g.Count()} ({g.Count(i => i.Pick != null)} resolved)")));
        Console.WriteLine("shooting ranges: listed distances near lines: " + string.Join(", ", items.SelectMany(i => i.Listed).GroupBy(x => x).OrderBy(g => g.Key).Select(g => $"{g.Key} m x{g.Count()}")));
        Console.WriteLine("chance control: lines with a clear facing building edge at a distance, real vs turned at random (x" + Controls.Draws + "):");
        for (int i = 0; i < Controls.Distances.Length; i++)
            Console.WriteLine($"  {Controls.Distances[i],4} m +-{ShootingRangeMatcher.Tolerance(Controls.Distances[i])}: real {100.0 * c.Real[i] / c.RealLines,5:F1} %  turned {100.0 * c.Turned[i] / c.TurnedLines,5:F1} %");
        Console.WriteLine("edge distance histogram (5 m bins, share of lines with an edge in the bin): bin real% turned%");
        for (int k = 1; k < c.RealBins.Length; k++)
            Console.WriteLine($"  {k * 5,3}-{k * 5 + 5,3}: {100.0 * c.RealBins[k] / c.RealLines,5:F1} {100.0 * c.TurnedBins[k] / c.TurnedLines,5:F1}");
        // how far from its listed distances a mapped shooting building's front edge lies, and how turned it is (angles up to 30 degrees)
        var offsets = new List<(double Offset, double Angle, int D)>();
        foreach (var it in items)
        {
            (double Offset, double Angle, int D)? best = null;
            foreach (var cand in ShootingRangeMatcher.Candidates(it.Line, it.Ranges.Count == 0 ? Array.Empty<RangeBuilding>() : it.Near, 420, 30).Where(x => x.Building.Range))
                foreach (int d in ShootingRangeMatcher.ListedDistances(cand.Building.Name).Concat(it.Listed).Distinct())
                    if (best is not { } b || Math.Abs(cand.Distance - d) < Math.Abs(b.Offset)) best = (cand.Distance - d, cand.AngleDeg, d);
            if (best is { } r) offsets.Add(r);
        }
        Console.WriteLine($"mapped shooting building's front edge vs its nearest listed distance (n={offsets.Count} lines): offset m (<= 100 m listed) " + string.Join(" ",
            offsets.Where(o => o.D <= 100).GroupBy(o => (int)Math.Floor(o.Offset)).Where(g => g.Key is >= -16 and <= 15).OrderBy(g => g.Key).Select(g => $"{g.Key}:{g.Count()}")));
        Console.WriteLine("  (>= 150 m listed, 2 m bins) " + string.Join(" ",
            offsets.Where(o => o.D >= 150).GroupBy(o => (int)Math.Floor(o.Offset / 2) * 2).Where(g => g.Key is >= -40 and <= 38).OrderBy(g => g.Key).Select(g => $"{g.Key}:{g.Count()}")));
        Console.WriteLine("  angle of those within 4 m (<=100) or 12 m (>=150): " + string.Join(" ",
            offsets.Where(o => Math.Abs(o.Offset) <= ShootingRangeMatcher.Tolerance(o.D)).GroupBy(o => (int)o.Angle / 5 * 5).OrderBy(g => g.Key).Select(g => $"{g.Key}:{g.Count()}")));
        Console.WriteLine("target line length by distance (m): " + string.Join("; ", rows.Where(r => r.DistanceM > 0).GroupBy(r => r.DistanceM).OrderBy(g => g.Key).Select(g =>
        {
            var len = g.Select(r => Dist(r.TargetA, r.TargetB)).Order().ToList();
            return $"{g.Key} m n={len.Count} p10 {len[len.Count / 10]:F1} p50 {len[len.Count / 2]:F1} p90 {len[len.Count * 9 / 10]:F1}";
        })));
        Console.WriteLine("target line length histogram, 0.5 m bins up to 40 m, every distance: " + string.Join(" ",
            rows.GroupBy(r => (int)(Dist(r.TargetA, r.TargetB) * 2)).Where(g => g.Key < 80).OrderBy(g => g.Key).Select(g => $"{g.Key / 2.0:F1}:{g.Count()}")));
    }

    private static double Dist(ShootingPoint a, ShootingPoint b) => Math.Sqrt((a.E - b.E) * (a.E - b.E) + (a.N - b.N) * (a.N - b.N));
}
