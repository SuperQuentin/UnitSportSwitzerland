using Godot;

namespace UnitSport.Avatar;

// The fursuit's species parts (#2178, docs/plans/fursuits.md): ears, muzzle kinds, hair tufts, paws, and the face the paint shader is
// told about. Everything here is rigid on a bone and built once into the skin; nothing is rebuilt per pose.
// Cute first: round, soft, plush, no thin or sharp parts (horns and claws are rounded too).
public static partial class HumanMeshBuilder
{
    // the parts a fur vertex is tagged with beyond FursuitRegion's (the shader's fur_covers reads them): the trunk and neck, an ear's body
    private const FursuitRegion TagTrunk = (FursuitRegion)18, TagEar = (FursuitRegion)19, TagHorn = (FursuitRegion)20;

    /// <summary>Tags what is drawn in the scope as fur of <paramref name="part"/> (the suit's four colours); nothing when the look has no suit.</summary>
    private static MeshScratch.FurScope FurOf(MeshScratch s, BodyLook look, FursuitRegion part) =>
        s.Furring(part, look.Suit, look.Suit != null);

    /// <summary>
    /// A soft shell along a curve: a ring of <paramref name="sides"/> at each of <paramref name="centres"/>, an ellipse of half width x
    /// and half thickness y (<paramref name="radii"/>), its width along <paramref name="across"/> made square to the curve, its thickness
    /// the way the curve and its width are square to. <paramref name="faceDir"/> says which way the thickness's positive side faces
    /// (<paramref name="shift"/> metres of it are added to every centre: a thin dish sitting proud of a shell's face).
    /// </summary>
    private static void FurLoft(MeshScratch s, ReadOnlySpan<Vector3> centres, ReadOnlySpan<Vector2> radii, Vector3 across, Color colour,
        int sides = 10, Vector3 faceDir = default, float shift = 0f)
    {
        int n = centres.Length;
        if (n < 2) return;
        var pool = Rings;
        pool.Begin();
        for (int i = 0; i < n; i++)
        {
            var t = centres[Math.Min(i + 1, n - 1)] - centres[Math.Max(i - 1, 0)];
            t = t.LengthSquared() > 1e-10f ? t.Normalized() : Vector3.Up;
            var a = across - t * across.Dot(t);
            a = a.LengthSquared() > 1e-8f ? a.Normalized() : t.Cross(Mathf.Abs(t.Y) < 0.9f ? Vector3.Up : Vector3.Right).Normalized();
            var d = a.Cross(t);
            if (faceDir != Vector3.Zero && d.Dot(faceDir) < 0f) d = -d;
            var c = centres[i] + d * shift;
            var ring = pool.Ring(sides);
            for (int j = 0; j < sides; j++)
            {
                float ang = Mathf.Tau * j / sides;
                ring[j] = c + a * (Mathf.Cos(ang) * radii[i].X) + d * (Mathf.Sin(ang) * radii[i].Y);
            }
            pool.Sections.Add(ring);
        }
        s.Loft(pool.Sections, pool.Fill(colour), colour);
    }

    /// <summary>A soft ellipsoid (a puffed cheek, a nostril): <paramref name="radii"/> along <paramref name="basis"/>'s axes, its poles on Y.</summary>
    private static void FurBlob(MeshScratch s, Vector3 centre, Vector3 radii, Basis basis, Color colour, int sides = 8)
    {
        ReadOnlySpan<float> lat = [-80f, -55f, -28f, 0f, 28f, 55f, 80f];
        var pool = Rings;
        pool.Begin();
        foreach (float la in lat)
        {
            float cl = Mathf.Cos(Mathf.DegToRad(la)), sl = Mathf.Sin(Mathf.DegToRad(la));
            var ring = pool.Ring(sides);
            for (int j = 0; j < sides; j++)
            {
                float a = Mathf.Tau * j / sides;
                ring[j] = centre + basis * new Vector3(Mathf.Cos(a) * radii.X * cl, sl * radii.Y, Mathf.Sin(a) * radii.Z * cl);
            }
            pool.Sections.Add(ring);
        }
        s.Loft(pool.Sections, pool.Fill(colour), colour);
    }

    /// <summary>One plump lock of fur: <paramref name="length"/> long from <paramref name="root"/> along <paramref name="dir"/>, bent toward <paramref name="bend"/>, round at the tip.</summary>
    private static void FurTuft(MeshScratch s, Vector3 root, Vector3 dir, Vector3 bend, float length, float radius, Color colour, Vector3 across, float thick = 0.75f)
    {
        ReadOnlySpan<float> t = [0f, 0.28f, 0.58f, 0.82f, 1f];
        ReadOnlySpan<float> w = [0.95f, 1f, 0.95f, 0.85f, 0.5f];
        Span<Vector3> c = stackalloc Vector3[5];
        Span<Vector2> r = stackalloc Vector2[5];
        for (int i = 0; i < 5; i++)
        {
            c[i] = root + dir * (length * t[i]) + bend * (length * t[i] * t[i] * 0.5f);
            r[i] = new Vector2(radius * w[i], radius * w[i] * thick);
        }
        FurLoft(s, c, r, across, colour, 8);
    }

    // ---- what the paint shader needs to know of a suit's face (the data texture's last row) ----

    /// <summary>The suit's eye height (m) and half the eyes' spacing, in the figure's rest space, for the eye-patch mask.</summary>
    internal static (float EyeY, float EyeX) FurFace(Fursuit suit)
    {
        var shape = Physique.Of(default(BodyBuild), suit);
        var rig = RestRig;
        var head = new Head(rig, ShoulderLine(rig), shape.Head, shape.Jaw, shape.Dome, shape.Fur);
        var eye = head.Point(0.15f, Mathf.DegToRad(112f), 0f);
        return (eye.Y, Mathf.Abs(eye.X));
    }

