using Godot;
using UnitSport.Player;

namespace UnitSport.Avatar;

/// <summary>
/// The bicycles of the realistic styles (#2864): the same points of <see cref="BikeFrame"/> as the low-poly ones, so the rider
/// fits, with round tyres on their own rims, wire spokes, drilled discs, smooth tubes and a real drive. The materials are told
/// apart by <see cref="CycleParts"/>' colours. Realistic+ gets the full detail, Realistic− about a third of it.
/// </summary>
public static partial class BikeMeshBuilder
{
    /// <summary>Whether the style worn now has the realistic bicycles.</summary>
    internal static bool Real => CarMeshBuilder.RealBodies;

    /// <summary>The drive's side: the rider's right.</summary>
    private const float Drive = -1f;
    /// <summary>Where the chain runs at the front and at the back, from the middle plane.</summary>
    private const float ChainX = 0.047f, CogX = 0.034f;

    /// <summary>Black lacquer or carbon: just light enough for the paint's shader to take it for paint.</summary>
    private static Color Paint(Color c) => Mathf.Max(c.R, Mathf.Max(c.G, c.B)) < 0.11f ? new Color(0.108f, 0.108f, 0.115f) : c;

    private static CycleParts Parted() => new(Styles.StyleKit.Applied == Styles.VisualStyle.RealisticHigh);

    private static ArrayMesh RealBuild(BikePalette p, bool cranks, BikeFrame f, Parts parts) => RealBuild(Parted(), p, cranks, f, parts);

    private static ArrayMesh RealBuild(CycleParts b, BikePalette p, bool cranks, BikeFrame f, Parts parts)
    {
        if (parts != Parts.Rear) RealFront(b, f, p);
        if (parts == Parts.Front) return b.M.Build();
        RealWheel(b, f, f.RearAxle, p, front: false);
        if (f.Spec.Kit != null || f.Spec.Assist != null) RealTrekking(b, f, p);
        else RealRoad(b, f, p);
        RealDrive(b, f, p);
        if (cranks)
        {
            Crankset(b, f, p, 0f);
            foreach (int side in new[] { 1, -1 }) Pedal(b, f, p, f.Pedal(0f, side), side);
        }
        return b.M.Build();
    }

    /// <summary>
    /// A bike to be thinned for the distance (#2952), cranks, wheels and mudguards left out: welded to a grid those come out jagged, with
    /// specks of rim, spoke and reflector in the tyre. <see cref="DistantWheels"/> goes beside it.
    /// </summary>
    internal static ArrayMesh DistantBike(BikePalette p, BikeFrame f) => RealBuild(new CycleParts(false) { Bare = true }, p, false, f, Parts.All);

    /// <summary>Both wheels and their mudguards as they show from 40 m on: a round dark tyre, its rim, the hub; spokes are far under a pixel.</summary>
    internal static ArrayMesh DistantWheels(BikePalette p, BikeFrame f, int sides)
    {
        // (a full-detail lathe turns three quarters of the sides it is asked for)
        var b = new CycleParts(true);
        float r = f.WheelRadius, w = f.Spec.TyreWidth, half = w * 0.5f, bead = r - w * 0.86f, deep = w > 0.040f ? 0.020f : 0.034f;
        foreach (var axle in new[] { f.RearAxle, f.FrontAxle })
        {
            b.Lathe(axle, Vector3.Right, sides * 4 / 3, CycleParts.Rubber, (half * 0.7f, bead), (half, Mathf.Lerp(bead, r, 0.45f)), (0f, r),
                (-half, Mathf.Lerp(bead, r, 0.45f)), (-half * 0.7f, bead));
            b.Lathe(axle, Vector3.Right, sides * 4 / 3, Paint(p.Rim), (half * 0.7f, bead), (0f, bead - deep), (-half * 0.7f, bead));
            b.Lathe(axle, Vector3.Right, 8, CycleParts.Plastic, (-0.05f, 0.001f), (-0.03f, 0.022f), (0.03f, 0.022f), (0.05f, 0.001f));
        }
        if (f.Spec.Kit is not { Fenders: true }) return b.M.Build();
        b.Mudguard(f.RearAxle, r + 0.024f, half + 0.009f, 0.018f, 46f, -112f, CycleParts.Plastic, along: sides / 2, over: 3);
        b.Mudguard(f.FrontAxle, r + 0.024f, half + 0.009f, 0.018f, 48f, -118f, CycleParts.Plastic, along: sides / 2, over: 3);
        return b.M.Build();
    }

    private static ArrayMesh RealCranks(BikePalette p, float angle, BikeFrame f)
    {
        var b = Parted();
        Crankset(b, f, p, angle);
        foreach (int side in new[] { 1, -1 }) Pedal(b, f, p, f.Pedal(angle, side), side);
        return b.M.Build();
    }

    /// <summary>The chainrings and crank arms about the bottom bracket as their own mesh, to turn rather than rebuild.</summary>
    internal static ArrayMesh BuildCrankset(BikePalette p, BikeFrame f)
    {
        var b = Parted();
        Crankset(b, f, p, 0f);
        return b.M.Build(f.BottomBracket);
    }

    /// <summary>One pedal about its own spindle: it stays level.</summary>
    internal static ArrayMesh BuildPedal(BikePalette p, BikeFrame f, int side)
    {
        var b = Parted();
        Pedal(b, f, p, Vector3.Zero, side);
        return b.M.Build();
    }

    // ---- wheels ----

