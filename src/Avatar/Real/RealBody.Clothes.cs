using Godot;

namespace UnitSport.Avatar.Real;

public sealed partial class RealBody
{
    private enum Region { Trunk, Arm, Leg }

    /// <summary>
    /// Rings round a part of the body, top to bottom: how far its surface is from its axis at each of 24 angles, and how far the cloth on it
    /// hangs. Both sides' limbs share one (the body is symmetric): angle 0 is outward, a quarter turn the front.
    /// </summary>
    private sealed class Grid
    {
        public const int Round = 24;
        public Region Of;
        public float From, To;      // along the axis: a height for the trunk (From the higher), the limb's parameter
        public int Rows;
        public float[,] R = null!, D = null!;
        public float Step => (To - From) / (Rows - 1);

        public static float Sample(float[,] t, float row, float angle)
        {
            int rows = t.GetLength(0);
            row = Mathf.Clamp(row, 0f, rows - 1.001f);
            float a = Mathf.PosMod(angle, Mathf.Tau) / Mathf.Tau * Round;
            int r = (int)row, c = (int)a % Round, c1 = (c + 1) % Round;
            float fr = row - r, fa = a - (int)a;
            return Mathf.Lerp(Mathf.Lerp(t[r, c], t[r, c1], fa), Mathf.Lerp(t[r + 1, c], t[r + 1, c1], fa), fr);
        }

        public float Row(float at) => (at - From) / Step;
    }

    private static (Vector3 Centre, Vector3 Dir, Vector3 Out, Vector3 Fwd) AxisAt(Region of, float at, float side)
    {
        if (of == Region.Trunk) return (new Vector3(0f, at, 0f), Vector3.Up, Vector3.Right, Vector3.Back);
        var (a, b, c) = of == Region.Arm ? (Shoulder, Elbow, Wrist) : (Hip, Knee, Ankle);
        (a, b, c) = (Sided(a, side), Sided(b, side), Sided(c, side));
        var d = at < 1f ? b - a : c - b;
        var centre = at < 1f ? a + d * at : b + d * (at - 1f);
        d = d.Normalized();
        if (Mathf.Abs(at - 1f) < 0.02f) d = ((b - a).Normalized() + (c - b).Normalized()).Normalized();
        var o = new Vector3(side, 0f, 0f);
        o = (o - d * o.Dot(d)).Normalized();
        var f = (Vector3.Back - d * d.Dot(Vector3.Back)).Normalized();
        return (centre, d, o, f);
    }

    /// <summary>
    /// The radius of a mesh's cut through <paramref name="origin"/> square to <paramref name="axis"/>, at each angle from <paramref name="u"/> to
    /// <paramref name="v"/>: the outermost where it is cut more than once; angles nothing is at are filled from their neighbours.
    /// </summary>
    private static void Slice(IReadOnlyList<Vector3> p, IReadOnlyList<int> tri, Func<int, bool>? takes, Vector3 origin, Vector3 axis, Vector3 u, Vector3 v, Span<float> into)
    {
        int n = into.Length;
        into.Fill(0f);
        Span<Vector2> cut = stackalloc Vector2[3];
        for (int i = 0; i < tri.Count; i += 3)
        {
            int ia = tri[i], ib = tri[i + 1], ic = tri[i + 2];
            Vector3 a = p[ia] - origin, b = p[ib] - origin, c = p[ic] - origin;
            float da = a.Dot(axis), db = b.Dot(axis), dc = c.Dot(axis);
            if (da > 0f == db > 0f && db > 0f == dc > 0f) continue;
            if (takes != null && (!takes(ia) || !takes(ib) || !takes(ic))) continue;
            int m = 0;
            if (da > 0f != db > 0f) { var q = a.Lerp(b, da / (da - db)); cut[m++] = new Vector2(q.Dot(u), q.Dot(v)); }
            if (db > 0f != dc > 0f) { var q = b.Lerp(c, db / (db - dc)); cut[m++] = new Vector2(q.Dot(u), q.Dot(v)); }
            if (dc > 0f != da > 0f) { var q = c.Lerp(a, dc / (dc - da)); cut[m++] = new Vector2(q.Dot(u), q.Dot(v)); }
            if (m < 2) continue;
            Vector2 s = cut[0], e = cut[1];
            float a0 = Mathf.Atan2(s.Y, s.X), span = Mathf.Wrap(Mathf.Atan2(e.Y, e.X) - a0, -Mathf.Pi, Mathf.Pi);
            if (span < 0f) { (s, e) = (e, s); a0 += span; span = -span; }
            if (span > 2.5f) continue;   // through the axis itself
            float k0 = a0 / Mathf.Tau * n, k1 = (a0 + span) / Mathf.Tau * n;
            for (int k = Mathf.CeilToInt(k0 - 1e-4f); k <= k1 + 1e-4f; k++)
            {
                float an = Mathf.Tau * k / n;
                var dir = new Vector2(Mathf.Cos(an), Mathf.Sin(an));
                var se = e - s;
                float den = dir.X * se.Y - dir.Y * se.X;
                float r = Mathf.Abs(den) < 1e-9f ? Mathf.Max(s.Length(), e.Length()) : (s.X * se.Y - s.Y * se.X) / den;
                int bin = Mathf.PosMod(k, n);
                if (r > into[bin] && r < 0.6f) into[bin] = r;
            }
        }
        Fill(into);
    }

