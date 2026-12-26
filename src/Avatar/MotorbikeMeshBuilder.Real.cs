using Godot;
using static UnitSport.Avatar.CycleParts;

namespace UnitSport.Avatar;

/// <summary>
/// The motorbikes of the realistic styles (#2864), from the same <see cref="MotoLook"/> as the low-poly ones: its wheelbase, tyres,
/// rake, seat, grips and pegs stay where they are, so the rider fits. Shells are bent panels with an inside, the rest is turned,
/// bent or lofted (<see cref="CycleParts"/>). The same split: a body, a front end that steers, two wheels.
/// </summary>
public static partial class MotorbikeMeshBuilder
{
    /// <summary>Whether the style worn now has the realistic motorbikes.</summary>
    internal static bool Real => CarMeshBuilder.RealBodies;

    private static readonly Color Led = new(0.86f, 0.88f, 0.90f), RedLens = new(0.55f, 0.03f, 0.03f), AmberLens = new(0.90f, 0.42f, 0.05f), Can = new(0.45f, 0.46f, 0.48f);
    private static readonly Color Clear = new(0.55f, 0.60f, 0.64f, 0.16f), Smoked = new(0.10f, 0.11f, 0.13f, 0.32f);

    /// <summary>A livery's colour as a paint: no lacquer is as pure as a colour picker's, and a black one still shines.</summary>
    private static Color Lacquer(Color c)
    {
        c.ToHsv(out float h, out float s, out float v);
        // a blue is seen darker than its value says
        float blue = Mathf.Clamp(1f - Mathf.Abs(h - 0.63f) / 0.1f, 0f, 1f) * s;
        if (s > 0.35f) c = Color.FromHsv(h, Mathf.Min(s, 0.86f), v * (0.92f - 0.34f * blue));
        else if (v > 0.88f) c = Color.FromHsv(h, s, 0.88f);
        return Mathf.Max(c.R, Mathf.Max(c.G, c.B)) < 0.11f ? new Color(0.108f, 0.108f, 0.115f) : c;
    }

    private static CycleParts Parted() => new(Styles.StyleKit.Applied == Styles.VisualStyle.RealisticHigh);
    private static Vector3 V(float x, float y, float z) => new(x, y, z);

    /// <summary>Upside-down fork legs, as every sporty bike since the nineties; the tourers and the old ones have the stanchions on top.</summary>
    private static bool Inverted(MotoLook k) => k.Style is MotoStyle.Sport or MotoStyle.Naked or MotoStyle.Supermoto && k.FrontTyre.Contains("ZR");

    // ---- shells ----

    /// <summary>One level of a cowl's half: its height, where it starts at the front (z, x) and ends at the back.</summary>
    private readonly record struct Level(float Y, float FrontZ, float FrontX, float BackZ, float BackX);

    /// <summary>
    /// Half a fairing, mirrored: from the top down through its levels, each rounding out from its front edge to its back one.
    /// Lamps, vents and stripes lie on it by place (<see cref="Patch"/>).
    /// </summary>
    private sealed class Cowl(CycleParts b, params Level[] levels)
    {
        public Vector3 At(float t, float s)
        {
            float g = Mathf.Clamp(t, 0f, 1f) * (levels.Length - 1);
            int i = Mathf.Min((int)g, levels.Length - 2);
            float u = g - i;
            Level p = levels[Mathf.Max(i - 1, 0)], q = levels[i], r = levels[i + 1], w = levels[Mathf.Min(i + 2, levels.Length - 1)];
            float I(Func<Level, float> of) => Mathf.CubicInterpolate(of(q), of(r), of(p), of(w), u);
            float round = Mathf.Sqrt(Mathf.Max(1f - Mathf.Pow(1f - Mathf.Clamp(s, 0f, 1f), 2.3f), 0f));
            float x = Mathf.Max(Mathf.Lerp(I(l => l.FrontX), I(l => l.BackX), round), 0f);
            return V(x, I(l => l.Y), Mathf.Lerp(I(l => l.FrontZ), I(l => l.BackZ), s));
        }

        public Vector3 Out(float t, float s)
        {
            var n = (At(t + 0.01f, s) - At(t - 0.01f, s)).Cross(At(t, s + 0.01f) - At(t, s - 0.01f)).Normalized();
            return n.X + n.Z < 0f ? -n : n;
        }

        public void Draw(Func<float, float, Color?> colour, float thick = 0.004f)
        {
            Level a = levels[0], z = levels[^1];
            b.Panel(b.Fine ? 17 : 11, b.Fine ? 13 : 9, (t, s) => At(t, s * s * 0.35f + s * 0.65f), thick, V(0f, (a.Y + z.Y) * 0.5f, Mathf.Min(a.BackZ, z.BackZ)), colour, Plastic);
        }

        /// <summary>A piece lying on the shell, <paramref name="lift"/> proud, its corners rounded by <paramref name="round"/> (0 to 1).</summary>
        public void Patch(float t0, float t1, float s0, float s1, Color colour, float lift = 0.003f, float round = 0.5f, float slant = 0f)
        {
            Vector3 On(float t, float s, float up)
            {
                float a = t * 2f - 1f, c = s * 2f - 1f, e = Mathf.Lerp(1f, Mathf.Sqrt(1f - 0.5f * a * a), round), g = Mathf.Lerp(1f, Mathf.Sqrt(1f - 0.5f * c * c), round);
                float tt = Mathf.Lerp(t0, t1, a * g * 0.5f + 0.5f) + slant * c, ss = Mathf.Lerp(s0, s1, c * e * 0.5f + 0.5f);
                return At(tt, ss) + Out(tt, ss) * up;
            }
            int rows = b.Fine ? 5 : 4, cols = b.Fine ? 7 : 5;
            foreach (float side in new[] { 1f, -1f })
            {
                Vector3 M(Vector3 p) => p with { X = p.X * side };
                var middle = M(On(0.5f, 0.5f, -0.1f));
                b.Sheet(rows, cols, (r, c) => M(On(r / (rows - 1f), c / (cols - 1f), lift)), _ => middle, (_, _) => colour);
                b.Sheet(2, cols, (r, c) => M(On(0f, c / (cols - 1f), r == 0 ? lift : -0.001f)), _ => middle, (_, _) => colour);
                b.Sheet(2, cols, (r, c) => M(On(1f, c / (cols - 1f), r == 0 ? lift : -0.001f)), _ => middle, (_, _) => colour);
                b.Sheet(2, rows, (r, c) => M(On(c / (rows - 1f), 0f, r == 0 ? lift : -0.001f)), _ => middle, (_, _) => colour);
                b.Sheet(2, rows, (r, c) => M(On(c / (rows - 1f), 1f, r == 0 ? lift : -0.001f)), _ => middle, (_, _) => colour);
            }
        }

        /// <summary>A headlamp: its dark bowl, then the lit part inside it.</summary>
        public void Lamp(float t0, float t1, float s0, float s1, float round = 0.7f, float slant = 0f)
        {
            float t = (t1 - t0) * 0.18f, s = (s1 - s0) * 0.12f;
            Patch(t0, t1, s0, s1, Lens, 0.004f, round, slant);
            Patch(t0 + t, t1 - t, s0 + s, s1 - s, Led, 0.006f, round, slant * 0.8f);
        }
    }

    /// <summary>A screen raked back from <paramref name="foot"/>, bent round the rider.</summary>
    private static void Windscreen(CycleParts b, Vector3 foot, float height, float half, float rake, float bend, Color tint) =>
        b.Screen(b.Fine ? 7 : 4, b.Fine ? 11 : 7, (t, s) =>
        {
            float a = s * 2f - 1f, lean = rake * (1f - 0.35f * t), top = 1f - 0.16f * a * a * t;
            return foot + V(a * half * (1f - 0.28f * t * t), Mathf.Cos(lean) * height * t * top - 0.03f * a * a, -Mathf.Sin(lean) * height * t * top - bend * a * a);
        }, tint);

    // ---- body ----

