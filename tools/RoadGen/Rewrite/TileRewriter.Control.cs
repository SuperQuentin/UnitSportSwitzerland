namespace UnitSport.Tools.RoadGen.Rewrite;

using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Import;
using UnitSport.Tools.RoadGen.Junctions;
using UnitSport.Tools.RoadGen.Network;

/// <summary>
/// Junction control beyond the priority plan (#2231, Ontario P5a; <c>docs/notes/tools/junction-control.md</c>): OSM's stop and
/// give-way nodes found per arm (<see cref="StopSites"/>), <see cref="ControlPlanner"/>'s decision under the junction's rules
/// profile, written as <see cref="RoadEndControl"/> on the arms' segment ends and as stop bars where the Wartelinie's teeth go.
/// </summary>
public static partial class TileRewriter
{
    /// <summary>One arm end's planned control: its decision, the junction's centre (for the stop bar's distance) and the record's template.</summary>
    internal readonly record struct EndPlan(ControlPlanner.Decision Decision, ControlPlanner.ArmDecision Arm, Vec2 Centre, List<TimedBan>? Bans);

    /// <summary>The controls of a block's junctions, by (link, end) (#2231).</summary>
    internal sealed class ControlResult
    {
        public readonly Dictionary<(int LinkId, LinkEnd End), EndPlan> Ends = new();

        /// <summary>
        /// <paramref name="a"/> with the controls of the link's ends that meet a controlled junction, the stop bar's distance taken
        /// from the written line's end (<paramref name="plan"/>, the whole link in its direction).
        /// </summary>
        public RoadAttributes Apply(RoadAttributes a, int linkId, IReadOnlyList<Vec2> plan)
        {
            if (Ends.Count == 0 || plan.Count < 2) return a;
            if (Ends.TryGetValue((linkId, LinkEnd.Start), out var s))
                a = a with { StartControl = s.Decision.ControlOf(s.Arm, StopBack(s, plan[0]), s.Bans) };
            if (Ends.TryGetValue((linkId, LinkEnd.End), out var e))
                a = a with { EndControl = e.Decision.ControlOf(e.Arm, StopBack(e, plan[^1]), e.Bans) };
            return a;
        }

        // the bar lies StopAt from the centre; the written line ends nearer (its mouth) or further out
        private static float StopBack(EndPlan p, Vec2 end) => (float)Math.Round(Math.Max(0, p.Arm.StopAt - p.Centre.DistanceTo(end)), 2);
    }

    /// <summary>
    /// OSM's <c>highway=stop</c> and <c>highway=give_way</c> rows (#2217's <c>osm_nodes.tsv</c>), found per junction arm: a row on
    /// an approach stops the arm of its way whose mouth is nearest it; a row on the junction's node stops the arms of its way
    /// its <c>direction</c> faces (both without one). <c>stop=all</c> stops every approach.
    /// </summary>
    internal sealed class StopSites
    {
        private const double NodeReach = 12.0, ApproachReach = 40.0, Cell = 50.0;
        private readonly Dictionary<(long, long), List<OsmNodesReader.Entry>> _grid = new();
        public int Count { get; private set; }

        public static StopSites? From(OsmNodesReader? nodes)
        {
            if (nodes is null) return null;
            var sites = new StopSites();
            foreach (var e in nodes.All)
            {
                if (e.Kind is not (OsmNodesReader.NodeKind.Stop or OsmNodesReader.NodeKind.GiveWay)) continue;
                var key = ((long)Math.Floor(e.E / Cell), (long)Math.Floor(e.N / Cell));
                if (!sites._grid.TryGetValue(key, out var list)) sites._grid[key] = list = new();
                list.Add(e);
                sites.Count++;
            }
            return sites.Count == 0 ? null : sites;
        }