    private static void Fill(Span<float> r)
    {
        int n = r.Length, any = -1;
        for (int k = 0; k < n; k++) if (r[k] > 0f) any = k;
        if (any < 0) return;
        for (int s = 1, last = any; s <= n; s++)
        {
            int k = (any + s) % n;
            if (r[k] <= 0f) continue;
            int gap = Mathf.PosMod(k - last, n);
            if (gap == 0) gap = n;
            for (int g = 1; g < gap; g++) r[(last + g) % n] = Mathf.Lerp(r[last], r[k], (float)g / gap);
            last = k;
        }
    }

    /// <summary>The triangles all of whose corners <paramref name="takes"/> takes.</summary>
    private static List<int> Only(IReadOnlyList<int> tri, Func<int, bool> takes)
    {
        var o = new List<int>();
        for (int i = 0; i < tri.Count; i += 3)
            if (takes(tri[i]) && takes(tri[i + 1]) && takes(tri[i + 2])) { o.Add(tri[i]); o.Add(tri[i + 1]); o.Add(tri[i + 2]); }
        return o;
    }

    private const int LegRows = 29;

    private static Grid GridOf(Region of, float[,] r)
    {
        var (from, to) = of == Region.Trunk ? (1.44f, 0.80f) : (0f, 2f);
        return new Grid { Of = of, From = from, To = to, Rows = r.GetLength(0), R = r, D = new float[r.GetLength(0), Grid.Round] };
    }

    private float[,] Slices(Vector3[] p, Region of)
    {
        var t = new float[of switch { Region.Trunk => 33, Region.Arm => 25, _ => LegRows }, Grid.Round];
        var g = GridOf(of, t);
        var tri = Only(_tri[1], of switch
        {
            Region.Trunk => v => _w[v * 7 + WArm] + _w[v * 7 + WHand] < 0.6f,
            Region.Arm => v => p[v].X > 0f && _w[v * 7 + WArm] + _w[v * 7 + WHand] > 0.35f,
            _ => v => p[v].X > -0.002f && _w[v * 7 + WLeg] + _w[v * 7 + WFoot] > 0.25f,
        });
        Span<float> ring = stackalloc float[Grid.Round];
        for (int r = 0; r < g.Rows; r++)
        {
            var (c, d, o, f) = AxisAt(of, g.From + g.Step * r, 1f);
            Slice(p, tri, null, c, d, o, f, ring);
            for (int a = 0; a < Grid.Round; a++) t[r, a] = ring[a];
        }
        // rows nothing was cut in take their neighbour's
        for (int r = 1; r < g.Rows; r++) if (t[r, 0] == 0f) Copy(r - 1, r);
        for (int r = g.Rows - 2; r >= 0; r--) if (t[r, 0] == 0f) Copy(r + 1, r);
        return t;

        void Copy(int from, int to) { for (int a = 0; a < Grid.Round; a++) t[to, a] = t[from, a]; }
    }

