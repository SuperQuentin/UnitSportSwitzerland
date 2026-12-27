using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// A work frame's cover space (#1507, G2 B3 PR 5a): every core leaf's lattice, a <see cref="CoverClass"/> byte a
/// vertex. No LV95 raster is resampled: each ring is taken onto the frame's plane (<see cref="WorkFrame.FromSource"/>,
/// at its own height; a ring with none at the ground), clipped to a box a little wider than each leaf it may cover,
/// taken into that leaf's lattice coordinates (<see cref="LeafTransform.PlaneToLattice"/>), and filled row by row as the
/// LV95 scanline fills its grid (half-open rows, vertices between crossing pairs), by
/// <see cref="CoverExtractor.Stamped"/>'s rule. Edges are cut every <see cref="EdgeStepM"/> before they are taken into
/// the lattice, so a straight edge stays straight there to well under a millimetre.
/// </summary>
public sealed class FrameCoverSpace : ICoverSpace
{
    /// <summary>Longest ring edge taken into a leaf's lattice in one piece.</summary>
    public const double EdgeStepM = 10;

    /// <summary>How much wider than a leaf its clip box is: its vertices all inside, the inverse valid on the clipped ring.</summary>
    private const double PadM = 2;

    private const double BucketM = 500;

    private readonly FramePlan _plan;
    private readonly IGround? _ground;
    private readonly Dictionary<CubeKey, (double X0, double Y0, double X1, double Y1)> _boxes = new();
    private readonly Dictionary<(long, long), List<CubeKey>> _buckets = new();

    /// <summary>The core leaves' cover, row-major from the south-west (j·side + i), as <see cref="LeafCover"/> takes it.</summary>
    public Dictionary<CubeKey, byte[]> Cover { get; } = new();

    public FrameCoverSpace(FramePlan plan, IGround? ground = null)
    {
        _plan = plan;
        _ground = ground;
        foreach (var leaf in plan.Core)
        {
            var t = plan.Transform(leaf);
            int side = t.Cells + 1;
            Cover[leaf] = new byte[side * side];
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            for (int k = 0; k <= 8; k++)
                foreach (var (fi, fj) in new[] { (k / 8.0, 0.0), (k / 8.0, 1.0), (0.0, k / 8.0), (1.0, k / 8.0) })
                {
                    var (x, y) = t.LatticeToPlane(fi * t.Cells, fj * t.Cells);
                    (x0, y0, x1, y1) = (Math.Min(x0, x), Math.Min(y0, y), Math.Max(x1, x), Math.Max(y1, y));
                }
            var box = (x0 - PadM, y0 - PadM, x1 + PadM, y1 + PadM);
            _boxes[leaf] = box;
            for (long bx = Bucket(box.Item1); bx <= Bucket(box.Item3); bx++)
                for (long by = Bucket(box.Item2); by <= Bucket(box.Item4); by++)
                {
                    if (!_buckets.TryGetValue((bx, by), out var list)) _buckets[(bx, by)] = list = new List<CubeKey>();
                    list.Add(leaf);
                }
        }
    }

    private static long Bucket(double m) => (long)Math.Floor(m / BucketM);

    public void Stamp(GeoPackageReader.Ring ring, CoverClass cls)
    {
        int n = ring.Count;
        if (n < 4) return;
        var plane = new List<(double X, double Y)>(n);
        for (int k = 0; k < n; k++) plane.Add(OnPlane(ring.Xyz[k * 3], ring.Xyz[k * 3 + 1], ring.Xyz[k * 3 + 2]));
        StampPlane([plane], cls);
    }

    /// <summary>
    /// Stamps an area given on the frame's plane (#2218: OSM and OHN rings from their latitudes and longitudes): the first
    /// ring outer, the rest its holes (even-odd), each ring closed (first point last). <paramref name="overWater"/>: water in it
    /// is covered too (what is built above it), against <see cref="CoverExtractor.Stamped"/>'s rule.
    /// </summary>
    public void StampPlane(IReadOnlyList<IReadOnlyList<(double X, double Y)>> rings, CoverClass cls, bool overWater = false)
    {
        if (rings.Count == 0 || rings[0].Count < 4) return;
        // on the plane, every edge cut to EdgeStepM
        var all = new List<List<(double X, double Y)>>(rings.Count);
        foreach (var ring in rings)
        {
            if (ring.Count < 4) continue;
            var pts = new List<(double X, double Y)>(ring.Count * 2);
            (double X, double Y) prev = default;
            for (int k = 0; k < ring.Count; k++)
            {
                var p = ring[k];
                if (k > 0)
                {
                    double len = Math.Sqrt((p.X - prev.X) * (p.X - prev.X) + (p.Y - prev.Y) * (p.Y - prev.Y));
                    int steps = Math.Min(4096, (int)Math.Ceiling(len / EdgeStepM));
                    for (int s = 1; s < steps; s++)
                    {
                        double f = (double)s / steps;
                        pts.Add((prev.X + (p.X - prev.X) * f, prev.Y + (p.Y - prev.Y) * f));
                    }
                }
                pts.Add(p);
                prev = p;
            }
            all.Add(pts);
        }
        var pts0 = all[0];
        double minX = pts0.Min(p => p.X), maxX = pts0.Max(p => p.X), minY = pts0.Min(p => p.Y), maxY = pts0.Max(p => p.Y);
        var seen = new HashSet<CubeKey>();
        for (long bx = Bucket(minX); bx <= Bucket(maxX); bx++)
            for (long by = Bucket(minY); by <= Bucket(maxY); by++)
            {
                if (!_buckets.TryGetValue((bx, by), out var leaves)) continue;
                foreach (var leaf in leaves)
                {
                    if (!seen.Add(leaf)) continue;
                    var b = _boxes[leaf];
                    if (maxX < b.X0 || minX > b.X1 || maxY < b.Y0 || minY > b.Y1) continue;
                    Fill(leaf, all.Select(r => Clip(r, b)).ToList(), cls, overWater);
                }
            }
    }

