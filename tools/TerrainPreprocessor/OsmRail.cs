using System.Diagnostics;
using System.Globalization;
using System.Text;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// The OSM rail overlay (#2063 phase 3, <c>docs/plans/rail-network.md</c>), written by the same <c>--osm-overlay</c> run as the
/// roads' (<see cref="OsmOverlay"/>): OSM's <c>railway=*</c> tracks conflated onto swissTLM3D's rail rows, which draw the same
/// tracks (90-95% of TLM samples within 0.5 m of an OSM track, measured on three regions), and only their attributes kept:
/// <c>railway usage service railway:track_ref maxspeed electrified gauge name</c>. TLM's geometry is never touched.
/// <list type="bullet">
/// <item><c>osm_rail.tsv</c>: rows keyed like <c>osm_overlay.tsv</c> (TLM <c>uuid</c>, <c>part</c>, and the interval in 2D metres along
/// that part from its first vertex), one per run of one OSM way along the row;</item>
/// <item><c>osm_rail_nodes.tsv</c>: switches, signals, buffer stops, level crossings and stations, each snapped onto the nearest
/// TLM rail row within <see cref="SnapM"/> (a signal's facing turned into that row's drawing direction), and platforms as their
/// outline (matched to tracks by the network stage, phase 5).</item>
/// </list>
/// Its own PBF pass with its own filter: the road overlay's reading is left as it is (shared with #2064).
/// </summary>
public static class OsmRail
{
    public const string FileName = "osm_rail.tsv", NodesFileName = "osm_rail_nodes.tsv", ReportName = "osm_rail_report.txt";

    /// <summary>Metres between the stations a TLM rail row is sampled at.</summary>
    private const double StepM = 5.0;
    /// <summary>An OSM track this close and this parallel to a TLM row is the same track.</summary>
    private const double ReachM = 1.5, MaxAngleDeg = 20.0;
    /// <summary>A run of one way is kept when this long, or covering half the row.</summary>
    private const double MinRunM = 10.0;
    /// <summary>A node is snapped onto the nearest rail row this close.</summary>
    public const double SnapM = 3.0;
    private const double Cell = 25.0;

    /// <summary>OSM's tracks: what a train or a tram runs on.</summary>
    public static readonly HashSet<string> Tracks = ["rail", "narrow_gauge", "light_rail", "subway", "tram", "funicular", "monorail"];

    internal static readonly HashSet<string> WayKeys =
    [
        "railway", "usage", "service", "railway:track_ref", "maxspeed", "electrified", "gauge", "name", "ref",
        "public_transport", "area", "height", "train", "tram", "level", "covered", "shelter",
    ];

    internal static readonly HashSet<string> NodeKeys =
    [
        "railway", "public_transport", "train", "name", "uic_ref", "ref", "railway:ref", "railway:switch",
        "railway:signal:direction", "railway:signal:main", "railway:signal:distant", "railway:signal:combined",
        "railway:signal:minor", "railway:signal:speed_limit", "railway:signal:shunting", "railway:signal:train_protection",
    ];

    /// <summary>A TLM rail row part: its key, means of transport (<c>verkehrsmittel</c>) and plan.</summary>
    public sealed record TlmRail(string Uuid, int Part, string Kind, double[] E, double[] N);

    /// <summary>An OSM way (track or platform) in LV95, its node ids one per vertex.</summary>
    public sealed record Way(long Id, double[] E, double[] N, long[] Refs, Dictionary<string, string> Tags)
    {
        public bool IsTrack => Tracks.Contains(Tags.GetValueOrDefault("railway", ""));
        public bool IsPlatform => Tags.GetValueOrDefault("railway") is "platform" or "platform_edge"
            || (Tags.GetValueOrDefault("public_transport") == "platform" && Tags.GetValueOrDefault("bus") != "yes"
                && (Tags.ContainsKey("train") || Tags.ContainsKey("tram") || Tags.ContainsKey("railway")));
    }

    public sealed record Point(long Id, double E, double N, Dictionary<string, string> Tags);

    /// <summary>A relation's tags kept: the ways' and its <c>type</c>.</summary>
    private static readonly HashSet<string> RelationKeys = [.. WayKeys, "type"];

