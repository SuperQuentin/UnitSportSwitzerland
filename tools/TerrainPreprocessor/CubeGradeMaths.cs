using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// The pure half of the ground grading (#3565, <see cref="CubeGradeStage"/>), from the LV95 passes of #1419: building pads
/// and the town ground's smooth fill. It works on a square window of one face's leaf lattice; positions are metres (p, q)
/// on that window (<see cref="Lattice"/>), heights ellipsoidal metres, NaN where there is no ground.
/// </summary>
public static class CubeGrade
{
    /// <summary>Metres the base of a building stands below its ground level (the source solids include a foundation block).</summary>
    public const double FoundationDepth = 0.8;

    /// <summary>Metres: the pad stays at full strength this far past the outline, then fades over <see cref="Apron"/>.</summary>
    public const double Shoulder = 3.0, Apron = 3.0, Reach = Shoulder + Apron;

    /// <summary>Metres between ground samples along an outline.</summary>
    public const double SampleStepM = 1.5;

    /// <summary>Metres a pad and the town fill move a vertex at most.</summary>
    public const double PadCap = 1.5, TownCap = 2.0;

    /// <summary>A window: <see cref="Size"/> vertices a side, lattice vertex (i, j) of the leaf at index (i + M, j + M).</summary>
    public sealed class Window
    {
        public required int Cells { get; init; }   // the leaf's cells a side
        public required int Margin { get; init; }
        public required double Ax { get; init; }   // metres (p, q) of one step along i, and along j
        public required double Ay { get; init; }
        public required double Bx { get; init; }
        public required double By { get; init; }
        public int Size => Cells + 1 + 2 * Margin;
        public required float[] H { get; init; }

        public double CellM => 0.5 * (Math.Sqrt(Ax * Ax + Ay * Ay) + Math.Sqrt(Bx * Bx + By * By));

        public (double P, double Q) Metres(double i, double j) => (i * Ax + j * Bx, i * Ay + j * By);

        public (double I, double J) Lattice(double p, double q)
        {
            double det = Ax * By - Bx * Ay;
            return ((p * By - q * Bx) / det, (q * Ax - p * Ay) / det);
        }

        public int Index(int i, int j) => (j + Margin) * Size + i + Margin;

        /// <summary>The height at a fractional lattice point, on the triangles as drawn (split along (i, j)-(i+1, j+1)); NaN off the window.</summary>
        public double Sample(double i, double j)
        {
            int i0 = (int)Math.Floor(i), j0 = (int)Math.Floor(j);
            if (i0 < -Margin || j0 < -Margin || i0 >= Cells + Margin || j0 >= Cells + Margin) return double.NaN;
            double u = i - i0, v = j - j0;
            double h00 = H[Index(i0, j0)], h11 = H[Index(i0 + 1, j0 + 1)];
            if (u >= v)
            {
                double h10 = H[Index(i0 + 1, j0)];
                return h00 + u * (h10 - h00) + v * (h11 - h10);
            }
            double h01 = H[Index(i0, j0 + 1)];
            return h00 + v * (h01 - h00) + u * (h11 - h01);
        }
    }

    // ---- footprints --------------------------------------------------------------------------------------------

    public sealed class Footprint
    {
        /// <summary>p0, q0, p1, q1 per bottom edge of a wall, metres.</summary>
        public required double[] Edges { get; init; }
        /// <summary>The building's base: its lowest wall foot, ellipsoidal.</summary>
        public required double Base { get; init; }
        public double MinP { get; init; }
        public double MinQ { get; init; }
        public double MaxP { get; init; }
        public double MaxQ { get; init; }
        /// <summary>The edges close into loops, so an even-odd test says what is inside; else the plan triangles do.</summary>
        public bool Closed { get; init; }
        public double[]? Plan { get; init; }

        public double Level => Base + FoundationDepth;

