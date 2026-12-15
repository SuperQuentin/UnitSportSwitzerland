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
