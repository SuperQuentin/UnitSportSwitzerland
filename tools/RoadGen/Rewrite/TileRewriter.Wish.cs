namespace UnitSport.Tools.RoadGen.Rewrite;

using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Import;
using UnitSport.Tools.RoadGen.Junctions;
using UnitSport.Tools.RoadGen.Layout;
using UnitSport.Tools.RoadGen.Meshing;
using UnitSport.Tools.RoadGen.Network;

/// <summary>
/// The lanes OSM gives an approach (#700): <c>turn:lanes</c> at the junction end of the arm's TLM
/// line, assigned to the lanes the carriageway holds and, where it holds fewer than the data
/// shows, planned as left pockets. Plan: docs/plans/intersection-lanes.md.
/// </summary>
public static partial class TileRewriter
{
    /// <summary>Most lanes a left pocket is built with from data (a triple left is as many as OSM maps).</summary>
    private const int MaxPocketLanes = 3;

    /// <summary>
    /// What an approach gets from its lane data: the moves of the left pocket's lanes to build and of the
    /// carriageway's own lanes (left to right), whether the right-most wished lane is a right pocket, and
    /// how many wished lanes did not fit (their moves are folded into the lane beside them).
    /// </summary>
    public sealed record LaneWish(SignalMoves[] Pocket, SignalMoves[] Own, bool RightPocket, int Folded);

    /// <summary>
    /// The lanes the OSM row at the junction end of <paramref name="link"/> shows, left to right, as the moves they
    /// allow among <paramref name="allowed"/> (a lane with no marked move, or none that the approach has, shows every
    /// one of them); null where the row has no <c>turn:lanes</c> for the traffic arriving at that end.
    /// </summary>
    /// <summary>The speed limit OSM maps for traffic arriving at the junction at the link's end (km/h, #711), 0 where none.</summary>
    private static int ApproachSpeed(OsmOverlayReader? overlay, RoadLink link, LinkEnd end)
    {
        if (overlay is null || link.Tag is not Source { Key: { } key } source || source.Plan.Length < 2) return 0;
        bool atEnd = end == LinkEnd.End;
        double m = key.FromM + source.AlongOf(atEnd ? source.Plan[^1] : source.Plan[0]);
        return overlay.AtEnd(key.Uuid, key.Part, m, atEnd)?.MaxSpeed(atEnd) ?? 0;
    }

    /// <summary>
    /// Whether OSM's row at the junction end of a link gives a lane count toward the junction (#2772): <c>lanes:forward</c> or
    /// <c>lanes:backward</c>, or <c>lanes</c> on a one-way or an even two-way count; false for none or an odd two-way count with no split.
    /// </summary>
    private static bool ApproachLanesTagged(OsmOverlayReader? overlay, RoadLink link, LinkEnd end)
    {
        if (overlay is null || link.Tag is not Source { Key: { } key } source || source.Plan.Length < 2) return false;
        bool atEnd = end == LinkEnd.End;
        double m = key.FromM + source.AlongOf(atEnd ? source.Plan[^1] : source.Plan[0]);
        if (overlay.AtEnd(key.Uuid, key.Part, m, atEnd) is not { } row) return false;
        static int Count(string s) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 0;
        if (Count(row.LanesFwd) > 0 || Count(row.LanesBwd) > 0) return true;
        int lanes = Count(row.Lanes);
        return lanes > 0 && (row.OneWay is "1" or "-1" || lanes % 2 == 0);
    }

    /// <summary>The highway type OSM maps at the junction end of a link (<c>service</c>, <c>residential</c>, ...), null where none.</summary>
    private static string? ApproachHighway(OsmOverlayReader? overlay, RoadLink link, LinkEnd end)
    {
        if (overlay is null || link.Tag is not Source { Key: { } key } source || source.Plan.Length < 2) return null;
        bool atEnd = end == LinkEnd.End;
        double m = key.FromM + source.AlongOf(atEnd ? source.Plan[^1] : source.Plan[0]);
        return overlay.AtEnd(key.Uuid, key.Part, m, atEnd)?.Highway;
    }