    /// <summary>A platform mapped as an area of several ways (#2063 phase 5: Lausanne's SBB platforms).</summary>
    public static bool IsPlatformRelation(Dictionary<string, string> t) =>
        t.GetValueOrDefault("type") == "multipolygon"
        && (t.GetValueOrDefault("railway") is "platform" or "platform_edge" || t.GetValueOrDefault("public_transport") == "platform");

    /// <summary>
    /// A platform relation's outer rings (its outer member ways joined end to end, <see cref="OsmFields.JoinRings"/>), each a
    /// platform way with the relation's id and tags plus <c>osm_type=relation</c>; inner rings and rings with a node outside the
    /// read area are left out.
    /// </summary>
    public static List<Way> RelationPlatforms(long id, Dictionary<string, string> tags, IEnumerable<(string Role, long[] Refs)> members,
        Func<long, (double E, double N)?> at)
    {
        var outers = members.Where(m => m.Role != "inner").Select(m => m.Refs).ToList();
        var result = new List<Way>();
        var withType = new Dictionary<string, string>(tags) { ["osm_type"] = "relation" };
        foreach (var ring in OsmFields.JoinRings(outers))
        {
            var e = new double[ring.Length];
            var n = new double[ring.Length];
            bool whole = true;
            for (int i = 0; i < ring.Length && whole; i++)
            {
                if (at(ring[i]) is { } p) (e[i], n[i]) = p;
                else whole = false;
            }
            if (whole) result.Add(new Way(id, e, n, ring, withType));
        }
        return result;
    }

    /// <summary>One <c>osm_rail.tsv</c> row: a run of way <paramref name="Way"/> along [From, To] of a TLM part.</summary>
    public sealed record Row(string Uuid, int Part, double From, double To, long Way, bool SameDir, Dictionary<string, string> Tags);

    /// <summary>One <c>osm_rail_nodes.tsv</c> row.</summary>
    public sealed record NodeRow(string Kind, long Id, double E, double N, string Uuid, int Part, double Along, string Dir,
        string Value, string Ref, string Tags, string Outline);

    // ---- stage entry point -------------------------------------------------------------------

    /// <summary>Called by <see cref="OsmOverlay.Run"/> with its region: its own TLM and PBF reads, its own files beside the overlay.</summary>
    public static int Run(string pbfPath, string tlmGpkg, string tempDir, IReadOnlyCollection<TileId> tiles, int jobs, GeoInput geo)
    {
        var clock = Stopwatch.StartNew();
        double minE = tiles.Min(t => t.MinE), maxE = tiles.Max(t => t.MinE) + ChunkFormat.TileSizeM;
        double minN = tiles.Min(t => t.MinN), maxN = tiles.Max(t => t.MinN) + ChunkFormat.TileSizeM;
        var near = new TileRegion(tiles, TileRegion.RingM);
        Console.WriteLine("OSM rail overlay (#2063): reading swissTLM3D rail rows...");
        var tlm = LoadTlm(tlmGpkg, near);
        double tlmSec = clock.Elapsed.TotalSeconds;
        var (ways, points) = LoadOsm(pbfPath, minE - 200, minN - 200, maxE + 200, maxN + 200, near, jobs, geo);
        double osmSec = clock.Elapsed.TotalSeconds - tlmSec;
        var rows = Conflate(tlm, ways);
        bool Inside(double e, double n) => e >= minE && e <= maxE && n >= minN && n <= maxN;
        var nodes = Nodes(tlm, ways, points.Where(p => Inside(p.E, p.N)).ToList(), ways.Where(w => w.IsPlatform && Inside(w.E[0], w.N[0])).ToList());

        Directory.CreateDirectory(tempDir);
        string head = $"osm={Path.GetFileName(pbfPath)} tlm={Path.GetFileName(tlmGpkg)} bbox={minE:F0},{minN:F0},{maxE:F0},{maxN:F0}";
        File.WriteAllText(Path.Combine(tempDir, FileName), Format(rows, head));
        File.WriteAllText(Path.Combine(tempDir, NodesFileName), FormatNodes(nodes, head));
        string report = Report(tlm, rows, nodes) + string.Create(CultureInfo.InvariantCulture,
            $"timing: TLM {tlmSec:F1} s, OSM {osmSec:F1} s, total {clock.Elapsed.TotalSeconds:F1} s\n");
        File.WriteAllText(Path.Combine(tempDir, ReportName), report);
        Console.Write(report);
        Console.WriteLine($"OSM rail overlay: {rows.Count} intervals -> {FileName}, {nodes.Count} nodes and platforms -> {NodesFileName}");
        return 0;
    }

