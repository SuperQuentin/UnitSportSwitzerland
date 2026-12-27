using Godot;

namespace UnitSport.Avatar.Real;

/// <summary>
/// The two helmets of the realistic figure (#309): a motorcyclist's full-face one and a cyclist's vented one, smooth shells sized from the
/// head they are on. The other styles draw theirs from boxes and tubes (<c>HumanMeshBuilder.Clothing.cs</c>).
/// </summary>
public sealed partial class RealBody
{
    /// <summary>What <see cref="RealSpec.Helmet"/> is.</summary>
    public const int NoHelmet = 0, CyclingHelmet = 1, FullFaceHelmet = 2;

    /// <summary>A <see cref="RealKind.Shell"/>'s surface: lacquer, a visor, rubber and foam.</summary>
    private const float Lacquer = 0f, Visor = 1f, Dull = 2f;

    private static readonly Color Black = new(0.014f, 0.014f, 0.015f), Smoke = new(0.008f, 0.010f, 0.013f);
    private static readonly (int Round, int Up)[] ShellGrid = [(36, 14), (20, 8), (12, 5)];

    private static void Helmet(Work k)
    {
        var (s, m, form) = (k.S, k.M, k.M.Form);
        var paint = s.HelmetColour.SrgbToLinear();
        paint.A = 1f;
        float wide = 0f, front = 0f, back = 0f;
        for (float y = 0.09f; y < 0.2f; y += 0.01f)
        {
            wide = Mathf.Max(wide, form.HeadAt(y, 0f));
            front = Mathf.Max(front, form.HeadAt(y, Mathf.Pi / 2f));
            back = Mathf.Max(back, form.HeadAt(y, -Mathf.Pi / 2f));
        }
        float mid = (front - back) * 0.5f, deep = (front + back) * 0.5f;
        for (int lod = s.Level; lod < 3; lod++)
        {
            var g = new ShellMesh(m, lod);
            if (s.Helmet == FullFaceHelmet) FullFace(g, form, paint, wide + 0.046f, deep + 0.042f, mid);
            else Cycling(g, form, paint, wide + 0.022f, deep + 0.027f, mid);
        }
    }

    private static void FullFace(ShellMesh g, RealForm form, Color paint, float a, float b, float mid)
    {
        float low = HeadBase + form.Chin - 0.018f, high = HeadBase + form.Crown + 0.036f;
        const float Widest = 0.46f;
        Vector3 At(float t, float angle)
        {
            float c = Mathf.Cos(angle), f = Mathf.Sin(angle);
            float below = Mathf.SmoothStep(0f, Widest, t), over = Mathf.Max(t - Widest, 0f) / (1f - Widest);
            // narrower at the neck, most of all behind; the chin bar stays out in front
            float w = Mathf.Lerp(0.80f, 1f, below), d = Mathf.Lerp(f > 0f ? Mathf.Lerp(0.80f, 0.97f, f) : Mathf.Lerp(0.80f, 0.74f, -f), 1f, below);
            float dome = Mathf.Sqrt(Mathf.Max(1f - Mathf.Pow(over, 2.25f), 0f));
            return new Vector3(a * w * dome * c, Mathf.Lerp(low, high, t), mid + b * d * dome * f);
        }
        var (round, up) = ShellGrid[g.Lod];
        // the rows closer together where the dome closes
        g.Grid(round, up, (u, v) => At(1f - Mathf.Pow(1f - v, 1.5f), u * Mathf.Tau), paint, Lacquer);
        // the rubber edge, and the padding round the neck
        g.Grid(round, 1, (u, v) => At(0f, u * Mathf.Tau) * new Vector3(1f - 0.34f * v, 1f, 1f - 0.34f * v) + new Vector3(0f, 0.012f * v, 0f), Black, Dull, Vector3.Down);
        // the visor in its frame, from temple to temple
        g.Patch(At, 0.575f, 0.165f, 78f, 0.0042f, Black, Dull, 16, 6);
        g.Patch(At, 0.580f, 0.138f, 73f, 0.0072f, Smoke, Visor, 16, 6);
        if (g.Lod == 2) return;
        g.Patch(At, 0.200f, 0.045f, 17f, 0.0026f, Black, Dull, 8, 4);
        g.Patch((t, x) => At(t, x + 0.42f), 0.835f, 0.012f, 9f, 0.0016f, Black, Dull, 6, 2);
        g.Patch((t, x) => At(t, x - 0.42f), 0.835f, 0.012f, 9f, 0.0016f, Black, Dull, 6, 2);
    }

