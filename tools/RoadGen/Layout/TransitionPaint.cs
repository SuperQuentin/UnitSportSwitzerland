namespace UnitSport.Tools.RoadGen.Layout;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Meshing;
using UnitSport.Tools.RoadGen.Network;

/// <summary>
/// A line painted along a transition (#818): along the boundary on the left of strip <see cref="Boundary"/> (the strips' count:
/// right of the last), <see cref="Offset"/> to its right, from station <see cref="From"/> to <see cref="To"/>, in a style.
/// </summary>
/// <remarks><see cref="OffsetTo"/>: where set, the offset at <see cref="To"/>, the line easing evenly from <see cref="Offset"/> at
/// <see cref="From"/> (#2381: an edge line onto the street's own Randlinie). <see cref="Lift"/>: metres above the carriageway (#2850: a
/// separated path's line at the sidewalk's height); such a line is written as plain vertices, as the file rebuilds a transition's
/// own lines at the carriageway's height.</remarks>
public sealed record TransitionLine(int Boundary, double Offset, double From, double To, PaintType Type, uint Rgba, float Width, float Dash, float Gap,
    double? OffsetTo = null, float Lift = 0);

/// <summary>
/// An arrow, a bike symbol or the "BUS" letters (<see cref="Bus"/>, #1107: <see cref="PaintEmitter.BusLetterLength"/> along, ending at
/// <see cref="Station"/>) in a strip of a transition: its tail's station, and which way it points (toward the near mouth or the far one).
/// </summary>
public sealed record TransitionMark(int Strip, double Station, PaintArrow Arrow, bool Bike, bool TowardFar, bool Bus = false);

/// <summary>What the street paints where the transition meets it (<see cref="PaintEmitter"/>'s rules for its segment).</summary>
/// <param name="CentreLine">The street has a centre line (two-way, wide enough, no Kernfahrbahn).</param>
/// <param name="SolidCentre">Its centre line is solid (four lanes or more, #700).</param>
/// <param name="EdgeLines">Randlinien (outside built-up areas).</param>
/// <param name="Dash">Its Leitlinie's dash and gap.</param>
/// <param name="Rules">The marking rules of its tile's profile (#2223); null: the Swiss.</param>
/// <param name="OwnInsets">A one-way high-speed road's own Randlinien (#2381): how far in from its carriageway's left and right
/// edges they stand, seen driving along it; null: the transition's (<see cref="PaintEmitter.EdgeLineInset"/>).</param>
/// <param name="Freeway">A one-way motorway's, expressway's or ramp's (#2488): its rules' <see cref="MarkingRules.Freeway"/> lines apply.</param>
/// <param name="TrackLeft">The street's side on the left of traffic arriving at the transition's junction, where its separated path
/// at the sidewalk's height has the yellow dashed line to its sidewalk (#2850, <see cref="TrackLined"/>); null: none.</param>
/// <param name="TrackRight">The same on the right.</param>
public readonly record struct StreetPaint(bool CentreLine, bool SolidCentre, bool EdgeLines, float Dash, float Gap, MarkingRules? Rules = null,
    (double Left, double Right)? OwnInsets = null, bool Freeway = false, RoadSide? TrackLeft = null, RoadSide? TrackRight = null)
{
    /// <summary>The marking rules, the Swiss where none were given.</summary>
    public MarkingRules Marking => Rules ?? MarkingRules.Swiss;

    /// <summary>
    /// A side whose separated path has the yellow dashed line to its sidewalk, as the street paints it (<c>EmitTrackPaint</c>): a path
    /// at the sidewalk's height, no grass between them, a sidewalk.
    /// </summary>
    public static bool TrackLined(RoadSide s) => s.Bike == BikeKind.Track && s.BufferDm == 0 && s.SidewalkDm > 0;

    /// <summary>This paint with the lined paths (<see cref="TrackLined"/>) of a street with attributes <paramref name="a"/> (its sides
    /// as built at the arm's end, as its sections are planned) as traffic arriving at a junction at the drawing's end
    /// (<paramref name="junctionAtEnd"/>) or its start sees them; an explicit section's none.</summary>
    public StreetPaint WithTracks(RoadAttributes a, bool junctionAtEnd)
    {
        if (a.Explicit is not null) return this;
        var (left, right) = junctionAtEnd ? (a.Left, a.Right) : (a.Right, a.Left);
        return this with { TrackLeft = TrackLined(left) ? left : null, TrackRight = TrackLined(right) ? right : null };
    }

    /// <summary>A town street of a carriageway that wide: a dashed centre line where it is wide enough, no edge lines.</summary>
    public static StreetPaint Town(double width) => new(width >= PaintEmitter.MinCentreLineWidth(true), false, false, 3f, 6f);

    /// <summary>What <see cref="PaintEmitter.Emit"/> paints on <paramref name="seg"/> (a two-way street's rules; one way: no centre line).</summary>
    public static StreetPaint Of(RoadSegment seg, TileId? tile = null)
    {
        var rules = MarkingRules.For(tile);
        var a = seg.Attributes;
        bool oneWay = a.OneWay != 0 || (seg.Flags & RoadFlags.Divided) != 0 || RoadCrossSection.IsHighSpeed(seg.Class) || seg.Class == RoadClass.Ramp;
        bool urban = a.Has(RoadAttrFlags.Urban);
        bool centre = !oneWay && !BikePlanner.IsKernfahrbahn(seg.Width, a.Left, a.Right) && seg.Width >= PaintEmitter.MinCentreLineWidth(urban);
        var (dash, gap) = PaintEmitter.Leitlinie(seg, rules);
        // edge lines as PaintEmitter paints them: on a two-way road with a centre line outside towns; one way, on a motorway,
        // an expressway, a divided carriageway or a ramp (#2381: a motorway exit lost its edge lines where its pockets opened)
        bool edges = oneWay ? RoadCrossSection.IsHighSpeed(seg.Class) || (seg.Flags & RoadFlags.Divided) != 0 || seg.Class == RoadClass.Ramp : centre && !urban;
        (double, double)? own = PaintEmitter.OneWayEdgeLines(seg) is var (el, er) ? (el + seg.Width * 0.5, seg.Width * 0.5 - er) : null;
        return new StreetPaint(centre, centre && Math.Max(1, (int)a.LanesBackward) + Math.Max(1, (int)a.LanesForward) >= 4, edges, dash, gap,
            rules.IsSwiss ? null : rules, own, oneWay && (RoadCrossSection.IsHighSpeed(seg.Class) || seg.Class == RoadClass.Ramp));
    }
}

