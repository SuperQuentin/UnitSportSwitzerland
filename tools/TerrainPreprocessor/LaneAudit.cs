using System.Globalization;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// A built store's car pieces held against their own OSM ways (#3360): every direction whose lanes differ from what its way tags,
/// offline over the leaves and the PBF, no cut and no Godot. #3289's median join gave pieces the lanes of the way beyond a joined
/// node (Springbank Dr in London: 5 southbound where OSM has 2) and nothing caught it; this belongs in every London build's
/// acceptance (<c>docs/notes/tools/lane-audit.md</c>).
/// <code>
/// --lane-audit STORE --cube-osm PBF [--out rows.tsv]
/// --lane-audit-check
/// </code>
/// Rules, each left out on purpose:
/// - OSM's lanes per direction come from <c>oneway</c> + <c>lanes</c>, <c>lanes:forward</c>/<c>lanes:backward</c> (a one-way
///   street keeps its split when it tags one: a contraflow bus lane), less <c>lanes:both_ways</c>; untagged ways and an odd
///   two-way count without a split are unknown and skipped. Turn-only lanes of <c>turn:lanes</c> (a tagged pocket, laid only near
///   its junction) and bus lanes (<c>lanes:bus</c>, <c>lanes:psv</c>, a busway, a cycleway sharing one) may be missing.
/// - The store's lanes per direction come from a transition's car lanes by travel at its two ends (wider than 1 m), else from the
///   segment's attributes; a direction may range from the fewest lanes at an end less that end's turn-only lanes (an inferred
///   pocket) to the most at an end (a taper, a pocket opening).
/// - A direction differs when the two ranges do not meet.
/// - Each direction is matched to the nearest parallel OSM way (within 20°) that carries traffic that way, from the middle of its
///   own half of the carriageway (a divided road's own carriageway); motorway and expressway pieces only to motorways and trunks,
///   ramps only to links, other roads to anything else. Pieces shorter than 8 m and roundabouts are skipped.
/// Exit 0 when no direction differs, 1 otherwise; 2 on bad arguments.
/// </summary>
public static class LaneAudit
{
    public static bool Wants(IReadOnlyList<string> args) => args.Contains("--lane-audit") || args.Contains("--lane-audit-check");

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static readonly HashSet<string> CarWays =
    [
        "motorway", "trunk", "primary", "secondary", "tertiary", "motorway_link", "trunk_link", "primary_link", "secondary_link",
        "tertiary_link", "residential", "unclassified",
    ];

    private static readonly HashSet<string> Keys =
    [
        "highway", "oneway", "junction", "area", "name", "lanes", "lanes:forward", "lanes:backward", "lanes:both_ways", "turn:lanes",
        "turn:lanes:forward", "turn:lanes:backward", "lanes:bus", "lanes:bus:forward", "lanes:bus:backward", "lanes:psv",
        "lanes:psv:forward", "lanes:psv:backward", "bus:lanes", "bus:lanes:forward", "bus:lanes:backward", "psv:lanes", "psv:lanes:forward",
        "psv:lanes:backward", "busway", "busway:left", "busway:right", "busway:both", "cycleway", "cycleway:left",
        "cycleway:right", "cycleway:both",
    ];

    /// <summary>A piece shorter than this (m) is not held against OSM.</summary>
    public const double MinLengthM = 8;
    /// <summary>A direction's OSM way lies within this of its probe point (m), beyond half the carriageway.</summary>
    public const double ReachM = 8;
    /// <summary>A way runs with a piece when the cosine between them is at least this (20°).</summary>
    public const double ParallelCos = 0.94;
    private const double Cell = 40;

    /// <summary>An OSM car way in plan metres (x east, y north) with its tags.</summary>
    public sealed record OsmWay(long Id, (double X, double Y)[] Points, IReadOnlyDictionary<string, string> Tags);

    /// <summary>
    /// One car piece: its points in plan metres, its class, carriageway width, and its lanes per direction (forward = along the
    /// drawing) as the store's (fewest, most) range, null where it has none that way.
    /// </summary>
    public sealed record Piece((double X, double Y)[] Points, RoadClass Class, double WidthM, (int Lo, int Hi)? Forward, (int Lo, int Hi)? Backward,
        string Where);