    /// <summary>
    /// Where OSM's <c>bicycle:lanes</c> puts the bike lane of the traffic arriving at the link's end (#854): true where a
    /// <c>designated</c> lane has a car lane to its right (between the through lane and a right pocket, layout b), false
    /// where it is the last (at the kerb, layout a), null where the row says nothing.
    /// </summary>
    private static bool? BikeLaneBetween(OsmOverlayReader? overlay, RoadLink link, LinkEnd end)
    {
        if (overlay is null || link.Tag is not Source { Key: { } key } source || source.Plan.Length < 2) return null;
        bool atEnd = end == LinkEnd.End;
        double m = key.FromM + source.AlongOf(atEnd ? source.Plan[^1] : source.Plan[0]);
        if (overlay.AtEnd(key.Uuid, key.Part, m, atEnd) is not { } row) return null;
        var lanes = (atEnd ? row.BikeLanesFwd : row.BikeLanesBwd).Split('|');
        int bike = Array.LastIndexOf(lanes, "designated");
        if (bike < 0) return null;
        return lanes.Skip(bike + 1).Any(l => l != "designated");
    }

    /// <summary>
    /// The OSM pieces' ends where an unmarked lane was given only the turns no marked lane makes (#2183), once each over a run
    /// (frames overlap and an approach is asked for its lanes more than once): the network log counts them.
    /// </summary>
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> UnmarkedLeftTurns = new();

    /// <summary>
    /// The OSM pieces' ends where a turn no marked lane makes found its outer lane marked for something else (#2821), so no
    /// lane makes it; keyed with OSM's turn:lanes, for the network log.
    /// </summary>
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> UnmarkedLostTurns = new();

    private static SignalMoves[]? WishedLanes(OsmOverlayReader? overlay, RoadLink link, LinkEnd end, SignalMoves allowed)
    {
        if (overlay is null || link.Tag is not Source { Key: { } key } source || source.Plan.Length < 2) return null;
        bool atEnd = end == LinkEnd.End;
        double m = key.FromM + source.AlongOf(atEnd ? source.Plan[^1] : source.Plan[0]);
        if (overlay.AtEnd(key.Uuid, key.Part, m, atEnd) is not { } row) return null;
        var lanes = atEnd ? row.TurnLanesFwd : row.TurnLanesBwd;
        if (lanes.Length == 0 || allowed == SignalMoves.None) return null;
        // (#1107) the bus lane's entry is no car lane: without it no move is folded and no phantom pocket built
        // (the row's attributes as the piece is written: the line's alone carry no bus lane, a lane Fit dropped keeps its entry; J23)
        if (row.HasBusLane && InfoOf(link) is not null)
            lanes = TurnLanes.WithoutBusLanes(lanes, CrossSectionPlanner.Finish(OsmOverlayReader.Apply(CrossSectionPlanner.Attributes(source.Line), row), source.Line),
                withDrawing: atEnd);
        var marked = new SignalMoves[lanes.Length];
        for (int i = 0; i < lanes.Length; i++)
        {
            var moves = SignalMoves.None;
            if ((lanes[i] & TurnLanes.AnyLeft) != 0) moves |= SignalMoves.Left;
            if ((lanes[i] & TurnMove.Through) != 0) moves |= SignalMoves.Through;
            if ((lanes[i] & TurnLanes.AnyRight) != 0) moves |= SignalMoves.Right;
            marked[i] = moves & allowed;
        }
        // the unmarked lanes: every allowed move, or on Ontario's tiles the turns no marked lane makes (#2183)
        var at = atEnd ? link.Centreline[^1] : link.Centreline[0];
        var result = DataLanes.Unmarked(marked, allowed, Plane.Rules(Plane.TileAt(at.X, at.Y)).UnmarkedLanesLeaveTurns, out var lost);
        if (!result.AsSpan().SequenceEqual(DataLanes.Unmarked(marked, allowed, leaveTurns: false)))
            UnmarkedLeftTurns.TryAdd(string.Create(CultureInfo.InvariantCulture, $"{key.Uuid}:{key.Part}:{(atEnd ? 'e' : 's')}"), 0);
        if (lost != SignalMoves.None)
            UnmarkedLostTurns.TryAdd(string.Create(CultureInfo.InvariantCulture, $"{key.Uuid}:{key.Part}:{(atEnd ? 'e' : 's')} {string.Join(';', lanes)} lost {lost}"), 0);
        return result;
    }