/// <summary>Everything a transition paints: lines along strip boundaries, hatch stripes (quads of (station, offset), each with its hatch's strip), arrows and symbols.</summary>
public sealed class TransitionMarkings
{
    public List<TransitionLine> Lines { get; } = new();
    public List<(int Strip, (double S, double O)[] Quad)> Stripes { get; } = new();
    public List<TransitionMark> Marks { get; } = new();
}

/// <summary>
/// The paint of a transition, by rule (#818, the plan's step 4; the user's generalization: every marking is the boundary between
/// two strips, its style from the pair): two lanes the same way a lane line (arriving: dashed 3/3, solid the last
/// <see cref="SolidToMouth"/> m; a lane change into a pocket is one); arriving and departing lanes the centre line, solid beside a
/// pocket or a hatch and the last <see cref="SolidAtLights"/> m at the lights, else the street's; anything beside a hatch the
/// hatch's solid outline (so a lead-in hatch's diagonal boundary with its pocket is the angled closing line), its stripes leaning
/// with the traffic, none under <see cref="HatchMinWidth"/> x <see cref="HatchMinLength"/> m (the centre line alone); a bike lane
/// its yellow dashed line; a bus lane beside a car lane the solid yellow bus line (#1107, <see cref="PaintEmitter.BusLineWidth"/>);
/// the carriageway's edges the street's Randlinien, none beside a bike or bus lane. Arrows two per arriving car
/// lane in the storage (tips <see cref="ArrowFirst"/> and <see cref="ArrowApart"/> m on, 8 m in a short one), a bike symbol at
/// each bike lane's mouth end, the "BUS" letters <see cref="PaintEmitter.BusTextFromEnd"/> m past the end a bus lane's buses come in
/// at. Pure: stations and offsets as the transition counts them.
/// </summary>
public static class TransitionPaint
{
    public const double SolidToMouth = 10, SolidAtLights = 20;
    public const double HatchMinWidth = 1.5, HatchMinLength = 20, HatchStep = 2.5, HatchStripe = 0.3;
    public const double ArrowFirst = 5, ArrowApart = 15, ArrowApartShort = 8;
    /// <summary>A lane line's 3/3 dashes in a pocket's storage and lead-in (#123).</summary>
    public const float LaneDash = 3f, LaneGap = 3f;

    private enum Style { None, Solid, Dashed, LaneChange, Bike, BikePocket, BikeSolid, BikeCross, Bus, CentreSolid, CentreDashed, TurnLaneLeft, TurnLaneRight }

