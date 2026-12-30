namespace UnitSport.Terrain.Format;

/// <summary>
/// A leaf's Water cover vertices that stand dry, above their own still water, given the class of the dry ground beside
/// them (#3551). The TLM water polygon's edge lies on the beach or the bank: the water stage keeps those vertices dry
/// (<c>WaterWindow.RefineWet</c>, and a bed of the ground's own height at depth 0 by the shore), but their cover stayed
/// Water, and the ground drew the lake bed's slate along every shore, 1-2 vertices wide (112,701 vertices over the
/// region). The game runs it once as a leaf is prepared (<c>LeafCollision.Prepare</c>: drawn, walked, swum and the
/// server's alike), the water stage as it writes the leaf, so a leaf built after it is already right.
/// <para>
/// The answer at a vertex two leaves share reads only what both hold the same: its own height, the water samples on
/// its edge, and the cover along that edge (a corner: gravel), so both leaves agree without seeing each other.
/// </para>
/// </summary>
public static class ShoreCover
{
    /// <summary>How far above its still water a Water vertex may stand and stay water, metres (a ripple's height).</summary>
    public const float Tolerance = 0.05f;

    /// <summary>How far the dry class is looked for, in vertices (the band is 1-2 wide, a few clusters wider).</summary>
    public const int Reach = 4;

    /// <summary>How far, in water samples, a vertex with none beside it looks for its still water.</summary>
    public const int LevelReach = 2;

    /// <summary>Steeper than this (rise over run) a bank with no dry class to take is rock, gentler a beach's gravel.</summary>
    public const float RockSlope = 0.7f;

    /// <summary>A leaf's lattice spacing, metres: its south edge over its cells.</summary>
    public static float CellM(CubeKey key, int bits) => (float)(key.Vertex(bits, 0, 0, 0).DistanceTo(key.Vertex(bits, 1 << bits, 0, 0)) / (1 << bits));

    /// <summary>The leaf's cover with its dry Water vertices turned (see <see cref="Dried(byte[], float[], CubeWater, int, float, ShoreCount)"/>); null where nothing changes.</summary>
    public static byte[]? Dried(CubeLeafContent leaf, ShoreCount? count = null) =>
        leaf.Heights is { } h ? Dried(leaf.Cover, h.Heights, leaf.Water, h.Bits, CellM(leaf.Key, h.Bits), count) : null;

    /// <summary>The cover with its dry Water vertices turned to their bank's class; null where nothing changes.</summary>
    /// <param name="cellM">The lattice's spacing, metres (for the slope).</param>
    public static byte[]? Dried(byte[]? cover, float[]? heights, CubeWater? water, int bits, float cellM, ShoreCount? count = null)
    {
        int n = (1 << bits) + 1;
        if (cover == null || heights == null || water == null || cover.Length != n * n || heights.Length != n * n
            || water.Side != CubeWater.SideFor(bits) || Array.IndexOf(cover, (byte)CoverClass.Water) < 0)
            return null;
        byte[]? dried = null;
        var levels = water.Level;
        int ws = water.Side;
        for (int j = 0; j < n; j++)
        {
            int row = (j >> 1) * ws;
            for (int i = 0; i < n; i++)
            {
                int k = j * n + i;
                if (cover[k] != (byte)CoverClass.Water) continue;
                float h = heights[k];
                if (float.IsNaN(h)) continue;
                if (count != null) count.Water++;
                // at or under the sample at (i/2, j/2), one of those beside it: under the highest of them too (the lake's bulk)
                if (h <= levels[row + (i >> 1)] + Tolerance) continue;
                float level = Level(water, n, i, j);
                if (float.IsNaN(level)) { if (count != null) count.NoLevel++; continue; }
                if (h <= level + Tolerance) continue;
                if (Near(cover, n, i, j, c => c == (byte)CoverClass.Pool) >= 0) { if (count != null) count.Pool++; continue; }
                dried ??= (byte[])cover.Clone();
                int at = Near(cover, n, i, j, Takes);
                CoverClass to = at >= 0 ? (CoverClass)cover[at] : Slope(heights, n, i, j, cellM) > RockSlope ? CoverClass.Rock : CoverClass.Gravel;
                dried[k] = (byte)to;
                if (count != null) { count.Dried++; if (at < 0) count.Bank++; }
            }
        }
        return dried;
    }