    /// <summary>
    /// Where a figure's near-the-viewer eye is, a fursuit's or a human's (#2400), for the phone camera (#2178): in the head bone's own space (author space, the bone's axes
    /// are the head's side, up and front times its length), the way the eye faces, and the face grid's unit (1/16 of the band) in the same space.
    /// <paramref name="right"/> is the figure's right eye. Taken from the rest rig: the bone-local numbers do not depend on its size.
    /// </summary>
    internal static (Vector3 Eye, Vector3 Normal, float Unit) FaceEye(Physique shape, Avatar.Face.FaceGenome face, bool right)
    {
        var rig = RestRig;
        var head = new Head(rig, ShoulderLine(rig), shape.Head, shape.Jaw, shape.Dome, shape.Fur);
        float len = (rig.HeadTop - rig.HeadBase).Length();
        var (u, eyeY) = EyeCell(face);
        // the face band's own rows and spread (Head.Face)
        bool fur = shape.Fur > 0;
        float height = fur ? 0.235f * (1f - eyeY / 16f) : HumanFaceRow(eyeY / 16f);
        float Angle(float k) => Mathf.DegToRad(fur ? Mathf.Lerp(156f, 24f, k) : Mathf.Lerp(145f, 35f, k));
        var p = head.Point(height, Angle(right ? u : 1f - u), 0.010f);
        Vector3 Local(Vector3 v) => new(v.Dot(head.Side), v.Dot(head.UpAxis), v.Dot(head.Fwd));
        var radial = p - head.Centre(height);
        radial -= head.UpAxis * radial.Dot(head.UpAxis);
        float width = (head.Point(height, Angle(0f)) - head.Point(height, Angle(1f))).Length() * 1.06f;
        return (Local(p - rig.HeadBase) / len, Local(radial.Normalized()), width / 16f / len);
    }

    /// <summary>Where the face grid puts an eye: its column as a share of the band's width (the right eye's; the left is 1 - it) and its row of 16.</summary>
    private static (float U, float Row) EyeCell(Avatar.Face.FaceGenome face)
    {
        float spacing = 3.3f + 0.35f * Mathf.Clamp(face.EyeSpacing, 0, 3);
        return ((8f - spacing) / 16f, 6.9f + 0.45f * Mathf.Clamp(face.EyeHeight, 0, 3));
    }

    /// <summary>The height on a human head of the face band's <paramref name="v"/> (0 its top row, 1 its bottom one).</summary>
    private static float HumanFaceRow(float v)
    {
        ReadOnlySpan<float> rows = [0.178f, 0.135f, 0.090f, 0.045f, 0.010f];
        float at = Mathf.Clamp(v, 0f, 1f) * (rows.Length - 1);
        int i = Math.Min((int)at, rows.Length - 2);
        return Mathf.Lerp(rows[i], rows[i + 1], at - i);
    }

    // ---- the head's species parts ----

