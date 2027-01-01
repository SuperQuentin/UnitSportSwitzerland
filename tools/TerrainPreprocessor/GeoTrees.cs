using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// Trees from a canopy model (#2218, Ontario P3; docs/notes/tools/geo-cover.md): where the surface model stands over the
/// ground model (DSM − DTM), one tree at every crown top, as tall as the canopy there. That puts London's street and yard
/// trees where they stand, which no land-cover class does (OLC calls them built-up; WorldCover calls 39 % of the box tree
/// cover), and sizes its woods from the survey instead of a class's draw.
///
/// <para>
/// A crown top is a leaf lattice vertex that is
/// <list type="bullet">
/// <item>at least <see cref="MinHeightM"/> over the ground and the highest within <see cref="CrownRadiusM"/>;</item>
/// <item>off every building of the leaf and its neighbours (<see cref="LeafNeighbourBuildings"/>, #2696; and
/// <see cref="BuildingMarginM"/> round it), off the water, off the roads' clearance;</item>
/// <item>a crown, not a structure: most of the disc round it is canopy (<see cref="FillShare"/> of the vertices within
/// <see cref="FillRadiusM"/> at half its height or more: a wire or a pole is a line or a point), and it peaks
/// (<see cref="PeakM"/> over the ring at <see cref="CrownRadiusM"/>: a bridge deck or a flat roof the footprints miss
/// does not).</item>
/// </list>
/// Conifer or broadleaf from the land-cover raster where it says (Ontario Land Cover's coniferous and mixed classes),
/// broadleaf elsewhere. No random draw: the same survey gives the same trees.
/// </para>
/// </summary>
public static class GeoTrees
{
    public const double MinHeightM = 4.0;
    public const double CrownRadiusM = 3.5;
    public const double FillRadiusM = 2.5;
    public const double FillShare = 0.6;
    public const double PeakM = 0.8;
    public const double BuildingMarginM = 1.5;

    /// <summary>The tallest a tree is drawn (the canopy over a gap in the ground model can read as anything).</summary>
    public const float MaxHeightM = 40f;

    public sealed class Stats
    {
        public long Trees, Conifers, Peaks, OnBuildings, NotCrowns, Flat, Smooth;

        public void Add(Stats o)
        {
            lock (this) { Trees += o.Trees; Conifers += o.Conifers; Peaks += o.Peaks; OnBuildings += o.OnBuildings; NotCrowns += o.NotCrowns; Flat += o.Flat; Smooth += o.Smooth; }
        }
    }

    /// <summary>What a canopy's trees are allowed to be; the defaults are London's.</summary>
    public sealed record Rules(double MinHeight = MinHeightM, float MaxHeight = MaxHeightM, double CrownRadius = CrownRadiusM);

    /// <param name="cover">The leaf's cover, <c>(n + 1)²</c> from the south-west.</param>
    /// <param name="blocked">Vertices in a road's clearance, the same layout.</param>
    public static List<TreeInstance> Grow(FramePlan plan, CubeKey key, CubeTile tile, byte[] cover, bool[] blocked,
        BuildingTile? buildings, GeoDem dsm, GeoDem dtm, GeoClassRaster? landCover, Stats stats)
    {
        var t = plan.Transform(key);
        int n = t.Cells;
        var cDsm = new GeoDem.Cursor();
        var cDtm = new GeoDem.Cursor();
        return Grow(plan, key, tile, cover, blocked, buildings, (i, j) =>
        {
            var (x, y) = t.LatticeToPlane(i, j);
            var (lat, lon) = plan.Frame.Plane.FromPlane(x, y);
            var (gx, gy) = dsm.Crs.FromLatLon(lat, lon);
            double s = dsm.Sample(gx, gy, ref cDsm), g = dtm.Sample(gx, gy, ref cDtm);
            return double.IsNaN(s) || double.IsNaN(g) ? 0f : (float)(s - g);
        }, (i, j, _) =>
        {
            byte kind = CoverExtractor.KindSolitaryTree;
            var (x, y) = t.LatticeToPlane(i, j);
            var (lat, lon) = plan.Frame.Plane.FromPlane(x, y);
            if (landCover?.At(lat, lon) is { } code)
            {
                bool conifer = code is 21 or 31 || (code is 22 or 32 && TreeSeed.Unit(TreeSeed.Of(key.Face, (long)key.X * n + i, (long)key.Y * n + j)) < 0.4);
                if (conifer) kind = CoverExtractor.KindConiferTree;
            }
            return kind;
        }, new Rules(), stats);
    }