    private static List<TlmRail> LoadTlm(string gpkg, ISourceRegion region)
    {
        var lines = new List<TlmRail>();
        using var conn = GeoPackageReader.Open(gpkg);
        foreach (var r in GeoPackageReader.TileRows(conn, "tlm_oev_eisenbahn", "geom", ["uuid", "verkehrsmittel"], region))
        {
            if (r.IsDBNull(0) || r.IsDBNull(2)) continue;
            string uuid = r.GetString(0), kind = r.IsDBNull(1) ? "" : r.GetString(1);
            var parts = GeoPackageReader.ParseLines((byte[])r.GetValue(2));
            for (int p = 0; p < parts.Count; p++)
                if (parts[p].E.Length >= 2) lines.Add(new TlmRail(uuid, p, kind, parts[p].E, parts[p].N));
        }
        return lines;
    }

    private static (List<Way> Ways, List<Point> Points) LoadOsm(string pbf, double minE, double minN, double maxE, double maxN,
        TileRegion near, int jobs, GeoInput geo)
    {
        var corners = new[] { (minE, minN), (minE, maxN), (maxE, minN), (maxE, maxN) }.Select(c => GeoInput.ToLatLon(c.Item1, c.Item2)).ToList();
        double la0 = corners.Min(c => c.Lat), la1 = corners.Max(c => c.Lat), lo0 = corners.Min(c => c.Lon), lo1 = corners.Max(c => c.Lon);
        // pass 1 (#2063 phase 5): platforms mapped as multipolygon relations (Lausanne's), to learn which untagged ways are their outlines
        var relations = PbfReader.Read(pbf, jobs, new PbfReader.Filter
        {
            KeepNode = (_, _) => false, KeepWay = _ => false, WayTags = new HashSet<string>(),
            KeepRelation = IsPlatformRelation, RelationTags = RelationKeys,
        }).Relations;
        var memberWays = new HashSet<long>();
        foreach (var r in relations)
            foreach (var m in r.Members) if (m.Type == PbfReader.MemberType.Way) memberWays.Add(m.Ref);
        var data = PbfReader.Read(pbf, jobs, new PbfReader.Filter
        {
            KeepWayId = memberWays.Contains,
            KeepNode = (lat, lon) => lat >= la0 && lat <= la1 && lon >= lo0 && lon <= lo1 && Near(lat, lon),
            KeepWay = t => (t.TryGetValue("railway", out var r) && (Tracks.Contains(r) || r is "platform" or "platform_edge"))
                           || t.GetValueOrDefault("public_transport") == "platform",
            WayTags = WayKeys,
            KeepTaggedNode = t => t.ContainsKey("railway") || t.GetValueOrDefault("public_transport") == "stop_position",
            NodeTags = NodeKeys,
        });
        bool Near(double lat, double lon)
        {
            var (e, n) = SwissGeodesy.ToLv95(lat, lon);
            return near.Touches(e, n);
        }
        var ways = new List<Way>();
        foreach (var w in data.Ways)
        {
            var e = new List<double>();
            var n = new List<double>();
            var ids = new List<long>();
            void Flush()
            {
                if (e.Count >= 2) ways.Add(new Way(w.Id, e.ToArray(), n.ToArray(), ids.ToArray(), w.Tags));
                e.Clear(); n.Clear(); ids.Clear();
            }
            foreach (long id in w.Refs)
            {
                if (!data.Nodes.TryGetValue(id, out var ll)) { Flush(); continue; }
                var (pe, pn) = geo.ToLv95(ll.Lat, ll.Lon);
                e.Add(pe); n.Add(pn); ids.Add(id);
            }
            Flush();
        }
        // each platform relation's outer rings as platforms of their own, the relation's id and tags (inner rings ignored)
        var refsOf = new Dictionary<long, long[]>();
        foreach (var w in data.Ways) if (memberWays.Contains(w.Id)) refsOf[w.Id] = w.Refs;
        foreach (var r in relations)
            ways.AddRange(RelationPlatforms(r.Id, r.Tags, r.Members.Where(m => m.Type == PbfReader.MemberType.Way && refsOf.ContainsKey(m.Ref))
                .Select(m => (m.Role, refsOf[m.Ref])), id =>
                {
                    if (!data.Nodes.TryGetValue(id, out var ll)) return null;
                    var (pe, pn) = geo.ToLv95(ll.Lat, ll.Lon);
                    return (pe, pn);
                }));
        var points = data.TaggedNodes.Select(t =>
        {
            var (pe, pn) = geo.ToLv95(t.Lat, t.Lon);
            return new Point(t.Id, pe, pn, t.Tags);
        }).ToList();
        return (ways, points);
    }

