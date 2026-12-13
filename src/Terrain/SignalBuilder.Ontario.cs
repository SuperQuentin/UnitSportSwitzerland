using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// North American signals across the junction (#2223, Ontario P6a of #2183; <see cref="SignalPlan.FarSide"/>), as London, Ontario
/// builds them: a galvanised round pole on each approach's far-right corner, a round tapered mast arm from it reaching left over the
/// lanes beyond the junction with a vertical head hung over each lane (a left-arrow head over a left-turn lane), the secondary head
/// on the pole facing the approach, pedestrian heads (hand and walking person with a countdown) and push buttons on the corner
/// poles. Heads are OTM Book 12's: 300 mm lenses in a yellow housing on a black backplate with a yellow retroreflective border.
/// Sizes and sources: <c>docs/notes/tools/ontario-street-sources.md</c>.
/// </summary>
public static partial class SignalBuilder
{
    /// <summary>
    /// A North American head's lens scale (OTM Book 12: 300 mm lenses on every vehicle head): the 200 mm lens scaled 1.3, a section
    /// 0.39 m high, close to a 300 mm head's 0.36-0.38 m housing (a 3-section head ~1.1 m); 1.5 (the lens to the mm) made it 1.35 m.
    /// </summary>
    public const float NaScale = 1.3f;
    /// <summary>
    /// The backplate round the housing (OTM Book 12 s.5.5 p.154-155: recommended on every primary head, preferred on all; its size is
    /// not given, 125 mm round the housing is taken) and its retroreflective border (s.5.5 p.155: a 75 mm strip of yellow prismatic
    /// sheeting round its outside edge), m.
    /// </summary>
    private const float NaBackplate = 0.125f, NaBorder = 0.075f;
    /// <summary>
    /// Lower edge of a pole-mounted (secondary, far-left) car head above the road (OTM Book 12 s.2 p.20, HTA Reg. 626 s.1(5): 2.75 m
    /// least beside the travelled way; Table 25 p.154 allows 2.75 m for the far-left secondary under 60 km/h), and of one above the
    /// walkers' head on the same pole (that head's top and a gap), m.
    /// </summary>
    private const float NaSideLower = 2.75f, NaSideLowerAbovePedestrian = 3.35f;
    /// <summary>
    /// A pedestrian head (OTM Book 12 s.2 p.21-22, s.5.7 p.163-166): the orange hand and the white walking person overlaid in one
    /// 300 x 300 mm lens on the left, the countdown's orange numerals (135 mm at least) in the housing beside it; its bottom 2.75 m
    /// above the walk at least (s.5.7 p.164), m.
    /// </summary>
    private const float NaPedHalfWidth = 0.32f, NaPedHalfHeight = 0.19f, NaPedDepth = 0.2f, NaPedFigureX = 0.16f, NaPedLower = 2.75f;

    /// <summary>The countdown's two numerals: their middle right of the head's centre, and their quad's half width and height (135 mm digits), m.</summary>
    public const float NaCountdownX = 0.16f, NaCountdownHalfWidth = 0.11f, NaCountdownHalfHeight = 0.085f;
    /// <summary>
    /// An accessible push button (OTM Book 12 s.5.7 "Pushbutton Location" p.165, Book 15 s.2.1.4: 1.1 m above the ground at most,
    /// within 1.5 m of the kerb, its tactile arrow along the crossing) and its sign plate above it, m.
    /// </summary>
    private const float ButtonAt = 1.07f, ButtonHalf = 0.06f, ButtonPlateHalfWidth = 0.1f, ButtonPlateHalfHeight = 0.15f;
    /// <summary>
    /// A London mast-arm pole (galvanised, round, tapered: ~0.33 m at the base) and its arm (~0.25 m at the pole, ~0.13 m at the
    /// tip); the heads hang under the arm on a short rigid mount, m.
    /// </summary>
    private const float MastBase = 0.165f, MastTop = 0.12f, ArmRoot = 0.125f, ArmTip = 0.065f, ArmHanger = 0.12f, MastAbove = 0.7f;
    private const int MastSides = 12;

