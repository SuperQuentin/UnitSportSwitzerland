namespace UnitSport.Tools.RoadGen.Rewrite;

using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Import;
using UnitSport.Tools.RoadGen.Junctions;
using UnitSport.Tools.RoadGen.Network;

/// <summary>
/// Lane records (#353, <see cref="RoadApproach"/>, section <c>LANE</c>): for every approach with a
/// left-turn pocket (#123, with or without lights), a right-turn pocket (#348) or traffic lights,
/// the lanes as built: where each lies at the stop line (<see cref="ApproachLayout"/>, the one place
/// lanes are laid side by side, #351), where it opens and reaches full width (from the widenings'
/// actual taper and storage), which movements its arrows show, where its
/// traffic stops (a bike box), and the turns an OSM restriction forbids (#347). Traffic
/// (<c>LaneGraph</c>, <c>Traffic</c>) drives them. Rules: docs/notes/tools/turn-lanes.md.
/// </summary>
public static partial class TileRewriter
{
    public sealed class LaneStats
    {
        public int Signalised, PocketsWithoutLights, CarLanes, BikeLanes, Banned, BannedLeft, BannedThrough, BannedRight;
        public int Restrictions, RestrictionsMatched, RestrictionsNoArm, RestrictionsOtherTurn, PocketsBanned;

        public string Format() => string.Create(CultureInfo.InvariantCulture,
            $"    lane records (#353): {Signalised + PocketsWithoutLights:N0} approaches ({Signalised:N0} at traffic lights, {PocketsWithoutLights:N0} with a pocket and no lights), lanes: car {CarLanes:N0}, bike {BikeLanes:N0}; " +
            $"banned turns on {Banned:N0} approaches (left {BannedLeft:N0}, through {BannedThrough:N0}, right {BannedRight:N0}) from {RestrictionsMatched:N0} of {Restrictions:N0} OSM restrictions at a recorded approach ({RestrictionsNoArm:N0} with no arm for the to-line, {RestrictionsOtherTurn:N0} naming another turn than the arms make), {PocketsBanned:N0} left pockets whose left turn OSM forbids\n");

        public void Count(RoadApproach a)
        {
            if (a.Signal >= 0) Signalised++; else PocketsWithoutLights++;
            foreach (var l in a.Lanes)
                if (l.Kind == ApproachLaneKind.Car) CarLanes++; else BikeLanes++;
            if (a.Banned == 0) return;
            Banned++;
            if ((a.Banned & SignalMoves.Left) != 0) BannedLeft++;
            if ((a.Banned & SignalMoves.Left) != 0 && a.Lanes.Exists(l => l.Kind == ApproachLaneKind.Car && l.Moves == SignalMoves.Left)) PocketsBanned++;
            if ((a.Banned & SignalMoves.Through) != 0) BannedThrough++;
            if ((a.Banned & SignalMoves.Right) != 0) BannedRight++;
        }
    }

    /// <summary>OSM turn restrictions (#347, <c>osm_nodes.tsv</c>) by their from-line.</summary>
    internal sealed class Restrictions
    {
        /// <summary>The via node lies this close to the junction's centre (the reader snapped the ways within 30 m).</summary>
        private const double Reach = 30.0;
        private readonly Dictionary<(string Uuid, int Part), List<OsmNodesReader.Entry>> _byFrom = new();
        /// <summary>The conditional ones (#2231): the lane graph keeps the move, the end record carries the ban and its windows.</summary>
        private readonly Dictionary<(string Uuid, int Part), List<OsmNodesReader.Entry>> _timed = new();
        /// <summary>No turn on red (#2231: <c>no_right_turn_on_red</c>, <c>no_red_turn</c>): not a ban, the approach's flag.</summary>
        private readonly Dictionary<(string Uuid, int Part), List<OsmNodesReader.Entry>> _redTurn = new();

        /// <summary>A no-turn-on-red row's value (#2231): it bans no move, so it is never read as a <c>no_*</c> ban.</summary>
        public static bool IsRedTurn(string value) => value is "no_right_turn_on_red" or "no_red_turn" or "no_turn_on_red";

