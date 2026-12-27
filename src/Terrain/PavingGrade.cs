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

    /// <summary>
    /// A facade's foot: every point this near a lattice point inside a building keeps its height. A wall falls anywhere
    /// between lattice points, so the stand-in's 1 m grid reads the ground at a wall from points up to two lattice steps out;
    /// holding only the next ring moved the ground under a door's sill by up to 1.6 m and cost doors (#2673, Servette).
    /// </summary>
    public const float FootM = 2.8f;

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

    /// <summary>What <see cref="Grade"/> did to a point, as its optional <c>why</c> reports (for probes and tests).</summary>
    public enum Why : byte { None, Foot, Forecourt, Open, FarFromStreet, OpenTooFew, Held, Road, Building }

    /// <summary>
    /// The graded heights: for every point of <paramref name="g"/> its new height, NaN where it does not move (or null when
    /// nothing does). Only the points in the window <paramref name="i0"/>..<paramref name="i1"/>, <paramref name="j0"/>..
    /// <paramref name="j1"/> (inclusive) are asked; the rest is read.
    /// </summary>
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
        // the box's heights in one array (no delegate over the lattice: a captured local would live on the heap)
        var yb = new float[cells];
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                int c = j * w + i, k = K(i, j);
                yb[c] = Y(k);
                if (float.IsNaN(yb[c])) { missing[c] = true; continue; }
                inside[c] = g.Building[k];
                road[c] = !inside[c] && g.Road[k];
                paved[c] = !inside[c] && !road[c] && g.Cover[k] == paving;
            }
        // the facades' feet: outside a building, beside one
        var foot = new bool[cells];
        int footR = (int)MathF.Floor(FootM / step);
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                int c = j * w + i;
                if (inside[c] || missing[c]) continue;
                for (int dj = -footR; dj <= footR && !foot[c]; dj++)
                    for (int di = -footR; di <= footR; di++)
                    {
                        if ((di * di + dj * dj) * step * step > FootM * FootM) continue;
                        int a = i + di, b = j + dj;
                        if ((uint)a < (uint)w && (uint)b < (uint)h && inside[b * w + a]) { foot[c] = true; break; }
                    }
            }
        var (roadD, roadH) = Nearest(road, w, h, step, yb);
        var (footD, footH) = Nearest(foot, w, h, step, yb);
        // how far each point is from missing ground (or the lattice's own end where it is not the box's): the fade
        // (the lattice's ends alone are a straight distance: the chamfer runs only where ground is missing)
        float[] goneD;
        if (Array.IndexOf(missing, true) < 0)
        {
            goneD = new float[cells];
            const float far = float.PositiveInfinity;
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    float d = far;
                    if (bi0 == 0) d = Math.Min(d, i * step);
                    if (bj0 == 0) d = Math.Min(d, j * step);
                    if (bi1 == W - 1) d = Math.Min(d, (w - 1 - i) * step);
                    if (bj1 == H - 1) d = Math.Min(d, (h - 1 - j) * step);
                    goneD[j * w + i] = d;
                }
        }
        else
        {
            var gone = new bool[cells];
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    int c = j * w + i;
                    gone[c] = missing[c] || i == 0 && bi0 == 0 || j == 0 && bj0 == 0 || i == w - 1 && bi1 == W - 1 || j == h - 1 && bj1 == H - 1;
                }
            (goneD, _) = Nearest(gone, w, h, step, null);
        }

        // open paving's plane over the window: the least-squares plane through the window's paved and road points, summed about
        // the point itself (a few dozen points a point, only where open paving asks; the same sums from any box's corner, so two
        // leaves grading a shared edge sum it alike)
        int half = Math.Max(1, (int)MathF.Round(OpenM * 0.5f / step));
        float Plane(int i, int j)
        {
            int a0 = Math.Max(0, i - half), a1 = Math.Min(w - 1, i + half), b0 = Math.Max(0, j - half), b1 = Math.Min(h - 1, j + half);
            double n0 = 0, si = 0, sj = 0, sy = 0, sii = 0, sij = 0, sjj = 0, siy = 0, sjy = 0;
            for (int b = b0; b <= b1; b++)
                for (int a = a0; a <= a1; a++)
                {
                    int q = b * w + a;
                    if (!(paved[q] || road[q])) continue;
                    double di = a - i, dj = b - j, yy = yb[q];
                    n0++; si += di; sj += dj; sy += yy; sii += di * di; sij += di * dj; sjj += dj * dj; siy += di * yy; sjy += dj * yy;
                }
            if (n0 < 8) return float.NaN;
            // about the window's centroid, so the sums stay well conditioned
            double ci = si / n0, cj = sj / n0, cy = sy / n0;
            sii -= n0 * ci * ci; sij -= n0 * ci * cj; sjj -= n0 * cj * cj;
            siy -= n0 * ci * cy; sjy -= n0 * cj * cy;
            double det = sii * sjj - sij * sij;
            if (det < 1e-6 * n0 * n0) return (float)cy;
            double gi = (siy * sjj - sjy * sij) / det, gj = (sjy * sii - siy * sij) / det;
            return (float)(cy + gi * -ci + gj * -cj);
        }

        var target = new float[cells];
        var open = new bool[cells];
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                int c = j * w + i;
                if (missing[c]) continue;
                float y = yb[c];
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
                float y = yb[c], d = target[c] - y;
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
    private static (float[] D, float[] H) Nearest(bool[] source, int w, int h, float step, float[]? height)
    {
        var d = new float[w * h];
        var y = new float[w * h];
        float diag = step * 1.41421356f;
        for (int c = 0; c < d.Length; c++)
            if (source[c]) { d[c] = 0; y[c] = height?[c] ?? 0; }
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

    /// <summary>
    /// What the grade moved the ground at a fractional lattice point (<paramref name="i"/>, <paramref name="j"/>) of an
    /// <paramref name="n"/> by <paramref name="n"/> lattice: bilinear over the four points round it, a point the grade left
    /// counting 0. <paramref name="lift"/> holds the moved points only, keyed <c>j * n + i</c> (null: none moved).
    /// </summary>
    public static float LiftAt(IReadOnlyDictionary<int, float>? lift, int n, double i, double j)
    {
        if (lift == null || lift.Count == 0 || n < 2 || double.IsNaN(i) || double.IsNaN(j)) return 0f;
        i = Math.Clamp(i, 0, n - 1);
        j = Math.Clamp(j, 0, n - 1);
        int i0 = Math.Min((int)i, n - 2), j0 = Math.Min((int)j, n - 2);
        double fi = i - i0, fj = j - j0;
        float At(int a, int b) => lift.TryGetValue(b * n + a, out float dy) ? dy : 0f;
        return (float)((At(i0, j0) * (1 - fi) + At(i0 + 1, j0) * fi) * (1 - fj) + (At(i0, j0 + 1) * (1 - fi) + At(i0 + 1, j0 + 1) * fi) * fj);
    }

    /// <summary>
    /// The height (y) of an <paramref name="n"/> by <paramref name="n"/> lattice of points (x y z, row-major) at a fractional
    /// lattice point: bilinear over the four round it.
    /// </summary>
    public static float HeightAt(float[] xyz, int n, double i, double j)
    {
        i = Math.Clamp(i, 0, n - 1);
        j = Math.Clamp(j, 0, n - 1);
        int i0 = Math.Min((int)i, n - 2), j0 = Math.Min((int)j, n - 2);
        double fi = i - i0, fj = j - j0;
        float Y(int a, int b) => xyz[(b * n + a) * 3 + 1];
        return (float)((Y(i0, j0) * (1 - fi) + Y(i0 + 1, j0) * fi) * (1 - fj) + (Y(i0, j0 + 1) * (1 - fi) + Y(i0 + 1, j0 + 1) * fi) * fj);
    }

    /// <summary>
    /// How far a parked vehicle rises with the graded ground (#2673; negative: sinks). A goods vehicle is posed axle by axle on
    /// the ground at its origin, so by the lift there. A car rests as a box set down does, on the highest ground under its
    /// corners and middle (the points <c>DormantVehicles.GroundUnder</c> rests it on), so by how far that highest point moved:
    /// the most of the graded heights less the most of the heights before. <paramref name="at"/> answers a point so many metres
    /// east and north of the vehicle's origin with the graded ground there (any datum: only differences count) and what the
    /// grade moved it; yaw 0 faces north.
    /// </summary>
    public static float SlotRise(Func<double, double, (float Ground, float Lift)> at, double yaw, bool heavy)
    {
        var (g, l) = at(0, 0);
        if (heavy) return l;
        float after = g, before = g - l;
        double fe = -Math.Sin(yaw), fn = Math.Cos(yaw), re = Math.Cos(yaw), rn = Math.Sin(yaw);
        for (int a = -1; a <= 1; a += 2)
            for (int b = -1; b <= 1; b += 2)
            {
                (g, l) = at(fe * CarHalfLength * a + re * CarHalfWidth * b, fn * CarHalfLength * a + rn * CarHalfWidth * b);
                after = Math.Max(after, g);
                before = Math.Max(before, g - l);
            }
        return after - before;
    }

    /// <summary>A parked car's box as it rests on the ground (m), <c>DormantVehicles.GroundUnder</c>'s.</summary>
    public const double CarHalfLength = 2.2, CarHalfWidth = 0.9;
}