    /// <summary>Traffic yellow, the housings' colour in London (OTM Book 12 p.155 leaves it to the owner: yellow, or black with dark backboards).</summary>
    private static readonly Color NaYellow = new(0.95f, 0.74f, 0.08f);
    /// <summary>
    /// The backplate's black (OTM Book 12 p.155: traffic yellow preferred, dark green or black by local policy; London's are black,
    /// the P0 survey) and the border's yellow prismatic sheeting.
    /// </summary>
    private static readonly Color NaBlack = new(0.05f, 0.05f, 0.05f), NaReflective = new(0.88f, 0.92f, 0.10f);
    /// <summary>Hot-dip galvanised steel.</summary>
    private static readonly Color Galvanised = new(0.66f, 0.68f, 0.68f);

    /// <summary>
    /// A far-side junction's poles, heads, push buttons and mast arms (<see cref="SignalPlan.FarSide"/>): galvanised round poles (none
    /// where a mast arm's pole stands on the spot), each head bracketed to its pole, a push button on every walkers' pole.
    /// </summary>
    private static void AppendFarSide(RoadSignal signal, List<Vector3> vertices, List<Color> colors, List<Vector2> uvs, List<Vector2> uv2s,
        List<int> indices, Color colour)
    {
        foreach (var pole in signal.Poles)
        {
            var heads = NaPoleHeads(signal, pole);
            var foot = new Vector3(pole.X, pole.Y, pole.Z);
            bool mast = signal.Overheads.Any(o => o.Kind == OverheadKind.MastArm && o.StandsOn(pole.X, pole.Z));
            if (!mast)
            {
                float top = NaPedLower + 2 * NaPedHalfHeight + BoardMargin;
                foreach (var h in heads) top = Mathf.Max(top, h.Centre.Y - pole.Y + h.Half + NaBackplate + BoardMargin);
                Column(vertices, colors, uvs, uv2s, indices, foot, top, colour);
            }
            foreach (var h in heads)
            {
                // a bracket from the pole into the back of the head's housing (its backplate's middle)
                var reach = h.Centre - h.Front * ((h.SideBySide ? NaPedDepth : HeadDepth * h.Scale) * 0.8f) - foot;
                reach.Y = 0;
                var at = new Vector3(foot.X, h.Centre.Y, foot.Z);
                Tube(vertices, colors, uvs, uv2s, indices, colour, at, at + reach, 0.035f);
                if (h.SideBySide) DrawNaPedestrianHead(vertices, colors, uvs, uv2s, indices, h);
                else DrawNaHead(vertices, colors, uvs, uv2s, indices, h);
            }
            if ((pole.Flags & SignalPoleFlags.Pedestrian) != 0 && Find(signal.Plan, SignalGroupKind.Pedestrian, pole.Arm, SignalMoves.None) >= 0)
                PushButton(vertices, colors, uvs, uv2s, indices, foot, pole.PedHeading, mast ? MastBase : PoleRadius);
        }
        foreach (var o in signal.Overheads)
            if (o.Kind == OverheadKind.MastArm) NaMastArm(vertices, colors, uvs, uv2s, indices, signal.Plan, o, colour);
    }

    /// <summary>A far-side pole's heads, stood out by the mast arm's pole where one stands on the spot.</summary>
    private static List<Head> NaPoleHeads(RoadSignal signal, SignalPole pole)
    {
        var heads = NaHeads(signal, pole);
        if (!signal.Overheads.Any(o => o.Kind == OverheadKind.MastArm && o.StandsOn(pole.X, pole.Z))) return heads;
        // (at a head's height the tapered pole is about half way between its base and top radii)
        float shift = (MastBase + MastTop) * 0.5f - PoleRadius;
        return heads.Select(h => h with { Centre = h.Centre + h.Front * shift }).ToList();
    }