        public static Restrictions? From(OsmNodesReader? nodes)
        {
            if (nodes is null) return null;
            var r = new Restrictions();
            foreach (var e in nodes.All)
            {
                // a conditional one (#2217: rush-hour bans) holds only at times: the lane graph keeps the move (#2231: TimedBans)
                if (e.Kind != OsmNodesReader.NodeKind.Restriction || e.ToUuid.Length == 0) continue;
                var into = IsRedTurn(e.Value) ? r._redTurn : e.Conditional ? r._timed : r._byFrom;
                if (!into.TryGetValue((e.Uuid, e.Part), out var list)) into[(e.Uuid, e.Part)] = list = new();
                list.Add(e);
            }
            return r;
        }

        /// <summary>Whether OSM forbids turning on red from arm <paramref name="from"/> of a junction (#2231).</summary>
        public bool NoTurnOnRed(Junction j, int from, RoadNetwork net) =>
            _redTurn.Count > 0 && net.Links[j.Arms[from].LinkId].Tag is Source { Key: { } key } && _redTurn.TryGetValue((key.Uuid, key.Part), out var list)
            && list.Any(e => new Vec2(e.E, e.N).DistanceTo(j.Centre) <= Reach);

        /// <summary>
        /// The bans that hold only at times from arm <paramref name="from"/> of a junction (#2231), one per window set: a
        /// <c>no_*</c> one the turn to its to-line's arm, an <c>only_*</c> one every other turn. A condition the
        /// <see cref="OpeningHours"/> subset cannot read counts in <paramref name="unread"/> and bans nothing; <c>except=</c>
        /// (buses, bicycles) is not carried: the ban holds for every car.
        /// </summary>
        public List<TimedBan>? TimedBans(Junction j, int from, RoadNetwork net, ref int unread)
        {
            if (_timed.Count == 0 || net.Links[j.Arms[from].LinkId].Tag is not Source { Key: { } key } || !_timed.TryGetValue((key.Uuid, key.Part), out var list))
                return null;
            List<SignalArm>? arms = null;
            List<TimedBan>? bans = null;
            foreach (var e in list)
            {
                if (new Vec2(e.E, e.N).DistanceTo(j.Centre) > Reach || e.Value == "no_u_turn") continue;
                if (OpeningHours.Parse(e.Tags.GetValueOrDefault("conditional")) is not { } windows) { unread++; continue; }
                arms ??= ArmsOf(j, net);
                int to = -1;
                for (int k = 0; k < j.Arms.Count && to < 0; k++)
                    if (k != from && net.Links[j.Arms[k].LinkId].Tag is Source { Key: { } tk } && tk.Uuid == e.ToUuid && tk.Part == e.ToPart) to = k;
                if (to < 0 || !arms[to].Out) continue;
                var turn = SignalPlan.Turn(arms, from, to);
                var moves = SignalMoves.None;
                if (e.Value.StartsWith("no_", StringComparison.Ordinal)) moves = turn;
                else if (e.Value.StartsWith("only_", StringComparison.Ordinal))
                    for (int k = 0; k < arms.Count; k++)
                        if (k != from && arms[k].Out && SignalPlan.Turn(arms, from, k) != turn) moves |= SignalPlan.Turn(arms, from, k);
                if (moves == SignalMoves.None) continue;
                bans ??= new();
                int same = bans.FindIndex(b => b.Windows.SequenceEqual(windows));
                if (same >= 0) bans[same] = bans[same] with { Moves = bans[same].Moves | moves };
                else bans.Add(new TimedBan(moves, windows));
            }
            return bans;
        }

