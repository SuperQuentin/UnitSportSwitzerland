namespace UnitSport.Tools.RoadGen.Meshing;

using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Network;

/// <summary>
/// Road paint for the <c>.road</c> v3 <c>PANT</c> layer (#116), from one finished segment of the
/// network stage: already trimmed at its junctions (so nothing is painted inside one), clipped to
/// its tile, carrying its v3 attributes.
///
/// <para>
/// Lines are offset from the segment's own tile-local points exactly as <c>RoadMeshBuilder</c>
/// offsets the ribbon edges (per-vertex bisector, no miter), so each line lies on the ribbon it is
/// painted on. Swiss rules (SSV Art. 73, 76, 90; widths and dash lengths in
/// docs/notes/tools/road-markings.md), following the lane count and one-way data in ATTR
/// (0 = class default): a centre Leitlinie on two-way roads wide enough for it, edge lines and
/// lane dividers on motorways, expressways, ramps and divided carriageways, on the lanes
/// <see cref="RoadCrossSection"/> lays out.
/// </para>
///
/// <para>
/// Dashes keep their phase across tile seams: a dashed polyline starts on a dash boundary of the
/// TLM line's own along-line metre (the raw input's key), and the dash cut by the seam is emitted
/// as a short solid lead-in. Toward a junction or a dead end, no stub shorter than 40 % of a dash.
/// </para>
/// </summary>
public static class PaintEmitter
{
    /// <summary>RGBA of today's marking colour (<c>ps1_road.gdshader</c> marking_color, sRGB).</summary>
    public const uint White = 0xE0DED1FF;

    /// <summary>
    /// Yellow of bike markings (SSV Art. 74a: Radstreifen 6.09, Velo symbol), toned like
    /// <see cref="White"/> (the Commons diagrams use #FCD213).
    /// </summary>
    public const uint Yellow = 0xE6BE33FF;

    /// <summary>Red surface of a bike lane across a junction (RAL 3020 Verkehrsrot, Stadt Bern C 2.10.10), toned down.</summary>
    public const uint Red = 0xB8392CFF;

    /// <summary>
    /// Leitlinie, Sicherheitslinie and Randlinie of ordinary roads: 15 cm (SN 640 850a, as the
    /// cantonal marking directives quote it; table in docs/notes/tools/road-markings.md). The
    /// shader's legibility dither takes a line out below ~1.5 px.
    /// </summary>
    public const float LineWidth = 0.15f;

    /// <summary>
    /// Randlinie of an expressway carriageway and of a ramp: 0.20 m (ASTRA 15002 (2023) Abb. 5.4/6.2 after SN 640 854a: 0.20 / 0.25;
    /// ASTRA 11001 (2022) section 6.2.3: 0.20 m at an Anschluss); see the note.
    /// </summary>
    public const float HighSpeedEdgeWidth = 0.20f;

    /// <summary>Randlinie of a motorway (Nationalstrasse) carriageway: 0.25 m (ASTRA 11001 (2022) Abb. 7, the standard profile, #2192).</summary>
    public const float MotorwayEdgeWidth = 0.25f;

    /// <summary>A high-speed road's Randlinie width by class (#2192).</summary>
    public static float HighSpeedEdge(RoadClass c) => c == RoadClass.Motorway ? MotorwayEdgeWidth : HighSpeedEdgeWidth;

    /// <summary>A motorway's or expressway's Leitlinie: 6 m dash, 12 m gap (ASTRA 15002 Abb. 5.4).</summary>
    public const float HighSpeedDash = 6f, HighSpeedGap = 12f;

    /// <summary>
    /// Leitlinie dash and gap: 3 m / 6 m, the SN 640 850a "Regelfall" in and out of built-up areas
    /// (BE Handbuch Markierung 1, Stadt Bern Normalien C 2.10.8; LU's 3 m / 3 m in town is a
    /// cantonal variant); motorways and expressways 6 m / 12 m (ASTRA 15002 Abb. 5.4).
    /// </summary>
    public static (float Dash, float Gap) Leitlinie(RoadSegment seg) =>
        RoadCrossSection.IsHighSpeed(seg.Class) ? (HighSpeedDash, HighSpeedGap) : (3f, 6f);

    /// <summary>
    /// A rural Randlinie's axis lies this far in from the carriageway edge: 0.15 m clear, then the
    /// 0.15 m line (BE Handbuch Markierung 1 ch. 21).
    /// </summary>
    public const float EdgeLineInset = 0.225f;

    /// <summary>
    /// Two-way roads narrower than this get no centre line: 5.5 m in built-up areas, 6 m outside
    /// (SN 640 862, BE handbook ch. 16; FR 906 F: Leitlinie from 5.50 m).
    /// </summary>
    public static float MinCentreLineWidth(bool urban) => urban ? 5.5f : 6.0f;

    /// <summary>Edge lines at this fraction of the half width, where the shader drew them.</summary>
    private const float EdgeFraction = 0.87f;

    private static float TileSize => (float)Plane.TileSizeM;   // tile-local edges (#1507)

    /// <summary>Region numbers: primitives and what the game will draw from them.</summary>
    public sealed class Tally
    {
        public int Primitives, Vertices, TilesWithPaint;
        public long Triangles;
        public int MaxTriangles;
        public string MaxTile = "";

        public void Add(RoadTile tile)
        {
            if (tile.Paint.Count == 0) return;
            TilesWithPaint++;
            int tris = 0;
            foreach (var p in tile.Paint)
            {
                Primitives++;
                Vertices += p.Vertices.Length / 3;
                tris += RoadPaintGeometry.TriangleCount(p);
            }
            Triangles += tris;
            if (tris > MaxTriangles) { MaxTriangles = tris; MaxTile = $"{tile.Id.E}_{tile.Id.N}"; }
        }

        public string Format(int tiles) => string.Create(CultureInfo.InvariantCulture,
            $"    paint     {Primitives:N0} primitives, {Vertices:N0} vertices on {TilesWithPaint}/{tiles} tiles; "
            + $"game triangles {(double)Triangles / Math.Max(1, tiles):F0}/tile, max {MaxTriangles:N0} ({MaxTile})");
    }

