using System.Collections.Concurrent;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// The built ground and buildings an airport's network is laid on (#2580), by latitude and longitude, so the same stage
/// works anywhere on Earth: a cube region's leaves (<see cref="Leaves"/>) or an LV95 build's tiles (<see cref="Tiles"/>).
/// </summary>
public abstract class SiteGround
{
    /// <summary>The ground's ellipsoidal height at a place, NaN off the build.</summary>
    public abstract double HeightAt(double latDeg, double lonDeg);

    /// <summary>The corners (three by three) of the triangles of every building near a box, S W N E.</summary>
    protected abstract IEnumerable<EcefPos> Buildings(double south, double west, double north, double east);

    /// <summary>What the build says of a site: ground and roofs above its origin.</summary>
    public SiteSurvey Survey(AirportSite site, IEnumerable<SitePoint> extent, Func<double, double, bool>? paved = null)
    {
        double Ground(SitePoint p) => site.ToGeo(p) is var g ? HeightAt(g.Lat, g.Lon) - site.Origin.H : 0;
        var pts = extent.ToList();
        var roofs = pts.Count == 0 ? null : new Roofs(this, site, pts.Min(p => p.X), pts.Min(p => p.Y), pts.Max(p => p.X), pts.Max(p => p.Y));
        return new()
        {
            Ground = Ground,
            Roof = roofs == null ? null : roofs.At,
            Paved = paved == null ? null : p => site.ToGeo(p) is var g && paved(g.Lat, g.Lon),
        };
    }

    /// <summary>The highest building point over a 2 m raster of the site's plane, metres above its origin.</summary>
    private sealed class Roofs
    {
        private const double Cell = 2;
        private readonly double _x0, _y0;
        private readonly int _w, _h;
        private readonly float[] _top;

        public Roofs(SiteGround ground, AirportSite site, double x0, double y0, double x1, double y1)
        {
            (_x0, _y0) = (x0, y0);
            (_w, _h) = ((int)((x1 - x0) / Cell) + 1, (int)((y1 - y0) / Cell) + 1);
            _top = new float[_w * _h];
            Array.Fill(_top, float.NaN);
            var corners = new[] { new SitePoint(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1) }.Select(p => site.ToGeo(p)).ToList();
            var frame = site.Frame();
            Span<double> t = stackalloc double[9];
            int k = 0;
            foreach (var p in ground.Buildings(corners.Min(c => c.Lat), corners.Min(c => c.Lon), corners.Max(c => c.Lat), corners.Max(c => c.Lon)))
            {
                var (x, _, z) = frame.ToLocal(p);
                (t[k], t[k + 1], t[k + 2]) = (x, -z, Ellipsoid.Wgs84.ToGeodetic(p).H - site.Origin.H);
                if ((k += 3) < 9) continue;
                k = 0;
                Fill(t);
            }
        }

        private void Fill(ReadOnlySpan<double> t)
        {
            double ax = t[0], ay = t[1], bx = t[3], by = t[4], cx = t[6], cy = t[7];
            double area = (bx - ax) * (cy - ay) - (cx - ax) * (by - ay);
            if (Math.Abs(area) < 1e-6) return;   // a wall seen from above
            int c0 = Math.Max(0, (int)((Math.Min(ax, Math.Min(bx, cx)) - _x0) / Cell)), c1 = Math.Min(_w - 1, (int)((Math.Max(ax, Math.Max(bx, cx)) - _x0) / Cell));
            int r0 = Math.Max(0, (int)((Math.Min(ay, Math.Min(by, cy)) - _y0) / Cell)), r1 = Math.Min(_h - 1, (int)((Math.Max(ay, Math.Max(by, cy)) - _y0) / Cell));
            for (int r = r0; r <= r1; r++)
                for (int c = c0; c <= c1; c++)
                {
                    double x = _x0 + (c + 0.5) * Cell, y = _y0 + (r + 0.5) * Cell;
                    double wa = ((bx - x) * (cy - y) - (cx - x) * (by - y)) / area, wb = ((cx - x) * (ay - y) - (ax - x) * (cy - y)) / area, wc = 1 - wa - wb;
                    if (wa < 0 || wb < 0 || wc < 0) continue;
                    float h = (float)(wa * t[2] + wb * t[5] + wc * t[8]);
                    ref float top = ref _top[r * _w + c];
                    if (!(top >= h)) top = h;
                }
        }