    private static void RealWheel(CycleParts b, BikeFrame f, Vector3 axle, BikePalette p, bool front)
    {
        if (b.Bare) return;
        float r = f.WheelRadius, w = f.Spec.TyreWidth;
        bool balloon = w > 0.040f, disc = f.Spec.Brakes == BikeBrakes.Disc;
        float height = w * 0.86f, bead = r - height;
        b.Tyre(axle, r, w, height, 64, balloon ? new Color(0.62f, 0.64f, 0.66f) : null);
        // a deep carbon rim, or a shallow box of black alloy
        float half = balloon ? 0.0150f : 0.0125f, deep = balloon ? 0.020f : 0.034f;
        var rim = Paint(p.Rim);
        b.Lathe(axle, Vector3.Right, 64, rim, (half, bead + 0.004f), (half * 1.02f, bead - deep * 0.3f), (half * 0.7f, bead - deep * 0.78f),
            (0f, bead - deep), (-half * 0.7f, bead - deep * 0.78f), (-half * 1.02f, bead - deep * 0.3f), (-half, bead + 0.004f));
        var valve = CycleParts.Way(0.5f);
        b.Pipe(axle + valve * (bead - deep + 0.002f), axle + valve * (bead - deep - 0.028f), 0.003f, CycleParts.Plastic, 6);

        // the hub, its flanges, and the axle's ends in the frame
        float end = front ? 0.046f : 0.058f, flange = front ? 0.030f : 0.026f, shell = balloon ? 0.017f : 0.013f;
        var hub = CycleParts.Plastic;
        b.Lathe(axle, Vector3.Right, 18, hub, (-end, 0.0005f), (-end, 0.009f), (-flange - 0.006f, 0.010f), (-flange - 0.003f, 0.023f), (-flange + 0.002f, 0.023f), (-flange + 0.006f, shell),
            (flange - 0.006f, shell), (flange - 0.002f, 0.023f), (flange + 0.003f, 0.023f), (flange + 0.006f, 0.010f), (end, 0.009f), (end, 0.0005f));
        int spokes = b.Fine ? 28 : 20;
        b.Spokes(axle, spokes, flange, 0.021f, bead - deep + 0.002f, balloon ? 0.0014f : 0.0012f, 0.16f, CycleParts.Steel);
        if (disc) b.BrakeDisc(axle + new Vector3(0.0375f, 0, 0), front && balloon ? 0.090f : 0.080f, 0.016f, 0.0022f, 0.024f, 6, CycleParts.Dark);
        if (front) return;
        // the cassette on the drive side, its largest cog inmost
        var cogs = f.Spec.Cassette;
        float x = Drive * (CogX + 0.012f), step = 0.024f / cogs.Length;
        for (int i = 0; i < cogs.Length; i++)
        {
            if (!b.Fine && i % 3 != 0 && i != cogs.Length - 1) continue;
            float pitch = CogRadius(cogs[i]);
            b.Sprocket(axle + new Vector3(x + step * i, 0, 0), cogs[i], pitch, Mathf.Max(0.012f, i == 0 ? 0.012f : CogRadius(cogs[i - 1]) - 0.008f), 0.0018f, i % 2 == 0 ? CycleParts.Steel : CycleParts.Alloy, bothSides: i == cogs.Length - 1);
        }
    }

    private static float CogRadius(int teeth) => teeth * 0.0127f / Mathf.Tau;

    // ---- the drive ----

    private static void RealDrive(CycleParts b, BikeFrame f, BikePalette p)
    {
        var bb = f.BottomBracket;
        var axle = f.RearAxle;
        var cogs = f.Spec.Cassette;
        float big = CogRadius(cogs[^1]), cog = CogRadius(cogs[cogs.Length / 2]), ring = CogRadius(f.Spec.Chainrings[0]);
        // the derailleur: hung from the dropout, its two jockey wheels under the cogs
        var guide = axle + new Vector3(Drive * CogX, -big - 0.026f, 0.008f);
        var tension = guide + new Vector3(0, -0.056f, 0.022f);
        const float jockey = 0.0215f;
        Vector2 Flat(Vector3 v) => new(v.Z, v.Y);
        b.Chain(0.0127f, 0.0062f, 0.0085f, CycleParts.Steel, (Flat(bb), ring, Drive * ChainX), (Flat(axle), cog, Drive * CogX), (Flat(guide), -jockey, Drive * CogX), (Flat(tension), jockey, Drive * CogX));
        foreach (var at in new[] { guide, tension })
        {
            b.Sprocket(at, 11, jockey - 0.001f, 0.005f, 0.003f, CycleParts.Plastic);
            b.Lathe(at, Vector3.Right, 8, CycleParts.Steel, (-0.008f, 0.0005f), (-0.008f, 0.005f), (0.008f, 0.005f), (0.008f, 0.0005f));
        }
        foreach (float s in new[] { -1f, 1f })
        {
            var off = new Vector3(s * 0.0065f, 0, 0);
            b.Pipe([guide + off + new Vector3(0, 0.012f, -0.004f), tension + off + new Vector3(0, -0.012f, 0.004f)], _ => 0.011f, CycleParts.Dark, 8, flat: 0.12f, thin: Vector3.Right);
        }
        var hanger = axle + new Vector3(Drive * 0.056f, -0.022f, -0.006f);
        b.Block(hanger, new Vector3(0.010f, 0.026f, 0.022f), CycleParts.Plastic);
        b.Pipe([hanger + new Vector3(Drive * 0.004f, -0.006f, -0.004f), guide + new Vector3(Drive * 0.020f, 0.012f, -0.012f), guide + new Vector3(Drive * 0.010f, 0.002f, 0f)], _ => 0.012f, CycleParts.Plastic, 8);
        if (f.Spec.Chainrings.Length < 2) return;
        // the front derailleur over the big ring, off the seat tube
        var cage = bb + new Vector3(Drive * ChainX, 0, 0);
        foreach (float s in new[] { -1f, 1f })
            b.Pipe([cage + new Vector3(s * 0.006f, 0, 0) + CycleParts.Way(-0.02f) * (ring + 0.008f), cage + new Vector3(s * 0.006f, 0, 0) + CycleParts.Way(-0.07f) * (ring + 0.006f), cage + new Vector3(s * 0.006f, 0, 0) + CycleParts.Way(-0.12f) * (ring + 0.002f)],
                _ => 0.009f, CycleParts.Dark, 6, flat: 0.12f, thin: Vector3.Right);
        var seat = bb + f.SeatUp * (ring + 0.022f);
        b.Pipe([seat, cage + CycleParts.Way(-0.06f) * (ring + 0.016f)], _ => 0.010f, CycleParts.Plastic, 8);
    }

    /// <summary>Rings, spider and arms at <paramref name="angle"/>; the pedals are apart, they stay level.</summary>
    private static void Crankset(CycleParts b, BikeFrame f, BikePalette p, float angle)
    {
        var bb = f.BottomBracket;
        var arms = CycleParts.Plastic;
        bool two = f.Spec.Chainrings.Length > 1;
        // the pedal's angle runs from level forward and down; Way's from up and forward
        float turn = 0.25f + angle / Mathf.Tau;
        for (int i = 0; i < f.Spec.Chainrings.Length; i++)
        {
            float pitch = CogRadius(f.Spec.Chainrings[i]);
            b.Sprocket(bb + new Vector3(Drive * (ChainX - i * 0.0065f), 0, 0), f.Spec.Chainrings[i], pitch, pitch - (two ? 0.020f : 0.014f), 0.0024f, two && i == 0 ? CycleParts.Dark : CycleParts.Steel);
        }
        float reach = CogRadius(f.Spec.Chainrings[^1]) - 0.008f;
        var spider = bb + new Vector3(Drive * (ChainX + 0.003f), 0, 0);
        for (int i = 0; i < 4; i++)
        {
            var way = CycleParts.Way(turn + 0.125f + i * 0.25f);
            b.Pipe([spider, spider + way * (reach + (two ? 0.012f : 0f))], t => Mathf.Lerp(0.015f, 0.009f, t), arms, 8, flat: 0.35f, thin: Vector3.Right);
        }
        b.Lathe(bb, Vector3.Right, 18, CycleParts.Dark, (-ChainX - 0.008f, 0.019f), (ChainX + 0.008f, 0.019f));
        foreach (int side in new[] { 1, -1 })
        {
            var pedal = f.Pedal(angle, side);
            var hub = bb + new Vector3(side * (ChainX + 0.008f), 0, 0);
            var tip = pedal with { X = side * (ChainX + 0.013f) };
            b.Pipe([hub, hub.Lerp(tip, 0.12f), hub.Lerp(tip, 0.5f), hub.Lerp(tip, 0.94f), tip], t => t < 0.06f ? 0.021f : Mathf.Lerp(0.0175f, 0.0135f, t), arms, 12, flat: 0.5f, thin: Vector3.Right);
            b.Lathe(hub, new Vector3(side, 0, 0), 14, CycleParts.Steel, (0.004f, 0.012f), (0.013f, 0.012f), (0.013f, 0.0005f));
        }
    }