    private readonly partial struct Head
    {
        private const float Rad = Mathf.Pi / 180f;

        public bool IsFur => _fur > 0;

        /// <summary>A suit's eye on this head, as (profile height, angle); <paramref name="side"/> -1 the figure's right.</summary>
        public (float Height, float Angle) EyeAt(Avatar.Face.FaceGenome face, float side)
        {
            var (u, row) = EyeCell(face);
            return (0.235f * (1f - row / 16f), Mathf.Lerp(156f, 24f, side < 0f ? u : 1f - u) * Rad);
        }

        /// <summary>
        /// The suit's species parts on the head (#2178): the muzzle and its nose, the ears, the hair tufts. Under a hat
        /// (<paramref name="cover"/>) the tufts that would poke through it (a crest, the ahoge) are left out and the ears stay (a hat has ear holes).
        /// </summary>
        public void Species(MeshScratch s, Fursuit suit, HairCover cover)
        {
            FurMuzzle(s, suit);
            FurEars(s, suit, cover);
            FurTufts(s, suit, cover);
        }

        // ---- muzzle ----

        private readonly record struct MuzzleSpec(float Reach, float WidthK, float HeightK, float Shift, float Tip, float Nose);

        // (reach past the face in profile metres, width and height as a share of the head's base, shift down, the tip's share of the width, nose size)
        private static MuzzleSpec MuzzleOf(FursuitMuzzle kind, float baseReach) => kind switch
        {
            FursuitMuzzle.Cat => new(0.036f, 1.15f, 1.10f, 0f, 0.50f, 0.8f),
            FursuitMuzzle.Bunny => new(0.034f, 0.95f, 1.00f, 0f, 0.50f, 0.7f),
            FursuitMuzzle.Dog => new(0.064f, 0.95f, 1.10f, 0f, 0.46f, 1.2f),
            FursuitMuzzle.Fox => new(0.080f, 0.78f, 0.95f, 0f, 0.30f, 0.8f),
            FursuitMuzzle.Wolf => new(0.090f, 0.88f, 1.15f, 0f, 0.38f, 1.1f),
            FursuitMuzzle.Horse => new(0.110f, 0.85f, 1.70f, -0.016f, 0.62f, 0f),
            FursuitMuzzle.Bear => new(0.050f, 1.10f, 1.45f, 0f, 0.58f, 1.5f),
            FursuitMuzzle.Beak => new(0.072f, 1.20f, 0.55f, 0.004f, 0.62f, 0f),
            FursuitMuzzle.Reptile => new(0.085f, 1.00f, 0.95f, 0f, 0.62f, 0f),
            _ => new(baseReach, 1f, 1f, 0f, 0.42f, 1f),
        };

        /// <summary>
        /// A fursuit head's muzzle (#2178): a soft lofted snout in the secondary colour on the lower half of the face, under the eyes
        /// (its root ring is inside the head), of the suit's <see cref="FursuitMuzzle"/> kind: the kemono's button, a cat's or rabbit's
        /// puffy cheeks, a canine's, a bear's, a horse's long one, a rounded beak, a dragon's. The tune's length and width scale it.
        /// A rounded dark nose (the pads colour) on the tip where the kind has one. Rigid on the head bone, built once.
        /// </summary>
        private void FurMuzzle(MeshScratch s, Fursuit suit)
        {
            var kind = suit.Muzzle;
            if (kind == FursuitMuzzle.None) return;
            if (kind == FursuitMuzzle.Marmot) { MarmotMuzzle(s, suit); return; }
            float length = suit.Factor(Fursuit.Tune.MuzzleLength, 0.6f), width = suit.Factor(Fursuit.Tune.MuzzleWidth, 0.5f);
            // (centre height, reach past the face, half width, half height) of the head type's own short muzzle
            var (yc, baseReach, hw, hh) = _fur switch { 1 => (0.094f, 0.032f, 0.050f, 0.026f), 2 => (0.092f, 0.036f, 0.075f, 0.032f), _ => (0.094f, 0.078f, 0.044f, 0.034f) };
            var m = MuzzleOf(kind, baseReach);
            yc += m.Shift;
            float reach = m.Reach * length;
            hw *= m.WidthK * width;
            hh *= m.HeightK;
            var origin = Point(yc, Mathf.Pi / 2f, 0f);
            float tip1 = Mathf.Lerp(0.86f, m.Tip, 0.55f);
            Span<Vector4> stations =   // (forward, width, height, up shift) as fractions of hw, hh and reach
            [
                new(-1.4f, 1.25f, 1.25f, 0f), new(0f, 1.08f, 1.06f, 0f), new(0.35f, 0.97f, 0.97f, 0.03f),
                new(0.65f, 0.86f, 0.86f, 0.06f), new(0.88f, tip1, tip1, 0.09f), new(1f, m.Tip, m.Tip, 0.10f),
            ];
            // a bird's bill is flat
            if (kind == FursuitMuzzle.Beak)
                for (int i = 0; i < stations.Length; i++) stations[i] = stations[i] with { Z = stations[i].Z * Mathf.Lerp(1f, 0.7f, i / 5f) };
            var secondary = suit.Secondary.ToColor();
            var pads = suit.Pads.ToColor();
            var billColour = kind == FursuitMuzzle.Beak ? suit.Accent.ToColor() : secondary;
            var across = new Basis(Vector3.Right, Vector3.Up, Vector3.Back);

            using (s.Furring(FursuitRegion.Muzzle, suit))
            {
                Span<Vector3> centres = stackalloc Vector3[stations.Length];
                Span<Vector2> radii = stackalloc Vector2[stations.Length];
                for (int shell = 0; shell < (kind == FursuitMuzzle.Beak ? 2 : 1); shell++)
                {
                    float scale = shell == 0 ? 1f : 0.8f, down = shell == 0 ? 0f : hh * 1.5f;
                    for (int i = 0; i < stations.Length; i++)
                    {
                        var st = stations[i];
                        centres[i] = origin + Fwd * (st.X * (st.X < 0f ? 0.03f : reach) * K) + UpAxis * ((st.W * hh - down) * K);
                        radii[i] = new Vector2(hw * st.Y * scale * K, hh * st.Z * scale * K);
                    }
                    FurLoft(s, centres, radii, Side, billColour, 10);
                }
                if (kind is FursuitMuzzle.Cat or FursuitMuzzle.Bunny)
                    foreach (float sg in stackalloc[] { -1f, 1f })
                        FurBlob(s, origin + (Side * (sg * hw * 0.78f) + Fwd * (reach * 0.22f) + UpAxis * (-hh * 0.15f)) * K,
                            new Vector3(hw * 0.62f, hh * 0.85f, reach * 0.95f + 0.012f) * K, Basis, secondary);
                if (kind == FursuitMuzzle.Reptile)
                    foreach (float sg in stackalloc[] { -1f, 1f })
                        FurBlob(s, origin + (Side * (sg * hw * 0.34f) + Fwd * (reach * 0.88f) + UpAxis * (hh * 0.62f)) * K,
                            new Vector3(0.011f, 0.009f, 0.012f) * K, Basis, secondary);
            }

            using (s.Furring(FursuitRegion.Pads, suit))
            {
                if (m.Nose > 0f)
                {
                    var tip = origin + (Fwd * (reach * 0.97f) + UpAxis * (hh * 0.32f + (kind is FursuitMuzzle.Fox or FursuitMuzzle.Wolf ? 0.004f : 0f))) * K;
                    // the nose: a small rounded dark bean on the tip's upper half, wider than tall
                    s.RoundedBox(tip, new Vector3(0.030f * (hw / 0.05f) * 0.9f * m.Nose, 0.020f * m.Nose, 0.020f * m.Nose) * K, pads, Basis, 5, 8);
                }
                else
                    // nostrils instead (a horse, a bird, a lizard): two dark dots on the end
                    foreach (float sg in stackalloc[] { -1f, 1f })
                        FurBlob(s, origin + (Fwd * (reach * 0.985f) + Side * (sg * hw * 0.3f) + UpAxis * (hh * (kind == FursuitMuzzle.Horse ? 0.1f : 0.3f))) * K,
                            new Vector3(0.011f, 0.011f, 0.007f) * K, Basis, pads);
            }
        }

        /// <summary>
        /// The marmot's snout (#3123): one soft mound of two merged cheek pads with the nose on top and two front teeth under it, and
        /// fuller cheeks low on the head's sides. It stays under the eyes and over the lowered mouth (<see cref="Face"/>).
        /// </summary>
        private void MarmotMuzzle(MeshScratch s, Fursuit suit)
        {
            float length = suit.Factor(Fursuit.Tune.MuzzleLength, 0.6f), width = suit.Factor(Fursuit.Tune.MuzzleWidth, 0.5f);
            var upright = new Basis(Side, UpAxis, Fwd);
            var secondary = suit.Secondary.ToColor();
            var front = Point(0.062f, Mathf.Pi / 2f, 0f);
            Vector3 side = Side, up = UpAxis, fwd = Fwd;
            float k = K;
            Vector3 At(float x, float y, float z) => front + (side * x + up * (y - 0.062f) + fwd * (z * length)) * k;

            using (s.Furring(FursuitRegion.Head, suit))
                foreach (float sg in stackalloc[] { -1f, 1f })
                    FurBlob(s, Centre(0.046f) + (Side * (sg * 0.108f) + Fwd * 0.020f) * K, new Vector3(0.050f, 0.052f, 0.064f) * K, upright, suit.Main.ToColor(), 14);
            using (s.Furring(FursuitRegion.Muzzle, suit))
            {
                foreach (float sg in stackalloc[] { -1f, 1f })
                    FurBlob(s, At(sg * 0.028f * width, 0.059f, -0.002f), new Vector3(0.042f * width, 0.033f, 0.045f * length) * K, upright, secondary, 14);
                FurBlob(s, At(0f, 0.073f, -0.002f), new Vector3(0.038f * width, 0.032f, 0.043f * length) * K, upright, secondary, 14);
            }
            // two front teeth, the warm orange of a marmot's (untagged: their own colour, never painted)
            foreach (float sg in stackalloc[] { -1f, 1f })
                s.RoundedBox(At(sg * 0.0082f, 0.032f, 0.022f), new Vector3(0.0148f, 0.0200f, 0.0100f) * K, new Color(1f, 0.72f, 0.30f), upright, 4, 8);
            using (s.Furring(FursuitRegion.Pads, suit))
                s.RoundedBox(At(0f, 0.089f, 0.038f), new Vector3(0.034f, 0.021f, 0.018f) * K, suit.Pads.ToColor(), upright, 5, 10);
        }

        // ---- ears ----

        /// <summary>An ear's shape: where it sits, how long and wide, which way it leans, and its outline along its length as (t, width share) pairs.</summary>
        private readonly record struct EarSpec(float Y, float Angle, float Length, float Width, float Thick, float Out, float Back, float Droop, bool Flat, float[] Profile);

        private static readonly float[] EarTri = [0f, 1f, 0.25f, 0.96f, 0.55f, 0.76f, 0.8f, 0.46f, 0.94f, 0.26f, 1f, 0.14f];
        private static readonly float[] EarDome = [0f, 1f, 0.3f, 1f, 0.6f, 0.92f, 0.82f, 0.72f, 0.95f, 0.44f, 1f, 0.2f];
        private static readonly float[] EarOval = [0f, 0.82f, 0.28f, 1.08f, 0.6f, 1.0f, 0.86f, 0.78f, 0.97f, 0.44f, 1f, 0.24f];
        private static readonly float[] EarBlade = [0f, 0.9f, 0.4f, 1f, 0.75f, 0.7f, 0.95f, 0.36f, 1f, 0.2f];
        private static readonly float[] EarHorn = [0f, 1f, 0.35f, 0.78f, 0.7f, 0.5f, 0.92f, 0.3f, 1f, 0.2f];

        private static readonly float[] EarIbex = [0f, 1f, 0.08f, 0.96f, 0.17f, 0.92f, 0.26f, 0.88f, 0.35f, 0.82f, 0.44f, 0.76f, 0.53f, 0.68f, 0.62f, 0.6f, 0.71f, 0.5f, 0.8f, 0.4f, 0.89f, 0.3f, 1f, 0.16f];
        private static readonly float[] EarHook = [0f, 1f, 0.15f, 0.9f, 0.3f, 0.8f, 0.45f, 0.7f, 0.6f, 0.6f, 0.75f, 0.46f, 0.9f, 0.3f, 1f, 0.16f];

        private static EarSpec EarOf(FursuitEars kind) => kind switch
        {
            FursuitEars.Cat => new(0.200f, 38f, 0.115f, 0.075f, 0.030f, 0.34f, -0.05f, 0f, false, EarTri),
            FursuitEars.Fox => new(0.200f, 38f, 0.155f, 0.078f, 0.030f, 0.26f, -0.02f, 0f, false, EarTri),
            FursuitEars.Wolf => new(0.200f, 38f, 0.135f, 0.070f, 0.030f, 0.20f, 0.05f, 0f, false, EarTri),
            FursuitEars.Tall => new(0.200f, 38f, 0.185f, 0.060f, 0.028f, 0.20f, 0.0f, 0f, false, EarTri),
            FursuitEars.Pointed => new(0.200f, 38f, 0.125f, 0.070f, 0.030f, 0.30f, 0f, 0f, false, EarTri),
            FursuitEars.Round => new(0.200f, 38f, 0.070f, 0.075f, 0.032f, 0.52f, 0f, 0f, false, EarDome),
            FursuitEars.Mouse => new(0.200f, 38f, 0.105f, 0.100f, 0.030f, 0.48f, 0f, 0f, false, EarDome),
            FursuitEars.Long => new(0.200f, 38f, 0.250f, 0.052f, 0.026f, 0.12f, 0.02f, 0f, false, EarOval),
            FursuitEars.Floppy => new(0.200f, 38f, 0.190f, 0.062f, 0.026f, 1.05f, 0f, 1.05f, true, EarOval),
            FursuitEars.Horse => new(0.200f, 38f, 0.125f, 0.048f, 0.028f, 0.26f, -0.12f, 0f, false, EarTri),
            FursuitEars.Fin => new(0.145f, 22f, 0.150f, 0.060f, 0.012f, 1.20f, 0.35f, 0f, true, EarBlade),
            FursuitEars.Ibex => new(0.205f, 24f, 0.27f, 0.075f, 0.068f, 0.30f, 0.0f, 0f, false, EarIbex),
            FursuitEars.Hooked => new(0.215f, 34f, 0.105f, 0.034f, 0.034f, 0.12f, 0.0f, 0f, false, EarHook),
            _ => new(0.200f, 38f, 0.095f, 0.030f, 0.030f, 0.30f, 0.30f, 0f, false, EarHorn),   // Horns
        };

        /// <summary>
        /// The suit's ears (#2178): a soft lofted shell on the top sides of the head (the human ear's spot is bare under fur), with an
        /// inner-ear dish on its front (region InnerEars) and a separate tip (EarTips). <c>EarSize</c> scales them, <c>EarTilt</c> leans
        /// them out or in. Round, plush ends whatever the kind (a canine's point is rounded). Horns are plain rounded cones.
        /// </summary>
        private void FurEars(MeshScratch s, Fursuit suit, HairCover cover)
        {
            var kind = suit.Ears;
            if (kind == FursuitEars.None) return;
            if (kind == FursuitEars.Marmot) { MarmotEars(s, suit, cover); return; }
            var e = EarOf(kind);
            // generous by default, most on the kemono's round head
            float size = suit.Factor(Fursuit.Tune.EarSize, 0.5f) * (_fur == 1 ? 1.0f : _fur == 2 ? 0.95f : 0.9f);
            float tilt = (suit.EarTilt - 128) / 128f * 0.6f;
            bool arc = kind is FursuitEars.Ibex or FursuitEars.Hooked;
            bool horns = kind == FursuitEars.Horns || arc;
            var outer = (horns ? suit.Accent : suit.Main).ToColor();
            var inner = suit.Accent.ToColor();
            int n = e.Profile.Length / 2;
            // the tip starts where the outline passes 0.7 of the length (a hard seam: a clean toon edge)
            int tipAt = 1;
            while (tipAt < n - 2 && e.Profile[tipAt * 2] < 0.7f) tipAt++;
            Span<Vector3> centres = stackalloc Vector3[n];
            Span<Vector2> radii = stackalloc Vector2[n];
            foreach (float sg in stackalloc[] { -1f, 1f })
            {
                float ang = sg > 0 ? e.Angle : 180f - e.Angle;
                var root = Point(e.Y, ang * Rad, -0.018f);
                var outward = Point(e.Y, ang * Rad, 0f) - Centre(e.Y);
                outward = (outward - UpAxis * outward.Dot(UpAxis)).Normalized();
                float lean = e.Out + tilt;
                var dir = (UpAxis * Mathf.Cos(lean) + outward * Mathf.Sin(lean) - Fwd * e.Back).Normalized();
                float length = e.Length * size * K, width = e.Width * size * K, thick = e.Thick * size * K;
                for (int i = 0; i < n; i++)
                {
                    float t = e.Profile[i * 2];
                    if (arc)
                    {
                        // a horn swept back along an arc (an ibex's all the way round, a chamois's hooked at the tip), out a little to its side
                        float a = kind == FursuitEars.Ibex ? 1.8f * t + 0.3f : 1.7f * t * t + 0.05f;
                        float r = length / (kind == FursuitEars.Ibex ? 1.9f : 1.3f);
                        centres[i] = root + outward * (length * (kind == FursuitEars.Ibex ? 0.42f : 0.18f) * t) + UpAxis * (r * Mathf.Sin(a)) - Fwd * (r * (1f - Mathf.Cos(a)));
                    }
                    else
                        centres[i] = root + dir * (length * t) - UpAxis * (length * e.Droop * t * t * 0.9f)
                            + (horns ? -Fwd * (length * 0.5f * t * t) : Vector3.Zero);
                    float w = e.Profile[i * 2 + 1];
                    if (arc && i > 0 && i < n - 1 && (i & 1) == 1) w *= kind == FursuitEars.Ibex ? 0.7f : 0.84f;   // the growth rings
                    radii[i] = new Vector2(width * w, thick * (0.55f + 0.45f * w));
                }
                // a hanging ear and a fin are wide along the head's length, thin across it
                var across = e.Flat ? Fwd : Side;
                // a true horn (an ibex's, a chamois's) is its own part, so a head layer's colour does not cover it
                using (s.Furring(arc ? TagHorn : TagEar, suit))
                    FurLoft(s, centres[..(tipAt + 1)], radii[..(tipAt + 1)], across, outer, 10);
                using (s.Furring(arc ? TagHorn : FursuitRegion.EarTips, suit))
                    FurLoft(s, centres[tipAt..], radii[tipAt..], across, outer, 10);
                if (horns || kind == FursuitEars.Fin) continue;
                // the inner ear: a thinner dish over the shell's front (a hanging ear's face toward the head), to just short of the tip
                var face = kind == FursuitEars.Floppy ? -outward : Fwd + outward * 0.2f;
                int top = Math.Max(tipAt - 1, 2);
                Span<Vector3> ic = stackalloc Vector3[top];
                Span<Vector2> ir = stackalloc Vector2[top];
                for (int i = 0; i < top; i++)
                {
                    // a soft teardrop inset: narrower than the shell and rounding off toward the tip, never reaching its edge
                    float u = top > 1 ? i / (float)(top - 1) : 0f;
                    ic[i] = centres[i + 1];
                    ir[i] = new Vector2(radii[i + 1].X * 0.70f * (1f - 0.40f * u * u), radii[i + 1].Y * 0.40f);
                }
                using (s.Furring(FursuitRegion.InnerEars, suit))
                    FurLoft(s, ic, ir, across, inner, 8, face, thick * 0.62f + 0.010f * K);
            }
        }

        /// <summary>
        /// The marmot's (#3123): tiny round ears flat on the sides of the head just above the eyes, under a broad flat crown that stays the top
        /// of the silhouette.
        /// </summary>
        private void MarmotEars(MeshScratch s, Fursuit suit, HairCover cover)
        {
            var upright = new Basis(Side, UpAxis, Fwd);
            if (cover != HairCover.Hat)
                using (s.Furring(FursuitRegion.Head, suit))
                    FurBlob(s, Centre(0.208f) - Fwd * 0.014f * K, new Vector3(0.112f, 0.034f, 0.078f) * K, upright, suit.Main.ToColor(), 14);
            float size = suit.Factor(Fursuit.Tune.EarSize, 0.5f);
            using (s.Furring(FursuitRegion.EarTips, suit))
                foreach (float angle in stackalloc[] { 0f, 180f })
                    FurBlob(s, Point(0.172f, angle * Rad, 0.001f) - Fwd * 0.004f * K, new Vector3(0.013f, 0.026f, 0.024f) * (size * K), upright,
                        suit.Main.ToColor(), 10);
        }

        // ---- tufts ----

        /// <summary>
        /// The suit's hair tufts (#2178), plump rounded locks in the accent colour: the cheek fluff that flares to each side (also on any
        /// suit whose <c>CheekFluff</c> tune is raised), a fringe over the brow, a mohawk crest, a mane down the back of the head and
        /// neck, a mullet. Under a hat the crest and the ahoge are left out (as hair's spikes are).
        /// </summary>
        private void FurTufts(MeshScratch s, Fursuit suit, HairCover cover)
        {
            var kind = suit.Tufts;
            var colour = suit.Accent.ToColor();
            bool hat = cover == HairCover.Hat;
            float cheek = suit.Factor(Fursuit.Tune.CheekFluff, 0.6f);
            bool cheeks = kind == FursuitTufts.Cheeks || suit.CheekFluff >= 144;
            if (kind == FursuitTufts.None && !cheeks) return;
            using var tag = s.Furring(FursuitRegion.HairTufts, suit);

            if (cheeks)
            {
                // three plump locks each side, flaring out and back below the ear, the lowest longest
                ReadOnlySpan<Vector3> at = [new(0.108f, 23f, 0.066f), new(0.080f, 19f, 0.076f), new(0.052f, 16f, 0.064f)];   // (height, angle, length)
                foreach (float sg in stackalloc[] { -1f, 1f })
                    foreach (var tf in at)
                    {
                        float ang = sg > 0 ? tf.Y : 180f - tf.Y;
                        var root = Point(tf.X, ang * Rad, -0.012f);
                        var outward = Point(tf.X, ang * Rad, 0f) - Centre(tf.X);
                        outward = (outward - UpAxis * outward.Dot(UpAxis)).Normalized();
                        var dir = (outward * 0.55f - UpAxis * 0.30f - Fwd * 0.35f).Normalized();
                        FurTuft(s, root, dir, -UpAxis * 0.5f - outward * 0.30f, tf.Z * 0.72f * cheek * K, 0.023f * K, colour, UpAxis, 0.9f);
                    }
            }

            switch (kind)
            {
                case FursuitTufts.Forelock:
                {
                    // a fringe: plump locks from the crown sweeping down over the brow, ending above the eyes, and an ahoge
                    ReadOnlySpan<float> a = [58f, 74f, 90f, 106f, 122f];
                    for (int i = 0; i < a.Length; i++)
                    {
                        var root = Point(0.236f, a[i] * Rad, 0.016f);
                        var dir = (Fwd * 0.55f - UpAxis * 0.9f + Side * ((i - 2) * 0.10f)).Normalized();
                        FurTuft(s, root, dir, Side * 0.35f, 0.075f * K, 0.027f * K, colour, Side);
                    }
                    if (!hat)
                        FurTuft(s, Point(0.246f, 90f * Rad, 0f), (UpAxis * 0.9f + Fwd * 0.3f).Normalized(), Fwd * 0.5f, 0.10f * K, 0.028f * K, colour, Side);
                    break;
                }
                case FursuitTufts.Crest:
                    if (hat) break;
                    // a mohawk: soft tufts along the midline from brow to nape, tallest at the front third
                    for (int i = 0; i < 6; i++)
                    {
                        float f = i / 5f;
                        var root = Point(Mathf.Lerp(0.235f, 0.17f, f), Mathf.Lerp(80f, 285f, f) * Rad, Mathf.Lerp(0.016f, -0.006f, Mathf.Min(f * 3f, 1f)));
                        float tall = 1f - Mathf.Abs(f - 0.4f) * 0.9f;
                        FurTuft(s, root, (UpAxis * 0.85f - Fwd * Mathf.Lerp(-0.3f, 0.6f, f)).Normalized(), -Fwd * 0.3f, 0.10f * tall * K, 0.030f * K, colour, Side);
                    }
                    break;
                case FursuitTufts.Mane:
                    // a mane hanging down the back of the head and neck, and a few locks either side
                    for (int i = 0; i < 7; i++)
                    {
                        var root = Point(Mathf.Lerp(0.235f, 0.01f, i / 6f), 270f * Rad, -0.004f);
                        FurTuft(s, root, (-UpAxis * 0.55f - Fwd * 0.75f).Normalized(), -UpAxis * 0.9f, 0.095f * K, 0.044f * K, colour, Side, 1.1f);
                    }
                    foreach (float sg in stackalloc[] { -1f, 1f })
                        for (int i = 0; i < 3; i++)
                        {
                            var root = Point(0.15f - i * 0.045f, (sg > 0 ? 250f - i * 12f : 290f + i * 12f) * Rad, -0.004f);
                            FurTuft(s, root, (-UpAxis * 0.8f - Fwd * 0.55f + Side * (sg * 0.4f)).Normalized(), -UpAxis * 0.7f, 0.085f * K, 0.034f * K, colour, Side, 1.1f);
                        }
                    break;
                case FursuitTufts.Mullet:
                    // short on top, long at the back and sides
                    if (!hat)
                        for (int i = 0; i < 4; i++)
                            FurTuft(s, Point(0.24f, (60f + i * 40f) * Rad, -0.004f), (UpAxis * 0.8f + Fwd * (0.4f - i * 0.25f)).Normalized(), Fwd * 0.3f,
                                0.06f * K, 0.026f * K, colour, Side);
                    for (int i = 0; i < 7; i++)
                        FurTuft(s, Point(0.15f, (215f + i * 18.3f) * Rad, -0.004f), (-UpAxis * 0.75f - Fwd * 0.45f).Normalized(), -UpAxis * 0.8f,
                            (0.13f + 0.02f * Mathf.Sin(i * 1.7f)) * K, 0.038f * K, colour, Side, 1.1f);
                    break;
            }
        }
    }