    private static void Cycling(ShellMesh g, RealForm form, Color paint, float a, float b, float mid)
    {
        float rim = HeadBase + form.HeadY(0.170f), high = HeadBase + form.Crown + 0.034f;
        // t: the height over the rim as an angle, 0 to a quarter turn
        Vector3 At(float t, float angle)
        {
            float c = Mathf.Cos(angle), f = Mathf.Sin(angle), e = t * Mathf.Pi / 2f;
            // lower behind than over the brow, and drawn out to the back
            float low = rim + (f > 0f ? 0.008f * f : 0.024f * f) - 0.012f * Mathf.Abs(c), out_ = Mathf.Pow(Mathf.Max(Mathf.Cos(e), 0f), 0.80f);
            return new Vector3(a * out_ * c, Mathf.Lerp(low, high, Mathf.Sin(e)), mid + b * (f < 0f ? 1.10f : 1f) * out_ * f);
        }
        var (round, up) = ShellGrid[g.Lod];
        g.Grid(round, up, (u, v) => At(v, u * Mathf.Tau), paint, Lacquer);
        g.Grid(round, 1, (u, v) => At(0f, u * Mathf.Tau) * new Vector3(1f - 0.22f * v, 1f, 1f - 0.22f * v) + new Vector3(0f, 0.010f * v, 0f), Black, Dull, Vector3.Down);
        // the vents: five lanes from the brow to the back
        (float From, float To)[] cuts = g.Lod == 2 ? [(34f, 146f)] : [(30f, 66f), (74f, 108f), (116f, 148f)];
        foreach (float lane in new[] { 0f, 0.36f, -0.36f, 0.68f, -0.68f })
            foreach (var (from, to) in cuts)
            {
                float half = Mathf.Abs(lane) > 0.5f ? 0.055f : 0.075f;
                g.Grid(3, g.Lod == 0 ? 6 : 3, (u, v) =>
                {
                    float n = Mathf.Sin((v - 0.5f) * Mathf.Pi), edge = Mathf.Sqrt(Mathf.Max(1f - Mathf.Pow(Mathf.Abs(n), 4f), 0f));
                    float x = lane + (u * 2f - 1f) * half * edge, phi = Mathf.DegToRad(Mathf.Lerp(from, to, n * 0.5f + 0.5f)), r = Mathf.Sqrt(1f - x * x);
                    var d = new Vector3(x, Mathf.Sin(phi) * r, Mathf.Cos(phi) * r);
                    var p = At(Mathf.Asin(Mathf.Clamp(d.Y, 0f, 1f)) / (Mathf.Pi / 2f), Mathf.Atan2(d.Z, d.X));
                    return p + d * 0.0016f;
                }, Black, Dull);
            }
        if (g.Lod == 2) return;
        // the straps: in front of the ears, down to the jaw and under the chin
        (float Y, float Angle, float Off)[] strap = [(0.180f, 30f, 0.007f), (0.130f, 32f, 0.007f), (0.080f, 35f, 0.007f), (0.030f, 40f, 0.007f), (0.002f, 50f, 0.007f), (-0.012f, 66f, 0.003f), (-0.022f, 90f, -0.006f)];
        foreach (float side in new[] { 1f, -1f })
            g.Grid(1, strap.Length - 1, (u, v) =>
            {
                var q = strap[Mathf.RoundToInt(v * (strap.Length - 1))];
                float y = q.Y + (v > 0.6f ? (0.5f - u) * 0.010f : 0f), angle = q.Angle + (v > 0.6f ? 0f : (u - 0.5f) * 8f);
                float r = form.HeadAt(Mathf.Max(y, -0.022f), Mathf.DegToRad(side > 0f ? angle : 180f - angle)) + q.Off;
                return new Vector3(side * Mathf.Cos(Mathf.DegToRad(angle)) * r, HeadBase + form.HeadY(y), Mathf.Sin(Mathf.DegToRad(angle)) * r);
            }, Black, Dull, both: true);
    }