        /// <summary>Signed distance to the outline in metres: positive outside, negative inside.</summary>
        public double SignedDistance(double p, double q)
        {
            double best = double.MaxValue;
            bool odd = false;
            var e = Edges;
            for (int i = 0; i < e.Length; i += 4)
            {
                double p0 = e[i], q0 = e[i + 1], p1 = e[i + 2], q1 = e[i + 3];
                double dp = p1 - p0, dq = q1 - q0, len2 = dp * dp + dq * dq;
                double t = len2 < 1e-12 ? 0 : Math.Clamp(((p - p0) * dp + (q - q0) * dq) / len2, 0, 1);
                double fp = p0 + dp * t - p, fq = q0 + dq * t - q;
                best = Math.Min(best, fp * fp + fq * fq);
                if ((q0 > q) != (q1 > q) && p < p0 + (q - q0) / dq * dp) odd = !odd;
            }
            double d = Math.Sqrt(best);
            return (Closed ? odd : InPlan(p, q)) ? -d : d;
        }

        private bool InPlan(double p, double q)
        {
            var t = Plan;
            if (t == null) return false;
            for (int i = 0; i + 5 < t.Length; i += 6)
            {
                double ap = t[i], aq = t[i + 1], bp = t[i + 2], bq = t[i + 3], cp = t[i + 4], cq = t[i + 5];
                double area = (bp - ap) * (cq - aq) - (bq - aq) * (cp - ap);
                if (Math.Abs(area) < 0.01) continue;
                double d0 = (bp - ap) * (q - aq) - (bq - aq) * (p - ap);
                double d1 = (cp - bp) * (q - bq) - (cq - bq) * (p - bp);
                double d2 = (ap - cp) * (q - cq) - (aq - cq) * (p - cp);
                if (area > 0 ? d0 >= 0 && d1 >= 0 && d2 >= 0 : d0 <= 0 && d1 <= 0 && d2 <= 0) return true;
            }
            return false;
        }

        /// <summary>Calls <paramref name="visit"/> with every lattice point of [lo, hi]² within <paramref name="reach"/> metres and its signed distance.</summary>
        public void Around(Window w, double reach, int lo, int hi, Action<int, int, double> visit)
        {
            double i0 = double.MaxValue, i1 = double.MinValue, j0 = double.MaxValue, j1 = double.MinValue;
            foreach (var (p, q) in new[] { (MinP - reach, MinQ - reach), (MaxP + reach, MinQ - reach), (MinP - reach, MaxQ + reach), (MaxP + reach, MaxQ + reach) })
            {
                var (i, j) = w.Lattice(p, q);
                i0 = Math.Min(i0, i); i1 = Math.Max(i1, i); j0 = Math.Min(j0, j); j1 = Math.Max(j1, j);
            }
            for (int j = Math.Max(lo, (int)Math.Floor(j0)); j <= Math.Min(hi, (int)Math.Ceiling(j1)); j++)
                for (int i = Math.Max(lo, (int)Math.Floor(i0)); i <= Math.Min(hi, (int)Math.Ceiling(i1)); i++)
                {
                    var (p, q) = w.Metres(i, j);
                    if (p < MinP - reach || p > MaxP + reach || q < MinQ - reach || q > MaxQ + reach) continue;
                    double d = SignedDistance(p, q);
                    if (d <= reach) visit(i, j, d);
                }
        }
    }