    /// <param name="station">Along-line metre of the segment's first point on its TLM line (0 unknown).</param>
    /// <param name="startsAtJunction">The segment's first point is a junction's mouth or a dead end
    /// (a bike lane starts or ends there: its symbol, #120); same for <paramref name="endsAtJunction"/>.</param>
    /// <param name="bikeLanes">Paint the bike lanes too; the network stage paints them later, on the
    /// street's final pieces (<see cref="BikeLanes"/>), which may be shifted off a turn lane.</param>
    /// <remarks>Every primitive says whose it is (<see cref="RoadPaint.IsOf"/>, #2980): a street a transition runs on is painted again,
    /// and all it was painted with first goes.</remarks>
    public static void Emit(RoadSegment seg, double station, List<RoadPaint> into,
        bool startsAtJunction = false, bool endsAtJunction = false, bool bikeLanes = true, TileId? tile = null)
    {
        if (seg.Surface != RoadSurface.Paved || seg.Class > RoadClass.Minor || seg.PointCount < 2) return;
        if ((seg.Flags & RoadFlags.Stairs) != 0) return;

        var a = seg.Attributes;
        float half = seg.Width * 0.5f;
        bool divided = (seg.Flags & RoadFlags.Divided) != 0;
        bool motorway = seg.Class is RoadClass.Motorway or RoadClass.Expressway;
        bool oneDirection = a.OneWay != 0 || divided || motorway || seg.Class == RoadClass.Ramp;

        // the marking rules of the tile's profile (#2223): the Swiss rules change nothing below
        var rules = MarkingRules.For(tile);
        // the only solid lines are edge lines (Randlinien): broad on motorways and expressways
        float solid = RoadCrossSection.IsHighSpeed(seg.Class) ? HighSpeedEdge(seg.Class) : rules.LineWidth;
        void Line(float offset, bool dashed)
        {
            if (dashed) AddDashed(seg, offset, station, into, tile, rules);
            else Add(into, RoadPaint.AlongSegment(seg, PaintType.WhiteSolid, White, solid, 0, 0, offset));
        }
        // the line between opposing directions: the Swiss one white like the rest, Ontario's yellow and double where solid
        // (OTM Book 11 s. 3.3)
        void Centre(float offset, bool dashed)
        {
            if (rules.IsSwiss) { Line(offset, dashed); return; }
            // no broken centre line (#2441): one solid line where the Swiss would break it
            if (dashed && rules.SolidCentre)
            {
                Add(into, RoadPaint.AlongSegment(seg, rules.CentreType(true), rules.CentreRgba, rules.LineWidth, 0, 0, offset));
                return;
            }
            if (dashed)
            {
                var (dash, gap) = Leitlinie(seg, rules);
                AddDashed(seg, offset, station, into, rules.CentreType(false), rules.CentreRgba, rules.LineWidth, dash, gap, tile);
                return;
            }
            foreach (float d in rules.CentreOffsets(true))
                Add(into, RoadPaint.AlongSegment(seg, rules.CentreType(true), rules.CentreRgba, rules.LineWidth, 0, 0, offset + d));
        }

        if (rules.Freeway is { } fw && FreewayLines(seg, into, station, tile, fw)) return;
        if (CrossSectionLines(seg, Line)) return;

        // bike lanes (#120) and bus lanes inside them (#1107) take their width off the carriageway's edges; the car lanes share the rest
        float leftBike = a.Left.EdgeLanes, rightBike = a.Right.EdgeLanes;
        if (oneDirection)
        {
            int lanes = Math.Max(a.LanesForward, a.LanesBackward);
            if (lanes == 0) lanes = motorway ? 2 : 1;
            bool edges = motorway || divided || seg.Class == RoadClass.Ramp;
            float e = edges ? half * EdgeFraction : half;
            // no Randlinie where a bike lane runs: its yellow line is the edge (Stadt Bern C 2.10.2 §6)
            if (edges && leftBike == 0) Line(-e, false);
            if (edges && rightBike == 0) Line(e, false);
            float lo = leftBike > 0 ? -half + leftBike : -e, hi = rightBike > 0 ? half - rightBike : e;
            for (int k = 1; k < lanes; k++) Line(lo + k * (hi - lo) / lanes, true);
        }
        else if (!BikePlanner.IsKernfahrbahn(seg.Width, a.Left, a.Right)   // a Kernfahrbahn has no centre line
                 && seg.Width >= MinCentreLineWidth(a.Has(RoadAttrFlags.Urban)))   // nor a road too narrow to pass on its halves
        {
            // traffic keeps right: the lanes against the drawing are on its left
            int back = Math.Max(1, (int)a.LanesBackward), fwd = Math.Max(1, (int)a.LanesForward);
            // with four lanes or more the centre line is solid (a Sicherheitslinie: no crossing into the oncoming lanes, #700)
            bool solidCentre = back + fwd >= 4;
            for (int k = 1; k < back + fwd; k++)   // k == back is the centre
            {
                float at = RoadCrossSection.TwoWayLineOffset(seg.Width, leftBike, rightBike, back, fwd, k);
                if (k == back) Centre(at, !solidCentre);
                else Line(at, true);
            }
            // Randlinien outside built-up areas, on roads wide enough for a centre line too (BE
            // Handbuch Markierung 1 p. 17, Stadt Bern C 2.10.11; inside a town only exceptionally);
            // none beside a bike lane
            if (!a.Has(RoadAttrFlags.Urban))
            {
                if (leftBike == 0) Line(-half + EdgeLineInset, false);
                if (rightBike == 0) Line(half - EdgeLineInset, false);
            }
        }

        if (bikeLanes) BikeLanes(seg, station, into, startsAtJunction, endsAtJunction, tile: tile);
        BusLanes(seg, into, startsAtJunction, endsAtJunction, rules);
    }

    // ---- bus lanes (#1107) ---------------------------------------------------------------------

    /// <summary>
    /// A bus lane's line (SSV Art. 74 al. 4 and 6.20: a yellow line, solid where cars may not cross into it): 0.20 m, as the
    /// Stadt Bern Normalien draw the Busstreifen's (C 2.10.5; the width is <b>not checked against the sheet</b>, it was not reachable).
    /// </summary>
    public const float BusLineWidth = 0.20f;

    /// <summary>The "BUS" letters (SSV 6.22 Markierung "BUS"): each this long along the lane and wide across it, this far apart (m).</summary>
    public const float BusLetterLength = 2.0f, BusLetterWidth = 0.45f, BusLetterGap = 0.20f;

    /// <summary>
    /// The first "BUS" this far past the end its buses come in at (past the mouth's crosswalk: at 6 m it lay on the zebra in
    /// Geneva); then one every <see cref="BusTextEvery"/>, none on a piece under <see cref="BusTextMinLength"/> (m).
    /// </summary>
    public const float BusTextFromEnd = 15f, BusTextEvery = 60f, BusTextMinLength = 30f;

