using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// The town paving graded (#2673, street life S37). The preprocessor paves the open ground along a town's streets
/// (<see cref="CoverClass.TownPaving"/>) on the raw terrain, which the road blend reaches only within its forecourt and slopes,
/// so the paving swelled over the terrain's humps by a metre or more, and where it met the street's level edge it stood as a
/// bare grey bank: a wedge. This grades it, on the walked ground, where it lies:
/// <list type="bullet">
/// <item>with a facade within <see cref="FacadeM"/>: an even grade from the street's edge (its height) to the facade's foot
/// (which keeps the height it has: doors, thresholds, steps and the buildings' feet do not move);</item>
/// <item>open paving (no facade that near): the plane through the ground over <see cref="OpenM"/>, no point moved more than
/// <see cref="OpenMoveM"/>.</item>
/// </list>
/// What is steeper than <c>VillageGround.BankSlope</c> after the grade is a bank, not paving: the cover rule there reads the
/// graded slopes. Pure and deterministic, from the lattice's own data, so every peer (the server and its bots included) walks
/// the same ground. A lattice is graded with a margin of its neighbours' ground round it (<see cref="MarginM"/>), so two
/// lattices sharing an edge grade it from the same ground; where a neighbour is missing (NaN heights) the grade fades out
/// toward it over <see cref="FadeM"/>, holding the edge still.
/// </summary>
public static class PavingGrade
{
    /// <summary>A facade this near makes the paving a forecourt graded to its foot (m).</summary>
    public const float FacadeM = 6f;

    /// <summary>The street's edge is looked for this far from a paved point (m); farther, the paving is open.</summary>
    public const float StreetM = 15f;

    /// <summary>Open paving is smoothed over a square this wide (m), and no point of it moves more than this (m).</summary>
    public const float OpenM = 10f, OpenMoveM = 0.5f;

    /// <summary>
    /// The neighbours' ground a lattice needs round it (m): the street's reach, the smoothing's and a little more, so a point at
    /// the edge reads all that decides it.
    /// </summary>
    public const float MarginM = StreetM + 5f;

    /// <summary>Next to missing ground nothing moves within <see cref="EdgeM"/> (m); the grade fades in over the next <see cref="FadeM"/>.</summary>
    public const float EdgeM = 2f, FadeM = 8f;

    /// <summary>
    /// A lattice to grade: <see cref="W"/> by <see cref="H"/> points, row-major, x y z a point in <see cref="Xyz"/> (y up; NaN
    /// where there is no ground), the walked heights (roads blended); per point its cover, whether it lies under a road's level
    /// band and whether under a building. <see cref="Step"/>: the spacing (m).
    /// </summary>
    public readonly record struct Ground(int W, int H, float Step, float[] Xyz, byte[] Cover, bool[] Road, bool[] Building);

    /// <summary>
    /// The graded heights: for every point of <paramref name="g"/> its new height, NaN where it does not move (or null when
    /// nothing does). Only the points in the window <paramref name="i0"/>..<paramref name="i1"/>, <paramref name="j0"/>..
    /// <paramref name="j1"/> (inclusive) are asked; the rest is read.
    /// </summary>
    /// <summary>What <see cref="Grade"/> did to a point, as its optional <c>why</c> reports (for probes and tests).</summary>
    public enum Why : byte { None, Foot, Forecourt, Open, FarFromStreet, OpenTooFew, Held, Road, Building }

