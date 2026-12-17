using UnitSport.Terrain.Format;

namespace UnitSport.Tools.RoadGen.Design;

/// <summary>
/// A design's ground where it is not flat (#2324): the embankments under raised at-grade roads, and any heights a caller lays in
/// (an imported place's terrain). Full-resolution grids (1 m, <see cref="ChunkFormat.GridSize"/> a side, row 0 north) per km tile,
/// metres above sea level; a tile without one is the area's flat ground.
/// </summary>
public sealed class DesignTerrain
{
    /// <summary>The embankment's top runs level this far past the road's paved edge (m) before its slope.</summary>
    public const double Berm = 2.0;
    /// <summary>Metres out per metre down: a 2:3 fill slope, as <c>RoadEmbankment</c>'s.</summary>
    public const double Slope = 1.5;

    private readonly double ground;
    private readonly Dictionary<TileId, float[]> grids = new();

    public DesignTerrain(double ground) => this.ground = ground;

    /// <summary>The tiles with a grid of their own.</summary>
    public IReadOnlyDictionary<TileId, float[]> Grids => grids;

    /// <summary>The grid of a tile, made flat at the ground the first time.</summary>
    public float[] Grid(TileId id)
    {
        if (!grids.TryGetValue(id, out var g))
        {
            int n = ChunkFormat.GridSize;
            g = new float[n * n];
            Array.Fill(g, (float)ground);
            grids[id] = g;
        }
        return g;
    }

    /// <summary>The ground at an LV95 point: bilinear on a tile's grid, the flat ground elsewhere.</summary>
    public double At(double e, double n)
    {
        var id = TileId.FromLv95(e, n);
        if (!grids.TryGetValue(id, out var g)) return ground;
        int size = ChunkFormat.GridSize;
        double x = (e - id.E * 1000.0) / ChunkFormat.SpacingM, y = ((id.N + 1) * 1000.0 - n) / ChunkFormat.SpacingM;
        int c = Math.Clamp((int)Math.Floor(x), 0, size - 2), r = Math.Clamp((int)Math.Floor(y), 0, size - 2);
        double fx = Math.Clamp(x - c, 0, 1), fy = Math.Clamp(y - r, 0, 1);
        double h00 = g[r * size + c], h10 = g[r * size + c + 1], h01 = g[(r + 1) * size + c], h11 = g[(r + 1) * size + c + 1];
        return (h00 * (1 - fx) + h10 * fx) * (1 - fy) + (h01 * (1 - fx) + h11 * fx) * fy;
    }

    /// <summary>
    /// An embankment under a raised line (LV95 points, metres above <see cref="ground"/> at each): its top level at the line's height
    /// out to <paramref name="halfWidth"/> + <see cref="Berm"/>, a <see cref="Slope"/> fill slope beyond; the ground keeps the higher
    /// of what it had and the embankment (several roads' embankments join as one).
    /// </summary>
    public void Embankment(IReadOnlyList<(double E, double N)> points, IReadOnlyList<double> rise, double halfWidth)
    {
        double top = halfWidth + Berm;
        for (int i = 1; i < points.Count; i++)
        {
            var (a, b) = (points[i - 1], points[i]);
            double ha = rise[i - 1], hb = rise[i];
            if (ha <= 0.01 && hb <= 0.01) continue;
            double reach = top + Math.Max(ha, hb) * Slope;
            double minE = Math.Min(a.E, b.E) - reach, maxE = Math.Max(a.E, b.E) + reach;
            double minN = Math.Min(a.N, b.N) - reach, maxN = Math.Max(a.N, b.N) + reach;
            double dx = b.E - a.E, dz = b.N - a.N, len2 = dx * dx + dz * dz;
            for (int te = (int)Math.Floor(minE / 1000); te <= (int)Math.Floor(maxE / 1000); te++)
                for (int tn = (int)Math.Floor(minN / 1000); tn <= (int)Math.Floor(maxN / 1000); tn++)
                {
                    var id = new TileId(te, tn);
                    int size = ChunkFormat.GridSize;
                    int c0 = Math.Max(0, (int)Math.Floor((minE - te * 1000.0) / ChunkFormat.SpacingM));
                    int c1 = Math.Min(size - 1, (int)Math.Ceiling((maxE - te * 1000.0) / ChunkFormat.SpacingM));
                    int r0 = Math.Max(0, (int)Math.Floor(((tn + 1) * 1000.0 - maxN) / ChunkFormat.SpacingM));
                    int r1 = Math.Min(size - 1, (int)Math.Ceiling(((tn + 1) * 1000.0 - minN) / ChunkFormat.SpacingM));
                    if (c0 > c1 || r0 > r1) continue;
                    float[]? g = null;
                    for (int r = r0; r <= r1; r++)
                        for (int c = c0; c <= c1; c++)
                        {
                            double pe = te * 1000.0 + c * ChunkFormat.SpacingM, pn = (tn + 1) * 1000.0 - r * ChunkFormat.SpacingM;
                            double t = len2 < 1e-9 ? 0 : Math.Clamp(((pe - a.E) * dx + (pn - a.N) * dz) / len2, 0, 1);
                            double qe = a.E + dx * t, qn = a.N + dz * t;
                            double d = Math.Sqrt((pe - qe) * (pe - qe) + (pn - qn) * (pn - qn));
                            double h = ha + (hb - ha) * t - Math.Max(0, d - top) / Slope;
                            if (h <= 0.01) continue;
                            g ??= Grid(id);
                            float v = (float)(ground + h);
                            if (v > g[r * size + c]) g[r * size + c] = v;
                        }
                }
        }
    }