    /// <summary>A ring point on the plane: at its own height, or (a hand-traced ring, height 0) at the ground under it.</summary>
    private (double X, double Y) OnPlane(double e, double n, double h)
    {
        var (x, y, _) = _plan.Frame.FromSource(Lv95Source.Instance, e, n, h);
        if (h == 0 && _ground?.Sample(x, y) is { } g) (x, y, _) = _plan.Frame.FromSource(Lv95Source.Instance, e, n, g);
        return (x, y);
    }

    /// <summary>Sutherland-Hodgman against an axis-aligned box: the ring inside it, closed (first point last).</summary>
    public static List<(double X, double Y)> Clip(List<(double X, double Y)> ring, (double X0, double Y0, double X1, double Y1) box)
    {
        var cur = ring;
        for (int edge = 0; edge < 4 && cur.Count > 0; edge++)
        {
            bool In((double X, double Y) p) => edge switch { 0 => p.X >= box.X0, 1 => p.X <= box.X1, 2 => p.Y >= box.Y0, _ => p.Y <= box.Y1 };
            (double X, double Y) Cut((double X, double Y) a, (double X, double Y) b)
            {
                double t = edge switch
                {
                    0 => (box.X0 - a.X) / (b.X - a.X),
                    1 => (box.X1 - a.X) / (b.X - a.X),
                    2 => (box.Y0 - a.Y) / (b.Y - a.Y),
                    _ => (box.Y1 - a.Y) / (b.Y - a.Y),
                };
                return (a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
            }
            var next = new List<(double X, double Y)>(cur.Count + 4);
            for (int k = 0; k < cur.Count; k++)
            {
                var a = cur[k];
                var b = cur[(k + 1) % cur.Count];
                bool ia = In(a), ib = In(b);
                if (ia) next.Add(a);
                if (ia != ib) next.Add(Cut(a, b));
            }
            cur = next;
        }
        if (cur.Count > 0) cur.Add(cur[0]);
        return cur;
    }

    /// <summary>The scanline in a leaf's lattice coordinates: rows j, crossings along i, the vertices between each pair.</summary>
    private void Fill(CubeKey leaf, List<List<(double X, double Y)>> rings, CoverClass cls, bool overWater = false)
    {
        if (rings[0].Count < 4) return;
        var t = _plan.Transform(leaf);
        var cells = Cover[leaf];
        int side = t.Cells + 1;
        var lats = new List<(double I, double J)[]>(rings.Count);
        double minJ = double.MaxValue, maxJ = double.MinValue;
        foreach (var clipped in rings)
        {
            if (clipped.Count < 4) continue;
            var lat = new (double I, double J)[clipped.Count];
            for (int k = 0; k < clipped.Count; k++)
            {
                lat[k] = t.PlaneToLattice(clipped[k].X, clipped[k].Y);
                minJ = Math.Min(minJ, lat[k].J);
                maxJ = Math.Max(maxJ, lat[k].J);
            }
            lats.Add(lat);
        }
        var xs = new List<double>(16);
        for (int j = Math.Max(0, (int)Math.Ceiling(minJ)); j <= Math.Min(t.Cells, (int)Math.Floor(maxJ)); j++)
        {
            xs.Clear();
            foreach (var lat in lats)
                for (int k = 0; k + 1 < lat.Length; k++)
                {
                    double j0 = lat[k].J, j1 = lat[k + 1].J;
                    if (j0 == j1) continue;
                    // half-open, as the LV95 scanline: a shared vertex is counted once
                    if (j < Math.Min(j0, j1) || j >= Math.Max(j0, j1)) continue;
                    xs.Add(lat[k].I + (j - j0) / (j1 - j0) * (lat[k + 1].I - lat[k].I));
                }
            if (xs.Count < 2) continue;
            xs.Sort();
            for (int k = 0; k + 1 < xs.Count; k += 2)
                for (int i = Math.Max(0, (int)Math.Ceiling(xs[k])); i <= Math.Min(t.Cells, (int)Math.Floor(xs[k + 1])); i++)
                {
                    int index = j * side + i;
                    cells[index] = overWater ? (byte)cls : CoverExtractor.Stamped(cells[index], cls);
                }
        }
    }
}