    private static ArrayMesh RealBody(MotoLook k)
    {
        var b = Parted();
        Vector3 rear = k.RearAxle, top = k.TopClamp, seat = k.Seat;
        var low = k.FrontAxle + k.SteerAxis * (k.ForkLength - 0.2f);
        var pivot = V(0, rear.Y + 0.14f, rear.Z + 0.56f);
        Color frame = Lacquer(k.Frame);
        bool adv = k.Style == MotoStyle.Adventure, scooter = k.Style == MotoStyle.Scooter, moto = k.Style == MotoStyle.Supermoto;

        // --- swingarm, its axle, the shock ---
        float arm = Mathf.Max(0.115f, k.RearWidth * 0.5f + 0.044f);
        foreach (float side in new[] { -1f, 1f })
        {
            var from = pivot + V(side * Mathf.Min(arm, 0.125f), 0, 0.01f);
            var to = rear + V(side * arm, 0, 0);
            b.Hull(scooter ? Can : Alloy, new Slice(from, 0.020f, 0.040f, 0.040f, 4f), new Slice(from.Lerp(to, 0.45f) + V(side * 0.004f, 0.012f, 0), 0.017f, 0.034f, 0.030f, 4f), new Slice(to + V(0, 0, 0.05f), 0.014f, 0.024f, 0.024f, 4f), new Slice(to - V(0, 0, 0.025f), 0.013f, 0.022f, 0.022f, 4f));
            b.Lathe(to, V(side, 0, 0), 12, Steel, (0.010f, 0.017f), (0.022f, 0.017f), (0.024f, 0.008f), (0.024f, 0.0005f));
        }
        b.Pipe(pivot + V(-0.13f, 0, 0), pivot + V(0.13f, 0, 0), 0.026f, Plastic, 12);
        b.Pipe(pivot + V(-arm, 0.012f, -0.13f), pivot + V(arm, 0.012f, -0.13f), 0.022f, scooter ? Can : Alloy, 10, caps: false);
        Vector3 shockLow = pivot + V(0, 0.02f, -0.10f), shockTop = pivot + V(0, 0.30f, 0.02f);
        if (!scooter)
        {
            b.Pipe(shockLow, shockTop, 0.017f, Steel, 10);
            b.Spring(shockLow.Lerp(shockTop, 0.18f), shockLow.Lerp(shockTop, 0.86f), 0.034f, 0.0060f, 6, new Color(0.78f, 0.10f, 0.06f));
            b.Lathe(shockLow.Lerp(shockTop, 0.86f), shockTop - shockLow, 14, Dark, (-0.006f, 0.0005f), (-0.006f, 0.041f), (0.004f, 0.041f), (0.012f, 0.026f), (0.05f, 0.026f));
        }

        // --- pegs on their hangers, the levers by the feet ---
        foreach (float side in new[] { -1f, 1f })
        {
            var peg = k.Peg with { X = side * Mathf.Abs(k.Peg.X) };
            b.Pipe(peg - V(side * 0.05f, 0, 0), peg + V(side * 0.045f, 0, 0), 0.0125f, scooter ? Steel : Rubber, 10);
            if (scooter) continue;
            var plate = pivot + V(side * 0.135f, 0.03f, 0.0f);
            b.Pipe(b.Bend(0.05f, plate, peg + V(side * -0.055f, 0.055f, -0.03f), peg + V(side * -0.055f, 0, 0)), t => Mathf.Lerp(0.022f, 0.015f, t), Can, 10, flat: 0.5f, thin: Vector3.Right);
            var tip = peg + V(side * -0.02f, 0.012f, 0.145f);
            b.Pipe(b.Bend(0.03f, peg + V(side * -0.060f, -0.012f, 0.0f), peg + V(side * -0.050f, -0.010f, 0.13f), tip), 0.0065f, Steel, 6);
            b.Pipe(tip - V(side * 0.004f, 0, 0), tip + V(side * 0.030f, 0, 0), 0.0085f, Rubber, 8);
        }

        // --- engine and drive ---
        if (!scooter)
        {
            if (k.EngineShape == MotoEngineShape.VTwin) RealTwin(b, k);
            else RealInline(b, k, k.EngineShape switch { MotoEngineShape.InlineFour => 4, MotoEngineShape.Triple => 3, MotoEngineShape.Single => 1, _ => 2 }, muffler: !adv && !moto);
            float x = ChainX(k);
            var sprocket = pivot + V(x, 0.0f, 0.075f);
            b.Chain(0.0159f, 0.017f, 0.015f, Dark, (new Vector2(sprocket.Z, sprocket.Y), 0.040f, x), (new Vector2(rear.Z, rear.Y), 0.108f, x));
            b.Block(sprocket + V(0.004f, 0, 0.012f), V(0.040f, 0.115f, 0.12f), Plastic);
            // the chain's guard over its upper run
            b.Pipe([rear + V(x, 0.135f, 0.05f), pivot + V(x, 0.075f, -0.05f)], _ => 0.015f, Plastic, 8, flat: 0.5f, thin: Vector3.Up);
            // the side stand, folded
            b.Pipe(b.Bend(0.03f, V(0.13f, 0.27f, 0.02f), V(0.165f, 0.205f, -0.10f), V(0.175f, 0.200f, -0.24f)), 0.0095f, Plastic, 8);
        }

        // --- frame, by what it is ---
        b.Pipe(low - k.SteerAxis * 0.01f, top, 0.036f, frame, 14);
        if (moto)
        {
            foreach (float side in new[] { -1f, 1f })
            {
                float x = side * 0.07f;
                var over = V(x * 1.1f, seat.Y - 0.14f, seat.Z + 0.22f);
                b.Pipe(b.Bend(0.06f, top + V(x * 0.4f, -0.05f, -0.03f), over, pivot + V(x * 1.7f, 0.06f, 0)), 0.0135f, frame, 10);
                b.Pipe(over, V(x * 1.2f, seat.Y - 0.09f, seat.Z - 0.45f), 0.0115f, frame, 8);
                b.Pipe(pivot + V(x * 1.4f, 0.09f, 0f), V(x * 1.2f, seat.Y - 0.10f, seat.Z - 0.38f), 0.0105f, frame, 8);
                b.Pipe(low + V(x * 0.4f, 0, -0.02f), pivot + V(x * 1.7f, -0.06f, 0.06f), 0.0135f, frame, 10);
                b.Pipe(low + V(x * 0.4f, 0.12f, -0.02f), over, 0.0105f, frame, 8);
                b.Pipe(over, low.Lerp(pivot, 0.55f) + V(x * 1.0f, -0.02f, 0.02f), 0.0105f, frame, 8);
            }
        }
        else if (k.Style == MotoStyle.Naked)
            foreach (float side in new[] { -1f, 1f })
            {
                b.Pipe(b.Bend(0.10f, top + V(side * 0.03f, -0.05f, -0.02f), V(side * 0.105f, 0.70f, 0.12f), pivot + V(side * 0.115f, 0.05f, 0.0f)), t => Mathf.Lerp(0.030f, 0.024f, t), frame, 12);
                b.Pipe(V(side * 0.10f, 0.68f, 0.02f), V(side * 0.09f, seat.Y - 0.07f, seat.Z - 0.36f), 0.0125f, frame, 8);
                b.Pipe(pivot + V(side * 0.11f, 0.06f, 0f), V(side * 0.09f, seat.Y - 0.07f, seat.Z - 0.30f), 0.0115f, frame, 8);
            }
        else if (adv)
            foreach (float side in new[] { -1f, 1f })
            {
                b.Pipe(b.Bend(0.12f, low + V(side * 0.04f, 0.06f, -0.03f), V(side * 0.12f, 0.80f, 0.05f), pivot + V(side * 0.12f, 0.03f, 0)), 0.0235f, frame, 10);
                b.Pipe(b.Bend(0.08f, low + V(side * 0.03f, 0, 0), V(side * 0.09f, k.GroundClearance + 0.10f, 0.33f), V(side * 0.10f, k.GroundClearance + 0.03f, 0.10f)), 0.0165f, frame, 10);
            }
        else if (!scooter)
            foreach (float side in new[] { -1f, 1f })
            {
                // twin spars: deep, flat-sided beams round the engine
                var from = low + V(side * 0.045f, 0.09f, -0.03f);
                b.Hull(k.Style == MotoStyle.Sport ? Can : frame, new Slice(from, 0.018f, 0.050f, 0.050f, 4f), new Slice(V(side * 0.135f, 0.72f, 0.12f), 0.018f, 0.060f, 0.055f, 4f), new Slice(V(side * 0.150f, 0.64f, -0.08f), 0.019f, 0.055f, 0.050f, 4f), new Slice(pivot + V(side * 0.140f, 0.04f, 0.0f), 0.020f, 0.050f, 0.070f, 4f));
                b.Pipe(V(side * 0.13f, 0.68f, -0.08f), V(side * 0.09f, seat.Y - 0.07f, seat.Z - 0.36f), 0.0125f, Plastic, 8);
            }

        // --- what fills a real one under the seat: airbox, battery box, the inner mudguard over the wheel ---
        if (!scooter)
        {
            float under = seat.Y - 0.075f, box = moto ? 0.062f : 0.088f;
            b.Hull(Plastic, new Slice(V(0, under - 0.02f, seat.Z + 0.30f), box * 0.8f, 0.07f, 0.12f, 4f), new Slice(V(0, under - 0.02f, seat.Z + 0.10f), box, 0.05f, 0.15f, 4f), new Slice(V(0, under, seat.Z - 0.10f), box, 0.04f, 0.10f, 4f), new Slice(V(0, under + 0.02f, seat.Z - 0.34f), box * 0.85f, 0.03f, 0.035f, 4f));
            b.Mudguard(rear, k.RearRadius + 0.022f, k.RearWidth * 0.5f + 0.004f, 0.030f, 62f, -8f, Plastic);
        }

        // --- bodywork ---
        switch (k.Style)
        {
            case MotoStyle.Sport: RealSport(b, k); break;
            case MotoStyle.Adventure: RealAdventure(b, k, pivot); break;
            case MotoStyle.Scooter: RealScooter(b, k); break;
            case MotoStyle.Supermoto: RealSupermoto(b, k); break;
            case MotoStyle.SportTouring: RealTouring(b, k); break;
            default: RealNaked(b, k); break;
        }
        return b.M.Build();
    }

    private static float ChainX(MotoLook k) => k.RearWidth * 0.5f + 0.014f;

    // ---- engines ----

    /// <summary>The crankcase with its two round covers, the clutch's on the right.</summary>
    private static void Case(CycleParts b, Vector3 crank, float width, float high, float length)
    {
        b.Hull(Can, new Slice(crank + V(0, 0.01f, length * 0.46f), width * 0.44f, high * 0.36f, high * 0.40f, 4f), new Slice(crank + V(0, 0.005f, length * 0.2f), width * 0.5f, high * 0.5f, high * 0.5f, 4.5f),
            new Slice(crank + V(0, 0.01f, -length * 0.2f), width * 0.5f, high * 0.48f, high * 0.46f, 4.5f), new Slice(crank + V(0, 0.02f, -length * 0.46f), width * 0.44f, high * 0.36f, high * 0.36f, 4f));
        foreach (float side in new[] { -1f, 1f })
        {
            var at = crank + V(side * width * 0.5f, side < 0 ? -0.004f : 0.004f, side < 0 ? -0.06f : 0.07f);
            float r = side < 0 ? 0.083f : 0.072f;
            b.Lathe(at, V(side, 0, 0), 24, i => i < 3 ? Dark : Plastic, (-0.02f, r + 0.006f), (0.008f, r + 0.006f), (0.012f, r), (0.026f, r * 0.94f), (0.034f, r * 0.72f), (0.034f, 0.0005f));
            for (int i = 0; b.Fine && i < 6; i++)
                b.Lathe(at + Way(i / 6f) * (r + 0.001f), V(side, 0, 0), 6, Steel, (0.006f, 0.0045f), (0.016f, 0.0045f), (0.016f, 0.0003f));
        }
        b.Lathe(crank + V(-width * 0.42f, -high * 0.30f, length * 0.50f), Vector3.Back, 14, Plastic, (0f, 0.034f), (0.055f, 0.034f), (0.062f, 0.028f), (0.062f, 0.0005f));   // the oil filter
    }

    private static void RealInline(CycleParts b, MotoLook k, int cylinders, bool muffler)
    {
        float width = Mathf.Max(cylinders * 0.095f, 0.17f), wide = Mathf.Min(width + 0.02f, 0.36f);
        var crank = V(0, 0.38f, 0.1f);
        Case(b, crank, wide, 0.21f, 0.40f);
        var tilt = new Basis(Vector3.Right, 0.5f);
        var block = crank + V(0, 0.17f, 0.085f);
        b.Block(block, V(width, 0.13f, 0.16f), Can, tilt, 0.12f);
        for (int i = 0; b.Fine && i < 4; i++) b.Block(block + tilt * V(0, -0.045f + i * 0.026f, 0), V(width + 0.014f, 0.006f, 0.172f), Dark, tilt, 0.3f);
        b.Block(block + tilt * V(0, 0.095f, 0), V(width + 0.006f, 0.066f, 0.17f), Can, tilt, 0.2f);
        b.Block(block + tilt * V(0, 0.142f, 0), V(width - 0.004f, 0.034f, 0.15f), Dark, tilt, 0.45f);
        Radiator(b, V(0, 0.52f, 0.425f), k.Style == MotoStyle.Sport ? 0.29f : 0.36f, 0.27f, 0.25f);
        // headers out of the ports, down the front and back under the case into one
        var into = V(-0.02f, 0.165f, 0.04f);
        for (int i = 0; i < cylinders; i++)
        {
            float x = (i - (cylinders - 1) * 0.5f) * 0.088f;
            var port = V(x, 0.505f, 0.265f);
            if (muffler) b.Pipe(b.Bend(0.09f, port, V(x, 0.46f, 0.375f), V(x * 0.8f, 0.20f, 0.345f), V(into.X + x * 0.25f, into.Y, into.Z)), 0.0195f, Steel, 10, caps: false);
            else b.Pipe(b.Bend(0.08f, port, V(x, 0.46f, 0.36f), V(x * 0.5f, 0.31f, 0.345f), V(-0.10f, 0.30f, 0.18f), V(-0.135f, 0.32f, -0.05f)), 0.0195f, Steel, 10, caps: false);
        }
        if (!muffler) return;
        b.Pipe(into, V(-0.05f, 0.165f, -0.06f), 0.030f, 0.034f, Steel, 12, caps: false);
        Silencer(b, V(-0.06f, 0.170f, -0.06f), V(-0.165f, 0.255f, -0.36f), 0.050f, 0.062f);
    }