    private static void Pedal(CycleParts b, BikeFrame f, BikePalette p, Vector3 at, int side)
    {
        // at the ball of the foot, as the low-poly one: 2 cm out of the pedal's point
        var middle = at + new Vector3(side * 0.024f, 0, 0);
        b.Pipe(at - new Vector3(side * 0.006f, 0, 0), at + new Vector3(side * 0.05f, 0, 0), 0.006f, CycleParts.Steel, 8);
        if (f.Spec.Upright)
        {
            b.Block(middle, new Vector3(0.030f, 0.020f, 0.060f), CycleParts.Dark);
            foreach (float z in new[] { -0.040f, 0.040f }) b.Block(middle + new Vector3(side * 0.004f, 0, z), new Vector3(0.074f, 0.022f, 0.016f), CycleParts.Rubber);
            foreach (float z in new[] { -0.049f, 0.049f }) b.Block(middle + new Vector3(side * 0.004f, 0, z), new Vector3(0.040f, 0.010f, 0.004f), new Color(1f, 0.55f, 0.08f));
            return;
        }
        b.Hull(CycleParts.Plastic, new CycleParts.Slice(middle + new Vector3(0, 0, -0.030f), 0.016f, 0.006f, 0.006f), new CycleParts.Slice(middle, 0.028f, 0.007f, 0.008f, 3f),
            new CycleParts.Slice(middle + new Vector3(0, 0, 0.034f), 0.012f, 0.004f, 0.006f));
        b.Block(middle + new Vector3(0, 0.006f, 0.004f), new Vector3(0.036f, 0.003f, 0.018f), CycleParts.Steel);
    }

    // ---- the road bike ----

    private static void RealRoad(CycleParts b, BikeFrame f, BikePalette p)
    {
        var paint = Paint(p.Frame);
        Vector3 bb = f.BottomBracket, top = f.HeadTop - f.SteererUp * 0.020f, low = f.HeadBottom + f.SteererUp * 0.030f;
        // the tubes swell into their joints, as a carbon lay-up does
        static float Flare(float t, float a, float b, float at0, float at1) => Mathf.Lerp(a, b, t) + at0 * Mathf.Pow(1f - t, 14f) + at1 * Mathf.Pow(t, 14f);
        Vector3[] Line(Vector3 from, Vector3 to) => b.Fine ? [from, from.Lerp(to, 0.05f), from.Lerp(to, 0.13f), from.Lerp(to, 0.87f), from.Lerp(to, 0.95f), to] : [from, from.Lerp(to, 0.10f), from.Lerp(to, 0.90f), to];
        b.Pipe(Line(bb, f.SeatCluster + f.SeatUp * 0.012f), t => Flare(t, 0.0190f, 0.0165f, 0.006f, 0.003f), paint, 18);
        b.Pipe(Line(f.SeatCluster - f.SeatUp * 0.012f, top), t => Flare(t, 0.0160f, 0.0185f, 0.003f, 0.007f), paint, 18, flat: 0.92f);
        b.Pipe(Line(bb, low), t => Flare(t, 0.0270f, 0.0235f, 0.005f, 0.005f), paint, 18);
        b.Pipe([f.HeadBottom - f.SteererUp * 0.012f, f.HeadBottom + f.SteererUp * 0.02f, f.HeadTop - f.SteererUp * 0.03f, f.HeadTop], t => Mathf.Lerp(0.0265f, 0.0215f, Mathf.SmoothStep(0f, 1f, t)), paint, 20);
        b.Lathe(bb, Vector3.Right, 22, paint, (-0.043f, 0.0005f), (-0.043f, 0.0215f), (-0.030f, 0.0265f), (0.030f, 0.0265f), (0.043f, 0.0215f), (0.043f, 0.0005f));
        Lettering(b, bb, low, 0.0274f, 0.0244f, 0.46f, 0.034f, Maker(f.Spec), p.Decal);
        Bottle(b, bb, low, f, p);

        var stayTop = f.SeatCluster - f.SeatUp * 0.030f;
        foreach (float side in new[] { -1f, 1f })
        {
            var axle = f.RearAxle + new Vector3(side * 0.062f, 0, 0);
            var foot = bb + new Vector3(side * 0.030f, -0.002f, -0.012f);
            // out past the tyre early, then straight back to the axle
            b.Pipe(b.Bend(0.05f, foot, bb + new Vector3(side * 0.040f, 0f, -0.075f), axle + new Vector3(side * -0.002f, 0f, 0.030f), axle), t => Mathf.Lerp(0.0145f, 0.0095f, t), paint, 12);
            b.Pipe(b.Bend(0.05f, stayTop + new Vector3(side * 0.006f, 0, 0), stayTop + new Vector3(side * 0.030f, -0.055f, -0.035f), axle + new Vector3(0, 0.030f, 0.012f), axle), t => Mathf.Lerp(0.0100f, 0.0080f, t), paint, 12);
            Dropout(b, axle, side, paint);
        }
        Caliper(b, f.RearAxle, 0.0375f, 0.080f, -20f + 90f + 20f);

        // the post, its clamp, and the saddle on two rails
        float rail = f.SaddleTop.Y - 0.045f;
        var postTop = f.SeatCluster + f.SeatUp * ((rail - f.SeatCluster.Y) / f.SeatUp.Y);
        b.Pipe(f.SeatCluster, postTop, 0.0137f, CycleParts.Plastic, 16);
        b.Lathe(f.SeatCluster + f.SeatUp * 0.012f, f.SeatUp, 18, CycleParts.Plastic, (0f, 0.0195f), (0.010f, 0.0195f), (0.012f, 0.0140f));
        RealSaddle(b, f.SaddleTop, 0.066f, 0.017f, -0.090f, 0.150f, 0.006f, postTop);
        Hoses(b, f);
    }