    /// <summary>
    /// A solid's footprint from its triangles (anchor frame: Y up): the bottom edges of its wall triangles that stand
    /// on its base. <paramref name="map"/> gives a vertex's metres and ellipsoidal height. Null with fewer than three
    /// edges, or a vertex that is not a finite number.
    /// </summary>
    public static Footprint? FootprintOf(float[] t, float minY, Func<float, float, float, (double P, double Q, double H)> map)
    {
        var edges = new Dictionary<(long, long, long, long), (double, double, double, double)>();
        var degree = new Dictionary<(long, long), int>();
        var plan = new List<double>();
        double baseH = double.MaxValue;
        static (long, long) Key(double p, double q) => ((long)Math.Round(p * 20), (long)Math.Round(q * 20));
        var v = new (double P, double Q, double H)[3];
        for (int i = 0; i + 8 < t.Length; i += 9)
        {
            double ex = t[i + 3] - t[i], ey = t[i + 4] - t[i + 1], ez = t[i + 5] - t[i + 2];
            double fx = t[i + 6] - t[i], fy = t[i + 7] - t[i + 1], fz = t[i + 8] - t[i + 2];
            double nx = ey * fz - ez * fy, ny = ez * fx - ex * fz, nz = ex * fy - ey * fx;
            double len = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (!(len >= 1e-9) || !double.IsFinite(len)) continue;
            bool flat = Math.Abs(ny) / len >= 0.5;
            bool foot = false;
            for (int k = 0; k < 3; k++) foot |= t[i + k * 3 + 1] <= minY + 0.05f;
            if (!flat && !foot) continue;
            for (int k = 0; k < 3; k++)
            {
                v[k] = map(t[i + k * 3], t[i + k * 3 + 1], t[i + k * 3 + 2]);
                if (!double.IsFinite(v[k].P) || !double.IsFinite(v[k].Q) || !double.IsFinite(v[k].H)) return null;
            }
            if (flat)
            {
                foreach (var c in v) { plan.Add(c.P); plan.Add(c.Q); }
                continue;
            }
            for (int k = 0; k < 3; k++)
            {
                int n = (k + 1) % 3;
                if (t[i + k * 3 + 1] > minY + 0.05f || t[i + n * 3 + 1] > minY + 0.05f) continue;
                var (a, b) = (v[k], v[n]);
                if ((a.P - b.P) * (a.P - b.P) + (a.Q - b.Q) * (a.Q - b.Q) < 0.05 * 0.05) continue;
                var ka = Key(a.P, a.Q);
                var kb = Key(b.P, b.Q);
                var key = ka.CompareTo(kb) <= 0 ? (ka.Item1, ka.Item2, kb.Item1, kb.Item2) : (kb.Item1, kb.Item2, ka.Item1, ka.Item2);
                if (!edges.TryAdd(key, (a.P, a.Q, b.P, b.Q))) continue;
                degree[ka] = degree.GetValueOrDefault(ka) + 1;
                degree[kb] = degree.GetValueOrDefault(kb) + 1;
                baseH = Math.Min(baseH, Math.Min(a.H, b.H));
            }
        }
        if (edges.Count < 3) return null;
        var flatEdges = new double[edges.Count * 4];
        int w = 0;
        double minP = double.MaxValue, minQ = double.MaxValue, maxP = double.MinValue, maxQ = double.MinValue;
        foreach (var (_, (p0, q0, p1, q1)) in edges.OrderBy(kv => kv.Key))
        {
            flatEdges[w++] = p0; flatEdges[w++] = q0; flatEdges[w++] = p1; flatEdges[w++] = q1;
            minP = Math.Min(minP, Math.Min(p0, p1)); maxP = Math.Max(maxP, Math.Max(p0, p1));
            minQ = Math.Min(minQ, Math.Min(q0, q1)); maxQ = Math.Max(maxQ, Math.Max(q0, q1));
        }
        return new Footprint
        {
            Edges = flatEdges, Base = baseH, MinP = minP, MinQ = minQ, MaxP = maxP, MaxQ = maxQ,
            Closed = degree.Values.All(d => d == 2),
            Plan = plan.Count >= 6 ? plan.ToArray() : null,
        };
    }

    /// <summary>The ground at points every <see cref="SampleStepM"/> along the outline, those with no ground left out.</summary>
    public static List<double> OutlineSamples(Window w, Footprint f)
    {
        var samples = new List<double>();
        var e = f.Edges;
        for (int k = 0; k < e.Length; k += 4)
        {
            double dp = e[k + 2] - e[k], dq = e[k + 3] - e[k + 1];
            // a footprint is at most a few hundred metres: a longer edge is bad data
            int steps = (int)Math.Clamp(Math.Ceiling(Math.Sqrt(dp * dp + dq * dq) / SampleStepM), 1, 2000);
            for (int s = 0; s < steps; s++)
            {
                var (i, j) = w.Lattice(e[k] + dp * s / steps, e[k + 1] + dq * s / steps);
                double h = w.Sample(i, j);
                if (!double.IsNaN(h)) samples.Add(h);
            }
        }
        return samples;
    }