    /// <summary>Metres up per metre out of a cutting's side above its berm: 1:1, as <c>RoadEmbankment</c>'s cut slope.</summary>
    public const double CutSlope = 1.0;

    /// <summary>The hills (#2515) per km tile, metres over the area's ground, before <see cref="LayHills"/> lays them into the grids.</summary>
    private readonly Dictionary<TileId, float[]> hills = new();
    private double? highest;

    /// <summary>
    /// A hill (#2515) on the tiles <paramref name="built"/> takes: <see cref="DesignHill.HeightAt"/> its distance from the ridge
    /// (LV95 points), the higher of two hills.
    /// </summary>
    public void Hill(DesignHill hill, IReadOnlyList<(double E, double N)> ridge, Func<TileId, bool> built)
    {
        double reach = hill.Reach;
        double minE = ridge.Min(p => p.E) - reach, maxE = ridge.Max(p => p.E) + reach;
        double minN = ridge.Min(p => p.N) - reach, maxN = ridge.Max(p => p.N) + reach;
        foreach (var (id, c0, c1, r0, r1) in Cells(minE, maxE, minN, maxN))
        {
            if (!built(id)) continue;
            int size = ChunkFormat.GridSize;
            float[]? layer = null;
            for (int r = r0; r <= r1; r++)
                for (int c = c0; c <= c1; c++)
                {
                    var (pe, pn) = CellAt(id, c, r);
                    double d = double.MaxValue;
                    if (ridge.Count == 1) d = Math.Sqrt((pe - ridge[0].E) * (pe - ridge[0].E) + (pn - ridge[0].N) * (pn - ridge[0].N));
                    for (int i = 1; i < ridge.Count; i++) d = Math.Min(d, SegmentDistance(ridge[i - 1], ridge[i], pe, pn, clampStart: true, clampEnd: true));
                    double h = hill.HeightAt(d);
                    if (h <= 0) continue;
                    if (layer is null && !hills.TryGetValue(id, out layer)) hills[id] = layer = new float[size * size];
                    if (h > layer[r * size + c]) layer[r * size + c] = (float)h;
                }
        }
    }

    /// <summary>
    /// The cutting of an at-grade line (#2515) through the hills: the ground level with the line (its <paramref name="rise"/>, null on
    /// the ground) out to <paramref name="halfWidth"/> + <see cref="Berm"/>, rising <see cref="CutSlope"/> beyond. An end at a
    /// tunnel's mouth (<paramref name="squareStart"/>, <paramref name="squareEnd"/>) stops square, so the hill stands over the bore
    /// from its mouth on: nothing past the plane square to the line there is cut, by any of its pieces (a short last piece left the
    /// one before it to round its own end through the mouth, a cone into the hill over the bore). Any other end is rounded.
    /// </summary>
    public void Cutting(IReadOnlyList<(double E, double N)> points, IReadOnlyList<double>? rise, double halfWidth, bool squareStart, bool squareEnd)
    {
        if (hills.Count == 0 || points.Count < 2) return;
        highest ??= hills.Values.Max(l => l.Max());   // cuttings only lower the hills: their highest stays a bound
        double top = halfWidth + Berm, reach = top + highest.Value / CutSlope;
        int size = ChunkFormat.GridSize;
        // a square end's plane: its point and the line's direction out of it there
        (double E, double N, double Ue, double Un)? Plane((double E, double N) end, (double E, double N) inner)
        {
            double ue = end.E - inner.E, un = end.N - inner.N, l = Math.Sqrt(ue * ue + un * un);
            return l < 1e-9 ? null : (end.E, end.N, ue / l, un / l);
        }
        var startPlane = squareStart ? Plane(points[0], points[1]) : null;
        var endPlane = squareEnd ? Plane(points[^1], points[^2]) : null;
        static bool Past((double E, double N, double Ue, double Un)? plane, double pe, double pn) =>
            plane is { } q && (pe - q.E) * q.Ue + (pn - q.N) * q.Un > 0;
        for (int i = 1; i < points.Count; i++)
        {
            var (a, b) = (points[i - 1], points[i]);
            double ha = rise?[i - 1] ?? 0, hb = rise?[i] ?? 0;
            foreach (var (id, c0, c1, r0, r1) in Cells(Math.Min(a.E, b.E) - reach, Math.Max(a.E, b.E) + reach, Math.Min(a.N, b.N) - reach, Math.Max(a.N, b.N) + reach))
            {
                if (!hills.TryGetValue(id, out var layer)) continue;
                double dx = b.E - a.E, dz = b.N - a.N, len2 = dx * dx + dz * dz;
                for (int r = r0; r <= r1; r++)
                    for (int c = c0; c <= c1; c++)
                    {
                        int k = r * size + c;
                        if (layer[k] <= 0) continue;
                        var (pe, pn) = CellAt(id, c, r);
                        double t = len2 < 1e-9 ? 0 : ((pe - a.E) * dx + (pn - a.N) * dz) / len2;
                        if (Past(startPlane, pe, pn) || Past(endPlane, pe, pn)) continue;
                        double d = SegmentDistance(a, b, pe, pn, true, true);
                        double allowed = ha + (hb - ha) * Math.Clamp(t, 0, 1) + Math.Max(0, d - top) * CutSlope;
                        if (layer[k] > allowed) layer[k] = (float)Math.Max(0, allowed);
                    }
            }
        }
    }