    private static string Maker(BicycleSpec spec) => spec.Name.Split(' ')[0].ToUpperInvariant();

    /// <summary>The maker's name along a tube, on both its flanks, reading the right way on each.</summary>
    private static void Lettering(CycleParts b, Vector3 from, Vector3 to, float r0, float r1, float at, float height, string text, Color colour)
    {
        var way = (to - from).Normalized();
        float length = from.DistanceTo(to);
        foreach (float side in new[] { 1f, -1f })
        {
            var flank = new Vector3(side, 0, 0);
            var up = way.Cross(flank).Normalized();
            if (up.Y < 0f) up = -up;
            // from the rider's right the front is on the right, from the left on the left
            float run = -side;
            b.Letter(text, (x, y) =>
            {
                float t = at + run * x * height / length, r = Mathf.Lerp(r0, r1, t), a = y * height / r;
                var outward = flank * Mathf.Cos(a) + up * Mathf.Sin(a);
                return (from + way * (t * length) + outward * r, outward);
            }, colour);
        }
    }

    /// <summary>A bottle in its cage on the down tube.</summary>
    private static void Bottle(CycleParts b, Vector3 bb, Vector3 low, BikeFrame f, BikePalette p)
    {
        var way = (low - bb).Normalized();
        var over = Vector3.Right.Cross(way).Normalized();
        if (over.Y < 0f) over = -over;
        var foot = bb + way * 0.125f + over * 0.066f;
        b.Lathe(foot, way, 18, k => k < 5 ? new Color(0.86f, 0.88f, 0.90f) : CycleParts.Plastic, (0f, 0.0005f), (0f, 0.031f), (0.004f, 0.0355f), (0.105f, 0.0355f), (0.112f, 0.032f), (0.150f, 0.033f), (0.156f, 0.029f), (0.162f, 0.012f), (0.178f, 0.010f), (0.180f, 0.0005f));
        foreach (float side in new[] { -1f, 1f })
            b.Pipe(b.Bend(0.02f, foot + way * 0.10f - over * 0.040f, foot + way * 0.075f + new Vector3(side * 0.038f, 0, 0), foot + way * 0.015f + new Vector3(side * 0.034f, 0, 0) + over * 0.012f, foot - way * 0.004f), 0.0026f, CycleParts.Plastic, 5, caps: false);
    }

    /// <summary>A frame's end round the axle, with the through axle's head.</summary>
    private static void Dropout(CycleParts b, Vector3 axle, float side, Color paint) =>
        b.Lathe(axle, new Vector3(side, 0, 0), 14, k => k < 3 ? paint : CycleParts.Dark, (-0.006f, 0.0005f), (-0.006f, 0.0150f), (0.005f, 0.0150f), (0.007f, 0.0120f), (0.007f, 0.0080f), (0.010f, 0.0075f), (0.010f, 0.0005f));

    /// <summary>A disc's caliper, on the frame <paramref name="deg"/> round the axle (0 up, forward positive).</summary>
    private static void Caliper(CycleParts b, Vector3 axle, float x, float disc, float deg)
    {
        var way = CycleParts.Way(deg / 360f);
        var round = new Vector3(1, 0, 0).Cross(way);
        b.Block(axle + new Vector3(x + 0.004f, 0, 0) + way * (disc - 0.004f), new Vector3(0.032f, 0.030f, 0.044f), CycleParts.Plastic, new Basis(way.Cross(round), way, round), 0.3f);
    }

    /// <summary>
    /// A saddle under the sit bones at <paramref name="top"/>: domed, waisted into a nose, its shell and two rails under it.
    /// </summary>
    private static void RealSaddle(CycleParts b, Vector3 top, float wide, float nose, float back, float front, float channel, Vector3 clamp)
    {
        float deep = wide * 0.45f;
        float Half(float t)
        {
            // from the back: rounded off, widest at a fifth, waisted to the nose
            float round = t < 0.12f ? Mathf.Sqrt(1f - Mathf.Pow(1f - t / 0.12f, 2f)) * 0.35f + 0.65f : 1f;
            float w = Mathf.Lerp(wide, nose, Mathf.SmoothStep(0.18f, 0.72f, t)) * round;
            return t > 0.93f ? w * Mathf.Sqrt(Mathf.Max(1f - Mathf.Pow((t - 0.93f) / 0.07f, 2f), 0.02f)) : w;
        }
        Vector3 On(float t, float s)
        {
            float u = s * 2f - 1f, a = Mathf.Abs(u), w = Half(t);
            float y = -0.006f * Mathf.Sin(t * Mathf.Pi) + 0.008f * Mathf.Pow(1f - t, 3f) - Mathf.Lerp(deep, 0.022f, t) * Mathf.Pow(a, 3.4f);
            if (a < 0.16f && t is > 0.1f and < 0.8f) y -= channel * (1f - a / 0.16f);
            return top + new Vector3(Mathf.Sin(u * Mathf.Pi * 0.5f) * w, y - 0.006f, Mathf.Lerp(back, front, t));
        }
        b.Panel(13, 11, On, 0.010f, top + new Vector3(0, -0.2f, 0.02f), (_, _) => CycleParts.Rubber, CycleParts.Plastic, mirror: false);
        foreach (float side in new[] { -0.022f, 0.022f })
            b.Pipe(b.Bend(0.03f, top + new Vector3(side * 0.9f, -0.022f, back + 0.030f), new Vector3(side, clamp.Y + 0.004f, top.Z - 0.045f), new Vector3(side, clamp.Y + 0.004f, top.Z + 0.045f), top + new Vector3(side * 0.35f, -0.026f, front - 0.030f)), 0.0035f, CycleParts.Steel, 6);
        b.Block(new Vector3(0, clamp.Y, clamp.Z), new Vector3(0.056f, 0.022f, 0.040f), CycleParts.Dark);
    }

    // ---- the steered part ----

