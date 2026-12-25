namespace UnitSport.Tools.RoadGen.Meshing;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;

/// <summary>
/// The pavement-marking rules of a <see cref="MarkingSet"/> (#2223, Ontario P6a of #2183): what differs between the Swiss
/// lines <see cref="PaintEmitter"/> was written for and the lines of another country. One row per set; the paint asks the
/// row of its tile (<see cref="For"/>), never "is this Ontario". Sources: <c>docs/notes/tools/ontario-street-sources.md</c>.
/// </summary>
/// <param name="LineWidth">Lane, centre and edge lines of ordinary roads.</param>
/// <param name="CentreRgba">The line between opposing directions; <see cref="PaintEmitter.White"/> for the Swiss.</param>
/// <param name="DoubleCentre">A no-passing centre line is two solid lines (<see cref="DoubleGap"/> apart), not one.</param>
/// <param name="DoubleGap">The clear space between the two lines of a double centre line.</param>
/// <param name="UrbanDash">A broken line's dash in built-up areas; <see cref="UrbanGap"/> its gap.</param>
/// <param name="RuralDash">A broken line's dash outside built-up areas; <see cref="RuralGap"/> its gap.</param>
/// <param name="RiderAndCrossingRgba">What the Swiss draw in <see cref="PaintEmitter.Yellow"/> (bike lines, their stop lines,
/// zebras, bus lines) is drawn in this colour; the Swiss row keeps it yellow.</param>
/// <param name="LadderCrosswalk">A crosswalk's bars are closed by a transverse line on each side (a ladder).</param>
/// <param name="GiveWayStopBar">Where the Swiss paint a give-way row of teeth, a stop bar this wide (the minor road's STOP,
/// <c>OtmSigns.Translate</c>); 0 keeps the teeth.</param>
/// <param name="CrossingBar">A crosswalk's bar across the road, m; <see cref="CrossingGap"/> the clear space between two.</param>
/// <param name="Crossrides">A bike lane or path carried across a junction is a crossride (#2323, OTM Book 18 s. 4.4.2, Fig. 4.37): no
/// coloured surface where the cars cross it, its edges white elephant's feet; else the Swiss red over the conflict halves (#682).</param>
/// <param name="BikeConflictRgba">The surface where cars cross the riders' way outside a junction's crossings (#2323): a bike
/// lane's opening beside a right pocket, a bike box. The Swiss red (<see cref="PaintEmitter.Red"/>, no box surface: the user,
/// Oct 17), Ontario's green (<see cref="ConflictGreen"/>).</param>
/// <param name="BusLaneRgba">A bus lane's surface between its lines (#2441); 0 paints none (the Swiss: a yellow line and "BUS").</param>
/// <param name="TurnGuidesOnly">Dashed guide lines through a junction only between two lanes of one turn (#2441, OTM Book 11 s. 3.8
/// "Guide Lines" p. 80: where more than one lane serves a single turning movement); else every guide the junction rules draw.</param>
/// <param name="BikeJunctionMarks">A bike lane's or path's way is marked through a junction (lines, feet, surface); Ontario's are not
/// (#2441, OTM Book 11 s. 3.9 "Bicycles" p. 89: the bike lane's line is discontinued before the cross street).</param>
/// <param name="SolidCentre">A broken centre line is painted as one solid line (#2441: no broken yellow, the user's London playtest).</param>
/// <param name="ArrowsWhereUnexpected">Lane-use arrows only where a lane's use is not what its place says (#2441, OTM Book 11 s. 3.12
/// "Symbols" p. 104: turn bays, a through lane becoming a turn lane): none on a through lane, on through and right in the
/// rightmost lane, or on through and left in the leftmost.</param>
/// <param name="Freeway">A motorway's, expressway's and ramp's own lines (#2488); null keeps the Swiss ones (ASTRA, <see cref="PaintEmitter"/>).</param>
/// <param name="OtmArrows">Lane arrows in OTM Book 11 Fig. 53's shapes (#2505, #2513): long narrow heads, a turn's square to the
/// side (the SSV turn head points 45 degrees forward and read as straight on in the user's London trailer); else the SSV's.</param>
/// <param name="TrackSidewalkLine">A separated path at sidewalk height is parted from its sidewalk by the yellow dashed line
/// (the Swiss, #120), on its plain pieces and along a junction's transition (#2850); Ontario's none (#2850: under OTM and the
/// MUTCDC yellow parts opposing traffic; OTM Book 18 was not read, see the note <c>tools/ontario-street-sources</c>, and the
/// user: bikes rarely have markings there).</param>
public sealed record MarkingRules(
    float LineWidth,
    uint CentreRgba,
    bool DoubleCentre,
    float DoubleGap,
    float UrbanDash, float UrbanGap,
    float RuralDash, float RuralGap,
    uint RiderAndCrossingRgba,
    bool LadderCrosswalk,
    float GiveWayStopBar,
    float CrossingBar, float CrossingGap,
    bool Crossrides, uint BikeConflictRgba,
    uint BusLaneRgba = 0, bool TurnGuidesOnly = false, bool BikeJunctionMarks = true, bool SolidCentre = false,
    bool ArrowsWhereUnexpected = false, FreewayMarkings? Freeway = null, bool OtmArrows = false, bool TrackSidewalkLine = true)
{
    /// <summary>
    /// A reserved bus lane's red (#2441): the user's London playtest, as Toronto's RapidTO and the US MUTCD 11th edition's red
    /// transit-lane pavement (s. 3H.07, from FHWA Interim Approval IA-22; not read here). OTM Book 11 (2000) has no red: its
    /// reserved lanes carry a white diamond (s. 3.9, Fig. 38) and its coloured pavements are yellow or white (s. 3.12 p. 103).
    /// The Swiss bike red's value, toned for the Cartoon palette.
    /// </summary>
    public const uint BusRed = PaintEmitter.Red;

    /// <summary>
    /// A bus lane's surface band across a lane <paramref name="laneWidth"/> wide, centred on it: clear of the bus line on its
    /// side (<see cref="PaintEmitter.BusLineWidth"/>) and of a bike lane's or the kerb's on the other, 0.1 m past each; 0 under 0.5 m.
    /// </summary>
    public static float BusBand(double laneWidth)
    {
        float band = (float)laneWidth - PaintEmitter.BusLineWidth - 0.2f;
        return band >= 0.5f ? band : 0f;
    }

    /// <summary>
    /// Ontario's green surface (#2323) for bike boxes and the stretch where cars cross a bike lane into a turn lane: the uses US
    /// MUTCD 11th edition s. 3H.06 para. 02 allows green for (C, E), which Ontario practice follows (OTM Book 18 itself was not
    /// read: its 2021 PDF is too large to fetch here). The colour lies inside the daytime green-pavement chromaticity box,
    /// corners (0.230, 0.754), (0.266, 0.500), (0.367, 0.500), (0.444, 0.555) (NCDOT special provision "Green Bike Lane
    /// Pavement Markings", rev. 2026-04-21): sRGB 4A9A3C is x 0.314, y 0.515, toned down for the Cartoon palette
    /// as <see cref="PaintEmitter.Red"/> is.
    /// </summary>
    public const uint ConflictGreen = 0x4A9A3CFF;

    /// <summary>A crossride's elephant's feet (OTM Book 18 s. 4.4.2): 0.5 m squares 0.5 m apart along each edge.</summary>
    public const float CrossrideFoot = 0.5f;

    /// <summary>
    /// Ontario's centre-line yellow: OTM Book 11 s. 3.2 "traffic yellow" road paint, a deeper amber than the Swiss signal
    /// yellow of the bike lines (<see cref="PaintEmitter.Yellow"/>). Its own value also tells the centre line apart from
    /// what <see cref="Finish"/> recolours.
    /// </summary>
    public const uint CentreYellow = 0xDDA21FFF;

    /// <summary>A crosswalk's transverse lines (OTM Book 11 s. 4.3.4: 10-20 cm).</summary>
    public const float CrosswalkLine = 0.15f;

    /// <summary>The Swiss rules, as <see cref="PaintEmitter"/> has always painted them.</summary>
    public static readonly MarkingRules Swiss = new(
        LineWidth: PaintEmitter.LineWidth,
        CentreRgba: PaintEmitter.White,
        DoubleCentre: false, DoubleGap: 0,
        UrbanDash: 3f, UrbanGap: 6f,
        RuralDash: 3f, RuralGap: 6f,
        RiderAndCrossingRgba: PaintEmitter.Yellow,
        LadderCrosswalk: false,
        GiveWayStopBar: 0,
        // SSV Art. 77 / Bern Normalien: 50 cm bars, 50 cm gaps
        CrossingBar: 0.5f, CrossingGap: 0.5f,
        Crossrides: false, BikeConflictRgba: PaintEmitter.Red);

    /// <summary>
    /// Ontario (OTM Book 11, 2000 and its 2021 update; MUTCDC Part C): 10 cm lines (s. 3.2.1), a yellow centre line
    /// (s. 3.3.1), two 10 cm solid yellow lines 10 cm apart where passing is barred (s. 3.3.2), broken lines 3 m / 6 m in
    /// towns and 3 m / 9 m outside (s. 3.2.2), white bike lines (OTM Book 18 s. 4.3), ladder crosswalks (s. 4.3.4), a
    /// 45 cm stop bar at a STOP (s. 4.2: 30-60 cm), ladder bars 60 cm wide 60 cm apart (OTM Book 15 s. 6.2.4.5, Fig. 12;
    /// O.Reg. 402/15 s. 8(3): 45-60 cm each).
    /// </summary>
    public static readonly MarkingRules Ontario = new(
        LineWidth: 0.10f,
        CentreRgba: CentreYellow,
        DoubleCentre: true, DoubleGap: 0.10f,
        UrbanDash: 3f, UrbanGap: 6f,
        RuralDash: 3f, RuralGap: 9f,
        RiderAndCrossingRgba: PaintEmitter.White,
        LadderCrosswalk: true,
        GiveWayStopBar: 0.45f,
        CrossingBar: 0.6f, CrossingGap: 0.6f,
        Crossrides: true, BikeConflictRgba: ConflictGreen,
        // the user's London playtest corrections (#2441, 2026-12-16)
        BusLaneRgba: BusRed, TurnGuidesOnly: true, BikeJunctionMarks: false, SolidCentre: true, ArrowsWhereUnexpected: true,
        // OTM Book 11 freeways and ramps (#2488): 10 cm lines (s. 3.4 p. 41), the left edge yellow (s. 3.4 p. 41-42, Figs 10, 13),
        // lane lines 3 m / 9 m (p. 40), 20 cm continuity lines 3 m / 3 m along a merge or diverge and 20 cm gore lines (s. 3.5
        // p. 50, 53; Fig 10 p. 45, Fig 13 p. 48), no chevrons in a freeway gore (Figs 10-13; Fig 60 p. 129 is non-freeway)
        Freeway: new FreewayMarkings(Line: 0.10f, Wide: 0.20f, LeftEdgeRgba: CentreYellow, Dash: 3f, Gap: 9f, ContinuityDash: 3f, ContinuityGap: 3f,
            GoreChevrons: false),
        // the London trailer's stills (#2505)
        OtmArrows: true,
        // no yellow between a cycle track and its sidewalk (#2850)
        TrackSidewalkLine: false);

    /// <summary>The row of a marking set.</summary>
    public static MarkingRules Of(MarkingSet set) => set == MarkingSet.OntarioOtm ? Ontario : Swiss;

    /// <summary>The rules of a tile's paint (its profile, <see cref="Plane.Rules"/>); Swiss where no tile is named.</summary>
    public static MarkingRules For(TileId? tile) => tile is { } t ? Of(Plane.Rules(t).Markings) : Swiss;

    /// <summary>The rules hold the Swiss lines: nothing is changed.</summary>
    public bool IsSwiss => ReferenceEquals(this, Swiss);

    /// <summary>A broken line's dash and gap on a road in or out of a built-up area.</summary>
    public (float Dash, float Gap) Broken(bool urban) => urban ? (UrbanDash, UrbanGap) : (RuralDash, RuralGap);

    /// <summary>
    /// Whether a lane's arrow is painted (#2441): every arrow under the Swiss rules; under <see cref="ArrowsWhereUnexpected"/>
    /// none on a through-only lane, nor on through and right in the rightmost lane or through and left in the leftmost.
    /// </summary>
    public bool PaintsArrow(PaintArrow arrow, bool leftmost, bool rightmost) => !ArrowsWhereUnexpected || arrow switch
    {
        PaintArrow.Straight => false,
        PaintArrow.Straight | PaintArrow.Right => !rightmost,
        PaintArrow.Straight | PaintArrow.Left => !leftmost,
        _ => true,
    };

    /// <summary>Whether a guide line through a junction is painted (#2441): every one, or only one between two lanes of one turn.</summary>
    public bool PaintsGuide(string kind, SignalMoves move) =>
        !TurnGuidesOnly || kind == "pair" && (move == SignalMoves.Left || move == SignalMoves.Right);

    /// <summary>The centre line's paint type: solid or broken, yellow or white.</summary>
    public PaintType CentreType(bool solid) => CentreRgba == PaintEmitter.White
        ? solid ? PaintType.WhiteSolid : PaintType.WhiteDashed
        : solid ? PaintType.YellowSolid : PaintType.YellowDashed;

    /// <summary>
    /// The offsets of a centre line's lines from its axis: one line, or two either side of it for a double centre line.
    /// </summary>
    public float[] CentreOffsets(bool solid) =>
        solid && DoubleCentre ? [-(DoubleGap + LineWidth) * 0.5f, (DoubleGap + LineWidth) * 0.5f] : [0f];

    /// <summary>
    /// What is left of a tile's paint to change once every emitter has run, for a non-Swiss set: the Swiss yellow (bike
    /// lines, their stop lines, zebra bars, bus lines) in <see cref="RiderAndCrossingRgba"/>, a crosswalk's bars closed
    /// by a line on each side, and the lane arrows redrawn (<see cref="OtmArrows"/>). The Swiss rules change nothing,
    /// so Swiss tiles stay byte-identical.
    /// </summary>
    public void Finish(List<RoadPaint> paint)
    {
        if (IsSwiss) return;
        int n = paint.Count;
        for (int i = 0; i < n; i++)
        {
            var p = paint[i];
            bool zebra = p.Type == PaintType.YellowSolid && p.Shape == PaintShape.Triangles && p.Rgba == PaintEmitter.Yellow;
            if (p.Rgba == PaintEmitter.Yellow) paint[i] = Recoloured(p, RiderAndCrossingRgba);
            if (zebra && LadderCrosswalk) Ladder(p, paint);
            if (p.Type == PaintType.SharkTooth && GiveWayStopBar > 0 && StopBar(p) is { } bar) paint[i] = bar;
            if (OtmArrows && p.Type == PaintType.Arrow && PaintEmitter.OtmArrow(p) is { } arrow) paint[i] = arrow;
        }
    }

    /// <summary>
    /// A stop bar in place of a give-way row of teeth: on the row's base line, its width reaching out the way the teeth point
    /// (toward the stopping driver, <c>RoadPaintGeometry.Teeth</c>), so its junction side stays where the teeth's base was.
    /// </summary>
    private RoadPaint? StopBar(RoadPaint teeth)
    {
        var v = teeth.Vertices;
        if (v.Length < 6) return null;
        float dx = v[^3] - v[0], dz = v[^1] - v[2], len = MathF.Sqrt(dx * dx + dz * dz);
        if (len < 1e-3f) return null;
        float half = GiveWayStopBar * 0.5f, rx = -dz / len * half, rz = dx / len * half;
        var line = (float[])v.Clone();
        for (int k = 0; k + 2 < line.Length; k += 3) { line[k] += rx; line[k + 2] += rz; }
        return new RoadPaint
        {
            Shape = PaintShape.Polyline, Type = PaintType.StopLine, Rgba = PaintEmitter.White, Width = GiveWayStopBar, Vertices = line,
        };
    }

    /// <summary>The same primitive in another colour (every other field as it was).</summary>
    private static RoadPaint Recoloured(RoadPaint p, uint rgba) => new()
    {
        Shape = p.Shape, Type = p.Type, Variant = p.Variant, Rgba = rgba, Width = p.Width, Dash = p.Dash, Gap = p.Gap,
        Vertices = p.Vertices, Indices = p.Indices, Segment = p.Segment, Offset = p.Offset, From = p.From, To = p.To,
        Transition = p.Transition, Boundary = p.Boundary,
    };

    /// <summary>
    /// A crosswalk's two transverse lines (OTM Book 11 s. 4.3.4, the ladder): along each end of its bars, through every bar's
    /// corner so a bar on a raised path keeps its line at its height. The bars are quads (4 corners each) whose first and last
    /// corners lie at the near end and the middle two at the far end (<c>TileRewriter.EmitCrossing</c>).
    /// </summary>
    private void Ladder(RoadPaint bars, List<RoadPaint> into)
    {
        var v = bars.Vertices;
        int quads = v.Length / 12;
        if (quads < 2) return;
        var near = new float[quads * 6];
        var far = new float[quads * 6];
        for (int q = 0; q < quads; q++)
        {
            int b = q * 12;
            // near end: corner 0 then corner 3; far end: corner 1 then corner 2 (each bar left to right)
            Array.Copy(v, b, near, q * 6, 3);
            Array.Copy(v, b + 9, near, q * 6 + 3, 3);
            Array.Copy(v, b + 3, far, q * 6, 3);
            Array.Copy(v, b + 6, far, q * 6 + 3, 3);
        }
        foreach (var line in (float[][])[near, far])
            into.Add(new RoadPaint
            {
                Shape = PaintShape.Polyline, Type = PaintType.WhiteSolid, Rgba = RiderAndCrossingRgba, Width = CrosswalkLine, Vertices = line,
            });
    }
}

/// <summary>
/// A country's freeway lines (#2488) where they differ from the Swiss ASTRA ones <see cref="PaintEmitter"/>,
/// <c>RampPlanner</c> and <c>ForkPlanner</c> were written for: on a motorway's, an expressway's and a ramp's one-way
/// carriageway.
/// </summary>
/// <param name="Line">Edge and lane lines.</param>
/// <param name="Wide">Edge and gore lines along a merge or diverge, and the continuity line.</param>
/// <param name="LeftEdgeRgba">The edge line on the travel left (the median's side, a ramp's left).</param>
/// <param name="Dash">A lane line's dash; <paramref name="Gap"/> its gap.</param>
/// <param name="ContinuityDash">The continuity line between the through lanes and an added lane, in place of the Swiss
/// double line; <paramref name="ContinuityGap"/> its gap.</param>
/// <param name="GoreChevrons">Chevrons in a gore between the two lines; else the gore is left plain.</param>
public sealed record FreewayMarkings(float Line, float Wide, uint LeftEdgeRgba, float Dash, float Gap, float ContinuityDash, float ContinuityGap,
    bool GoreChevrons);