    /// <summary>A silencer from its cone to its end cap, the bore dark.</summary>
    private static void Silencer(CycleParts b, Vector3 from, Vector3 to, float r0, float r1, Color? body = null)
    {
        float l = from.DistanceTo(to);
        b.Lathe(from, to - from, 22, i => i < 2 ? Steel : i < 4 ? body ?? Can : i < 7 ? Plastic : Rubber, (-0.05f, 0.022f), (0f, r0), (0.012f, r0), (l * 0.5f, (r0 + r1) * 0.5f), (l - 0.03f, r1), (l - 0.012f, r1 * 0.98f), (l, r1 * 0.80f), (l, r1 * 0.46f), (l - 0.05f, r1 * 0.44f), (l - 0.05f, 0.0005f));
    }

    private static void Radiator(CycleParts b, Vector3 at, float width, float height, float lean, float turn = 0f)
    {
        var q = new Basis(Vector3.Up, turn) * new Basis(Vector3.Right, lean);
        b.Block(at, V(width, height, 0.030f), Plastic, q, 0.3f);
        // the core's fins, its header tanks at the sides
        int fins = b.Fine ? 11 : 5;
        for (int i = 0; i < fins; i++)
            b.Pipe(at + q * V(-width * 0.43f, height * ((i + 0.5f) / fins - 0.5f) * 0.92f, 0.0155f), at + q * V(width * 0.43f, height * ((i + 0.5f) / fins - 0.5f) * 0.92f, 0.0155f), 0.0035f, Dark, 4, caps: false);
        foreach (float x in new[] { -0.5f, 0.5f }) b.Pipe(at + q * V(x * width, -height * 0.48f, 0), at + q * V(x * width, height * 0.48f, 0), 0.019f, Dark, 10);
    }

    private static void RealTwin(CycleParts b, MotoLook k)
    {
        bool adv = k.Style == MotoStyle.Adventure;
        var crank = V(0, adv ? k.GroundClearance + 0.2f : 0.36f, 0.02f);
        Case(b, crank, 0.29f, 0.24f, 0.38f);
        float v = Mathf.DegToRad(k.VAngleDeg), e = k.VAngleDeg >= 89f ? 0.37f : Mathf.Pi / 2f - v / 2f - 0.1f;
        for (int c = 0; c < 2; c++)
        {
            float a = e + c * v;
            var way = V(0, Mathf.Sin(a), Mathf.Cos(a));
            var q = new Basis(Vector3.Right, Mathf.Pi / 2f - a);
            var at = crank + way * 0.20f;
            b.Lathe(crank, way, 22, Can, (0.08f, 0.066f), (0.30f, 0.064f));
            for (int i = 0; i < (b.Fine ? 6 : 3); i++) b.Block(at + way * (b.Fine ? -0.055f + i * 0.021f : -0.05f + i * 0.045f), V(0.158f, 0.006f, 0.158f), Dark, q, 0.4f);
            b.Block(crank + way * 0.315f, V(0.19f, 0.085f, 0.155f), Can, q, 0.25f);
            b.Block(crank + way * 0.368f, V(0.165f, 0.036f, 0.13f), Dark, q, 0.45f);
            foreach (float side in new[] { -1f, 1f }) b.Lathe(crank + way * 0.335f, V(side, 0, 0), 14, Dark, (0.09f, 0.034f), (0.102f, 0.034f), (0.106f, 0.028f), (0.106f, 0.0005f));
        }
        if (adv) { Radiator(b, V(0, 0.62f, 0.40f), 0.32f, 0.24f, 0.25f); return; }
        Radiator(b, V(0, 0.56f, 0.43f), 0.32f, 0.22f, 0.25f);
        var front = crank + V(0, Mathf.Sin(e), Mathf.Cos(e)) * 0.31f;
        b.Pipe(b.Bend(0.07f, front + V(0, -0.06f, 0.01f), front + V(-0.02f, -0.17f, 0.02f), V(-0.04f, 0.185f, 0.16f), V(-0.06f, 0.185f, -0.08f)), 0.022f, Steel, 12, caps: false);
        b.Pipe(b.Bend(0.08f, crank + V(-0.03f, 0.27f, -0.13f), crank + V(-0.13f, 0.16f, -0.21f), V(-0.12f, 0.20f, -0.16f), V(-0.07f, 0.190f, -0.06f)), 0.021f, Steel, 10, caps: false);
        Silencer(b, V(-0.08f, 0.195f, -0.12f), V(-0.175f, 0.33f, -0.46f), 0.050f, 0.060f, Dark);
    }

    // ---- what they all carry ----

    /// <summary>A tank: a hull from the steering head to the seat, its filler on top.</summary>
    private static void Tank(CycleParts b, Func<float, float, Color> colour, Vector3 front, Vector3 back, float half, float up, float down, float waist)
    {
        Vector3 At(float t) => front.Lerp(back, t);
        b.Hull(colour, new Slice(At(-0.05f), half * 0.62f, up * 0.55f, down * 0.7f, 2.6f), new Slice(At(0.18f), half * 0.94f, up * 0.95f, down, 2.7f), new Slice(At(0.42f), half, up, down, 2.7f),
            new Slice(At(0.72f), Mathf.Lerp(half, waist, 0.62f), up * 0.78f, down * 0.9f, 2.6f), new Slice(At(1f), waist, up * 0.42f, down * 0.7f, 2.6f));
        var normal = (back - front).Cross(Vector3.Right).Normalized();
        if (normal.Y < 0f) normal = -normal;
        b.Lathe(At(0.34f) + normal * (up * 0.985f), normal, 18, Steel, (-0.004f, 0.036f), (0.004f, 0.036f), (0.006f, 0.031f), (0.005f, 0.0005f));
    }

    /// <summary>A pad: flat on top at <paramref name="y"/>, its sides rolled under.</summary>
    private static void Pad(CycleParts b, float y, float front, float back, float halfFront, float halfBack, float thick, Color colour, float dip = 0f)
    {
        float up = thick * 0.45f, down = thick * 0.55f;
        Slice S(float t, float half, float lift) => new(V(0, y - up + lift, Mathf.Lerp(front, back, t)), half, up, down, 3.6f);
        b.Hull(colour, S(0.03f, halfFront * 0.8f, 0.006f), S(0.3f, Mathf.Lerp(halfFront, halfBack, 0.45f), 0f), S(0.7f, halfBack, 0f), S(0.97f, halfBack * 0.88f, dip));
    }

    private static Color Leather(Color c) => Mathf.Max(c.R, Mathf.Max(c.G, c.B)) < 0.13f ? Rubber : Lacquer(c);

    /// <summary>The tail's red lamp, the plate under it on its hanger with a lamp and a reflector, two indicators on stalks.</summary>
    private static void Rear(CycleParts b, MotoLook k, Vector3 lamp, float halfLamp, Vector3 plate, Vector3 hang)
    {
        b.Hull(RedLens, new Slice(lamp + V(-halfLamp, 0, 0.012f), 0.010f, 0.012f, 0.012f), new Slice(lamp, 0.014f, 0.017f, 0.016f), new Slice(lamp + V(halfLamp, 0, 0.012f), 0.010f, 0.012f, 0.012f));
        var q = new Basis(Vector3.Right, 0.42f);
        b.Pipe(b.Bend(0.06f, hang, hang.Lerp(plate, 0.6f) + V(0, 0.02f, 0.03f), plate + q * V(0, 0.05f, 0.012f)), t => 0.022f, Plastic, 10, flat: 1.6f, thin: Vector3.Right);
        b.Block(plate + q * V(0, 0, 0.004f), V(0.190f, 0.150f, 0.005f), Plastic, q, 0.3f);
        b.Block(plate, V(0.180f, 0.140f, 0.004f), new Color(0.86f, 0.86f, 0.84f), q, 0.3f);
        // a Swiss motorcycle plate has two rows: the canton, then the number; its number is the bike's own
        int number = 10000 + (int)((uint)HashCodeOf(k) % 89999);
        (Vector3, Vector3) On(float x, float y, float row, float high) => (plate + q * V(-x * high, y * high + row, -0.0024f), q * V(0, 0, -1f));
        b.Letter("VD", (x, y) => On(x, y, 0.036f, 0.044f), Rubber);
        b.Letter(number.ToString(System.Globalization.CultureInfo.InvariantCulture), (x, y) => On(x, y, -0.030f, 0.044f), Rubber);
        b.Block(plate + q * V(0, -0.088f, 0.002f), V(0.080f, 0.024f, 0.006f), RedLens, q, 0.3f);
        b.Block(plate + q * V(0, 0.084f, -0.012f), V(0.050f, 0.014f, 0.030f), Plastic, q, 0.3f);
        foreach (float side in new[] { -1f, 1f })
        {
            var at = plate + q * V(side * 0.150f, 0.070f, 0f);
            b.Pipe(plate + q * V(side * 0.02f, 0.066f, 0.01f), at, 0.0055f, Plastic, 6, caps: false);
            Blinker(b, at, -1f);
        }
    }

    // the same in every run, unlike a record's own hash
    private static int HashCodeOf(MotoLook k) => (int)(k.Wheelbase * 7919f + k.Seat.Y * 104729f + k.Paint.R * 1299709f + k.Paint.B * 15485863f + (int)k.Style * 7001f + k.Trail * 32452843f);

    private static void Blinker(CycleParts b, Vector3 at, float facing) =>
        b.Hull((t, _) => t < 0.35f ? AmberLens : Plastic, new Slice(at + V(0, 0, facing * 0.016f), 0.017f, 0.012f, 0.012f), new Slice(at, 0.019f, 0.014f, 0.014f), new Slice(at - V(0, 0, facing * 0.024f), 0.009f, 0.008f, 0.008f));