    private static void RealFront(CycleParts b, BikeFrame f, BikePalette p)
    {
        RealWheel(b, f, f.FrontAxle, p, front: true);
        if (f.Spec.Kit is { } kit) { RealTrekkingFront(b, f, p, kit); return; }
        var paint = Paint(p.Frame);
        var crown = f.HeadBottom - f.SteererUp * 0.022f;
        b.Hull(paint, new CycleParts.Slice(f.HeadBottom - f.SteererUp * 0.013f, 0.026f, 0.026f, 0.026f, 2f), new CycleParts.Slice(crown, 0.040f, 0.024f, 0.022f, 2.6f), new CycleParts.Slice(crown - f.SteererUp * 0.012f, 0.046f, 0.018f, 0.018f, 3f));
        foreach (float side in new[] { -1f, 1f })
        {
            var axle = f.FrontAxle + new Vector3(side * 0.050f, 0, 0);
            // blades that leave the crown along the steerer and sweep forward to the axle
            var from = crown + new Vector3(side * 0.036f, 0, 0);
            var knee = from.Lerp(axle, 0.62f) - new Vector3(0, 0, 0.006f);
            b.Pipe(b.Bend(0.12f, from, knee, axle), t => Mathf.Lerp(0.0185f, 0.0095f, t), paint, 14, flat: 0.62f, thin: Vector3.Right);
            Dropout(b, axle, side, paint);
        }
        Caliper(b, f.FrontAxle, 0.0375f, 0.080f, -50f);
        b.Pipe(b.Bend(0.04f, f.FrontAxle + new Vector3(0.043f, 0, 0) + CycleParts.Way(-50f / 360f) * 0.095f, crown + new Vector3(0.046f, -0.10f, 0.012f), crown + new Vector3(0.030f, 0.010f, 0.026f)), 0.0024f, CycleParts.Rubber, 5, caps: false);
        RealDropBar(b, f, p);
    }

    /// <summary>Spacers, stem, a drop bar wrapped in tape, and the hoods with their levers.</summary>
    private static void RealDropBar(CycleParts b, BikeFrame f, BikePalette p)
    {
        var black = CycleParts.Plastic;
        RealStem(b, f, black);
        float half = f.Hood.X;
        const float bar = 0.0120f, tape = 0.0155f;
        foreach (float side in new[] { -1f, 1f })
        {
            var hood = f.Hood with { X = side * half };
            var drop = f.Drop with { X = side * (half + 0.008f) };
            var clamp = f.BarClamp;
            b.Pipe([clamp, clamp + new Vector3(side * 0.030f, 0, 0), clamp + new Vector3(side * 0.050f, 0, 0), clamp + new Vector3(side * 0.085f, 0, 0)], t => t < 0.5f ? 0.0158f : bar, black, 14);
            var reach = new Vector3(side * half, hood.Y - 0.022f, hood.Z - 0.018f);
            var turn = new Vector3(side * (half + 0.004f), Mathf.Lerp(hood.Y, drop.Y, 0.50f), hood.Z + 0.022f);
            var low = new Vector3(side * (half + 0.008f), drop.Y + 0.006f, Mathf.Lerp(hood.Z, drop.Z, 0.30f));
            var path = b.Bend(0.045f, clamp + new Vector3(side * 0.080f, 0, 0), clamp + new Vector3(side * half, 0.002f, 0.004f), reach, turn, low, drop + new Vector3(0, -0.004f, -0.045f));
            b.Pipe(path, tape, CycleParts.Rubber, 12);
            b.Lathe(path[^1], path[^1] - path[^2], 12, CycleParts.Dark, (-0.001f, 0.0160f), (0.004f, 0.0150f), (0.005f, 0.0005f));

            // the hood: a rubber body over the bar's bend, its horn up at the front, the lever hung from it
            var back = hood + new Vector3(0, -0.012f, -0.040f);
            b.Hull(CycleParts.Rubber, new CycleParts.Slice(back, 0.0165f, 0.0165f, 0.0165f, 2f), new CycleParts.Slice(hood + new Vector3(0, -0.012f, -0.008f), 0.0165f, 0.017f, 0.022f, 2.4f),
                new CycleParts.Slice(hood + new Vector3(0, -0.006f, 0.026f), 0.0160f, 0.019f, 0.026f, 2.4f), new CycleParts.Slice(hood + new Vector3(0, 0.004f, 0.050f), 0.0135f, 0.018f, 0.020f, 2.2f));
            var pivot = hood + new Vector3(0, -0.012f, 0.050f);
            b.Pipe(b.Bend(0.05f, pivot, pivot + new Vector3(side * 0.003f, -0.050f, 0.012f), pivot + new Vector3(side * 0.012f, -0.115f, -0.018f)), t => Mathf.Lerp(0.0115f, 0.0065f, t), CycleParts.Dark, 10, flat: 0.45f, thin: Vector3.Forward);
            b.Pipe(b.Bend(0.04f, pivot + new Vector3(side * -0.004f, -0.012f, -0.012f), pivot + new Vector3(side * -0.002f, -0.055f, -0.006f), pivot + new Vector3(side * 0.004f, -0.080f, -0.020f)), t => 0.008f, CycleParts.Plastic, 8, flat: 0.4f, thin: Vector3.Forward);
        }
    }

    private static void RealStem(CycleParts b, BikeFrame f, Color colour)
    {
        b.Lathe(f.HeadTop, f.SteererUp, 20, CycleParts.Plastic, (0f, 0.0215f), (0.006f, 0.0190f), (f.HeadTop.DistanceTo(f.StemBase), 0.0175f));
        var clamp = f.StemBase + f.SteererUp * 0.020f;
        b.Lathe(f.StemBase, f.SteererUp, 20, colour, (0f, 0.0005f), (0f, 0.0195f), (0.040f, 0.0195f), (0.042f, 0.0160f), (0.044f, 0.0005f));
        var way = (f.BarClamp - clamp).Normalized();
        b.Pipe([clamp, clamp.Lerp(f.BarClamp, 0.35f), f.BarClamp - way * 0.012f], t => Mathf.Lerp(0.0185f, 0.0165f, t), colour, 14, caps: false);
        b.Lathe(f.BarClamp, Vector3.Right, 18, colour, (-0.022f, 0.0150f), (-0.022f, 0.0205f), (0.022f, 0.0205f), (0.022f, 0.0150f));
        foreach (float x in new[] { -0.014f, 0.014f })
            foreach (float y in new[] { -0.013f, 0.013f })
                b.Lathe(f.BarClamp + new Vector3(x, 0, 0) + way * 0.018f + way.Cross(Vector3.Right) * y, way, 6, CycleParts.Steel, (0f, 0.0030f), (0.004f, 0.0030f), (0.004f, 0.0002f));
    }

    /// <summary>The hoses from the bars into the frame: they hang, so they are left to a loop ahead of the head tube.</summary>
    private static void Hoses(CycleParts b, BikeFrame f)
    {
        // the rear brake's, out of the chainstay to its caliper
        b.Pipe(b.Bend(0.03f, f.RearAxle + new Vector3(0.056f, 0.006f, 0.16f), f.RearAxle + new Vector3(0.050f, 0.030f, 0.12f), f.RearAxle + new Vector3(0.044f, 0.016f, 0.098f)), 0.0024f, CycleParts.Rubber, 5, caps: false);
    }

    // ---- the trekking pedelec ----