    // ---- paws ----

    /// <summary>
    /// A fursuit's paw (#2178) in place of fingers: a fat mitten along the hand, four fat toes (the middle ones longer), a thumb nub and a
    /// pad on the palm side, in the hand's own frame (<see cref="HandFrameOf"/>), so the bone and the grip are the hand's. The
    /// suit's <see cref="FursuitPaws"/> adds small rounded claws, toe beans (pads shown) or turns the toes into one hoof.
    /// </summary>
    private static void Mitten(MeshScratch s, in HandFrame h, Vector3 wrist, Color fur, Fursuit suit, bool left = false)
    {
        float k = h.Scale;
        var (dir, thumbSide, n) = (h.Along, h.Thumb, h.Inward);
        var basis = new Basis(thumbSide, dir, thumbSide.Cross(dir));
        var pad = suit.Pads.ToColor();
        bool hoof = suit.Paws == FursuitPaws.Hooves;
        // a domed palm block, then four fat rounded toes along its far edge (the middle ones longer), a thumb, and the pad on the palm side
        s.RoundedBox(h.Palm + dir * 0.006f * k, new Vector3(0.082f, 0.076f, 0.062f) * k, fur, basis, 4, 8);
        var knuckles = h.Palm + dir * 0.036f * k + n * 0.004f * k;
        ReadOnlySpan<float> toe = [0.044f, 0.054f, 0.054f, 0.042f];
        if (hoof)
        {
            using (s.Furring(FursuitRegion.Pads, suit))
                s.RoundedBox(knuckles + dir * 0.030f * k + n * 0.004f * k, new Vector3(0.074f, 0.056f, 0.058f) * k, pad, basis, 4, 8);
        }
        else
            for (int i = 0; i < 4; i++)
            {
                float across = (1.5f - i) * 0.0215f * k;
                s.RoundedBox(knuckles + thumbSide * across + dir * toe[i] * 0.5f + n * 0.006f * k,
                    new Vector3(0.025f, toe[i] + 0.022f, 0.038f) * k, fur, basis, 4, 8);
            }
        var thumbRoot = wrist + dir * 0.024f * k + thumbSide * 0.046f * k;
        s.RoundedBox(thumbRoot + dir * 0.020f * k, new Vector3(0.032f, 0.052f, 0.036f) * k, fur, basis, 4, 8);
        using (s.Furring(FursuitRegion.Pads, suit))
        {
            bool shown = suit.Paws == FursuitPaws.Bare;
            s.RoundedBox(h.Palm + n * 0.030f * k + dir * 0.008f * k, new Vector3(shown ? 0.054f : 0.046f, shown ? 0.046f : 0.038f, 0.012f) * k, pad, basis, 4, 8);
            if (shown && !hoof)
                // toe beans: a small round pad under each toe
                for (int i = 0; i < 4; i++)
                    s.RoundedBox(knuckles + thumbSide * ((1.5f - i) * 0.0215f * k) + dir * (toe[i] * 0.78f * k) + n * 0.024f * k,
                        new Vector3(0.016f, 0.016f, 0.009f) * k, pad, basis, 4, 8);
        }
        if (suit.Paws == FursuitPaws.Clawed && !hoof)
            using (s.Furring(FursuitRegion.HandsPaws, suit))
            {
                // small rounded claws on the tips of the toes, in the accent colour
                var claw = suit.Accent.ToColor();
                for (int i = 0; i < 4; i++)
                    s.RoundedBox(knuckles + thumbSide * ((1.5f - i) * 0.0215f * k) + dir * ((toe[i] + 0.012f) * k) + n * 0.006f * k,
                        new Vector3(0.015f, 0.024f, 0.016f) * k, claw, basis, 4, 8);
            }
        // the wrist strap (#2178): when the paw comes off for a phone it hangs from the wrist on two bands to a bar across its cuff; closed,
        // it is inside the arm and the paw. Each vertex rides between the hand's bone (the wrist end) and the paw's (the cuff end).
        if (s.Rest is { } rest)
            using (s.Resting(rest with { Part = left ? PartStrapL : PartStrapR }))
            using (s.Furring(FursuitRegion.Pads, suit))
            {
                var strap = suit.Accent.ToColor();
                for (int i = -1; i <= 1; i += 2)
                    s.Box(wrist + dir * (StrapLength * 0.5f) + thumbSide * (i * 0.028f), new Vector3(0.014f, StrapLength, 0.007f), strap, basis);
                s.Box(wrist + dir * StrapLength, new Vector3(0.075f, 0.012f, 0.008f), strap, basis);
            }
    }