    // ---- conflation (pure: --osm-check exercises it) -----------------------------------------

    private sealed class Grid
    {
        private readonly Dictionary<(int, int), List<(int Item, int Seg)>> _cells = new();
        public void Add(int item, int seg, double ae, double an, double be, double bn)
        {
            for (int x = (int)Math.Floor(Math.Min(ae, be) / Cell); x <= (int)Math.Floor(Math.Max(ae, be) / Cell); x++)
                for (int y = (int)Math.Floor(Math.Min(an, bn) / Cell); y <= (int)Math.Floor(Math.Max(an, bn) / Cell); y++)
                {
                    if (!_cells.TryGetValue((x, y), out var l)) _cells[(x, y)] = l = new();
                    l.Add((item, seg));
                }
        }
        public IEnumerable<(int Item, int Seg)> Near(double e, double n)
        {
            int cx = (int)Math.Floor(e / Cell), cy = (int)Math.Floor(n / Cell);
            for (int x = cx - 1; x <= cx + 1; x++)
                for (int y = cy - 1; y <= cy + 1; y++)
                    if (_cells.TryGetValue((x, y), out var l)) foreach (var v in l) yield return v;
        }
    }

    /// <summary>Distance from (pe, pn) to segment a-b, the parameter along it, and the signed side (+ left of a->b).</summary>
    private static (double D, double T, double Side) Project(double pe, double pn, double ae, double an, double be, double bn)
    {
        double vx = be - ae, vy = bn - an, l2 = vx * vx + vy * vy;
        double t = l2 < 1e-12 ? 0 : Math.Clamp(((pe - ae) * vx + (pn - an) * vy) / l2, 0, 1);
        double dx = pe - ae - t * vx, dy = pn - an - t * vy;
        return (Math.Sqrt(dx * dx + dy * dy), t, vx * (pn - an) - vy * (pe - ae));
    }