    /// <summary>A direction that differs: where (the piece's middle), how long, the store's range and OSM's.</summary>
    public sealed record Row(double X, double Y, double LengthM, RoadClass Class, bool Forward, int StoreLo, int StoreHi, int Osm, int OsmLo,
        OsmWay Way, double OffM, string Where);

    public sealed record Result(int Pieces, int Directions, int Matched, List<Row> Rows);

    public static int Run(IReadOnlyList<string> args)
    {
        if (args.Contains("--lane-audit-check")) return SelfCheck();
        string? store = null, pbf = null, outPath = null;
        for (int i = 0; i < args.Count; i++)
            switch (args[i])
            {
                case "--lane-audit" when i + 1 < args.Count: store = args[++i]; break;
                case "--cube-osm" when i + 1 < args.Count: pbf = args[++i]; break;
                case "--out" when i + 1 < args.Count: outPath = args[++i]; break;
                default: Console.Error.WriteLine($"--lane-audit: unknown option {args[i]}"); return 2;
            }
        if (store == null || pbf == null || !Directory.Exists(store) || !File.Exists(pbf))
        {
            Console.Error.WriteLine("--lane-audit STORE --cube-osm PBF [--out rows.tsv]");
            return 2;
        }
        var leaves = Directory.EnumerateFiles(store, "*.cubl").Order(StringComparer.Ordinal).ToList();
        // the store's box from its leaves' anchors, and a plane around it
        double la0 = 90, la1 = -90, lo0 = 180, lo1 = -180;
        foreach (var f in leaves)
            foreach (var (key, _) in CubeBundle.ReadAllEntries(f))
            {
                var g = Ellipsoid.Wgs84.ToGeodetic(key.Anchor.ToEcef(0, 0, 0));
                la0 = Math.Min(la0, g.LatDeg); la1 = Math.Max(la1, g.LatDeg); lo0 = Math.Min(lo0, g.LonDeg); lo1 = Math.Max(lo1, g.LonDeg);
            }
        if (la0 > la1) { Console.Error.WriteLine($"--lane-audit: no leaves in {store}"); return 2; }
        la0 -= 0.02; la1 += 0.02; lo0 -= 0.03; lo1 += 0.03;
        double m = 111132, l = 111320 * Math.Cos((la0 + la1) / 2 * Math.PI / 180);
        (double, double) Xy(double la, double lo) => ((lo - lo0) * l, (la - la0) * m);
        (double, double) LatLon(double x, double y) => (y / m + la0, x / l + lo0);

        double bla0 = la0, bla1 = la1, blo0 = lo0, blo1 = lo1;
        var data = PbfReader.Read(pbf, Math.Max(1, Environment.ProcessorCount / 2), new PbfReader.Filter
        {
            KeepNode = (la, lo) => la >= bla0 && la <= bla1 && lo >= blo0 && lo <= blo1,
            KeepWay = t => t.TryGetValue("highway", out var h) && CarWays.Contains(h) && t.GetValueOrDefault("area") != "yes",
            WayTags = Keys,
            NodeTags = new HashSet<string>(),
            KeepTaggedNode = _ => false,
        });
        var ways = new List<OsmWay>();
        foreach (var w in data.Ways)
        {
            var pts = w.Refs.Where(data.Nodes.ContainsKey).Select(r => Xy(data.Nodes[r].Lat, data.Nodes[r].Lon)).ToArray();
            if (pts.Length >= 2) ways.Add(new OsmWay(w.Id, pts, w.Tags));
        }

        var pieces = new List<Piece>();
        foreach (var f in leaves)
            foreach (var (key, bytes) in CubeBundle.ReadAllEntries(f))
            {
                if (CubeLeafCodec.ReadSection(bytes, LeafKind.Roads) is not { } section) continue;
                var roads = LeafRoads.Decode(section);
                var transitions = new Dictionary<RoadSegment, RoadTransition>(ReferenceEqualityComparer.Instance);
                foreach (var tr in roads.Transitions) transitions[tr.Segment] = tr;
                foreach (var g in roads.Segments)
                {
                    if (g.Class > RoadClass.Minor || g.Points.Length < 6 || g.Attributes.Flags.HasFlag(RoadAttrFlags.Roundabout)) continue;
                    var v = g.Points;
                    var pts = new (double, double)[v.Length / 3];
                    for (int i = 0; i < pts.Length; i++)
                    {
                        var q = Ellipsoid.Wgs84.ToGeodetic(key.Anchor.ToEcef(v[3 * i], v[3 * i + 1], v[3 * i + 2]));
                        pts[i] = Xy(q.LatDeg, q.LonDeg);
                    }
                    var (fw, bw) = transitions.TryGetValue(g, out var t) ? StoreLanes(t) : StoreLanes(g.Attributes);
                    pieces.Add(new Piece(pts, g.Class, g.Attributes.WidthCm / 100.0, fw, bw, key.ToString()));
                }
            }

        var result = Audit(pieces, ways);
        Console.WriteLine(string.Create(Inv, $"lane audit (#3360): {ways.Count} OSM car ways, {result.Pieces} car pieces ({MinLengthM:F0} m or more), "
            + $"{result.Directions} directions with lanes, {result.Matched} held against an OSM way with lanes per direction; "
            + $"{result.Rows.Count} differ ({result.Rows.Sum(r => r.LengthM) / 1000:F1} km of pieces)"));
        var lines = new List<string> { "lat\tlon\tlength_m\tclass\tdir\tstore_lo\tstore_hi\tosm\tosm_lo\tosm_way\tname\toff_m\tleaf\ttags" };
        foreach (var r in result.Rows.OrderByDescending(r => r.LengthM))
        {
            var (la, lo) = LatLon(r.X, r.Y);
            lines.Add(string.Join('\t', la.ToString("F6", Inv), lo.ToString("F6", Inv), r.LengthM.ToString("F0", Inv), r.Class,
                r.Forward ? "fwd" : "bwd", r.StoreLo, r.StoreHi, r.Osm, r.OsmLo, $"w{r.Way.Id}", r.Way.Tags.GetValueOrDefault("name", ""),
                r.OffM.ToString("F1", Inv), r.Where,
                string.Join(' ', r.Way.Tags.Where(kv => kv.Key != "name").OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value}"))));
        }
        if (outPath != null) File.WriteAllLines(outPath, lines);
        foreach (var s in lines.Skip(1).Take(20)) Console.WriteLine("  " + s);
        return result.Rows.Count == 0 ? 0 : 1;
    }

    /// <summary>A transition's car lanes by travel: (fewest at an end less its turn-only lanes, most at an end) each way.</summary>
    public static ((int, int)? Forward, (int, int)? Backward) StoreLanes(RoadTransition t)
    {
        double end = t.Stations[^1];
        (int All, int Turn) At(double s, sbyte travel)
        {
            int all = 0, turn = 0;
            for (int k = 0; k < t.Strips.Count; k++)
            {
                var x = t.Strips[k];
                if (x.Kind != StripKind.CarLane || x.Travel != travel || t.WidthAt(k, s) <= 1f) continue;
                all++;
                if (x.Moves != SignalMoves.None && !x.Moves.HasFlag(SignalMoves.Through)) turn++;
            }
            return (all, turn);
        }
        (int, int)? Way(sbyte travel)
        {
            var (a0, t0) = At(0, travel);
            var (a1, t1) = At(end, travel);
            return a0 == 0 && a1 == 0 ? null : (Math.Min(a0 - t0, a1 - t1), Math.Max(a0, a1));
        }
        return (Way(1), Way(-1));
    }

    /// <summary>A plain segment's lanes each way from its attributes (null where unknown or none that way).</summary>
    public static ((int, int)? Forward, (int, int)? Backward) StoreLanes(RoadAttributes a)
    {
        int f = a.LanesForward, b = a.LanesBackward;
        static (int, int)? R(int n) => n > 0 ? (n, n) : null;
        return a.OneWay switch
        {
            1 => (R(f), null),
            -1 => (null, R(Math.Max(f, b))),
            _ => (R(f), R(b)),
        };
    }

    private static int OneWayOf(IReadOnlyDictionary<string, string> t) =>
        t.GetValueOrDefault("oneway") switch
        {
            "yes" or "true" or "1" => 1,
            "-1" => -1,
            _ => t.GetValueOrDefault("junction") == "roundabout" || t.GetValueOrDefault("highway", "").StartsWith("motorway", StringComparison.Ordinal) ? 1 : 0,
        };

    private static int? Num(IReadOnlyDictionary<string, string> t, string key) =>
        t.TryGetValue(key, out var v) && double.TryParse(v, NumberStyles.Float, Inv, out double x) && x >= 0 ? (int)Math.Floor(x) : null;

    /// <summary>OSM's lanes along and against the way's drawing, null when it does not say.</summary>
    public static (int Forward, int Backward)? OsmLanes(IReadOnlyDictionary<string, string> t)
    {
        int both = Num(t, "lanes:both_ways") ?? 0;
        int? n = Num(t, "lanes"), f = Num(t, "lanes:forward"), b = Num(t, "lanes:backward");
        return OneWayOf(t) switch
        {
            1 when f is { } ff => (ff, b ?? 0),
            -1 when b is { } bb => (f ?? 0, bb),
            1 when n is { } nn => (nn, 0),
            -1 when n is { } nn => (0, nn),
            0 when f is { } ff && b is { } bb => (ff, bb),
            0 when n is { } nn && f is { } ff => (ff, nn - ff - both),
            0 when n is { } nn && b is { } bb => (nn - bb - both, bb),
            0 when n is { } nn && (nn - both) is > 0 and var k && k % 2 == 0 => (k / 2, k / 2),
            _ => null,
        };
    }

    /// <summary>The lanes one way of a way that may be missing from the store: turn-only lanes (tagged pockets) and bus lanes.</summary>
    public static int Optional(IReadOnlyDictionary<string, string> t, bool forward)
    {
        string key = OneWayOf(t) != 0 ? "turn:lanes" : forward ? "turn:lanes:forward" : "turn:lanes:backward";
        int turn = 0;
        if (t.TryGetValue(key, out var v))
            foreach (var lane in v.Split('|'))
            {
                var moves = lane.Split(';');
                if (moves.Any(x => x.Contains("left", StringComparison.Ordinal) || x.Contains("right", StringComparison.Ordinal))
                    && !moves.Any(x => x is "through" or "none" or "")) turn++;
            }
        string dir = forward ? "forward" : "backward";
        // bus:lanes / psv:lanes: the lanes marked for buses (London's BRT loop: Queens Ave, bus:lanes=yes|yes|designated)
        int? marked = null;
        foreach (string k in OneWayOf(t) != 0 ? ["bus:lanes", "psv:lanes"] : (string[])[$"bus:lanes:{dir}", $"psv:lanes:{dir}"])
            if (t.TryGetValue(k, out var m))
                marked = Math.Max(marked ?? 0, m.Split('|').Count(x => x.Trim() is "designated" or "only"));
        int bus = Num(t, $"lanes:bus:{dir}") ?? Num(t, $"lanes:psv:{dir}") ?? Num(t, "lanes:bus") ?? Num(t, "lanes:psv") ?? marked
            ?? (new[] { "busway", "busway:both", "busway:right", "busway:left", "cycleway", "cycleway:both", "cycleway:right", "cycleway:left" }
                .Any(k => t.TryGetValue(k, out var x) && (x.Contains("busway", StringComparison.Ordinal) || k.StartsWith("busway", StringComparison.Ordinal) && x == "lane")) ? 1 : 0);
        return turn + bus;
    }

    public static Result Audit(IReadOnlyList<Piece> pieces, IReadOnlyList<OsmWay> ways)
    {
        var lanes = ways.Select(w => OsmLanes(w.Tags)).ToArray();
        var grid = new Dictionary<(int, int), List<(int Way, int Seg)>>();
        for (int wi = 0; wi < ways.Count; wi++)
        {
            var p = ways[wi].Points;
            for (int i = 0; i + 1 < p.Length; i++)
                for (int cx = (int)Math.Floor(Math.Min(p[i].X, p[i + 1].X) / Cell); cx <= (int)Math.Floor(Math.Max(p[i].X, p[i + 1].X) / Cell); cx++)
                    for (int cy = (int)Math.Floor(Math.Min(p[i].Y, p[i + 1].Y) / Cell); cy <= (int)Math.Floor(Math.Max(p[i].Y, p[i + 1].Y) / Cell); cy++)
                        (grid.TryGetValue((cx, cy), out var list) ? list : grid[(cx, cy)] = []).Add((wi, i));
        }

        // the nearest parallel way carrying traffic along (hx, hy) from (px, py): its index, its lanes that way and how many may be missing
        (int Way, int Osm, int OsmLo, double Off)? Nearest(RoadClass cls, double px, double py, double hx, double hy, double reach)
        {
            (int, int, int, double)? best = null;
            double bestD = reach;
            var seen = new HashSet<(int, int)>();
            for (int cx = (int)Math.Floor((px - reach) / Cell); cx <= (int)Math.Floor((px + reach) / Cell); cx++)
                for (int cy = (int)Math.Floor((py - reach) / Cell); cy <= (int)Math.Floor((py + reach) / Cell); cy++)
                {
                    if (!grid.TryGetValue((cx, cy), out var list)) continue;
                    foreach (var (wi, si) in list)
                    {
                        if (!seen.Add((wi, si))) continue;
                        var w = ways[wi];
                        var (a, b) = (w.Points[si], w.Points[si + 1]);
                        double dx = b.X - a.X, dy = b.Y - a.Y, len = Math.Sqrt(dx * dx + dy * dy);
                        if (len < 0.5) continue;
                        double c = (dx * hx + dy * hy) / len;
                        if (Math.Abs(c) < ParallelCos) continue;
                        string hw = w.Tags.GetValueOrDefault("highway", "");
                        bool fits = cls switch
                        {
                            RoadClass.Motorway or RoadClass.Expressway => hw is "motorway" or "trunk",
                            RoadClass.Ramp => hw.EndsWith("_link", StringComparison.Ordinal),
                            _ => hw is not ("motorway" or "motorway_link"),
                        };
                        int ow = OneWayOf(w.Tags);
                        if (!fits || ow != 0 && ow > 0 != c > 0) continue;
                        double u = Math.Clamp(((px - a.X) * dx + (py - a.Y) * dy) / (len * len), 0, 1);
                        double d = Math.Sqrt(Math.Pow(a.X + u * dx - px, 2) + Math.Pow(a.Y + u * dy - py, 2));
                        if (d >= bestD) continue;
                        bestD = d;
                        bool along = c > 0;
                        best = lanes[wi] is { } ln ? (wi, along ? ln.Forward : ln.Backward, (along ? ln.Forward : ln.Backward) - Optional(w.Tags, along), d) : (wi, -1, -1, d);
                    }
                }
            return best;
        }

        int count = 0, directions = 0, matched = 0;
        var rows = new List<Row>();
        foreach (var piece in pieces)
        {
            var pts = piece.Points;
            double total = 0;
            for (int i = 0; i + 1 < pts.Length; i++) total += Dist(pts[i], pts[i + 1]);
            if (total < MinLengthM) continue;
            count++;
            // the middle: half way along, and the heading there
            double acc = 0;
            int k = 0;
            while (k < pts.Length - 2 && acc + Dist(pts[k], pts[k + 1]) < total / 2) { acc += Dist(pts[k], pts[k + 1]); k++; }
            double sl = Dist(pts[k], pts[k + 1]);
            double t = sl > 0 ? Math.Clamp((total / 2 - acc) / sl, 0, 1) : 0;
            double mx = pts[k].X + t * (pts[k + 1].X - pts[k].X), my = pts[k].Y + t * (pts[k + 1].Y - pts[k].Y);
            double hx = sl > 0 ? (pts[k + 1].X - pts[k].X) / sl : 1, hy = sl > 0 ? (pts[k + 1].Y - pts[k].Y) / sl : 0;
            double rx = hy, ry = -hx;   // right of the drawing, x east and y north
            bool both = piece.Forward.HasValue && piece.Backward.HasValue;
            foreach (var (sign, range) in new[] { (1, piece.Forward), (-1, piece.Backward) })
            {
                if (range is not { } r) continue;
                directions++;
                double off = both ? piece.WidthM / 4 : 0;
                if (Nearest(piece.Class, mx + sign * rx * off, my + sign * ry * off, sign * hx, sign * hy, piece.WidthM / 2 + ReachM) is not { Osm: >= 0 } hit)
                    continue;
                matched++;
                if (r.Hi < hit.OsmLo || r.Lo > hit.Osm)
                    rows.Add(new Row(mx, my, total, piece.Class, sign > 0, r.Lo, r.Hi, hit.Osm, hit.OsmLo, ways[hit.Way], hit.Off, piece.Where));
            }
        }
        return new Result(count, directions, matched, rows);
    }

    private static double Dist((double X, double Y) a, (double X, double Y) b) => Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));