    /// <summary>
    /// A fursuit's feetpaw (#2178) in place of a shoe: a rounded, wider paw along ankle to toe in the fur's colour, its sole in the
    /// pads'. Digitigrade: the heel raised and narrowed, so the foot stands on its toes under the padded calf. Lofted from the
    /// same frame as <see cref="Boot"/>, so it skins with the foot bone. The suit's <see cref="FursuitPaws"/> adds claws, toe beans or a hoof.
    /// </summary>
    private static void FeetPaw(MeshScratch s, Vector3 ankle, Vector3 toe, Vector3 sideAxis, BodyLook look, Fursuit suit)
    {
        var f = toe - ankle;
        float len = f.Length();
        if (len < 1e-4f) return;
        f /= len;
        var side = (sideAxis - f * sideAxis.Dot(f)).Normalized();
        var up = f.Cross(side);
        float paw = suit.Factor(Fursuit.Tune.PawSize, 0.35f);
        float k = len / 0.152f * paw * 1.1f;
        float wk = paw * 1.1f;
        bool digi = suit.Legs == FursuitLegs.Digitigrade;
        // (along, bottom, top, half width) in the foot's frame: big, round paws; the standing ground line is the boot's, the heel lifted when digitigrade
        ReadOnlySpan<Vector4> stations = digi
            ?
            [
                new(-0.055f, -0.070f, 0.030f, 0.050f), new(0.000f, -0.074f, 0.056f, 0.066f),
                new(0.075f, -0.084f, 0.054f, 0.078f), new(0.140f, -0.064f, 0.032f, 0.074f), new(0.178f, -0.050f, 0.004f, 0.060f),
            ]
            :
            [
                new(-0.055f, -0.108f, 0.036f, 0.058f), new(0.000f, -0.102f, 0.058f, 0.070f),
                new(0.075f, -0.086f, 0.052f, 0.078f), new(0.140f, -0.064f, 0.032f, 0.074f), new(0.178f, -0.050f, 0.004f, 0.060f),
            ];
        var pool = Rings;
        pool.Begin();
        for (int i = 0; i < stations.Length; i++)
        {
            var st = stations[i];
            float w = st.W * wk, mid = (st.Y + st.Z) * 0.5f, h = (st.Z - st.Y) * 0.5f;
            var c = ankle + f * st.X * k + up * mid;
            // a rounder section than a shoe's: ten points on an ellipse
            var section = pool.Ring(10);
            for (int j = 0; j < 10; j++)
            {
                float a = Mathf.Tau * j / 10f;
                section[j] = c + side * Mathf.Cos(a) * w + up * Mathf.Sin(a) * h;
            }
            pool.Sections.Add(section);
        }
        // the lower points of each ring (angles 180-360 deg, indexes 6-9, and 5) are the sole's
        var colours = pool.Fill(look.Shoes);
        colours[6] = colours[7] = colours[8] = look.Sole;
        s.Loft(pool.Sections, colours, look.Shoes);
        var basis = new Basis(side, up, f);
        float tz = (stations[^1].Y + stations[^1].Z) * 0.5f - 0.006f;
        var pad = suit.Pads.ToColor();
        if (suit.Paws == FursuitPaws.Hooves)
        {
            // one rounded hoof over the front of the paw, in the pads' colour
            using (s.Furring(FursuitRegion.Pads, suit))
                s.RoundedBox(ankle + f * 0.150f * k + up * (tz - 0.004f), new Vector3(0.150f * wk, 0.074f * paw, 0.090f * k), pad, basis, 4, 8);
            return;
        }
        // three fat toes across the front, the middle one furthest
        for (int t = -1; t <= 1; t++)
        {
            var c = ankle + f * (0.182f + (t == 0 ? 0.018f : 0.006f)) * k + side * t * 0.040f * wk + up * (tz + (t == 0 ? 0.004f : 0f));
            s.RoundedBox(c, new Vector3(0.042f * wk, 0.046f * paw, 0.050f * k), look.Shoes, basis, 4, 8);
            if (suit.Paws == FursuitPaws.Bare)
                using (s.Furring(FursuitRegion.Pads, suit))
                    // toe beans: a small round dark pad on each toe's front
                    s.RoundedBox(c + f * 0.024f * k + up * 0.004f, new Vector3(0.024f * wk, 0.020f * paw, 0.014f * k), pad, basis, 4, 8);
            else if (suit.Paws == FursuitPaws.Clawed)
                using (s.Furring(FursuitRegion.Feet, suit))
                    s.RoundedBox(c + f * 0.030f * k, new Vector3(0.016f * wk, 0.016f * paw, 0.022f * k), suit.Accent.ToColor(), basis, 4, 8);
        }
    }
}