    public static List<Row> Conflate(IReadOnlyList<TlmRail> tlm, IReadOnlyList<Way> ways)
    {
        var grid = new Grid();
        for (int w = 0; w < ways.Count; w++)
        {
            if (!ways[w].IsTrack) continue;
            for (int k = 1; k < ways[w].E.Length; k++) grid.Add(w, k, ways[w].E[k - 1], ways[w].N[k - 1], ways[w].E[k], ways[w].N[k]);
        }
        double cosMax = Math.Cos(MaxAngleDeg * Math.PI / 180);
        var rows = new List<Row>();
        foreach (var line in tlm)
        {
            // stations every StepM along the part, from its first vertex in TLM's drawing order
            var stations = new List<(double S, int Way, bool Same)>();
            double along = 0, next = 0;
            for (int i = 1; i < line.E.Length; i++)
            {
                double ae = line.E[i - 1], an = line.N[i - 1], dx = line.E[i] - ae, dy = line.N[i] - an, len = Math.Sqrt(dx * dx + dy * dy);
                if (len < 1e-6) continue;
                double tx = dx / len, ty = dy / len;
                for (; next <= along + len; next += StepM)
                {
                    double u = next - along, pe = ae + tx * u, pn = an + ty * u;
                    int best = -1;
                    bool same = true;
                    double bestD = ReachM;
                    foreach (var (w, k) in grid.Near(pe, pn))
                    {
                        var way = ways[w];
                        double vx = way.E[k] - way.E[k - 1], vy = way.N[k] - way.N[k - 1], vl = Math.Sqrt(vx * vx + vy * vy);
                        if (vl < 1e-6) continue;
                        double cos = (vx * tx + vy * ty) / vl;
                        if (Math.Abs(cos) < cosMax) continue;
                        var (d, _, _) = Project(pe, pn, way.E[k - 1], way.N[k - 1], way.E[k], way.N[k]);
                        if (d >= bestD) continue;
                        bestD = d;
                        best = w;
                        same = cos > 0;
                    }
                    stations.Add((next, best, same));
                }
                along += len;
            }
            // runs of one way in one direction
            int start = 0;
            for (int i = 1; i <= stations.Count; i++)
            {
                if (i < stations.Count && stations[i].Way == stations[start].Way && stations[i].Same == stations[start].Same) continue;
                var first = stations[start];
                if (first.Way >= 0)
                {
                    double from = Math.Max(0, first.S - StepM / 2), to = Math.Min(along, stations[i - 1].S + StepM / 2);
                    if (to - from >= MinRunM || to - from >= along / 2)
                        rows.Add(new Row(line.Uuid, line.Part, from, to, ways[first.Way].Id, first.Same, ways[first.Way].Tags));
                }
                start = i;
            }
        }
        rows.Sort((a, b) =>
        {
            int c = string.CompareOrdinal(a.Uuid, b.Uuid);
            if (c != 0) return c;
            c = a.Part.CompareTo(b.Part);
            return c != 0 ? c : a.From.CompareTo(b.From);
        });
        return rows;
    }

