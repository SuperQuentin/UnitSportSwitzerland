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
/// shows, built as left pockets. Plan: docs/plans/intersection-lanes.md.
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

    /// <summary>The OSM pieces' ends whose approach took the way before's <c>turn:lanes</c> (#2527), once each over a run: the log counts them.</summary>
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> CarriedTurnLanes = new();

    /// <summary>How far back along a chain of ways the <c>turn:lanes</c> are looked for (#2527: Oxford St E's end 55-60 m short), m and ways.</summary>
    public const double CarryTurnLanesMax = 200;
    public const int CarryTurnLanesWays = 4;

    /// <summary>The overlay row at a link's end and its turn lanes toward that end, or null.</summary>
    private static (OsmOverlayReader.Row Row, TurnMove[] Lanes, Source Source)? TurnLanesAt(OsmOverlayReader overlay, RoadLink link, LinkEnd end)
    {
        if (link.Tag is not Source { Key: { } key } source || source.Plan.Length < 2) return null;
        bool atEnd = end == LinkEnd.End;
        double m = key.FromM + source.AlongOf(atEnd ? source.Plan[^1] : source.Plan[0]);
        if (overlay.AtEnd(key.Uuid, key.Part, m, atEnd) is not { } row) return null;
        return (row, atEnd ? row.TurnLanesFwd : row.TurnLanesBwd, source);
    }

    /// <summary>
    /// The way before <paramref name="link"/> along the traffic arriving at its <paramref name="end"/> (#2527): across the node at its other
    /// end, when exactly one other car road meets it there (so no car could turn off), of the same class, carrying traffic that way, with
    /// traffic that way. Null otherwise; the lane counts are compared by the caller, on OSM's rows.
    /// </summary>
    private static (RoadLink Link, LinkEnd End)? WayBefore(RoadNetwork net, RoadLink link, LinkEnd end)
    {
        int far = end == LinkEnd.End ? link.StartNode : link.EndNode;
        if (far < 0 || far >= net.Nodes.Count || InfoOf(link) is not { } info) return null;
        (RoadLink Link, LinkEnd End)? before = null;
        int cars = 0;
        foreach (var a in net.Nodes[far].Approaches)
        {
            if (InfoOf(net.Links[a.LinkId]) is not { } i || !PriorityPlanner.IsCarRoad(i.Class)) continue;
            cars++;
            if (a.LinkId != link.Id) before = (net.Links[a.LinkId], a.End);
        }
        if (cars != 2 || before is not { } b || InfoOf(b.Link) is not { } bi || bi.Class != info.Class) return null;
        // the traffic toward the junction runs toward the node on it: arriving at its End is in drawing order
        bool forward = b.End == LinkEnd.End;
        return forward ? bi.Attributes.OneWay < 0 ? null : b : bi.Attributes.OneWay > 0 ? null : b;
    }

    /// <summary>OSM's own lane count toward a link's end (its row's <c>lanes:forward</c>/<c>backward</c> or <c>lanes</c>), 0 when not mapped.</summary>
    private static int OsmLanesToward(OsmOverlayReader.Row row, Source source, bool atEnd)
    {
        var a = OsmOverlayReader.Apply(CrossSectionPlanner.Attributes(source.Line), row);
        return atEnd ? a.LanesForward : a.LanesBackward;
    }

    private static double LengthOf(RoadLink link)
    {
        double sum = 0;
        for (int i = 1; i < link.Centreline.Count; i++) sum += link.Centreline[i].DistanceTo(link.Centreline[i - 1]);
        return sum;
    }

    private static SignalMoves[]? WishedLanes(OsmOverlayReader? overlay, RoadLink link, LinkEnd end, SignalMoves allowed, RoadNetwork? net = null)
    {
        if (overlay is null || link.Tag is not Source { Key: { } key } || TurnLanesAt(overlay, link, end) is not { } here) return null;
        var (row, lanes, source) = here;
        bool atEnd = end == LinkEnd.End;
        var at = atEnd ? link.Centreline[^1] : link.Centreline[0];
        var profile = Plane.Rules(Plane.TileAt(at.X, at.Y));
        // (#2527, Ontario) none at the junction's end: the way before's, along a chain no car can leave
        if (lanes.Length == 0 && net is not null && profile.CarryTurnLanes)
        {
            var (from, fromEnd) = (link, end);
            double back = 0;
            int count = OsmLanesToward(row, source, atEnd);
            for (int hop = 0; hop < CarryTurnLanesWays && (back += LengthOf(from)) <= CarryTurnLanesMax; hop++)
            {
                if (WayBefore(net, from, fromEnd) is not { } before || before.Link.Id == link.Id) break;
                (from, fromEnd) = before;
                // as many lanes that way, as OSM maps them (the pieces' own counts are fitted to their width)
                if (TurnLanesAt(overlay, from, fromEnd) is not { } there || count == 0
                    || OsmLanesToward(there.Row, there.Source, fromEnd == LinkEnd.End) != count) break;
                if (there.Lanes.Length == 0) continue;
                (row, lanes, source) = there;
                (link, atEnd) = (from, fromEnd == LinkEnd.End);
                CarriedTurnLanes.TryAdd(string.Create(CultureInfo.InvariantCulture, $"{key.Uuid}:{key.Part}:{(end == LinkEnd.End ? 'e' : 's')}"), 0);
                break;
            }
        }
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
        var result = DataLanes.Unmarked(marked, allowed, profile.UnmarkedLanesLeaveTurns);
        if (!result.AsSpan().SequenceEqual(DataLanes.Unmarked(marked, allowed, leaveTurns: false)))
            UnmarkedLeftTurns.TryAdd(string.Create(CultureInfo.InvariantCulture, $"{key.Uuid}:{key.Part}:{(atEnd ? 'e' : 's')}"), 0);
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
    /// Arrows over the carriageway's own lanes where OSM's lane data assigned them (#700), two per lane at
    /// the same distances as a pocket's, from the stop line. <paramref name="centre"/> is the leftmost lane's centre
    /// from the centre line toward the approaching driver's right, <paramref name="laneWidth"/> one lane's width.
    /// </summary>
    private static int OwnArrows(RoadSegment seg, RoadSegment painted, TileId tile, bool atEnd, List<RoadPaint> paint, double centre, double laneWidth,
        SignalMoves[] own, double stop, JunctionRules rules)
    {
        var way = new Widening(seg, painted, tile, 0, atEnd, atEnd ? 1 : -1, 1, 0);
        // the lines between the lanes go solid before the junction (#711: at every junction): at the lights up to the stop line, without them to the mouth
        if (own.Length > 1) way.SolidToStop(paint, rules.Has(JunctionRule.StopLine) ? stop - SignalStopLine * 0.5 : stop,
            rules.Has(JunctionRule.SolidCentreBeforeStop) ? CentreSolidAtLights : TurnSolid, centreAt: centre - laneWidth * 0.5);
        double total = SegmentLength(seg);
        int made = 0;
        var marks = MarkingRules.For(tile);   // (#2488: Ontario's arrows only where a lane is unexpected, as TransitionPaint's; the Swiss all)
        foreach (double tip in (ReadOnlySpan<double>)[5 + PaintEmitter.ArrowLength, 20 + PaintEmitter.ArrowLength])
        {
            double back = tip + stop - 0.1;
            if (back > total - 2) continue;
            for (int k = 0; k < own.Length; k++)
            {
                if (ArrowOf(own[k]) is not { } kind || !marks.PaintsArrow(kind, k == 0, k == own.Length - 1)) continue;
                double offset = centre + k * laneWidth;
                var tail = way.At(tile, back, offset);
                var head = way.At(tile, back - PaintEmitter.ArrowLength, offset);
                paint.Add(PaintEmitter.Arrow(tail[0], tail[1], tail[2], head[0] - tail[0], head[2] - tail[2], kind, head[1]));
                made++;
            }
        }
        return made;
    }
}

