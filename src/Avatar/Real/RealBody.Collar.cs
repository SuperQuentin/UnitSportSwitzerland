using Godot;

namespace UnitSport.Avatar.Real;

/// <summary>
/// What a realistic figure's top has round its neck (#309): a polo's folded collar, a jacket's standing one, a hood lying on the back. Laid on
/// the surface the figure already has there, cloth or skin, so it follows every build and every looseness.
/// </summary>
public sealed partial class RealBody
{
    /// <summary>What <see cref="RealSpec.Collar"/> is.</summary>
    public const int NoCollar = 0, FoldedCollar = 1, StandCollar = 2, HoodDown = 3;

    private static void Collar(Work k)
    {
        var (s, m) = (k.S, k.M);
        var colour = s.CollarColour.SrgbToLinear();
        colour.A = 1f;
        // the triangles round the neck, as they stand now
        var near = new List<(Vector3 A, Vector3 B, Vector3 C)>();
        var tri = m.Tri[m.First];
        for (int i = 0; i < tri.Count; i += 3)
        {
            Vector3 a = m.P[tri[i]], b = m.P[tri[i + 1]], c = m.P[tri[i + 2]];
            if (Mathf.Min(a.Y, Mathf.Min(b.Y, c.Y)) < 1.36f || Mathf.Max(a.Y, Mathf.Max(b.Y, c.Y)) > 1.562f) continue;
            if (Mathf.Min(Mathf.Abs(a.X), Mathf.Min(Mathf.Abs(b.X), Mathf.Abs(c.X))) > 0.12f) continue;
            near.Add((a, b, c));
        }
        const int Round = 32;
        // at each angle (a quarter turn is the front): how far out the neck stands (the innermost surface there is under the jaw), and how high a
        // collar goes: over what it lies on, a neck's side high on the shoulder's slope, its back and front lower
        var neck = new float[Round];
        var high = new float[Round];
        for (int r = 0; r < Round; r++)
        {
            float to = 0.075f;
            for (float out_ = 0.048f; out_ < 0.10f; out_ += 0.004f)
                if (Height(r, out_) >= 1.44f) { to = out_ + 0.002f; break; }
            neck[r] = to;
        }
        for (int pass = 0; pass < 2; pass++)
        {
            var was = (float[])neck.Clone();
            for (int r = 0; r < Round; r++) neck[r] = Mathf.Max(was[r], (was[(r + Round - 1) % Round] + was[r] * 2f + was[(r + 1) % Round]) * 0.25f);
        }
        for (int r = 0; r < Round; r++)
        {
            float angle = Mathf.Tau * r / Round;
            high[r] = Rest(angle, neck[r] + 0.014f) + 0.026f;
            // the nape leans in: a collar stands up behind it
            if (Mathf.Sin(angle) < 0f) high[r] = Mathf.Max(high[r], 1.546f);
        }
        for (int pass = 0; pass < 3; pass++)
        {
            var was = (float[])high.Clone();
            for (int r = 0; r < Round; r++) high[r] = (was[(r + Round - 1) % Round] + was[r] * 2f + was[(r + 1) % Round]) * 0.25f;
        }

        for (int lod = s.Level; lod < 3; lod++)
        {
            int round = lod == 0 ? 32 : lod == 1 ? 16 : 10;
            if (s.Collar == HoodDown) Hood(lod, round);
            else Sheet(lod, round);
        }

        void Sheet(int lod, int round)
        {
            bool folded = s.Collar == FoldedCollar;
            // open in front: a polo's points, a jacket's zip
            float gap = folded ? 0.20f : 0.07f;
            var rows = new Vector2[5];
            var g = new ClothMesh(m, lod);
            g.Grid(round, folded ? 4 : 3, (i, j) =>
            {
                float angle = Mathf.Pi / 2f + gap + (Mathf.Tau - gap * 2f) * i / round, front = Mathf.Max(Mathf.Sin(angle), 0f);
                float at = Neck(angle), top = Between(high, angle);
                float low = at + 0.026f + (folded ? 0.008f * front : 0f), rest = Rest(angle, low);
                if (folded)
                {
                    // up the inside, over, down the outside to its edge on the shirt
                    float foot = Rest(angle, at + 0.006f) - 0.004f;
                    rows[0] = new(at + 0.005f, foot); rows[1] = new(at + 0.006f, top); rows[2] = new(at + 0.011f, top + 0.003f);
                    rows[3] = new(at + 0.019f, (top + rest) * 0.5f + 0.004f); rows[4] = new(low, rest + 0.007f);
                }
                else
                {
                    rows[0] = new(at + 0.024f, Rest(angle, at + 0.024f) - 0.004f); rows[1] = new(at + 0.018f, top - 0.008f); rows[2] = new(at + 0.014f, top + 0.006f);
                    rows[3] = new(at + 0.009f, top + 0.002f);
                }
                return Around(angle, rows[j]);
            }, colour, both: true);
        }

        void Hood(int lod, int round)
        {
            int across = lod == 0 ? 10 : lod == 1 ? 7 : 5;
            var g = new ClothMesh(m, lod);
            g.Grid(round, across, (i, j) =>
            {
                float angle = Mathf.Pi / 2f + 0.16f + (Mathf.Tau - 0.32f) * i / round, back = Mathf.SmoothStep(0.5f, -0.9f, Mathf.Sin(angle));
                float at = Neck(angle), thick = Mathf.Lerp(0.010f, 0.030f, back), tall = Mathf.Lerp(0.012f, 0.040f, back);
                // the cloth's own folds in the roll
                thick *= 1f + 0.10f * Mathf.Sin(angle * 7f) * back;
                float centre = at + 0.008f + thick, on = Mathf.Max(Rest(angle, centre + thick * 0.5f) + tall * 0.55f, Mathf.Lerp(0f, 1.505f, Mathf.SmoothStep(0f, -0.3f, Mathf.Sin(angle)))), turn = Mathf.Tau * j / across;
                return Around(angle, new Vector2(centre + thick * Mathf.Cos(turn), on + tall * Mathf.Sin(turn)));
            }, colour, both: false);
        }

        float Neck(float angle) => Between(neck, angle);

        // the surface under a point beside the neck, never under the collar bones
        float Rest(float angle, float out_)
        {
            float t = Mathf.PosMod(angle, Mathf.Tau) / Mathf.Tau * Round;
            int r = (int)t % Round;
            float a = Height(r, out_), b = Height((r + 1) % Round, out_);
            if (a < 0f) a = b;
            if (b < 0f) b = a;
            return Mathf.Clamp(Mathf.Lerp(a, b, t - (int)t), 1.42f, 1.558f);
        }

        float Height(int r, float out_)
        {
            float angle = Mathf.Tau * r / Round, x = Mathf.Cos(angle) * out_, z = Mathf.Sin(angle) * out_, top = -1f;
            foreach (var (a, b, c) in near)
            {
                float d = (b.Z - c.Z) * (a.X - c.X) + (c.X - b.X) * (a.Z - c.Z);
                if (Mathf.Abs(d) < 1e-9f) continue;
                float u = ((b.Z - c.Z) * (x - c.X) + (c.X - b.X) * (z - c.Z)) / d, v = ((c.Z - a.Z) * (x - c.X) + (a.X - c.X) * (z - c.Z)) / d;
                if (u < -0.001f || v < -0.001f || u + v > 1.001f) continue;
                top = Mathf.Max(top, u * a.Y + v * b.Y + (1f - u - v) * c.Y);
            }
            return top;
        }

        static float Between(float[] row, float angle)
        {
            float t = Mathf.PosMod(angle, Mathf.Tau) / Mathf.Tau * row.Length;
            int r = (int)t % row.Length;
            return Mathf.Lerp(row[r], row[(r + 1) % row.Length], t - (int)t);
        }

        static Vector3 Around(float angle, Vector2 at) => new(Mathf.Cos(angle) * at.X, at.Y, Mathf.Sin(angle) * at.X);
    }