    /// <param name="nearStop">Where the arriving traffic stops at the mouth end (m out from the mouth, its stop line or bar): the solid
    /// stretches and the arrows count from there (the exterior, phase 4); <paramref name="farStop"/> the same at a shared transition's far end.</param>
    public static TransitionMarkings Of(Transition t, StreetPaint street, bool lights, bool farLights = false, double nearStop = 0, double farStop = 0,
        bool serviceAt = false)
    {
        var m = new TransitionMarkings();
        var st = t.Stations;
        int n = t.Strips.Count;
        // a hatch striped only where it is big enough; a smaller one leaves the centre line alone. Striped hatches side by side (an
        // exit's gore and a line-up hatch beside it) are one gore: one outline, one set of stripes across both (#1000, the user: two
        // striped gores side by side); a sliver too small to stripe stays apart
        var striped = new bool[n];
        for (int k = 0; k < n; k++)
        {
            if (t.Strips[k].Strip.Kind != StripKind.Hatch) continue;
            var w = t.Strips[k].Widths;
            double from = double.MaxValue, to = double.MinValue;
            for (int i = 0; i < st.Length; i++)
                if (w[i] > 0.05 || (i > 0 && w[i - 1] > 0.05) || (i + 1 < st.Length && w[i + 1] > 0.05)) { from = Math.Min(from, st[i]); to = Math.Max(to, st[i]); }
            striped[k] = w.Max() >= HatchMinWidth && to - from >= HatchMinLength;
        }
        var gores = new List<(int From, int To)>();
        for (int k = 0; k < n; k++)
        {
            if (!striped[k]) continue;
            int last = k;
            while (last + 1 < n && striped[last + 1]) last++;
            gores.Add((k, last));
            k = last;
        }
        bool Present(int k, int i) => Math.Max(t.Strips[k].Widths[i], t.Strips[k].Widths[i + 1]) > 1e-3;
        // a bike lane opening from the kerb-side lane: at the transition's outer end no car lane lies on its right
        bool FromKerb(int k)
        {
            int at = t.Strips[k].Widths.Length - 1;
            for (int r = k + 1; r < n; r++)
                if (t.Strips[r].Strip.IsCarLane && t.Strips[r].Widths[at] > 1e-3) return false;
            return true;
        }
        var near = PocketRules.Left;
        // every carriageway strip arriving: a one-way approach (an exit ramp at its lights)
        bool oneWayIn = t.Far is null && t.Strips.Any(x => x.Strip.IsCarLane) && t.Strips.All(x => !x.Strip.InCarriageway || x.Strip.Way == StripWay.In);
        // a car strip in interval i narrower at either end than the widest it gets between there and the mouth: still opening
        bool Opening(int k, int i)
        {
            var w = t.Strips[k].Widths;
            double most = 0;
            for (int q = 0; q <= i + 1; q++) most = Math.Max(most, w[q]);
            return Math.Min(w[i], w[i + 1]) < most - 0.05;
        }
        bool CentreSidePocket(int id) => near.Owns(id) || near.Owns(id - TransitionPlanner.FarIdOffset) || id == MouthPlanner.LeftBikeId;

        // per interval between stations, each boundary between present carriageway strips, its style; runs of one style merged
        var open = new Dictionary<(int Boundary, double Offset), (Style Style, double From)>();
        void Close((int, double) key, double at)
        {
            if (!open.Remove(key, out var run) || at - run.From < 0.05 || run.Style == Style.None) return;
            if (run.Style is Style.CentreSolid or Style.CentreDashed)
            {
                // a profile's own centre line (#2223, OTM Book 11 s. 3.3): yellow, two lines where solid
                var r = street.Marking;
                bool solid = run.Style == Style.CentreSolid;
                // no broken centre line (#2441): one solid line where the Swiss would break it; and (#2505, OTM Book 11 Fig. 8 (b): a
                // two-way low-speed urban street has one yellow line, solid or broken) one line too where it turns solid before a stop
                // line or beside a pocket on a street whose own line is one: the street keeps one line up to its junction
                bool one = r.SolidCentre && (!solid || !street.SolidCentre);
                foreach (float d in one ? [0f] : r.CentreOffsets(solid))
                    m.Lines.Add(new TransitionLine(key.Item1, key.Item2 + d, run.From, at, r.CentreType(solid || one), r.CentreRgba, r.LineWidth,
                        solid || one ? 0 : street.Dash, solid || one ? 0 : street.Gap));
                return;
            }
            if (run.Style is Style.TurnLaneLeft or Style.TurnLaneRight)
            {
                // a two-way left-turn lane's edge (#2516, OTM Book 11 Fig. 34): broken on its side, solid on the lane's beside it
                var r = street.Marking;
                float d = r.CentreOffsets(true) is [var o, _] ? Math.Abs(o) : r.LineWidth;
                float toTurn = run.Style == Style.TurnLaneLeft ? -d : d;
                m.Lines.Add(new TransitionLine(key.Item1, key.Item2 + toTurn, run.From, at, r.CentreType(false), r.CentreRgba, r.LineWidth,
                    Rewrite.TileRewriter.TurnLaneDash, Rewrite.TileRewriter.TurnLaneGap));
                m.Lines.Add(new TransitionLine(key.Item1, key.Item2 - toTurn, run.From, at, r.CentreType(true), r.CentreRgba, r.LineWidth, 0, 0));
                return;
            }
            m.Lines.Add(LineOf(key.Item1, key.Item2, run.From, at, run.Style, street));
        }
        var openBefore = new HashSet<int>();
        var openNow = new HashSet<int>();
        for (int i = 0; i + 1 < st.Length; i++)
        {
            double s0 = st[i], s1 = st[i + 1];
            var here = Enumerable.Range(0, n).Where(k => t.Strips[k].Strip.InCarriageway && Present(k, i)).ToList();
            bool pocketHere = here.Any(k => CentreSidePocket(t.Strips[k].Strip.Id)) || here.Any(k => t.Strips[k].Strip.Kind == StripKind.Hatch);
            var lines = new Dictionary<(int, double), Style>();
            var boxed = new HashSet<(int, double)>();
            var bare = new HashSet<(int, double)>();
            void Put(int boundary, double offset, Style s) { if (s != Style.None) lines[(boundary, offset)] = s; }
            for (int j = 0; j < here.Count; j++)
            {
                var a = t.Strips[here[j]].Strip;
                // the carriageway's left edge
                // (none beside a bike lane nor a bus lane: their yellow line is the edge)
                bool edge = street.EdgeLines && a.Kind is not (StripKind.BikeLane or StripKind.BusLane);
                if (j == 0 && edge) Put(here[j], PaintEmitter.EdgeLineInset, Style.Solid);
                if (j == here.Count - 1 && edge) Put(here[j] + 1, -PaintEmitter.EdgeLineInset, Style.Solid);
                if (j == here.Count - 1) continue;
                var b = t.Strips[here[j + 1]].Strip;
                int boundary = here[j + 1];
                var pair = PairStyle(a, b, striped[here[j]], striped[here[j + 1]], boundary == t.Anchor || (here[j] < t.Anchor && here[j + 1] >= t.Anchor), pocketHere, street);
                // a one-way approach opening its lanes from the kerbs (#2381, the user: "the dashed transition isn't needed"): no
                // line between two car lanes while either still opens (narrower here than where it ends opening); the edge lines
                // run along the flare, the lane line starts where both are whole
                if (oneWayIn && a.IsCarLane && b.IsCarLane && (Opening(here[j], i) || Opening(here[j + 1], i))) pair = Style.None;
                // an arriving bike lane's line against a car lane goes solid before its stop, as a car pocket's (the user, Oct 17:
                // the kerb-side lane too, not only one between two car lanes)
                if (pair == Style.Bike && (ArrivingBike(a) && b.IsCarLane || ArrivingBike(b) && a.IsCarLane)) pair = Style.BikePocket;
                Put(boundary, 0, pair);
                // a street without a centre line still gets it solid before the stop line at the lights (the user's rule, #711)
                if (pair == Style.None && a.IsCarLane && b.IsCarLane && a.Way != b.Way) bare.Add((boundary, 0));
                // a bike lane stopping at a box: its lines end at the box's back, the cars' line (the box draws its own sides)
                if (t.Strips[here[j]].Strip.Stop == BikeStop.Box || t.Strips[here[j + 1]].Strip.Stop == BikeStop.Box) boxed.Add((boundary, 0));
            }
            // a profile's coloured bus lanes (#2441: Ontario's red), in pieces about a metre long where the lane's width changes
            if (street.Marking.BusLaneRgba != 0)
                foreach (int k in here)
                {
                    if (!t.Strips[k].Strip.IsBusLane) continue;
                    var wb = t.Strips[k].Widths;
                    int pieces = Math.Abs(wb[i + 1] - wb[i]) < 0.05 ? 1 : Math.Max(1, (int)Math.Ceiling(s1 - s0));
                    for (int q = 0; q < pieces; q++)
                    {
                        double f0 = (double)q / pieces, f1 = (double)(q + 1) / pieces;
                        double w = Math.Min(wb[i] + (wb[i + 1] - wb[i]) * f0, wb[i] + (wb[i + 1] - wb[i]) * f1);
                        if (MarkingRules.BusBand(w) is > 0 and var band)
                            m.Lines.Add(new TransitionLine(k, w * 0.5, s0 + (s1 - s0) * f0, s0 + (s1 - s0) * f1, PaintType.BusSurface, street.Marking.BusLaneRgba, band, 0, 0));
                    }
                }
            static bool ArrivingBike(Strip x) => x is { Kind: StripKind.BikeLane, Way: StripWay.In };
            // an in-between bike lane (arriving, a car lane either side: the through riders' lane beside a right pocket, the user,
            // Oct 17): where the pocket on its right opens the cars cross it, crossing dashes and red; nearer the mouth its lines
            // solid, its right one dashed where it does not run on from the kerb-side lane (riders cross over to it from the right)
            var between = new Dictionary<(int, double), Style>();
            openBefore = openNow;
            openNow = new HashSet<int>();
            for (int p = 1; p < here.Count; p++)
            {
                var x = t.Strips[here[p]].Strip;
                // (on its right the pocket, or before it opens the kerb-side bike lane opening first; or nothing yet at the
                // transition's start, carried on from the opening)
                Strip? right = p + 1 < here.Count ? t.Strips[here[p + 1]].Strip : null;
                if (!ArrivingBike(x) || !t.Strips[here[p - 1]].Strip.IsCarLane) continue;
                // a left-turn bike lane where the left pocket on its left opens (#1165, the user: "dashed at the start of the pocket
                // opening, similar to the center running bike lane when a right pocket opens. This allows cars to cross it"): both
                // its lines crossing dashes while that pocket widens, solid again along its storage
                if (x.Moves == SignalMoves.Left && right is { IsCarLane: true } && CentreSidePocket(t.Strips[here[p - 1]].Strip.Id)
                    && Math.Abs(t.Strips[here[p - 1]].Widths[i] - t.Strips[here[p - 1]].Widths[i + 1]) > 0.05)
                {
                    between[(here[p], 0)] = Style.BikeCross;
                    between[(here[p + 1], 0)] = Style.BikeCross;
                    continue;
                }
                if (right is { } r0 ? !(r0.IsCarLane || ArrivingBike(r0)) : !openBefore.Contains(x.Id)) continue;
                // opening, red from the transition's start (the user, Oct 17), while any lane on its right still widens: the kerb-side
                // bike lane, then the car pocket
                // (the lane next to it only: a pocket opening further right is no one crossing this lane)
                bool opening = right is not null && Math.Abs(t.Strips[here[p + 1]].Widths[i] - t.Strips[here[p + 1]].Widths[i + 1]) > 0.05
                    // (and on out over the rest of the transition's start while anything still changes there, the lane beside it easing)
                    || (openBefore.Contains(x.Id) && here.Any(r => Math.Abs(t.Strips[r].Widths[i] - t.Strips[r].Widths[i + 1]) > 0.05));
                if (opening) openNow.Add(x.Id);
                if (!opening && right is not { IsCarLane: true }) continue;
                // crossing dashes only over the conflict, where a car lane on its right opens (the cars cross it there); from the
                // transition's start to the conflict its lines continuous (the user, Oct 17)
                bool conflict = right is { IsCarLane: true } && Math.Abs(t.Strips[here[p + 1]].Widths[i] - t.Strips[here[p + 1]].Widths[i + 1]) > 0.05;
                var lineStyle = conflict ? Style.BikeCross : Style.BikeSolid;
                between[(here[p], 0)] = lineStyle;
                // no line on its right while the right-turn bike lane opens beside it: it leads straight into it (the user, Oct 17)
                if (right is { } r1) between[(here[p + 1], 0)] = ArrivingBike(r1) ? Style.None : opening ? lineStyle : FromKerb(here[p]) ? Style.BikeSolid : Style.BikePocket;
                if (opening)
                {
                    // red over it in pieces about a metre long, each as wide as the lane there (it may open from nothing); #2323: the profile's
                    // conflict colour (Ontario's green)
                    var wl = t.Strips[here[p]].Widths;
                    int pieces = Math.Max(1, (int)Math.Ceiling(s1 - s0));
                    for (int q = 0; q < pieces; q++)
                    {
                        double f0 = (double)q / pieces, f1 = (double)(q + 1) / pieces;
                        float w = (float)Math.Min(wl[i] + (wl[i + 1] - wl[i]) * f0, wl[i] + (wl[i + 1] - wl[i]) * f1);
                        float band = w - 2 * BikePlanner.LineWidth - 0.1f;
                        if (band > 0.3f) m.Lines.Add(new TransitionLine(here[p], w * 0.5, s0 + (s1 - s0) * f0, s0 + (s1 - s0) * f1, PaintType.BikeCrossing, street.Marking.BikeConflictRgba, band, 0, 0));
                    }
                }
            }
            // runs, split where a solid stretch by a mouth starts or ends inside the interval: lanes the last 10 m, the centre
            // line 20 m at the lights
            double[] cuts = [s0, .. new[] { nearStop, nearStop + SolidToMouth, nearStop + SolidAtLights, t.Length - farStop - SolidToMouth, t.Length - farStop - SolidAtLights }.Where(x => x > s0 + 1e-6 && x < s1 - 1e-6).Order(), s1];
            // a profile with its own centre line (#2223): the centre boundary's solid and broken runs are that line
            Style Centred(int boundary, Style s) => street.Rules is null || boundary != CentreBoundary(t, i) ? s
                : s switch { Style.Solid => Style.CentreSolid, Style.Dashed => Style.CentreDashed, _ => s };
            for (int c = 0; c + 1 < cuts.Length; c++)
            {
                double a0 = cuts[c], a1 = cuts[c + 1], mid = (a0 + a1) * 0.5;
                var now = new Dictionary<(int, double), Style>();
                foreach (var key in bare)
                    if (key.Item1 == CentreBoundary(t, i) && ((lights && mid < nearStop + SolidAtLights) || (farLights && t.Far is not null && mid > t.Length - farStop - SolidAtLights)))
                        now[key] = Centred(key.Item1, Style.Solid);
                foreach (var (key, given) in lines)
                {
                    var style = between.TryGetValue(key, out var b0) && b0 == Style.BikePocket ? Style.BikePocket : given;
                    var s = style;
                    if (style == Style.LaneChange && (mid < nearStop + SolidToMouth || (t.Far is not null && mid > t.Length - farStop - SolidToMouth))) s = Style.Solid;
                    if (style == Style.BikePocket) s = mid < nearStop + SolidToMouth || (t.Far is not null && mid > t.Length - farStop - SolidToMouth) ? Style.BikeSolid : Style.Bike;
                    if (between.TryGetValue(key, out var b) && b != Style.BikePocket) s = b;
                    if (boxed.Contains(key) && mid < nearStop) s = Style.None;
                    if (key.Item1 == CentreBoundary(t, i) && ((lights && mid < nearStop + SolidAtLights) || (farLights && t.Far is not null && mid > t.Length - farStop - SolidAtLights)) && s == Style.Dashed) s = Style.Solid;
                    now[key] = Centred(key.Item1, s);
                }
                foreach (var key in open.Keys.ToList())
                    if (!now.TryGetValue(key, out var s) || s != open[key].Style) Close(key, a0);
                foreach (var (key, s) in now)
                    if (!open.ContainsKey(key)) open[key] = (s, a0);
            }
        }
        foreach (var key in open.Keys.ToList()) Close(key, t.Length);
        if (oneWayIn && street.EdgeLines && street.OwnInsets is var (ownLeft, ownRight)) OwnEdges(t, m, ownLeft, ownRight);
        if (street.Freeway && street.Rules?.Freeway is { } fw) FreewayLines(t, m, fw, street);
        TrackLines(t, m, street);

        foreach (var (first, last) in gores) Stripes(t, first, last, m.Stripes);
        Marks(t, lights, m.Marks, nearStop, street.Marking, serviceAt);
        return m;
    }

