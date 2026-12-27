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

}
