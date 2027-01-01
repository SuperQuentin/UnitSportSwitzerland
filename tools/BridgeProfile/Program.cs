using System.Text.Json;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.BridgeProfile;

/// <summary>
/// The height profile along the road or track through a bridge of a built cube store, 150 m either side of it, every metre: the
/// line, the leaf's ground (before the game cuts or fills it to the road), the deck's underside as the game sizes it, the lines
/// that pass below, and the height steps where the line's pieces join. Prints the numbers and writes the profile for <c>draw.py</c>.
/// <code>BridgeProfile STORE CLASS LAT LON OUT.json [--from-end]</code>
/// STORE is a folder of <c>.cubl</c> bundles with heights and built roads, CLASS a <see cref="RoadClass"/>, LAT LON a point on the
/// bridge, or with <c>--from-end</c> the point where a line starts (a ramp at a bridge's end).
/// </summary>
internal static class Program
{
    /// <summary>The profile runs this far past the bridge, metres.</summary>
    private const double Either = 150;

    /// <summary>Pieces join where their ends lie this close in plan, metres.</summary>
    private const double Join = 0.6;

    private readonly record struct Pt(double X, double Y, double H);

    /// <summary>One metre of the profile: distance along, place, height, the ground on the line and its highest across the width.</summary>
    private readonly record struct Station(double S, double X, double Y, double H, double Ground, double Top, bool Bridge);

    private sealed record Piece(RoadSegment Segment, Pt[] Points)
    {
        public bool Bridge => (Segment.Flags & RoadFlags.Bridge) != 0;
        public Piece Turned() => this with { Points = Points.Reverse().ToArray() };
    }

    private sealed record Below(double S, double H, string Class, double Width, double Road) { public double Clear { get; set; } }
    private sealed record Deck(double From, double To, double Depth, double GroundOver, List<Below> Below);
    private sealed record Step(double S, double Height);

    private static int Main(string[] args)
    {
        if (args.Length is not (5 or 6) || !Enum.TryParse<RoadClass>(args[1], out var cls) || !double.TryParse(args[2], out double lat) || !double.TryParse(args[3], out double lon))
        {
            Console.Error.WriteLine("BridgeProfile STORE CLASS LAT LON OUT.json [--from-end]");
            return 2;
        }
        bool fromEnd = args.Length == 6 && args[5] == "--from-end";
        var place = new Place(args[0], lat, lon);
        var same = place.Pieces.Where(p => p.Segment.Class == cls).ToList();
        var first = fromEnd
            ? same.MinBy(p => Math.Min(FromPoint(p.Points[0]), FromPoint(p.Points[^1])))
            : same.Where(p => p.Bridge).MinBy(p => FromPoint(p.Points));
        if (first == null) { Console.Error.WriteLine($"no {cls}{(fromEnd ? "" : " bridge")} near {lat},{lon} in {args[0]}"); return 1; }

        var (chain, at) = Chain(first, same, fromEnd);
        var (stations, steps) = Walk(chain, at, place, fromEnd);
        var decks = Decks(stations, chain, place, cls);

        Console.WriteLine($"{Path.GetFileNameWithoutExtension(args[4])}: {cls}, {chain.Count} pieces, largest step where they join {(steps.Count == 0 ? 0 : steps.Max(s => s.Height)) * 100:F1} cm");
        foreach (var d in decks)
            Console.WriteLine($"  bridge {d.From:F0}..{d.To:F0} m, drawn {d.Depth:F2} m deep, ground against the deck at its highest {d.GroundOver:+0.00;-0.00} m"
                + string.Concat(d.Below.Select(b => $"; {b.Class} below at {b.S:F0} m, {b.H:F2}, clear {b.Clear:F2} m")));
        File.WriteAllText(args[4], JsonSerializer.Serialize(new { Class = cls.ToString(), Stations = stations, Steps = steps, Decks = decks }));
        return 0;
    }

    /// <summary>The line through the first piece, on over the pieces of its class that go straightest on, and the first piece's place in it.</summary>
    private static (List<Piece> Chain, int At) Chain(Piece first, List<Piece> same, bool fromEnd)
    {
        // from the point on, else west to east or south to north, so that two stores give the same direction
        var a = first.Points[0]; var b = first.Points[^1];
        bool turn = fromEnd ? FromPoint(a) > FromPoint(b) : Math.Abs(b.X - a.X) > Math.Abs(b.Y - a.Y) ? b.X < a.X : b.Y < a.Y;
        var chain = new List<Piece> { turn ? first.Turned() : first };
        var used = new HashSet<RoadSegment>(ReferenceEqualityComparer.Instance) { first.Segment };
        Grow();
        if (fromEnd) return (chain, 0);
        int after = chain.Count;
        chain = chain.AsEnumerable().Reverse().Select(p => p.Turned()).ToList();
        Grow();
        chain = chain.AsEnumerable().Reverse().Select(p => p.Turned()).ToList();
        return (chain, chain.Count - after);

        void Grow()
        {
            for (double got = 0; got < Either + 20;)
            {
                var end = chain[^1].Points[^1]; var before = chain[^1].Points[^2];
                Piece? best = null; double straight = 0.7;
                foreach (var s in same)
                {
                    if (used.Contains(s.Segment)) continue;
                    foreach (var p in (Piece[])[s, s.Turned()])
                    {
                        if (Plan(p.Points[0], end) > Join) continue;
                        double cos = Cos(before, end, p.Points[0], p.Points[1]);
                        if (cos > straight) (straight, best) = (cos, p);
                    }
                }
                if (best == null) return;
                used.Add(best.Segment);
                chain.Add(best);
                if (!best.Bridge) got += Length(best.Points);
            }
        }
    }