    private static void Mirror(CycleParts b, Vector3 foot, Vector3 at, float side)
    {
        b.Pipe(b.Bend(0.05f, foot, foot.Lerp(at, 0.6f) + V(0, 0.02f, 0), at), 0.0060f, Plastic, 8);
        b.Hull(Plastic, new Slice(at + V(-side * 0.045f, -0.002f, 0.004f), 0.010f, 0.022f, 0.022f), new Slice(at + V(side * 0.010f, 0.004f, 0.010f), 0.017f, 0.032f, 0.030f, 3f), new Slice(at + V(side * 0.062f, 0.002f, 0.002f), 0.010f, 0.022f, 0.022f));
        // its glass, toward the rider
        b.Block(at + V(side * 0.010f, 0.003f, -0.0065f), V(0.105f, 0.046f, 0.004f), Polished, new Basis(Vector3.Up, side * 0.12f), 0.45f);
    }

    /// <summary>The dash behind a screen.</summary>
    private static void Dash(CycleParts b, Vector3 at, float half)
    {
        var q = new Basis(Vector3.Right, -0.75f);
        b.Block(at, V(half * 2f, 0.085f, 0.028f), Plastic, q, 0.35f);
        b.Block(at + q * V(0, 0, -0.0140f), V(half * 1.7f, 0.064f, 0.004f), Lens, q, 0.3f);
    }

    // ---- the six bodies ----

    private static void RealSport(CycleParts b, MotoLook k)
    {
        Color paint = Lacquer(k.Paint), trim = Lacquer(k.Trim);
        Vector3 top = k.TopClamp, seat = k.Seat;
        Tank(b, (t, a) => t > 0.9f ? Plastic : paint, top + V(0, -0.055f, -0.10f), V(0, seat.Y + 0.02f, seat.Z + 0.20f), 0.165f, 0.135f, 0.12f, 0.095f);
        Pad(b, seat.Y, seat.Z + 0.19f, seat.Z - 0.18f, 0.085f, 0.135f, 0.055f, Leather(k.SeatColor), 0.02f);
        // the tail: up to a point, a pillion's pad let into it
        var tip = V(0, seat.Y + 0.135f, seat.Z - 0.60f);
        b.Hull((t, a) => t is > 0.42f and < 0.70f && (a < 0.13f || a > 0.87f) ? Leather(k.SeatColor) : a is > 0.36f and < 0.64f ? Plastic : paint,
            new Slice(V(0, seat.Y - 0.055f, seat.Z + 0.02f), 0.100f, 0.030f, 0.060f, 2.8f), new Slice(V(0, seat.Y + 0.015f, seat.Z - 0.22f), 0.122f, 0.045f, 0.085f, 2.8f), new Slice(V(0, seat.Y + 0.09f, seat.Z - 0.42f), 0.080f, 0.040f, 0.045f, 2.6f), new Slice(tip, 0.036f, 0.018f, 0.022f, 2.4f));
        Rear(b, k, tip + V(0, -0.018f, -0.012f), 0.036f, V(0, seat.Y - 0.13f, seat.Z - 0.70f), V(0, seat.Y + 0.02f, seat.Z - 0.42f));

        float wheel = k.FrontAxle.Z - k.FrontRadius, nose = k.FrontAxle.Z + 0.015f;
        var cowl = new Cowl(b, new Level(top.Y + 0.025f, nose - 0.13f, 0.0f, top.Z - 0.03f, 0.165f), new Level(top.Y - 0.055f, nose - 0.02f, 0.0f, top.Z - 0.10f, 0.215f), new Level(top.Y - 0.135f, nose, 0.0f, top.Z - 0.17f, 0.240f),
            new Level(top.Y - 0.225f, nose - 0.10f, 0.055f, top.Z - 0.26f, 0.250f), new Level(top.Y - 0.345f, wheel + 0.04f, 0.165f, top.Z - 0.37f, 0.240f), new Level(0.40f, wheel - 0.015f, 0.170f, top.Z - 0.46f, 0.225f), new Level(0.27f, wheel - 0.06f, 0.150f, top.Z - 0.52f, 0.185f), new Level(0.185f, wheel - 0.12f, 0.085f, top.Z - 0.55f, 0.100f));
        cowl.Draw((t, s) => t > 0.80f ? trim : paint);
        // the ram-air mouth, the lamps under the brow, a vent and the letters' stripe on the flank
        cowl.Patch(0.24f, 0.34f, 0.02f, 0.16f, Plastic, 0.002f, 0.4f);
        cowl.Lamp(0.17f, 0.235f, 0.16f, 0.46f, 0.6f, 0.012f);
        cowl.Patch(0.53f, 0.60f, 0.35f, 0.80f, Plastic, 0.002f, 0.6f, 0.02f);
        cowl.Patch(0.63f, 0.665f, 0.12f, 0.90f, trim, 0.0015f, 0.1f, 0.03f);
        b.Hull(trim, new Slice(V(0, 0.185f, wheel - 0.10f), 0.080f, 0.035f, 0.030f, 3f), new Slice(V(0, 0.170f, wheel - 0.25f), 0.110f, 0.040f, 0.035f, 3.4f), new Slice(V(0, 0.165f, top.Z - 0.52f), 0.095f, 0.036f, 0.030f, 3f));
        Windscreen(b, V(0, top.Y + 0.018f, nose - 0.135f), 0.25f, 0.150f, 0.98f, 0.10f, Smoked);
        Dash(b, V(0, top.Y + 0.035f, top.Z + 0.10f), 0.075f);
        foreach (float side in new[] { -1f, 1f }) Mirror(b, V(side * 0.13f, top.Y + 0.02f, top.Z + 0.09f), V(side * 0.275f, top.Y + 0.085f, top.Z + 0.07f), side);
    }

    private static void RealNaked(CycleParts b, MotoLook k)
    {
        Color paint = Lacquer(k.Paint), trim = Lacquer(k.Trim);
        Vector3 top = k.TopClamp, seat = k.Seat;
        Tank(b, (_, a) => a is > 0.40f and < 0.60f ? Plastic : paint, top + V(0, -0.055f, -0.10f), V(0, seat.Y + 0.045f, seat.Z + 0.19f), 0.175f, 0.145f, 0.13f, 0.100f);
        // shrouds from the radiator back under the tank; a Monster has none
        if (k.EngineShape != MotoEngineShape.VTwin)
        {
        var shroud = new Cowl(b, new Level(top.Y - 0.11f, top.Z + 0.03f, 0.105f, top.Z - 0.34f, 0.160f), new Level(top.Y - 0.17f, top.Z + 0.10f, 0.150f, top.Z - 0.30f, 0.186f), new Level(top.Y - 0.24f, top.Z + 0.07f, 0.172f, top.Z - 0.17f, 0.190f), new Level(top.Y - 0.31f, top.Z - 0.01f, 0.165f, top.Z - 0.06f, 0.172f));
        shroud.Draw((t, _) => t > 0.72f ? trim : paint);
        shroud.Patch(0.42f, 0.62f, 0.10f, 0.50f, Plastic, 0.002f, 0.6f, 0.05f);
        }
        Pad(b, seat.Y, seat.Z + 0.20f, seat.Z - 0.20f, 0.085f, 0.140f, 0.065f, Leather(k.SeatColor), 0.015f);
        Pad(b, seat.Y + 0.055f, seat.Z - 0.17f, seat.Z - 0.44f, 0.115f, 0.080f, 0.050f, Leather(k.SeatColor));
        var end = V(0, seat.Y + 0.025f, seat.Z - 0.50f);
        b.Hull((_, a) => a is > 0.34f and < 0.66f ? Plastic : paint, new Slice(V(0, seat.Y - 0.045f, seat.Z - 0.10f), 0.125f, 0.030f, 0.050f, 2.8f), new Slice(V(0, seat.Y - 0.015f, seat.Z - 0.30f), 0.105f, 0.040f, 0.050f, 2.8f), new Slice(end, 0.055f, 0.026f, 0.028f, 2.6f));
        Rear(b, k, end + V(0, 0f, -0.020f), 0.042f, V(0, k.RearAxle.Y + k.RearRadius + 0.015f, k.RearAxle.Z - 0.27f), V(0, seat.Y - 0.05f, seat.Z - 0.36f));
        Bellypan(b, k, trim);
    }

    private static void Bellypan(CycleParts b, MotoLook k, Color colour) =>
        b.Hull(colour, new Slice(V(0, 0.215f, 0.345f), 0.090f, 0.055f, 0.030f, 3f), new Slice(V(0, 0.185f, 0.22f), 0.140f, 0.050f, 0.040f, 3.4f), new Slice(V(0, 0.185f, 0.10f), 0.130f, 0.035f, 0.040f, 3.4f));

    private static void RealTouring(CycleParts b, MotoLook k)
    {
        Color paint = Lacquer(k.Paint), trim = Lacquer(k.Trim);
        Vector3 top = k.TopClamp, seat = k.Seat;
        Tank(b, (_, a) => a is > 0.42f and < 0.58f ? Plastic : paint, top + V(0, -0.060f, -0.10f), V(0, seat.Y + 0.045f, seat.Z + 0.21f), 0.165f, 0.135f, 0.13f, 0.100f);
        Pad(b, seat.Y, seat.Z + 0.23f, seat.Z - 0.21f, 0.085f, 0.140f, 0.070f, Leather(k.SeatColor), 0.02f);
        Pad(b, seat.Y + 0.045f, seat.Z - 0.20f, seat.Z - 0.55f, 0.135f, 0.110f, 0.065f, Leather(k.SeatColor));
        var end = V(0, seat.Y + 0.030f, seat.Z - 0.64f);
        b.Hull((_, a) => a is > 0.36f and < 0.64f ? Plastic : paint, new Slice(V(0, seat.Y - 0.055f, seat.Z - 0.12f), 0.125f, 0.030f, 0.060f, 2.8f), new Slice(V(0, seat.Y - 0.025f, seat.Z - 0.38f), 0.115f, 0.035f, 0.055f, 2.8f), new Slice(end, 0.058f, 0.026f, 0.030f, 2.6f));
        foreach (float side in new[] { -1f, 1f })
            b.Pipe(b.Bend(0.04f, V(side * 0.105f, seat.Y - 0.01f, seat.Z - 0.34f), V(side * 0.142f, seat.Y + 0.045f, seat.Z - 0.38f), V(side * 0.128f, seat.Y + 0.060f, seat.Z - 0.62f), V(side * 0.055f, seat.Y + 0.035f, seat.Z - 0.66f)), 0.0105f, Plastic, 10);
        Rear(b, k, end + V(0, 0f, -0.020f), 0.045f, V(0, k.RearAxle.Y + k.RearRadius + 0.02f, k.RearAxle.Z - 0.29f), V(0, seat.Y - 0.05f, seat.Z - 0.50f));

        // a half fairing on the frame: its nose over the wheel, its flanks into the tank
        float nose = top.Z + 0.225f;
        var cowl = new Cowl(b, new Level(top.Y + 0.045f, nose - 0.09f, 0f, top.Z - 0.01f, 0.165f), new Level(top.Y - 0.03f, nose - 0.015f, 0f, top.Z - 0.09f, 0.215f), new Level(top.Y - 0.12f, nose, 0f, top.Z - 0.18f, 0.225f),
            new Level(top.Y - 0.205f, nose - 0.06f, 0.035f, top.Z - 0.22f, 0.215f), new Level(top.Y - 0.31f, top.Z + 0.02f, 0.165f, top.Z - 0.17f, 0.200f), new Level(top.Y - 0.42f, top.Z - 0.05f, 0.165f, top.Z - 0.12f, 0.175f));
        cowl.Draw((t, _) => t > 0.86f ? trim : paint);
        cowl.Lamp(0.24f, 0.44f, 0.07f, 0.42f, 0.8f, 0.02f);
        cowl.Patch(0.49f, 0.55f, 0.03f, 0.30f, Plastic, 0.002f, 0.4f);
        cowl.Patch(0.60f, 0.68f, 0.35f, 0.85f, Plastic, 0.002f, 0.6f, 0.02f);
        Windscreen(b, V(0, top.Y + 0.035f, nose - 0.10f), k.ScreenHeight + 0.05f, 0.155f, 0.62f, 0.09f, Clear);
        Dash(b, V(0, top.Y + 0.060f, top.Z + 0.07f), 0.080f);
        foreach (float side in new[] { -1f, 1f }) Mirror(b, V(side * 0.15f, top.Y + 0.02f, top.Z + 0.06f), V(side * 0.29f, top.Y + 0.135f, top.Z + 0.04f), side);
        if (k.EngineShape != MotoEngineShape.InlineFour) Bellypan(b, k, Plastic);
    }