    /// <summary>
    /// The rules on a small made-up place (#3360): a divided road whose carriageways tag 2 and 4 lanes, a two-way street of 2 + 2,
    /// a one-way street with a contraflow bus lane, a pocket tagged in turn:lanes, a bus lane in bus:lanes; the store right, then with the directions
    /// swapped as #3289's join gave Springbank Dr, then with a taper and an inferred pocket that must pass.
    /// </summary>
    public static int SelfCheck()
    {
        int fails = 0;
        void Expect(bool ok, string what) { Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}"); if (!ok) fails++; }
        static Dictionary<string, string> T(params string[] kv) { var d = new Dictionary<string, string>(); for (int i = 0; i + 1 < kv.Length; i += 2) d[kv[i]] = kv[i + 1]; return d; }
        var ways = new List<OsmWay>
        {
            // a divided road along y: northbound (x 5, drawn north, 4 lanes with a tagged left pocket... 4 through) and southbound (x -5, drawn south)
            new(1, [(5, 0), (5, 200)], T("highway", "primary", "oneway", "yes", "lanes", "4")),
            new(2, [(-5, 200), (-5, 0)], T("highway", "primary", "oneway", "yes", "lanes", "2")),
            // a two-way street along x at y 500
            new(3, [(0, 500), (200, 500)], T("highway", "secondary", "lanes", "4")),
            // a one-way street with a contraflow bus lane along x at y 800 (King St)
            new(4, [(0, 800), (200, 800)], T("highway", "secondary", "oneway", "yes", "lanes", "3", "lanes:forward", "2", "lanes:backward", "1", "cycleway:right", "share_busway")),
            // a one-way street with a tagged left pocket along x at y 1100: 3 lanes, 2 through
            new(5, [(0, 1100), (200, 1100)], T("highway", "secondary", "oneway", "yes", "lanes", "3", "turn:lanes", "left|none|none")),
            // a one-way street with a bus lane in bus:lanes along x at y 1700 (London's Queens Ave)
            new(7, [(0, 1700), (200, 1700)], T("highway", "secondary", "oneway", "yes", "lanes", "3", "bus:lanes", "yes|yes|designated")),
            // a two-way street with a bus lane each way in psv:lanes along x at y 2000
            new(8, [(0, 2000), (200, 2000)], T("highway", "primary", "lanes", "6", "lanes:forward", "3", "lanes:backward", "3",
                "psv:lanes:forward", "yes|yes|designated", "psv:lanes:backward", "yes|yes|designated")),
            // an untagged residential street at y 1400
            new(6, [(0, 1400), (200, 1400)], T("highway", "residential")),
        };
        Piece P(double y0, double y1, double x, double w, (int, int)? f, (int, int)? b, string where) => new([(x, y0), (x, y1)], RoadClass.Major, w, f, b, where);
        Piece H(double y, double w, (int, int)? f, (int, int)? b, string where, double x0 = 20, double x1 = 180) => new([(x0, y), (x1, y)], RoadClass.Major, w, f, b, where);

        // the divided road merged into one piece drawn north, 20 m wide: forward (east half) = northbound 4, backward = southbound 2
        var right = new List<Piece>
        {
            P(20, 180, 0, 20, (4, 4), (2, 2), "divided"),
            H(500, 13, (2, 2), (2, 2), "two-way"),
            H(800, 7, (1, 1), null, "contraflow"),
            H(1100, 7, (2, 2), null, "pocket stretch"),
            H(1400, 7, (1, 1), (1, 1), "untagged"),
            H(1700, 9.9, (2, 2), null, "Queens Ave: two car lanes beside the bus lane"),
            H(2000, 20, (2, 2), (2, 2), "two car lanes each way beside the psv lanes"),
        };
        var r = Audit(right, ways);
        Expect(r.Rows.Count == 0, $"the right store: no direction differs ({r.Rows.Count})");
        Expect(r.Matched == 9, $"9 directions held against a way with lanes (the untagged street skipped): {r.Matched}");

        var swapped = new List<Piece> { P(20, 180, 0, 20, (2, 2), (5, 5), "divided") };
        r = Audit(swapped, ways);
        Expect(r.Rows.Count == 2 && r.Rows.Any(x => x.Forward && x.StoreLo == 2 && x.Osm == 4 && x.Way.Id == 1)
                                 && r.Rows.Any(x => !x.Forward && x.StoreLo == 5 && x.Osm == 2 && x.Way.Id == 2),
            $"the divided road's directions swapped (#3289's Springbank Dr): both flagged against their own carriageway ({r.Rows.Count})");

        var drawnBack = new List<Piece> { new([(0, 180), (0, 20)], RoadClass.Major, 20, (2, 2), (4, 4), "divided, drawn south") };
        r = Audit(drawnBack, ways);
        Expect(r.Rows.Count == 0, $"the same road drawn south, forward = southbound 2: passes ({r.Rows.Count})");

        var tapers = new List<Piece>
        {
            P(20, 180, 0, 20, (2, 4), (2, 2), "northbound tapering 4 to 2"),
            P(20, 180, 0, 20, (4, 5), (2, 3), "inferred pockets at an end"),
            H(1100, 7, (2, 3), null, "the tagged pocket opening"),
        };
        r = Audit(tapers, ways);
        Expect(r.Rows.Count == 0, $"tapers, a tagged pocket opening and inferred pockets pass ({r.Rows.Count})");

        var wrong = new List<Piece>
        {
            H(500, 13, (3, 3), (1, 1), "two-way 3 + 1"),
            H(1100, 7, (1, 1), null, "one lane where 2 go through"),
        };
        r = Audit(wrong, ways);
        Expect(r.Rows.Count == 3, $"a two-way street split 3 + 1 against 2 + 2 (both ways) and a lane lost: flagged ({r.Rows.Count})");

        var ramp = new List<Piece> { new([(5, 20), (5, 180)], RoadClass.Ramp, 7, (2, 2), null, "a ramp beside the primary") };
        r = Audit(ramp, ways);
        Expect(r.Matched == 0, $"a ramp is never held against a primary ({r.Matched})");

        Expect(OsmLanes(T("highway", "secondary", "lanes", "3")) == null, "an odd two-way count without a split is unknown");
        Expect(OsmLanes(T("highway", "secondary", "lanes", "5", "lanes:both_ways", "1")) == (2, 2), "lanes:both_ways (a two-way left-turn lane) comes off");
        Expect(OsmLanes(T("highway", "motorway", "lanes", "3")) == (3, 0), "a motorway is one-way without the tag");
        Expect(Optional(T("oneway", "yes", "turn:lanes", "left|left;through|right"), true) == 2, "turn-only lanes: left and right, not left;through");
        Expect(Optional(T("oneway", "yes", "lanes", "3", "bus:lanes", "yes|yes|designated"), true) == 1, "bus:lanes: one designated lane may be missing (Queens Ave)");
        Expect(Optional(T("lanes", "6", "psv:lanes:backward", "yes|yes|designated"), false) == 1 && Optional(T("lanes", "6", "psv:lanes:backward", "yes|yes|designated"), true) == 0,
            "psv:lanes:backward counts against the drawing only");
        r = Audit([H(1700, 9.9, (1, 1), null, "Queens Ave with one car lane")], ways);
        Expect(r.Rows.Count == 1, $"Queens Ave with a lane too few beside its bus lane: flagged ({r.Rows.Count})");
        Console.WriteLine(fails == 0 ? "lane audit self-check: all ok" : $"lane audit self-check: {fails} FAILED");
        return fails == 0 ? 0 : 1;
    }
}