    /// <summary>The hills, cut by their lines (<see cref="Cutting"/>), laid into the grids: the higher of the ground there and the hill.</summary>
    public void LayHills()
    {
        foreach (var (id, layer) in hills.OrderBy(kv => kv.Key.E).ThenBy(kv => kv.Key.N))
        {
            var g = Grid(id);
            for (int k = 0; k < layer.Length; k++)
                if (layer[k] > 0 && ground + layer[k] > g[k]) g[k] = (float)(ground + layer[k]);
        }
        hills.Clear();
        highest = null;
    }

    /// <summary>The km tiles a box touches, with the grid's columns and rows inside it on each.</summary>
    private static IEnumerable<(TileId Id, int C0, int C1, int R0, int R1)> Cells(double minE, double maxE, double minN, double maxN)
    {
        int size = ChunkFormat.GridSize;
        for (int te = (int)Math.Floor(minE / 1000); te <= (int)Math.Floor(maxE / 1000); te++)
            for (int tn = (int)Math.Floor(minN / 1000); tn <= (int)Math.Floor(maxN / 1000); tn++)
            {
                int c0 = Math.Max(0, (int)Math.Floor((minE - te * 1000.0) / ChunkFormat.SpacingM));
                int c1 = Math.Min(size - 1, (int)Math.Ceiling((maxE - te * 1000.0) / ChunkFormat.SpacingM));
                int r0 = Math.Max(0, (int)Math.Floor(((tn + 1) * 1000.0 - maxN) / ChunkFormat.SpacingM));
                int r1 = Math.Min(size - 1, (int)Math.Ceiling(((tn + 1) * 1000.0 - minN) / ChunkFormat.SpacingM));
                if (c0 <= c1 && r0 <= r1) yield return (new TileId(te, tn), c0, c1, r0, r1);
            }
    }

    private static (double E, double N) CellAt(TileId id, int c, int r) => (id.E * 1000.0 + c * ChunkFormat.SpacingM, (id.N + 1) * 1000.0 - r * ChunkFormat.SpacingM);

    /// <summary>A point's distance from a segment, its foot clamped onto the segment's ends as asked.</summary>
    private static double SegmentDistance((double E, double N) a, (double E, double N) b, double pe, double pn, bool clampStart, bool clampEnd)
    {
        double dx = b.E - a.E, dz = b.N - a.N, len2 = dx * dx + dz * dz;
        double t = len2 < 1e-9 ? 0 : ((pe - a.E) * dx + (pn - a.N) * dz) / len2;
        if (clampStart) t = Math.Max(t, 0);
        if (clampEnd) t = Math.Min(t, 1);
        double qe = a.E + dx * t, qn = a.N + dz * t;
        return Math.Sqrt((pe - qe) * (pe - qe) + (pn - qn) * (pn - qn));
    }

    /// <summary>A tile's grid quantized, with its lowest and highest height (dequantized); null where the tile is flat.</summary>
    public (ushort[] Heights, float Min, float Max)? Quantized(TileId id)
    {
        if (!grids.TryGetValue(id, out var g)) return null;
        var q = new ushort[g.Length];
        ushort lo = ushort.MaxValue, hi = 0;
        for (int i = 0; i < g.Length; i++)
        {
            q[i] = ChunkFormat.Quantize(g[i]);
            if (q[i] < lo) lo = q[i];
            if (q[i] > hi) hi = q[i];
        }
        return (q, (float)ChunkFormat.Dequantize(lo), (float)ChunkFormat.Dequantize(hi));
    }
}