    private static void RealSupermoto(CycleParts b, MotoLook k)
    {
        Color paint = Lacquer(k.Paint), trim = Lacquer(k.Trim);
        Vector3 top = k.TopClamp, seat = k.Seat;
        Tank(b, (_, _) => Plastic, top + V(0, -0.075f, -0.10f), V(0, seat.Y + 0.005f, seat.Z + 0.24f), 0.105f, 0.095f, 0.12f, 0.080f);
        // the plastics: shrouds with their stripe, one long narrow seat, side plates under it, a tail to a point
        var shroud = new Cowl(b, new Level(top.Y - 0.045f, top.Z - 0.02f, 0.085f, top.Z - 0.42f, 0.098f), new Level(top.Y - 0.15f, top.Z + 0.06f, 0.125f, top.Z - 0.36f, 0.110f), new Level(top.Y - 0.27f, top.Z + 0.08f, 0.150f, top.Z - 0.20f, 0.125f), new Level(top.Y - 0.37f, top.Z + 0.02f, 0.140f, top.Z - 0.06f, 0.135f));
        shroud.Draw((_, _) => paint);
        shroud.Patch(0.42f, 0.66f, 0.06f, 0.72f, trim, 0.0015f, 0.2f, 0.05f);
        Pad(b, seat.Y, seat.Z + 0.33f, seat.Z - 0.55f, 0.070f, 0.095f, 0.060f, Leather(k.SeatColor), 0.015f);
        var tip = V(0, seat.Y + 0.065f, seat.Z - 0.72f);
        b.Hull((_, a) => a is > 0.38f and < 0.62f ? Plastic : paint, new Slice(V(0, seat.Y - 0.070f, seat.Z - 0.12f), 0.098f, 0.030f, 0.060f, 3.2f), new Slice(V(0, seat.Y - 0.045f, seat.Z - 0.40f), 0.100f, 0.030f, 0.055f, 3.2f), new Slice(V(0, seat.Y + 0.015f, seat.Z - 0.60f), 0.080f, 0.022f, 0.030f, 3f), new Slice(tip, 0.045f, 0.014f, 0.016f, 2.6f));
        Rear(b, k, tip + V(0, -0.025f, 0.004f), 0.034f, V(0, seat.Y - 0.155f, seat.Z - 0.74f), V(0, seat.Y - 0.04f, seat.Z - 0.56f));
        HighSilencer(b, V(-0.135f, 0.32f, -0.05f), V(-0.125f, seat.Y - 0.27f, seat.Z + 0.10f), V(-0.150f, seat.Y - 0.10f, seat.Z - 0.52f), 0.050f, 0.056f);
    }

    /// <summary>The link pipe up from under the engine and a silencer beside the tail, on the right.</summary>
    private static void HighSilencer(CycleParts b, Vector3 link, Vector3 from, Vector3 to, float r0, float r1)
    {
        var way = (to - from).Normalized();
        b.Pipe(b.Bend(0.10f, link, link.Lerp(from, 0.5f) + V(-0.015f, -0.03f, -0.05f), from - way * 0.10f, from - way * 0.03f), 0.0235f, Steel, 12, caps: false);
        Silencer(b, from, to, r0, r1);
        // a heat shield over it
        b.Pipe([from + way * 0.06f + V(-r0 * 0.96f, 0, 0), from + way * 0.24f + V(-r0 * 1.02f, 0, 0)], _ => 0.030f, Plastic, 8, flat: 0.2f, thin: Vector3.Right);
    }

    private static void RealAdventure(CycleParts b, MotoLook k, Vector3 pivot)
    {
        Color paint = Lacquer(k.Paint), trim = Lacquer(k.Trim), accent = Lacquer(k.Accent);
        Vector3 top = k.TopClamp, seat = k.Seat;
        float gc = k.GroundClearance, girth = Mathf.Sqrt(Mathf.Max(k.TankLitres, 10f) / 18.8f);
        Tank(b, (_, a) => a is < 0.045f or > 0.955f ? accent : a is > 0.42f and < 0.58f ? Plastic : paint, top + V(0, -0.075f, -0.09f), V(0, seat.Y + 0.03f, seat.Z + 0.23f), 0.165f * girth, 0.135f * girth, 0.14f, 0.095f);
        float out0 = 0.135f + 0.045f * girth;
        var shroud = new Cowl(b, new Level(top.Y - 0.13f, top.Z + 0.02f, out0 * 0.72f, top.Z - 0.36f, out0 * 0.96f), new Level(top.Y - 0.22f, top.Z + 0.07f, out0 * 0.95f, top.Z - 0.38f, out0 * 1.02f), new Level(top.Y - 0.36f, top.Z + 0.03f, out0 * 1.03f, top.Z - 0.32f, out0 * 1.02f), new Level(top.Y - 0.48f, top.Z - 0.05f, out0 * 0.95f, top.Z - 0.22f, out0 * 0.96f));
        shroud.Draw((t, _) => t > 0.62f ? trim : t > 0.52f ? accent : paint);
        Pad(b, seat.Y, seat.Z + 0.25f, seat.Z - 0.20f, 0.085f, 0.140f, 0.070f, Leather(k.SeatColor), 0.012f);
        Pad(b, seat.Y + 0.035f, seat.Z - 0.18f, seat.Z - 0.50f, 0.135f, 0.115f, 0.070f, Leather(k.SeatColor));
        // side covers under the seat, the tail behind it
        var end = V(0, seat.Y + 0.005f, seat.Z - 0.76f);
        b.Hull((t, a) => a is > 0.34f and < 0.66f ? Plastic : paint, new Slice(V(0, seat.Y - 0.13f, seat.Z + 0.04f), 0.115f, 0.070f, 0.110f, 3.4f), new Slice(V(0, seat.Y - 0.115f, seat.Z - 0.20f), 0.130f, 0.070f, 0.085f, 3.4f), new Slice(V(0, seat.Y - 0.050f, seat.Z - 0.50f), 0.105f, 0.045f, 0.045f, 3f), new Slice(end, 0.055f, 0.026f, 0.030f, 2.6f));
        // a tubular rack, its plate, the subframe under it
        float ry = seat.Y + 0.050f, rf = seat.Z - 0.50f, rb = seat.Z - 0.84f;
        b.Pipe(b.Bend(0.05f, V(-0.12f, ry - 0.05f, rf + 0.08f), V(-0.14f, ry, rf), V(-0.115f, ry, rb), V(0.115f, ry, rb), V(0.14f, ry, rf), V(0.12f, ry - 0.05f, rf + 0.08f)), 0.0095f, Plastic, 10);
        b.Block(V(0, ry + 0.004f, (rf + rb) * 0.5f - 0.02f), V(0.17f, 0.008f, 0.22f), Plastic);
        foreach (float side in new[] { -1f, 1f }) b.Pipe(b.Bend(0.05f, pivot + V(side * 0.115f, 0.10f, 0.02f), V(side * 0.12f, seat.Y - 0.16f, seat.Z - 0.36f), V(side * 0.115f, ry - 0.02f, rb + 0.07f)), 0.0125f, accent.S < 0.3f ? accent : Lacquer(k.Frame), 10);
        Rear(b, k, end + V(0, -0.010f, -0.018f), 0.044f, V(0, k.RearAxle.Y + k.RearRadius + 0.09f, k.RearAxle.Z - 0.30f), V(0, seat.Y - 0.05f, seat.Z - 0.62f));
        HighSilencer(b, V(-0.135f, k.EngineShape == MotoEngineShape.VTwin ? gc + 0.13f : 0.32f, -0.05f), V(-0.165f, seat.Y - 0.31f, seat.Z - 0.22f), V(-0.190f, seat.Y - 0.18f, seat.Z - 0.66f), 0.056f, 0.066f);
        if (k.EngineShape == MotoEngineShape.VTwin)
            foreach (float x in new[] { -0.03f, 0.03f })
                b.Pipe(b.Bend(0.08f, V(x, gc + 0.46f, 0.24f), V(x, gc + 0.40f, 0.36f), V(x, gc + 0.13f, 0.32f), V(-0.10f, gc + 0.09f, 0.10f), V(-0.135f, gc + 0.13f, -0.05f)), 0.0205f, Steel, 10, caps: false);
        // the sump guard, swept up at its front, drilled plates' ribs on it
        b.Panel(b.Fine ? 9 : 7, 7, (t, s) => V((s * 2f - 1f) * 0.150f, gc + 0.012f + 0.19f * Mathf.Pow(Mathf.Max((0.42f - t) / 0.42f, 0f), 1.8f) + 0.035f * Mathf.Pow(Mathf.Abs(s * 2f - 1f), 4f), Mathf.Lerp(0.44f, -0.10f, t)), 0.004f, V(0, 0.6f, 0.1f), (_, _) => Alloy, Dark, mirror: false);

        float nose = k.HalfFairing ? top.Z + 0.285f : top.Z + 0.25f;
        if (k.HalfFairing)
        {
            var cowl = new Cowl(b, new Level(top.Y + 0.045f, nose - 0.13f, 0f, top.Z - 0.04f, 0.205f), new Level(top.Y - 0.04f, nose - 0.03f, 0f, top.Z - 0.14f, 0.265f), new Level(top.Y - 0.14f, nose, 0f, top.Z - 0.24f, 0.275f), new Level(top.Y - 0.23f, nose - 0.05f, 0.04f, top.Z - 0.28f, 0.265f), new Level(top.Y - 0.36f, top.Z + 0.05f, 0.185f, top.Z - 0.26f, 0.235f), new Level(top.Y - 0.47f, top.Z - 0.03f, 0.185f, top.Z - 0.20f, 0.210f));
            cowl.Draw((t, _) => t is > 0.60f and < 0.70f ? accent : t >= 0.70f ? trim : paint);
            // two round lamps side by side behind one glass
            cowl.Patch(0.26f, 0.50f, 0.0f, 0.36f, Lens, 0.003f, 0.35f);
            foreach (float side in new[] { -1f, 1f })
                b.Lathe(V(side * 0.072f, top.Y - 0.108f, nose - 0.026f), V(side * 0.22f, 0, 1f), 20, i => i < 2 ? Dark : Led, (-0.03f, 0.056f), (0.000f, 0.056f), (0.002f, 0.050f), (0.005f, 0.028f), (0.006f, 0.0005f));
        }
        else
        {
            var cowl = new Cowl(b, new Level(top.Y + 0.035f, nose - 0.10f, 0f, top.Z + 0.01f, 0.120f), new Level(top.Y - 0.03f, nose - 0.025f, 0f, top.Z - 0.05f, 0.155f), new Level(top.Y - 0.11f, nose, 0f, top.Z - 0.10f, 0.175f), new Level(top.Y - 0.20f, nose - 0.05f, 0.03f, top.Z - 0.12f, 0.175f), new Level(top.Y - 0.29f, top.Z + 0.06f, 0.115f, top.Z - 0.08f, 0.165f));
            cowl.Draw((t, s) => s > 0.55f ? trim : paint);
            cowl.Lamp(0.30f, 0.56f, 0.05f, 0.42f, 0.7f, 0.03f);
            cowl.Patch(0.23f, 0.255f, 0.04f, 0.45f, Led, 0.003f, 0.2f, 0.03f);
            // the beak under them, forward and down over the wheel
            b.Hull((_, a) => a is < 0.05f or > 0.95f ? accent : a is > 0.3f and < 0.7f ? Plastic : paint, new Slice(V(0, top.Y - 0.20f, nose - 0.10f), 0.080f, 0.030f, 0.030f, 2.8f), new Slice(V(0, top.Y - 0.235f, nose + 0.02f), 0.070f, 0.020f, 0.022f, 2.8f), new Slice(V(0, top.Y - 0.285f, nose + 0.13f), 0.045f, 0.012f, 0.014f, 2.6f), new Slice(V(0, top.Y - 0.325f, nose + 0.19f), 0.018f, 0.006f, 0.008f, 2.4f));
        }
        Windscreen(b, V(0, top.Y + 0.030f, nose - 0.12f), k.ScreenHeight + 0.06f, k.HalfFairing ? 0.190f : 0.145f, 0.50f, 0.08f, Clear);
        Dash(b, V(0, top.Y + 0.075f, top.Z + 0.08f), 0.075f);
        foreach (float side in new[] { -1f, 1f }) Mirror(b, V(side * 0.12f, top.Y + 0.02f, top.Z + 0.04f), V(side * 0.31f, top.Y + 0.185f, top.Z + 0.05f), side);
        if (!k.CrashBars) return;
        foreach (float side in new[] { -1f, 1f })
        {
            float x = side * (out0 + 0.045f);
            b.Pipe(b.Bend(0.07f, V(side * 0.10f, top.Y - 0.20f, top.Z + 0.05f), V(x, top.Y - 0.26f, top.Z + 0.06f), V(x * 1.05f, top.Y - 0.38f, top.Z - 0.18f), V(x, gc + 0.30f, 0.24f), V(side * 0.13f, gc + 0.14f, 0.16f)), 0.0125f, Steel, 10);
            b.Pipe(b.Bend(0.05f, V(x * 1.02f, top.Y - 0.32f, top.Z - 0.05f), V(x, gc + 0.42f, 0.36f), V(side * 0.12f, gc + 0.22f, 0.34f)), 0.0125f, Steel, 10);
        }
    }