    /// <summary>
    /// How cloth lies on a part: <paramref name="ease"/> off it, stretched over its hollows, and from <paramref name="top"/> (a row's place) down
    /// never in again faster than <paramref name="slope"/> metres a metre: a shirt falls from the chest, a trouser leg from the thigh.
    /// <paramref name="under"/>: what is worn under it there.
    /// </summary>
    private static void Drape(Grid g, float ease, float slope, float top, float taut, float[,]? under = null, float rise = 9f)
    {
        float length = g.Of switch { Region.Trunk => Mathf.Abs(g.Step), Region.Arm => 0.26f * g.Step, _ => 0.425f * g.Step };
        int first = Mathf.Clamp(Mathf.FloorToInt(g.Row(top)), 0, g.Rows - 1);
        var d = new float[g.Rows, Grid.Round];
        for (int r = 0; r < g.Rows; r++)
            for (int a = 0; a < Grid.Round; a++)
            {
                float own = g.R[r, a], hull = own;
                for (int b = -3; b <= 3; b++) hull = Mathf.Max(hull, g.R[r, Mathf.PosMod(a + b, Grid.Round)] * Mathf.Cos(b * Mathf.Tau / Grid.Round));
                float need = Mathf.Lerp(own, hull, taut) + ease;
                if (under != null && under[r, a] > 0f) need = Mathf.Max(need, Mathf.Min(under[r, a] + 0.008f, own + 0.05f));
                if (r > first) need = Mathf.Max(need, d[r - 1, a] - slope * length);
                d[r, a] = need;
            }
        // and up: over a swell it stands off what is above it as well
        for (int r = g.Rows - 2; r >= 0; r--)
            for (int a = 0; a < Grid.Round; a++) d[r, a] = Mathf.Max(d[r, a], d[r + 1, a] - rise * length);
        for (int r = 0; r < g.Rows; r++)
            for (int a = 0; a < Grid.Round; a++)
            {
                float round = d[r, a] * 0.5f + 0.25f * (d[r, (a + 1) % Grid.Round] + d[r, (a + Grid.Round - 1) % Grid.Round]);
                float along = (d[Mathf.Max(r - 1, 0), a] + d[Mathf.Min(r + 1, g.Rows - 1), a]) * 0.5f;
                g.D[r, a] = Mathf.Lerp(round, along, 0.3f);
            }
    }

    /// <summary>One garment as it is cut: at each vertex how far inside its edge it is (metres, negative outside), and where its cloth lies.</summary>
    private sealed class Cut
    {
        public float[] F = null!;
        public Vector3[] Q = null!;
        public Color Colour;
        public RealKind Kind = RealKind.Cloth;
        public float Loose;
        /// <summary>How far the hem goes on past the cut (trousers over the shoes), and how thick the edge looks.</summary>
        public float Longer, Thick = 0.004f;
        /// <summary>The shoes such a hem comes to rest on.</summary>
        public ShoeMesh? Over;
    }

