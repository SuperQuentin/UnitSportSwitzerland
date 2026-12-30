using System.Collections.Concurrent;
using System.Globalization;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// A bridge end over a lower line (#3381): OSM sometimes ends a bridge right over the line it crosses (the 401's north
/// carriageway at London ends 5.6 m from the Talbot Spur's centreline), so its open end takes the cutting's ground and the
/// deck dives onto the track. Such an end takes the ground beyond the lower line instead, found along the approach that goes
/// on from it, and the approach's stretch across the line's band is raised to that height so deck and approach still meet.
/// </summary>
public static partial class OsmRoads
{
    /// <summary>An open end lies over a lower line within the line's half width plus this, in plan.</summary>
    public const double EndOverMargin = 5;

    /// <summary>Past the band, the highest ground within this many metres along the approach is the ground beyond.</summary>
    public const double EndBeyondReach = 30;

    /// <summary>The ground beyond is the nearest point whose ground lies within this of the highest along that reach.</summary>
    public const double EndBeyondTop = 0.3;

    /// <summary>The approach must leave the lower line's band within this many metres of the end (else it runs along the line).</summary>
    public const double EndLeaveReach = 40;

    /// <summary>An end changes only when the ground beyond lies at least this much over the end's own (else it is only near a line).</summary>
    public const double EndMinRaise = 1.5;

    /// <summary>The ends logged once a run (a line is cut into every frame that reaches it).</summary>
    private static readonly ConcurrentDictionary<(long Deck, long Node), bool> EndLogged = new();