    /// <summary>
    /// The bus lanes of a segment (#1107): a solid yellow line at each one's inner edge (inside its side's bike lane) and the
    /// yellow "BUS" across its middle, read by the buses coming along it: one near the end they come in at where that is a
    /// junction or a dead end, then one every <see cref="BusTextEvery"/> m.
    /// </summary>
    public static void BusLanes(RoadSegment seg, List<RoadPaint> into, bool startsAtJunction, bool endsAtJunction, MarkingRules? rules = null)
    {
        if (seg.Surface != RoadSurface.Paved || seg.Class > RoadClass.Minor || seg.PointCount < 2) return;
        var a = seg.Attributes;
        float half = seg.Width * 0.5f;
        foreach (bool right in (ReadOnlySpan<bool>)[false, true])
        {
            var side = right ? a.Right : a.Left;
            if (!side.HasBusLane || side.ShiftStartCm != side.ShiftEndCm) continue;
            float sign = right ? 1f : -1f, edge = half + side.ShiftStartCm / 100f - (side.HasLane ? side.BikeDm / 10f : 0f);
            float bus = side.BusDm / 10f;
            // a profile's coloured bus lane (#2441: Ontario's red), under its line and letters
            if (rules is { BusLaneRgba: not 0 } && MarkingRules.BusBand(bus) is > 0 and var band)
                Add(into, RoadPaint.AlongSegment(seg, PaintType.BusSurface, rules.BusLaneRgba, band, 0, 0, sign * (edge - bus * 0.5f)));
            Add(into, RoadPaint.AlongSegment(seg, PaintType.YellowSolid, Yellow, BusLineWidth, 0, 0, sign * (edge - bus)));
            float mid = sign * (edge - bus * 0.5f);
            double length = RoadPaintGeometry.Length(RoadPaintGeometry.Offset(seg, RoadPaint.FileOffset(mid)));
            if (length < BusTextMinLength) continue;
            bool along = side.BusTravel > 0;
            // where its buses come in: the start for a lane along the drawing, the end against it
            bool atEntry = along ? startsAtJunction : endsAtJunction;
            double first = atEntry ? BusTextFromEnd : BusTextEvery * 0.5;
            for (double d = first; d + BusLetterLength <= length - BusTextFromEnd * 0.5; d += BusTextEvery)
            {
                // d metres past the entry, the letters' near edge there
                double from = along ? d : length - d - BusLetterLength;
                var cut = RoadPaintGeometry.Along(seg, RoadPaint.FileOffset(mid), (float)from, (float)(from + BusLetterLength));
                if (cut.Length < 6) continue;
                float[] back = along ? cut[..3] : cut[^3..], front = along ? cut[^3..] : cut[..3];
                Add(into, BusText(back, front, seg));
            }
        }
    }

    // the letters in a unit box each, x across (0 left, 1 right as the driver reads), y along (0 near the driver, 1 far):
    // block letters of bars (x0, y0, x1, y1), strokes 0.27 of a letter's width across and 0.09 of its length along
    private static readonly (float X0, float Y0, float X1, float Y1)[][] BusLetters =
    [
        // B
        [(0f, 0f, 0.27f, 1f), (0.27f, 0.91f, 0.8f, 1f), (0.27f, 0.455f, 0.8f, 0.545f), (0.27f, 0f, 0.8f, 0.09f),
         (0.73f, 0.545f, 1f, 0.91f), (0.73f, 0.09f, 1f, 0.455f)],
        // U
        [(0f, 0.09f, 0.27f, 1f), (0.73f, 0.09f, 1f, 1f), (0f, 0f, 1f, 0.09f)],
        // S
        [(0f, 0.91f, 1f, 1f), (0f, 0.545f, 0.27f, 0.91f), (0f, 0.455f, 1f, 0.545f), (0.73f, 0.09f, 1f, 0.455f), (0f, 0f, 1f, 0.09f)],
    ];

    /// <summary>
    /// "BUS" as paint triangles between <paramref name="back"/> (the letters' near edge's middle, tile-local xyz) and
    /// <paramref name="front"/> (their far edge's): read upright by a driver coming from the back, the word across the lane.
    /// Triangles, like the arrows: any build draws them.
    /// </summary>
    /// <param name="street">The street whose own paint it is (<see cref="RoadPaint.Street"/>); null where a transition's.</param>
    public static RoadPaint BusText(float[] back, float[] front, RoadSegment? street = null)
    {
        float fx = front[0] - back[0], fz = front[2] - back[2], len = MathF.Sqrt(fx * fx + fz * fz);
        fx /= len; fz /= len;
        float rx = -fz, rz = fx;   // the driver's right (x east, z south)
        float word = BusLetters.Length * BusLetterWidth + (BusLetters.Length - 1) * BusLetterGap;
        var v = new List<float>();
        var idx = new List<ushort>();
        for (int k = 0; k < BusLetters.Length; k++)
        {
            float left = -word * 0.5f + k * (BusLetterWidth + BusLetterGap);
            foreach (var (x0, y0, x1, y1) in BusLetters[k])
            {
                ushort i0 = (ushort)(v.Count / 3);
                foreach (var (x, y) in (ReadOnlySpan<(float, float)>)[(x0, y0), (x1, y0), (x1, y1), (x0, y1)])
                {
                    float across = left + x * BusLetterWidth, t = y;
                    v.Add(back[0] + fx * t * len + rx * across);
                    v.Add(back[1] + (front[1] - back[1]) * t);
                    v.Add(back[2] + fz * t * len + rz * across);
                }
                idx.AddRange([i0, (ushort)(i0 + 1), (ushort)(i0 + 2), i0, (ushort)(i0 + 2), (ushort)(i0 + 3)]);
            }
        }
        return new RoadPaint
        {
            Shape = PaintShape.Triangles, Type = PaintType.BusText, Rgba = Yellow, Vertices = v.ToArray(), Indices = idx.ToArray(), Street = street,
        };
    }