    private void Dress(Work k)
    {
        var s = k.S;
        int n = _n;
        bool trousers = s.LegTo > 1.7f, tall = s.BootFrom < 1.85f;
        var shoe = ShoeOf(s.Shoe);
        // (trousers are cut above where the body ends, it has no feet: past that edge there is nothing to hang a hem on)
        float legEnd = tall ? Mathf.Min(s.LegTo, s.BootFrom + 0.04f) : Mathf.Min(s.LegTo, TrouserCut);

        // ---- on the skin: stockings, gloves, a boot's shaft
        if (s.Legwear is { } legwear && s.Legs)
        {
            var c = new Cut { F = new float[n], Q = new Vector3[n], Colour = Linear(legwear), Thick = 0.0015f };
            for (int i = 0; i < n; i++)
            {
                float leg = _w[i * 7 + WLeg] + _w[i * 7 + WFoot];
                float from = (k.LegT[i] - s.LegwearFrom) * 0.425f;
                c.F[i] = leg > 0.5f || s.LegwearFrom < 0.1f && k.P[i].Y < 1.0f && _w[i * 7 + WTrunk] > 0.3f ? Mathf.Max(from, s.LegwearFrom < 0.1f ? 0.02f : -1f) : -1f;
                c.Q[i] = k.P[i] + k.Nor[i] * (s.LegwearOver ? 0.0025f : 0.0018f);
            }
            Emit(k, c, hides: !s.LegwearOver);
        }
        if (s.Gloves is { } gloves)
        {
            var c = new Cut { F = new float[n], Q = new Vector3[n], Colour = Linear(gloves), Thick = 0.002f };
            for (int i = 0; i < n; i++)
            {
                bool on = _w[i * 7 + WArm] + _w[i * 7 + WHand] > 0.5f;
                float f = (k.ArmT[i] - s.GloveFrom) * 0.245f;
                if (s.Fingerless && _finger[i].X >= 0f) f = Mathf.Min(f, (0.9f - _finger[i].Y) * 0.03f);
                c.F[i] = on ? f : -1f;
                c.Q[i] = k.P[i] + k.Nor[i] * 0.0018f;
            }
            Emit(k, c);
        }
        if (s.Legs)
        {
            // the shoes, and a boot's leather up the shin
            if (s.BootFrom < 1.8f)
            {
                var c = new Cut { F = new float[n], Q = new Vector3[n], Colour = Linear(s.Shoes), Kind = RealKind.Shoe, Loose = 0.2f, Thick = 0.004f };
                Drape(k.Leg, 0.010f, 0.10f, s.BootFrom, 0.8f);
                for (int i = 0; i < n; i++)
                {
                    c.F[i] = _w[i * 7 + WLeg] + _w[i * 7 + WFoot] > 0.5f ? Mathf.Min((k.LegT[i] - s.BootFrom) * 0.425f, k.P[i].Y - 0.05f) : -1f;
                    c.Q[i] = Hung(k, i, 0.008f, c.F[i]);
                }
                Emit(k, c);
            }
            Shod(k, shoe);
        }

        // ---- the bottom, then the top over its waistband
        float[,]? under = null;
        float band = SpineHeight(Mathf.Min(s.Waistband, 4f));
        {
            var c = new Cut { F = new float[n], Q = new Vector3[n], Colour = Linear(s.Bottom), Loose = s.BottomLoose, Longer = trousers && !tall ? 0.035f + 0.425f * Mathf.Max(s.LegTo - TrouserCut, 0f) : 0f, Over = s.Legs ? shoe : null };
            float loose = Mathf.Max(s.BottomLoose, 0.05f);
            Drape(k.Trunk, 0.004f + 0.004f * loose, 0.30f, band, 0.7f);
            Drape(k.Leg, 0.003f + 0.006f * loose, 0.095f / Mathf.Max(loose, 0.3f), 0.05f, 0.8f, s.Legs && !tall ? shoe.Round : null);
            if (trousers && !tall)
                for (int r = 0; r < k.Leg.Rows; r++)
                    for (int a = 0; a < Grid.Round; a++) k.Leg.D[r, a] += 0.009f * Mathf.SmoothStep(1.70f, 1.90f, k.Leg.From + k.Leg.Step * r);
            for (int i = 0; i < n; i++)
            {
                float leg = _w[i * 7 + WLeg] + _w[i * 7 + WFoot], arm = _w[i * 7 + WArm] + _w[i * 7 + WHand];
                float f = arm > 0.4f || _w[i * 7 + WNeck] + _w[i * 7 + WFace] > 0.4f ? -1f : band - k.P[i].Y;
                float down = s.HideTo > 0f ? -1f : (legEnd - k.LegT[i]) * 0.425f;
                // where the leg's own measure begins, a hand under the crotch's sides
                if (leg > 0.3f) f = Mathf.Min(f, Mathf.Max(down, k.P[i].Y - 0.90f));
                if (!s.Legs && leg > 0.7f) f = -1f;
                c.F[i] = f;
                c.Q[i] = Hung(k, i, 0.003f + 0.003f * loose, c.F[i]);
                if (c.Longer > 0f && c.Over != null && c.Q[i].Y < 0.2f) c.Q[i] = Clear(c.Over, c.Q[i]);
            }
            Emit(k, c);
            under = (float[,])k.Trunk.D.Clone();
            // (nothing of the bottom over its band)
            for (int r = 0; r < k.Trunk.Rows; r++)
                if (k.Trunk.From + k.Trunk.Step * r > band + 0.035f)
                    for (int a = 0; a < Grid.Round; a++) under[r, a] = 0f;
        }
        {
            float loose = Mathf.Max(s.TopLoose, 0.03f), hem = SpineHeight(s.TopFrom);
            var c = new Cut { F = new float[n], Q = new Vector3[n], Colour = Linear(s.Top), Loose = s.TopLoose };
            Drape(k.Trunk, 0.003f + 0.007f * loose, 0.42f / Mathf.Max(loose, 0.25f), 1.40f, 0.9f, under, s.TopLoose > 0.3f ? 0.45f : 9f);
            Drape(k.Arm, 0.003f + 0.006f * loose, 0.10f / Mathf.Max(loose, 0.25f), 0.10f, 0.7f);
            if (s.Cuffed)
                for (int r = 0; r < k.Arm.Rows; r++)
                {
                    // gathered at the wrist
                    float near = Mathf.SmoothStep(1.72f, 1.95f, k.Arm.From + k.Arm.Step * r);
                    for (int a = 0; a < Grid.Round; a++) k.Arm.D[r, a] = Mathf.Lerp(k.Arm.D[r, a], k.Arm.R[r, a] + 0.006f, near);
                }
            // a round hole for the neck, wider on a garment that ends lower; a strapless one is cut straight across
            float open = Mathf.Max(0f, 4f - s.TopTo), radius = 0.076f + open * 0.11f, across = 9f;
            bool sleeveless = s.SleeveTo <= 0.02f;
            if (sleeveless) radius = Mathf.Min(radius, 0.102f);
            if (sleeveless && s.TopTo < 3.3f) (across, radius) = (SpineHeight(s.TopTo) + 0.012f, 0f);
            float drop = Mathf.Min(open * 0.11f, 0.06f);
            for (int i = 0; i < n; i++)
            {
                float arm = _w[i * 7 + WArm] + _w[i * 7 + WHand];
                var p = k.P[i];
                // the hole is a ball round the neck's base, one smooth surface so its edge is one smooth line; deeper in front on a lower garment
                float down = Mathf.Min(p.Y - 1.532f, 0f) * (p.Z > 0f ? 0.092f / (0.092f + drop * Mathf.Min(p.Z / 0.05f, 1f)) : 1f + 1.1f * Mathf.Min(-p.Z / 0.05f, 1f));
                float hole = radius <= 0f ? 1f : new Vector3(p.X, down, p.Z - 0.012f).Length() - radius - 0.008f;
                float trunk = _w[i * 7 + WFace] > 0.4f ? -1f : Mathf.Min(Mathf.Min(p.Y - hem, across - p.Y), hole);
                float f = sleeveless ? arm > 0.75f ? -1f : Mathf.Min(trunk, 0.150f - Mathf.Abs(p.X))
                    : arm > 0.5f ? Mathf.Min((s.SleeveTo - k.ArmT[i]) * 0.26f, hole) : trunk;
                c.F[i] = f;
                c.Q[i] = Hung(k, i, 0.004f + 0.003f * Mathf.Min(loose, 1.5f), c.F[i]);
            }
            Emit(k, c);
        }
    }