    /// <summary>
    /// The lanes of a multi-lane approach without OSM lane data (#700, #711: the user's rule, OSM's lane count is the truth):
    /// as many lanes go straight on as the straight exit takes (<paramref name="outThrough"/>, its departing lanes); the
    /// lanes left over become left-only lanes on the left (as many as the left exit takes) and then right-only lanes on
    /// the right; any still left over go straight on too. A turn with no lane of its own shares the outermost through
    /// lane (the leftmost also turns left, the rightmost also right). Without a straight on (the stem of a T) the lanes
    /// go left and right by the exits' lanes (half each where unknown). Exits unknown: <see cref="int.MaxValue"/>.
    /// </summary>
    public static SignalMoves[] InferredLanes(SignalMoves allowed, int lanes, int outLeft = int.MaxValue, int outThrough = int.MaxValue,
        int outRight = int.MaxValue)
    {
        bool l = (allowed & SignalMoves.Left) != 0, t = (allowed & SignalMoves.Through) != 0, r = (allowed & SignalMoves.Right) != 0;
        var result = new SignalMoves[lanes];
        if (!t)
        {
            // the stem of a T: the left lanes turn left, the right ones right
            int lefts = !l ? 0 : !r ? lanes
                : outLeft == int.MaxValue && outRight == int.MaxValue ? (int)Math.Ceiling(lanes / 2.0)
                : Math.Clamp(Math.Min(outLeft, lanes - Math.Min(outRight, lanes - 1)), 1, lanes - 1);
            for (int k = 0; k < lanes; k++) result[k] = k < lefts ? SignalMoves.Left : r ? SignalMoves.Right : allowed;
            if (lanes > 0 && result.All(m => m == SignalMoves.None)) Array.Fill(result, allowed);
            return result;
        }
        int through = Math.Clamp(outThrough, 1, lanes), spare = lanes - through;
        int left = l ? Math.Min(spare, Math.Max(1, outLeft)) : 0;
        int right = r ? Math.Min(spare - left, Math.Max(1, outRight)) : 0;
        through += spare - left - right;
        for (int k = 0; k < lanes; k++)
            result[k] = k < left ? SignalMoves.Left : k < left + through ? SignalMoves.Through : SignalMoves.Right;
        if (l && left == 0) result[0] |= SignalMoves.Left;
        if (r && right == 0) result[^1] |= SignalMoves.Right;
        return result;
    }

    /// <summary>
    /// The lanes traffic leaving by arm <paramref name="arm"/> may take (#711): an undivided road's lanes away from the
    /// junction, a one-way road's lanes where cars may leave along it; 0 where none may.
    /// </summary>
    private static int OutLanes(Junction j, int arm, RoadNetwork net)
    {
        var a = j.Arms[arm];
        if (InfoOf(net.Links[a.LinkId]) is not { } info || !PriorityPlanner.IsCarRoad(info.Class)) return 0;
        var end = PriorityPlanner.EndAt(net, j, a);
        if (!PriorityPlanner.Leaves(info, end)) return 0;
        var at = info.Attributes;
        if (at.OneWay != 0) return Math.Max(1, Math.Max((int)at.LanesForward, at.LanesBackward));
        return Math.Max(1, (int)(end == LinkEnd.End ? at.LanesBackward : at.LanesForward));
    }