    /// <summary>
    /// The bike lanes of a segment or street piece (#120). A lane beside a turn lane's widening
    /// (#123: <see cref="RoadSide.ShiftStartCm"/>/<see cref="RoadSide.ShiftEndCm"/>) moves out with
    /// the carriageway's edge, through traffic taking its old place: along a steady shift its line
    /// is offset by it, along a taper drawn as its own geometry, with no symbol there.
    /// </summary>
    public static void BikeLanes(RoadSegment seg, double station, List<RoadPaint> into, bool startsAtJunction, bool endsAtJunction,
        TileId? tile = null)
    {
        if (seg.Surface != RoadSurface.Paved || seg.Class > RoadClass.Minor || seg.PointCount < 2) return;
        var a = seg.Attributes;
        foreach (bool right in (ReadOnlySpan<bool>)[false, true])
        {
            var side = right ? a.Right : a.Left;
            if (!side.HasLane) continue;
            if (side.ShiftStartCm == side.ShiftEndCm) BikeLane(seg, right, station, into, startsAtJunction, endsAtJunction, tile);
            else TaperLane(seg, right, into);
        }
    }

    /// <summary>
    /// The yellow dashed line between a separated path and its sidewalk along a turn lane's taper
    /// (#682): its offset follows the shift vertex by vertex, on the side's profile, so the line
    /// does not stop where the path moves out round the widening.
    /// </summary>
    public static void TaperTrackLine(RoadSegment seg, bool right, List<RoadPaint> into)
    {
        var side = right ? seg.Attributes.Right : seg.Attributes.Left;
        float sign = right ? 1f : -1f, half = seg.Width * 0.5f, d = (side.VergeDm + side.BikeDm) / 10f;
        float height = RoadStreetSection.HeightAt(side, d);
        var along = RoadStreetSection.Fractions(seg);
        var p = seg.Points;
        int n = seg.PointCount;
        float lift = ((seg.Flags & RoadFlags.Bridge) != 0 ? RoadPaintGeometry.BridgeLift : 0f) + height;
        var v = new List<float>(n * 3);
        for (int i = 0; i < n; i++)
        {
            int i0 = Math.Max(0, i - 1), i1 = Math.Min(n - 1, i + 1);
            float fx = p[i1 * 3] - p[i0 * 3], fz = p[i1 * 3 + 2] - p[i0 * 3 + 2], fl = MathF.Sqrt(fx * fx + fz * fz);
            if (fl < 1e-4f) continue;
            fx /= fl; fz /= fl;
            float o = sign * (half + side.ShiftAt(along[i]) + d);
            v.Add(p[i * 3] - fz * o); v.Add(p[i * 3 + 1] + lift); v.Add(p[i * 3 + 2] + fx * o);
        }
        if (v.Count < 6) return;
        Add(into, new RoadPaint
        {
            Shape = PaintShape.Polyline, Type = PaintType.YellowDashed, Rgba = Yellow, Width = BikePlanner.LineWidth,
            Dash = BikePlanner.Dash, Gap = BikePlanner.Gap, Vertices = RoadPaintGeometry.Simplify(v.ToArray()),
        });
    }

    /// <summary>A bike lane's line along a turn lane's taper: its offset follows the shift vertex by vertex.</summary>
    private static void TaperLane(RoadSegment seg, bool right, List<RoadPaint> into)
    {
        var side = right ? seg.Attributes.Right : seg.Attributes.Left;
        float sign = right ? 1f : -1f, half = seg.Width * 0.5f, lane = side.BikeDm / 10f;
        var along = RoadStreetSection.Fractions(seg);
        var p = seg.Points;
        int n = seg.PointCount;
        float lift = (seg.Flags & RoadFlags.Bridge) != 0 ? RoadPaintGeometry.BridgeLift : 0f;
        var v = new List<float>(n * 3);
        for (int i = 0; i < n; i++)
        {
            int i0 = Math.Max(0, i - 1), i1 = Math.Min(n - 1, i + 1);
            float fx = p[i1 * 3] - p[i0 * 3], fz = p[i1 * 3 + 2] - p[i0 * 3 + 2], fl = MathF.Sqrt(fx * fx + fz * fz);
            if (fl < 1e-4f) continue;
            fx /= fl; fz /= fl;
            float o = sign * (half + side.ShiftAt(along[i]) - lane);
            v.Add(p[i * 3] - fz * o); v.Add(p[i * 3 + 1] + lift); v.Add(p[i * 3 + 2] + fx * o);
        }
        if (v.Count < 6) return;
        Add(into, new RoadPaint
        {
            Shape = PaintShape.Polyline, Type = PaintType.YellowDashed, Rgba = Yellow, Width = BikePlanner.LineWidth,
            Dash = BikePlanner.Dash, Gap = BikePlanner.Gap, Vertices = RoadPaintGeometry.Simplify(v.ToArray()),
        });
    }

    /// <summary>
    /// A Radstreifen (SSV 6.09, #120): its yellow dashed line (3 m / 3 m, 0.15 m) at the lane's
    /// width in from the carriageway edge, phased like the Leitlinien, and a Velo symbol near each
    /// end that lies at a junction or a dead end (Stadt Bern C 2.10.2 §5: at the start and end of
    /// every Radstreifen), facing the lane's traffic (right side with the drawing, left against).
    /// </summary>
    private static void BikeLane(RoadSegment seg, bool right, double station, List<RoadPaint> into,
        bool startsAtJunction, bool endsAtJunction, TileId? tile)
    {
        var side = right ? seg.Attributes.Right : seg.Attributes.Left;
        float sign = right ? 1f : -1f, half = seg.Width * 0.5f + side.ShiftStartCm / 100f, lane = side.BikeDm / 10f;
        AddDashed(seg, sign * (half - lane), station, into, PaintType.YellowDashed, Yellow,
            BikePlanner.LineWidth, BikePlanner.Dash, BikePlanner.Gap, tile);
        Symbols(seg, sign * (half - lane * 0.5f), right, into, startsAtJunction, endsAtJunction);
    }

    /// <summary>
    /// The Velo symbol of a bike lane or path at <paramref name="offset"/>: one,
    /// <see cref="BikePlanner.SymbolFromEnd"/> past the end where its riders come in, when that end
    /// is flagged a junction (Stadt Bern C 2.10.2 §5 asks for one at the start and one at the end
    /// of every Radstreifen; the end's is left out: a town's short pieces between junctions would
    /// carry four per piece). The right side's riders come in at the start, the left side's at the
    /// end. None on a piece shorter than <see cref="BikePlanner.SymbolMinLength"/>.
    /// </summary>
    public static int Symbols(RoadSegment seg, float offset, bool right, List<RoadPaint> into,
        bool atStart, bool atEnd)
    {
        if (right ? !atStart : !atEnd) return 0;
        double length = RoadPaintGeometry.Length(RoadPaintGeometry.Offset(seg, RoadPaint.FileOffset(offset)));
        float size = BikePlanner.SymbolSize, gap = BikePlanner.SymbolFromEnd;
        if (length < BikePlanner.SymbolMinLength) return 0;
        double from = right ? gap : length - gap - size;
        Add(into, RoadPaint.AlongSegment(seg, PaintType.BikeSymbol, Yellow, size, 0, 0, offset, from, from + size,
            right ? (byte)0 : RoadPaintGeometry.BikeReversed));
        return 1;
    }