    private static Color Linear(Color c)
    {
        var l = c.SrgbToLinear();
        l.A = c.A;
        return l;
    }

    /// <summary>Where the cloth over a vertex lies: off the skin at least <paramref name="off"/> (well inside the garment, where no skin is left to
    /// show, it may cut across a swell), and out to where it hangs from what is above it.</summary>
    private Vector3 Hung(Work k, int i, float off, float inside)
    {
        var p = k.P[i] + k.Nor[i] * off;
        float arm = Mathf.Clamp(_w[i * 7 + WArm] + _w[i * 7 + WHand], 0f, 1f), leg = Mathf.Clamp(_w[i * 7 + WLeg] + _w[i * 7 + WFoot], 0f, 1f);
        float side = _side[i];
        var o = p;
        float under = inside > 0.045f ? off + 0.006f : off * 0.6f;
        float trunk = (1f - arm) * (1f - Mathf.SmoothStep(0.3f, 0.8f, leg) * Mathf.SmoothStep(0.93f, 0.88f, p.Y)) * Mathf.SmoothStep(1.43f, 1.37f, p.Y);
        if (trunk > 0f) o += (Out(k.Trunk, p, p.Y, 1f, under) - p) * trunk;
        if (arm > 0.05f) o += (Out(k.Arm, p, k.ArmT[i], side, under) - p) * arm * Mathf.SmoothStep(0.05f, 0.25f, k.ArmT[i]);
        if (leg > 0.05f) o += (Out(k.Leg, p, k.LegT[i], side, under) - p) * leg * Mathf.SmoothStep(0.93f, 0.86f, p.Y);
        // one trouser leg never reaches into the other
        if (leg > 0.5f && p.Y < 0.86f) o.X = side * Mathf.Max(side * o.X, 0.0035f);
        return o;
    }

    private static Vector3 Out(Grid g, Vector3 p, float at, float side, float under)
    {
        var (c, d, o, f) = AxisAt(g.Of, at, side);
        // (the centre at the point's own place along the axis)
        var v = p - c;
        v -= d * v.Dot(d);
        float x = v.Dot(o), z = v.Dot(f), r = Mathf.Sqrt(x * x + z * z);
        if (r < 1e-4f) return p;
        float row = g.Row(at), a = Mathf.Atan2(z, x);
        float own = Grid.Sample(g.R, row, a), hang = Grid.Sample(g.D, row, a);
        float outer = Mathf.SmoothStep(0.6f, 0.88f, r / Mathf.Max(own, 1e-3f));
        float to = Mathf.Lerp(r, Mathf.Max(r - under, hang), outer);
        return p + v * ((to - r) / r);
    }