    /// <summary>
    /// Fits wished lanes onto an approach whose carriageway holds <paramref name="own"/> lanes toward the
    /// junction: the rightmost wished lanes are the carriageway's own, left of them the lanes that turn left are
    /// built as pockets (on a one-lane approach only), a right-only lane at the far right is a right pocket
    /// where one can be built; a wished lane that fits nowhere is folded into its neighbour. Null without data.
    /// </summary>
    public static LaneWish? Assign(SignalMoves[]? wish, int own, bool rightPocketPossible, bool leftPockets = true)
    {
        if (wish is null) return null;
        int m = wish.Length, left = 0;
        if (own == 1 && leftPockets)
            while (left < m - 1 && left < MaxPocketLanes && (wish[left] & SignalMoves.Left) != 0) left++;
        bool right = rightPocketPossible && m - left >= 2 && wish[m - 1] == SignalMoves.Right;
        var middle = wish[left..(m - (right ? 1 : 0))];
        var lanes = new SignalMoves[own];
        int folded = Math.Max(0, middle.Length - own);
        if (middle.Length >= own)
        {
            for (int k = 0; k <= folded; k++) lanes[0] |= middle[k];
            for (int k = 1; k < own; k++) lanes[k] = middle[folded + k];
        }
        else
        {
            int pad = own - middle.Length;
            for (int k = 0; k < own; k++) lanes[k] = middle[Math.Max(0, k - pad)];
        }
        return new LaneWish(wish[..left], lanes, right, folded);
    }


    /// <summary>
    /// The lanes of the nodes no plan writes (#2934): a bend or joint of a main road with two car arms, where OSM's lane data (or the
    /// lanes each way on, #711) give an approach's own lanes different moves (#700). They get their arrows in place and solid lines
    /// between them before the node, and two lanes going the same way a guide between them through it. No pocket: no road joins.
    /// </summary>
    private static void EmitUnplannedLanes(PriorityResult unplanned, RoadGenResult result,
        Dictionary<int, (RoadSegment Segment, TileId Tile, RoadSegment Painted)> segmentOf, HashSet<TileId> block, HashSet<TileId> wanted,
        Dictionary<TileId, List<RoadPaint>> paint, TurnLaneStats stats, Func<int, LinkEnd, bool, RoadSide> streetSide, OsmOverlayReader? overlay,
        Restrictions? restrictions)
    {
        var net = result.Network;
        var rules = JunctionRules.NoLights;
        var scratchLanes = new LaneStats();
        foreach (var (junction, plan) in unplanned.Plans)
        {
            if (plan.Kind != PriorityPlanner.Kind.Main) continue;
            var home = Home(junction);
            if (!block.Contains(home) || !wanted.Contains(home)) continue;
            for (int i = 0; i < junction.Arms.Count && i < plan.Arms.Count; i++)
            {
                if (NeedsOf(junction, plan, i, rules, net, [], segmentOf, streetSide, overlay, restrictions, scratchLanes) is not { } need
                    || (need.Wished ?? need.Inferred) is not { } lanes || !segmentOf.TryGetValue(plan.Arms[i].LinkId, out var so)) continue;
                var own = Assign(lanes, need.OwnLanes, rightPocketPossible: false, leftPockets: false)!.Own;
                stats.InPlace++;
                var (centre, laneWidth, count) = OwnLanes(junction, i, net);
                if (count != own.Length) continue;
                if (count >= 2 && Anchors(junction, net) is { Count: > 0 } anchors)
                    stats.PairGuides += EmitPairGuides(Get(paint, home), home, junction, net, i, own, centre, laneWidth, anchors);
                // arrows only where the data restricts a lane: a lane of every turn the approach has shows none
                if (own.All(m => m == need.Can)) continue;
                stats.Arrows += new OwnLanePaint(so.Segment, so.Painted, so.Tile, plan.Arms[i].End == LinkEnd.End)
                    .Lay(Get(paint, so.Tile), centre, laneWidth, own, rules.StopAt(MouthSkew(junction, junction.Arms[i])));
            }
        }
    }

    /// <summary>The paint over a carriageway's own lanes along the junction end of a segment; distances run from the mouth out.</summary>
    private sealed class OwnLanePaint
    {
        private readonly RoadSegment _seg, _painted;
        private readonly TileId _tile;
        private readonly bool _atEnd;
        private readonly int _side;
        private readonly double[] _along;
        private readonly double _total;