    /// <summary>
    /// Motorway, expressway and ramp lines on the lanes <see cref="RoadCrossSection"/> lays out
    /// (#117), so paint, traffic and the carriageway agree: on a one-way carriageway, in its
    /// direction of travel, the left edge line between the inner margin and the fast lane, the
    /// right one between the slow lane and the hard shoulder, dashes between the lanes. An
    /// undivided one (a two-way bore) has a margin on both edges. False, to fall back on the
    /// proportional layout, when the direction is unknown or the lanes do not fit the width
    /// (v1/v2 widths).
    /// </summary>
    /// <summary>
    /// A one-way high-speed road's two Randlinien (#2381), offsets from its centreline in its travel frame (left of travel
    /// negative), as <see cref="CrossSectionLines"/> lays them; null for any other road or where its lanes do not fit.
    /// </summary>
    public static (float Left, float Right)? OneWayEdgeLines(RoadSegment seg)
    {
        var c = seg.Class;
        if (!RoadCrossSection.IsHighSpeed(c) || seg.Attributes.OneWay == 0) return null;
        float half = seg.Width * 0.5f, lane = RoadCrossSection.LaneWidth(c), edgeW = HighSpeedEdge(c);
        int lanes = Math.Max(seg.Attributes.LanesForward, seg.Attributes.LanesBackward);
        if (lanes <= 0) lanes = RoadCrossSection.DefaultLanes(c, true);
        float block = lanes * lane;
        if (block > seg.Width + 0.01f) return null;
        float left = -half + Math.Min(RoadCrossSection.InnerMargin(c), seg.Width - block);
        return (left - Math.Min(edgeW * 0.5f, left + half), left + block + Math.Min(edgeW * 0.5f, half - left - block));
    }

    /// <summary>
    /// A one-way high-speed carriageway's lines under a country's <see cref="FreewayMarkings"/> (#2488): where
    /// <see cref="CrossSectionLines"/> lays them, the left edge line in its colour, the lines at its widths and dashes. False
    /// for any other road, or where the lanes do not fit (the proportional layout then, as for the Swiss).
    /// </summary>
    private static bool FreewayLines(RoadSegment seg, List<RoadPaint> into, double station, TileId? tile, FreewayMarkings fw)
    {
        var c = seg.Class;
        var a = seg.Attributes;
        if (!RoadCrossSection.IsHighSpeed(c) || a.OneWay == 0) return false;
        float half = seg.Width * 0.5f, lane = RoadCrossSection.LaneWidth(c);
        int lanes = Math.Max(a.LanesForward, a.LanesBackward);
        if (lanes <= 0) lanes = RoadCrossSection.DefaultLanes(c, true);
        float block = lanes * lane;
        if (block > seg.Width + 0.01f) return false;
        float left = -half + Math.Min(RoadCrossSection.InnerMargin(c), seg.Width - block);
        float s = a.OneWay;
        float leftEdge = left - Math.Min(fw.Line * 0.5f, left + half), rightEdge = left + block + Math.Min(fw.Line * 0.5f, half - left - block);
        Add(into, RoadPaint.AlongSegment(seg, fw.LeftEdgeRgba == White ? PaintType.WhiteSolid : PaintType.YellowSolid, fw.LeftEdgeRgba, fw.Line, 0, 0, s * leftEdge));
        Add(into, RoadPaint.AlongSegment(seg, PaintType.WhiteSolid, White, fw.Line, 0, 0, s * rightEdge));
        for (int k = 1; k < lanes; k++)
            AddDashed(seg, s * (left + k * lane), station, into, PaintType.WhiteDashed, White, fw.Line, fw.Dash, fw.Gap, tile);
        return true;
    }

    private static bool CrossSectionLines(RoadSegment seg, Action<float, bool> line)
    {
        var c = seg.Class;
        if (!RoadCrossSection.IsHighSpeed(c)) return false;
        var a = seg.Attributes;
        float half = seg.Width * 0.5f, lane = RoadCrossSection.LaneWidth(c), edgeW = HighSpeedEdge(c);

        if (a.OneWay != 0)
        {
            int lanes = Math.Max(a.LanesForward, a.LanesBackward);
            if (lanes <= 0) lanes = RoadCrossSection.DefaultLanes(c, true);
            float block = lanes * lane;
            if (block > seg.Width + 0.01f) return false;
            float left = -half + Math.Min(RoadCrossSection.InnerMargin(c), seg.Width - block);
            float s = a.OneWay;   // travel frame to drawing frame: right of travel is left of the drawing when against it
            // a Randlinie is not part of the lane (ASTRA 11001): it lies just outside it
            line(s * (left - Math.Min(edgeW * 0.5f, left + half)), false);
            line(s * (left + block + Math.Min(edgeW * 0.5f, half - left - block)), false);
            for (int k = 1; k < lanes; k++) line(s * (left + k * lane), true);
            return true;
        }

        if ((seg.Flags & RoadFlags.Divided) != 0) return false;
        int back = Math.Max(1, (int)a.LanesBackward), fwd = Math.Max(1, (int)a.LanesForward);
        float all = (back + fwd) * lane;
        if (all > seg.Width + 0.01f) return false;
        float edge = -all * 0.5f;   // the margins share what the lanes leave
        float outside = Math.Min(edgeW * 0.5f, half + edge);
        line(edge - outside, false);
        line(-edge + outside, false);
        for (int k = 1; k < back + fwd; k++) line(edge + k * lane, !(back + fwd >= 4 && k == back));   // #700: solid centre with four lanes or more
        return true;
    }

    private static void AddDashed(RoadSegment seg, float offset, double station, List<RoadPaint> into, TileId? tile, MarkingRules rules)
    {
        var (dash, gap) = Leitlinie(seg, rules);
        AddDashed(seg, offset, station, into, PaintType.WhiteDashed, White, rules.LineWidth, dash, gap, tile);
    }