    /// <summary>
    /// A separated path's yellow dashed line to its sidewalk along the transition (#2850), as the street paints it beside its plain
    /// pieces: on the boundary between a side's path and its sidewalk, where both are there, at the sidewalk's height.
    /// </summary>
    private static void TrackLines(Transition t, TransitionMarkings m, StreetPaint street)
    {
        if (!street.Marking.TrackSidewalkLine) return;
        var st = t.Stations;
        int n = t.Strips.Count;
        for (int k = 0; k + 1 < n; k++)
        {
            var (a, b) = (t.Strips[k].Strip.Kind, t.Strips[k + 1].Strip.Kind);
            if (!(a == StripKind.Path && b == StripKind.Sidewalk || a == StripKind.Sidewalk && b == StripKind.Path)) continue;
            // the strips before the anchor lie left of the centre line
            if ((k + 1 <= t.Anchor ? street.TrackLeft : street.TrackRight) is not { } side) continue;
            float lift = RoadStreetSection.HeightAt(side, (side.VergeDm + side.BikeDm) / 10f);
            double? from = null;
            for (int i = 0; i + 1 < st.Length; i++)
            {
                bool both = Math.Max(t.Strips[k].Widths[i], t.Strips[k].Widths[i + 1]) > 1e-3 && Math.Max(t.Strips[k + 1].Widths[i], t.Strips[k + 1].Widths[i + 1]) > 1e-3;
                if (both) from ??= st[i];
                if ((!both || i + 2 == st.Length) && from is { } f)
                {
                    double to = both ? st[i + 1] : st[i];
                    if (to - f > 0.3) m.Lines.Add(new TransitionLine(k + 1, 0, f, to, PaintType.YellowDashed, PaintEmitter.Yellow, BikePlanner.LineWidth,
                        BikePlanner.Dash, BikePlanner.Gap, Lift: lift));
                    from = null;
                }
            }
        }
    }