    public static float[]? Grade(in Ground g, int i0, int j0, int i1, int j1, Why[]? why = null)
    {
        int W = g.W, H = g.H;
        var xyz = g.Xyz;
        byte paving = (byte)CoverClass.TownPaving;
        float step = g.Step;
        if (!(step > 0)) return null;
        // the box round the window's paving, with the reach it reads, so a lattice with a little of it pays for little
        int pi0 = W, pi1 = -1, pj0 = H, pj1 = -1;
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
                if (g.Cover[j * W + i] == paving)
                {
                    if (i < pi0) pi0 = i; if (i > pi1) pi1 = i; if (j < pj0) pj0 = j; if (j > pj1) pj1 = j;
                }
        if (pi1 < 0) return null;
        int reach = (int)MathF.Ceiling(MarginM / step);
        int bi0 = Math.Max(0, pi0 - reach), bj0 = Math.Max(0, pj0 - reach), bi1 = Math.Min(W - 1, pi1 + reach), bj1 = Math.Min(H - 1, pj1 + reach);
        int w = bi1 - bi0 + 1, h = bj1 - bj0 + 1, cells = w * h;
        int K(int i, int j) => (bj0 + j) * W + bi0 + i;
        float Y(int k) => xyz[k * 3 + 1];

        var road = new bool[cells];
        var paved = new bool[cells];
        var inside = new bool[cells];
        var missing = new bool[cells];
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                int c = j * w + i, k = K(i, j);
                if (float.IsNaN(Y(k))) { missing[c] = true; continue; }
                inside[c] = g.Building[k];
                road[c] = !inside[c] && g.Road[k];
                paved[c] = !inside[c] && !road[c] && g.Cover[k] == paving;
            }
        // the facades' feet: outside a building, beside one
        var foot = new bool[cells];
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                int c = j * w + i;
                if (inside[c] || missing[c]) continue;
                for (int dj = -1; dj <= 1 && !foot[c]; dj++)
                    for (int di = -1; di <= 1; di++)
                    {
                        int a = i + di, b = j + dj;
                        if ((uint)a < (uint)w && (uint)b < (uint)h && inside[b * w + a]) { foot[c] = true; break; }
                    }
            }
        Func<int, float> height = c => Y(K(c % w, c / w));
        var (roadD, roadH) = Nearest(road, w, h, step, height);
        var (footD, footH) = Nearest(foot, w, h, step, height);
        // how far each point is from missing ground (or the lattice's own end where it is not the box's): the fade
        var gone = new bool[cells];
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                int c = j * w + i;
                gone[c] = missing[c] || i == 0 && bi0 == 0 || j == 0 && bj0 == 0 || i == w - 1 && bi1 == W - 1 || j == h - 1 && bj1 == H - 1;
            }
        var (goneD, _) = Nearest(gone, w, h, step, _ => 0f);

        // open paving's plane over the window: summed areas of the paved and road points' moments (i, j and height), so the
        // least-squares plane through them is a few lookups a point
        int half = Math.Max(1, (int)MathF.Round(OpenM * 0.5f / step));
        int sw = w + 1;
        var m0 = new double[sw * (h + 1)]; var mi = new double[m0.Length]; var mj = new double[m0.Length];
        var mii = new double[m0.Length]; var mij = new double[m0.Length]; var mjj = new double[m0.Length];
        var my = new double[m0.Length]; var miy = new double[m0.Length]; var mjy = new double[m0.Length];
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                int c = j * w + i, s0 = (j + 1) * sw + i + 1, sl = s0 - 1, su = s0 - sw, sd = su - 1;
                bool use = paved[c] || road[c];
                double yy = use ? Y(K(i, j)) : 0, one = use ? 1 : 0;
                void Add(double[] a, double v) => a[s0] = a[sl] + a[su] - a[sd] + v;
                Add(m0, one); Add(mi, one * i); Add(mj, one * j); Add(mii, one * i * i); Add(mij, one * i * j); Add(mjj, one * j * j);
                Add(my, yy); Add(miy, yy * i); Add(mjy, yy * j);
            }
        // the plane's height at (i, j) through the window's points, or NaN with too few or all in a line
        float Plane(int i, int j)
        {
            int a0 = Math.Max(0, i - half), a1 = Math.Min(w - 1, i + half), b0 = Math.Max(0, j - half), b1 = Math.Min(h - 1, j + half);
            int s00 = b0 * sw + a0, s10 = b0 * sw + a1 + 1, s01 = (b1 + 1) * sw + a0, s11 = (b1 + 1) * sw + a1 + 1;
            double Q(double[] a) => a[s11] - a[s10] - a[s01] + a[s00];
            double n0 = Q(m0);
            if (n0 < 8) return float.NaN;
            // about the window's centroid, so the sums stay well conditioned
            double ci = Q(mi) / n0, cj = Q(mj) / n0, cy = Q(my) / n0;
            double sii = Q(mii) - n0 * ci * ci, sij = Q(mij) - n0 * ci * cj, sjj = Q(mjj) - n0 * cj * cj;
            double siy = Q(miy) - n0 * ci * cy, sjy = Q(mjy) - n0 * cj * cy;
            double det = sii * sjj - sij * sij;
            if (det < 1e-6 * n0 * n0) return (float)cy;
            double gi = (siy * sjj - sjy * sij) / det, gj = (sjy * sii - siy * sij) / det;
            return (float)(cy + gi * (i - ci) + gj * (j - cj));
        }

        var target = new float[cells];
        var open = new bool[cells];
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                int c = j * w + i;
                if (missing[c]) continue;
                float y = Y(K(i, j));
                target[c] = y;
                if (why != null)
                    why[K(i, j)] = inside[c] ? Why.Building : road[c] ? Why.Road : foot[c] && g.Cover[K(i, j)] == paving ? Why.Foot : Why.None;
                if (!paved[c] || foot[c]) continue;
                if (why != null) why[K(i, j)] = footD[c] <= FacadeM ? Why.FarFromStreet : Why.OpenTooFew;
                if (footD[c] <= FacadeM && roadD[c] <= StreetM)
                {
                    if (why != null) why[K(i, j)] = Why.Forecourt;
                    // the forecourt: an even grade from the street's edge to the facade's foot
                    float t = roadD[c] / (roadD[c] + footD[c]);
                    target[c] = roadH[c] + (footH[c] - roadH[c]) * t;
                }
                else if (footD[c] > FacadeM)
                {
                    // open paving: the plane through the window's ground
                    float p = Plane(i, j);
                    if (float.IsNaN(p)) continue;
                    target[c] = p;
                    open[c] = true;
                    if (why != null) why[K(i, j)] = Why.Open;
                }
            }
        // two light passes over the graded points, the roads, feet and buildings held: no seam where the nearest source changes
        var next = (float[])target.Clone();
        for (int pass = 0; pass < 2; pass++)
        {
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    int c = j * w + i;
                    if (!paved[c] || foot[c]) { next[c] = target[c]; continue; }
                    double s = 0; int m = 0;
                    for (int dj = -1; dj <= 1; dj++)
                        for (int di = -1; di <= 1; di++)
                        {
                            int a = i + di, b = j + dj;
                            if ((uint)a >= (uint)w || (uint)b >= (uint)h) continue;
                            int q = b * w + a;
                            if (!(paved[q] || road[q] || foot[q])) continue;
                            s += target[q]; m++;
                        }
                    next[c] = (float)(s / m);
                }
            (target, next) = (next, target);
        }

        float[]? result = null;
        for (int j = Math.Max(j0, bj0); j <= Math.Min(j1, bj1); j++)
            for (int i = Math.Max(i0, bi0); i <= Math.Min(i1, bi1); i++)
            {
                int c = (j - bj0) * w + (i - bi0), k = j * W + i;
                if (!paved[c] || foot[c]) continue;
                float f = Math.Clamp((goneD[c] - EdgeM) / FadeM, 0f, 1f);
                if (f <= 0) { if (why != null) why[k] = Why.Held; continue; }
                float y = Y(k), d = target[c] - y;
                // open paving moves no more than the limit, the smoothing included
                if (open[c]) d = Math.Clamp(d, -OpenMoveM, OpenMoveM);
                d *= f;
                if (MathF.Abs(d) < 0.002f) continue;
                if (result == null) { result = new float[W * H]; Array.Fill(result, float.NaN); }
                result[k] = y + d;
            }
        return result;
    }

    /// <summary>
    /// Every cell's distance to the nearest source (8-neighbour chamfer, two passes) and that source's height: +inf with none.
    /// </summary>
    private static (float[] D, float[] H) Nearest(bool[] source, int w, int h, float step, Func<int, float> height)
    {
        var d = new float[w * h];
        var y = new float[w * h];
        float diag = step * 1.41421356f;
        for (int c = 0; c < d.Length; c++)
            if (source[c]) { d[c] = 0; y[c] = height(c); }
            else d[c] = float.PositiveInfinity;
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                int c = j * w + i;
                if (i > 0) Relax(c, c - 1, step);
                if (j > 0)
                {
                    Relax(c, c - w, step);
                    if (i > 0) Relax(c, c - w - 1, diag);
                    if (i < w - 1) Relax(c, c - w + 1, diag);
                }
            }
        for (int j = h - 1; j >= 0; j--)
            for (int i = w - 1; i >= 0; i--)
            {
                int c = j * w + i;
                if (i < w - 1) Relax(c, c + 1, step);
                if (j < h - 1)
                {
                    Relax(c, c + w, step);
                    if (i < w - 1) Relax(c, c + w + 1, diag);
                    if (i > 0) Relax(c, c + w - 1, diag);
                }
            }
        return (d, y);

        void Relax(int c, int q, float cost)
        {
            float t = d[q] + cost;
            if (t < d[c]) { d[c] = t; y[c] = y[q]; }
        }
    }
}