        /// <summary>
        /// Whether OSM forbids the turn from arm <paramref name="from"/> of a node into arm <paramref name="to"/> (#700, before the
        /// junction is built): a <c>no_*</c> restriction to that arm's line, or an <c>only_*</c> one to another line.
        /// </summary>
        public bool Forbids(RoadNetwork net, RoadNode node, Approach from, Approach to)
        {
            if (net.Links[from.LinkId].Tag is not Source { Key: { } key } || !_byFrom.TryGetValue((key.Uuid, key.Part), out var list)
                || net.Links[to.LinkId].Tag is not Source { Key: { } tk })
                return false;
            foreach (var e in list)
            {
                if (new Vec2(e.E, e.N).DistanceTo(node.Position) > Reach || e.Value == "no_u_turn") continue;
                bool toThis = e.ToUuid == tk.Uuid && e.ToPart == tk.Part;
                if (e.Value.StartsWith("no_", StringComparison.Ordinal) && toThis) return true;
                if (e.Value.StartsWith("only_", StringComparison.Ordinal) && !toThis) return true;
            }
            return false;
        }
        /// <summary>
        /// The turns forbidden from arm <paramref name="from"/> of a junction: a <c>no_*</c>
        /// restriction bans the turn to its to-line's arm, an <c>only_*</c> one every other turn
        /// (<c>no_u_turn</c> is not a movement here). Turns as the signal plans name them.
        /// </summary>
        public SignalMoves Banned(Junction j, int from, RoadNetwork net, LaneStats stats)
        {
            if (net.Links[j.Arms[from].LinkId].Tag is not Source { Key: { } key } || !_byFrom.TryGetValue((key.Uuid, key.Part), out var list))
                return SignalMoves.None;
            List<SignalArm>? arms = null;
            var banned = SignalMoves.None;
            foreach (var e in list)
            {
                if (new Vec2(e.E, e.N).DistanceTo(j.Centre) > Reach || e.Value == "no_u_turn") continue;
                stats.Restrictions++;
                arms ??= ArmsOf(j, net);
                int to = -1;
                for (int k = 0; k < j.Arms.Count && to < 0; k++)
                    if (k != from && net.Links[j.Arms[k].LinkId].Tag is Source { Key: { } tk } && tk.Uuid == e.ToUuid && tk.Part == e.ToPart) to = k;
                if (to < 0 || !arms[to].Out) { stats.RestrictionsNoArm++; continue; }
                stats.RestrictionsMatched++;
                var turn = SignalPlan.Turn(arms, from, to);
                if (!e.Value.EndsWith(turn switch { SignalMoves.Left => "_left_turn", SignalMoves.Right => "_right_turn", _ => "_straight_on" }, StringComparison.Ordinal))
                    stats.RestrictionsOtherTurn++;
                if (e.Value.StartsWith("no_", StringComparison.Ordinal)) banned |= turn;
                else if (e.Value.StartsWith("only_", StringComparison.Ordinal))
                    for (int k = 0; k < arms.Count; k++)
                        if (k != from && arms[k].Out && SignalPlan.Turn(arms, from, k) != turn) banned |= SignalPlan.Turn(arms, from, k);
            }
            return banned;
        }
    }

    /// <summary>A junction's arms as the plans see them: heading, and whether cars may leave along it.</summary>
    private static List<SignalArm> ArmsOf(Junction j, RoadNetwork net)
    {
        var arms = new List<SignalArm>(j.Arms.Count);
        foreach (var arm in j.Arms)
        {
            bool car = InfoOf(net.Links[arm.LinkId]) is { } info && PriorityPlanner.IsCarRoad(info.Class);
            arms.Add(new SignalArm(arm.OutwardHeading, In: car,
                Out: car && PriorityPlanner.Leaves(InfoOf(net.Links[arm.LinkId])!.Value, PriorityPlanner.EndAt(net, j, arm))));
        }
        return arms;
    }

    /// <summary>The lanes a carriageway already holds (#700) take their own lines over these distances before the stop line: fully there at 15 m, from 30 m.</summary>
    private const float OwnLaneFull = 15f, OwnLaneFrom = 30f;

    /// <summary>The stop bar across a #123 pocket without lights lies this far from the mouth (its middle).</summary>
    private const double PocketBarMiddle = 0.1 + StopBar * 0.5;