    /// <summary>
    /// A one-way freeway's or ramp's lines under its country's <see cref="FreewayMarkings"/> (#2488), as the plain pieces paint
    /// them: the left edge line (the travel left: an arriving approach's first boundary, a departing one's last) in its colour,
    /// the white lines at its width, the lane lines at its dash. Nothing on a two-way piece.
    /// </summary>
    private static void FreewayLines(Transition t, TransitionMarkings m, FreewayMarkings fw, StreetPaint street)
    {
        var ways = t.Strips.Where(x => x.Strip.InCarriageway && x.Strip.IsCarLane).Select(x => x.Strip.Way).Distinct().ToList();
        if (ways.Count != 1 || ways[0] == StripWay.None) return;
        bool arriving = ways[0] == StripWay.In;
        var edges = m.Lines.Where(l => l.Type == PaintType.WhiteSolid).ToList();
        int leftBoundary = edges.Count == 0 ? -1 : arriving ? edges.Min(l => l.Boundary) : edges.Max(l => l.Boundary);
        for (int q = 0; q < m.Lines.Count; q++)
        {
            var l = m.Lines[q];
            if (l.Rgba != PaintEmitter.White) continue;
            bool left = l.Type == PaintType.WhiteSolid && l.Boundary == leftBoundary && (arriving ? l.Offset > 0 : l.Offset < 0);
            bool lane = l.Type == PaintType.WhiteDashed && l.Dash == street.Dash && l.Gap == street.Gap;
            m.Lines[q] = l with
            {
                Width = fw.Line,
                Type = left && fw.LeftEdgeRgba != PaintEmitter.White ? PaintType.YellowSolid : l.Type,
                Rgba = left ? fw.LeftEdgeRgba : l.Rgba,
                Dash = lane ? fw.Dash : l.Dash,
                Gap = lane ? fw.Gap : l.Gap,
            };
        }
    }