    /// <summary>Lays grids of points into one level of a figure's mesh, all on the head's bone.</summary>
    private readonly struct ShellMesh(RealMesh m, int lod)
    {
        public int Lod => lod;

        /// <summary>A sheet through <paramref name="at"/>(u, v), 0 to 1 both ways: faces away from the head's middle, or toward <paramref name="toward"/>.</summary>
        public void Grid(int across, int up, Func<float, float, Vector3> at, Color colour, float surface, Vector3? toward = null, bool both = false)
        {
            const float D = 0.004f;
            int from = m.P.Count;
            var middle = new Vector3(0f, HeadBase + (m.Form.Chin + m.Form.Crown) * 0.5f, 0f);
            for (int j = 0; j <= up; j++)
                for (int i = 0; i <= across; i++)
                {
                    float u = i / (float)across, v = j / (float)up;
                    var p = at(u, v);
                    // a step inward from the edges, where a sheet may close to a point
                    float vv = Mathf.Clamp(v, D * 2f, 1f - D * 2f), uu = Mathf.Clamp(u, D, 1f - D);
                    var n = (at(uu + D, vv) - at(uu - D, vv)).Cross(at(uu, vv + D) - at(uu, vv - D));
                    var away = toward ?? p - middle;
                    n = n.LengthSquared() > 1e-16f ? n.Normalized() : away.Normalized();
                    if (n.Dot(away) < 0f) n = -n;
                    m.Add(p, n, colour, RealKind.Shell, new Vector3(0f, surface, 0f), Bones4.One(HeadBone));
                }
            for (int j = 0; j < up; j++)
                for (int i = 0; i < across; i++)
                {
                    int a = from + j * (across + 1) + i, b = a + 1, c = a + across + 1, d = c + 1;
                    Face(a, b, d, both);
                    Face(a, d, c, both);
                }
        }

        /// <summary>A rounded patch lying on a shell over the front, <paramref name="half"/> of its height and <paramref name="degrees"/> to each side, its rim turned down onto it.</summary>
        public void Patch(Func<float, float, Vector3> shell, float t, float half, float degrees, float lift, Color colour, float surface, int across, int up)
        {
            if (lod > 0) (across, up) = (Mathf.Max(across / 2, 4), Mathf.Max(up / 2, 2));
            float wide = Mathf.DegToRad(degrees);
            Grid(across, up, (u, v) =>
            {
                float x = Mathf.Sin((u - 0.5f) * Mathf.Pi), y = v * 2f - 1f, tall = Mathf.Sqrt(Mathf.Max(1f - Mathf.Pow(Mathf.Abs(x), 5f), 0f));
                float angle = Mathf.Pi / 2f + x * wide, at = t + y * half * tall;
                const float E = 0.01f;
                var n = (shell(at, angle + E) - shell(at, angle - E)).Cross(shell(at + E, angle) - shell(at - E, angle)).Normalized();
                var p = shell(at, angle);
                if (n.Dot(p - new Vector3(0f, p.Y, 0f)) < 0f) n = -n;
                bool rim = u <= 0f || u >= 1f || v <= 0f || v >= 1f;
                return p + n * (rim ? lift * 0.3f : lift);
            }, colour, surface);
        }

        private void Face(int a, int b, int c, bool both)
        {
            var n = (m.P[b] - m.P[a]).Cross(m.P[c] - m.P[a]);
            if (n.LengthSquared() < 1e-14f) return;
            // clockwise seen from outside, as every face here
            bool turn = n.Dot(m.Nor[a] + m.Nor[b] + m.Nor[c]) > 0f;
            var tri = m.Tri[lod];
            tri.Add(a); tri.Add(turn ? c : b); tri.Add(turn ? b : c);
            if (!both) return;
            tri.Add(a); tri.Add(turn ? b : c); tri.Add(turn ? c : b);
        }
    }
}