        /// <param name="painted">The segment the road's lines were laid on (the one they name), <paramref name="seg"/> or an Urban-flagged copy of it.</param>
        public OwnLanePaint(RoadSegment seg, RoadSegment painted, TileId tile, bool atEnd)
        {
            (_seg, _painted, _tile, _atEnd, _side) = (seg, painted, tile, atEnd, atEnd ? 1 : -1);
            var p = seg.Points;
            _along = new double[seg.PointCount];
            for (int k = 1; k < _along.Length; k++)
                _along[k] = _along[k - 1] + Math.Sqrt(Sq(p[k * 3] - p[k * 3 - 3]) + Sq(p[k * 3 + 2] - p[k * 3 - 1]));
            _total = _along[^1];
        }

        /// <summary>
        /// Arrows, two per lane at the same distances as a pocket's, and the lines between the lanes solid up to <paramref name="stop"/> m
        /// from the mouth (#711). <paramref name="centre"/> is the leftmost lane's centre from the centre line toward the approaching
        /// driver's right, <paramref name="laneWidth"/> one lane's width. Returns how many arrows.
        /// </summary>
        public int Lay(List<RoadPaint> paint, double centre, double laneWidth, SignalMoves[] own, double stop)
        {
            if (own.Length > 1) SolidToStop(paint, stop, centre - laneWidth * 0.5);
            int made = 0;
            var marks = MarkingRules.For(_tile);   // (#2488: Ontario's arrows only where a lane is unexpected, as TransitionPaint's; the Swiss all)
            foreach (double tip in (ReadOnlySpan<double>)[5 + PaintEmitter.ArrowLength, 20 + PaintEmitter.ArrowLength])
            {
                double back = tip + stop - 0.1;
                if (back > _total - 2) continue;
                for (int k = 0; k < own.Length; k++)
                {
                    if (ArrowOf(own[k]) is not { } kind || !marks.PaintsArrow(kind, k == 0, k == own.Length - 1)) continue;
                    double offset = centre + k * laneWidth;
                    var tail = At(back, offset);
                    var head = At(back - PaintEmitter.ArrowLength, offset);
                    paint.Add(PaintEmitter.Arrow(tail[0], tail[1], tail[2], head[0] - tail[0], head[2] - tail[2], kind, head[1]));
                    made++;
                }
            }
            return made;
        }

        /// <summary>
        /// The dashed lines from the approach's left edge <paramref name="leftEdge"/> (its centre line: with more lanes toward the junction
        /// than away it lies past the axis, #711) to the kerb: solid over the <see cref="TurnSolid"/> metres before
        /// <paramref name="stop"/>, and none past it.
        /// </summary>
        private void SolidToStop(List<RoadPaint> paint, double stop, double leftEdge)
        {
            double nearest = Math.Min(-0.05, leftEdge - 0.3);
            var lines = paint.Where(q => (q.Segment == _painted || q.Segment == _seg) && q.Type == PaintType.WhiteDashed && q.Dash > 0
                && q.Offset * _side > nearest && q.Offset * _side < _seg.Width * 0.5 - 0.5).ToList();
            double near = AlongOf(stop), far = AlongOf(stop + TurnSolid);
            foreach (var line in lines)
            {
                paint.Remove(line);
                // the dashes as they were, away from the junction (never more than was left of a line cut before, #700)
                double from = _atEnd ? line.From : Math.Max(far, line.From), to = _atEnd ? Math.Min(far, line.To) : line.To;
                if (Math.Min(to, _total) - from > 1)
                    paint.Add(RoadPaint.AlongSegment(line.Segment ?? _seg, line.Type, line.Rgba, line.Width, line.Dash, line.Gap, line.Offset, from, to, line.Variant));
                // (#711: no further than the segment, a short one ends before the solid stretch would)
                double a = Math.Clamp(Math.Min(near, far), 0, _total), b = Math.Clamp(Math.Max(near, far), 0, _total);
                if (b - a > 1) paint.Add(RoadPaint.AlongSegment(_seg, PaintType.WhiteSolid, line.Rgba, line.Width, 0, 0, line.Offset, a, b));
            }
        }

        /// <summary>Along-segment metres of a distance from the mouth.</summary>
        private double AlongOf(double dist) => _atEnd ? _total - dist : dist;