    /// <summary>
    /// The rail nodes snapped onto the TLM rows (switches, signals, buffer stops, crossings within <see cref="SnapM"/>; stations and stop
    /// positions too, unsnapped beyond it), and the platforms as outlines.
    /// </summary>
    public static List<NodeRow> Nodes(IReadOnlyList<TlmRail> tlm, IReadOnlyList<Way> ways, IReadOnlyList<Point> points, IReadOnlyList<Way> platforms)
    {
        var grid = new Grid();
        for (int l = 0; l < tlm.Count; l++)
            for (int k = 1; k < tlm[l].E.Length; k++) grid.Add(l, k, tlm[l].E[k - 1], tlm[l].N[k - 1], tlm[l].E[k], tlm[l].N[k]);
        // a node's track way and its direction there, for a signal's facing
        var wayAt = new Dictionary<long, (double Dx, double Dy)>();
        foreach (var w in ways)
        {
            if (!w.IsTrack) continue;
            for (int i = 0; i < w.Refs.Length; i++)
            {
                int a = Math.Max(0, i - 1), b = Math.Min(w.Refs.Length - 1, i + 1);
                wayAt.TryAdd(w.Refs[i], (w.E[b] - w.E[a], w.N[b] - w.N[a]));
            }
        }
        var rows = new List<NodeRow>();
        foreach (var p in points)
        {
            string railway = p.Tags.GetValueOrDefault("railway", "");
            string kind = railway switch
            {
                "switch" => "switch",
                "signal" => "signal",
                "buffer_stop" => "buffer_stop",
                "level_crossing" or "crossing" or "railway_crossing" => "crossing",
                "station" or "halt" or "stop" => "station",
                _ => p.Tags.GetValueOrDefault("public_transport") == "stop_position" && p.Tags.GetValueOrDefault("train") == "yes" ? "station" : "",
            };
            if (kind == "") continue;
            // the nearest TLM rail row
            double bestD = SnapM;
            int bestLine = -1, bestSeg = 0;
            double bestT = 0;
            foreach (var (l, k) in grid.Near(p.E, p.N))
            {
                var (d, t, _) = Project(p.E, p.N, tlm[l].E[k - 1], tlm[l].N[k - 1], tlm[l].E[k], tlm[l].N[k]);
                if (d < bestD) (bestD, bestLine, bestSeg, bestT) = (d, l, k, t);
            }
            string uuid = "", dir = "";
            int part = 0;
            double alongM = 0;
            if (bestLine >= 0)
            {
                var line = tlm[bestLine];
                (uuid, part) = (line.Uuid, line.Part);
                for (int k = 1; k < bestSeg; k++) alongM += Math.Sqrt(Sq(line.E[k] - line.E[k - 1]) + Sq(line.N[k] - line.N[k - 1]));
                double sx = line.E[bestSeg] - line.E[bestSeg - 1], sy = line.N[bestSeg] - line.N[bestSeg - 1];
                alongM += bestT * Math.Sqrt(sx * sx + sy * sy);
                // a signal facing its way's direction (forward) or against it (backward), turned into the TLM row's drawing
                if (kind == "signal" && p.Tags.GetValueOrDefault("railway:signal:direction") is "forward" or "backward" && wayAt.TryGetValue(p.Id, out var wd))
                {
                    bool withWay = p.Tags["railway:signal:direction"] == "forward";
                    bool wayWithTlm = wd.Dx * sx + wd.Dy * sy > 0;
                    dir = withWay == wayWithTlm ? "+" : "-";
                }
                else if (kind == "signal" && p.Tags.GetValueOrDefault("railway:signal:direction") == "both") dir = "both";
            }
            // a rail node off every TLM row stays, unkeyed: the report counts it, the network stage skips it
            string value = kind switch
            {
                "switch" => p.Tags.GetValueOrDefault("railway:switch", "default"),
                "signal" => string.Join(",", p.Tags.Keys.Where(k => k.StartsWith("railway:signal:", StringComparison.Ordinal) && k.Count(c => c == ':') == 2
                    && k != "railway:signal:direction").Select(k => k[15..]).Order(StringComparer.Ordinal)),
                "station" => p.Tags.GetValueOrDefault("name", ""),
                _ => railway,
            };
            string @ref = p.Tags.GetValueOrDefault("railway:ref", p.Tags.GetValueOrDefault("ref", p.Tags.GetValueOrDefault("uic_ref", "")));
            rows.Add(new NodeRow(kind, p.Id, p.E, p.N, uuid, part, alongM, dir, value, @ref, TagString(p.Tags), ""));
        }
        foreach (var w in platforms)
        {
            string outline = string.Join(";", Enumerable.Range(0, w.E.Length).Select(i => string.Create(CultureInfo.InvariantCulture, $"{w.E[i]:F2},{w.N[i]:F2}")));
            rows.Add(new NodeRow(w.Tags.GetValueOrDefault("railway") == "platform_edge" ? "platform_edge" : "platform", w.Id, w.E.Average(), w.N.Average(),
                "", 0, 0, "", w.Tags.GetValueOrDefault("height", ""), w.Tags.GetValueOrDefault("ref", ""), TagString(w.Tags), outline));
        }
        rows.Sort((a, b) =>
        {
            int c = string.CompareOrdinal(a.Kind, b.Kind);
            return c != 0 ? c : a.Id.CompareTo(b.Id);
        });
        return rows;
    }

    private static double Sq(double v) => v * v;

    private static string TagString(Dictionary<string, string> tags) =>
        string.Join(";", tags.OrderBy(t => t.Key, StringComparer.Ordinal).Select(t => t.Key + "=" + Clean(t.Value)));

    private static string Clean(string v) => v.Replace('\t', ' ').Replace('\n', ' ').Replace(';', ',');

    // ---- files -------------------------------------------------------------------------------

    public static readonly string[] Columns = ["uuid", "part", "from_m", "to_m", "osm_way", "dir", "railway", "usage", "service", "track_ref", "maxspeed", "electrified", "gauge", "name"];

    public static string Format(List<Row> rows, string head)
    {
        var sb = new StringBuilder();
        sb.Append("# osm_rail v1 ").Append(head).Append(" (c) OpenStreetMap contributors, ODbL\n");
        sb.Append(string.Join('\t', Columns)).Append('\n');
        foreach (var r in rows)
        {
            string T(string k) => Clean(r.Tags.GetValueOrDefault(k, ""));
            sb.Append(string.Create(CultureInfo.InvariantCulture,
                $"{r.Uuid}\t{r.Part}\t{r.From:F1}\t{r.To:F1}\t{r.Way}\t{(r.SameDir ? '+' : '-')}\t{T("railway")}\t{T("usage")}\t{T("service")}\t{T("railway:track_ref")}\t{T("maxspeed")}\t{T("electrified")}\t{T("gauge")}\t{T("name")}\n"));
        }
        return sb.ToString();
    }