    /// <summary>The highest still level on the water samples within a vertex (the 1, 2 or 4 a vertex lies between), else the nearest within <see cref="LevelReach"/>; NaN with none.</summary>
    public static float Level(CubeWater water, int n, int i, int j)
    {
        int ws = water.Side;
        float best = float.NaN;
        for (int r = j / 2; r <= (j + 1) / 2; r++)
            for (int c = i / 2; c <= (i + 1) / 2; c++)
            {
                float l = water.Level[r * ws + c];
                if (!float.IsNaN(l) && !(l <= best)) best = l;
            }
        if (!float.IsNaN(best)) return best;
        // none beside it: the nearest sample, along the edge alone on an edge (a sample there is both leaves')
        bool iEdge = i == 0 || i == n - 1, jEdge = j == 0 || j == n - 1;
        if (iEdge && jEdge) return float.NaN;
        int ci = i / 2, cj = j / 2, bestD = int.MaxValue;
        for (int dr = -LevelReach; dr <= LevelReach; dr++)
            for (int dc = -LevelReach; dc <= LevelReach; dc++)
            {
                if (iEdge && dc != 0 || jEdge && dr != 0) continue;
                int c = ci + dc, r = cj + dr;
                if ((uint)c >= ws || (uint)r >= ws) continue;
                float l = water.Level[r * ws + c];
                // its distance from the vertex itself, in half samples (exact, and the same either way along an edge)
                int ex = 2 * c - i, ey = 2 * r - j, d = ex * ex + ey * ey;
                if (float.IsNaN(l) || d > bestD || d == bestD && !(l > best)) continue;
                (bestD, best) = (d, l);
            }
        return best;
    }

    /// <summary>The classes a dry Water vertex takes from beside it: the ground's own, not the water's, the paving's or a building's.</summary>
    public static bool Takes(byte c) => (CoverClass)c switch
    {
        CoverClass.Water or CoverClass.Pool or CoverClass.Glacier or CoverClass.Snowfield
            or CoverClass.ParkingPublic or CoverClass.ParkingPrivate or CoverClass.ParkingPaved or CoverClass.RestArea
            or CoverClass.PavedArea or CoverClass.TownPaving or CoverClass.TunnelRoof or CoverClass.Platform
            or CoverClass.Runway or CoverClass.Border => false,
        _ => true,
    };

    /// <summary>
    /// The nearest vertex within <see cref="Reach"/> whose class <paramref name="ok"/> takes (-1: none): inside the leaf any
    /// way, on an edge along it alone, at a corner none. Ties go to the first in a fixed order, the same in every leaf.
    /// </summary>
    private static int Near(byte[] cover, int n, int i, int j, Func<byte, bool> ok)
    {
        bool iEdge = i == 0 || i == n - 1, jEdge = j == 0 || j == n - 1;
        if (iEdge && jEdge) return -1;
        if (iEdge || jEdge)
        {
            for (int d = 1; d <= Reach; d++)
                for (int s = -1; s <= 1; s += 2)
                {
                    int x = iEdge ? i : i + s * d, y = iEdge ? j + s * d : j;
                    if ((uint)x >= n || (uint)y >= n) continue;
                    int k = y * n + x;
                    if (ok(cover[k])) return k;
                }
            return -1;
        }
        int best = -1, bestD = int.MaxValue;
        for (int dy = -Reach; dy <= Reach; dy++)
            for (int dx = -Reach; dx <= Reach; dx++)
            {
                int d = dx * dx + dy * dy;
                if (d == 0 || d >= bestD || d > Reach * Reach) continue;
                int x = i + dx, y = j + dy;
                if ((uint)x >= n || (uint)y >= n) continue;
                int k = y * n + x;
                if (!ok(cover[k])) continue;
                (best, bestD) = (k, d);
            }
        return best;
    }

    /// <summary>The ground's slope at a vertex, rise over run, over its neighbours (along the edge alone on an edge).</summary>
    private static float Slope(float[] heights, int n, int i, int j, float cellM)
    {
        bool iEdge = i == 0 || i == n - 1, jEdge = j == 0 || j == n - 1;
        float Along(int x0, int y0, int x1, int y1)
        {
            if ((uint)x0 >= n || (uint)y0 >= n || (uint)x1 >= n || (uint)y1 >= n) return 0f;
            float a = heights[y0 * n + x0], b = heights[y1 * n + x1];
            if (float.IsNaN(a) || float.IsNaN(b)) return 0f;
            int cells = Math.Abs(x1 - x0) + Math.Abs(y1 - y0);
            return (b - a) / (cells * cellM);
        }
        float gx = iEdge ? 0f : Along(i - 1, j, i + 1, j), gy = jEdge ? 0f : Along(i, j - 1, i, j + 1);
        return MathF.Sqrt(gx * gx + gy * gy);
    }
}

/// <summary>What <see cref="ShoreCover.Dried"/> found: for the counts and the check.</summary>
public sealed class ShoreCount
{
    public long Water, NoLevel, Pool, Dried, Bank;

    public void Add(ShoreCount o) { Water += o.Water; NoLevel += o.NoLevel; Pool += o.Pool; Dried += o.Dried; Bank += o.Bank; }
}