    /// <summary>Cuts a garment out of the body at each level: the triangles inside its edge, those across it clipped, its hem turned in.</summary>
    private void Emit(Work k, Cut c, bool hides = true)
    {
        var m = k.M;
        int from = m.P.Count;
        Span<int> start = stackalloc int[3];
        for (int i = 0; i < 3; i++) start[i] = m.Tri[i].Count;
        var map = new int[_n];
        var cuts = new Dictionary<(int, int), int>();
        var turn = new Dictionary<int, (Vector3 Skin, Vector3 In, float F)>();
        Span<int> poly = stackalloc int[4];
        Span<bool> cutAt = stackalloc bool[4];
        for (int lod = k.S.Level; lod < 3; lod++)
        {
            var tri = _tri[lod];
            var into = m.Tri[lod];
            for (int i = 0; i < tri.Length; i += 3)
            {
                int a = tri[i], b = tri[i + 1], d = tri[i + 2];
                bool ia = c.F[a] > 0f, ib = c.F[b] > 0f, id = c.F[d] > 0f;
                if (!ia && !ib && !id) continue;
                if (ia && ib && id)
                {
                    into.Add(Whole(a)); into.Add(Whole(b)); into.Add(Whole(d));
                    continue;
                }
                int count = 0;
                for (int e = 0; e < 3; e++)
                {
                    int u = tri[i + e], v = tri[i + (e + 1) % 3];
                    if (c.F[u] > 0f) { cutAt[count] = false; poly[count++] = Whole(u); }
                    if (c.F[u] > 0f != c.F[v] > 0f) { cutAt[count] = true; poly[count++] = Between(u, v); }
                }
                for (int e = 1; e + 1 < count; e++) { into.Add(poly[0]); into.Add(poly[e]); into.Add(poly[e + 1]); }
                for (int e = 0; e < count; e++)
                {
                    int g = (e + 1) % count;
                    if (cutAt[e] && cutAt[g]) Hem(into, poly[e], poly[g]);
                }
            }
        }
        // normals from the cloth itself: the finest level first, a coarser one's own cuts from its own triangles
        int to = m.P.Count;
        var sum = new Vector3[to - from];
        var done = new bool[to - from];
        for (int lod = k.S.Level; lod < 3; lod++)
        {
            var into = m.Tri[lod];
            Array.Clear(sum);
            for (int i = start[lod]; i < into.Count; i += 3)
            {
                int a = into[i], b = into[i + 1], d = into[i + 2];
                var n = (m.P[d] - m.P[a]).Cross(m.P[b] - m.P[a]);
                sum[a - from] += n; sum[b - from] += n; sum[d - from] += n;
            }
            for (int i = 0; i < sum.Length; i++)
            {
                if (done[i] || sum[i].LengthSquared() < 1e-16f) continue;
                done[i] = true;
                m.Nor[from + i] = sum[i].Normalized();
            }
        }
        if (hides)
            for (int i = 0; i < _n; i++) k.Hidden[i] = Mathf.Max(k.Hidden[i], c.F[i]);

        Vector3 Mark(float f, int v) => c.Kind == RealKind.Shoe ? new Vector3(1f, 0f, 0f)
            : new Vector3(Mathf.Clamp(f, 0f, 1f), c.Loose, _w[v * 7 + WArm] + _w[v * 7 + WHand] > 0.5f ? 1f : _w[v * 7 + WLeg] + _w[v * 7 + WFoot] > 0.5f ? 2f : 0f);

        int Whole(int v)
        {
            int w = _weld[v];
            if (map[w] > 0) return map[w] - 1;
            int at = Labelled(m, m.Add(c.Q[w], k.Nor[w], c.Colour, c.Kind, Mark(c.F[w], w), _bones[w]), w);
            map[w] = at + 1;
            return at;
        }

        int Between(int u, int v)
        {
            u = _weld[u]; v = _weld[v];
            if (c.F[u] <= 0f) (u, v) = (v, u);   // u inside
            if (cuts.TryGetValue((u, v), out int at)) return at;
            float t = Mathf.Clamp(c.F[u] / (c.F[u] - c.F[v]), 0f, 1f);
            // a cut against a vertex the garment does not know (-1) stays by the edge it has
            if (c.F[v] <= -0.99f) t = Mathf.Min(t, 0.5f);
            at = m.Add(c.Q[u].Lerp(c.Q[v], t), k.Nor[u].Lerp(k.Nor[v], t).Normalized(), c.Colour, c.Kind, Mark(0f, u), Bones4.Mix(_bones[u], _bones[v], t));
            turn[at] = (k.P[u].Lerp(k.P[v], t), (c.Q[u] - c.Q[v]).Normalized(), 0f);
            return cuts[(u, v)] = at;
        }

        // the edge a → b of the cloth's last triangle: on past the cut when it is worn longer, then turned in to the skin
        void Hem(List<int> into, int a, int b)
        {
            if (c.Longer > 0f)
            {
                int a1 = Longer(a), b1 = Longer(b);
                into.Add(b); into.Add(a); into.Add(a1); into.Add(b); into.Add(a1); into.Add(b1);
                (a, b) = (a1, b1);
            }
            int a2 = Turned(a), b2 = Turned(b);
            // its own vertices, or the hem's edge would be shaded round
            int a0 = Again(a), b0 = Again(b);
            into.Add(b0); into.Add(a0); into.Add(a2); into.Add(b0); into.Add(a2); into.Add(b2);
        }

        // (trousers: straight down, not along the edge each point was cut on, or they would spread into a fringe; in front only as far as the instep)
        int Longer(int at) => Other(at, 1, (p, q) => Falls(p, c.Longer));

        Vector3 Falls(Vector3 p, float by)
        {
            if (c.Over == null) return p + Vector3.Down * by;
            float side = p.X < 0f ? -1f : 1f;
            var d = new Vector2(p.X * side - _ankle.X, p.Z - _ankle.Z);
            float front = Mathf.SmoothStep(0.2f, 0.95f, d.Y / Mathf.Max(d.Length(), 1e-4f));
            return Clear(c.Over, p + Vector3.Down * (by * (1f - 0.7f * front)));
        }
        int Again(int at) => Other(at, 2, (p, q) => p);
        int Turned(int at) => Other(at, 3, (p, q) => p.Lerp(q.Skin, Mathf.Min(1f, Mathf.Max(c.Thick / Mathf.Max(p.DistanceTo(q.Skin), 1e-4f), 0.9f))) + q.In * 0.006f);

        int Other(int at, int what, Func<Vector3, (Vector3 Skin, Vector3 In, float F), Vector3> place)
        {
            if (cuts.TryGetValue((at, -what), out int o)) return o;
            var q = turn[at];
            var p = m.P[at];
            var to = place(p, q);
            var mark = m.Mark[at];
            o = m.Add(to, -q.In, m.Col[at], c.Kind, new Vector3(mark.X, mark.Y, mark.Z), m.Bones[at]);
            turn[o] = what == 1 ? (q.Skin + (to - p), Vector3.Up, 0f) : q;
            return cuts[(at, -what)] = o;
        }
    }