        /// <summary>A point beside the segment, <paramref name="offset"/> out from its centre line toward the approaching driver's right, in the tile's frame.</summary>
        private float[] At(double dist, double offset)
        {
            double a = AlongOf(dist);
            int n = _seg.PointCount, k = 1;
            var p = _seg.Points;
            while (k < n - 1 && _along[k] < a) k++;
            double span = Math.Max(1e-9, _along[k] - _along[k - 1]), t = Math.Clamp((a - _along[k - 1]) / span, 0, 1);
            double x = p[k * 3 - 3] + (p[k * 3] - p[k * 3 - 3]) * t, z = p[k * 3 - 1] + (p[k * 3 + 2] - p[k * 3 - 1]) * t;
            double y = p[k * 3 - 2] + (p[k * 3 + 1] - p[k * 3 - 2]) * t;
            double fx = (p[k * 3] - p[k * 3 - 3]) / span, fz = (p[k * 3 + 2] - p[k * 3 - 1]) / span;
            double sx = -fz * _side, sz = fx * _side;   // right of the drawing is (-fz, fx), X east and Z south
            return [(float)(x + sx * offset), (float)y, (float)(z + sz * offset)];
        }
    }
}

public static partial class TileRewriter
{
    /// <summary>
    /// Two lanes of arm <paramref name="arm"/> side by side that make the same turn (two through lanes, #700) stay apart through
    /// the node: one dashed guide line (0.15 m, 1 m / 1 m) from its mouth, at the line between them, to the line between the lanes they
    /// enter on the exit arm, its departing lanes taken from the centre line out in the same order. None where the exit has too few
    /// lanes (they merge). Returns how many it drew.
    /// </summary>
    private static int EmitPairGuides(List<RoadPaint> paint, TileId home, Junction junction, RoadNetwork net, int arm, SignalMoves[] own,
        double centre, float laneWidth, List<(Vec2 At, float Height)> anchors)
    {
        var marks = MarkingRules.For(home);   // (#2516: Ontario's only between two lanes of one turn, none between two through lanes)
        int drawn = 0;
        {
            var from = junction.Arms[arm];
            var u = Vec2.FromHeading(from.OutwardHeading);
            foreach (var move in (ReadOnlySpan<SignalMoves>)[SignalMoves.Left, SignalMoves.Through, SignalMoves.Right])
            {
                // the exit: the arm on the driver's left, straight ahead or on their right (they drive along -u, their right is u.Perp)
                var way = move == SignalMoves.Left ? -u.Perp : move == SignalMoves.Right ? u.Perp : -u;
                int to = -1;
                double best = move == SignalMoves.Through ? 0.87 : 0.5;
                for (int k = 0; k < junction.Arms.Count; k++)
                {
                    if (k == arm) continue;
                    double dot = Vec2.FromHeading(junction.Arms[k].OutwardHeading).Dot(way);
                    if (dot > best) { best = dot; to = k; }
                }
                if (!marks.PaintsGuide("pair", move)) continue;
                if (to < 0 || DepartingLanes(junction, to, net) is not { } exit) continue;
                // the lanes showing the turn, left to right; each neighbouring pair gets a line, the r-th pair onto the exit's r-th
                var showing = Enumerable.Range(0, own.Length).Where(k => (own[k] & move) != 0).ToList();
                // a right turn's lanes are counted from the kerb, the others from the centre line
                for (int p = 0; p + 1 < showing.Count; p++)
                {
                    if (showing[p + 1] != showing[p] + 1) continue;
                    int rank = move == SignalMoves.Right ? showing.Count - 2 - p : p;
                    int c = move == SignalMoves.Right ? exit.Lanes - 2 - rank : rank;   // the exit's lanes from its centre line
                    if (c < 0 || c + 1 >= exit.Lanes) continue;
                    double entry = (float)centre + (showing[p] * laneWidth + showing[p + 1] * laneWidth) * 0.5;
                    double outAt = (exit.Centre(c) + exit.Centre(c + 1)) * 0.5;
                    var target = junction.Arms[to];
                    var ut = Vec2.FromHeading(target.OutwardHeading);
                    Vec2 start = (from.Left + from.Right) * 0.5 + u.Perp * entry + u * MouthSkew(junction, from);
                    Vec2 end = (target.Left + target.Right) * 0.5 - ut.Perp * outAt + ut * MouthSkew(junction, target);
                    var line = new List<Vec2>();
                    double den = (-u).Cross(ut);
                    if (Math.Abs(den) < 0.1) line.AddRange([start, end]);   // straight across
                    else
                    {
                        // tangent to the way in and to the way out: the control is where their lines meet
                        Vec2 control = start + (-u) * ((end - start).Cross(ut) / den);
                        for (int k = 0; k <= 16; k++)
                        {
                            double t = k / 16.0, mt = 1 - t;
                            line.Add(start * (mt * mt) + control * (2 * mt * t) + end * (t * t));
                        }
                    }
                    paint.Add(new RoadPaint
                    {
                        Shape = PaintShape.Polyline, Type = PaintType.WhiteDashed, Rgba = PaintEmitter.White, Width = PaintEmitter.LineWidth,
                        Dash = 1f, Gap = 1f, Vertices = Local(home, line, q => HeightAt(anchors, q), 0f),
                    });
                    drawn++;
                }
            }
        }
        return drawn;
    }