    /// <summary>
    /// The lane record of a signalised approach: its stop line's middle (as <c>SGNL</c> stores it),
    /// the junction's record and plan arm; the pockets' lanes, or one lane with every movement the
    /// approach has.
    /// </summary>
    private static RoadApproach SignalApproach(Junction j, int arm, RoadNetwork net, short signal, byte planArm, float[] stop,
        SignalPlan plan, ArmLanes? built, Restrictions? restrictions, LaneStats stats)
    {
        var banned = restrictions?.Banned(j, arm, net, stats) ?? SignalMoves.None;
        float centre;
        List<ApproachLane> lanes;
        if (built is { Approach: not null })
            (centre, lanes) = PocketLanes(built, MouthSkew(j, j.Arms[arm]) + SignalStopSetback + StopBack(j.NodeId, arm) + SignalStopLine * 0.5);
        else
        {
            var moves = SignalMoves.None;
            for (int k = 0; k < plan.Arms.Count; k++)
                if (k != planArm && plan.Arms[k].Out) moves |= SignalPlan.Turn(plan.Arms, planArm, k);
            var (own, laneWidth, n) = OwnLanes(j, arm, net);
            centre = (float)own;
            lanes = [];
            // every lane of a multi-lane carriageway is there all along, from 30 m before the line (#700)
            for (int k = 0; k < n; k++)
            {
                // the moves OSM's lane data gave each lane (#700), else every turn the approach has
                var laneMoves = built?.OwnMoves is { } given && given.Length == n ? given[k] : moves;
                lanes.Add(n == 1 ? new ApproachLane(0f, 0f, 0f, laneMoves, ApproachLaneKind.Car)
                    : new ApproachLane(k * laneWidth, OwnLaneFull, OwnLaneFrom, laneMoves, ApproachLaneKind.Car));
            }
        }
        var record = new RoadApproach
        {
            X = stop[0], Y = stop[1], Z = stop[2], Heading = (float)Plane.AngleToTile(j.Centre, j.Arms[arm].OutwardHeading), Signal = signal, SignalArm = planArm,
            Banned = banned, LaneCentre = centre, Lanes = lanes,
        };
        stats.Count(record);
        return record;
    }

    /// <summary>
    /// The lane records of #123 pockets (and #711 right pockets alone) at junctions without lights: their point is the middle of
    /// the approach lanes at the pocket's stop bar, in the junction's home tile.
    /// </summary>
    private static void EmitPocketApproaches(PriorityResult priority, RoadGenResult result, Dictionary<(int Node, int Arm), ArmLanes> pockets,
        Dictionary<TileId, List<RoadApproach>> approaches, Restrictions? restrictions, LaneStats stats)
    {
        var net = result.Network;
        foreach (var (junction, _) in priority.Plans)
            for (int i = 0; i < junction.Arms.Count; i++)
            {
                // a left pocket, or (#711) a right pocket alone: its lanes run on to the mouth, no bar
                if (!pockets.TryGetValue((junction.NodeId, i), out var built) || built.Rules == JunctionRules.Lights || (built.LeftWay ?? built.RightWay?.Way) is not { } way) continue;
                double stop = built.LeftWay is not null ? PocketBarMiddle : 0.1;
                var (centre, lanes) = PocketLanes(built, stop);
                double across = way.Half + way.FullWidth;   // the approach lanes, centre line to the widened edge
                var at = way.At(built.Home, stop, across * 0.5);
                var record = new RoadApproach
                {
                    X = at[0], Y = at[1], Z = at[2], Heading = (float)Plane.AngleToTile(junction.Centre, junction.Arms[i].OutwardHeading),
                    Banned = restrictions?.Banned(junction, i, net, stats) ?? SignalMoves.None, LaneCentre = centre, Lanes = lanes,
                };
                Get(approaches, built.Home).Add(record);
                stats.Count(record);
            }
    }

