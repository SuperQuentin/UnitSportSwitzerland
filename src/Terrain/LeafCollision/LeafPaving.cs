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
                    building[g] = own != null && !float.IsNaN(bare[k * 3 + 1]) && own.Inside(bare[k * 3] + shift, bare[k * 3 + 2] + shift);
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
                if (nearPrints[(dy + 1) * 3 + dx + 1] is { } prints)
                {
                    var (nx, _, nz) = CubeGeometry.Exact(c.Key, bits, ni, nj, h);
                    building[g] = prints.Inside((float)nx + shift, (float)nz + shift);
                }
            }
        // the walked ground: the roads' bands over it, and which points they hold level
        var road = new bool[W * W];
        if (bands != null)
        {
            LeafRoadBlend.Apply(xyz, bands, 0);
            for (int g = 0; g < W * W; g++)
                if (!float.IsNaN(xyz[g * 3 + 1])) road[g] = LeafRoadBlend.UnderRoad(bands, xyz[g * 3], xyz[g * 3 + 2]);
        }
        var all = why != null ? new PavingGrade.Why[W * W] : null;
        var graded = PavingGrade.Grade(new PavingGrade.Ground(W, W, step, xyz, cov, road, building), m, m, m + n - 1, m + n - 1, all);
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

    /// <summary>
    /// The lattice's spacing (m) as the grade measures it: one figure for every leaf of a level, so that leaves sharing an edge
    /// measure their distances alike (the cube's cells differ in size by a few per cent across Switzerland).
    /// </summary>
    public static float Step(int level, int bits) => (float)(1.2207 * Math.Pow(2, 23 - level - bits));
}
