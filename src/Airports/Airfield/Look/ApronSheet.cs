using Godot;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Airfield;

/// <summary>
/// The realistic styles' paved ground of an airport (#3366), laid on the leaves' own triangles by cell as the paint is, on a worker: concrete
/// slabs (<c>real_apron.gdshader</c>) under the paint, and over it the rubber and stains (<c>real_apron_wear.gdshader</c>). Metres in the airport's frame.
/// </summary>
public static class ApronSheet
{
    /// <summary>One cell's arrays. Slabs: UV metres along and across them, UV2 metres from the edge, the apron's number.
    /// Wear: UV metres along and from the middle, UV2 kind and strength, COLOR.r the track over 20 m.</summary>
    public sealed record Data(Vector3[] Vertices, Color[] Colors, Vector2[] Uvs, Vector2[] Uv2s, int[] Indices);

    /// <summary>Above the ground's triangles: the slabs lie under the paint (0.02), the wear over it.</summary>
    private const double SlabLift = 0.010, WearLift = 0.026;
    private const double Root = 24, Drape = 0.008;

    private sealed class Sheet
    {
        public readonly List<Vector3> V = [];
        public readonly List<Color> C = [];
        public readonly List<Vector2> Uv = [], Uv2 = [];
        public readonly List<int> I = [];
        public readonly Dictionary<(int, int), int> At = [];
        public Data Done() => new(V.ToArray(), C.ToArray(), Uv.ToArray(), Uv2.ToArray(), I.ToArray());
    }

    private static Sheet Of(Dictionary<(int, int), Sheet> sheets, SitePoint p)
    {
        var key = ((int)Math.Floor(p.X / AirfieldMeshes.Cell), (int)Math.Floor(p.Y / AirfieldMeshes.Cell));
        if (!sheets.TryGetValue(key, out var s)) sheets[key] = s = new();
        return s;
    }

    private static List<Data> Done(Dictionary<(int, int), Sheet> sheets) => sheets.OrderBy(s => s.Key).Where(s => s.Value.I.Count > 0).Select(s => s.Value.Done()).ToList();

    // ---- the slabs ----

    public static List<Data> Slabs(AirportSite site, AirfieldSurvey ground)
    {
        var all = new List<Data>();
        foreach (var f in ApronSurface.Slabs(site))
        {
            // (an apron's own cells: a vertex shared by two aprons would have one's slabs)
            var sheets = new Dictionary<(int, int), Sheet>();
            Lay(sheets, f, ground);
            all.AddRange(Done(sheets));
        }
        return all;
    }

    private static void Lay(Dictionary<(int, int), Sheet> sheets, SlabField f, AirfieldSurvey ground)
    {
        SitePoint u = SitePoint.Dir(f.Axis), v = new(-u.Y, u.X), zero = f.Area.Outer[0];
        SitePoint Plan(double a, double b) => zero + u * a + v * b;
        var ring = f.Area.Outer.Select(p => (A: SiteGeometry.Dot(p - zero, u), B: SiteGeometry.Dot(p - zero, v))).ToList();
        int a0 = (int)Math.Floor(ring.Min(p => p.A) / Root), a1 = (int)Math.Ceiling(ring.Max(p => p.A) / Root);
        int b0 = (int)Math.Floor(ring.Min(p => p.B) / Root), b1 = (int)Math.Ceiling(ring.Max(p => p.B) / Root);
        var cuts = f.Not.Select(n => (Area: n, X0: n.Outer.Min(p => p.X), Y0: n.Outer.Min(p => p.Y), X1: n.Outer.Max(p => p.X), Y1: n.Outer.Max(p => p.Y))).ToList();
        var near = new List<SiteArea>();
        for (int i = a0; i < a1; i++)
            for (int j = b0; j < b1; j++)
            {
                var mid = Plan((i + 0.5) * Root, (j + 0.5) * Root);
                const double reach = Root;   // past a cell's corner
                double own = ApronSurface.Inside(f.Area, mid);
                if (own < -reach) continue;
                near.Clear();
                bool gone = false;
                foreach (var c in cuts)
                {
                    if (mid.X < c.X0 - reach || mid.X > c.X1 + reach || mid.Y < c.Y0 - reach || mid.Y > c.Y1 + reach) continue;
                    double d = ApronSurface.Inside(c.Area, mid);
                    if (d > reach) { gone = true; break; }
                    if (d > -reach) near.Add(c.Area);
                }
                if (gone) continue;
                bool whole = own > reach && near.Count == 0;
                Cell(i * Root, j * Root, Root, whole);
            }

        double Edge(SitePoint p, bool whole)
        {
            if (whole) return Root;
            double d = ApronSurface.Inside(f.Area, p);
            foreach (var n in near) d = Math.Min(d, -ApronSurface.Inside(n, p));
            return Math.Min(d, Root);
        }

        void Cell(double a, double b, double size, bool whole)
        {
            Span<SitePoint> p = [Plan(a, b), Plan(a + size, b), Plan(a + size, b + size), Plan(a, b + size)];
            var centre = Plan(a + size / 2, b + size / 2);
            double e = Edge(centre, whole);
            if (e < -size * 0.75) return;
            bool cut = e < size * 0.75, split = false;
            if (size > (cut ? 0.8 : 1.6))
            {
                split = cut;
                if (!split)
                {
                    // does the ground leave the plane of the corners inside it
                    float y0 = ground.At(p[0]).Y, y1 = ground.At(p[1]).Y, y2 = ground.At(p[2]).Y, y3 = ground.At(p[3]).Y;
                    split = Math.Abs(ground.At(centre).Y - (y0 + y2) / 2) > Drape || Math.Abs(ground.At((p[0] + p[1]) * 0.5).Y - (y0 + y1) / 2) > Drape
                        || Math.Abs(ground.At((p[1] + p[2]) * 0.5).Y - (y1 + y2) / 2) > Drape || Math.Abs(ground.At((p[2] + p[3]) * 0.5).Y - (y2 + y3) / 2) > Drape
                        || Math.Abs(ground.At((p[3] + p[0]) * 0.5).Y - (y3 + y0) / 2) > Drape;
                }
            }
            if (split)
            {
                double h = size / 2;
                Cell(a, b, h, whole); Cell(a + h, b, h, whole); Cell(a, b + h, h, whole); Cell(a + h, b + h, h, whole);
                return;
            }
            var s = Of(sheets, centre);
            int i0 = Point(a, b), i1 = Point(a + size, b), i2 = Point(a + size, b + size), i3 = Point(a, b + size);
            s.I.AddRange([i0, i2, i1, i0, i3, i2]);

            int Point(double x, double y)
            {
                var key = ((int)Math.Round(x * 16), (int)Math.Round(y * 16));
                if (s.At.TryGetValue(key, out int at)) return at;
                var q = Plan(x, y);
                s.V.Add(ground.At(q, SlabLift));
                s.C.Add(Colors.White);
                s.Uv.Add(new((float)x, (float)y));
                s.Uv2.Add(new((float)Edge(q, whole), f.Seed));
                return s.At[key] = s.V.Count - 1;
            }
        }
    }