    /// <summary>Every metre along the line, 0 at the middle of the first bridge (or at the line's start), and the steps where pieces join.</summary>
    private static (List<Station>, List<Step>) Walk(List<Piece> chain, int at, Place place, bool fromEnd)
    {
        double before = chain.Take(at).Sum(p => Length(p.Points)), own = Length(chain[at].Points);
        double zero = fromEnd ? 0 : before + own / 2, half = fromEnd ? 0 : own / 2;
        var stations = new List<Station>(); var steps = new List<Step>();
        double s0 = -zero;
        for (int k = 0; k < chain.Count; k++)
        {
            var p = chain[k].Points; double w = chain[k].Segment.Width;
            if (k > 0 && Math.Abs(s0) <= half + Either) steps.Add(new Step(s0, Math.Abs(p[0].H - chain[k - 1].Points[^1].H)));
            for (int i = 1; i < p.Length; i++)
            {
                double l = Plan(p[i], p[i - 1]);
                if (l < 1e-6) continue;
                double dx = (p[i].X - p[i - 1].X) / l, dy = (p[i].Y - p[i - 1].Y) / l;
                for (double d = 0; d < l; d += 1)
                {
                    double s = s0 + d;
                    if (Math.Abs(s) > half + Either) continue;
                    double x = p[i - 1].X + dx * d, y = p[i - 1].Y + dy * d, g = place.Ground(x, y), top = g;
                    for (int o = -4; o <= 4; o++) top = Math.Max(top, place.Ground(x - dy * o * w / 8, y + dx * o * w / 8));
                    stations.Add(new Station(s, x, y, p[i - 1].H + (p[i].H - p[i - 1].H) * d / l, g, top, chain[k].Bridge));
                }
                s0 += l;
            }
        }
        return (stations, steps);
    }

    /// <summary>
    /// Each bridge along the line: its deck's depth as the game draws it (roads <c>BridgeBuilder.Size</c>, tracks and paths the plain slab
    /// of <c>RoadMeshBuilder.AppendBridgeStructure</c>; keep them in step), the ground against it, and the lines that pass below with
    /// their clearance.
    /// </summary>
    private static List<Deck> Decks(List<Station> stations, List<Piece> chain, Place place, RoadClass cls)
    {
        var own = new HashSet<RoadSegment>(chain.Select(p => p.Segment), ReferenceEqualityComparer.Instance);
        var decks = new List<Deck>();
        for (int i = 0; i < stations.Count; i++)
        {
            if (!stations[i].Bridge) continue;
            int from = i;
            while (i + 1 < stations.Count && stations[i + 1].Bridge) i++;
            var run = stations.GetRange(from, i - from + 1);
            var below = new List<Below>();
            foreach (var p in place.Pieces)
                if (!own.Contains(p.Segment))
                    for (int j = 1; j < p.Points.Length; j++)
                        for (int k = 1; k < run.Count; k++)
                            if (Cross(run[k - 1], run[k], p.Points[j - 1], p.Points[j]) is { } c && c.Road - c.Line > 0.5)
                                below.Add(new Below(run[k - 1].S, c.Line, p.Segment.Class.ToString(), p.Segment.Width, c.Road));
            bool motorway = cls is RoadClass.Motorway or RoadClass.Expressway or RoadClass.Ramp, viaduct = run.Max(s => s.H - s.Ground) >= 10;
            bool slab = cls is RoadClass.Railway or RoadClass.Path;
            double depth = slab ? 0.7 : motorway ? (viaduct ? 2.2 : 1.3) : viaduct ? 1.5 : 0.9;
            if (!slab && below.Count > 0) depth = Math.Clamp(below.Min(b => b.Road - b.H) - 4.6, 0.6, depth);
            foreach (var b in below) b.Clear = b.Road - depth - b.H;
            decks.Add(new Deck(run[0].S, run[^1].S, depth, run.Max(s => s.Top - s.H), below));
        }
        return decks;
    }