    public static readonly string[] NodeColumns = ["kind", "osm_id", "e", "n", "uuid", "part", "along_m", "dir", "value", "ref", "tags", "outline"];

    public static string FormatNodes(List<NodeRow> rows, string head)
    {
        var sb = new StringBuilder();
        sb.Append("# osm_rail_nodes v1 ").Append(head).Append(" (c) OpenStreetMap contributors, ODbL\n");
        sb.Append(string.Join('\t', NodeColumns)).Append('\n');
        foreach (var r in rows)
            sb.Append(string.Create(CultureInfo.InvariantCulture,
                $"{r.Kind}\t{r.Id}\t{r.E:F2}\t{r.N:F2}\t{r.Uuid}\t{r.Part}\t{r.Along:F1}\t{r.Dir}\t{Clean(r.Value)}\t{Clean(r.Ref)}\t{r.Tags}\t{r.Outline}\n"));
        return sb.ToString();
    }

    public static string Report(IReadOnlyList<TlmRail> tlm, List<Row> rows, List<NodeRow> nodes)
    {
        var sb = new StringBuilder("OSM rail overlay (#2063)\n");
        var len = tlm.ToDictionary(l => (l.Uuid, l.Part), l => Enumerable.Range(1, l.E.Length - 1).Sum(i => Math.Sqrt(Sq(l.E[i] - l.E[i - 1]) + Sq(l.N[i] - l.N[i - 1]))));
        foreach (var kind in tlm.Select(l => l.Kind).Distinct().Order(StringComparer.Ordinal))
        {
            var keys = tlm.Where(l => l.Kind == kind).Select(l => (l.Uuid, l.Part)).ToHashSet();
            double total = keys.Sum(k => len[k]), matched = rows.Where(r => keys.Contains((r.Uuid, r.Part))).Sum(r => r.To - r.From);
            sb.Append(string.Create(CultureInfo.InvariantCulture, $"  TLM {kind}: {keys.Count:N0} parts, {total / 1000:F1} km, OSM-matched {matched / 1000:F1} km ({(total > 0 ? 100 * matched / total : 0):F0}%)\n"));
        }
        double km = rows.Sum(r => r.To - r.From) / 1000;
        foreach (var key in new[] { "usage", "service", "railway:track_ref", "maxspeed", "electrified", "gauge" })
        {
            double with = rows.Where(r => r.Tags.ContainsKey(key)).Sum(r => r.To - r.From) / 1000;
            sb.Append(string.Create(CultureInfo.InvariantCulture, $"  {key}: {with:F1} of {km:F1} matched km ({(km > 0 ? 100 * with / km : 0):F0}%)\n"));
        }
        foreach (var g in nodes.GroupBy(n => n.Kind).OrderBy(g => g.Key, StringComparer.Ordinal))
            sb.Append($"  {g.Key}: {g.Count():N0}" + (g.Key is "platform" or "platform_edge" ? "" : $", {g.Count(n => n.Uuid != ""):N0} on a TLM rail row within {SnapM} m")
                + (g.Key == "signal" ? $", {g.Count(n => n.Dir is "+" or "-"):N0} with a facing" : "")
                + (g.Key == "switch" ? $" ({string.Join(", ", g.GroupBy(n => n.Value).OrderByDescending(x => x.Count()).Select(x => $"{x.Key} {x.Count()}"))})" : "") + "\n");
        return sb.ToString();
    }

    // ---- self-check --------------------------------------------------------------------------

