using System.Runtime.CompilerServices;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;

namespace UnitSport.Terrain;

/// <summary>
/// A leaf's town paving graded (#2673, <see cref="PavingGrade"/>), in its bare ground before anything is planned on it: the
/// collision, the stand-in's grid (doors, furniture, the village's dressing, the street's people) and the drawn ground all
/// start from the graded vertices. The leaf is graded with <see cref="PavingGrade.MarginM"/> of its neighbours' ground round it,
/// read from the same store the road bands read theirs from, so two leaves grade a shared edge alike; a neighbour the store
/// does not hold (past the region, or on another cube face) is missing ground, and the grade fades out toward it.
/// </summary>
public static class LeafPaving
{
    // a leaf's buildings as solids in plan, kept with the buildings (a neighbour's are read by every leaf round it)
    private static readonly ConditionalWeakTable<BuildingTile, FootprintGrid> Footprints = new();

    /// <summary>Stopwatch ticks spent, over every leaf graded: the footprints, the lattice, its road bands, the grade (the cost log).</summary>
    public static long FootprintTicks, LatticeTicks, BandTicks, GradeTicks;

    private static FootprintGrid? FootprintsOf(CubeLeafContent leaf)
    {
        if (leaf.Buildings is not { Buildings.Count: > 0 } b) return null;
        lock (Footprints)
            if (Footprints.TryGetValue(b, out var hit)) return hit;
        var grid = new FootprintGrid(LeafStandIn.Buildings(b, LeafStandIn.Id(leaf.Key)));
        lock (Footprints) Footprints.AddOrUpdate(b, grid);
        return grid;
    }

