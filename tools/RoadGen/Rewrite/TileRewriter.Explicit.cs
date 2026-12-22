namespace UnitSport.Tools.RoadGen.Rewrite;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Meshing;
using UnitSport.Tools.RoadGen.Network;

/// <summary>
/// Streets with an explicit cross section (#2113, phase 6 of #2066). A design may give a road its strips and their widths; the
/// planners took them (<see cref="CrossSectionPlanner"/>: the width and lanes, <see cref="StreetPlanner"/>: the sides, the junction
/// planner's normal section: <c>Layout.Section.Explicit</c>), and here every piece of such a street the junction planner's
/// transitions left is written as a transition of its own: one section at both ends, the strips as given (the #818 format, so the
/// game, the export and the lane graph build it strip by strip), with its lines laid by strip pairs: a lane line between two lanes the
/// same way (dashed), the centre line between the directions (dashed, solid with four lanes or more), a bike lane's yellow dashes, a
/// parking lane's and a tram strip's solid edge, a striped median's solid outline and its stripes, the Randlinien out of town where a
/// car lane meets the kerb. No rule paints such a street (<see cref="PaintEmitter"/> is skipped for it).
/// </summary>
public static partial class TileRewriter
{
    /// <summary>What the explicit streets wrote, for the region report.</summary>
    public sealed class ExplicitStats
    {
        public int Pieces, Lines, Stripes, Medians;
        public double Km, MedianKm;

        /// <summary>Two-way left-turn lane pieces (#2516): all, those too short for an arrow pair, and the pairs drawn.</summary>
        public int TurnLanePieces, TurnLaneShort, TurnLanePairs;
        public double TurnLaneKm;

