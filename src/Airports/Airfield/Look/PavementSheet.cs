using Godot;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Airfield;

/// <summary>
/// The asphalt of an airport's taxiways and runways in the realistic styles (#3366): what its network paves (<see cref="AirfieldPaving"/>) and a paved
/// shoulder round it. The ground under it knows paved from grass only by its cells, some metres wide: its edge is a saw, which this lies over.
/// Where a survey drew the airfield, the ground is paved between the ways too (<see cref="AirfieldSurvey.Paved"/>): the asphalt goes on over it.
/// The concrete (<see cref="ApronSheet"/>) lies over it in turn. Drawn by <c>real_pavement.gdshader</c>.
/// </summary>
public static class PavementSheet
{
    /// <summary>The shoulder's width: past the teeth of the ground's cells.</summary>
    public const double Shoulder = 4;

    /// <summary>How far from the network it goes on over ground that is paved.</summary>
    private const double Beyond = 40;

    private const double Root = 24, Fine = 3, Lift = 0.006, Drape = 0.008;

    private readonly record struct Piece(SiteArea Area, double X0, double Y0, double X1, double Y1)
    {
        public bool Near(SitePoint p, double reach) => p.X > X0 - reach && p.X < X1 + reach && p.Y > Y0 - reach && p.Y < Y1 + reach;
    }

    private static Piece Of(SiteArea a) => new(a, a.Outer.Min(p => p.X), a.Outer.Min(p => p.Y), a.Outer.Max(p => p.X), a.Outer.Max(p => p.Y));