    private static void RealScooter(CycleParts b, MotoLook k)
    {
        Color paint = Lacquer(k.Paint), trim = Lacquer(k.Trim);
        Vector3 top = k.TopClamp, seat = k.Seat, peg = k.Peg, rear = k.RearAxle;
        float floor = peg.Y - 0.015f, floorFront = Mathf.Min(peg.Z + 0.2f, k.FrontAxle.Z - k.FrontRadius - 0.1f), floorBack = peg.Z - 0.34f, wheel = k.FrontAxle.Z - k.FrontRadius;
        // two boards either side of a tunnel, rubber mats on them, the skirt under
        foreach (float side in new[] { -1f, 1f })
        {
            b.Hull(trim, new Slice(V(side * 0.170f, floor - 0.040f, floorFront), 0.055f, 0.038f, 0.045f, 4f), new Slice(V(side * 0.180f, floor - 0.040f, (floorFront + floorBack) * 0.5f), 0.068f, 0.038f, 0.060f, 4f), new Slice(V(side * 0.165f, floor - 0.040f, floorBack), 0.055f, 0.038f, 0.050f, 4f));
            b.Block(V(side * 0.180f, floor + 0.001f, (floorFront + floorBack) * 0.5f), V(0.090f, 0.006f, (floorFront - floorBack) * 0.8f), Rubber);
        }
        b.Hull(paint, new Slice(V(0, floor + 0.12f, floorFront + 0.02f), 0.115f, 0.10f, 0.17f, 3.2f), new Slice(V(0, floor + 0.17f, floorFront - 0.18f), 0.095f, 0.10f, 0.22f, 3.2f), new Slice(V(0, seat.Y - 0.15f, seat.Z + 0.30f), 0.115f, 0.075f, 0.26f, 3.2f));

        // the front: a nose, a wide shield from the bars to the boards, its inner side with the glove boxes
        float nose = top.Z + 0.27f;
        var cowl = new Cowl(b, new Level(top.Y + 0.075f, nose - 0.17f, 0f, top.Z - 0.06f, 0.165f), new Level(top.Y - 0.01f, nose - 0.05f, 0f, top.Z - 0.10f, 0.235f), new Level(top.Y - 0.11f, nose, 0f, top.Z - 0.10f, 0.262f), new Level(top.Y - 0.21f, nose - 0.05f, 0.05f, top.Z - 0.08f, 0.262f),
            new Level(top.Y - 0.32f, wheel + 0.09f, 0.165f, top.Z - 0.10f, 0.250f), new Level(floor + 0.14f, wheel - 0.02f, 0.165f, floorFront - 0.08f, 0.235f), new Level(floor - 0.06f, wheel - 0.05f, 0.140f, floorFront - 0.10f, 0.215f));
        cowl.Draw((t, _) => t > 0.88f ? trim : paint);
        cowl.Lamp(0.20f, 0.36f, 0.10f, 0.58f, 0.75f, 0.035f);
        cowl.Patch(0.40f, 0.46f, 0.02f, 0.30f, Plastic, 0.002f, 0.4f);
        cowl.Patch(0.60f, 0.74f, 0.35f, 0.72f, Plastic, 0.002f, 0.6f, 0.02f);
        b.Panel(b.Fine ? 11 : 7, 9, (t, s) =>
        {
            float a = s * 2f - 1f;
            return V(a * Mathf.Lerp(0.225f, 0.200f, t), Mathf.Lerp(top.Y - 0.03f, floor, t), Mathf.Lerp(top.Z - 0.11f, floorFront - 0.03f, t) - 0.04f * (1f - a * a) * Mathf.Sin(t * Mathf.Pi));
        }, 0.004f, V(0, 0.6f, 2f), (_, _) => Plastic, Plastic, mirror: false);
        b.Hull(Plastic, new Slice(V(0, wheel > 0 ? 0.30f : 0.28f, wheel - 0.05f), 0.14f, 0.10f, 0.10f, 3f), new Slice(V(0, 0.26f, floorFront - 0.10f), 0.13f, 0.08f, 0.09f, 3f));
        Windscreen(b, V(0, top.Y + 0.065f, nose - 0.165f), k.ScreenHeight + 0.07f, 0.175f, 0.62f, 0.10f, Clear);
        Dash(b, V(0, top.Y + 0.115f, top.Z - 0.01f), 0.110f);
        foreach (float side in new[] { -1f, 1f }) Mirror(b, V(side * 0.16f, top.Y + 0.05f, top.Z + 0.04f), V(side * 0.315f, top.Y + 0.175f, top.Z + 0.03f), side);

        // the back: one big shell round the engine up to the seat, the seat in two levels
        float bodyLow = rear.Y + 0.18f, bodyTop = seat.Y - 0.05f, back = rear.Z - 0.30f, mid = (bodyLow + bodyTop) * 0.5f, half = (bodyTop - bodyLow) * 0.5f;
        var end = V(0, bodyTop - 0.045f, back);
        b.Hull((_, a) => a is > 0.33f and < 0.67f ? trim : paint, new Slice(V(0, mid - 0.02f, seat.Z + 0.30f), 0.135f, half, half + 0.08f, 3.2f), new Slice(V(0, mid, seat.Z), 0.180f, half + 0.01f, half, 3.2f), new Slice(V(0, mid + 0.04f, rear.Z + 0.10f), 0.175f, half, half * 0.8f, 3f), new Slice(end, 0.085f, 0.045f, 0.050f, 2.6f));
        Pad(b, seat.Y, seat.Z + 0.46f, seat.Z - 0.20f, 0.095f, 0.165f, 0.090f, Leather(k.SeatColor), 0.03f);
        Pad(b, seat.Y + 0.060f, seat.Z - 0.18f, seat.Z - 0.60f, 0.160f, 0.115f, 0.085f, Leather(k.SeatColor));
        foreach (float side in new[] { -1f, 1f })
            b.Pipe(b.Bend(0.04f, V(side * 0.13f, seat.Y - 0.02f, seat.Z - 0.36f), V(side * 0.168f, seat.Y + 0.045f, seat.Z - 0.42f), V(side * 0.14f, seat.Y + 0.060f, seat.Z - 0.66f), V(side * 0.06f, seat.Y + 0.030f, seat.Z - 0.70f)), 0.0125f, Plastic, 10);
        Rear(b, k, end + V(0, 0.010f, -0.022f), 0.070f, V(0, rear.Y + k.RearRadius - 0.02f, rear.Z - k.RearRadius - 0.05f), V(0, mid, rear.Z - 0.20f));
        // the drive's housing on the left, back to the axle; the silencer on the right
        var box = V(k.RearWidth * 0.5f + 0.045f, bodyLow - 0.13f, seat.Z + 0.08f);
        b.Hull(Can, new Slice(box + V(-0.01f, 0.01f, 0.16f), 0.045f, 0.090f, 0.090f, 3.4f), new Slice(box, 0.048f, 0.095f, 0.095f, 3.4f), new Slice(V(box.X, rear.Y + 0.02f, rear.Z + 0.12f), 0.036f, 0.060f, 0.060f, 3.4f), new Slice(V(box.X, rear.Y, rear.Z - 0.01f), 0.032f, 0.055f, 0.055f, 3f));
        b.Lathe(box + V(0.04f, 0, 0.06f), Vector3.Right, 22, i => i < 2 ? Dark : Plastic, (0f, 0.074f), (0.014f, 0.074f), (0.020f, 0.062f), (0.018f, 0.0005f));
        b.Hull(Can, new Slice(V(-0.02f, bodyLow - 0.12f, seat.Z + 0.30f), 0.11f, 0.09f, 0.10f, 3.4f), new Slice(V(-0.02f, bodyLow - 0.11f, seat.Z + 0.10f), 0.12f, 0.12f, 0.11f, 3.4f), new Slice(V(-0.02f, bodyLow - 0.06f, seat.Z - 0.05f), 0.10f, 0.08f, 0.08f, 3.4f));
        float sx = -(k.RearWidth * 0.5f + 0.105f);
        b.Pipe(b.Bend(0.08f, V(-0.06f, 0.24f, seat.Z + 0.34f), V(sx * 0.9f, 0.23f, seat.Z + 0.22f), V(sx, rear.Y - 0.02f, seat.Z + 0.12f)), 0.022f, Steel, 10, caps: false);
        Silencer(b, V(sx, rear.Y - 0.01f, seat.Z + 0.08f), V(sx - 0.01f, rear.Y + 0.07f, rear.Z - 0.20f), 0.055f, 0.066f);
        b.Mudguard(rear, k.RearRadius + 0.030f, k.RearWidth * 0.5f + 0.012f, 0.05f, 40f, -88f, Plastic);
    }