    private static void RealTrekking(CycleParts b, BikeFrame f, BikePalette p)
    {
        var paint = Paint(p.Frame);
        var kit = f.Spec.Kit;
        Vector3 bb = f.BottomBracket, front = f.HeadTop - f.SteererUp * 0.030f, low = f.HeadBottom + f.SteererUp * 0.034f;
        static float Flare(float t, float a, float b, float at0, float at1) => Mathf.Lerp(a, b, t) + at0 * Mathf.Pow(1f - t, 14f) + at1 * Mathf.Pow(t, 14f);
        Vector3[] Line(Vector3 from, Vector3 to) => b.Fine ? [from, from.Lerp(to, 0.05f), from.Lerp(to, 0.13f), from.Lerp(to, 0.87f), from.Lerp(to, 0.95f), to] : [from, from.Lerp(to, 0.10f), from.Lerp(to, 0.90f), to];
        b.Pipe(Line(bb + f.SeatUp * 0.055f, f.SeatCluster + f.SeatUp * 0.014f), t => Flare(t, 0.0205f, 0.0180f, 0.006f, 0.003f), paint, 18);
        if (f.Spec.FrameStyle == BikeFrameStyle.LowFrame)
        {
            // the Open's low tube, from the head down beside the battery and up into the seat tube
            var from = f.HeadTop - f.SteererUp * 0.075f;
            var to = bb + f.SeatUp * 0.17f;
            var bend = from + (to - from) * 0.55f + new Vector3(0, -0.085f, 0);
            b.Pipe(b.Bend(0.22f, from, bend, to), t => Flare(t, 0.0245f, 0.0235f, 0.004f, 0.005f), paint, 18);
            b.Pipe(Line(bb + f.SeatUp * 0.06f, bb + f.SeatUp * 0.24f), t => Mathf.Lerp(0.0255f, 0.0200f, t), paint, 18);
        }
        else b.Pipe(Line(f.SeatCluster - f.SeatUp * 0.014f, front), t => Flare(t, 0.0205f, 0.0240f, 0.003f, 0.006f), paint, 18);
        b.Pipe([f.HeadBottom - f.SteererUp * 0.016f, f.HeadBottom + f.SteererUp * 0.03f, f.HeadTop - f.SteererUp * 0.03f, f.HeadTop + f.SteererUp * 0.004f], t => Mathf.Lerp(0.0315f, 0.0260f, Mathf.SmoothStep(0f, 1f, t)), paint, 20);

        // the down tube round its battery: tall and flat-sided, the battery's black cover let into its top
        var foot = bb + new Vector3(0, 0.020f, 0.060f);
        b.Hull((t, a) => t is > 0.10f and < 0.84f && (a < 0.11f || a > 0.89f) ? CycleParts.Plastic : paint,
            new CycleParts.Slice(foot, 0.0380f, 0.044f, 0.044f, 3.4f), new CycleParts.Slice(foot.Lerp(low, 0.33f), 0.0370f, 0.043f, 0.043f, 3.6f),
            new CycleParts.Slice(foot.Lerp(low, 0.70f), 0.0350f, 0.041f, 0.041f, 3.4f), new CycleParts.Slice(foot.Lerp(low, 0.92f), 0.0290f, 0.036f, 0.034f, 2.8f), new CycleParts.Slice(low, 0.0240f, 0.030f, 0.028f, 2.4f));
        var way = (low - foot).Normalized();
        foreach (float side in new[] { 1f, -1f })
        {
            var up = way.Cross(new Vector3(side, 0, 0)).Normalized();
            if (up.Y < 0f) up = -up;
            b.Letter(Maker(f.Spec), (x, y) =>
            {
                float t = 0.47f - side * x * 0.040f / foot.DistanceTo(low);
                return (foot.Lerp(low, t) + new Vector3(side * Mathf.Lerp(0.0374f, 0.0352f, Mathf.Clamp((t - 0.1f) / 0.6f, 0f, 1f)), 0, 0) + up * (y * 0.040f - 0.004f), new Vector3(side, 0, 0));
            }, p.Decal, 0.0016f);
        }

        // the motor: a cast body under the bracket, its round covers on either side
        var over = Vector3.Right.Cross(way).Normalized();
        if (over.Y < 0f) over = -over;
        b.Hull(CycleParts.Plastic, new CycleParts.Slice(bb - way * 0.050f - over * 0.006f, 0.036f, 0.044f, 0.040f, 3f), new CycleParts.Slice(bb + way * 0.020f - over * 0.012f, 0.040f, 0.058f, 0.058f, 3f), new CycleParts.Slice(bb + way * 0.100f - over * 0.006f, 0.037f, 0.040f, 0.044f, 3f));
        foreach (float side in new[] { -1f, 1f })
            b.Lathe(bb + way * 0.030f, new Vector3(side, 0, 0), 24, k => k < 2 ? CycleParts.Dark : CycleParts.Plastic, (0.036f, 0.060f), (0.0435f, 0.058f), (0.0455f, 0.050f), (0.0445f, 0.034f), (0.0445f, 0.0005f));

        var stayTop = f.SeatCluster - f.SeatUp * 0.045f;
        foreach (float side in new[] { -1f, 1f })
        {
            var axle = f.RearAxle + new Vector3(side * 0.066f, 0, 0);
            b.Pipe(b.Bend(0.06f, bb + new Vector3(side * 0.036f, 0.012f, -0.040f), bb + new Vector3(side * 0.050f, 0.010f, -0.115f), axle + new Vector3(0, 0.002f, 0.050f), axle), t => Mathf.Lerp(0.0170f, 0.0115f, t), paint, 14);
            b.Pipe(b.Bend(0.06f, stayTop + new Vector3(side * 0.010f, 0, 0), stayTop + new Vector3(side * 0.044f, -0.060f, -0.050f), axle + new Vector3(0, 0.040f, 0.016f), axle), t => Mathf.Lerp(0.0120f, 0.0100f, t), paint, 12);
            Dropout(b, axle, side, paint);
        }
        Caliper(b, f.RearAxle, 0.0375f, 0.080f, 40f);

        if (kit is { Kickstand: true })
        {
            var stand = f.RearAxle + new Vector3(0.078f, -0.012f, 0.120f);
            b.Block(stand, new Vector3(0.026f, 0.030f, 0.034f), CycleParts.Plastic);
            b.Pipe([stand, stand + new Vector3(0.010f, -0.020f, -0.10f), stand + new Vector3(0.010f, -0.030f, -0.27f)], t => Mathf.Lerp(0.0085f, 0.0070f, t), CycleParts.Plastic, 8);
        }
        if (kit is { Rack: true }) RealRack(b, f, stayTop, kit.Lights);
        if (kit is { Fenders: true })
        {
            b.Mudguard(f.RearAxle, f.WheelRadius + 0.024f, f.Spec.TyreWidth * 0.5f + 0.009f, 0.018f, 46f, -112f, CycleParts.Plastic);
            Stays(b, f.RearAxle, f.WheelRadius, 0.064f, f.Spec.TyreWidth, -98f, -52f);
        }

        float rail = f.SaddleTop.Y - 0.058f;
        var postTop = f.SeatCluster + f.SeatUp * ((rail - f.SeatCluster.Y) / f.SeatUp.Y);
        if (kit is { SuspensionSeatpost: true })
        {
            var mid = f.SeatCluster + (postTop - f.SeatCluster) * 0.55f;
            b.Pipe(f.SeatCluster, mid, 0.0157f, CycleParts.Plastic, 16);
            b.Lathe(mid, f.SeatUp, 18, CycleParts.Rubber, (-0.004f, 0.0165f), (0f, 0.0200f), (0.010f, 0.0180f), (0.020f, 0.0200f), (0.030f, 0.0180f), (0.040f, 0.0195f), (0.044f, 0.0150f));
            b.Pipe(mid + f.SeatUp * 0.04f, postTop, 0.0140f, CycleParts.Steel, 14);
        }
        else b.Pipe(f.SeatCluster, postTop, 0.0157f, CycleParts.Plastic, 16);
        b.Lathe(f.SeatCluster + f.SeatUp * 0.012f, f.SeatUp, 18, CycleParts.Plastic, (0f, 0.0215f), (0.012f, 0.0215f), (0.014f, 0.0155f));
        RealSaddle(b, f.SaddleTop, 0.094f, 0.024f, -0.120f, 0.150f, 0.004f, postTop);
    }

