using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// The natural ground cover corrected by what stands there (#3565, docs/notes/tools/surface-cover.md), pure: a map's wood ends at a generalised
/// line, the canopy model knows where the last crown is. Only a band along that line is looked at, and only natural classes change: water,
/// crops, vineyards, paving and everything built stay.
/// </summary>
public static class SurfaceCover
{
    /// <summary>Cover the window has no data for.</summary>
    public const byte Unknown = 255;

    /// <param name="EdgeM">How far from a wood's mapped edge a vertex may change.</param>
    /// <param name="RockSlopeDeg">Open ground next to rock, steeper than this and bare, is rock.</param>
    public sealed record Options(double EdgeM = 15, double RockSlopeDeg = 50);

    public const float TreeM = 3, ScrubM = 1;
    private const double ShareRadiusM = 5, RockReachM = 10;
    private const int Vote = 2;

    public sealed class Stats
    {
        public long ToWood, ToOpen, ToShrub, ToRock, Vertices;
        public void Add(Stats o) { lock (this) { ToWood += o.ToWood; ToOpen += o.ToOpen; ToShrub += o.ToShrub; ToRock += o.ToRock; Vertices += o.Vertices; } }
    }

    /// <summary>Vertices a window needs round its leaf.</summary>
    public static int Margin(double cell, Options o) => (int)Math.Ceiling(Math.Max(o.EdgeM, RockReachM) / cell) + Vote + 1;

    /// <param name="n">The leaf's cells a side.</param>
    /// <param name="m">The window's margin (<see cref="Margin"/>): <paramref name="cover"/> and <paramref name="canopy"/> are (n + 1 + 2m) a side.</param>
    /// <param name="built">The leaf's own vertices on or at a building, (n + 1) a side: a roof is no tree.</param>
    /// <param name="slope">Degrees at a leaf vertex.</param>
    public static byte[] Refine(int n, int m, double cell, byte[] cover, float[] canopy, bool[] built, Func<int, int, double> slope, Options o, Stats stats)
    {
        int side = n + 1, w = side + 2 * m;
        int edge = (int)Math.Ceiling(o.EdgeM / cell), share = Math.Max(1, (int)Math.Round(ShareRadiusM / cell)), rock = (int)Math.Ceiling(RockReachM / cell);
        var wooded = Sums(w, k => CoverFormat.IsWooded((CoverClass)cover[k]));
        var open = Sums(w, k => cover[k] == (byte)CoverClass.Open);
        var rocky = Sums(w, k => (CoverClass)cover[k] is CoverClass.Rock);
        var known = Sums(w, k => !float.IsNaN(canopy[k]));
        var trees = Sums(w, k => canopy[k] >= TreeM);
        var scrub = Sums(w, k => canopy[k] >= ScrubM && canopy[k] < TreeM);

        byte Decide(int i, int j)
        {
            int wi = i + m, wj = j + m;
            byte was = cover[wj * w + wi];
            var cls = (CoverClass)was;
            bool isWood = CoverFormat.IsWooded(cls);
            if (!isWood && cls != CoverClass.Open) return was;
            bool inside = i >= 0 && j >= 0 && i <= n && j <= n;
            if (inside && built[j * side + i]) return was;
            int seen = Count(known, w, wi, wj, share);
            if (seen < (2 * share + 1) * (2 * share + 1) / 2) return was;
            double t = Count(trees, w, wi, wj, share) / (double)seen, s = Count(scrub, w, wi, wj, share) / (double)seen;
            if (isWood)
            {
                if (t >= 0.2 || Count(open, w, wi, wj, edge) == 0) return was;
                return s >= 0.4 ? (byte)CoverClass.Shrub : t + s < 0.2 ? (byte)CoverClass.Open : was;
            }
            if (t >= 0.5 && Count(wooded, w, wi, wj, edge) > 0) return Nearest(wi, wj);
            if (inside && canopy[wj * w + wi] < ScrubM && Count(rocky, w, wi, wj, rock) > 0 && slope(i, j) >= o.RockSlopeDeg) return (byte)CoverClass.Rock;
            return was;
        }

        // the wood the edge belongs to; trees past a shrubbery are a wood of their own
        byte Nearest(int wi, int wj)
        {
            for (int r = 1; r <= edge; r++)
                for (int a = -r; a <= r; a++)
                    foreach (var (x, y) in new[] { (wi + a, wj - r), (wi + a, wj + r), (wi - r, wj + a), (wi + r, wj + a) })
                        if (x >= 0 && y >= 0 && x < w && y < w && CoverFormat.IsWooded((CoverClass)cover[y * w + x]))
                            return cover[y * w + x] == (byte)CoverClass.Shrub ? (byte)CoverClass.Woodland : cover[y * w + x];
            return (byte)CoverClass.Woodland;
        }

        // decided a little past the leaf, so that the vote at its edge sees what its neighbour decides
        int dw = side + 2 * Vote;
        var next = new byte[dw * dw];
        for (int j = -Vote; j <= n + Vote; j++)
            for (int i = -Vote; i <= n + Vote; i++)
                next[(j + Vote) * dw + i + Vote] = Decide(i, j);
        var result = new byte[side * side];
        for (int j = 0; j <= n; j++)
            for (int i = 0; i <= n; i++)
            {
                byte was = cover[(j + m) * w + i + m], now = next[(j + Vote) * dw + i + Vote];
                if (now != was)
                {
                    // a speck is not an edge: most of the 5 x 5 round it have to agree
                    int same = 0;
                    for (int b = 0; b <= 2 * Vote; b++)
                        for (int a = 0; a <= 2 * Vote; a++)
                            if (next[(j + b) * dw + i + a] == now) same++;
                    if (same * 2 <= (2 * Vote + 1) * (2 * Vote + 1)) now = was;
                }
                result[j * side + i] = now;
                stats.Vertices++;
                if (now == was) continue;
                switch ((CoverClass)now)
                {
                    case CoverClass.Open: stats.ToOpen++; break;
                    case CoverClass.Shrub: stats.ToShrub++; break;
                    case CoverClass.Rock: stats.ToRock++; break;
                    default: stats.ToWood++; break;
                }
            }
        return result;
    }

    /// <summary>A surveyed area wins over a natural class only.</summary>
    public static bool Yields(CoverClass c) => CoverFormat.IsWooded(c) || c is CoverClass.Open or CoverClass.Rock or CoverClass.LooseRock or CoverClass.Scree or CoverClass.LooseScree;

    private static int[] Sums(int w, Func<int, bool> test)
    {
        var s = new int[(w + 1) * (w + 1)];
        for (int y = 0; y < w; y++)
        {
            int row = 0;
            for (int x = 0; x < w; x++)
            {
                if (test(y * w + x)) row++;
                s[(y + 1) * (w + 1) + x + 1] = s[y * (w + 1) + x + 1] + row;
            }
        }
        return s;
    }

    private static int Count(int[] s, int w, int x, int y, int r)
    {
        int x0 = Math.Max(0, x - r), y0 = Math.Max(0, y - r), x1 = Math.Min(w, x + r + 1), y1 = Math.Min(w, y + r + 1), q = w + 1;
        return s[y1 * q + x1] - s[y0 * q + x1] - s[y1 * q + x0] + s[y0 * q + x0];
    }
}
