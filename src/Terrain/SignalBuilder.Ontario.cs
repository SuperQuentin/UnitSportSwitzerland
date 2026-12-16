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
    /// A pedestrian head (OTM Book 12 s.2 p.21-22, s.5.7 p.163-166; #2438, the user's London playtest: Ontario's countdown sits
    /// below the symbols): two 300 x 300 mm sections stacked in one housing, the orange hand and the white walking person overlaid
    /// in the upper lens, the countdown's orange numerals (135 mm at least) in its own section under it (Book 12: a separate
    /// countdown housing immediately adjacent to the hand); the housing's bottom 2.75 m above the walk at least (s.5.7 p.164), m.
    /// </summary>
    private const float NaPedHalfWidth = 0.19f, NaPedHalfHeight = 0.37f, NaPedDepth = 0.2f, NaPedSection = 0.185f, NaPedLower = 2.75f;

    /// <summary>The symbols' middle above the head's centre and the countdown's below it (each section's middle), m.</summary>
    public const float NaPedFigureY = NaPedSection, NaCountdownY = NaPedSection;

    /// <summary>The countdown's two numerals: their quad's half width and height (135 mm digits), m.</summary>
    public const float NaCountdownHalfWidth = 0.11f, NaCountdownHalfHeight = 0.085f;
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
        {
            var lens = h.Centre + Vector3.Up * (half - pitch * (k + 0.5f));
            LensFittings(vertices, colors, uvs, uv2s, indices, lens, h.Right, h.Front, h.Scale, square: false, visor: NaYellow);
            // an arrow lens is lit on black (#2242): its glyph alone, the housing's yellow hidden behind it
            if (h.Shape != Shape.Circle || k == 3)
                Polygon(vertices, colors, uvs, uv2s, indices, NaBlack.SrgbToLinear(), Circle(lens + h.Front * 0.003f, h.Right, LensRadius * h.Scale, 14));
        }
    }

    /// <summary>
    /// A North American pedestrian head (OTM Book 12; #2438): a yellow housing of two sections, each a dark window under its own
    /// visor, the hand and the walking person lit in the upper one, the countdown's dark digits in the lower one.
    /// </summary>
    private static void DrawNaPedestrianHead(List<Vector3> vertices, List<Color> colors, List<Vector2> uvs, List<Vector2> uv2s, List<int> indices, Head h)
    {
        RoundedHousing(vertices, colors, uvs, uv2s, indices, h.Centre - h.Front * (NaPedDepth * 0.5f), h.Right, h.Front,
            NaPedHalfWidth, NaPedDepth * 0.5f, NaPedHalfHeight, CornerRadius, NaYellow);
        var window = Outline(NaPedHalfWidth - 0.03f, NaPedSection - 0.03f, CornerRadius * 0.5f, 2);
        foreach (float y in (ReadOnlySpan<float>)[NaPedFigureY, -NaCountdownY])
        {
            var centre = h.Centre + Vector3.Up * y;
            var ring = new Vector3[window.Count];
            for (int i = 0; i < window.Count; i++)
                ring[window.Count - 1 - i] = centre + h.Front * 0.01f + h.Right * window[i].X + Vector3.Up * window[i].Y;
            Polygon(vertices, colors, uvs, uv2s, indices, Window.SrgbToLinear(), ring);
            // a visor over each section
            var top = centre + Vector3.Up * NaPedSection;
            Beam(vertices, colors, uvs, uv2s, indices, top - h.Right * NaPedHalfWidth + h.Front * 0.06f, top + h.Right * NaPedHalfWidth + h.Front * 0.06f,
                h.Front, 0.06f, 0.01f, NaYellow.SrgbToLinear());
        }
        // the countdown's two unlit digits, a shade off the window
        var digits = new Color(0.16f, 0.10f, 0.06f).SrgbToLinear();
        foreach (float x in (ReadOnlySpan<float>)[-0.06f, 0.06f])
            RoundedPlate(vertices, colors, uvs, uv2s, indices, digits, h.Centre - Vector3.Up * NaCountdownY + h.Front * 0.014f + h.Right * x, h.Right, 0.045f, 0.085f, 0f);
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
    /// The heads a far-side pole carries (<see cref="SignalPlan.FarSide"/>): its walkers' heads facing across the crossing; no car
    /// heads (#2242, the user's Ontario heads: they hang over the road on the far side only).
    /// </summary>
    private static List<Head> NaHeads(RoadSignal signal, SignalPole pole)
    {
        var plan = signal.Plan;
        var heads = new List<Head>();
        var foot = new Vector3(pole.X, pole.Y, pole.Z);
        if ((pole.Flags & SignalPoleFlags.Pedestrian) == 0 || Find(plan, SignalGroupKind.Pedestrian, pole.Arm, SignalMoves.None) is not (>= 0 and var g))
            return heads;
        var (front, right) = Frame(pole.PedHeading);
        var at = foot + front * (PoleRadius + 0.03f + NaPedDepth) + Vector3.Up * (NaPedLower + NaPedHalfHeight);
        heads.Add(new Head(at, front, right, g, Shape.Square, 2, false, SideBySide: true));
        return heads;
    }

    /// <summary>
    /// The heads a far-side mast arm carries (<see cref="OverheadKind.MastArm"/>; #2242, the user's Ontario heads from the MTO
    /// Driver's Handbook, <c>docs/plans/ontario-london.md</c>), their groups from <see cref="SignalPlan.HeadsOf"/>:
    /// <list type="bullet">
    /// <item>the two ball heads (<see cref="NaHeadKind.LeftHead"/>, <see cref="NaHeadKind.RightHead"/>), the left one with a left arrow in a
    /// 4th section under its ball where a left arrow group runs, the right one with a right arrow likewise;</item>
    /// <item>a BRT approach's own 3-section left-arrow head (<see cref="NaHeadKind.OwnLeft"/>);</item>
    /// <item>its bus lane's two transit heads (<see cref="NaHeadKind.Transit"/>), hung higher by their TRANSIT SIGNAL plaque under them.</item>
    /// </list>
    /// Every 300 mm head's top hangs at the same height, the arm's tallest stack's backplate <see cref="SignalOverhead.Bottom"/> over
    /// the road (OTM Book 12's clearance).
    /// </summary>
    private static List<(Head Head, OverheadHead Record)> NaArmHeads(SignalPlan plan, SignalOverhead o)
    {
        var heads = new List<(Head, OverheadHead)>();
        var (front, right) = Frame(o.Heading);
        var a = new Vector3(o.X, o.Y, o.Z);
        var dir = new Vector3(o.EndX - o.X, 0f, o.EndZ - o.Z).Normalized();
        var shared = plan.HeadsOf(o.Arm);
        float top = NaHeadsTop(plan, o);
        foreach (var h in o.Heads)
        {
            var (group, shape, arrow, arrowShape) = h.Moves switch
            {
                NaHeadKind.LeftHead => (shared.Ball, Shape.Circle, shared.LeftArrow, Shape.LeftArrow),
                NaHeadKind.RightHead => (shared.Ball, Shape.Circle, shared.RightArrow, Shape.RightArrow),
                NaHeadKind.OwnLeft => (shared.OwnLeft, Shape.LeftArrow, -1, Shape.Circle),
                NaHeadKind.Transit => (shared.Transit.Count > 0 ? shared.Transit[0] : -1, Shape.Circle, -1, Shape.Circle),
                _ => (-1, Shape.Circle, -1, Shape.Circle),
            };
            if (group < 0) continue;
            int lenses = arrow >= 0 ? 4 : 3;
            var at = a + dir * h.Along;
            at.Y = top - lenses * Pitch * NaScale * 0.5f;
            heads.Add((new Head(at, front, right, group, shape, lenses, false, NaScale, Arrow: shape == Shape.Circle ? SignalMoves.None : null,
                ArrowGroup: arrow, ArrowShape: arrowShape), h));
        }
        return heads;
    }

    /// <summary>
    /// The top of a far-side mast arm's heads' housings: its tallest stack (a 4-section head, a transit head and its plaque under it)
    /// over <see cref="SignalOverhead.Bottom"/> and its backplate.
    /// </summary>
    private static float NaHeadsTop(SignalPlan plan, SignalOverhead o)
    {
        var shared = plan.HeadsOf(o.Arm);
        float stack = 3 * Pitch * NaScale;
        foreach (var h in o.Heads)
        {
            if (h.Moves == NaHeadKind.LeftHead && shared.LeftArrow >= 0 || h.Moves == NaHeadKind.RightHead && shared.RightArrow >= 0)
                stack = Mathf.Max(stack, 4 * Pitch * NaScale);
            if (h.Moves == NaHeadKind.Transit && shared.Transit.Count > 0)
                stack = Mathf.Max(stack, 3 * Pitch * NaScale + NaBackplate + NaPlaqueGap + 2 * NaPlaqueHalfHeight);
        }
        return o.Bottom + NaBackplate + stack;
    }

    /// <summary>
    /// A transit pair's TRANSIT SIGNAL plaque (#2242, the user: "two normal heads close together with a TRANSIT SIGNAL plaque"; its size
    /// is not in OTM Book 12, 750 x 450 mm black on white is taken), m.
    /// </summary>
    private const float NaPlaqueHalfWidth = 0.375f, NaPlaqueHalfHeight = 0.225f, NaPlaqueGap = 0.05f;
    /// <summary>The plaque's letters' label scale (a 0.1 m font: two words of 120 mm letters on the 750 mm plate).</summary>
    private const float NaPlaqueLetters = 1.0f;

    /// <summary>Where a mast arm's TRANSIT SIGNAL plaque hangs: its middle under its transit pair, its front and right; null without one.</summary>
    private static (Vector3 Centre, Vector3 Front, Vector3 Right)? NaTransitPlaque(SignalPlan plan, SignalOverhead o)
    {
        var pair = NaArmHeads(plan, o).Where(x => x.Record.Moves == NaHeadKind.Transit).Select(x => x.Head).ToList();
        if (pair.Count == 0) return null;
        var mid = pair.Aggregate(Vector3.Zero, (sum, h) => sum + h.Centre) / pair.Count;
        var h0 = pair[0];
        mid.Y = h0.Centre.Y - h0.Half - NaBackplate - NaPlaqueGap - NaPlaqueHalfHeight;
        return (mid - h0.Front * (HeadDepth * h0.Scale * 0.5f), h0.Front, h0.Right);
    }

    /// <summary>The plaques' words for <see cref="GantryTexts"/>: black on the white plate, a line each.</summary>
    private static void NaPlaqueTexts(RoadSignal signal, ref List<GantryText>? texts)
    {
        if (!signal.Plan.FarSide) return;
        foreach (var o in signal.Overheads)
            if (o.Kind == OverheadKind.MastArm && NaTransitPlaque(signal.Plan, o) is var (c, front, _))
            {
                var face = c + front * 0.06f;
                (texts ??= new()).Add(new GantryText(face + Vector3.Up * 0.09f, front, "TRANSIT", NaPlaqueHalfWidth * 1.9f, true, NaPlaqueLetters));
                (texts ??= new()).Add(new GantryText(face - Vector3.Up * 0.09f, front, "SIGNAL", NaPlaqueHalfWidth * 1.9f, true, NaPlaqueLetters));
            }
    }

    /// <summary>The height of a mast arm's axis above the road: over its heads and their mounts.</summary>
    private static float ArmAxisY(SignalPlan plan, SignalOverhead o) => NaHeadsTop(plan, o) + NaBackplate + ArmHanger + ArmRoot;

    /// <summary>A far-side mast arm (<see cref="OverheadKind.MastArm"/>): the tapered round pole, the tapered round arm, each head and its mount.</summary>
    private static void NaMastArm(List<Vector3> vertices, List<Color> colors, List<Vector2> uvs, List<Vector2> uv2s, List<int> indices,
        SignalPlan plan, SignalOverhead o, Color colour)
    {
        var a = new Vector3(o.X, o.Y, o.Z);
        var dir = new Vector3(o.EndX - o.X, 0f, o.EndZ - o.Z);
        float length = dir.Length();
        if (length < 0.5f) return;
        dir /= length;
        float axis = ArmAxisY(plan, o);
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
        // the transit pair's plaque under it, black border on white, on a short hanger from the pair's backplates
        if (NaTransitPlaque(plan, o) is var (c, front, right))
        {
            RoundedPlate(vertices, colors, uvs, uv2s, indices, NaBlack.SrgbToLinear(), c, right, NaPlaqueHalfWidth, NaPlaqueHalfHeight, 0.02f);
            RoundedPlate(vertices, colors, uvs, uv2s, indices, WhitePlate.SrgbToLinear(), c + front * 0.004f, right,
                NaPlaqueHalfWidth - 0.02f, NaPlaqueHalfHeight - 0.02f, 0.015f);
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