    /// <summary>
    /// A broken line's dash and gap under <paramref name="rules"/>: <see cref="Leitlinie(RoadSegment)"/> for the Swiss, the
    /// set's town or country dashes otherwise (motorways keep their own).
    /// </summary>
    public static (float Dash, float Gap) Leitlinie(RoadSegment seg, MarkingRules rules) =>
        rules.IsSwiss || RoadCrossSection.IsHighSpeed(seg.Class) ? Leitlinie(seg) : rules.Broken(seg.Attributes.Has(RoadAttrFlags.Urban));

    /// <summary>A dashed line along the segment, phased on its TLM line's metre so dashes run on across seams.</summary>
    public static void AddDashed(RoadSegment seg, float offset, double station, List<RoadPaint> into,
        PaintType type, uint rgba, float width, float dash, float gap, TileId? tile = null)
    {
        var line = RoadPaintGeometry.Offset(seg, RoadPaint.FileOffset(offset));
        if (line.Length < 6) return;
        double length = RoadPaintGeometry.Length(line);
        double period = dash + gap;
        double phase = station - Math.Floor(station / period) * period;
        bool seamStart = OnSeam(seg.Points, 0, tile), seamEnd = OnSeam(seg.Points, seg.PointCount - 1, tile);

        // the dash already running at the first point: the seam cut it, or it is long enough to keep
        double first = phase < 1e-6 ? 0 : period - phase;
        if (phase >= 1e-6 && phase < dash)
        {
            double lead = Math.Min(dash - phase, length);
            if (seamStart || lead >= 0.4 * dash)
                Add(into, RoadPaint.AlongSegment(seg, type, rgba, width, 0, 0, offset, 0,
                    lead >= length ? double.PositiveInfinity : lead));
        }

        if (first >= length) return;
        double end = length;
        if (!seamEnd)
        {
            double lastStart = first + Math.Floor((length - first) / period) * period;
            if (length - lastStart < 0.4 * dash) end = lastStart - gap;
        }
        if (end - first > 1e-3)
            Add(into, RoadPaint.AlongSegment(seg, type, rgba, width, dash, gap, offset, first,
                end >= length ? double.PositiveInfinity : end));
    }

    private static void Add(List<RoadPaint> into, RoadPaint paint)
    {
        if (paint.Vertices.Length >= 6) into.Add(paint);
    }

    /// <summary>Whether a tile-local point is on its tile's edge (#1507: the tile's own edge through the units; without one, the 1 km square's).</summary>
    private static bool OnSeam(float[] p, int i, TileId? tile)
    {
        const float eps = 0.01f;
        float x = p[i * 3], z = p[i * 3 + 2];
        if (tile is { } t) return Plane.OnEdge(t, x, z, eps);
        return MathF.Abs(x) < eps || MathF.Abs(z) < eps || MathF.Abs(x - TileSize) < eps || MathF.Abs(z - TileSize) < eps;
    }

    // ---- lane arrows (#123, shared with #499's aisle arrows) --------------------------------
    //
    // These outlines were traced once, from the real SSV drawing, after two attempts from memory
    // came out wrong (`turn-lanes`). They live here rather than in the turn-lane planner so that
    // the car park aisles draw the same arrow rather than a second copy of it
    // (`dead-code-and-shared-helpers`).
    /// <summary>Length of a straight lane arrow, tail to tip.</summary>
    public const double ArrowLength = 6.5;

    /// <summary>
    /// Lane arrows (Einspurpfeile, SSV 6.06), outlines traced from the Wikimedia Commons diagram
    /// <c>CH-Markierung-606-Einspurpfeile.svg</c> (path data in its units, y up = the driver's left;
    /// tail x, shaft centre y): straight, a dart head with notches where the barbs meet the shaft;
    /// left, the shaft jogging left near its end into an open corner head pointing 45 degrees
    /// forward-left; straight + right, the straight arrow with a short barb leaving its shaft to the
    /// right. Right and straight + left are their mirrors. Scaled so the straight one is
    /// <see cref="ArrowLength"/> long (the Stadt Bern Normalien's 6.50 m); the shaft comes out
    /// 0.175 m.
    /// </summary>
    private static readonly (double Tail, double Centre, double[] Xy) StraightOutline = (449.281, 390.959,
    [
        912.961, 362.883, 1026, 380.879, 449.281, 380.879, 449.281, 401.039, 1027.44, 401.039, 912.961, 420.48,
        912.961, 438.48, 1198.08, 391.68, 912.961, 344.16,
    ]);

    private static readonly (double Tail, double Centre, double[] Xy) LeftOutline = (449.281, 671.039,
    [
        1057.68, 654.48, 1110.24, 701.277, 939.602, 660.961, 449.281, 660.961, 449.281, 681.117, 927.359, 681.117,
        1066.32, 712.078, 912.961, 712.078, 913.684, 733.684, 1210.32, 733.684, 1091.52, 619.199,
    ]);

    private static readonly (double Tail, double Centre, double[] Xy) StraightRightOutline = (443.52, 141.838,
    [
        907.203, 113.762, 1020.24, 131.758, 616.316, 131.758, 699.121, 65.5195, 704.879, 113.762, 740.879, 110.16,
        731.52, 29.5195, 585.359, 47.5195, 586.801, 66.957, 668.16, 56.879, 570.961, 131.758, 443.52, 131.758,
        443.52, 151.918, 1021.68, 151.918, 907.203, 170.641, 907.203, 189.359, 1192.32, 141.84, 907.203, 95.0391,
    ]);

    private static readonly Dictionary<PaintArrow, (Vec2[] Points, int[] Triangles)> ArrowShapes = new()
    {
        [PaintArrow.Straight] = Shape(StraightOutline, mirror: false),
        [PaintArrow.Left] = Shape(LeftOutline, mirror: false),
        [PaintArrow.Right] = Shape(LeftOutline, mirror: true),
        [PaintArrow.Straight | PaintArrow.Right] = Shape(StraightRightOutline, mirror: false),
        [PaintArrow.Straight | PaintArrow.Left] = Shape(StraightRightOutline, mirror: true),
    };

    /// <summary>A lane arrow of these moves is drawn (no SSV arrow for left and right, nor for all three: a lane making every move has none).</summary>
    public static bool HasArrow(PaintArrow kind) => ArrowShapes.ContainsKey(kind);