    /// <summary>
    /// A one-way approach's edge lines where the road meets it (#2381, the user: "the edge lines don't connect"): from the road's own
    /// Randlinien at the normal end (<paramref name="ownLeft"/>, <paramref name="ownRight"/> in from the carriageway's edges: a
    /// ramp's lane block stands inside its shoulders) over the stretch the strips stay as there, then easing evenly onto the
    /// transition's own inset over the flare nearest that end (where the widths change), unchanged nearer the mouth.
    /// </summary>
    private static void OwnEdges(Transition t, TransitionMarkings m, double ownLeft, double ownRight)
    {
        var st = t.Stations;
        int n = t.Strips.Count, last = st.Length - 1;
        bool Same(int i) => Enumerable.Range(0, n).All(k => Math.Abs(t.Strips[k].Widths[i] - t.Strips[k].Widths[last]) < 0.02);
        bool Changing(int i) => Enumerable.Range(0, n).Any(k => Math.Abs(t.Strips[k].Widths[i] - t.Strips[k].Widths[i + 1]) > 0.02);
        int a = last;
        while (a > 0 && Same(a - 1)) a--;
        int b = a;
        while (b > 0 && Changing(b - 1)) b--;
        double sa = st[a], sb = st[b], inset = PaintEmitter.EdgeLineInset;
        if (Math.Abs(ownLeft - inset) < 0.02 && Math.Abs(ownRight - inset) < 0.02) return;
        for (int q = m.Lines.Count - 1; q >= 0; q--)
        {
            var l = m.Lines[q];
            bool left = Math.Abs(l.Offset - inset) < 1e-6, right = Math.Abs(l.Offset + inset) < 1e-6;
            if (l.OffsetTo is not null || l.Type != PaintType.WhiteSolid || !(left || right) || l.To <= sb + 0.05) continue;
            double plain = left ? inset : -inset, own = left ? ownLeft : -ownRight;
            double At(double s) => s >= sa ? own : s <= sb ? plain : plain + (own - plain) * (s - sb) / Math.Max(1e-6, sa - sb);
            m.Lines.RemoveAt(q);
            if (l.From < sb - 0.05) m.Lines.Add(l with { To = sb });
            double f = Math.Max(l.From, sb), e = Math.Min(l.To, sa);
            if (e - f > 0.05) m.Lines.Add(l with { Offset = At(f), From = f, To = e, OffsetTo = At(e) });
            if (l.To - Math.Max(l.From, sa) > 0.05) m.Lines.Add(l with { Offset = own, From = Math.Max(l.From, sa) });
        }
    }

    /// <summary>The boundary the centre line runs on in interval <paramref name="i"/>: left of the first present strip right of the anchor.</summary>
    private static int CentreBoundary(Transition t, int i)
    {
        for (int k = t.Anchor; k < t.Strips.Count; k++)
            if (Math.Max(t.Strips[k].Widths[i], t.Strips[k].Widths[i + 1]) > 1e-3) return k;
        return t.Strips.Count;
    }

    /// <summary>A pocket's lane, this end's or the far end's.</summary>
    private static bool Pocket(int id) => PocketRules.Of(id) is not null || PocketRules.Of(id - TransitionPlanner.FarIdOffset) is not null;

    private static Style PairStyle(Strip a, Strip b, bool aStriped, bool bStriped, bool acrossCentre, bool pocketHere, StreetPaint street)
    {
        bool aHatch = a.Kind == StripKind.Hatch, bHatch = b.Kind == StripKind.Hatch;
        // a hatch's outline; one too small to stripe is no hatch: its centre-line side alone, solid
        // (two striped hatches side by side are one gore: nothing between them)
        if (aHatch && bHatch && aStriped && bStriped) return Style.None;
        if (aHatch || bHatch)
        {
            if ((aHatch && aStriped) || (bHatch && bStriped)) return Style.Solid;
            return acrossCentre ? Style.Solid : Style.None;
        }
        if (a.Kind == StripKind.BikeLane || b.Kind == StripKind.BikeLane) return Style.Bike;
        // a bus lane's solid yellow line (#1107, SSV 6.20), as the plain pieces paint it
        if (a.IsBusLane && (b.IsCarLane || b.IsBusLane) || b.IsBusLane && a.IsCarLane) return Style.Bus;
        // a two-way left-turn lane beside a car lane (#2516): its yellow edge pair
        if (a.Kind == StripKind.TurnLane && b.IsCarLane) return Style.TurnLaneLeft;
        if (b.Kind == StripKind.TurnLane && a.IsCarLane) return Style.TurnLaneRight;
        if (!a.IsCarLane || !b.IsCarLane) return Style.Solid;
        if (a.Way == b.Way) return a.Way == StripWay.In || Pocket(a.Id) || Pocket(b.Id) ? Style.LaneChange : Style.Dashed;
        // the centre line
        if (pocketHere || street.SolidCentre) return Style.Solid;
        return street.CentreLine ? Style.Dashed : Style.None;
    }