public static partial class TileRewriter
{
    /// <summary>
    /// Two lanes side by side that make the same turn (a double left, two through lanes, #700) stay apart through the
    /// junction: one dashed guide line (0.15 m, 1 m / 1 m, as #682's left-turn guide) from the crosswalk's junction edge of
    /// the approach, at the line between them, to the line between the lanes they enter on the exit arm, its departing
    /// lanes taken from the centre line out in the same order. None where the exit has too few lanes (they merge).
    /// Returns how many it drew.
    /// </summary>
    private static int EmitPairGuides(Dictionary<TileId, List<RoadPaint>> paint, TileId home, Junction junction, RoadNetwork net,
        List<(int Arm, RoadApproach Record)> records, List<(Vec2 At, float Height)> anchors, JunctionRules? rules = null)
    {
        bool stopLine = (rules ?? JunctionRules.Lights).Has(JunctionRule.StopLine);
        var marks = MarkingRules.For(home);   // (#2516: Ontario's only between two lanes of one turn, none between two through lanes)
        int drawn = 0;
        foreach (var (arm, record) in records)
        {
            var cars = record.Lanes.Where(l => l.Kind == ApproachLaneKind.Car).ToList();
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
                var showing = Enumerable.Range(0, cars.Count).Where(k => (cars[k].Moves & move) != 0).ToList();
                // a right turn's lanes are counted from the kerb, the others from the centre line
                for (int p = 0; p + 1 < showing.Count; p++)
                {
                    if (showing[p + 1] != showing[p] + 1) continue;
                    int rank = move == SignalMoves.Right ? showing.Count - 2 - p : p;
                    int c = move == SignalMoves.Right ? exit.Lanes - 2 - rank : rank;   // the exit's lanes from its centre line
                    if (c < 0 || c + 1 >= exit.Lanes) continue;
                    double entry = record.LaneCentre + (cars[showing[p]].Offset + cars[showing[p + 1]].Offset) * 0.5;
                    double outAt = (exit.Centre(c) + exit.Centre(c + 1)) * 0.5;
                    var target = junction.Arms[to];
                    var ut = Vec2.FromHeading(target.OutwardHeading);
                    // at the lights from the crosswalk's junction edge; without them from the mouth (#711)
                    double crossIn = MouthSkew(junction, from) + (stopLine ? SignalStopSetback - ZebraClear - ZebraDepth : 0);
                    double crossOut = MouthSkew(junction, target) + (stopLine ? SignalStopSetback - ZebraClear - ZebraDepth : 0);
                    Vec2 start = (from.Left + from.Right) * 0.5 + u.Perp * entry + u * Math.Max(0, crossIn);
                    Vec2 end = (target.Left + target.Right) * 0.5 - ut.Perp * outAt + ut * Math.Max(0, crossOut);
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
                    Get(paint, home).Add(new RoadPaint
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
        var lanes = WishedLanes(overlay, net.Links[from.LinkId], from.End, SignalMoves.Left | SignalMoves.Through | SignalMoves.Right, net);
        return lanes is not null && lanes.All(m => (m & SignalMoves.Right) == 0);
    }
}

public static partial class TileRewriter
{
    private static readonly LaneStats NoCount = new();

    /// <summary>
    /// The turns a signalised approach may not make (#700): those no lane of its OSM lane data shows, and those an OSM
    /// restriction forbids. The plan leaves them out of its groups, so nothing waits for a turn nobody can make.
    /// </summary>
    private static SignalMoves BannedTurns(Junction j, int arm, RoadNetwork net, Dictionary<(int Node, int Arm), ArmLanes> pockets, Restrictions? restrictions)
    {
        var all = SignalMoves.Left | SignalMoves.Through | SignalMoves.Right;
        var banned = restrictions?.Banned(j, arm, net, NoCount) ?? SignalMoves.None;
        if (pockets.GetValueOrDefault((j.NodeId, arm)) is { } lanes && (lanes.OwnMoves is not null || lanes.PocketMoves is not null))
        {
            var shown = SignalMoves.None;
            foreach (var m in lanes.OwnMoves ?? []) shown |= m;
            foreach (var m in lanes.PocketMoves ?? []) shown |= m;
            if (lanes.RightWay is not null) shown |= SignalMoves.Right;   // a right pocket from data
            banned |= all & ~shown;
        }
        return banned & all;
    }
}