    private const float ShoeClear = 0.006f, TrouserCut = 1.90f;

    /// <summary>A trouser leg's point brought out over the shoe, or the instep would show through its front.</summary>
    private Vector3 Clear(ShoeMesh shoe, Vector3 p)
    {
        float side = p.X < 0f ? -1f : 1f;
        var d = new Vector2(p.X * side - _ankle.X, p.Z - _ankle.Z);
        float own = d.Length(), to = Mathf.Min(shoe.OutAt(p.Y, d) + ShoeClear, own + 0.045f);
        if (to <= own || own < 1e-4f) return p;
        d *= to / own;
        return new Vector3((_ankle.X + d.X) * side, p.Y, _ankle.Z + d.Y);
    }

    private void Shod(Work k, ShoeMesh shoe)
    {
        var s = k.S;
        var m = k.M;
        var upper = Linear(s.Shoes);
        var sole = Linear(s.Sole);
        // tights go down into the shoe; a sock is the legwear's colour, or a plain one
        bool socks = s.Legwear == null || s.LegwearFrom > 1.5f;
        var sock = Linear(s.Legwear ?? (s.Shoe == "sneaker" ? new Color(0.86f, 0.86f, 0.84f) : new Color(0.15f, 0.15f, 0.17f)));
        int kind = Mathf.Max(Array.IndexOf(ShoeKinds, s.Shoe), 0);
        static int Q(float x) => Mathf.Clamp(Mathf.RoundToInt(Mathf.Sqrt(Mathf.Max(x, 0f)) * 255f), 0, 255);
        // the sole's edge is a line of the shader's, not of the triangles': its colour rides along
        var second = new Vector2(kind, Q(sole.R) << 16 | Q(sole.G) << 8 | Q(sole.B));
        var map = new int[shoe.Pos.Length];
        Array.Fill(map, -1);
        for (int lod = s.Level; lod < 3; lod++)
        {
            var tri = shoe.Tri[lod];
            for (int i = 0; i < tri.Length; i += 3)
            {
                // under trousers a coarse level's sock would only come through them
                if (shoe.Sock[tri[i]] && (!socks || lod > 0 && s.LegTo > 1.7f && s.BootFrom >= 1.85f)) continue;
                for (int e = 0; e < 3; e++)
                {
                    int v = tri[i + e];
                    if (map[v] < 0)
                    {
                        var p = shoe.Pos[v];
                        map[v] = shoe.Sock[v]
                            ? m.Add(p, shoe.Nrm[v].Normalized(), sock, RealKind.Cloth, new Vector3(0.1f, 0f, 2f), shoe.Bones[v])
                            : m.Add(p, shoe.Nrm[v].Normalized(), upper, RealKind.Shoe, new Vector3(shoe.Lum[v], 0f, 1f), shoe.Bones[v], shoe.Foot[v], second);
                    }
                    m.Tri[lod].Add(map[v]);
                }
            }
        }
        float top = socks ? shoe.Top : shoe.Rim;
        for (int i = 0; i < _n; i++)
            if (_w[i * 7 + WLeg] + _w[i * 7 + WFoot] > 0.5f) k.Hidden[i] = Mathf.Max(k.Hidden[i], top - k.P[i].Y);
    }