    // ---- the steered front ----

    private static ArrayMesh RealFront(MotoLook k)
    {
        var b = Parted();
        var p = k.TopClamp;
        var up = k.SteerAxis;
        Vector3 axle = k.FrontAxle - p, low = up * -0.2f, ahead = Vector3.Right.Cross(up).Normalized();
        if (ahead.Z < 0f) ahead = -ahead;
        Color paint = Lacquer(k.Paint), trim = Lacquer(k.Trim);
        bool inverted = Inverted(k), scooter = k.Style == MotoStyle.Scooter, off = k.Style is MotoStyle.Adventure or MotoStyle.Supermoto;
        var gold = k.Style == MotoStyle.Sport || k.Style == MotoStyle.Supermoto ? new Color(0.72f, 0.52f, 0.16f) : Dark;
        foreach (float side in new[] { -1f, 1f })
        {
            var leg = V(side * 0.1f, 0, 0);
            if (inverted)
            {
                b.Pipe(axle + leg + up * 0.03f, axle + leg + up * 0.27f, 0.0215f, Polished, 16, caps: false);
                b.Lathe(axle + leg + up * 0.215f, up, 18, i => i < 2 ? Rubber : gold, (-0.004f, 0.0225f), (0.004f, 0.0290f), (0.016f, 0.0300f), (0.24f, 0.0285f), (k.ForkLength - 0.195f, 0.0270f), (k.ForkLength - 0.185f, 0.0220f), (k.ForkLength - 0.185f, 0.0005f));
            }
            else
            {
                b.Lathe(axle + leg, up, 18, i => i < 3 ? Can : Rubber, (0.02f, 0.022f), (0.05f, 0.0265f), (0.26f, 0.0270f), (0.292f, 0.0290f), (0.300f, 0.0285f), (0.306f, 0.0215f));
                b.Pipe(axle + leg + up * 0.30f, leg + up * 0.03f, 0.0205f, Polished, 16);
                if (off && k.HalfFairing) b.Pipe(axle + leg + up * 0.31f, axle + leg + up * 0.47f, 0.0300f, Rubber, 14);
            }
            // the foot round the axle, the caliper behind the leg, its hose
            b.Hull(inverted ? Can : Dark, new Slice(axle + leg + up * 0.055f, 0.022f, 0.026f, 0.026f, 3f), new Slice(axle + leg + up * 0.005f, 0.021f, 0.030f, 0.028f, 3f), new Slice(axle + leg - up * 0.022f, 0.017f, 0.020f, 0.020f, 3f));
            b.Lathe(axle + leg, V(side, 0, 0), 12, Steel, (0.018f, 0.014f), (0.030f, 0.014f), (0.032f, 0.008f), (0.032f, 0.0005f));
            if (side < 0 && k.FrontDiscs == 1) continue;
            float disc = k.FrontDiscMm * 0.0005f;
            var grip = Way(-0.20f);
            var round = Vector3.Right.Cross(grip);
            var caliper = axle + V(side * 0.079f, 0, 0) + grip * (disc - 0.018f);
            b.Block(caliper, V(0.056f, 0.058f, 0.105f), Dark, new Basis(grip.Cross(round), grip, round), 0.35f);
            b.Pipe(b.Bend(0.06f, caliper + grip * 0.03f, caliper + V(side * 0.02f, 0.14f, -0.02f), low + V(side * 0.085f, 0.01f, -0.045f), V(side * 0.05f, 0.03f, -0.045f)), 0.0040f, Rubber, 6, caps: false);
        }
        b.Pipe(axle - V(0.1f, 0, 0), axle + V(0.1f, 0, 0), 0.0125f, Steel, 10, caps: false);
        // the clamps: two eyes and a bridge
        foreach (var (at, thick) in new[] { (Vector3.Zero, 0.013f), (low, 0.018f) })
        {
            b.Pipe([at + V(-0.1f, 0, 0), at + V(-0.05f, 0, 0) - ahead * 0.018f, at - ahead * 0.026f, at + V(0.05f, 0, 0) - ahead * 0.018f, at + V(0.1f, 0, 0)], _ => 0.034f, Dark, 12, flat: thick / 0.034f, thin: up);
            foreach (float side in new[] { -1f, 1f }) b.Lathe(at + V(side * 0.1f, 0, 0), up, 18, Dark, (-thick, 0.022f), (-thick, 0.040f), (thick, 0.040f), (thick, 0.022f));
        }
        if (!scooter) b.Lathe(-ahead * 0.026f, up, 14, Steel, (0.012f, 0.018f), (0.022f, 0.018f), (0.024f, 0.010f), (0.024f, 0.0005f));

        // mudguard: close round the tyre, or high under the clamp
        if (k.Style == MotoStyle.Supermoto)
        {
            var guard = axle + up * (k.FrontRadius + 0.13f);
            b.Panel(b.Fine ? 15 : 9, 7, (t, s) =>
            {
                float a = s * 2f - 1f, z = Mathf.Lerp(0.30f, -0.24f, t), wide = Mathf.Lerp(0.045f, 0.072f, Mathf.Min(1f, t * 2.2f));
                return guard + V(a * wide, 0.02f - 0.35f * z * z - 0.016f * a * a + (z > 0f ? -0.10f * z : 0.04f * z), z);
            }, 0.003f, guard - V(0, 0.4f, 0), (_, _) => paint, Plastic, mirror: false);
            b.Block(guard + V(0, 0.022f, -0.03f), V(0.11f, 0.020f, 0.09f), Plastic);
        }
        else
        {
            b.Mudguard(axle, k.FrontRadius + 0.018f, k.FrontWidth * 0.5f + 0.012f, 0.045f, 34f, -78f, off ? Plastic : paint);
            foreach (float side in new[] { -1f, 1f })
                b.Pipe([axle + V(side * (k.FrontWidth * 0.5f + 0.010f), 0, 0) + Way(-0.05f) * (k.FrontRadius - 0.012f), axle + V(side * 0.082f, 0, 0) + up * 0.225f], _ => 0.034f, off ? Plastic : paint, 8, flat: 0.16f, thin: Vector3.Right);
        }

        Bars(b, k, p, up, paint, trim);
        switch (k.Style)
        {
            case MotoStyle.Naked: Headlamp(b, k, low, ahead, paint); break;
            case MotoStyle.Supermoto:
            {
                // the plate-shaped mask with a small lamp in it
                var mask = low + V(0, 0.09f, 0.115f);
                b.Panel(b.Fine ? 9 : 7, 9, (t, s) => { float a = s * 2f - 1f; return mask + V(a * Mathf.Lerp(0.135f, 0.080f, t * t), Mathf.Lerp(0.15f, -0.16f, t) - 0.02f * a * a, Mathf.Lerp(-0.045f, 0.045f, Mathf.Sin(t * Mathf.Pi * 0.75f)) - 0.075f * a * a); }, 0.003f, mask - V(0, 0, 0.5f), (_, _) => paint, Plastic, mirror: false);
                b.Lathe(mask + V(0, -0.045f, 0.036f), V(0, -0.05f, 1f), 20, i => i < 3 ? Plastic : Led, (0f, 0.062f), (0.018f, 0.058f), (0.020f, 0.050f), (0.018f, 0.049f), (0.026f, 0.026f), (0.028f, 0.0005f));
                Dash(b, V(0, 0.065f, 0.055f), 0.050f);
                break;
            }
        }
        return b.M.Build();
    }