    // ---- the wear ----

    public static List<Data> Wear(AirportSite site, AirfieldSurvey ground)
    {
        var sheets = new Dictionary<(int, int), Sheet>();
        foreach (var w in ApronSurface.Wear(site))
        {
            var line = w.Line;
            var side = new SitePoint[line.Length];
            for (int i = 0; i < line.Length; i++) side[i] = PathLine.Side(line, i) * (w.Width / 2);
            int strips = Math.Max(1, (int)Math.Ceiling(w.Width / 6));
            double along = 0;
            var colour = new Color((float)(w.Track / 20), 0, 0);
            for (int i = 1; i < line.Length; i++)
            {
                double length = line[i - 1].DistanceTo(line[i]);
                int n = Math.Max(1, (int)Math.Ceiling(length / 12));
                for (int t = 0; t < n; t++)
                    for (int k = 0; k < strips; k++)
                        Piece(i, (double)t / n, (double)(t + 1) / n, -1 + 2.0 * k / strips, -1 + 2.0 * (k + 1) / strips);
                along += length;

                void Piece(int seg, double t0, double t1, double l0, double l1)
                {
                    SitePoint At(double t, double l) => line[seg - 1] + (line[seg] - line[seg - 1]) * t + (side[seg - 1] + (side[seg] - side[seg - 1]) * t) * l;
                    var centre = At((t0 + t1) / 2, (l0 + l1) / 2);
                    Vector3 p00 = ground.At(At(t0, l0), WearLift), p01 = ground.At(At(t0, l1), WearLift), p10 = ground.At(At(t1, l0), WearLift), p11 = ground.At(At(t1, l1), WearLift);
                    double size = Math.Max((t1 - t0) * length, (l1 - l0) * w.Width / 2);
                    if (size > 1.6 && Math.Abs(ground.At(centre, WearLift).Y - (p00.Y + p11.Y + p01.Y + p10.Y) / 4) > Drape)
                    {
                        double tm = (t0 + t1) / 2, lm = (l0 + l1) / 2;
                        Piece(seg, t0, tm, l0, lm); Piece(seg, tm, t1, l0, lm); Piece(seg, t0, tm, lm, l1); Piece(seg, tm, t1, lm, l1);
                        return;
                    }
                    var s = Of(sheets, centre);
                    int v = s.V.Count;
                    s.V.AddRange([p00, p01, p10, p11]);
                    foreach (var (t, l) in new[] { (t0, l0), (t0, l1), (t1, l0), (t1, l1) })
                    {
                        s.C.Add(colour);
                        s.Uv.Add(new((float)(along + t * length), (float)(l * w.Width / 2)));
                        s.Uv2.Add(new((float)w.Kind, (float)w.Strength));
                    }
                    s.I.AddRange([v, v + 2, v + 3, v, v + 3, v + 1]);
                }
            }
        }
        return Done(sheets);
    }
}