    /// <summary>An outline in metres, (forward, left) from the tail, and its triangles.</summary>
    private static (Vec2[] Points, int[] Triangles) Shape((double Tail, double Centre, double[] Xy) o, bool mirror)
    {
        double scale = ArrowLength / (1198.08 - 449.281);
        var pts = new Vec2[o.Xy.Length / 2];
        for (int i = 0; i < pts.Length; i++)
            pts[i] = new Vec2((o.Xy[i * 2] - o.Tail) * scale, (o.Xy[i * 2 + 1] - o.Centre) * scale * (mirror ? -1 : 1));
        return (pts, Junctions.EarClip.Triangulate(pts).ToArray());
    }

    /// <summary>
    /// A lane arrow (#123) as paint triangles, its tail at (x, z) and pointing along (fx, fz)
    /// (tile-local, X east and Z south); shapes in <see cref="ArrowShapes"/>. Its height runs from
    /// <paramref name="y"/> at the tail to <paramref name="tipY"/> <see cref="ArrowLength"/> ahead
    /// (#639): one height for the whole arrow put the head of one on a climbing approach under the
    /// road, where it vanished up close. Across the arrow the road is level.
    /// </summary>
    public static RoadPaint Arrow(double x, double y, double z, double fx, double fz, PaintArrow kind, double tipY) =>
        Arrow(x, y, z, fx, fz, kind, tipY, ArrowShapes[kind]);

    /// <summary>
    /// OTM Book 11 "Markings and Delineation" (March 2000), s. 3.12 "Symbols" p. 104 and Figure 53 "Standard Pavement Markings
    /// (Arrows)" p. 110 (#2505, #2513): Ontario's three lane-use arrows, their outlines taken from the figure's own vector paths
    /// (the PDF's page 110) and scaled by its grid, 15 cm across and 30 cm along. (forward, left) in metres from the middle of the
    /// tail, round the outline. TAC's MUTCDC draws the same family but is not free to read, so it is not used. Where the SSV head
    /// is wide and short and a turn's turns 45 degrees forward (read as straight on from a driver's eye, the user's London trailer),
    /// the OTM head is long and narrow, and a turn's points square to the side.
    /// </summary>
    /// <remarks>The through arrow: 6.90 m, a 0.27 m shaft 2.7 m long into a head 0.74 m wide.</remarks>
    private static readonly double[] OtmThroughOutline =
    [
        0.000, -0.137, 2.707, -0.137, 2.098, -0.368, 6.902, -0.007, 2.085, 0.368, 2.707, 0.130, 0.000, 0.130,
    ];

    /// <remarks>The right-turn arrow: 5.98 m, its 0.27 m shaft rising 2.2 m and bending a quarter round into a head square to the
    /// right, its tip 3.9 m from the tail and 1.35 m from the shaft's outer edge.</remarks>
    private static readonly double[] OtmRightOutline =
    [
        0.000, 0.410, 2.227, 0.410, 2.461, 0.398, 2.642, 0.346, 2.836, 0.236, 2.966, 0.120, 3.017, 0.003, 2.991, -0.152,
        1.593, -0.074, 3.885, -0.676, 5.983, -0.010, 4.403, -0.146, 4.429, -0.010, 4.429, 0.094, 4.390, 0.217, 4.286, 0.359,
        4.144, 0.475, 3.937, 0.579, 3.730, 0.637, 3.276, 0.676, 0.000, 0.676,
    ];

    /// <remarks>The through-and-right arrow: 9.71 m, the through head on a 0.27 m shaft, the right head branching off it 1.6 m up,
    /// 1.60 m across.</remarks>
    private static readonly double[] OtmThroughRightOutline =
    [
        0.000, 0.301, 0.894, 0.301, 1.101, 0.282, 1.295, 0.224, 1.437, 0.133, 1.580, -0.003, 1.632, -0.138, 1.645, -0.261,
        0.298, -0.209, 2.512, -0.798, 4.623, -0.106, 3.043, -0.261, 3.056, -0.132, 3.056, -0.041, 3.017, 0.075, 2.953, 0.172,
        2.797, 0.301, 5.387, 0.301, 4.856, 0.043, 6.449, 0.172, 7.032, 0.217, 9.052, 0.379, 9.713, 0.431, 8.210, 0.553,
        4.856, 0.798, 5.374, 0.573, 0.000, 0.573,
    ];

    /// <summary>The OTM arrows (#2513) by their moves, a left one the mirror of its right.</summary>
    private static readonly Dictionary<PaintArrow, (Vec2[] Points, int[] Triangles)> OtmShapes = new()
    {
        [PaintArrow.Straight] = OtmShape(OtmThroughOutline, PaintArrow.Straight),
        [PaintArrow.Right] = OtmShape(OtmRightOutline, PaintArrow.Right),
        [PaintArrow.Left] = OtmShape(OtmRightOutline, PaintArrow.Left),
        [PaintArrow.Straight | PaintArrow.Right] = OtmShape(OtmThroughRightOutline, PaintArrow.Straight | PaintArrow.Right),
        [PaintArrow.Straight | PaintArrow.Left] = OtmShape(OtmThroughRightOutline, PaintArrow.Straight | PaintArrow.Left),
    };

    /// <summary>
    /// An OTM outline as drawn in place of the SSV arrow of the same moves: mirrored for a left one, and moved along so that its
    /// front reaches <see cref="ArrowLength"/>, as the SSV arrow's does. The planner sets an arrow's front 5 m short of the stop
    /// line (Bern Normalien C 2.10.17); OTM gives no distance, so a longer OTM arrow reaches further back and a shorter one starts
    /// later. Wound as the SSV arrow, so the two draw alike.
    /// </summary>
    private static (Vec2[] Points, int[] Triangles) OtmShape(double[] outline, PaintArrow kind)
    {
        bool mirror = (kind & PaintArrow.Left) != 0;
        int n = outline.Length / 2;
        double front = double.MinValue;
        for (int i = 0; i < n; i++) front = Math.Max(front, outline[i * 2]);
        var pts = new Vec2[n];
        for (int i = 0; i < n; i++)
            pts[i] = new Vec2(outline[i * 2] + ArrowLength - front, mirror ? -outline[i * 2 + 1] : outline[i * 2 + 1]);
        if (Math.Sign(SignedArea(pts)) != Math.Sign(SignedArea(ArrowShapes[kind].Points))) Array.Reverse(pts);
        return (pts, Junctions.EarClip.Triangulate(pts).ToArray());
    }