        /// <summary>Each arm's tag at <paramref name="j"/>; <paramref name="unresolved"/> counts rows near it whose way is none of its arms.</summary>
        public ControlPlanner.ArmTag[] Tags(Junction j, RoadNetwork net, ref int unresolved)
        {
            var tags = new ControlPlanner.ArmTag[j.Arms.Count];
            long cx = (long)Math.Floor(j.Centre.X / Cell), cy = (long)Math.Floor(j.Centre.Y / Cell);
            for (long x = cx - 1; x <= cx + 1; x++)
            for (long y = cy - 1; y <= cy + 1; y++)
            {
                if (!_grid.TryGetValue((x, y), out var list)) continue;
                foreach (var e in list)
                {
                    bool node = e.Junction == OsmNodesReader.JunctionKind.Node;
                    double d = new Vec2(e.E, e.N).DistanceTo(j.Centre);
                    if (d > (node ? NodeReach : ApproachReach)) continue;
                    var arms = new List<int>();
                    for (int i = 0; i < j.Arms.Count; i++)
                        if (net.Links[j.Arms[i].LinkId].Tag is Source { Key: { } k } && k.Uuid == e.Uuid) arms.Add(i);
                    if (arms.Count == 0) { if (node || d <= NodeReach) unresolved++; continue; }
                    if (!node)
                    {
                        // on an approach: its way's arm whose mouth is nearest
                        int best = arms.MinBy(i => (j.Centre + Vec2.FromHeading(j.Arms[i].OutwardHeading) * j.Arms[i].Trim).DistanceTo(new Vec2(e.E, e.N)));
                        arms = [best];
                    }
                    else if (Facing(e) is { } forward)
                    {
                        // on the node: the arms its way brings traffic in along the faced direction
                        arms = arms.Where(i => (PriorityPlanner.EndAt(net, j, j.Arms[i]) == LinkEnd.End) == forward).ToList();
                    }
                    var tag = e.Kind == OsmNodesReader.NodeKind.GiveWay ? ControlPlanner.ArmTag.GiveWay
                        : e.Value == "all" ? ControlPlanner.ArmTag.StopAll : ControlPlanner.ArmTag.Stop;
                    foreach (int i in arms)
                        if (tags[i] < tag || tag == ControlPlanner.ArmTag.StopAll) tags[i] = tag;
                }
            }
            return tags;
        }

        /// <summary>The direction a node's stop faces along its way: true forward (drawing order), false backward, null both or untagged.</summary>
        private static bool? Facing(OsmNodesReader.Entry e) => e.Dir switch
        {
            OsmNodesReader.Facing.Forward => true,
            OsmNodesReader.Facing.Backward => false,
            OsmNodesReader.Facing.Both => null,
            _ => e.Tags.GetValueOrDefault("direction") switch { "forward" => true, "backward" => false, _ => null },
        };
    }

    /// <summary>
    /// The controls of the block's junctions (#2231): <see cref="ControlPlanner"/> on each priority plan under its junction's
    /// profile. A stop arm's give-way teeth are replaced by its stop row (painted as the profile's stop bar), and it gets the
    /// yield bit too, so a reader before #2231 still gives way there.
    /// </summary>
    private static ControlResult PlanControl(PriorityResult priority, RoadGenResult result, StopSites? stops, Restrictions? restrictions,
        HashSet<TileId> block, PriorityPlanner.Stats stats)
    {
        var r = new ControlResult();
        var net = result.Network;
        foreach (var (junction, plan) in priority.Plans)
        {
            var home = Plane.TileAt(junction.Centre.X, junction.Centre.Y);
            var rules = Plane.Rules(home);
            int unresolved = 0;
            var tags = stops?.Tags(junction, net, ref unresolved) ?? new ControlPlanner.ArmTag[junction.Arms.Count];
            if (restrictions is not null)
                for (int i = 0; i < tags.Length; i++)
                    if (tags[i] == ControlPlanner.ArmTag.None && restrictions.NoTurnOnRed(junction, i, net)) tags[i] = ControlPlanner.ArmTag.NoTurnOnRed;
            var d = ControlPlanner.Decide(junction, net, plan, InfoOf, rules, tags);
            bool counted = block.Contains(home);
            if (counted) stats.Controls.UnresolvedTags += unresolved;

            // bans by local time, per approaching arm (the lane graph keeps their moves)
            Dictionary<int, List<TimedBan>>? bans = null;
            int unread = 0;
            if (restrictions is not null && plan.Arms.Count == junction.Arms.Count)
                for (int i = 0; i < junction.Arms.Count; i++)
                    if (plan.Arms[i].Approach && restrictions.TimedBans(junction, i, net, ref unread) is { } b)
                        (bans ??= new())[junction.Arms[i].LinkId] = b;
            if (counted) { stats.Controls.UnreadConditions += unread; stats.Controls.TimedBans += bans?.Values.Sum(b => b.Count) ?? 0; }
            if (d is null && bans is not null)
                d = ControlPlanner.Decision.Plain(plan, Enumerable.Range(0, junction.Arms.Count)
                    .Where(i => InfoOf(net.Links[junction.Arms[i].LinkId]) is { } info && PriorityPlanner.IsCarRoad(info.Class)).ToList());
            if (d is null) continue;
            if (counted) stats.Controls.Count(d);
            OtmSignHints(junction, net, plan, d, rules);   // #2223: STOP, ALL-WAY, YIELD, NO RIGHT TURN ON RED

            var stopping = d.Arms.Where(a => a.Control == ArmControl.Stop).Select(a => a.LinkId).ToHashSet();
            if (stopping.Count > 0)
            {
                plan.Teeth.RemoveAll(t => stopping.Contains(t.LinkId));
                foreach (var row in d.Rows) plan.Teeth.Add(new PriorityPlanner.TeethRow(row.LinkId, row.From, row.To));
            }
            foreach (var a in d.Arms)
            {
                if (!a.Approach && a.Flags == ArmFlags.None) continue;   // nothing arrives on it
                r.Ends[(a.LinkId, a.End)] = new EndPlan(d, a, junction.Centre, a.Approach ? bans?.GetValueOrDefault(a.LinkId) : null);
                if (a.Approach && a.Control is ArmControl.Stop or ArmControl.Yield)
                    priority.Yield[a.LinkId] = priority.FlagsOf(a.LinkId) | (a.End == LinkEnd.Start ? RoadAttrFlags.YieldAtStart : RoadAttrFlags.YieldAtEnd);
            }
        }
        return r;
    }
    /// <summary>A PXO's row lies this close to its line's written plan.</summary>
    private const double PxoReach = 5.0;