    /// <summary>The dressed figure's own rings, cut from what was built.</summary>
    private RealForm FormOf(Work k)
    {
        var m = k.M;
        var o = new RealForm();
        var tri = m.Tri[Mathf.Clamp(Mathf.Max(m.First, 1), 0, 2)];
        if (tri.Count == 0) tri = m.Tri[m.First];
        // which part a vertex is most on
        var part = new byte[m.P.Count];
        for (int i = 0; i < part.Length; i++)
        {
            var b = m.Bones[i];
            float arm = 0f, leg = 0f;
            Count(b.A, b.Wa); Count(b.B, b.Wb); Count(b.C, b.Wc); Count(b.D, b.Wd);
            part[i] = (byte)(m.Mark[i].W < -12.5f || b.A == HeadBone && b.Wa > 0.9f ? 0 : arm > 0.6f ? 2 : leg > 0.35f ? 3 : 1);
            void Count(int bone, float w) { if (bone is >= ArmL and < LegL) arm += w; else if (bone is >= LegL and < HeadBone) leg += w; }
        }
        Span<float> ring = stackalloc float[RealForm.Round];
        if (k.S.Body)
        {
            var trunk = Only(tri, v => part[v] is 1 or 3);
            for (int r = 0; r < RealForm.TrunkRings; r++)
            {
                float y = SpineHeight(4f * r / (RealForm.TrunkRings - 1));
                Slice(m.P, trunk, null, new Vector3(0f, y, 0f), Vector3.Up, Vector3.Right, Vector3.Back, ring);
                Keep(o.Trunk, r, ring);
            }
            var arms = Only(tri, v => part[v] == 2 && m.P[v].X > 0f);
            var legs = k.S.Legs ? Only(tri, v => part[v] == 3 && m.P[v].X > 0f) : Only(_tri[1], v => k.P[v].X > 0f && _w[v * 7 + WLeg] > 0.3f);
            Span<float> limb = stackalloc float[RealForm.LimbRound];
            for (int r = 0; r < RealForm.LimbRings; r++)
            {
                float t = 2f * r / (RealForm.LimbRings - 1);
                var (c, d, u, f) = AxisAt(Region.Arm, t, 1f);
                Slice(m.P, arms, null, c, d, u, f, limb);
                Keep(o.Arm, r, limb);
                (c, d, u, f) = AxisAt(Region.Leg, t, 1f);
                Slice(k.S.Legs ? m.P : k.P, legs, null, c, d, u, f, limb);
                Keep(o.Leg, r, limb);
            }
        }
        // the bald head, its ears left out of its rings
        float chin = 9f, crown = 0f;
        var ear = Vector3.Zero;
        for (int i = 0; i < _n; i++)
        {
            if (_w[i * 7 + WFace] < 0.9f || _inner[i]) continue;
            var p = k.P[i];
            if (p.Z > 0.05f) chin = Mathf.Min(chin, p.Y);
            crown = Mathf.Max(crown, p.Y);
            if (p.X > ear.X) ear = p;
        }
        (o.Chin, o.Crown, o.Ear) = (chin - HeadBase, crown - HeadBase, ear - new Vector3(0f, HeadBase, 0f));
        var eyes = _eyeL.Pos[k.S.Build < 2 ? 0 : 1];
        o.Eyes = eyes.Average(p => p.Y) - HeadBase;
        var skull = Only(_tri[1], v => _w[v * 7 + WFace] > 0.3f && !_inner[v]);
        for (int r = 0; r < RealForm.HeadRings; r++)
        {
            float y = HeadBase + Mathf.Lerp(o.Chin, o.Crown - 0.002f, (float)r / (RealForm.HeadRings - 1));
            Slice(k.P, skull, null, new Vector3(0f, y, 0f), Vector3.Up, Vector3.Right, Vector3.Back, ring);
            foreach (int c in stackalloc[] { 0, RealForm.Round / 2 })
            {
                float a = ring[(c + 3) % RealForm.Round], b = ring[(c + RealForm.Round - 3) % RealForm.Round];
                float most = Mathf.Min(a, b) * 0.98f;
                for (int e = -2; e <= 2; e++) { int at = Mathf.PosMod(c + e, RealForm.Round); ring[at] = Mathf.Min(ring[at], Mathf.Max(most, 0.02f)); }
            }
            Keep(o.Head, r, ring);
        }
        return o;

        static void Keep(float[,] t, int row, Span<float> ring) { for (int a = 0; a < ring.Length; a++) t[row, a] = ring[a]; }
    }
}
