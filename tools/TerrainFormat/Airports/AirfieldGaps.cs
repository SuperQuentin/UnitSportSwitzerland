namespace UnitSport.Terrain.Format.Airports;

/// <summary>
/// The strips left between two paved shapes of one field (#2580): OSM's aprons are drawn to the taxiway's edge as it is, and the
/// taxiway beside them is as wide as a rule says, so a few metres of grass stay between them that no airport has. A gap narrower
/// than <see cref="Limit"/>, with nothing mapped in it, is paving; a wider one is an island and stays grass.
/// </summary>
public static class AirfieldGaps
{
    /// <summary>How far apart the gap is measured along a shape's edge (m).</summary>
    private const double StepM = 1;

    /// <summary>How far a fill reaches into the paving on both sides, so no hairline is left between them (m).</summary>
    private const double OverlapM = 0.3;

    /// <summary>Two edges nearer than this touch (m).</summary>
    private const double TouchM = 0.05;

    private const double CellM = 25;

    /// <summary>The widest gap that is paving: half the field's widest taxiway (11.5 m beside 23 m ones, 3.75 m on a field of 7.5 m ones).</summary>
    public static double Limit(AirportSite site) =>
        site.Taxi.Edges.Where(e => e.Kind != TaxiEdgeKind.Runway).Select(e => e.Width).DefaultIfEmpty(0).Max() / 2;

    /// <summary>
    /// The fills between <paramref name="paved"/>'s shapes, each a closed ring. Measured square to each edge in
    /// <paramref name="from"/> (index into <paramref name="paved"/>), to the nearest other shape; a ray that meets one of
    /// <paramref name="mapped"/> first, or starts in one, fills nothing.
    /// </summary>
    public static IEnumerable<List<SitePoint>> Between(IReadOnlyList<List<SitePoint>> paved, IReadOnlyList<int> from,
        IReadOnlyList<List<SitePoint>> mapped, double limit)
    {
        if (limit <= TouchM) yield break;
        var grid = new Grid(paved, mapped);
        foreach (int own in from)
        {
            var ring = paved[own];
            double side = SiteGeometry.SignedArea(ring) > 0 ? 1 : -1;
            for (int k = 0; k + 1 < ring.Count; k++)
            {
                var a = ring[k];
                double len = a.DistanceTo(ring[k + 1]);
                if (len < TouchM) continue;
                var along = (ring[k + 1] - a) * (1 / len);
                var outward = new SitePoint(along.Y * side, -along.X * side);
                int steps = Math.Max(1, (int)Math.Ceiling(len / StepM));
                var near = new List<SitePoint>();
                var far = new List<SitePoint>();
                for (int s = 0; s <= steps + 1; s++)
                {
                    // the ends a hair inside the edge, where the next edge's shape does not touch it
                    var p = a + along * Math.Clamp(len * s / steps, 0.01, len - 0.01);
                    if (s <= steps && grid.Gap(own, p, outward, limit) is { } gap)
                    {
                        near.Add(p - outward * OverlapM);
                        far.Add(p + outward * (gap + OverlapM));
                        continue;
                    }
                    if (near.Count > 1)
                    {
                        far.Reverse();
                        yield return [.. near, .. far, near[0]];
                    }
                    near = [];
                    far = [];
                }
            }
        }
    }

    /// <summary>The rings by cells of the plan, so a ray looks only at what is near it.</summary>
    private sealed class Grid
    {
        private readonly List<(List<SitePoint> Ring, bool Paved)> _rings = [];
        private readonly Dictionary<(int, int), List<int>> _ringsAt = [];
        private readonly Dictionary<(int, int), List<(int Ring, int Edge)>> _edgesAt = [];

        public Grid(IReadOnlyList<List<SitePoint>> paved, IReadOnlyList<List<SitePoint>> mapped)
        {
            _rings.AddRange(paved.Select(r => (r, true)));
            _rings.AddRange(mapped.Select(r => (r, false)));
            for (int r = 0; r < _rings.Count; r++)
            {
                var ring = _rings[r].Ring;
                foreach (var c in Cells(ring.Min(p => p.X), ring.Min(p => p.Y), ring.Max(p => p.X), ring.Max(p => p.Y))) Add(_ringsAt, c, r);
                for (int k = 0; k + 1 < ring.Count; k++)
                    foreach (var c in Around(ring[k], ring[k + 1])) Add(_edgesAt, c, (r, k));
            }
        }

        private static void Add<T>(Dictionary<(int, int), List<T>> at, (int, int) cell, T what)
        {
            if (!at.TryGetValue(cell, out var list)) at[cell] = list = [];
            list.Add(what);
        }

        private static IEnumerable<(int, int)> Around(SitePoint a, SitePoint b) =>
            Cells(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));

        private static IEnumerable<(int, int)> Cells(double x0, double y0, double x1, double y1)
        {
            for (int x = (int)Math.Floor(x0 / CellM); x <= (int)Math.Floor(x1 / CellM); x++)
                for (int y = (int)Math.Floor(y0 / CellM); y <= (int)Math.Floor(y1 / CellM); y++) yield return (x, y);
        }

        private bool Covered(SitePoint p, int own) =>
            _ringsAt.TryGetValue(((int)Math.Floor(p.X / CellM), (int)Math.Floor(p.Y / CellM)), out var at)
            && at.Any(r => r != own && SiteGeometry.InRing(_rings[r].Ring, p));

        /// <summary>The gap out of a point of a shape's edge to the next paved one; null when there is none, or something is mapped before it.</summary>
        public double? Gap(int own, SitePoint p, SitePoint outward, double limit)
        {
            if (Covered(p + outward * TouchM, own)) return null;
            var q = p + outward * limit;
            double best = double.MaxValue;
            bool paved = false;
            foreach (var c in Around(p, q))
            {
                if (!_edgesAt.TryGetValue(c, out var edges)) continue;
                foreach (var (r, k) in edges)
                {
                    if (r == own || SiteGeometry.Intersect(p, q, _rings[r].Ring[k], _rings[r].Ring[k + 1]) is not { } hit) continue;
                    double d = hit.T * limit;
                    if (d > TouchM && (d < best || (d == best && !_rings[r].Paved))) (best, paved) = (d, _rings[r].Paved);
                }
            }
            return paved ? best : null;
        }
    }
}