    /// <summary>The lanes traffic leaving by arm <paramref name="arm"/> drives on: how many, and each one's centre counted from the centre line out, metres toward the departing side.</summary>
    private sealed record Departing(int Lanes, Func<int, double> Centre);

    private static Departing? DepartingLanes(Junction j, int arm, RoadNetwork net)
    {
        var a = j.Arms[arm];
        if (InfoOf(net.Links[a.LinkId]) is not { } info || info.Attributes.OneWay != 0) return null;
        var at = info.Attributes;
        // leaving: against the drawing where the link ends at this junction
        bool atEnd = PriorityPlanner.EndAt(net, j, a) == LinkEnd.End;
        int lanes = Math.Max(1, (int)(atEnd ? at.LanesBackward : at.LanesForward)), other = Math.Max(1, (int)(atEnd ? at.LanesForward : at.LanesBackward));
        float rightBike = (atEnd ? at.Left : at.Right) is { HasLane: true } r ? r.BikeDm / 10f : 0f;
        float leftBike = (atEnd ? at.Right : at.Left) is { HasLane: true } l ? l.BikeDm / 10f : 0f;
        return new Departing(lanes, c => RoadCrossSection.TwoWayLaneOffset(info.Width, rightBike, leftBike, lanes, other, inner: lanes - 1 - c));
    }
}

public static partial class TileRewriter
{
    /// <summary>
    /// No traffic turns right from arm <paramref name="from"/> into the next arm counter-clockwise, <paramref name="to"/>
    /// (#700, the user's rules), so the corner between them can stay tight: no car drives in along <paramref name="from"/>
    /// (a path, a one-way road out); none may leave along <paramref name="to"/> (a path or track, a one-way road in); OSM
    /// forbids the turn; or OSM's turn:lanes at the junction end of <paramref name="from"/> show no lane turning right.
    /// </summary>
    private static bool NoRightTurn(RoadNetwork net, RoadNode node, Approach from, Approach to, Restrictions? restrictions, OsmOverlayReader? overlay)
    {
        if (InfoOf(net.Links[from.LinkId]) is not { } fi || InfoOf(net.Links[to.LinkId]) is not { } ti) return false;   // railways keep their corners
        bool enters = from.End == LinkEnd.Start ? fi.Attributes.OneWay <= 0 : fi.Attributes.OneWay >= 0;
        if (!PriorityPlanner.IsCarRoad(fi.Class) || !enters) return true;
        if (!PriorityPlanner.IsCarRoad(ti.Class) || !PriorityPlanner.Leaves(ti, to.End)) return true;
        if (restrictions?.Forbids(net, node, from, to) == true) return true;
        var lanes = WishedLanes(overlay, net.Links[from.LinkId], from.End, SignalMoves.Left | SignalMoves.Through | SignalMoves.Right);
        return lanes is not null && lanes.All(m => (m & SignalMoves.Right) == 0);
    }
}