    /// <summary>
    /// The car lanes an approach already has in its carriageway (#700): how many drive toward the
    /// junction, the leftmost lane's centre from the carriageway's centre line (where
    /// <see cref="OwnLaneCentre"/> has the single lane's), and one lane's width. One lane: as before.
    /// </summary>
    private static (double Centre, float LaneWidth, int Lanes) OwnLanes(Junction j, int arm, RoadNetwork net)
    {
        var a = j.Arms[arm];
        if (InfoOf(net.Links[a.LinkId]) is not { } info) return (0, 0, 1);
        var at = info.Attributes;
        bool atEnd = PriorityPlanner.EndAt(net, j, a) == LinkEnd.End;
        if (at.OneWay != 0)
        {
            int n = Math.Max(1, Math.Max((int)at.LanesForward, at.LanesBackward));
            float lane = RoadCrossSection.LaneWidth(info.Class);
            float right = RoadCrossSection.RightLaneOffset(info.Class, info.Width, n);
            return n == 1 || right == 0 ? (0, 0, 1) : (right - (n - 1) * lane, lane, n);
        }
        int into = Math.Max(1, (int)(atEnd ? at.LanesForward : at.LanesBackward)), outOf = Math.Max(1, (int)(atEnd ? at.LanesBackward : at.LanesForward));
        if (into == 1) return (OwnLaneCentre(j, arm, net), 0, 1);
        float rightBike = (atEnd ? at.Right : at.Left) is { HasLane: true } r ? r.BikeDm / 10f : 0f;
        float leftBike = (atEnd ? at.Left : at.Right) is { HasLane: true } l ? l.BikeDm / 10f : 0f;
        return (RoadCrossSection.TwoWayLaneOffset(info.Width, rightBike, leftBike, into, outOf, inner: into - 1),
            RoadCrossSection.TwoWayLaneWidth(info.Width, leftBike, rightBike, into, outOf), into);
    }

    /// <summary>The middle of the approach's own lane (no pocket): between the centre line and a painted bike lane on its right, 0 on a one-way road.</summary>
    private static double OwnLaneCentre(Junction j, int arm, RoadNetwork net)
    {
        var a = j.Arms[arm];
        if (InfoOf(net.Links[a.LinkId]) is not { } info || info.Attributes.OneWay != 0) return 0;
        // the approach drives toward this end: along the drawing when the link ends here
        var right = PriorityPlanner.EndAt(net, j, a) == LinkEnd.End ? info.Attributes.Right : info.Attributes.Left;
        return (a.HalfWidth - (right.HasLane ? right.BikeDm / 10.0 : 0)) * 0.5;
    }