    /// <summary>A North American car head (300 mm): the black backplate, its yellow border, the yellow housing, the lens fittings.</summary>
    private static void DrawNaHead(List<Vector3> vertices, List<Color> colors, List<Vector2> uvs, List<Vector2> uv2s, List<int> indices, Head h)
    {
        float half = h.Half, w = HeadWidth * h.Scale, depth = HeadDepth * h.Scale;
        var face = h.Centre - h.Front * (depth + 0.002f);
        // the backplate behind the housing, its outer band the yellow border (OTM Book 12)
        float bw = w * 0.5f + NaBackplate, bh = half + NaBackplate;
        RoundedPlate(vertices, colors, uvs, uv2s, indices, NaBlack.SrgbToLinear(), face, h.Right, bw, bh, 0.03f);
        BorderFrame(vertices, colors, uvs, uv2s, indices, NaReflective.SrgbToLinear(), face + h.Front * 0.004f, h.Right,
            bw - NaBorder, bh - NaBorder, NaBorder, 0f);
        RoundedHousing(vertices, colors, uvs, uv2s, indices, h.Centre - h.Front * (depth * 0.5f), h.Right, h.Front,
            w * 0.5f, depth * 0.5f, half, CornerRadius * h.Scale, NaYellow);
        float pitch = Pitch * h.Scale;
        for (int k = 0; k < h.Lenses; k++)
            LensFittings(vertices, colors, uvs, uv2s, indices, h.Centre + Vector3.Up * (half - pitch * (k + 0.5f)),
                h.Right, h.Front, h.Scale, square: false, visor: NaYellow);
    }

    /// <summary>
    /// A North American pedestrian head (OTM Book 12): a yellow housing with a dark window, the hand and the walking person lit in its
    /// left half, the countdown's dark digits in its right half.
    /// </summary>
    private static void DrawNaPedestrianHead(List<Vector3> vertices, List<Color> colors, List<Vector2> uvs, List<Vector2> uv2s, List<int> indices, Head h)
    {
        RoundedHousing(vertices, colors, uvs, uv2s, indices, h.Centre - h.Front * (NaPedDepth * 0.5f), h.Right, h.Front,
            NaPedHalfWidth, NaPedDepth * 0.5f, NaPedHalfHeight, CornerRadius, NaYellow);
        var window = Outline(NaPedHalfWidth - 0.03f, NaPedHalfHeight - 0.03f, CornerRadius * 0.5f, 2);
        var ring = new Vector3[window.Count];
        for (int i = 0; i < window.Count; i++)
            ring[window.Count - 1 - i] = h.Centre + h.Front * 0.01f + h.Right * window[i].X + Vector3.Up * window[i].Y;
        Polygon(vertices, colors, uvs, uv2s, indices, Window.SrgbToLinear(), ring);
        // the countdown's two unlit digits, a shade off the window
        var digits = new Color(0.16f, 0.10f, 0.06f).SrgbToLinear();
        foreach (float x in (ReadOnlySpan<float>)[0.10f, 0.22f])
            RoundedPlate(vertices, colors, uvs, uv2s, indices, digits, h.Centre + h.Front * 0.014f + h.Right * x, h.Right, 0.045f, 0.085f, 0f);
        // a visor over the module
        var top = h.Centre + Vector3.Up * NaPedHalfHeight;
        Beam(vertices, colors, uvs, uv2s, indices, top - h.Right * NaPedHalfWidth + h.Front * 0.06f, top + h.Right * NaPedHalfWidth + h.Front * 0.06f,
            h.Front, 0.06f, 0.01f, NaYellow.SrgbToLinear());
    }