    /// <summary>A mudguard's wire stays, a pair at each angle, meeting at the axle.</summary>
    private static void Stays(CycleParts b, Vector3 axle, float radius, float x, float tyre, params float[] degrees)
    {
        if (b.Bare) return;
        foreach (float deg in degrees)
            foreach (float side in new[] { -1f, 1f })
            {
                var end = axle + CycleParts.Way(deg / 360f) * (radius + 0.010f) + new Vector3(side * (tyre * 0.5f + 0.010f), 0, 0);
                b.Pipe(b.Bend(0.03f, axle + new Vector3(side * x, 0.012f, 0), axle.Lerp(end, 0.75f) with { X = side * x * 0.8f }, end), 0.0021f, CycleParts.Steel, 5, caps: false);
            }
    }

    private static void RealRack(CycleParts b, BikeFrame f, Vector3 stayTop, bool light)
    {
        float y = f.RearAxle.Y + f.WheelRadius + 0.075f, front = stayTop.Z - 0.030f, back = f.RearAxle.Z - 0.160f;
        const float Half = 0.060f;
        var black = CycleParts.Plastic;
        // the platform: one tube round it, three cross bars and two slats
        b.Pipe(b.Bend(0.03f, new Vector3(-Half * 0.6f, y, front), new Vector3(-Half, y, front - 0.06f), new Vector3(-Half, y, back), new Vector3(Half, y, back), new Vector3(Half, y, front - 0.06f), new Vector3(Half * 0.6f, y, front), new Vector3(-Half * 0.6f, y, front)), 0.0055f, black, 8, caps: false);
        for (int i = 1; i <= 3; i++)
        {
            float z = Mathf.Lerp(front, back, i / 4f);
            b.Pipe(new Vector3(-Half, y, z), new Vector3(Half, y, z), 0.0042f, black, 6, caps: false);
        }
        foreach (float side in new[] { -1f, 1f })
        {
            float x = side * Half;
            b.Block(new Vector3(side * 0.020f, y + 0.002f, (front + back) * 0.5f - 0.01f), new Vector3(0.014f, 0.005f, (front - back) * 0.86f), black);
            var foot = f.RearAxle + new Vector3(side * 0.074f, 0.022f, -0.012f);
            b.Pipe(b.Bend(0.04f, new Vector3(x, y, back + 0.030f), new Vector3(side * 0.082f, y - 0.09f, back + 0.050f), foot), 0.0050f, black, 8);
            b.Pipe(b.Bend(0.04f, new Vector3(x, y, back + 0.150f), new Vector3(side * 0.082f, y - 0.09f, back + 0.135f), foot), 0.0050f, black, 8);
            b.Pipe(new Vector3(x * 0.6f, y, front), stayTop + new Vector3(side * 0.028f, -0.020f, -0.016f), 0.0040f, black, 6);
        }
        if (!light) return;
        var lamp = new Vector3(0, y - 0.018f, back - 0.010f);
        b.Block(lamp + new Vector3(0, 0, 0.004f), new Vector3(0.088f, 0.034f, 0.018f), black);
        b.Block(lamp - new Vector3(0, 0, 0.007f), new Vector3(0.078f, 0.024f, 0.010f), new Color(0.55f, 0.03f, 0.03f));
    }