        public string Format()
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string line = string.Create(inv, $"    explicit cross sections (#2113): {Pieces:N0} pieces ({Km:F2} km) as their own sections, {Lines:N0} lines, {Stripes:N0} median stripes, {Medians:N0} raised medians ({MedianKm:F2} km)");
            return TurnLanePieces == 0 ? line
                : line + string.Create(inv, $"; two-way left-turn lanes (#2516) {TurnLanePieces:N0} pieces ({TurnLaneKm:F2} km), {TurnLaneShort:N0} under {TurnLaneArrowMinLength:F0} m with no arrow pair, {TurnLanePairs:N0} arrow pairs");
        }
    }

    /// <summary>A piece of the street drawn by its explicit section: no rule paint for it.</summary>
    internal static bool IsExplicit(RoadSegment s) => s.Attributes.Explicit is not null && !s.Attributes.Has(RoadAttrFlags.InTransition);

    /// <summary>
    /// Every piece of <paramref name="output"/> with an explicit section and no transition yet: flagged <see cref="RoadAttrFlags.InTransition"/>,
    /// its section as a transition into <paramref name="transitions"/>, its lines into <paramref name="paint"/>; <paramref name="finalPieces"/>
    /// follows the replaced pieces.
    /// </summary>
    private static void WriteExplicitStreets(Dictionary<TileId, List<RoadSegment>> output, Dictionary<RoadSegment, List<RoadSegment>> finalPieces,
        Dictionary<TileId, List<RoadTransition>> transitions, Dictionary<TileId, List<RoadPaint>> paint, ExplicitStats stats,
        List<(TileId Key, RoadTransition T, RoadSegment Piece, ExplicitSection X)>? written = null)
    {
        var replaced = new Dictionary<RoadSegment, RoadSegment>(ReferenceEqualityComparer.Instance);
        foreach (var (tile, list) in output)
            for (int i = 0; i < list.Count; i++)
            {
                var seg = list[i];
                if (!IsExplicit(seg) || seg.PointCount < 2) continue;
                var x = seg.Attributes.Explicit!;
                var flagged = new RoadSegment
                {
                    Class = seg.Class, Surface = seg.Surface, Flags = seg.Flags, Width = seg.Width, Points = seg.Points, Rail = seg.Rail,
                    Attributes = seg.Attributes with { Flags = seg.Attributes.Flags | RoadAttrFlags.InTransition },
                };
                list[i] = flagged;
                replaced[seg] = flagged;
                var rt = ExplicitTransition(flagged, x);
                Get(transitions, tile).Add(rt);
                ExplicitPaint(rt, flagged, x, Get(paint, tile), stats, MarkingRules.For(tile));
                written?.Add((tile, rt, flagged, x));   // its parking strips' bays (#2258)
                stats.Pieces++;
                stats.Km += rt.Stations[^1] / 1000.0;
            }
        if (replaced.Count == 0) return;
        foreach (var (whole, pieces) in finalPieces)
            for (int i = 0; i < pieces.Count; i++)
                if (replaced.TryGetValue(pieces[i], out var now)) pieces[i] = now;
        foreach (var (old, now) in replaced)
            if (!finalPieces.ContainsKey(old)) finalPieces[old] = [now];
    }

    /// <summary>
    /// The constant transition of an explicit piece: two stations (its ends), the strips left to right along its drawing at their widths,
    /// the centre line on the left of the first lane going along the drawing (on a one-way street the carriageway's left kerb), the
    /// carriageway's middle on the drawn line.
    /// </summary>
    internal static RoadTransition ExplicitTransition(RoadSegment piece, ExplicitSection x)
    {
        float length = RoadTransition.Cm(SegmentSections.Stations(piece)[^1]);
        int n = x.Strips.Count;
        int anchor = x.FirstCarriageway;
        if (x.OneWay == 0)
            for (int k = x.FirstCarriageway; k <= x.LastCarriageway; k++)
                if (x.Strips[k].Kind == StripKind.CarLane && x.Strips[k].Travel > 0) { anchor = k; break; }
        int cm = -(int)Math.Round(x.CarriagewayWidth * 50);   // the left kerb, to the centimetre
        for (int k = x.FirstCarriageway; k < anchor; k++) cm += x.Strips[k].WidthCm;
        float centre = cm / 100f;
        var strips = new List<RoadTransitionStrip>(n);
        for (int k = 0; k < n; k++)
        {
            var s = x.Strips[k];
            float w = s.WidthCm / 100f;
            strips.Add(new RoadTransitionStrip
            {
                Kind = s.Kind, Id = k + 1, Travel = s.Kind is StripKind.CarLane or StripKind.BikeLane or StripKind.BusLane ? s.Travel : (sbyte)0,
                Moves = s.Kind == StripKind.CarLane ? s.Moves : SignalMoves.None, Widths = [w, w],
            });
        }
        return new RoadTransition { Segment = piece, Stations = [0, length], Centre = [centre, centre], Anchor = anchor, Strips = strips };
    }

    /// <summary>The lines of an explicit piece, by strip pairs (see the class), and its medians' stripes.</summary>
    private static void ExplicitPaint(RoadTransition rt, RoadSegment piece, ExplicitSection x, List<RoadPaint> into, ExplicitStats stats, MarkingRules rules)
    {
        var (dash, gap) = PaintEmitter.Leitlinie(piece);
        bool urban = piece.Attributes.Has(RoadAttrFlags.Urban);
        bool solidCentre = x.LanesForward + x.LanesBackward >= 4;
        void Line(int boundary, double offset, PaintType type, uint rgba, float width, float d, float g)
        {
            into.Add(RoadPaint.AlongTransition(rt, boundary, type, rgba, width, d, g, offset, 0, double.PositiveInfinity));
            stats.Lines++;
        }
        void Solid(int boundary, double offset = 0) => Line(boundary, offset, PaintType.WhiteSolid, PaintEmitter.White, PaintEmitter.LineWidth, 0, 0);
        int first = x.FirstCarriageway, last = x.LastCarriageway;
        // a profile's coloured bus lanes (#2441: Ontario's red), first so their lines and letters lie over them
        if (rules.BusLaneRgba != 0)
            for (int k = first; k <= last; k++)
                if (x.Strips[k].Kind == StripKind.BusLane && rt.SpanAt(k, 0) is var (b0, b1) && MarkingRules.BusBand(b1 - b0) is > 0 and var band)
                    Line(k, (b1 - b0) * 0.5, PaintType.BusSurface, rules.BusLaneRgba, band, 0, 0);
        // the Randlinien: out of town, where a car lane meets the kerb
        if (!urban && x.Strips[first].Kind == StripKind.CarLane) Solid(first, PaintEmitter.EdgeLineInset);
        if (!urban && x.Strips[last].Kind == StripKind.CarLane) Solid(last + 1, -PaintEmitter.EdgeLineInset);
        for (int k = first; k < last; k++)
        {
            var (a, b) = (x.Strips[k], x.Strips[k + 1]);
            int boundary = k + 1;
            bool aCar = a.Kind == StripKind.CarLane, bCar = b.Kind == StripKind.CarLane;
            if (a.Kind == StripKind.Hatch || b.Kind == StripKind.Hatch) Solid(boundary);
            // a two-way left-turn lane's edges (#2516, OTM Book 11 Fig. 34): a broken line on its side, a solid one on the through lane's
            else if (a.Kind == StripKind.TurnLane || b.Kind == StripKind.TurnLane)
            {
                float d = rules.CentreOffsets(true) is [var o, _] ? Math.Abs(o) : rules.LineWidth;
                float toTurn = a.Kind == StripKind.TurnLane ? -d : d;
                Line(boundary, toTurn, rules.CentreType(false), rules.CentreRgba, rules.LineWidth, TurnLaneDash, TurnLaneGap);
                Line(boundary, -toTurn, rules.CentreType(true), rules.CentreRgba, rules.LineWidth, 0, 0);
            }
            // a bus lane beside a car lane or another bus lane: the solid yellow bus line (#1107, #2181)
            else if (a.Kind == StripKind.BusLane && b.Kind is StripKind.CarLane or StripKind.BusLane || b.Kind == StripKind.BusLane && a.Kind == StripKind.CarLane)
                Line(boundary, 0, PaintType.YellowSolid, PaintEmitter.Yellow, PaintEmitter.BusLineWidth, 0, 0);
            else if (a.Kind == StripKind.Island || b.Kind == StripKind.Island) continue;   // its kerb is the edge
            else if (a.Kind == StripKind.BikeLane || b.Kind == StripKind.BikeLane)
                Line(boundary, 0, PaintType.YellowDashed, PaintEmitter.Yellow, BikePlanner.LineWidth, BikePlanner.Dash, BikePlanner.Gap);
            // a parking strip's edge is its bays' (#2258, CutKerbBays: white, blue or yellow, over the runs of bays)
            else if (a.Kind == StripKind.Parking || b.Kind == StripKind.Parking) continue;
            else if (a.Kind == StripKind.Tram || b.Kind == StripKind.Tram) Solid(boundary);
            else if (aCar && bCar && a.Travel == b.Travel) Line(boundary, 0, PaintType.WhiteDashed, PaintEmitter.White, PaintEmitter.LineWidth, dash, gap);
            else if (aCar && bCar && !rules.IsSwiss)
            {
                // a profile's own centre line (#2223, OTM Book 11 s. 3.4): yellow, two lines where solid; #2441: never broken
                bool solid = solidCentre || rules.SolidCentre;
                foreach (float d in solidCentre ? rules.CentreOffsets(true) : [0f])
                    Line(boundary, d, rules.CentreType(solid), rules.CentreRgba, rules.LineWidth, solid ? 0 : dash, solid ? 0 : gap);
            }
            else if (aCar && bCar)
            {
                if (solidCentre) Solid(boundary);
                else Line(boundary, 0, PaintType.WhiteDashed, PaintEmitter.White, PaintEmitter.LineWidth, dash, gap);
            }
        }
        for (int k = first; k <= last; k++)
            if (x.Strips[k].Kind == StripKind.Hatch && x.Strips[k].WidthCm >= 100) Stripes(rt, piece, k, into, stats);
        for (int k = first; k <= last; k++)
            if (x.Strips[k].Kind == StripKind.BusLane) BusText(rt, piece, k, x.Strips[k].Travel > 0, into, stats);
        for (int k = first; k <= last; k++)
            if (x.Strips[k].Kind == StripKind.TurnLane) TurnLaneArrows(rt, piece, k, into, stats);
    }

    /// <summary>A two-way left-turn lane's broken edge (#2516, OTM Book 11 Fig. 34): 3 m line, 3 m gap.</summary>
    internal const float TurnLaneDash = 3f, TurnLaneGap = 3f;

    /// <summary>
    /// Pieces shorter than this get no arrow pair; longer ones one at their middle and more about every
    /// <see cref="TurnLaneArrowEvery"/> m (OTM Book 11 Fig. 34 gives the pair, not the spacing). A pair is 16 m of paint; London's
    /// lanes come in pieces cut at every side street and junction approach, most under 40 m, so 20 m: a pair wherever one fits
    /// with 2 m to spare at each end.
    /// </summary>
    public const double TurnLaneArrowMinLength = 20, TurnLaneArrowEvery = 75;

    /// <summary>The gap between the two arrows' tails in a pair (Fig. 34's 3 m).</summary>
    internal const double TurnLanePairGap = 3;

    /// <summary>
    /// A two-way left-turn lane's arrow pairs (#2516, OTM Book 11 Fig. 34): two left-turn arrows tail to tail with
    /// <see cref="TurnLanePairGap"/> between them, each read by one direction's drivers. They are plain <see cref="PaintArrow.Left"/>
    /// arrows; a profile that redraws its turn arrows (Ontario's OTM shape) redraws these too.
    /// </summary>
    private static void TurnLaneArrows(RoadTransition rt, RoadSegment piece, int strip, List<RoadPaint> into, ExplicitStats stats)
    {
        double length = rt.Stations[^1];
        stats.TurnLanePieces++;
        stats.TurnLaneKm += length / 1000.0;
        if (length < TurnLaneArrowMinLength) { stats.TurnLaneShort++; return; }
        var (o0, o1) = rt.SpanAt(strip, 0);
        double mid = (o0 + o1) * 0.5;
        double reach = PaintEmitter.ArrowLength + TurnLanePairGap * 0.5;   // from a pair's middle to a head
        int pairs = Math.Max(1, (int)Math.Floor((length - 2 * reach) / TurnLaneArrowEvery) + 1);
        double step = pairs > 1 ? (length - 2 * reach - 10) / (pairs - 1) : 0;
        stats.TurnLanePairs += pairs;
        for (int i = 0; i < pairs; i++)
        {
            double c = pairs > 1 ? reach + 5 + i * step : length * 0.5;
            foreach (int dir in (int[])[1, -1])
            {
                double tail = c + dir * TurnLanePairGap * 0.5, tip = tail + dir * PaintEmitter.ArrowLength;
                var (tx, ty, tz) = PointAt(piece, tail, mid);
                var (hx, hy, hz) = PointAt(piece, tip, mid);
                into.Add(PaintEmitter.Arrow(tx, ty, tz, hx - tx, hz - tz, PaintArrow.Left, hy));
                stats.Lines++;
            }
        }
    }

    /// <summary>
    /// A bus lane strip's yellow "BUS" (#1107's <see cref="PaintEmitter.BusText"/>, #2181), read by its buses: the first
    /// <see cref="PaintEmitter.BusTextFromEnd"/> m past the end they come in at, then one every <see cref="PaintEmitter.BusTextEvery"/> m.
    /// </summary>
    private static void BusText(RoadTransition rt, RoadSegment piece, int strip, bool along, List<RoadPaint> into, ExplicitStats stats)
    {
        var (o0, o1) = rt.SpanAt(strip, 0);
        if (o1 - o0 < Layout.TransitionPaint.BusTextMinWidth) return;
        float mid = (float)((o0 + o1) * 0.5);
        double length = rt.Stations[^1];
        if (length < PaintEmitter.BusTextMinLength) return;
        for (double d = PaintEmitter.BusTextFromEnd; d + PaintEmitter.BusLetterLength <= length - PaintEmitter.BusTextFromEnd * 0.5; d += PaintEmitter.BusTextEvery)
        {
            double from = along ? d : length - d - PaintEmitter.BusLetterLength;
            var cut = RoadPaintGeometry.Along(piece, RoadPaint.FileOffset(mid), (float)from, (float)(from + PaintEmitter.BusLetterLength));
            if (cut.Length < 6) continue;
            float[] back = along ? cut[..3] : cut[^3..], front = along ? cut[^3..] : cut[..3];
            into.Add(PaintEmitter.BusText(back, front));
            stats.Lines++;
        }
    }

    /// <summary>A striped median's stripes (#406's): 45 degrees every <see cref="Layout.TransitionPaint.HatchStep"/> m, one mesh along the piece.</summary>
    private static void Stripes(RoadTransition rt, RoadSegment piece, int strip, List<RoadPaint> into, ExplicitStats stats)
    {
        var (o0, o1) = rt.SpanAt(strip, 0);
        double inset = 0.15, from = o0 + inset, to = o1 - inset;
        if (to - from < 0.3) return;
        double length = rt.Stations[^1], h = Layout.TransitionPaint.HatchStripe * Math.Sqrt(0.5), lean = to - from;
        var mesh = new List<float>();
        var indices = new List<ushort>();
        for (double c = 0.6; c + lean + h < length - 0.6; c += Layout.TransitionPaint.HatchStep)
        {
            if (mesh.Count / 3 > ushort.MaxValue - 8) break;
            (double S, double O)[] quad = [(c - h, from), (c - h + lean, to), (c + h + lean, to), (c + h, from)];
            ushort b = (ushort)(mesh.Count / 3);
            foreach (var (s, o) in quad)
            {
                var (px, py, pz) = PointAt(piece, s, o);
                mesh.Add(px); mesh.Add(py); mesh.Add(pz);
            }
            indices.AddRange([b, (ushort)(b + 1), (ushort)(b + 2), b, (ushort)(b + 2), (ushort)(b + 3)]);
            stats.Stripes++;
        }
        if (indices.Count > 0)
            into.Add(new RoadPaint { Shape = PaintShape.Triangles, Type = PaintType.Hatch, Rgba = PaintEmitter.White, Vertices = mesh.ToArray(), Indices = indices.ToArray() });
    }

    /// <summary>A raised median's kerb, metres over the carriageway (#2439).</summary>
    internal const float MedianKerb = 0.15f;

    /// <summary>A raised median at least this wide is grassed; a narrower one is paved like its kerb (#2439).</summary>
    internal const double GrassedMedianMin = 2.0;

    /// <summary>
    /// Every <see cref="StripKind.Island"/> strip of the explicit pieces as a raised, kerbed island along the piece (#2439: a dual
    /// carriageway's median): a strip of quads between the strip's two edges at each point of the piece, an
    /// <see cref="AreaPropType.Island"/> the game draws with its kerb and collision (<c>IslandBuilder</c>), grassed from
    /// <see cref="GrassedMedianMin"/> m, paved below. Where the junction planner's transitions take the piece over, the median gives
    /// way to the pockets and the island stops.
    /// </summary>
    private static void ExplicitIslands(List<(TileId Key, RoadTransition T, RoadSegment Piece, ExplicitSection X)> pieces,
        Dictionary<TileId, List<RoadAreaProp>> islands, ExplicitStats stats)
    {
        foreach (var (key, rt, piece, x) in pieces)
            for (int k = x.FirstCarriageway; k <= x.LastCarriageway; k++)
            {
                if (x.Strips[k].Kind != StripKind.Island || piece.PointCount < 2) continue;
                var (o0, o1) = rt.SpanAt(k, 0);
                if (o1 - o0 < 0.3) continue;
                var stations = SegmentSections.Stations(piece);
                if (stations[^1] < 1.0 || piece.PointCount * 2 > ushort.MaxValue) continue;
                var vertices = new float[piece.PointCount * 6];
                var indices = new List<ushort>((piece.PointCount - 1) * 6);
                for (int i = 0; i < piece.PointCount; i++)
                {
                    var (ax, ay, az) = PointAt(piece, stations[i], o0);
                    var (bx, by, bz) = PointAt(piece, stations[i], o1);
                    vertices[i * 6] = ax; vertices[i * 6 + 1] = ay; vertices[i * 6 + 2] = az;
                    vertices[i * 6 + 3] = bx; vertices[i * 6 + 4] = by; vertices[i * 6 + 5] = bz;
                    if (i == 0) continue;
                    ushort a0 = (ushort)(2 * i - 2), b0 = (ushort)(2 * i - 1), a1 = (ushort)(2 * i), b1 = (ushort)(2 * i + 1);
                    indices.AddRange([a0, b0, b1, a0, b1, a1]);
                }
                Get(islands, key).Add(new RoadAreaProp
                {
                    Type = AreaPropType.Island, Variant = (byte)(o1 - o0 >= GrassedMedianMin ? 0 : 2), Flags = PropFlags.Solid,
                    Height = MedianKerb, Vertices = vertices, Indices = indices.ToArray(),
                });
                stats.Medians++;
                stats.MedianKm += stations[^1] / 1000.0;
            }
    }

    /// <summary>The point <paramref name="s"/> m along a piece and <paramref name="o"/> m right of its drawing (x east, z south), at its height there.</summary>
    private static (float X, float Y, float Z) PointAt(RoadSegment piece, double s, double o)
    {
        var p = piece.Points;
        double travelled = 0;
        for (int i = 0; i + 1 < piece.PointCount; i++)
        {
            float ax = p[i * 3], az = p[i * 3 + 2], bx = p[i * 3 + 3], bz = p[i * 3 + 5];
            double seg = Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
            if (travelled + seg < s && i + 2 < piece.PointCount) { travelled += seg; continue; }
            double u = seg < 1e-9 ? 0 : Math.Clamp((s - travelled) / seg, 0, 1);
            double fx = (bx - ax) / Math.Max(seg, 1e-9), fz = (bz - az) / Math.Max(seg, 1e-9);
            return ((float)(ax + (bx - ax) * u - fz * o), (float)(p[i * 3 + 1] + (p[i * 3 + 4] - p[i * 3 + 1]) * u), (float)(az + (bz - az) * u + fx * o));
        }
        return (p[0], p[1], p[2]);
    }
}