    /// <summary>
    /// An accessible push button (OTM Book 12, AODA): a yellow box on the pole at <see cref="ButtonAt"/>, a black button in it and a
    /// white sign plate above, on the pole's side away from the crossing (where the walker waits).
    /// </summary>
    private static void PushButton(List<Vector3> vertices, List<Color> colors, List<Vector2> uvs, List<Vector2> uv2s, List<int> indices,
        Vector3 foot, float pedHeading, float radius)
    {
        var (front, right) = Frame(pedHeading + Mathf.Pi);
        var at = foot + front * (radius + ButtonHalf * 0.5f) + Vector3.Up * ButtonAt;
        Beam(vertices, colors, uvs, uv2s, indices, at - right * ButtonHalf, at + right * ButtonHalf, front, ButtonHalf * 0.5f, ButtonHalf * 1.4f,
            NaYellow.SrgbToLinear());
        Polygon(vertices, colors, uvs, uv2s, indices, NaBlack.SrgbToLinear(), Circle(at + front * (ButtonHalf * 0.5f + 0.004f), right, 0.025f, 10));
        var plate = foot + front * (radius + 0.012f) + Vector3.Up * (ButtonAt + ButtonHalf * 1.4f + ButtonPlateHalfHeight + 0.02f);
        RoundedPlate(vertices, colors, uvs, uv2s, indices, WhitePlate.SrgbToLinear(), plate, right, ButtonPlateHalfWidth, ButtonPlateHalfHeight, 0.01f);
        // the arrow along the crossing on the plate
        GlyphOn(vertices, colors, uvs, uv2s, indices, SignalGlyphs.Arrow(SignalMoves.Through), plate + front * 0.004f + Vector3.Up * 0.04f, right, 0.05f);
    }

    /// <summary>
    /// The heads a far-side pole carries (<see cref="SignalPlan.FarSide"/>): the approach's secondary head (<see cref="SignalPoleFlags.Main"/>:
    /// on its far-left corner, OTM Book 12 s.5.6 p.161-162; on the mast arm's pole where the far-left has no room; a ball head and,
    /// where a left arrow group runs, a left-arrow head beside it toward the lanes), above the walkers' head where the pole has one;
    /// the walkers' heads facing across the crossing.
    /// </summary>
    private static List<Head> NaHeads(RoadSignal signal, SignalPole pole)
    {
        var plan = signal.Plan;
        var heads = new List<Head>();
        var foot = new Vector3(pole.X, pole.Y, pole.Z);
        bool ped = (pole.Flags & SignalPoleFlags.Pedestrian) != 0 && Find(plan, SignalGroupKind.Pedestrian, pole.Arm, SignalMoves.None) >= 0;
        const float reach = PoleRadius + 0.03f;
        if ((pole.Flags & (SignalPoleFlags.Main | SignalPoleFlags.Second)) != 0)
        {
            var (front, right) = Frame(pole.CarHeading);
            float lower = ped ? NaSideLowerAbovePedestrian : NaSideLower;
            float half = 1.5f * Pitch * NaScale;
            var at = foot + front * (reach + HeadDepth * NaScale) + Vector3.Up * (lower + NaBackplate + half);
            int car = MainCar(plan, pole.Arm);
            if (car >= 0) heads.Add(new Head(at, front, right, car, Shape.Circle, 3, false, NaScale));
            int left = Find(plan, SignalGroupKind.LeftArrow, pole.Arm, SignalMoves.Left);
            // (the left arrow's head left of the ball, as the driver sees them: toward the lanes)
            if (left >= 0) heads.Add(new Head(at - right * (HeadWidth * NaScale + 2 * NaBackplate + 0.05f), front, right, left, Shape.LeftArrow, 3, false, NaScale));
        }
        if (ped)
        {
            var (front, right) = Frame(pole.PedHeading);
            var at = foot + front * (reach + NaPedDepth) + Vector3.Up * (NaPedLower + NaPedHalfHeight);
            int g = Find(plan, SignalGroupKind.Pedestrian, pole.Arm, SignalMoves.None);
            heads.Add(new Head(at, front, right, g, Shape.Square, 2, false, SideBySide: true));
        }
        return heads;
    }

    /// <summary>
    /// The heads a far-side mast arm carries (<see cref="OverheadKind.MastArm"/>): each 300 mm head hung under the arm over its lane,
    /// its backplate's lower edge at the record's <see cref="SignalOverhead.Bottom"/> (OTM Book 12's clearance over the road).
    /// </summary>
    private static List<(Head Head, OverheadHead Record)> NaArmHeads(SignalPlan plan, SignalOverhead o)
    {
        var heads = new List<(Head, OverheadHead)>();
        var (front, right) = Frame(o.Heading);
        var a = new Vector3(o.X, o.Y, o.Z);
        var dir = new Vector3(o.EndX - o.X, 0f, o.EndZ - o.Z).Normalized();
        float half = 1.5f * Pitch * NaScale;
        foreach (var h in o.Heads)
        {
            var (group, shape) = OverheadGroup(plan, o.Arm, h.Moves);
            if (group < 0) continue;
            var at = a + dir * h.Along;
            at.Y = o.Bottom + NaBackplate + half;
            var arrow = shape == Shape.Circle ? LaneArrow(plan, o.Arm, h.Moves) : (SignalMoves?)null;
            heads.Add((new Head(at, front, right, group, shape, 3, false, NaScale, Arrow: arrow), h));
        }
        return heads;
    }