    private static void RealTrekkingFront(CycleParts b, BikeFrame f, BikePalette p, BikeKit kit)
    {
        var black = CycleParts.Plastic;
        var crown = f.HeadBottom - f.SteererUp * 0.032f;
        foreach (float side in new[] { -1f, 1f })
        {
            var top = crown + new Vector3(side * 0.058f, 0, 0);
            var axle = f.FrontAxle + new Vector3(side * 0.058f, 0, 0);
            if (kit.SuspensionFork > 0f)
            {
                // stanchions into the lowers, a wiper at the join, the lowers' foot ahead of their line at the axle
                var way = (axle - top).Normalized();
                var knee = top.Lerp(axle, 0.40f);
                b.Pipe(top - way * 0.018f, knee + way * 0.02f, 0.0142f, CycleParts.Polished, 16);
                b.Lathe(knee, way, 18, CycleParts.Rubber, (-0.010f, 0.0145f), (-0.008f, 0.0185f), (0.004f, 0.0215f), (0.012f, 0.0215f));
                b.Pipe([knee + way * 0.006f, knee + way * 0.06f, top.Lerp(axle, 0.85f), axle], t => t < 0.3f ? 0.0205f : Mathf.Lerp(0.0190f, 0.0135f, t), black, 16);
            }
            else b.Pipe([top, axle], t => Mathf.Lerp(0.0190f, 0.0110f, t), Paint(p.Frame), 14);
            Dropout(b, axle, side, black);
        }
        b.Hull(black, new CycleParts.Slice(crown + new Vector3(-0.072f, 0, 0), 0.016f, 0.017f, 0.017f), new CycleParts.Slice(crown + new Vector3(-0.030f, 0.006f, 0), 0.019f, 0.017f, 0.015f), new CycleParts.Slice(crown + new Vector3(0, 0.008f, 0), 0.025f, 0.017f, 0.014f),
            new CycleParts.Slice(crown + new Vector3(0.030f, 0.006f, 0), 0.019f, 0.017f, 0.015f), new CycleParts.Slice(crown + new Vector3(0.072f, 0, 0), 0.016f, 0.017f, 0.017f));
        if (kit.SuspensionFork > 0f)
        {
            var arch = f.FrontAxle + CycleParts.Way(-4f / 360f) * (f.WheelRadius + 0.042f);
            var foot = crown.Lerp(f.FrontAxle, 0.46f);
            b.Pipe(b.Bend(0.05f, foot + new Vector3(-0.058f, 0, 0), arch + new Vector3(-0.050f, 0, 0), arch + new Vector3(0.050f, 0, 0), foot + new Vector3(0.058f, 0, 0)), _ => 0.011f, black, 10, flat: 0.6f, thin: Vector3.Up);
        }
        Caliper(b, f.FrontAxle, 0.0375f, 0.090f, -50f);
        if (kit.Fenders)
        {
            b.Mudguard(f.FrontAxle, f.WheelRadius + 0.024f, f.Spec.TyreWidth * 0.5f + 0.009f, 0.018f, 48f, -118f, black);
            Stays(b, f.FrontAxle, f.WheelRadius, 0.062f, f.Spec.TyreWidth, -104f);
        }
        if (kit.Lights)
        {
            var lamp = crown + new Vector3(0, 0.004f, 0.070f);
            b.Pipe(crown + new Vector3(0, 0.004f, 0.012f), lamp - new Vector3(0, 0, 0.012f), 0.007f, black, 8);
            b.Lathe(lamp, new Vector3(0, -0.06f, 1f), 20, k => k < 4 ? black : k < 5 ? CycleParts.Alloy : new Color(0.86f, 0.88f, 0.90f), (-0.024f, 0.0005f), (-0.022f, 0.012f), (-0.008f, 0.026f), (0.014f, 0.030f), (0.018f, 0.030f), (0.0175f, 0.026f), (0.021f, 0.014f), (0.022f, 0.0005f));
        }
        RealRiser(b, f, p);
    }

    private static void RealRiser(CycleParts b, BikeFrame f, BikePalette p)
    {
        var black = CycleParts.Plastic;
        RealStem(b, f, black);
        // the display, on the clamp
        var tilt = new Basis(Vector3.Right, -0.5f);
        b.Block(f.BarClamp + new Vector3(0, 0.036f, -0.012f), new Vector3(0.060f, 0.012f, 0.046f), black, tilt);
        b.Block(f.BarClamp + new Vector3(0, 0.036f, -0.012f) + tilt * new Vector3(0, 0.0055f, 0), new Vector3(0.050f, 0.004f, 0.036f), CycleParts.Lens, tilt);
        float half = f.Hood.X, rise = f.Hood.Y - f.BarClamp.Y, sweep = f.Hood.Z - f.BarClamp.Z;
        foreach (float x in new[] { -1f, 1f })
        {
            var gripIn = new Vector3(x * (half - 0.065f), f.Hood.Y, f.Hood.Z + 0.020f);
            var gripOut = new Vector3(x * (half + 0.060f), f.Hood.Y - 0.004f, f.Hood.Z - 0.016f);
            b.Pipe(b.Bend(0.07f, f.BarClamp, f.BarClamp + new Vector3(x * 0.050f, 0, 0), f.BarClamp + new Vector3(x * 0.15f, rise * 0.78f, sweep * 0.15f), gripIn, gripOut), t => t < 0.09f ? 0.0158f : 0.0115f, black, 14);
            // the grip, a wing for the heel of the hand behind it, a collar at its inside
            b.Pipe([gripIn, gripIn.Lerp(gripOut, 0.1f), gripIn.Lerp(gripOut, 0.6f), gripOut], t => Mathf.Lerp(0.0165f, 0.0180f, t), CycleParts.Rubber, 14);
            var wing = gripIn.Lerp(gripOut, 0.74f) + new Vector3(0, -0.002f, -0.018f);
            b.Hull(CycleParts.Rubber, new CycleParts.Slice(gripIn.Lerp(gripOut, 0.40f) + new Vector3(0, 0, -0.008f), 0.012f, 0.008f, 0.008f), new CycleParts.Slice(wing, 0.022f, 0.008f, 0.008f), new CycleParts.Slice(gripOut + new Vector3(0, 0, -0.014f), 0.020f, 0.009f, 0.009f));
            b.Lathe(gripIn, gripOut - gripIn, 14, CycleParts.Dark, (-0.008f, 0.0120f), (-0.008f, 0.0175f), (0.001f, 0.0175f), (0.001f, 0.0160f));
            // the brake's clamp and cylinder, its lever out over the grip, its hose down to the head
            var lever = gripIn + new Vector3(x * -0.014f, 0.002f, 0.012f);
            b.Block(lever, new Vector3(0.022f, 0.024f, 0.034f), black);
            b.Pipe(lever + new Vector3(x * -0.012f, -0.002f, 0.020f), lever + new Vector3(x * 0.036f, -0.004f, 0.024f), 0.0090f, black, 10);
            b.Pipe(b.Bend(0.03f, lever + new Vector3(x * 0.020f, -0.004f, 0.026f), lever + new Vector3(x * 0.045f, -0.010f, 0.050f), lever + new Vector3(x * 0.115f, -0.018f, 0.036f)), t => Mathf.Lerp(0.0085f, 0.0065f, t), CycleParts.Dark, 8, flat: 0.5f, thin: Vector3.Up);
            var neck = f.HeadBottom + f.SteererUp * 0.05f + new Vector3(x * 0.022f, 0, 0.026f);
            b.Pipe(b.Bend(0.10f, lever + new Vector3(x * -0.012f, -0.002f, 0.020f), new Vector3(x * 0.090f, f.BarClamp.Y + 0.03f, f.BarClamp.Z + 0.085f), new Vector3(x * 0.030f, f.HeadTop.Y - 0.02f, f.HeadTop.Z + 0.085f), neck), 0.0025f, CycleParts.Rubber, 5, caps: false);
        }
        // the Bosch remote at the left grip
        b.Block(RemoteAt(f), new Vector3(0.030f, 0.020f, 0.028f), black);
        foreach (float z in new[] { -0.007f, 0.007f }) b.Block(RemoteAt(f) + new Vector3(0, 0.010f, z), new Vector3(0.012f, 0.004f, 0.009f), CycleParts.Dark);
        // the bell on the other side
        b.Lathe(new Vector3(-f.Hood.X + 0.095f, f.Hood.Y + 0.010f, f.Hood.Z + 0.020f), Vector3.Up, 16, CycleParts.Polished, (0f, 0.0160f), (0.006f, 0.0155f), (0.012f, 0.0110f), (0.015f, 0.0005f));
    }
}