    private static double SignedArea(IReadOnlyList<Vec2> p)
    {
        double a = 0;
        for (int i = 0; i < p.Count; i++) a += p[i].X * p[(i + 1) % p.Count].Y - p[(i + 1) % p.Count].X * p[i].Y;
        return a * 0.5;
    }

    /// <summary>
    /// A lane arrow as OTM Book 11 Fig. 53 draws it (#2505, #2513, <c>MarkingRules.OtmArrows</c>): the SSV <see cref="Arrow"/> it
    /// replaces read back off its vertices (its tail, its way and its heights, a turn and a shift of the shape) and redrawn there in
    /// <see cref="OtmShapes"/>' outline. Null for any other paint, or one that is not such an arrow.
    /// </summary>
    public static RoadPaint? OtmArrow(RoadPaint arrow)
    {
        if (arrow.Type != PaintType.Arrow || arrow.Shape != PaintShape.Triangles) return null;
        var kind = (PaintArrow)arrow.Variant;
        if (!OtmShapes.TryGetValue(kind, out var otm) || !ArrowShapes.TryGetValue(kind, out var swiss)) return null;
        var v = arrow.Vertices;
        var pts = swiss.Points;
        int n = pts.Length;
        if (v.Length != n * 3) return null;
        // the shape's (forward, left) onto the tile's (x, z): x = tx + fx·F + fz·L, z = tz + fz·F - fx·L
        double pf = 0, pl = 0, wx = 0, wz = 0;
        for (int i = 0; i < n; i++) { pf += pts[i].X; pl += pts[i].Y; wx += v[i * 3]; wz += v[i * 3 + 2]; }
        pf /= n; pl /= n; wx /= n; wz /= n;
        double sx = 0, sz = 0;
        for (int i = 0; i < n; i++)
        {
            double af = pts[i].X - pf, al = pts[i].Y - pl, bx = v[i * 3] - wx, bz = v[i * 3 + 2] - wz;
            sx += af * bx - al * bz;
            sz += al * bx + af * bz;
        }
        double len = Math.Sqrt(sx * sx + sz * sz);
        if (len < 1e-9) return null;
        double fx = sx / len, fz = sz / len;
        double tx = wx - (fx * pf + fz * pl), tz = wz - (fz * pf - fx * pl);
        // the heights run from the tail's to the tip's along the arrow: the line through them
        double mf = 0, my = 0, sff = 0, sfy = 0;
        for (int i = 0; i < n; i++) { mf += pts[i].X; my += v[i * 3 + 1]; }
        mf /= n; my /= n;
        for (int i = 0; i < n; i++) { sff += (pts[i].X - mf) * (pts[i].X - mf); sfy += (pts[i].X - mf) * (v[i * 3 + 1] - my); }
        double slope = sff > 1e-9 ? sfy / sff : 0, y0 = my - slope * mf;
        // not an arrow drawn by Arrow (moved, scaled or bent since): left as it is
        for (int i = 0; i < n; i++)
        {
            double ex = tx + fx * pts[i].X + fz * pts[i].Y - v[i * 3], ez = tz + fz * pts[i].X - fx * pts[i].Y - v[i * 3 + 2];
            if (ex * ex + ez * ez > 0.05 * 0.05) return null;
        }
        var redrawn = Arrow(tx, y0, tz, fx, fz, kind, y0 + slope * ArrowLength, otm);
        return new RoadPaint
        {
            Shape = redrawn.Shape, Type = redrawn.Type, Variant = redrawn.Variant, Rgba = arrow.Rgba, Width = arrow.Width, Dash = arrow.Dash,
            Gap = arrow.Gap, Vertices = redrawn.Vertices, Indices = redrawn.Indices, Segment = arrow.Segment, Offset = arrow.Offset,
            From = arrow.From, To = arrow.To, Transition = arrow.Transition, Boundary = arrow.Boundary,
        };
    }

    private static RoadPaint Arrow(double x, double y, double z, double fx, double fz, PaintArrow kind, double tipY,
        (Vec2[] Points, int[] Triangles) shape)
    {
        double len = Math.Sqrt(fx * fx + fz * fz);
        fx /= len; fz /= len;
        // the driver's left, X east and Z south: forward (fx, fz) turned a quarter to the left
        double lx = fz, lz = -fx;
        var (pts, tris) = shape;
        var v = new float[pts.Length * 3];
        for (int i = 0; i < pts.Length; i++)
        {
            v[i * 3] = (float)(x + fx * pts[i].X + lx * pts[i].Y);
            v[i * 3 + 1] = (float)(y + (tipY - y) * pts[i].X / ArrowLength);
            v[i * 3 + 2] = (float)(z + fz * pts[i].X + lz * pts[i].Y);
        }
        return new RoadPaint
        {
            Shape = PaintShape.Triangles, Type = PaintType.Arrow, Variant = (byte)kind, Rgba = PaintEmitter.White,
            Vertices = v, Indices = tris.Select(i => (ushort)i).ToArray(),
        };
    }

    /// <summary>
    /// The wheelchair symbol in a disabled bay (#499): a 1.2 m roundel, drawn as a filled disc with
    /// the figure cut out of it in the bay's own direction. Triangles, like every other glyph.
    /// </summary>
    public static RoadPaint DisabledBay(double x, double y, double z, double headingRad, double size)
    {
        // a disc of 24 segments, then the figure as three bars laid over it in the bay's direction:
        // at a car park's scale the roundel is what reads, and a traced pictogram would be invisible
        const int segments = 24;
        double r = size * 0.5;
        var v = new List<float>((segments + 1) * 3);
        var idx = new List<ushort>(segments * 3);
        v.AddRange([(float)x, (float)y, (float)z]);
        for (int i = 0; i <= segments; i++)
        {
            double a = headingRad + i * Math.Tau / segments;
            v.AddRange([(float)(x + Math.Cos(a) * r), (float)y, (float)(z - Math.Sin(a) * r)]);
        }
        for (int i = 0; i < segments; i++)
            idx.AddRange([0, (ushort)(i + 1), (ushort)(i + 2)]);

        return new RoadPaint
        {
            Shape = PaintShape.Triangles, Type = PaintType.DisabledBay, Rgba = Blue,
            Vertices = v.ToArray(), Indices = idx.ToArray(),
        };
    }

    /// <summary>The blue of a Swiss parking sign and a disabled bay roundel (SNV 640 877).</summary>
    public const uint Blue = 0x1F5FA8FF;
}
