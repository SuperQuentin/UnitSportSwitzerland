namespace UnitSport.Tools.RoadGen.Rewrite;
using System.Globalization;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Junctions;
using UnitSport.Tools.RoadGen.Layout;
using UnitSport.Tools.RoadGen.Meshing;
using UnitSport.Tools.RoadGen.Network;

/// <summary>
/// Bike infrastructure in the network stage (#120, <see cref="BikePlanner"/>): the street layout
/// of separated paths, their paint, and the lanes and paths carried on through a node no plan writes; the crossings of a planned
/// junction are <c>BikeCrossWrite</c>'s.
/// </summary>
public static partial class TileRewriter
{
    /// <summary>The red stops this short of the yellow lines and the kerb (Stadt Bern C 2.10.10: 5 cm).</summary>
    private const float RedInset = 0.05f;

    /// <summary>The stroke key of a link that may carry a separated path: its TLM line, else its first point.</summary>
    private static string? BikeStrokeKey(RoadLink link)
    {
        if (link.Tag is not Source s) return null;
        var a = s.Segment.Attributes;
        if (!s.Line.BikeWanted && !a.Left.HasTrack && !a.Right.HasTrack) return null;
        return s.Key is { } k
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{k.Uuid}:{k.Part}")
            : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"~{s.Line.Plan[0].X:F1},{s.Line.Plan[0].Y:F1}");
    }

    /// <summary>A path this short of a junction's mouth is carried on to it (<see cref="PathsToMouth"/>).</summary>
    private const double CrossingLookIn = 8.0;

    /// <summary>
    /// A street's separated path (and the sidewalk beside it) that stops within <see cref="CrossingLookIn"/> m of a
    /// junction's mouth goes on to the mouth (#700, the user's rule: the path reaches the road it crosses before its
    /// crossing starts). A joining road's corner zone stops it a few metres short where the junction's setback is small;
    /// the pieces between take the side as it is where it starts. <paramref name="atStart"/>/<paramref name="atEnd"/>:
    /// which ends of the street are a junction's mouth.
    /// </summary>
    private static List<RoadSegment> PathsToMouth(List<RoadSegment> pieces, bool atStart, bool atEnd)
    {
        if (pieces.Count < 2) return pieces;
        var result = new List<RoadSegment>(pieces);
        foreach (bool fromStart in (ReadOnlySpan<bool>)[true, false])
        {
            if (fromStart ? !atStart : !atEnd) continue;
            foreach (bool right in (ReadOnlySpan<bool>)[false, true])
            {
                RoadSide SideOf(RoadSegment s) => right ? s.Attributes.Right : s.Attributes.Left;
                double gap = 0;
                int p = 0;
                for (; p < result.Count; p++)
                {
                    var piece = fromStart ? result[p] : result[^(p + 1)];
                    if (SideOf(piece).HasTrack) break;
                    gap += RoadPaintGeometry.Length(piece.Points);
                    if (gap > CrossingLookIn) break;
                }
                if (p == 0 || p >= result.Count || gap > CrossingLookIn) continue;
                var found = SideOf(fromStart ? result[p] : result[^(p + 1)]);
                for (int q = 0; q < p; q++)
                {
                    int index = fromStart ? q : result.Count - 1 - q;
                    var s = result[index];
                    result[index] = new RoadSegment
                    {
                        Class = s.Class, Surface = s.Surface, Flags = s.Flags, Width = s.Width, Points = s.Points,
                        Attributes = right ? s.Attributes with { Right = found } : s.Attributes with { Left = found },
                    };
                }
            }
        }
        return result;
    }

    /// <summary>A link end that is a junction's mouth or a dead end (not a road simply carrying on).</summary>
    private static bool EndsAtJunction(RoadNetwork net, int node) =>
        node < 0 || node >= net.Nodes.Count || net.Nodes[node].Degree != 2;

    /// <summary>
    /// The paint of a street's separated paths, piece by piece: the yellow dashed line between a
    /// path at the sidewalk's height and the sidewalk (layouts 1 and 2), and a Velo symbol where
    /// the path starts or ends (a junction, or a stretch without it).
    /// </summary>
    public static void EmitTrackPaint(List<RoadSegment> pieces, bool startsAtJunction, bool endsAtJunction,
        List<RoadPaint> into, TileId tile)
    {
        static bool Track(RoadSegment s, bool right) => (right ? s.Attributes.Right : s.Attributes.Left).HasTrack;
        bool lined = MarkingRules.For(tile).TrackSidewalkLine;   // Ontario's none (#2850)
        for (int i = 0; i < pieces.Count; i++)
        {
            var p = pieces[i];
            foreach (bool right in (ReadOnlySpan<bool>)[false, true])
            {
                var side = right ? p.Attributes.Right : p.Attributes.Left;
                if (!side.HasTrack) continue;
                // beside a turn lane's widening the side is shifted out (#123): along a steady shift the
                // paint moves with it, along a taper (a varying shift) there is none
                bool dashed = lined && StreetPaint.TrackLined(side);
                if (side.ShiftStartCm != side.ShiftEndCm) { if (dashed) PaintEmitter.TaperTrackLine(p, right, into); continue; }
                float sign = right ? 1f : -1f, half = p.Width * 0.5f + side.ShiftStartCm / 100f;
                if (dashed)
                    PaintEmitter.AddDashed(p, sign * (half + (side.VergeDm + side.BikeDm) / 10f), 0, into,
                        PaintType.YellowDashed, PaintEmitter.Yellow, BikePlanner.LineWidth, BikePlanner.Dash, BikePlanner.Gap, tile);
                bool atStart = i == 0 ? startsAtJunction : !Track(pieces[i - 1], right);
                bool atEnd = i == pieces.Count - 1 ? endsAtJunction : !Track(pieces[i + 1], right);
                PaintEmitter.Symbols(p, sign * (half + RoadStreetSection.TrackCentre(side)), right, into, atStart, atEnd);
            }
        }
    }

    /// <summary>
    /// The bike lanes and separated paths carried on through the nodes no plan writes (#120, #2934: a joint or bend of a road, a way
    /// joining one), along the road carried straight through: a main road's two arms, at any other node each pair of car arms
    /// turning less than 60 degrees. A lane on a side of both arms goes on as its yellow line, a path as its bands
    /// (<see cref="BridgePath"/>) instead of stopping at a sidewalk corner. A road joining on that side is a planned junction's
    /// (<c>BikeCrossWrite</c>).
    /// </summary>
    private static void EmitUnplannedBikesThrough(PriorityResult unplanned, RoadGenResult result,
        Dictionary<int, (RoadSegment Segment, TileId Tile, RoadSegment Painted)> segmentOf, Dictionary<RoadSegment, List<RoadSegment>> finalPieces,
        HashSet<TileId> block, HashSet<TileId> wanted, Dictionary<TileId, List<RoadPaint>> paint,
        Dictionary<TileId, List<(RoadAreaProp Band, List<Vec2> Ring)>> bridges, BikePlanner.Stats stats)
    {
        var net = result.Network;
        bool IsCar(int linkId) => net.Links[linkId].Tag is Source s && PriorityPlanner.IsCarRoad(s.Segment.Class)
            && (s.Segment.Flags & RoadFlags.Stairs) == 0;
        foreach (var (junction, plan) in unplanned.Plans)
        {
            if (plan.Arms.Count != junction.Arms.Count) continue;
            var home = Home(junction);
            if (!block.Contains(home) || !wanted.Contains(home)) continue;
            var anchors = Anchors(junction, net);
            if (anchors.Count == 0) continue;

            // the roads carried straight through: the main road, else every straight pair of car arms
            var car = Enumerable.Range(0, junction.Arms.Count).Where(i => IsCar(junction.Arms[i].LinkId)).ToList();
            var pairs = new List<(int A, int B)>();
            if (plan.Kind == PriorityPlanner.Kind.Main)
            {
                var main = Enumerable.Range(0, plan.Arms.Count).Where(i => plan.Arms[i].Role == PriorityPlanner.Role.Main).ToArray();
                if (main.Length == 2) pairs.Add((main[0], main[1]));
            }
            else if (plan.Kind is not (PriorityPlanner.Kind.Roundabout or PriorityPlanner.Kind.HighSpeed))
            {
                var used = new HashSet<int>();
                foreach (var (x, y) in car.SelectMany(x => car.Where(y => y > x).Select(y => (x, y)))
                             .OrderByDescending(p => -Math.Cos(junction.Arms[p.x].OutwardHeading - junction.Arms[p.y].OutwardHeading)))
                    if (!used.Contains(x) && !used.Contains(y)) { used.Add(x); used.Add(y); pairs.Add((x, y)); }
            }

            foreach (var (ia, ib) in pairs)
            {
                var a = junction.Arms[ia];
                var b = junction.Arms[ib];
                if (-Math.Cos(a.OutwardHeading - b.OutwardHeading) < 0.5) continue;   // turns more than 60 degrees
                Vec2 from = (a.Left + a.Right) * 0.5, to = (b.Left + b.Right) * 0.5;
                var ua = Vec2.FromHeading(a.OutwardHeading);
                var ub = Vec2.FromHeading(b.OutwardHeading);

                // an arm's bike side at the node, on its left or right looking outward, and how far in from the mouth its path or lane
                // starts (#700: with a short setback a corner can stop it a few metres in, and it is carried on from there)
                (RoadSide Side, double Inset) SideOf(int armIndex, bool armLeft)
                {
                    var arm = junction.Arms[armIndex];
                    var end = plan.Arms[armIndex].End;
                    bool segRight = (end == LinkEnd.End) == armLeft;   // looking outward, an arm ending here has the drawing's right on its left
                    if (segmentOf.TryGetValue(arm.LinkId, out var so))
                    {
                        var pieces = finalPieces.TryGetValue(so.Segment, out var list) && list.Count > 0 ? list : [so.Segment];
                        double inset = 0;
                        for (int p = 0; p < pieces.Count && inset <= CrossingLookIn; p++)
                        {
                            var piece = end == LinkEnd.Start ? pieces[p] : pieces[^(p + 1)];
                            var side = segRight ? piece.Attributes.Right : piece.Attributes.Left;
                            if (side.HasTrack || side.HasLane) return (side, inset);
                            inset += RoadPaintGeometry.Length(piece.Points);
                        }
                        return default;
                    }
                    // an arm in the halo: its lanes as the line decided them (paths are not known there)
                    if (net.Links[arm.LinkId].Tag is not Source src) return default;
                    var attrs = CrossSectionPlanner.Attributes(src.Line);
                    var s = segRight ? attrs.Right : attrs.Left;
                    return s.HasLane ? (s, 0) : default;
                }

                for (int k = 0; k < 2; k++)
                {
                    var (ca, cb) = k == 0 ? (a.Left, b.Right) : (a.Right, b.Left);
                    var (sa, insetA) = SideOf(ia, armLeft: k == 0);
                    var (sb, insetB) = SideOf(ib, armLeft: k != 0);
                    double sideSign = Math.Sign(ua.Cross(ca - from));
                    if (car.Any(i => i != ia && i != ib && Math.Sign(ua.Cross(Vec2.FromHeading(junction.Arms[i].OutwardHeading))) == sideSign)) continue;
                    Vec2 da = (ca - from).Normalized(), db = (cb - to).Normalized();
                    ca += ua * insetA;
                    cb += ub * insetB;
                    // a curve through the node, offset from the carriageway edge (+ outward, - inward) at each arm
                    List<Vec2> Bezier(double oa, double ob)
                    {
                        var pa = ca + da * oa;
                        var pb = cb + db * ob;
                        var control = junction.Centre + ((pa - from) + (pb - to)) * 0.5;
                        var line = new List<Vec2>();
                        for (int s = 0; s <= 8; s++)
                        {
                            double t = s / 8.0, mt = 1 - t;
                            line.Add(pa * (mt * mt) + control * (2 * mt * t) + pb * (t * t));
                        }
                        return line;
                    }

                    if (sa.HasLane && sb.HasLane)
                    {
                        // (#2441: a profile marking no riders' way through a junction paints none, OTM Book 11 s. 3.9 p. 89)
                        if (MarkingRules.For(home).BikeJunctionMarks)
                            Get(paint, home).Add(new RoadPaint
                            {
                                Shape = PaintShape.Polyline, Type = PaintType.YellowDashed, Rgba = PaintEmitter.Yellow, Width = BikePlanner.LineWidth,
                                Dash = BikePlanner.Dash, Gap = BikePlanner.Dash,
                                Vertices = Local(home, Polyline.Simplify(Bezier(-sa.BikeDm / 10.0, -sb.BikeDm / 10.0), 0.02), p => HeightAt(anchors, p), 0f),
                            });
                        stats.LanesThrough++;
                    }
                    else if (sa.HasTrack && sb.HasTrack && BridgePath(home, sa, sb, ua, ub, Bezier, p => HeightAt(anchors, p)) is { } bands)
                    {
                        Get(bridges, home).AddRange(bands);
                        stats.PathsThrough++;
                    }
                }
            }
        }
    }

    /// <summary>
    /// The sides carried on to the kerb, laid (#711): two that cross in one corner (each arm's path carried across the other's
    /// road) would lie over each other: neither is laid, the corner planner lays that corner in its sides' bands (path along the
    /// kerb, sidewalk outside), and both crossings start at its kerb. Returns how many were left to their corner.
    /// </summary>
    private static int LayCarriedSides(List<(TileId Home, List<(RoadAreaProp Band, List<Vec2> Ring)> Bands)> carriedSides,
        Dictionary<TileId, List<(RoadAreaProp Band, List<Vec2> Ring)>> bridges)
    {
        static bool Over(List<(RoadAreaProp Band, List<Vec2> Ring)> x, List<(RoadAreaProp Band, List<Vec2> Ring)> y) =>
            x.Any(a => y.Any(b => b.Ring.Any(p => PriorityPlanner.Inside(a.Ring, p)) || a.Ring.Any(p => PriorityPlanner.Inside(b.Ring, p))));
        var crossing = new HashSet<int>();
        for (int x = 0; x < carriedSides.Count; x++)
            for (int y = x + 1; y < carriedSides.Count; y++)
                if (carriedSides[x].Home == carriedSides[y].Home && Over(carriedSides[x].Bands, carriedSides[y].Bands))
                {
                    crossing.Add(x);
                    crossing.Add(y);
                }
        for (int x = 0; x < carriedSides.Count; x++)
            if (!crossing.Contains(x)) Get(bridges, carriedSides[x].Home).AddRange(carriedSides[x].Bands);
        return crossing.Count;
    }

    /// <summary>
    /// A ring's box (#2077): a point outside it is outside the ring as <see cref="Inside"/> finds it, exactly (no edge straddles its
    /// row above or below the box; left of it the row crosses the ring an even number of times, right of it none counts).
    /// </summary>
    private readonly record struct RingBox(double X0, double Y0, double X1, double Y1)
    {
        public static RingBox Of(List<Vec2> ring)
        {
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            foreach (var q in ring) (x0, y0, x1, y1) = (Math.Min(x0, q.X), Math.Min(y0, q.Y), Math.Max(x1, q.X), Math.Max(y1, q.Y));
            return new RingBox(x0, y0, x1, y1);
        }

        /// <summary>False only where <see cref="Inside"/> is false (a margin round the box in x for the crossings' rounding).</summary>
        public bool MayHold(Vec2 p)
        {
            double m = 1e-6 * (1 + Math.Abs(X0) + Math.Abs(X1));
            return p.Y >= Y0 && p.Y < Y1 && p.X >= X0 - m && p.X <= X1 + m;
        }
    }

    private static bool Inside(List<Vec2> ring, Vec2 p)
    {
        bool inside = false;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            if ((ring[i].Y > p.Y) != (ring[j].Y > p.Y)
                && p.X < (ring[j].X - ring[i].X) * (p.Y - ring[i].Y) / (ring[j].Y - ring[i].Y) + ring[i].X)
                inside = !inside;
        return inside;
    }

    private static double DistanceToSegment(Vec2 p, Vec2 a, Vec2 b)
    {
        var e = b - a;
        double l2 = e.Dot(e), t = l2 < 1e-12 ? 0 : Math.Clamp((p - a).Dot(e) / l2, 0, 1);
        return p.DistanceTo(a + e * t);
    }

    /// <summary>The red stretches of a crossing from its conflicts: the half or halves of it where cars cross (#682).</summary>
    private static List<(double From, double To)> RedRuns(List<double> conflicts)
    {
        bool first = conflicts.Any(t => t < 0.5), second = conflicts.Any(t => t >= 0.5);
        if (first && second) return [(0, 1)];
        if (first) return [(0, 0.5)];
        return second ? [(0.5, 1)] : [];
    }
    /// <summary>Whether two groups of a plan are ever green at the same time.</summary>
    private static bool GreenTogether(SignalPlan plan, int a, int b)
    {
        foreach (var x in plan.Groups[a].Intervals)
        {
            if (x.Aspect != SignalAspect.Green) continue;
            foreach (var y in plan.Groups[b].Intervals)
                if (y.Aspect == SignalAspect.Green && Math.Min(x.To, y.To) - Math.Max(x.From, y.From) > 0.05) return true;
        }
        return false;
    }

    /// <summary>Douglas-Peucker on a polyline, returning the indices kept (both ends always).</summary>
    private static List<int> KeepIndices(List<Vec2> line, double tolerance)
    {
        var keep = new bool[line.Count];
        keep[0] = keep[^1] = true;
        var stack = new Stack<(int, int)>();
        stack.Push((0, line.Count - 1));
        while (stack.Count > 0)
        {
            var (a, b) = stack.Pop();
            int worst = -1;
            double far = tolerance;
            for (int i = a + 1; i < b; i++)
            {
                double d = PriorityPlanner.DistanceToSegment(line[i], line[a], line[b]);
                if (d > far) { far = d; worst = i; }
            }
            if (worst < 0) continue;
            keep[worst] = true;
            stack.Push((a, worst));
            stack.Push((worst, b));
        }
        return Enumerable.Range(0, line.Count).Where(i => keep[i]).ToList();
    }

    /// <summary>The sidewalk corners of a tile, less those a path carried through the junction (#120) now covers.</summary>
    private static IEnumerable<RoadAreaProp> Unbridged(TileId id, List<RoadAreaProp> corners,
        List<(RoadAreaProp Band, List<Vec2> Ring)> bridges, BikePlanner.Stats stats)
    {
        foreach (var corner in corners)
        {
            var v = corner.Vertices;
            int n = v.Length / 3;
            double x = 0, z = 0;
            for (int i = 0; i < n; i++) { x += v[i * 3]; z += v[i * 3 + 2]; }
            var centre = new Vec2(Plane.West(id) + x / Math.Max(n, 1), Plane.North(id) - z / Math.Max(n, 1));
            if (n > 0 && !CornerPlanner.IsClearOfBands(corner) && bridges.Any(b => PriorityPlanner.Inside(b.Ring, centre))) { stats.CornersReplaced++; continue; }
            yield return corner;
        }
    }

    /// <summary>Each end of a path carried through a junction reaches this far back over its piece: the piece's open end is chamfered down.</summary>
    private const double BridgeOverlap = 0.15;

    /// <summary>
    /// A separated path carried on through a junction where no road joins on its side (#120): each
    /// band of its profile (grass, path, sidewalk) as a solid area prop at its level, each sloped
    /// kerb as a strip whose vertices carry its slope, between the two arms' ends along the junction's edge curve.
    /// Null when the two arms' profiles differ (their bands would not meet): the sidewalk corner
    /// stays. <paramref name="curve"/> gives the curve at an offset outward from each arm's edge.
    /// </summary>
    private static List<(RoadAreaProp Band, List<Vec2> Ring)>? BridgePath(TileId home, RoadSide sa, RoadSide sb, Vec2 ua, Vec2 ub,
        Func<double, double, List<Vec2>> curve, Func<Vec2, float> height, double across = 0)
    {
        if (RoadStreetSection.For(sa) is not { } pa || RoadStreetSection.For(sb) is not { } pb) return null;
        if (!pa.Surface.SequenceEqual(pb.Surface) || !pa.H.SequenceEqual(pb.H)) return null;
        // the samples the outer edge needs to stay within 2 cm, shared by every band (a straight mouth keeps its ends)
        var keep = KeepIndices(curve(pa.Width, pb.Width), 0.02);
        List<Vec2> At(double oa, double ob)
        {
            var c = curve(oa, ob);
            var line = new List<Vec2>(keep.Count + 2) { c[keep[0]] + ua * BridgeOverlap };
            foreach (int i in keep) line.Add(c[i]);
            line.Add(line[^1] + ub * BridgeOverlap);
            return line;
        }
        var result = new List<(RoadAreaProp, List<Vec2>)>();
        for (int k = 0; k + 1 < pa.Count; k++)
        {
            var surface = pa.Surface[k];
            bool kerb = surface == StreetSurface.Kerb;
            // a vertical kerb has no width: the faces down the bands' open edges are its face
            if (kerb && pa.D[k + 1] - pa.D[k] < 1e-4f) continue;
            // the band's lines from its inner edge to its outer: more than two where it is cut into strips no wider than
            // `across` (#711: the band's end then follows a curved kerb strip by strip)
            int strips = across > 0 ? Math.Max(1, (int)Math.Ceiling(Math.Max(pa.D[k + 1] - pa.D[k], pb.D[k + 1] - pb.D[k]) / across)) : 1;
            var lines = Enumerable.Range(0, strips + 1).Select(s => At(pa.D[k] + (pa.D[k + 1] - pa.D[k]) * s / (double)strips,
                pb.D[k] + (pb.D[k + 1] - pb.D[k]) * s / (double)strips)).ToList();
            var inner = lines[0];
            var outer = lines[^1];
            int n = inner.Count;
            var plan = lines.SelectMany(l => l).ToList();
            var vertices = Local(home, plan, height, 0f);
            if (kerb)   // a sloped kerb strip carries its slope in its vertices: inner edge at its foot, outer at its top
                for (int i = 0; i < plan.Count; i++) vertices[i * 3 + 1] += pa.H[k] + (pa.H[k + 1] - pa.H[k]) * (i / n) / strips;
            var indices = new List<ushort>();
            for (int s = 0; s < strips; s++)
                for (int i = 0; i + 1 < n; i++)
                {
                    ushort a = (ushort)(s * n + i), b = (ushort)(s * n + i + 1), c = (ushort)((s + 1) * n + i + 1), d = (ushort)((s + 1) * n + i);
                    indices.AddRange([a, b, c, a, c, d]);
                }
            var type = surface switch
            {
                StreetSurface.Track => AreaPropType.BikePath,
                StreetSurface.Kerb => AreaPropType.Kerb,
                StreetSurface.Verge or StreetSurface.Buffer => AreaPropType.Grass,
                _ => AreaPropType.Sidewalk,
            };
            var ring = new List<Vec2>(inner);
            ring.AddRange(Enumerable.Reverse(outer));
            result.Add((new RoadAreaProp
            {
                Type = type, Flags = pa.H[k + 1] > 0 ? PropFlags.Solid : PropFlags.None, Height = kerb ? 0f : pa.H[k + 1],
                Vertices = vertices, Indices = indices.ToArray(),
            }, ring));
        }
        return result;
    }

    /// <summary>
    /// A path crossing a joining road at a junction without lights (#711, the user's rule: the path goes up to the kerb, where
    /// it turns into the red crossing). Each arm's side (grass, path, sidewalk: <see cref="BridgePath"/>'s bands) runs on
    /// straight from its mouth until each band's line meets the carriageway (<see cref="Carriageway"/>), so the band ends
    /// follow the kerb round the corner. <c>KerbA(o)</c> / <c>KerbB(o)</c>: where the line at offset <c>o</c> from an arm's edge
    /// (shift included) meets the kerb, the crossing's ends; <c>Ends</c>: where each side's outer edge meets it, tile-local,
    /// for the sidewalk corner beside (<see cref="CornerPlanner.PathEnd"/>). Null where a side's outer edge never meets it.
    /// </summary>
    private static (List<(RoadAreaProp Band, List<Vec2> Ring)> Bands, int SplitAt, Func<double, Vec2> KerbA, Func<double, Vec2> KerbB, List<CornerPlanner.PathEnd> Ends)?
        PathsToKerb(TileId home, Func<Vec2, bool> road, RoadSide sa, RoadSide sb,
            Vec2 ca, Vec2 da, Vec2 ua, double xa, Vec2 cb, Vec2 db, Vec2 ub, double xb, double reach, Func<Vec2, float> junctionHeight,
            Func<Vec2, float>? streetA = null, Func<Vec2, float>? streetB = null, Func<Vec2, float>? roadHeight = null)
    {

        // from the edge's point at offset o, inward along the arm, the first step on the carriageway (the line along the edge
        // itself is the outline's: 5 cm out); each asked for again and again by the bands' lines (#2077: kept, the same answer)
        var runs = new Dictionary<(Vec2, Vec2, Vec2, double), double?>();
        double? Run(Vec2 c, Vec2 d, Vec2 u, double o)
        {
            if (runs.TryGetValue((c, d, u, o), out var known)) return known;
            var p0 = c + d * Math.Max(o, 0.05);
            for (double t = 0; t <= reach; t += 0.05)
                if (road(p0 - u * t)) return runs[(c, d, u, o)] = t;
            return runs[(c, d, u, o)] = null;
        }
        double wa = sa.OuterDm / 10.0 + xa, wb = sb.OuterDm / 10.0 + xb;
        if (Run(ca, da, ua, wa) is not { } outA || Run(cb, db, ub, wb) is not { } outB) return null;
        Func<double, Vec2> Kerb(Vec2 c, Vec2 d, Vec2 u) => o => c + d * o - u * (Run(c, d, u, o) ?? 0);
        var bands = new List<(RoadAreaProp Band, List<Vec2> Ring)>();
        int splitAt = 0;
        foreach (var (side, c, d, u, x, first) in new[] { (sa, ca, da, ua, xa, true), (sb, cb, db, ub, xb, false) })
        {
            if (!first) splitAt = bands.Count;   // side B's bands from here
            // (#711) the bands start at their street's own height (its pieces are draped on their own) and ease to the junction's
            // toward the carriageway: no step where the street's path runs on into the carried one
            var street = first ? streetA : streetB;
            double ease = Math.Max(1.0, (Run(c, d, u, side.OuterDm / 10.0 + x) ?? 0));
            float startOff = street is null ? 0f : street(c) - junctionHeight(c);
            Func<Vec2, float> height = street is null ? junctionHeight
                : p => junctionHeight(p) + startOff * (float)Math.Clamp(1 - (c - p).Dot(u) / ease, 0, 1);
            // the bands stop a sloped kerb short of the carriageway, and that kerb slopes down to it (#711, the user's rule: a
            // rider or walker never meets a vertical kerb where they cross)
            double run = RoadStreetSection.SlopedKerbRun;
            // a fixed count of points per line, so every band's lines pair up (BridgePath keeps the outer edge's samples)
            List<Vec2> Line(double o, double _)
            {
                double length = Math.Max(0, (Run(c, d, u, o + x) ?? 0) - run);
                var p0 = c + d * (o + x);
                return [.. Enumerable.Range(0, 6).Select(i => p0 - u * (length * i / 5))];
            }
            if (BridgePath(home, side, side, u, Vec2.Zero, Line, height, across: 0.2) is not { } part) return null;
            bands.AddRange(part);
            float width = side.OuterDm / 10f;
            int strips = Math.Max(1, (int)Math.Ceiling(width / 0.2));
            var top = new List<Vec2>();
            var foot = new List<Vec2>();
            var lift = new List<float>();
            for (int k = 0; k <= strips; k++)
            {
                double o = width * k / strips;
                double length = Run(c, d, u, o + x) ?? 0;
                var p0 = c + d * (o + x);
                top.Add(p0 - u * Math.Max(0, length - run));
                foot.Add(p0 - u * length);
                lift.Add(RoadStreetSection.HeightAt(side, (float)Math.Max(o, 0.01)));
            }
            var verts = new List<float>();
            for (int k = 0; k <= strips; k++)
            {
                var t = TileRewriter.Local(home, [top[k]], height, 0f);
                verts.AddRange([t[0], t[1] + lift[k], t[2]]);
            }
            verts.AddRange(TileRewriter.Local(home, foot, roadHeight ?? junctionHeight, 0f));   // on the road it meets
            var idx = new List<ushort>();
            for (int k = 0; k < strips; k++)
            {
                ushort a = (ushort)k, b = (ushort)(k + 1), cc = (ushort)(strips + 2 + k), dd = (ushort)(strips + 1 + k);
                idx.AddRange([a, b, cc, a, cc, dd]);
            }
            var ring = new List<Vec2>(top);
            ring.AddRange(Enumerable.Reverse(foot));
            bands.Add((new RoadAreaProp { Type = AreaPropType.Kerb, Flags = PropFlags.Solid, Height = 0f, Vertices = [.. verts], Indices = [.. idx] }, ring));
        }
        Vec2 Local(Vec2 p) => new(p.X - Plane.West(home), p.Y - Plane.North(home));
        var ends = new List<CornerPlanner.PathEnd>
        {
            new(Local(ca + da * wa - ua * outA), ua, Local(ca + da * wa)),
            new(Local(cb + db * wb - ub * outB), ub, Local(cb + db * wb)),
        };
        return (bands, splitAt, Kerb(ca, da, ua), Kerb(cb, db, ub), ends);
    }

    /// <summary>
    /// A sign that would stand on a separated path (a 3.03 placed beside the kerb before the street
    /// got its path) moves out across it, onto the buffer or the sidewalk behind, at that height.
    /// </summary>
    private static void MoveSignsOffPaths(List<RoadSegment> segments, List<RoadPointProp> props, BikePlanner.Stats stats)
    {
        for (int k = 0; k < props.Count; k++)
        {
            var prop = props[k];
            if (OnSignalPole(prop)) continue;   // its pole stands clear of the path (#711)
            // a stop's totem and furniture are placed past the path already (#2071: TileRewriter.Stops reads the side's bands)
            if (prop.Type is PointPropType.BusStop or PointPropType.StopFurniture or PointPropType.Pxo) continue;   // (#2231: on the road by design)
            foreach (var seg in segments)
            {
                if (!seg.Attributes.Left.HasTrack && !seg.Attributes.Right.HasTrack) continue;
                if (Nearest(seg, prop.X, prop.Z) is not { } near) continue;
                var (fx, fz, cx, cy, cz) = near;
                // right of travel (x east, z south): (-fz, fx)
                double lateral = (prop.X - cx) * -fz + (prop.Z - cz) * fx;
                bool right = lateral > 0;
                var side = right ? seg.Attributes.Right : seg.Attributes.Left;
                if (!side.HasTrack) continue;
                double edge = seg.Width * 0.5 + (side.ShiftStartCm + side.ShiftEndCm) / 200.0, from = edge + side.VergeDm / 10.0 - 0.3, to = edge + (side.VergeDm + side.BikeDm) / 10.0 + 0.3;
                if (Math.Abs(lateral) < from || Math.Abs(lateral) > to) continue;
                double outward = (side.VergeDm + side.BikeDm) / 10.0 + (side.BufferDm > 0 ? side.BufferDm / 20.0 : 0.4);
                double sign = right ? 1 : -1;
                float x = (float)(cx + -fz * sign * (edge + outward)), z = (float)(cz + fx * sign * (edge + outward));
                float y = (float)(cy + RoadStreetSection.HeightAt(side, (float)outward));
                props[k] = prop with { X = x, Y = y, Z = z };
                stats.SignsMoved++;
                break;
            }
        }
    }

    /// <summary>The point of a segment's centreline nearest (x, z) in plan, inside its span: direction and position.</summary>
    private static (double Fx, double Fz, double X, double Y, double Z)? Nearest(RoadSegment seg, double x, double z)
    {
        var p = seg.Points;
        double best = 25 * 25;
        (double, double, double, double, double)? result = null;
        for (int i = 0; i + 1 < seg.PointCount; i++)
        {
            double ax = p[i * 3], az = p[i * 3 + 2], bx = p[i * 3 + 3], bz = p[i * 3 + 5];
            double dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
            if (l2 < 1e-8) continue;
            double t = ((x - ax) * dx + (z - az) * dz) / l2;
            if ((i == 0 && t < -0.01) || (i + 2 == seg.PointCount && t > 1.01)) continue;   // past the segment's ends
            t = Math.Clamp(t, 0, 1);
            double px = ax + dx * t, pz = az + dz * t, d2 = (px - x) * (px - x) + (pz - z) * (pz - z);
            if (d2 >= best) continue;
            best = d2;
            double l = Math.Sqrt(l2);
            result = (dx / l, dz / l, px, p[i * 3 + 1] + (p[i * 3 + 4] - p[i * 3 + 1]) * t, pz);
        }
        return result;
    }

    /// <summary>Path layout (1..5) a side's record describes, 0 without a path.</summary>
    public static int LayoutOf(RoadSide s) =>
        !s.HasTrack ? 0
        : s.Bike == BikeKind.Track ? (s.VergeDm > 0 ? 2 : 1)
        : s.VergeDm == 0 ? 3 : s.BufferDm == 0 ? 4 : 5;
}