    /// <summary>Where a line crosses a metre of the profile in plan: the profile's height and the line's.</summary>
    private static (double Road, double Line)? Cross(Station a, Station b, Pt p, Pt q)
    {
        double rx = b.X - a.X, ry = b.Y - a.Y, sx = q.X - p.X, sy = q.Y - p.Y, den = rx * sy - ry * sx;
        if (Math.Abs(den) < 1e-9) return null;
        double t = ((p.X - a.X) * sy - (p.Y - a.Y) * sx) / den, u = ((p.X - a.X) * ry - (p.Y - a.Y) * rx) / den;
        if (t < 0 || t > 1 || u < 0 || u > 1) return null;
        return (a.H + (b.H - a.H) * t, p.H + (q.H - p.H) * u);
    }

    private static double Plan(Pt a, Pt b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
    private static double Length(Pt[] p) => Enumerable.Range(1, p.Length - 1).Sum(i => Plan(p[i], p[i - 1]));
    private static double FromPoint(Pt p) => Math.Sqrt(p.X * p.X + p.Y * p.Y);

    private static double FromPoint(Pt[] p) => Enumerable.Range(1, p.Length - 1).Min(i =>
    {
        double dx = p[i].X - p[i - 1].X, dy = p[i].Y - p[i - 1].Y;
        double t = Math.Clamp(-(p[i - 1].X * dx + p[i - 1].Y * dy) / Math.Max(dx * dx + dy * dy, 1e-9), 0, 1);
        return FromPoint(new Pt(p[i - 1].X + dx * t, p[i - 1].Y + dy * t, 0));
    });

    private static double Cos(Pt a, Pt b, Pt c, Pt d) =>
        ((b.X - a.X) * (d.X - c.X) + (b.Y - a.Y) * (d.Y - c.Y)) / Math.Max(Plan(a, b) * Plan(c, d), 1e-9);

    /// <summary>The leaves within 900 m of the point: their ground and their built lines, in metres east and north of it.</summary>
    private sealed class Place
    {
        private const double Reach = 900, PerLat = 111130;
        private readonly double _lat, _lon, _perLon;
        private readonly Dictionary<CubeKey, CubeTile> _heights = new();

        public List<Piece> Pieces { get; } = new();

        public Place(string store, double lat, double lon)
        {
            (_lat, _lon, _perLon) = (lat, lon, 111320 * Math.Cos(lat * Math.PI / 180));
            foreach (var file in Directory.GetFiles(store, "*.cubl"))
                foreach (var (key, bytes) in CubeBundle.ReadAllEntries(file, CubeBundle.LeafMagic))
                {
                    if (Math.Abs(key.Centre.LatDeg - lat) * PerLat > Reach || Math.Abs(key.Centre.LonDeg - lon) * _perLon > Reach) continue;
                    var leaf = CubeLeafCodec.Decode(bytes);
                    if (leaf.Find(LeafKind.Heights) is { } h) _heights[key] = LeafHeights.Decode(h);
                    if (leaf.Find(LeafKind.Roads) is not { } roads) continue;
                    foreach (var s in LeafRoads.Decode(roads).Segments)
                        if (s.PointCount > 1) Pieces.Add(new Piece(s, Enumerable.Range(0, s.PointCount).Select(i => Local(key, s.Points, i)).ToArray()));
                }
        }

        private Pt Local(CubeKey key, float[] p, int i)
        {
            var g = Ellipsoid.Wgs84.ToGeodetic(key.Anchor.ToEcef(p[3 * i], p[3 * i + 1], p[3 * i + 2]));
            return new Pt((g.LonDeg - _lon) * _perLon, (g.LatDeg - _lat) * PerLat, g.H);
        }

        /// <summary>The leaf's ground at a place, between its four lattice points; NaN where the store has none.</summary>
        public double Ground(double x, double y)
        {
            var (face, u, v) = CubeSphere.FromLatLon(_lat + y / PerLat, _lon + x / _perLon);
            var key = CubeKey.FromFace(face, u, v, 14);
            if (!_heights.TryGetValue(key, out var t)) return double.NaN;
            double fi = (u + 1) * 0.5 * (1L << (14 + t.Bits)) - ((long)key.X << t.Bits), fj = (v + 1) * 0.5 * (1L << (14 + t.Bits)) - ((long)key.Y << t.Bits);
            int i = Math.Clamp((int)Math.Floor(fi), 0, t.Side - 2), j = Math.Clamp((int)Math.Floor(fj), 0, t.Side - 2);
            double a = fi - i, b = fj - j;
            return (t.HeightAt(i, j) * (1 - a) + t.HeightAt(i + 1, j) * a) * (1 - b) + (t.HeightAt(i, j + 1) * (1 - a) + t.HeightAt(i + 1, j + 1) * a) * b;
        }
    }
}