    /// <summary>
    /// A TLM row drawn east, an OSM track 0.4 m off it drawn west (its tags kept, its direction "-"), a second OSM way taking over
    /// halfway, a far track not matched; a switch on the row, a signal facing the OSM way's direction (so against TLM's), a
    /// platform. Exit 1 on failure.
    /// </summary>
    public static int SelfCheck()
    {
        int failures = 0;
        void Check(bool ok, string what) { Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} rail: {what}"); if (!ok) failures++; }
        var tlm = new List<TlmRail> { new("{R}", 0, "Bahn", [0, 100, 200], [0, 0, 0]) };
        var tags1 = new Dictionary<string, string> { ["railway"] = "rail", ["usage"] = "main", ["railway:track_ref"] = "2", ["maxspeed"] = "120" };
        var tags2 = new Dictionary<string, string> { ["railway"] = "rail", ["service"] = "siding" };
        var ways = new List<Way>
        {
            new(1, [100, 0], [0.4, 0.4], [11, 12], tags1),
            new(2, [100, 200], [0.3, 0.3], [12, 13], tags2),
            new(3, [0, 200], [6, 6], [21, 22], tags1),
            new(4, [20, 80, 80, 20, 20], [3, 3, 8, 8, 3], [31, 32, 33, 34, 31], new() { ["railway"] = "platform", ["ref"] = "2" }),
        };
        var rows = Conflate(tlm, ways);
        Check(rows.Count == 2, $"two runs on the row ({rows.Count})");
        Check(rows.Count == 2 && rows[0].Way == 1 && !rows[0].SameDir && rows[0].From == 0 && Math.Abs(rows[0].To - 97.5) < 0.01,
            "the first run: way 1, drawn against TLM, 0-97.5 m (at 100 m way 2 lies nearer)");
        Check(rows.Count == 2 && rows[1].Way == 2 && rows[1].SameDir && rows[1].Tags["service"] == "siding", "the second run: way 2, with TLM, its tags");
        Check(!rows.Any(r => r.Way == 3), "a track 6 m off is another track");
        var nodes = Nodes(tlm, ways,
        [
            new Point(12, 100, 0.4, new() { ["railway"] = "switch", ["railway:switch"] = "default", ["railway:ref"] = "W5" }),
            new Point(11, 50, 0.4, new() { ["railway"] = "signal", ["railway:signal:main"] = "CH-FDV:L", ["railway:signal:direction"] = "forward" }),
        ], [ways[3]]);
        var sw = nodes.FirstOrDefault(n => n.Kind == "switch");
        Check(sw is { Uuid: "{R}", Value: "default", Ref: "W5" } && Math.Abs(sw.Along - 100) < 0.01, "the switch on the row at 100 m");
        // node 11 is way 1's first vertex; way 1 runs west, TLM east: forward along the way = against TLM
        Check(nodes.FirstOrDefault(n => n.Kind == "signal") is { Dir: "-", Value: "main" }, "the signal faces against TLM's drawing");
        Check(nodes.FirstOrDefault(n => n.Kind == "platform") is { Ref: "2" } p && p.Outline.Split(';').Length == 5, "the platform's outline and ref");
        // a platform mapped as a multipolygon relation: two outer ways joined into one ring, the inner ring left out
        var coords = new Dictionary<long, (double E, double N)> { [41] = (20, -3), [42] = (80, -3), [43] = (80, -8), [44] = (20, -8), [51] = (30, -4), [52] = (40, -4), [53] = (40, -5) };
        var relTags = new Dictionary<string, string> { ["type"] = "multipolygon", ["railway"] = "platform", ["public_transport"] = "platform", ["ref"] = "3/4" };
        var relWays = RelationPlatforms(900, relTags, [("outer", [41, 42, 43]), ("outer", [43, 44, 41]), ("inner", [51, 52, 53, 51])],
            id => coords.TryGetValue(id, out var c) ? c : null);
        Check(IsPlatformRelation(relTags) && !IsPlatformRelation(new() { ["type"] = "multipolygon", ["landuse"] = "railway" }), "a platform relation told from another multipolygon");
        Check(relWays.Count == 1 && relWays[0].Refs.Length == 5 && relWays[0].Refs[0] == relWays[0].Refs[^1] && relWays[0].IsPlatform, "the relation's outer ways joined into one closed ring");
        var relNodes = Nodes(tlm, ways, [], relWays);
        Check(relNodes.FirstOrDefault(n => n.Id == 900) is { Kind: "platform", Ref: "3/4" } rp && rp.Tags.Contains("osm_type=relation") && rp.Outline.Split(';').Length == 5,
            "the relation as a platform row: its id, ref, outline and osm_type=relation");
        var text = Format(rows, "test");
        Check(text.Split('\n')[1] == string.Join('\t', Columns) && text.Contains("\t-\trail\tmain\t\t2\t120\t"), "the file's header and a row");
        return failures == 0 ? 0 : 1;
    }
}