    private static TransitionLine LineOf(int boundary, double offset, double from, double to, Style s, StreetPaint street) => s switch
    {
        Style.Solid => new(boundary, offset, from, to, PaintType.WhiteSolid, PaintEmitter.White, PaintEmitter.LineWidth, 0, 0),
        Style.Dashed => new(boundary, offset, from, to, PaintType.WhiteDashed, PaintEmitter.White, PaintEmitter.LineWidth, street.Dash, street.Gap),
        Style.LaneChange => new(boundary, offset, from, to, PaintType.WhiteDashed, PaintEmitter.White, PaintEmitter.LineWidth, LaneDash, LaneGap),
        Style.BikeSolid => new(boundary, offset, from, to, PaintType.YellowSolid, PaintEmitter.Yellow, BikePlanner.LineWidth, 0, 0),
        Style.BikeCross => new(boundary, offset, from, to, PaintType.YellowDashed, PaintEmitter.Yellow, BikePlanner.LineWidth, BikePlanner.JunctionDash, BikePlanner.JunctionDash),
        Style.Bus => new(boundary, offset, from, to, PaintType.YellowSolid, PaintEmitter.Yellow, PaintEmitter.BusLineWidth, 0, 0),
        _ => new(boundary, offset, from, to, PaintType.YellowDashed, PaintEmitter.Yellow, BikePlanner.LineWidth, BikePlanner.Dash, BikePlanner.Gap),
    };

    /// <summary>
    /// A hatch's stripes at 45 degrees every <see cref="HatchStep"/> m, leaning the way the hatch pushes a car (#406): going with
    /// the traffic beside its moving edge, a stripe runs out toward that traffic's lane. A lead-in's (its edge along the arriving
    /// lanes moving) lean toward the mouth at that edge, an exit hatch's (its edge along the departing lane moving) away from it,
    /// though the two are one strip; each a quad clipped to the hatch.
    /// </summary>
    private static void Stripes(Transition t, int k, int last, List<(int Strip, (double S, double O)[] Quad)> into)
    {
        // the gore from strip k to strip last, as one
        (double From, double To) SpanOf(double s) => (t.SpanAt(k, s).From, t.SpanAt(last, s).To);
        double WidthOf(double s) { double w = 0; for (int j = k; j <= last; j++) w += t.WidthAt(j, s); return w; }
        double from = t.Stations[0], to = t.Length;
        double h = HatchStripe * Math.Sqrt(0.5);
        double fallback = k < t.Anchor ? 1 : -1;
        // the traffic beside an edge: the nearest car lane on that side, arriving (toward the mouth, s falling) or not
        bool? Arriving(int step, double s)
        {
            for (int r = (step < 0 ? k : last) + step; r >= 0 && r < t.Strips.Count; r += step)
                if (t.Strips[r].Strip.IsCarLane && t.WidthAt(r, s) > 0.05) return t.Strips[r].Strip.Way == StripWay.In;
            return null;
        }
        // s = c + sigma * u from the left edge: the left end at c, the right one sigma * width further from the mouth
        double SigmaAt(double c)
        {
            double a = Math.Max(from, c - 1), b = Math.Min(to, c + 1);
            if (b - a < 1e-3) return fallback;
            var (l0, r0) = SpanOf(a);
            var (l1, r1) = SpanOf(b);
            double left = Math.Abs(l1 - l0), right = Math.Abs(r1 - r0);
            if (Math.Max(left, right) < 1e-3) return fallback;
            // the end at the moving edge further along that traffic's way: an arriving lane's toward the mouth
            bool leftMoves = left > right;
            if (Arriving(leftMoves ? -1 : 1, c) is not { } arriving) return fallback;
            return leftMoves == arriving ? 1 : -1;
        }
        double sigma = fallback;
        // a stripe's line: s = c + sigma * (o - left(s)) is solved by stepping across: o runs from the hatch's left edge outward
        (double S, double O)? Point(double c, double across, bool far)
        {
            // where the line s = c + sigma * u (u metres from the hatch's left edge) leaves the hatch: u = width(s)
            double lo = 0, hi = 30;
            double W(double u) { double s = c + sigma * u; return s < from || s > to ? -1 : WidthOf(s) - u; }
            if (W(0) <= 0.02) return null;
            if (!far) return (c, SpanOf(c).From);
            for (int it = 0; it < 40; it++) { double mid = (lo + hi) * 0.5; if (W(mid) > 0) lo = mid; else hi = mid; }
            double sEnd = c + sigma * lo;
            return (sEnd, SpanOf(sEnd).From + lo);
        }
        for (double c = from + 0.6; c < to; c += HatchStep)
        {
            sigma = SigmaAt(c);
            if (Point(c - h, 0, false) is not { } a0 || Point(c - h, 0, true) is not { } a1) continue;
            if (Point(c + h, 0, false) is not { } b0 || Point(c + h, 0, true) is not { } b1) continue;
            if (Math.Abs(a1.O - a0.O) < 0.3 && Math.Abs(b1.O - b0.O) < 0.3) continue;
            into.Add((k, [a0, a1, b1, b0]));
        }
    }