    /// <summary>
    /// The crown tops of any canopy (#3565): <paramref name="canopy"/> gives the metres above ground at a lattice vertex of the leaf or up to a crown
    /// radius past its edge, <paramref name="kindOf"/> the kind of the tree at (i, j) with its height, or null for none there.
    /// </summary>
    public static List<TreeInstance> Grow(FramePlan plan, CubeKey key, CubeTile tile, byte[] cover, bool[] blocked,
        BuildingTile? buildings, Func<int, int, float> canopy, Func<int, int, float, byte?> kindOf, Rules rules, Stats stats)
    {
        var t = plan.Transform(key);
        int n = t.Cells, side = n + 1;
        var p00 = key.Vertex(t.Bits, 0, 0, 0);
        double cell = p00.DistanceTo(key.Vertex(t.Bits, n, 0, 0)) / n;
        int r = (int)Math.Ceiling(rules.CrownRadius / cell), rf = (int)Math.Ceiling(FillRadiusM / cell);

        // the canopy on the leaf's lattice and a margin of r vertices round it (the maxima at its edges see past it)
        int w = side + 2 * r;
        var chm = new float[w * w];
        for (int j = -r; j <= n + r; j++)
            for (int i = -r; i <= n + r; i++)
                chm[(j + r) * w + i + r] = canopy(i, j);
        float At(int i, int j) => chm[(j + r) * w + i + r];

        var onBuilding = Footprints(t, tile, buildings, BuildingMarginM);

        var trees = new List<TreeInstance>();
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                float h = At(i, j);
                if (h < rules.MinHeight) continue;
                // the highest within the crown radius (ties to the first in row order)
                bool top = true;
                for (int dj = -r; dj <= r && top; dj++)
                    for (int di = -r; di <= r; di++)
                    {
                        if (di == 0 && dj == 0 || di * di + dj * dj > r * r) continue;
                        float o = At(i + di, j + dj);
                        if (o > h || (o == h && (dj < 0 || (dj == 0 && di < 0)))) { top = false; break; }
                    }
                if (!top) continue;
                stats.Peaks++;
                int k = j * side + i;
                if (onBuilding[k]) { stats.OnBuildings++; continue; }
                if ((CoverClass)cover[k] == CoverClass.Water || blocked[k] || float.IsNaN(tile.Heights[k])) continue;
                // a crown: the disc mostly canopy
                int inDisc = 0, full = 0;
                for (int dj = -rf; dj <= rf; dj++)
                    for (int di = -rf; di <= rf; di++)
                    {
                        if (di * di + dj * dj > rf * rf) continue;
                        inDisc++;
                        if (At(i + di, j + dj) >= h * 0.5f) full++;
                    }
                if (full < FillShare * inDisc) { stats.NotCrowns++; continue; }
                // and a peak, not a deck
                double ring = 0;
                int rn = 0;
                for (int a = 0; a < 16; a++)
                {
                    int di = (int)Math.Round(r * Math.Cos(a * Math.PI / 8)), dj = (int)Math.Round(r * Math.Sin(a * Math.PI / 8));
                    ring += At(i + di, j + dj);
                    rn++;
                }
                if (h - ring / rn < PeakM) { stats.Flat++; continue; }

                if (kindOf(i, j, h) is not { } kind) { stats.Smooth++; continue; }
                if (kind == CoverExtractor.KindConiferTree) stats.Conifers++;
                var (lx, ly, lz) = t.LatticeToLocal(i, j, tile.Heights[k]);
                trees.Add(new TreeInstance((float)lx, (float)ly, (float)lz, Math.Min(h, rules.MaxHeight), kind));
                stats.Trees++;
            }
        return trees;
    }

    /// <summary>The leaf's vertices on a building or within <paramref name="marginM"/> of one.</summary>
    public static bool[] Footprints(LeafTransform t, CubeTile tile, BuildingTile? buildings, double marginM)
    {
        int n = t.Cells, side = n + 1;
        var onBuilding = new bool[side * side];
        if (buildings != null)
            foreach (var b in buildings.Buildings)
            {
                float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
                var tr = b.Triangles;
                for (int k = 0; k + 2 < tr.Length; k += 3) { x0 = Math.Min(x0, tr[k]); x1 = Math.Max(x1, tr[k]); z0 = Math.Min(z0, tr[k + 2]); z1 = Math.Max(z1, tr[k + 2]); }
                var m = (float)marginM;
                // the lattice box of the footprint's plan box (corners through the leaf's local frame)
                int i0 = side, j0 = side, i1 = -1, j1 = -1;
                foreach (var (cx, cz) in new[] { (x0 - m, z0 - m), (x1 + m, z0 - m), (x0 - m, z1 + m), (x1 + m, z1 + m) })
                {
                    var (fi, fj) = t.LocalToLatticeGuess(cx, cz);
                    i0 = Math.Min(i0, (int)Math.Floor(fi) - 1); i1 = Math.Max(i1, (int)Math.Ceiling(fi) + 1);
                    j0 = Math.Min(j0, (int)Math.Floor(fj) - 1); j1 = Math.Max(j1, (int)Math.Ceiling(fj) + 1);
                }
                for (int j = Math.Max(0, j0); j <= Math.Min(n, j1); j++)
                    for (int i = Math.Max(0, i0); i <= Math.Min(n, i1); i++)
                    {
                        int k = j * side + i;
                        if (onBuilding[k] || float.IsNaN(tile.Heights[k])) continue;
                        var (lx, _, lz) = t.LatticeToLocal(i, j, tile.Heights[k]);
                        float fx = (float)lx, fz = (float)lz;
                        if (b.Covers(fx, fz) || b.Covers(fx + m, fz) || b.Covers(fx - m, fz) || b.Covers(fx, fz + m) || b.Covers(fx, fz - m))
                            onBuilding[k] = true;
                    }
            }
        return onBuilding;
    }
}