    /// <summary>Clip-ons or a bar on risers through the fit's grips, with grips, levers, cylinders, switches and what guards the hands.</summary>
    private static void Bars(CycleParts b, MotoLook k, Vector3 p, Vector3 up, Color paint, Color trim)
    {
        var grip = k.Grip - p;
        foreach (float side in new[] { -1f, 1f })
        {
            var g = grip with { X = side * Mathf.Abs(grip.X) };
            var end = k.Style == MotoStyle.Sport ? g + V(side * 0.11f, -0.01f, -0.02f) : g + V(side * 0.11f, 0, -0.02f);
            var way = (end - g).Normalized();
            if (k.Style == MotoStyle.Sport)
            {
                var clamp = V(side * 0.1f, g.Y + 0.02f, g.Z + 0.03f);
                b.Lathe(V(side * 0.1f, 0, 0) + up * ((clamp.Y) / up.Y), up, 16, Dark, (-0.016f, 0.030f), (-0.016f, 0.036f), (0.016f, 0.036f), (0.016f, 0.030f));
                b.Pipe(b.Bend(0.03f, V(side * 0.1f, 0, 0) + up * (clamp.Y / up.Y), clamp, g, end), 0.0125f, Dark, 12);
            }
            else
            {
                var foot = V(side * 0.04f, 0, 0);
                var riser = V(side * 0.04f, 0.055f, -0.012f);
                b.Pipe(foot, riser, 0.0170f, Dark, 12);
                b.Pipe(b.Bend(0.06f, V(0, riser.Y, riser.Z), riser + V(side * 0.025f, 0, 0), V(side * 0.17f, Mathf.Lerp(riser.Y, g.Y, 0.85f), Mathf.Lerp(riser.Z, g.Z, 0.35f)), g, end), t => t < 0.2f ? 0.0140f : 0.0112f, k.Style == MotoStyle.Naked ? Plastic : Dark, 12);
            }
            var inner = g - way * 0.012f;
            b.Lathe(inner, way, 16, Rubber, (0f, 0.0115f), (0f, 0.0220f), (0.006f, 0.0220f), (0.008f, 0.0178f), (0.120f, 0.0182f), (0.124f, 0.0160f));
            b.Lathe(end, way, 14, Dark, (-0.002f, 0.0170f), (0.022f, 0.0165f), (0.026f, 0.0120f), (0.026f, 0.0005f));
            // switches, the lever's perch and cylinder, the lever ahead of the grip
            b.Block(inner - way * 0.022f, V(0.036f, 0.034f, 0.038f), Plastic, null, 0.35f);
            var perch = inner - way * 0.052f + V(0, 0.002f, 0.022f);
            b.Block(perch, V(0.024f, 0.026f, 0.034f), Dark, null, 0.35f);
            b.Pipe(b.Bend(0.03f, perch + V(0, 0, 0.012f), perch + way * 0.03f + V(0, -0.002f, 0.034f), end + V(side * -0.012f, -0.006f, 0.050f), end + V(side * 0.006f, -0.006f, 0.046f)), t => Mathf.Lerp(0.0080f, 0.0065f, t), Dark, 8, flat: 0.55f, thin: Vector3.Up);
            if (side < 0) b.Lathe(perch + V(0.004f, 0.018f, 0.006f), Vector3.Up, 14, Plastic, (0f, 0.0200f), (0.026f, 0.0215f), (0.030f, 0.0190f), (0.030f, 0.0005f));
            if (k.Style is MotoStyle.Adventure or MotoStyle.Supermoto)
            {
                // a guard round the hand, from the bar's end to its inside
                var shell = k.Style == MotoStyle.Adventure ? Plastic : trim;
                b.Panel(5, b.Fine ? 9 : 7, (t, s) =>
                {
                    var on = inner.Lerp(end + way * 0.02f, s * 1.10f - 0.10f);
                    return on + V(0, Mathf.Lerp(0.055f, -0.045f, t) * (0.65f + 0.35f * Mathf.Sin(s * Mathf.Pi)), 0.040f + 0.050f * Mathf.Sin(s * Mathf.Pi * 0.9f + 0.25f) - 0.010f * Mathf.Abs(t - 0.5f));
                }, 0.003f, g - V(0, 0, 0.3f), (_, _) => shell, Plastic, mirror: false);
            }
            if (k.Style is MotoStyle.Naked or MotoStyle.Supermoto) Mirror(b, inner - way * 0.03f + V(0, 0.015f, 0.01f), g + V(side * 0.02f, 0.155f, 0.045f), side);
            if (k.Style is MotoStyle.Naked) { var at = -up * 0.10f + V(side * 0.165f, 0, 0.055f); b.Pipe(-up * 0.10f + V(side * 0.11f, 0, 0.02f), at, 0.0055f, Plastic, 6, caps: false); Blinker(b, at, 1f); }
        }
        if (k.Style == MotoStyle.Scooter)
            b.Hull(Plastic, new Slice(V(-0.15f, 0.075f, -0.10f), 0.030f, 0.026f, 0.026f), new Slice(V(-0.06f, 0.075f, -0.095f), 0.055f, 0.040f, 0.035f), new Slice(V(0.06f, 0.075f, -0.095f), 0.055f, 0.040f, 0.035f), new Slice(V(0.15f, 0.075f, -0.10f), 0.030f, 0.026f, 0.026f));
    }

    /// <summary>A roadster's lamp ahead of the clamps: round on the older ones and the Monster, a pointed mask on the singles and twins.</summary>
    private static void Headlamp(CycleParts b, MotoLook k, Vector3 low, Vector3 ahead, Color paint)
    {
        var at = low + V(0, 0.035f, 0.135f);
        foreach (float side in new[] { -1f, 1f }) b.Pipe(low + up2(k) * 0.09f + V(side * 0.085f, 0, 0.02f), at + V(side * 0.075f, 0, -0.01f), 0.0090f, Plastic, 8);
        bool round = k.EngineShape == MotoEngineShape.VTwin && k.VAngleDeg >= 89f || !k.FrontTyre.Contains('R');
        if (round)
            b.Lathe(at, V(0, -0.05f, 1f), 26, i => i < 3 ? Plastic : i < 5 ? Dark : i < 6 ? Lens : Led, (-0.075f, 0.0005f), (-0.070f, 0.045f), (-0.035f, 0.082f), (0.030f, 0.092f), (0.040f, 0.092f), (0.042f, 0.086f), (0.046f, 0.070f), (0.054f, 0.035f), (0.057f, 0.0005f));
        else
        {
            var mask = new Cowl(b, new Level(at.Y + 0.13f, at.Z - 0.055f, 0f, at.Z - 0.085f, 0.060f), new Level(at.Y + 0.06f, at.Z + 0.015f, 0f, at.Z - 0.075f, 0.100f), new Level(at.Y - 0.02f, at.Z + 0.050f, 0f, at.Z - 0.075f, 0.105f), new Level(at.Y - 0.10f, at.Z + 0.020f, 0f, at.Z - 0.055f, 0.060f));
            mask.Draw((_, _) => paint, 0.003f);
            mask.Lamp(0.38f, 0.80f, 0.04f, 0.62f, 0.5f, 0.05f);
        }
        Dash(b, V(0, 0.070f, 0.050f), 0.058f);
        static Vector3 up2(MotoLook k) => k.SteerAxis;
    }

    // ---- wheels ----

    private static ArrayMesh RealWheel(MotoLook k, bool front)
    {
        var b = Parted();
        float r = front ? k.FrontRadius : k.RearRadius, w = front ? k.FrontWidth : k.RearWidth, rim = Tyre.RimRadius(front ? k.FrontTyre : k.RearTyre), h = w * 0.40f;
        var o = Vector3.Zero;
        b.Tyre(o, r, w, r - rim, 64);
        var metal = k.Spoked && k.Wheel.V > 0.5f ? Alloy : Lacquer(k.Wheel);
        if (k.Spoked)
        {
            b.Lathe(o, Vector3.Right, 64, metal, (h, rim + 0.010f), (h * 1.02f, rim - 0.004f), (h * 0.80f, rim - 0.009f), (h * 0.45f, rim - 0.018f), (-h * 0.45f, rim - 0.018f), (-h * 0.80f, rim - 0.009f), (-h * 1.02f, rim - 0.004f), (-h, rim + 0.010f));
            b.Lathe(o, Vector3.Right, 20, Can, (-0.052f, 0.030f), (-0.052f, 0.056f), (-0.042f, 0.058f), (-0.034f, 0.034f), (0.034f, 0.034f), (0.042f, 0.058f), (0.052f, 0.056f), (0.052f, 0.030f));
            b.Spokes(o, b.Fine ? 36 : 24, 0.046f, 0.054f, rim - 0.016f, 0.0022f, 0.075f, Steel);
        }
        else
        {
            b.Lathe(o, Vector3.Right, 64, metal, (h, rim + 0.010f), (h * 1.03f, rim - 0.003f), (h * 0.90f, rim - 0.012f), (h * 0.62f, rim - 0.020f), (h * 0.40f, rim - 0.030f), (-h * 0.40f, rim - 0.030f), (-h * 0.62f, rim - 0.020f), (-h * 0.90f, rim - 0.012f), (-h * 1.03f, rim - 0.003f), (-h, rim + 0.010f));
            // five spokes, each forking in two toward the rim
            for (int i = 0; i < 5; i++)
            {
                float a = i / 5f;
                Vector3 fork = Way(a) * (rim * 0.46f);
                b.Pipe([Way(a) * 0.035f, Way(a) * (rim * 0.30f), fork], t => Mathf.Lerp(0.030f, 0.024f, t), metal, 12, caps: false, flat: 0.62f, thin: Way(a + 0.25f));
                foreach (float side in new[] { -1f, 1f })
                    b.Pipe(b.Bend(0.04f, Way(a) * (rim * 0.36f), Way(a + side * 0.020f) * (rim * 0.58f), Way(a + side * 0.052f) * (rim - 0.022f)), t => Mathf.Lerp(0.020f, 0.0185f, t), metal, 10, caps: false, flat: 0.52f, thin: Way(a + 0.25f));
            }
            b.Lathe(o, Vector3.Right, 20, metal, (-w * 0.42f, 0.024f), (-w * 0.42f, 0.040f), (-w * 0.25f, 0.050f), (w * 0.25f, 0.050f), (w * 0.42f, 0.040f), (w * 0.42f, 0.024f));
        }
        b.Lathe(o, Vector3.Right, 14, Steel, (-w * 0.5f, 0.0005f), (-w * 0.5f, 0.022f), (w * 0.5f, 0.022f), (w * 0.5f, 0.0005f));
        if (front)
        {
            float disc = k.FrontDiscMm * 0.0005f;
            foreach (float x in k.FrontDiscs == 1 ? new[] { 0.075f } : new[] { -0.075f, 0.075f })
            {
                b.BrakeDisc(V(x, 0, 0), disc, disc * 0.24f, 0.0050f, 0.044f, 8, Dark);
                b.Lathe(o, V(Mathf.Sign(x), 0, 0), 18, Dark, (w * 0.36f, 0.046f), (0.075f, 0.046f));
            }
        }
        else
        {
            float x = ChainX(k);
            b.BrakeDisc(V(-x, 0, 0), 0.112f, 0.034f, 0.0050f, 0.040f, 6, Dark);
            b.Lathe(o, Vector3.Right, 18, Dark, (-x, 0.042f), (x, 0.042f));
            if (k.Style != MotoStyle.Scooter)
            {
                b.Sprocket(V(x, 0, 0), 43, 0.108f, 0.082f, 0.006f, Steel);
                for (int i = 0; i < 5; i++) b.Pipe([V(x, 0, 0) + Way(i / 5f) * 0.03f, V(x, 0, 0) + Way(i / 5f) * 0.088f], _ => 0.013f, Dark, 8, caps: false, flat: 0.25f, thin: Vector3.Right);
            }
        }
        b.Pipe(Way(0.55f) * (rim - 0.02f), Way(0.55f) * (rim - 0.055f), 0.0040f, Plastic, 6);
        return b.M.Build();
    }
}