        public double At(SitePoint p)
        {
            int c = (int)Math.Floor((p.X - _x0) / Cell), r = (int)Math.Floor((p.Y - _y0) / Cell);
            return c >= 0 && r >= 0 && c < _w && r < _h ? _top[r * _w + c] : double.NaN;
        }
    }

    /// <summary>A cube region's leaves: their height lattice as it is, their buildings.</summary>
    public sealed class Leaves(RegionHeights region) : SiteGround
    {
        private readonly int _level = region.Leaves.Count > 0 ? region.Leaves[0].Level : 14;
        private readonly HashSet<CubeKey> _has = region.Leaves.ToHashSet();
        private readonly ConcurrentDictionary<CubeKey, Lazy<CubeTile?>> _tiles = new();

        public override double HeightAt(double latDeg, double lonDeg)
        {
            var (face, u, v) = CubeSphere.FromLatLon(latDeg, lonDeg);
            var key = CubeKey.FromFace(face, u, v, _level);
            if (!_has.Contains(key) || _tiles.GetOrAdd(key, k => new(() => region.Read(k))).Value is not { } tile) return double.NaN;
            int n = tile.Side - 1;
            double x = Math.Clamp((u - key.U0) / key.Size, 0, 1) * n, y = Math.Clamp((v - key.V0) / key.Size, 0, 1) * n;
            int i = Math.Min((int)x, n - 1), j = Math.Min((int)y, n - 1);
            (x, y) = (x - i, y - j);
            return (tile.HeightAt(i, j) * (1 - x) + tile.HeightAt(i + 1, j) * x) * (1 - y) + (tile.HeightAt(i, j + 1) * (1 - x) + tile.HeightAt(i + 1, j + 1) * x) * y;
        }

        protected override IEnumerable<EcefPos> Buildings(double south, double west, double north, double east)
        {
            // a leaf is ~1.2 km: its centre at most that far outside the box
            double la = 0.015, lo = la / Math.Cos(south * Math.PI / 180);
            foreach (var key in region.Leaves)
            {
                var c = key.Centre;
                if (c.LatDeg < south - la || c.LatDeg > north + la || c.LonDeg < west - lo || c.LonDeg > east + lo) continue;
                if (region.ReadKind(key, LeafKind.Buildings) is not { } section) continue;
                var anchor = key.Anchor;
                foreach (var b in LeafBuildings.Decode(section).Buildings)
                    for (int k = 0; k + 8 < b.Triangles.Length; k += 9)
                        for (int m = k; m < k + 9; m += 3) yield return anchor.ToEcef(b.Triangles[m], b.Triangles[m + 1], b.Triangles[m + 2]);
            }
        }
    }

    /// <summary>An LV95 build's tiles, by their ground (LHN95 at an LV95 point) and buildings.</summary>
    public sealed class Tiles(Func<double, double, double> ground, Func<TileId, BuildingTile?> buildings) : SiteGround
    {
        public override double HeightAt(double latDeg, double lonDeg)
        {
            var (e, n, _) = SwissGeodesy.FromWgs84(new Geodetic(latDeg, lonDeg, SwissGeodesy.GroundH));
            double h = ground(e, n);
            return double.IsNaN(h) ? h : SwissGeodesy.ToWgs84(e, n, h).H;
        }

        protected override IEnumerable<EcefPos> Buildings(double south, double west, double north, double east)
        {
            var corners = new[] { (south, west), (south, east), (north, west), (north, east) }
                .Select(c => SwissGeodesy.FromWgs84(new Geodetic(c.Item1, c.Item2, SwissGeodesy.GroundH))).ToList();
            var a = TileId.FromLv95(corners.Min(c => c.E), corners.Min(c => c.N));
            var b = TileId.FromLv95(corners.Max(c => c.E), corners.Max(c => c.N));
            for (int te = Math.Min(a.E, b.E); te <= Math.Max(a.E, b.E); te++)
                for (int tn = Math.Min(a.N, b.N); tn <= Math.Max(a.N, b.N); tn++)
                {
                    var id = new TileId(te, tn);
                    if (buildings(id) is not { } tile) continue;
                    foreach (var bld in tile.Buildings)
                        for (int k = 0; k + 8 < bld.Triangles.Length; k += 9)
                            for (int m = k; m < k + 9; m += 3)
                            {
                                var g = SwissGeodesy.ToWgs84(id.MinE + bld.Triangles[m], id.MaxN - bld.Triangles[m + 2], bld.Triangles[m + 1]);
                                yield return Ellipsoid.Wgs84.ToEcef(g);
                            }
                }
        }
    }
}