    /// <summary>
    /// The ground level of a footprint from its outline samples: the sample of least cost, the median among equals. A cut
    /// or fill costs up to <paramref name="cap"/>; what the cap leaves counts once for a cut, twice for a fill (a gap).
    /// </summary>
    public static double ChooseGround(IReadOnlyList<double> samples, double cap = PadCap)
    {
        var sorted = samples.OrderBy(h => h).ToArray();
        double median = sorted[sorted.Length / 2];
        double best = median, bestCost = double.MaxValue;
        int step = Math.Max(1, sorted.Length / 64);
        for (int i = 0; i < sorted.Length; i += step)
        {
            double g = sorted[i], cost = 0;
            foreach (double h in sorted)
            {
                double d = g - h;
                cost += d > 0 ? Math.Min(d, cap) + 2 * Math.Max(0, d - cap) : Math.Min(-d, cap) + Math.Max(0, -d - cap);
            }
            if (cost < bestCost - 1e-9 || (Math.Abs(cost - bestCost) <= 1e-9 && Math.Abs(g - median) < Math.Abs(best - median)))
            { best = g; bestCost = cost; }
        }
        return best;
    }

    /// <summary>The weight of a pad <paramref name="distance"/> metres outside its outline: 1 to <see cref="Shoulder"/>, then a smoothstep to 0.</summary>
    public static double Fade(double distance) => Smoothstep(1 - (distance - Shoulder) / Apron);