    /// <summary>By cell. UV metres on the site's plan, UV2.x metres inside the pavement's edge.</summary>
    public static List<ApronSheet.Data> Lay(AirportSite site, AirfieldSurvey ground)
    {
        var pieces = AirfieldPaving.Of(site).Where(s => s.Surface == SiteSurface.Paved)
            .Select(s => Of(new SiteArea { Outer = Open(s.Rings[0]), Holes = s.Rings.Skip(1).Select(Open).ToList() })).ToList();
        // where the concrete lies there is no asphalt to see
        var concrete = ApronSurface.Slabs(site).Select(f => Of(f.Area)).ToList();
        // a hall has its own floor
        var halls = site.Terminals.Select(t => t.Outline).Concat(site.Buildings.Select(b => b.Outline)).Where(o => o.Outer.Count >= 3).Select(Of).ToList();
        var roots = new Dictionary<(int, int), List<SiteArea>>();
        const double reach = Root + Shoulder, further = Root + Beyond;
        foreach (var p in pieces)
            for (int i = (int)Math.Floor((p.X0 - Beyond) / Root); i <= (int)Math.Floor((p.X1 + Beyond) / Root); i++)
                for (int j = (int)Math.Floor((p.Y0 - Beyond) / Root); j <= (int)Math.Floor((p.Y1 + Beyond) / Root); j++)
                {
                    var middle = new SitePoint((i + 0.5) * Root, (j + 0.5) * Root);
                    double off = ApronSurface.Inside(p.Area, middle);
                    if (off < -further) continue;
                    if (!roots.TryGetValue((i, j), out var near)) roots[(i, j)] = near = [];
                    if (off >= -reach) near.Add(p.Area);
                }

        var sheets = new Dictionary<(int, int), Sheet>();
        foreach (var ((i, j), near) in roots.OrderBy(r => r.Key))
        {
            var middle = new SitePoint((i + 0.5) * Root, (j + 0.5) * Root);
            if (concrete.Exists(c => c.Near(middle, 0) && ApronSurface.Inside(c.Area, middle) > Root)) continue;
            if (near.Count == 0 && !Ground(middle, Root, any: true)) continue;
            Cell(i * Root, j * Root, Root, near);
        }
        return sheets.OrderBy(s => s.Key).Where(s => s.Value.I.Count > 0).Select(s => s.Value.Done()).ToList();

        static List<SitePoint> Open(List<SitePoint> ring) => ring.Count > 1 && ring[0].DistanceTo(ring[^1]) < 1e-6 ? ring[..^1] : ring;

        bool Hall(SitePoint p) => halls.Exists(h => h.Near(p, 0) && ApronSurface.Inside(h.Area, p) > 0);

        // whether the ground is paved all over a square and a little round it, or anywhere in it
        bool Ground(SitePoint middle, double size, bool any = false)
        {
            int n = (int)Math.Ceiling(size / 6) + 1;
            for (int i = -n; i <= n; i++)
                for (int j = -n; j <= n; j++)
                {
                    SitePoint p = new(middle.X + i * 3, middle.Y + j * 3);
                    if ((ground.Paved(p) && !Hall(p)) == any) return any;
                }
            return !any;
        }

        // metres inside ground that is paved, from how much of it is round the point: its cells' saw evened out
        double Over(SitePoint p)
        {
            int n = 0;
            for (int i = -1; i <= 1; i++)
                for (int j = -1; j <= 1; j++)
                    if (ground.Paved(new(p.X + i * 1.8, p.Y + j * 1.8))) n++;
            return n == 0 ? -Shoulder - 1.5 : (n / 9.0 * 2 - 1) * Shoulder;
        }

        double Inside(List<SiteArea> near, SitePoint p)
        {
            double d = Network(near, p);
            return d < Shoulder ? Math.Max(d, Over(p)) : d;
        }

        static double Network(List<SiteArea> near, SitePoint p)
        {
            double d = double.MinValue;
            foreach (var a in near) if ((d = Math.Max(d, ApronSurface.Inside(a, p))) > Root) break;
            return Math.Clamp(d, -Root, Root);
        }

        void Cell(double x, double y, double size, List<SiteArea> near)
        {
            SitePoint a = new(x, y), b = new(x + size, y), c = new(x + size, y + size), d = new(x, y + size), middle = new(x + size / 2, y + size / 2);
            if (Network(near, middle) < -Shoulder - size * 0.75 && !Ground(middle, size, any: true)) return;
            double inside = Inside(near, middle);
            if (size > Fine && inside >= Shoulder && inside < size * 0.75 && Ground(middle, size)) inside = Root;
            // the edge is drawn from the distance across a cell: true over a small one
            bool split = size > Fine && inside < size * 0.75;
            if (!split && size > 1.6)
            {
                float ya = ground.At(a).Y, yb = ground.At(b).Y, yc = ground.At(c).Y, yd = ground.At(d).Y;
                split = Math.Abs(ground.At(middle).Y - (ya + yc) / 2) > Drape || Math.Abs(ground.At((a + b) * 0.5).Y - (ya + yb) / 2) > Drape
                    || Math.Abs(ground.At((b + c) * 0.5).Y - (yb + yc) / 2) > Drape || Math.Abs(ground.At((c + d) * 0.5).Y - (yc + yd) / 2) > Drape
                    || Math.Abs(ground.At((d + a) * 0.5).Y - (yd + ya) / 2) > Drape;
            }
            if (split)
            {
                double h = size / 2;
                Cell(x, y, h, near); Cell(x + h, y, h, near); Cell(x, y + h, h, near); Cell(x + h, y + h, h, near);
                return;
            }
            var key = ((int)Math.Floor(middle.X / AirfieldMeshes.Cell), (int)Math.Floor(middle.Y / AirfieldMeshes.Cell));
            if (!sheets.TryGetValue(key, out var s)) sheets[key] = s = new();
            int i0 = Point(a), i1 = Point(b), i2 = Point(c), i3 = Point(d);
            s.I.AddRange([i0, i2, i1, i0, i3, i2]);

            int Point(SitePoint p)
            {
                var at = ((int)Math.Round(p.X * 16), (int)Math.Round(p.Y * 16));
                if (s.At.TryGetValue(at, out int had)) return had;
                s.V.Add(ground.At(p, Lift));
                s.Uv.Add(new((float)p.X, (float)p.Y));
                s.Uv2.Add(new((float)Inside(near, p), 0));
                return s.At[at] = s.V.Count - 1;
            }
        }
    }

    private sealed class Sheet
    {
        public readonly List<Vector3> V = [];
        public readonly List<Vector2> Uv = [], Uv2 = [];
        public readonly List<int> I = [];
        public readonly Dictionary<(int, int), int> At = [];
        public ApronSheet.Data Done() => new(V.ToArray(), Enumerable.Repeat(Colors.White, V.Count).ToArray(), Uv.ToArray(), Uv2.ToArray(), I.ToArray());
    }
}