    /// <summary>
    /// An approach's lanes, left to right, with the original lane's centre they are measured from:
    /// where each lies at the stop line is <see cref="ApproachLayout"/>'s (#351: the left-turn bike
    /// lane, layouts (a) and (b) of a right pocket beside a painted bike lane), how long each is and
    /// where it moves out are the widenings' as built. <paramref name="stop"/>: the stop line's (or
    /// bar's) distance from the mouth; the widenings measure from the mouth.
    /// </summary>
    private static (float Centre, List<ApproachLane> Lanes) PocketLanes(ArmLanes p, double stop)
    {
        var layout = p.Approach!;
        var lanes = new List<ApproachLane>();
        float D(double fromMouth) => (float)Math.Max(0, fromMouth - stop);
        double centre = (layout.Half - layout.Bike) * 0.5;   // the original lane: between the centre line and a bike lane
        float O(ApproachLayout.Lane lane) => (float)(lane.Mid - centre - layout.Shift);   // (#700: from the original lane, less a split lead-in's shift)

        // where the lanes right of a left pocket move out over its widening: the taper and the
        // lead-in before it, or held out all along a strip merged with the exit before (#325);
        // and where those a right pocket's opening moves (the layout's lane differs closed and open)
        (float Full, float From)? leftMove = null, rightMove = null;
        if (p.LeftWay is { } lw)
        {
            // the pocket appears beside the through lane where the hatch closes (#123), or opens out
            // of the lane-wide hatch over the entry diagonal (#325)
            // (#700: past the angled closing line, the pocket opens over its slant)
            double full = p.Storage, opens = p.Merged ? p.Storage + TurnEntry : p.Storage + lw.LeadSlant;
            bool bikeBoxes = p.Rules.Has(JunctionRule.BikeBoxes);
            bool box = bikeBoxes && lw.HasLeftBikeLane && lw.BikeBox, advanced = bikeBoxes && lw.HasLeftBikeLane && !lw.BikeBox;
            // the pocket's lanes, left to right (#700: a double left has two). Only the leftmost opens where the hatch ends;
            // the ones right of it carry the approach's own lane on, moving out over the taper as the through lane does
            for (int k = 0; k < layout.LeftLanes; k++)
                lanes.Add(new ApproachLane(O(layout.LeftLane(k)), D(full),
                    k == 0 || p.Merged ? D(opens) : D(lw.Length + lw.Lead),
                    p.PocketMoves is { } pm && k < pm.Length ? pm[k] : SignalMoves.Left, ApproachLaneKind.Car,
                    box ? (float)BikeBoxDepth : advanced ? (float)AdvancedBikeLine : 0f));
            if (layout.LeftBikeLane is { } leftBike)   // the left-turn bike lane (#351): stops at the box's front line, or the advanced line
                lanes.Add(new ApproachLane(O(leftBike), D(full), D(opens), SignalMoves.Left, ApproachLaneKind.Bike,
                    0f));
            leftMove = p.Merged ? (D(lw.Length), D(lw.Length)) : (D(p.Storage), D(lw.Length + lw.Lead));
        }
        var rw = p.RightWay?.Way;
        if (rw is not null) rightMove = (D(rw.Length - rw.Taper), D(rw.Length));
        (float Full, float From) Moves(bool withRight)
        {
            // fully moved where the last move ends, starting where the first starts
            if (withRight && rightMove is { } r)
                return leftMove is { } l ? (Math.Min(l.Full, r.Full), Math.Max(l.From, r.From)) : r;
            // a lane no widening moves (the own lane beside a right pocket alone): there all along it
            return leftMove ?? (rightMove is { } still ? (still.From, still.From) : (0f, 0f));
        }
        static bool Opens(ApproachLayout.Lane closed, ApproachLayout.Lane open) => Math.Abs(open.Mid - closed.Mid) > 1e-3;

        // the through lane: beside a left pocket it goes straight (and right without a right pocket);
        // the own lane of a right pocket alone also turns left where the approach has a left turn
        var through = layout.Through();
        var (throughFull, throughFrom) = Moves(Opens(layout.Through(0), through));
        // (#386: only the turns the approach has, so the stem of a T beside its right pocket turns left only)
        var turns = p.Turns == 0 ? SignalMoves.Left | SignalMoves.Through | SignalMoves.Right : p.Turns;
        SignalMoves Can(SignalMoves m) => (m & turns) != 0 ? m & turns : turns & ~SignalMoves.Right;
        var throughMoves = p.OwnMoves is { Length: > 0 } own ? Can(own[0]) : Can(p.LeftWay is not null
            ? SignalMoves.Through | (p.ThroughRight ? SignalMoves.Right : 0)
            : SignalMoves.Through | (p.RightWay is { LeftTurn: true } ? SignalMoves.Left : 0));
        lanes.Add(new ApproachLane(O(through), throughFull, throughFrom, throughMoves, ApproachLaneKind.Car));

        // right of it, as the layout orders them: (a) the right pocket, then the painted bike lane
        // kerbside of it; (b) the bike lane, then the pocket; without a right pocket the bike lane
        void Bike()
        {
            if (layout.BikeLane() is not { } bike) return;
            var (full, from) = Moves(Opens(layout.BikeLane(0)!.Value, bike));
            // (b) lies between the through lane and the right-turning cars: it goes straight on
            var moves = Can(layout.BikeBetween ? SignalMoves.Through : SignalMoves.Through | SignalMoves.Right);
            lanes.Add(new ApproachLane(O(bike), full, from, moves, ApproachLaneKind.Bike));
        }
        if (layout.BikeBetween) Bike();
        if (layout.RightPocket() is { } pocket && rightMove is { } opening)
            lanes.Add(new ApproachLane(O(pocket), opening.Full, opening.From, SignalMoves.Right, ApproachLaneKind.Car));
        if (!layout.BikeBetween) Bike();
        return ((float)centre, lanes);
    }
}