    /// <summary>Lays a sheet of cloth into one level of a figure's mesh, on the top of the spine.</summary>
    private readonly struct ClothMesh(RealMesh m, int lod)
    {
        /// <summary>A sheet of (across + 1) × (up + 1) points, rows running outward from the neck: lit from the side <paramref name="at"/>'s rows turn to, seen from both or that one.</summary>
        public void Grid(int across, int up, Func<int, int, Vector3> at, Color colour, bool both)
        {
            int wide = across + 1, count = wide * (up + 1);
            var p = new Vector3[count];
            var n = new Vector3[count];
            for (int j = 0; j <= up; j++)
                for (int i = 0; i <= across; i++) p[j * wide + i] = at(i, j);
            void Add(int a, int b, int c)
            {
                var f = (p[c] - p[a]).Cross(p[b] - p[a]);
                n[a] += f; n[b] += f; n[c] += f;
            }
            for (int j = 0; j < up; j++)
                for (int i = 0; i < across; i++)
                {
                    int a = j * wide + i;
                    Add(a, a + 1, a + wide + 1); Add(a, a + wide + 1, a + wide);
                }
            // out of the sheet's outer side: the last row's outside is away from the neck
            float outward = 0f;
            for (int i = 0; i < count; i++) outward += n[i].Dot(new Vector3(p[i].X, 0f, p[i].Z)) * (i >= wide ? 1f : 0f);
            float sign = outward < 0f ? -1f : 1f;
            int from = m.P.Count;
            for (int i = 0; i < count; i++)
            {
                float sp = Mathf.Clamp(SpineAt(p[i].Y), 0f, 3.95f);
                int st = Mathf.Min((int)(sp * 4f), 15);
                var bones = new Bones4();
                bones.Add(Trunk0 + st, 1f - (sp * 4f - st));
                bones.Add(Trunk0 + st + 1, sp * 4f - st);
                m.Add(p[i], n[i].LengthSquared() > 1e-16f ? n[i].Normalized() * sign : Vector3.Up, colour, RealKind.Cloth, new Vector3(0.2f, 0.4f, 0f), bones);
            }
            var tri = m.Tri[lod];
            void Face(int a, int b, int c)
            {
                (int x, int y) = sign > 0f ? (b, c) : (c, b);
                tri.Add(from + a); tri.Add(from + x); tri.Add(from + y);
                if (both) { tri.Add(from + a); tri.Add(from + y); tri.Add(from + x); }
            }
            for (int j = 0; j < up; j++)
                for (int i = 0; i < across; i++)
                {
                    int a = j * wide + i;
                    Face(a, a + 1, a + wide + 1); Face(a, a + wide + 1, a + wide);
                }
        }
    }
}