    /// <summary>
    /// The pedestrian crossovers (#2231): a <see cref="PointPropType.Pxo"/> where a <c>crossing_ref=pxo*</c> row lies on a written
    /// car line, at the row's foot on the line, facing across it, as long as the carriageway is wide. Its signs and markings are
    /// the street look's (#2223); its rule (drivers wait until the walker has left the roadway, HTA s. 140(1)) the traffic's.
    /// </summary>
    private static void EmitPxos(List<(Source Source, List<Vec2> Plan, bool Write, int LinkId)> plans, CrossingNodes? crossings,
        HashSet<TileId> block, HashSet<TileId> wanted, Dictionary<TileId, List<RoadPointProp>> props, PriorityPlanner.Stats stats)
    {
        if (crossings is null || crossings.Pxos.Count == 0) return;
        foreach (var (row, variant) in crossings.Pxos)
        {
            var at = new Vec2(row.E, row.N);
            (Source Source, Vec2 Foot, Vec2 Along, double D)? best = null;
            foreach (var (source, plan, write, _) in plans)
            {
                if (!write || source.Key is not { } k || k.Uuid != row.Uuid || k.Part != row.Part || plan.Count < 2) continue;
                if (!PriorityPlanner.IsCarRoad(source.Segment.Class)) continue;
                for (int i = 0; i + 1 < plan.Count; i++)
                {
                    var a = plan[i];
                    var ab = plan[i + 1] - a;
                    double len2 = ab.Dot(ab);
                    if (len2 < 1e-9) continue;
                    double f = Math.Clamp((at - a).Dot(ab) / len2, 0, 1);
                    var foot = a + ab * f;
                    double d = foot.DistanceTo(at);
                    if (d <= PxoReach && (best is null || d < best.Value.D)) best = (source, foot, ab * (1 / Math.Sqrt(len2)), d);
                }
            }
            if (best is not { } b)
            {
                // (counted once: by the block its row lies in; every block reads every row)
                var own = Plane.TileAt(row.E, row.N);
                if (block.Contains(own) && wanted.Contains(own)) stats.Controls.PxosOffLine++;
                continue;
            }
            var tile = Plane.TileAt(b.Foot.X, b.Foot.Y);
            if (!block.Contains(tile) || !wanted.Contains(tile)) continue;
            float road = b.Source.SampleHeight(b.Foot);
            var local = Local(tile, [b.Foot], _ => road, 0f);
            var facing = Plane.DirectionToTile(tile, b.Foot, b.Along.Perp);   // across the road
            float heading = (float)Math.Atan2(-facing.X, facing.Y);
            Get(props, tile).Add(new RoadPointProp(PointPropType.Pxo, variant, PropFlags.None, local[0], local[1], local[2], heading,
                (float)Math.Max(2.0, b.Source.Line.Width)));
            stats.Controls.Pxos++;
        }
    }
}