    /// <summary>
    /// The open ends over a lower line that passes under their bridge: the ground each takes instead of its own, by its position (as the structure graph
    /// carries it), and the raised windows of the approaches by their index in <paramref name="lines"/>.
    /// </summary>
    private static (Dictionary<(double Lat, double Lon), double> Ground, Dictionary<int, List<RoadExtractor.Notch>> Raised) DeckEnds<TTile>(
        List<Planar> lines, IRoadSpace<TTile> space) where TTile : struct, IEquatable<TTile>
    {
        var ground = new Dictionary<(double, double), double>();
        var raised = new Dictionary<int, List<RoadExtractor.Notch>>();
        // the lines a structure end may lie over, and those that may go on from it, by the node they end at
        var lower = new List<int>();
        var byEnd = new Dictionary<long, List<int>>();
        for (int k = 0; k < lines.Count; k++)
        {
            var l = lines[k];
            if (l.P.IsStructure || l.X.Length < 2) continue;
            lower.Add(k);
            foreach (long r in (long[])[l.P.Refs[0], l.P.Refs[^1]])
            {
                if (!byEnd.TryGetValue(r, out var list)) byEnd[r] = list = new();
                list.Add(k);
            }
        }
        foreach (var deck in lines)
        {
            if (!deck.P.IsStructure || (deck.P.Flags & RoadFlags.Bridge) == 0 || deck.X.Length < 2 || deck.P.Ends == null) continue;
            foreach (int end in (int[])[0, 1])
            {
                int i = end == 0 ? 0 : deck.X.Length - 1;
                double lat = deck.P.Lat[i], lon = deck.P.Lon[i];
                if (!IsOpenEnd(deck.P.Ends[end], lat, lon)) continue;
                double ex = deck.X[i], ey = deck.Y[i];
                // the lower line it lies over: a lower layer, none of the bridge's nodes, passing under the bridge, within its band
                int under = -1; double band = 0;
                foreach (int k in lower)
                {
                    var l = lines[k];
                    if (l.P.Attr.Layer >= deck.P.Attr.Layer || Touches(l.P, deck.P)) continue;
                    double b = l.P.Width * 0.5 + EndOverMargin;
                    if (Distance(l, ex, ey) >= b || Crossing(l, deck) is null) continue;   // beside the bridge, not under it
                    under = k; band = b; break;
                }
                if (under < 0 || space.Ground.Sample(ex, ey) is not { } own) continue;
                long node = end == 0 ? deck.P.Refs[0] : deck.P.Refs[^1];
                if (!byEnd.TryGetValue(node, out var goOn)) continue;
                foreach (int a in goOn)
                {
                    var app = lines[a];
                    if (Touches(app.P, lines[under].P)) continue;   // the lower line itself, or one that joins it
                    bool atStart = app.P.Refs[0] == node;
                    if (Beyond(app, atStart, lines[under], band, space) is not { } beyond) continue;
                    var (m, g) = beyond;
                    double outM = atStart ? m : app.Along[^1] - m;
                    if (g - own < EndMinRaise) break;
                    ground[(lat, lon)] = g;
                    double from = atStart ? 0 : m, to = atStart ? m : app.Along[^1];
                    if (!raised.TryGetValue(a, out var list)) raised[a] = list = new();
                    list.Add(new RoadExtractor.Notch(from, to, g, g, Raise: true));
                    if (EndLogged.TryAdd((deck.P.Id, node), true))
                        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                            $"  deck end: {deck.P.Uuid} ({deck.P.Cls}) at {lat:F5},{lon:F5} over {lines[under].P.Uuid} ({lines[under].P.Cls}): ground there {own:F2}, beyond {g:F2} ({outM:F0} m out along {app.P.Uuid}): end raised {g - own:F2} m"));
                    break;
                }
            }
        }
        return (ground, raised);
    }

    /// <summary>Whether an end is open: the structure graph reached it from itself (no other part of the structure goes on there).</summary>
    private static bool IsOpenEnd((double Lat, double Lon, double M)[] ends, double lat, double lon)
    {
        foreach (var (la, lo, m) in ends)
            if (m < 0.01 && la == lat && lo == lon) return true;
        return false;
    }

    /// <summary>
    /// Along the approach from the bridge's end, the first point outside the lower line's band (within
    /// <see cref="EndLeaveReach"/>), then on to
    /// <see cref="EndBeyondReach"/> more every 2 m: the nearest point whose ground lies within <see cref="EndBeyondTop"/> of the
    /// highest, as metres along the approach and its ground. Null where the approach never leaves the band, or has no ground.
    /// </summary>
    private static (double Along, double Ground)? Beyond<TTile>(Planar app, bool atStart, Planar under, double band, IRoadSpace<TTile> space)
        where TTile : struct, IEquatable<TTile>
    {
        double len = app.Along[^1];
        double d = 0;
        double reach = Math.Min(len, EndLeaveReach);
        for (; d <= reach; d += 1)
        {
            var (x, y) = At(app, atStart ? d : len - d);
            if (Distance(under, x, y) >= band) break;
        }
        if (d > reach) return null;
        var samples = new List<(double M, double G)>();
        for (double e = d; e <= Math.Min(len, d + EndBeyondReach); e += 2)
        {
            double m = atStart ? e : len - e;
            var (x, y) = At(app, m);
            if (space.Ground.Sample(x, y) is { } g) samples.Add((m, g));
        }
        if (samples.Count == 0) return null;
        double highest = samples.Max(s => s.G);
        foreach (var s in samples)
            if (s.G >= highest - EndBeyondTop) return s;
        return null;
    }

    /// <summary>The distance in plan from a point to a line.</summary>
    private static double Distance(Planar l, double x, double y)
    {
        double best = double.MaxValue;
        for (int i = 0; i + 1 < l.X.Length; i++)
        {
            double ax = l.X[i], ay = l.Y[i], bx = l.X[i + 1] - ax, by = l.Y[i + 1] - ay;
            double t = Math.Clamp(((x - ax) * bx + (y - ay) * by) / Math.Max(bx * bx + by * by, 1e-12), 0, 1);
            double dx = ax + bx * t - x, dy = ay + by * t - y;
            best = Math.Min(best, dx * dx + dy * dy);
        }
        return Math.Sqrt(best);
    }

    /// <summary>
    /// The rule on a made-up crossing (#3381, run by <c>--osm-check</c>): a railway N-S in a cutting 8 m deep and 14 m wide,
    /// a bridge whose east end lies 5.6 m from the track (the 401's north deck), and one whose ends lie 20 m from it.
    /// </summary>
    internal static List<string> DeckEndChecks()
    {
        var fails = new List<string>();
        void Expect(bool ok, string what) { if (!ok) fails.Add("deck ends (#3381): " + what); }
        var plane = SourceCrs.Parse("tm:43,-81,1,0,0:wgs84");
        var nodes = new Dictionary<long, (double E, double N)>();
        var onPlane = new Dictionary<(double, double), (double, double)>();
        var roads = new List<Part>();
        var rails = new List<Part>();
        Part Way(List<Part> into, long id, Dictionary<string, string> tags, params (long Id, double E, double N)[] pts)
        {
            foreach (var q in pts) nodes[q.Id] = (q.E, q.N);
            var ll = pts.Select(q => plane.ToLatLon(q.E, q.N)).ToArray();
            for (int i = 0; i < pts.Length; i++) onPlane[(ll[i].LatDeg, ll[i].LonDeg)] = (pts[i].E, pts[i].N);
            var e = pts.Select(q => q.E).ToArray();
            var n = pts.Select(q => q.N).ToArray();
            var part = new Part { Id = id, Index = 0, Lat = ll.Select(x => x.LatDeg).ToArray(), Lon = ll.Select(x => x.LonDeg).ToArray(), E = e, N = n, Refs = pts.Select(q => q.Id).ToArray(), Tags = tags, Length = Length(e, n) };
            into.Add(part);
            return part;
        }
        Dictionary<string, string> T(params string[] kv) => Enumerable.Range(0, kv.Length / 2).ToDictionary(i => kv[2 * i], i => kv[2 * i + 1]);
        Way(rails, 1, T("railway", "rail"), (1, 0, -200), (2, 0, 200));
        var north = Way(roads, 2, T("highway", "primary", "bridge", "yes", "layer", "1"), (10, -7.5, 25), (11, 5.6, 30.5));
        Way(roads, 3, T("highway", "primary"), (12, -200, -50), (10, -7.5, 25));
        var east = Way(roads, 4, T("highway", "primary"), (11, 5.6, 30.5), (13, 200, 100));
        var wide = Way(roads, 5, T("highway", "primary", "bridge", "yes", "layer", "1"), (20, -20, -60), (21, 20, -60));
        Way(roads, 6, T("highway", "primary"), (22, -200, -60), (20, -20, -60));
        var wideEast = Way(roads, 7, T("highway", "primary"), (21, 20, -60), (23, 200, -60));
        // a road in its own cutting at E = 135, beside the end of a bridge over nothing (100 to 130 m), not under it
        Way(roads, 8, T("highway", "residential"), (30, 135, -150), (31, 135, -100));
        var beside = Way(roads, 9, T("highway", "primary", "bridge", "yes", "layer", "1"), (32, 100, -120), (33, 130, -120));
        Way(roads, 10, T("highway", "primary"), (34, 60, -120), (32, 100, -120));
        var besideEast = Way(roads, 11, T("highway", "primary"), (33, 130, -120), (35, 200, -120));
        var (lat0, lon0) = plane.ToLatLon(-250, -250);
        var (lat1, lon1) = plane.ToLatLon(250, 250);
        var region = new Region
        {
            Pbf = "selfcheck.osm.pbf", Crs = "tm:43,-81,1,0,0:wgs84", Plane = plane, Box = (lat0, lon0, lat1, lon1), Roads = roads, Rails = rails,
            Platforms = [], Points = [], RailPoints = [], Relations = [], Nodes = nodes, Rules = RulesProfile.Ontario,
        };
        Prepare(region);
        var lines = Lines(region, new CheckSpace(onPlane, new CutGround()));
        var byUuid = lines.GroupBy(l => l.Uuid).ToDictionary(g => g.Key, g => g.First());
        var deck = byUuid[north.Uuid].Line;
        Expect(Math.Abs(deck.Z[0] - (240 + EndLift)) < 0.01 && Math.Abs(deck.Z[^1] - (240 + EndLift)) < 0.01,
            $"the end over the cutting takes the ground beyond it, the deck stays level ({deck.Z[0]:F2} to {deck.Z[^1]:F2})");
        var raise = byUuid[east.Uuid].Notches;
        Expect(raise is { Length: 1 } && raise[0].Raise && raise[0].From == 0 && raise[0].To > 1 && raise[0].To < 10 && Math.Abs(raise[0].ZFrom - 240) < 0.01,
            $"its approach is raised from the end across the band ({(raise is { Length: > 0 } ? $"{raise[0].From:F1}-{raise[0].To:F1} m at {raise[0].ZFrom:F2}" : "none")})");
        var far = byUuid[wide.Uuid].Line;
        Expect(Math.Abs(far.Z[0] - (240 + EndLift)) < 0.01 && Math.Abs(far.Z[^1] - (240 + EndLift)) < 0.01 && byUuid[wideEast.Uuid].Notches == null,
            $"a bridge whose ends lie clear of the line is as it was ({far.Z[0]:F2} to {far.Z[^1]:F2})");
        var side = byUuid[beside.Uuid].Line;
        Expect(Math.Abs(side.Z[^1] - (232 + EndLift)) < 0.01 && byUuid[besideEast.Uuid].Notches == null,
            $"an end beside a line that does not pass under its bridge is as it was ({side.Z[^1]:F2})");
        // an approach that ends at its bridge: its last point, summed a hair past the window's end, is still raised (#3396)
        var y = new double[] { 232, 232, 232 };
        RoadExtractor.Lower([new RoadExtractor.Notch(2, 10, 240, 240, Raise: true)], 0, [0, 5, 10 + 1e-7], y, 0);
        Expect(y[0] == 232 && y[1] == 240 && y[2] == 240, $"a raised window holds the line's last point at its end ({y[0]:F2}, {y[1]:F2}, {y[2]:F2})");
        return fails;
    }

    /// <summary>The check's ground: 240 m, and cuttings 8 m deep 7 m either side of the railway at E = 0 and of the road at E = 135, S of N = -100.</summary>
    private sealed class CutGround : IGround
    {
        public double? Sample(double x, double y) => Math.Abs(x) < 7 || (Math.Abs(x - 135) < 7 && y < -100) ? 232 : 240;
    }

    /// <summary>The check's plane: the made-up ways' own metres, looked up by their points' latitude and longitude.</summary>
    private sealed class CheckSpace(Dictionary<(double, double), (double, double)> onPlane, IGround ground) : IRoadSpace<TileId>
    {
        public IReadOnlyCollection<TileId> Tiles => [];
        public bool Writes(TileId tile) => false;
        public bool Carves(TileId tile) => false;
        public ISourceRegion Lv95Region(double marginM) => throw new NotSupportedException();
        public GeoPackageReader.Polyline FromLv95(GeoPackageReader.Polyline line) => throw new NotSupportedException();
        public (double X, double Y) FromLv95(double e, double n, double h) => throw new NotSupportedException();
        public (double X, double Y) FromLatLon(double latDeg, double lonDeg) => onPlane[(latDeg, lonDeg)];
        public IGround Ground => ground;
        public List<RoadPiece<TileId>> Split(GeoPackageReader.Polyline line) => throw new NotSupportedException();
        public TileId TileAt(double x, double y) => throw new NotSupportedException();
        public (float X, float Y, float Z) ToTile(TileId tile, double x, double y, double h) => throw new NotSupportedException();
        public RoadTile NewTile(TileId tile) => throw new NotSupportedException();
        public IEnumerable<(TileId Tile, int Quad, double X, double Y)> QuadsNear(double x, double y, double reach) => [];
    }
}