    /// <summary>
    /// <paramref name="bare"/> (the leaf's vertices, anchor frame) with its paving graded: a copy, or <paramref name="bare"/>
    /// itself where nothing moves. <paramref name="bands"/>: the leaf's road bands (null: no road reaches it).
    /// </summary>
    public static float[] Grade(CubeLeafContent leaf, float[] bare, int n, LeafRoadBlend.Bands? bands,
        Func<CubeKey, CubeLeafContent?>? neighbours, PavingGrade.Why[]? why = null)
    {
        if (leaf.Cover is not { } cover || cover.Length != n * n || Array.IndexOf(cover, (byte)CoverClass.TownPaving) < 0
            || leaf.Heights is not { } heights)
            return bare;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var key = leaf.Key;
        int bits = heights.Bits;
        float step = Step(key.Level, bits);
        // the margin, in lattice points
        int m = (int)MathF.Ceiling(PavingGrade.MarginM / step);
        int W = n + 2 * m;
        var xyz = new float[W * W * 3];
        var cov = new byte[W * W];
        var building = new bool[W * W];
        var own = FootprintsOf(leaf);
        var anchor = key.Anchor;
        const float shift = (float)LeafStandIn.Offset;
        // the neighbours round the leaf, by their offset (dx, dy) in the face's lattice: null where missing
        var near = new CubeLeafContent?[9];
        var nearPrints = new FootprintGrid?[9];
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0 || neighbours == null) continue;
                if (key.Neighbour(dx, dy) is not { } k || k.Face != key.Face) continue;
                if (neighbours(k) is { Heights: { } nh } c && nh.Bits == bits && c.Heights!.Heights.Length == n * n)
                {
                    near[(dy + 1) * 3 + dx + 1] = c;
                    nearPrints[(dy + 1) * 3 + dx + 1] = FootprintsOf(c);
                }
            }
        // this leaf's frame to each neighbour's, for its footprints: two anchors' frames differ by a turn and a shift alone, so one
        // map a neighbour (fitted on four points) stands in for a second exact point a margin point
        var toNear = new FrameMap[9];
        for (int s9 = 0; s9 < 9; s9++)
            if (nearPrints[s9] != null)
                toNear[s9] = FrameMap.Fit(key, near[s9]!.Key, bits, n, s9 % 3 - 1, s9 / 3 - 1);
        long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
        Interlocked.Add(ref FootprintTicks, t1 - t0);
        for (int gj = 0; gj < W; gj++)
            for (int gi = 0; gi < W; gi++)
            {
                int g = gj * W + gi, li = gi - m, lj = gj - m;
                int dx = li < 0 ? -1 : li > n - 1 ? 1 : 0, dy = lj < 0 ? -1 : lj > n - 1 ? 1 : 0;
                if (dx == 0 && dy == 0)
                {
                    int k = lj * n + li;
                    (xyz[g * 3], xyz[g * 3 + 1], xyz[g * 3 + 2]) = (bare[k * 3], bare[k * 3 + 1], bare[k * 3 + 2]);
                    cov[g] = cover[k];
                    // (a terminal's own solid is gone from the data; what lies under its floor is under a building all the same, #3365)
                    building[g] = leaf.Floored?[k] == true || own != null && !float.IsNaN(bare[k * 3 + 1]) && own.Inside(bare[k * 3] + shift, bare[k * 3 + 2] + shift);
                    continue;
                }
                var c = near[(dy + 1) * 3 + dx + 1];
                int ni = li - dx * (n - 1), nj = lj - dy * (n - 1), nk = nj * n + ni;
                float h = c?.Heights!.Heights[nk] ?? float.NaN;
                if (c == null || float.IsNaN(h))
                {
                    xyz[g * 3 + 1] = float.NaN;
                    continue;
                }
                // the neighbour's point in this leaf's frame: the same lattice point of the face, one leaf over
                var (x, y, z) = CubeGeometry.Exact(key, bits, li, lj, h);
                (xyz[g * 3], xyz[g * 3 + 1], xyz[g * 3 + 2]) = ((float)x, (float)y, (float)z);
                cov[g] = c.Cover is { } nc && nc.Length == n * n ? nc[nk] : (byte)CoverClass.Open;
                building[g] = c.Floored?[nk] == true;
                if (!building[g] && nearPrints[(dy + 1) * 3 + dx + 1] is { } prints)
                {
                    var (nx, nz) = toNear[(dy + 1) * 3 + dx + 1].Apply(x, y, z);
                    building[g] = prints.Inside((float)nx + shift, (float)nz + shift);
                }
            }
        long tb = System.Diagnostics.Stopwatch.GetTimestamp();
        Interlocked.Add(ref LatticeTicks, tb - t1);
        // the walked ground: the roads' bands over it, and which points they hold level
        var road = new bool[W * W];
        if (bands != null)
        {
            LeafRoadBlend.Apply(xyz, bands, 0);
            for (int g = 0; g < W * W; g++)
                if (!float.IsNaN(xyz[g * 3 + 1])) road[g] = LeafRoadBlend.UnderRoad(bands, xyz[g * 3], xyz[g * 3 + 2]);
        }
        long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
        Interlocked.Add(ref BandTicks, t2 - tb);
        var all = why != null ? new PavingGrade.Why[W * W] : null;
        var graded = PavingGrade.Grade(new PavingGrade.Ground(W, W, step, xyz, cov, road, building), m, m, m + n - 1, m + n - 1, all);
        Interlocked.Add(ref GradeTicks, System.Diagnostics.Stopwatch.GetTimestamp() - t2);
        if (all != null)
            for (int lj = 0; lj < n; lj++)
                for (int li = 0; li < n; li++)
                    why![lj * n + li] = all[(lj + m) * W + li + m];
        if (graded == null) return bare;
        var result = (float[])bare.Clone();
        for (int lj = 0; lj < n; lj++)
            for (int li = 0; li < n; li++)
            {
                float y = graded[(lj + m) * W + li + m];
                if (!float.IsNaN(y)) result[(lj * n + li) * 3 + 1] = y;
            }
        return result;
    }

    /// <summary>A point of one leaf's frame in another's (x and z): the affine map through four of the face's points.</summary>
    private readonly struct FrameMap
    {
        private readonly double _px, _py, _pz, _qx, _qz, _xx, _xy, _xz, _zx, _zy, _zz;

        private FrameMap(double px, double py, double pz, double qx, double qz, double xx, double xy, double xz, double zx, double zy, double zz) =>
            (_px, _py, _pz, _qx, _qz, _xx, _xy, _xz, _zx, _zy, _zz) = (px, py, pz, qx, qz, xx, xy, xz, zx, zy, zz);

        public (double X, double Z) Apply(double x, double y, double z)
        {
            double a = x - _px, b = y - _py, c = z - _pz;
            return (_qx + _xx * a + _xy * b + _xz * c, _qz + _zx * a + _zy * b + _zz * c);
        }

        /// <summary>From <paramref name="from"/>'s frame to <paramref name="to"/>'s, <paramref name="to"/> lying (dx, dy) leaves over.</summary>
        public static FrameMap Fit(CubeKey from, CubeKey to, int bits, int n, int dx, int dy)
        {
            // the four points: a lattice corner of the neighbour, one along each of its axes, and the corner raised
            (int I, int J, double H)[] at = [(0, 0, 0), (n - 1, 0, 0), (0, n - 1, 0), (0, 0, 1000)];
            var p = new (double X, double Y, double Z)[4];
            var q = new (double X, double Y, double Z)[4];
            for (int k = 0; k < 4; k++)
            {
                var (i, j, h) = at[k];
                p[k] = CubeGeometry.Exact(from, bits, i + dx * (n - 1), j + dy * (n - 1), h);
                q[k] = CubeGeometry.Exact(to, bits, i, j, h);
            }
            // P's columns: the three edges from the corner in this frame; the map's rows are Q's over P's inverse
            double a = p[1].X - p[0].X, b = p[2].X - p[0].X, c = p[3].X - p[0].X;
            double d = p[1].Y - p[0].Y, e = p[2].Y - p[0].Y, f = p[3].Y - p[0].Y;
            double g = p[1].Z - p[0].Z, h2 = p[2].Z - p[0].Z, k2 = p[3].Z - p[0].Z;
            double det = a * (e * k2 - f * h2) - b * (d * k2 - f * g) + c * (d * h2 - e * g);
            // P's inverse, by rows
            double i00 = (e * k2 - f * h2) / det, i01 = (c * h2 - b * k2) / det, i02 = (b * f - c * e) / det;
            double i10 = (f * g - d * k2) / det, i11 = (a * k2 - c * g) / det, i12 = (c * d - a * f) / det;
            double i20 = (d * h2 - e * g) / det, i21 = (b * g - a * h2) / det, i22 = (a * e - b * d) / det;
            double qx1 = q[1].X - q[0].X, qx2 = q[2].X - q[0].X, qx3 = q[3].X - q[0].X;
            double qz1 = q[1].Z - q[0].Z, qz2 = q[2].Z - q[0].Z, qz3 = q[3].Z - q[0].Z;
            return new FrameMap(p[0].X, p[0].Y, p[0].Z, q[0].X, q[0].Z,
                qx1 * i00 + qx2 * i10 + qx3 * i20, qx1 * i01 + qx2 * i11 + qx3 * i21, qx1 * i02 + qx2 * i12 + qx3 * i22,
                qz1 * i00 + qz2 * i10 + qz3 * i20, qz1 * i01 + qz2 * i11 + qz3 * i21, qz1 * i02 + qz2 * i12 + qz3 * i22);
        }
    }

    /// <summary>
    /// The lattice's spacing (m) as the grade measures it: one figure for every leaf of a level, so that leaves sharing an edge
    /// measure their distances alike (the cube's cells differ in size by a few per cent across Switzerland).
    /// </summary>
    public static float Step(int level, int bits) => (float)(1.2207 * Math.Pow(2, 23 - level - bits));
}