    private static double Smoothstep(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>
    /// The pads' change at each vertex of the leaf (row j, column i; 2^bits + 1 a side), metres, from the footprints in a
    /// fixed order: inside and <see cref="Shoulder"/> past a footprint towards its level, capped, faded out over the apron;
    /// where pads overlap the average weighted by how deep inside (or near) each is. 0 where none reaches or no ground.
    /// </summary>
    public static float[] Pads(Window w, IEnumerable<Footprint> footprints, double cap)
    {
        int side = w.Cells + 1;
        var sumA = new double[side * side];
        var sumAd = new double[side * side];
        var max = new double[side * side];
        foreach (var f in footprints)
            f.Around(w, Reach, 0, w.Cells, (i, j, s) =>
            {
                double h = w.H[w.Index(i, j)];
                double weight = s <= 0 ? 1 : Fade(s);
                double a = s <= 0 ? 1 + 6 * Math.Min(-s, 1) : weight;
                if (a <= 0 || double.IsNaN(h)) return;
                int k = j * side + i;
                sumA[k] += a;
                sumAd[k] += a * Math.Clamp(f.Level - h, -cap, cap);
                max[k] = Math.Max(max[k], weight);
            });
        var delta = new float[side * side];
        for (int k = 0; k < delta.Length; k++)
            if (sumA[k] > 0) delta[k] = (float)(max[k] * sumAd[k] / sumA[k]);
        return delta;
    }

    // ---- the town ground ---------------------------------------------------------------------------------------

    /// <summary>Metres: free vertices lie within this of a road or a footprint; the change fades over the outer <see cref="FadeM"/>.</summary>
    public const double TownReach = 15, FadeM = 5;

    /// <summary>Metres past a footprint's outline the (pad) ground is kept: the door reads it 0.8 m out.</summary>
    public const double FootprintShoulder = 2.0;

    private const int Iterations = 60;
    private const float Omega = 1.8f;

    /// <summary>Vertices of window round a leaf: past what the sweeps and the urban weight can see.</summary>
    public const int TownMargin = 152;

    public enum Kind : byte
    {
        Free,
        /// <summary>A road: fixed at its road height in the solve, its stored height not changed.</summary>
        Road,
        /// <summary>Kept at its height (water, a wall, a bridge, a stream).</summary>
        Keep,
        /// <summary>A footprint and its shoulder: kept, and what the reach is measured from.</summary>
        Footprint,
    }

    /// <summary>
    /// The smooth (harmonic) fill between the roads and the buildings: red-black SOR from the original heights, the change
    /// faded by the urban weight and with the distance, capped. Returns the change at every window vertex, 0 where nothing
    /// moves. <paramref name="fixedH"/> is a road vertex's height; <paramref name="urban"/> is asked for candidates only.
    /// </summary>
    public static float[] Town(Window win, Kind[] kinds, float[] fixedH, Func<int, double> urban, double cap)
    {
        int w = win.Size, count = w * w;
        var h0 = win.H;
        var delta = new float[count];
        var sites = new bool[count];
        bool any = false;
        for (int i = 0; i < count; i++)
            if (!float.IsNaN(h0[i]) && kinds[i] is Kind.Road or Kind.Footprint) sites[i] = any = true;
        if (!any) return delta;
        var dist = new float[count];
        DistanceTransform.Run(sites, w, w, dist);
        double cellM = win.CellM;

        var v = new float[count];
        var weight = new float[count];
        var red = new List<int>();
        var black = new List<int>();
        for (int i = 0; i < count; i++)
        {
            v[i] = kinds[i] == Kind.Road ? fixedH[i] : h0[i];
            if (float.IsNaN(h0[i])) { v[i] = float.NaN; continue; }
            int r = i / w, c = i - r * w;
            double d = dist[i] * cellM;
            if (kinds[i] != Kind.Free || d >= TownReach) continue;
            // a vertex on the window's rim or next to no ground stays put
            if (r == 0 || c == 0 || r == w - 1 || c == w - 1
                || float.IsNaN(h0[i - 1]) || float.IsNaN(h0[i + 1]) || float.IsNaN(h0[i - w]) || float.IsNaN(h0[i + w])) continue;
            double uw = urban(i);
            if (uw <= 1e-3) continue;
            weight[i] = (float)(uw * Smoothstep((TownReach - d) / FadeM));
            ((r + c & 1) == 0 ? red : black).Add(i);
        }

        var redA = red.ToArray();
        var blackA = black.ToArray();
        for (int it = 0; it < Iterations; it++)
        {
            Sweep(redA);
            Sweep(blackA);
        }
        void Sweep(int[] cells)
        {
            foreach (int i in cells)
                v[i] += Omega * ((v[i - 1] + v[i + 1] + v[i - w] + v[i + w]) * 0.25f - v[i]);
        }
        foreach (var cells in new[] { redA, blackA })
            foreach (int i in cells)
                delta[i] = (float)Math.Clamp(weight[i] * (v[i] - h0[i]), -cap, cap);
        return delta;
    }

    /// <summary>
    /// How built-up each window vertex asked for is, 0 rural to 1 town, from the footprints alone (#119's measure on the
    /// window): the share of vertices within 18 m of a building, in a ±25 m square or, for a city, a ±150 m one.
    /// </summary>
    public static Func<int, double> Urban(bool[] built, int size, double cellM)
    {
        const double NearM = 18, WindowM = 25, CityM = 150, CityAt = 0.45, UrbanAt = 0.4, RuralBelow = 0.15;
        var dist = new float[size * size];
        DistanceTransform.Run(built, size, size, dist);
        var sum = new int[(size + 1) * (size + 1)];
        for (int r = 0; r < size; r++)
        {
            int row = 0;
            for (int c = 0; c < size; c++)
            {
                if (dist[r * size + c] * cellM <= NearM) row++;
                sum[(r + 1) * (size + 1) + c + 1] = sum[r * (size + 1) + c + 1] + row;
            }
        }
        int local = (int)Math.Round(WindowM / cellM), city = (int)Math.Round(CityM / cellM);
        double Share(int r, int c, int half)
        {
            int r0 = Math.Max(0, r - half), r1 = Math.Min(size, r + half + 1), c0 = Math.Max(0, c - half), c1 = Math.Min(size, c + half + 1);
            int n = sum[r1 * (size + 1) + c1] - sum[r0 * (size + 1) + c1] - sum[r1 * (size + 1) + c0] + sum[r0 * (size + 1) + c0];
            return n / (double)((2 * half + 1) * (2 * half + 1));
        }
        return i => Smoothstep((Math.Max(Share(i / size, i % size, local), Share(i / size, i % size, city) * UrbanAt / CityAt) - RuralBelow)
                               / (UrbanAt - RuralBelow));
    }

    /// <summary>Calls <paramref name="visit"/> with every window index within <paramref name="radius"/> metres of the segment.</summary>
    public static void Stamp(Window w, double p0, double q0, double p1, double q1, double radius, Action<int> visit)
    {
        var f = new Footprint
        {
            Edges = [p0, q0, p1, q1], Base = 0, Closed = true,
            MinP = Math.Min(p0, p1), MaxP = Math.Max(p0, p1), MinQ = Math.Min(q0, q1), MaxQ = Math.Max(q0, q1),
        };
        // one edge, "closed": the even-odd test would call one side inside, so the sign is dropped
        f.Around(w, radius, -w.Margin, w.Cells + w.Margin, (i, j, d) =>
        {
            if (Math.Abs(d) <= radius) visit(w.Index(i, j));
        });
    }
}