    /// <summary>The height of a mast arm's axis above the road: over its heads' backplates and their mounts.</summary>
    private static float ArmAxisY(SignalOverhead o) => o.Bottom + 2 * NaBackplate + 3 * Pitch * NaScale + ArmHanger + ArmRoot;

    /// <summary>A far-side mast arm (<see cref="OverheadKind.MastArm"/>): the tapered round pole, the tapered round arm, each head and its mount.</summary>
    private static void NaMastArm(List<Vector3> vertices, List<Color> colors, List<Vector2> uvs, List<Vector2> uv2s, List<int> indices,
        SignalPlan plan, SignalOverhead o, Color colour)
    {
        var a = new Vector3(o.X, o.Y, o.Z);
        var dir = new Vector3(o.EndX - o.X, 0f, o.EndZ - o.Z);
        float length = dir.Length();
        if (length < 0.5f) return;
        dir /= length;
        float axis = ArmAxisY(o);
        Cone(vertices, colors, uvs, uv2s, indices, colour, a + Vector3.Down * Sink, new Vector3(a.X, axis + MastAbove, a.Z), MastBase, MastTop, cap: true);
        var root = new Vector3(a.X, axis, a.Z) + dir * (MastTop * 0.8f);
        var tip = new Vector3(a.X, axis, a.Z) + dir * length;
        Cone(vertices, colors, uvs, uv2s, indices, colour, root, tip, ArmRoot, ArmTip, cap: true);
        foreach (var (h, record) in NaArmHeads(plan, o))
        {
            DrawNaHead(vertices, colors, uvs, uv2s, indices, h);
            // the rigid mount from the head's top up into the arm
            var top = h.Centre + Vector3.Up * h.Half - h.Front * (HeadDepth * h.Scale * 0.5f);
            float r = Mathf.Lerp(ArmRoot, ArmTip, Mathf.Clamp(record.Along / length, 0f, 1f));
            Tube(vertices, colors, uvs, uv2s, indices, NaBlack.SrgbToLinear(), top, new Vector3(top.X, axis - r * 0.5f, top.Z), 0.03f);
        }
    }

    /// <summary>A round cone (a tapered tube) from <paramref name="a"/> (radius <paramref name="ra"/>) to <paramref name="b"/>, its far end capped.</summary>
    private static void Cone(List<Vector3> vertices, List<Color> colors, List<Vector2> uvs, List<Vector2> uv2s, List<int> indices,
        Color colour, Vector3 a, Vector3 b, float ra, float rb, bool cap)
    {
        var axis = (b - a).Normalized();
        var u = Mathf.Abs(axis.Y) > 0.9f ? Vector3.Right : axis.Cross(Vector3.Up).Normalized();
        var v = axis.Cross(u).Normalized();
        var end = new Vector3[MastSides];
        for (int k = 0; k < MastSides; k++)
        {
            float a0 = Mathf.Tau * k / MastSides, a1 = Mathf.Tau * (k + 1) / MastSides;
            var d0 = u * Mathf.Cos(a0) + v * Mathf.Sin(a0);
            var d1 = u * Mathf.Cos(a1) + v * Mathf.Sin(a1);
            Polygon(vertices, colors, uvs, uv2s, indices, colour, [a + d0 * ra, a + d1 * ra, b + d1 * rb, b + d0 * rb]);
            end[k] = b + d0 * rb;
        }
        if (!cap) return;
        // (wound to face along the axis; the road material is two-sided)
        Polygon(vertices, colors, uvs, uv2s, indices, colour, end);
    }