    /// <summary>
    /// Arrows in every arriving car lane with moves in the storage, at the lights or where a pocket opens (two, the second
    /// <see cref="ArrowApartShort"/> m on in a storage under 20 m); a bike symbol at each bike lane's mouth end (none in a
    /// pocket riders share). A far end's arriving lanes (departing here) likewise, pointing at its mouth.
    /// </summary>
    private static void Marks(Transition t, bool lights, List<TransitionMark> into, double stop, MarkingRules rules, bool serviceAt = false)
    {
        // the arriving car lanes' outermost, left to right as seen driving in (#2441: the profile's arrows by a lane's place)
        int leftmost = -1, rightmost = -1;
        for (int k = 0; k < t.Strips.Count; k++)
            if (t.Strips[k].Strip is { IsCarLane: true, Way: StripWay.In } s && s.Moves != SignalMoves.None)
            {
                if (leftmost < 0) leftmost = k;
                rightmost = k;
            }
        double storage = t.Arm.Openings.Count > 0 ? t.Arm.Openings.Max(o => o.Storage) : 0;
        bool arrows = lights || t.Arm.Openings.Count > 0;
        // (#3263) where arrows go by the profile (Ontario), a turn OSM's turn:lanes mark gets its arrow at any junction, lit or
        // not; beside a service way or drive aisle only a turn-only lane's (a shared one's turn may be into the lot)
        bool fromData = !arrows && rules.ArrowsWhereUnexpected && t.Arm.Wants.FromData;
        // (#3263) the profile's arrows fit a 2.2 m lane at their own size (OTM's widest, through-right, is 1.60 m: 0.3 m each side)
        double fits = rules.ArrowsWhereUnexpected ? NarrowestArrowLane : ArrowLaneMin;
        double apart = storage > 0 && storage < 20 + 1e-6 ? ArrowApartShort : ArrowApart;
        for (int k = 0; k < t.Strips.Count; k++)
        {
            var x = t.Strips[k].Strip;
            if (t.WidthAt(k, 0) < 1e-3 && (t.Far is null || t.WidthAt(k, t.Length) < 1e-3)) continue;
            if (x.Kind == StripKind.BikeLane && t.WidthAt(k, BikePlanner.SymbolFromEnd) > 0.9 && t.Length > BikePlanner.SymbolFromEnd + BikePlanner.SymbolSize)
                into.Add(new TransitionMark(k, BikePlanner.SymbolFromEnd + BikePlanner.SymbolSize, PaintArrow.None, true, x.Way == StripWay.Out));
            if (x.IsBusLane && BusText(t, k) is { } bus) into.Add(bus);
            if (!arrows && !fromData || !x.IsCarLane || x.Way != StripWay.In || x.Moves == SignalMoves.None) continue;
            var arrow = ArrowOf(x.Moves);
            if (fromData && serviceAt && arrow is not (PaintArrow.Left or PaintArrow.Right)) continue;
            if (!PaintEmitter.HasArrow(arrow) || !rules.PaintsArrow(arrow, k == leftmost, k == rightmost)) continue;
            foreach (double tip in (ReadOnlySpan<double>)[stop + ArrowFirst, stop + ArrowFirst + apart])
            {
                double tail = tip + PaintEmitter.ArrowLength;
                if (tail <= t.Length && t.WidthAt(k, tail) >= fits && t.WidthAt(k, tip) >= fits) into.Add(new TransitionMark(k, tail, arrow, false, false));
            }
        }
    }

    /// <summary>A lane arrow is drawn only where its lane is wider than this (m) under its tail and its tip.</summary>
    public const double ArrowLaneMin = 2.4 + 1e-9;
    /// <summary>(#3263) Where the profile's arrows mark what a lane does (Ontario): down to this lane width (m).</summary>
    public const double NarrowestArrowLane = 2.2;

    /// <summary>A bus lane's letters are drawn only where it is this wide under them (m): the word (1.75 m) and a margin.</summary>
    public const double BusTextMinWidth = 2.4;

    /// <summary>
    /// The "BUS" letters of bus lane strip <paramref name="k"/> (#1107), as a plain piece places them
    /// (<see cref="PaintEmitter.BusLanes"/>): <see cref="PaintEmitter.BusTextFromEnd"/> m past the end its buses come in at (an
    /// arriving lane's from the far end, a departing one's from the mouth), read by them; none where the lane runs under
    /// <see cref="PaintEmitter.BusTextMinLength"/> m in the transition or is too narrow under the letters.
    /// </summary>
    private static TransitionMark? BusText(Transition t, int k)
    {
        var x = t.Strips[k].Strip;
        if (x.Way == StripWay.None) return null;
        double present = 0, step = 0.5;
        for (double s = 0; s < t.Length; s += step)
            if (t.WidthAt(k, Math.Min(t.Length, s + step * 0.5)) > 0.05) present += Math.Min(step, t.Length - s);
        if (present < PaintEmitter.BusTextMinLength) return null;
        bool arriving = x.Way == StripWay.In;
        double letters = PaintEmitter.BusLetterLength;
        // the letters' near edge (as the buses meet it) BusTextFromEnd past their entry; Station is the end further from the mouth
        double far = arriving ? t.Length - PaintEmitter.BusTextFromEnd : PaintEmitter.BusTextFromEnd + letters;
        double near = far - letters;
        if (near < 0 || far > t.Length) return null;
        if (t.WidthAt(k, near) < BusTextMinWidth || t.WidthAt(k, far) < BusTextMinWidth || t.WidthAt(k, (near + far) * 0.5) < BusTextMinWidth) return null;
        return new TransitionMark(k, far, PaintArrow.None, false, !arriving, Bus: true);
    }

    private static PaintArrow ArrowOf(SignalMoves m) =>
        (m.HasFlag(SignalMoves.Left) ? PaintArrow.Left : 0) | (m.HasFlag(SignalMoves.Through) ? PaintArrow.Straight : 0) | (m.HasFlag(SignalMoves.Right) ? PaintArrow.Right : 0);
}