    // ---- a crossover's overhead arms (#2242) ---------------------------------------------------

    /// <summary>An overhead crossover pole's side, its arm's, its reach past the kerb, how far before the crosswalk it stands, m.</summary>
    public const float PxoPole = 0.20f;
    private const float PxoPoleOut = 0.9f, PxoPoleBefore = 2.5f;

    /// <summary>
    /// One overhead arm of a Level 1 (Type A) or Type B crossover: its pole's foot and top, the arm's end, the sign's centre, the way it
    /// faces (the arriving drivers) and their right, and its flashers' lamp centres (Type A: one 300 mm beacon past each end of
    /// the X; Type B: the rectangular pair under the Ra-5).
    /// </summary>
    public readonly record struct PxoOverhead(Vector3 Foot, float Top, Vector3 ArmEnd, Vector3 Sign, Vector3 Front, Vector3 Right, bool Level1, Vector3[] Lamps);

    /// <summary>
    /// A crossover's overhead arms (OTM Book 15 Tables 10 and 11; O.Reg. 402/15 s. 3-4): for each way its traffic goes, a pole
    /// <see cref="PxoPoleOut"/> behind the arriving drivers' kerb, <see cref="PxoPoleBefore"/> before the crosswalk (clear of the
    /// ground assembly), its arm reaching over their half (over the whole road when one-way), the sign over its middle with its
    /// lower edge <see cref="OtmSigns.OverheadClear"/> over the road. None for Types C and D.
    /// </summary>
    public static List<PxoOverhead> PxoOverheads(RoadPointProp p)
    {
        var list = new List<PxoOverhead>();
        if (!PxoVariant.HasOverhead(p.Variant)) return list;
        bool level1 = PxoVariant.Type(p.Variant) == PxoVariant.TypeA;
        float s = Mathf.Sin(p.Heading), cs = Mathf.Cos(p.Heading);
        var c = new Vector3(p.X, p.Y, p.Z);
        var w = new Vector3(-s, 0, -cs);
        var r = new Vector3(cs, 0, -s);
        float half = p.Height * 0.5f;
        bool oneWay = PxoVariant.IsOneWay(p.Variant);
        foreach (int way in (ReadOnlySpan<int>)[1, -1])
        {
            if (!PxoVariant.Carries(p.Variant, way)) continue;
            var travel = r * way;
            var driverRight = -w * way;
            var foot = c - travel * ((float)PxoRules.CrosswalkM * 0.5f + PxoPoleBefore) + driverRight * (half + PxoPoleOut);
            float signH = level1 ? OtmSigns.OverheadXHeight : OtmSigns.PxoHeight;
            float signY = p.Y + OtmSigns.OverheadClear + signH * 0.5f;
            float top = signY + signH * 0.5f + 0.25f;
            float reach = PxoPoleOut + (oneWay ? half : half * 0.5f);
            var sign = foot - driverRight * reach + Vector3.Up * (signY - foot.Y);
            var armEnd = foot - driverRight * (reach + (level1 ? OtmSigns.OverheadXWidth * 0.5f + OtmSigns.OverheadBeaconOff + OtmSigns.OverheadLamp : OtmSigns.PxoWidth * 0.5f))
                + Vector3.Up * (top - foot.Y);
            var front = -travel;
            var right = new Vector3(front.Z, 0, -front.X);
            Vector3[] lamps = level1
                ? [sign - right * (OtmSigns.OverheadXWidth * 0.5f + OtmSigns.OverheadBeaconOff + OtmSigns.OverheadLamp * 0.5f) + front * 0.12f,
                   sign + right * (OtmSigns.OverheadXWidth * 0.5f + OtmSigns.OverheadBeaconOff + OtmSigns.OverheadLamp * 0.5f) + front * 0.12f]
                : [sign + Vector3.Down * (signH * 0.5f + 0.12f) - right * 0.17f + front * 0.04f,
                   sign + Vector3.Down * (signH * 0.5f + 0.12f) + right * 0.17f + front * 0.04f];
            list.Add(new PxoOverhead(foot, top, armEnd, sign, front, right, level1, lamps));
        }
        return list;
    }
}
