namespace UnitSport.Tools.RoadGen.Rewrite;

using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Layout;
using UnitSport.Tools.RoadGen.Network;

/// <summary>
/// A divided road's arriving half that ends outside its junction's core (#3412). A divided arm leaves a core as one one-way
/// carriageway, but the half arriving beside it can end on a node of its own a few metres out: a joint with no junction there, a
/// junction with no plan, or a dead end. That node gets no core, so it never merges, and cars arriving on that half meet no stop
/// line or head (Geneva box: 66 such arrivals at 41 lit cores; of ten checked by eye, four were real halves).
///
/// <para>This pass only finds and names them: which arriving piece pairs with which departing arm of which core, and why each
/// near miss is not one. Merging them into the core is #3412's second step.</para>
/// </summary>
public static partial class TileRewriter
{
    /// <summary>How far from the core's centre an arriving half may end (m).</summary>
    public const double HalfReach = 25.0;
    /// <summary>How far off the reverse of the departing arm's heading the arriving half may run (radians, 30 degrees).</summary>
    public const double HalfTurn = Math.PI / 6;
    /// <summary>
    /// How far beside the departing arm's line the arriving half's end may lie (m). There is no floor: halves converge toward
    /// their junction, so a real one often ends within 2 m of the arm's line (Geneva: Rue Lombard 1.3 m, Av. de Châtelaine 1.7 m).
    /// </summary>
    public const double HalfAsideMax = 30.0;

    /// <summary>An arriving half and the departing arm it pairs with.</summary>
    /// <param name="Kind">Its node: "dead end", "no junction" (two roads), "junction with no plan".</param>
    internal sealed record HalfPair(JunctionPlan Core, int Arm, int Link, int Node, double Distance, double Aside, RoadClass Class,
        int Lanes, string Kind);

    /// <summary>What the pass found (#3412 step 1): the pairs, and the near misses with why each is not one.</summary>
    public sealed class HalfStats
    {
        public int Pairs, PairsLit, Refused, Missed;
        /// <summary>
        /// What the dropped name rule (the same official street name on both halves) would have said: of the pairs, how many it
        /// confirms, contradicts or cannot judge (a name missing); of the near misses, how many it would have taken.
        /// </summary>
        public int NameSame, NameDiffers, NameUnknown, MissNameSame;
        public readonly SortedDictionary<string, int> ByClass = new(StringComparer.Ordinal);
        public readonly SortedDictionary<string, int> ByKind = new(StringComparer.Ordinal);
        public readonly SortedDictionary<string, int> RefusedWhy = new(StringComparer.Ordinal);
        /// <summary>The arrivals within reach dropped before the pairing tests (#3412 round 2), by the test they failed.</summary>
        public readonly SortedDictionary<string, int> MissedWhy = new(StringComparer.Ordinal);
        public int Under10, Under20, Under25;

        public void Add(HalfStats o)
        {
            lock (this)
            {
                Pairs += o.Pairs; PairsLit += o.PairsLit; Refused += o.Refused; Missed += o.Missed;
                NameSame += o.NameSame; NameDiffers += o.NameDiffers; NameUnknown += o.NameUnknown; MissNameSame += o.MissNameSame;
                Under10 += o.Under10; Under20 += o.Under20; Under25 += o.Under25;
                foreach (var (k, v) in o.ByClass) ByClass[k] = ByClass.GetValueOrDefault(k) + v;
                foreach (var (k, v) in o.ByKind) ByKind[k] = ByKind.GetValueOrDefault(k) + v;
                foreach (var (k, v) in o.RefusedWhy) RefusedWhy[k] = RefusedWhy.GetValueOrDefault(k) + v;
                foreach (var (k, v) in o.MissedWhy) MissedWhy[k] = MissedWhy.GetValueOrDefault(k) + v;
            }
        }

        public string Format() => string.Create(CultureInfo.InvariantCulture,
            $"arriving halves outside their core (#3412, counted only): {Pairs:N0} ({PairsLit:N0} at lights; by class {Join(ByClass)}; " +
            $"ending {Join(ByKind)}; {Under10:N0} under 10 m out, {Under20:N0} 10-20 m, {Under25:N0} 20-25 m; the name rule, not applied: " +
            $"{NameSame:N0} same name, {NameDiffers:N0} differing, {NameUnknown:N0} unnamed); {Refused:N0} near misses ({Join(RefusedWhy)}; " +
            $"{MissNameSame:N0} of them with the arm's name); {Missed:N0} arrivals within reach dropped before the pairing ({Join(MissedWhy)})");

        private static string Join(SortedDictionary<string, int> d) => d.Count == 0 ? "none" : string.Join(", ", d.Select(kv => $"{kv.Key} {kv.Value}"));
    }

    /// <summary>A car carriageway an arriving half or its arm can be: not a slip road (Link), a ramp or anything off the road.</summary>
    private static bool HalfClass(RoadClass c) => c is RoadClass.Major or RoadClass.Road or RoadClass.Minor or RoadClass.Lane;

    /// <summary>
    /// Which way traffic runs along the link's own centreline: +1 first to last point, -1 last to first, 0 both ways or unknown.
    /// The source segment's one-way is in its drawing order; a link may run against it.
    /// </summary>
    private static int Travel(RoadLink link)
    {
        if (link.Tag is not Source s) return 0;
        int ow = CrossSectionPlanner.Attributes(s.Line).OneWay;
        if (ow == 0 || link.Centreline.Count < 2) return 0;
        bool along = s.AlongOf(link.Last) >= s.AlongOf(link.First);
        return along ? ow : -ow;
    }

    /// <summary>
    /// The arriving halves near <paramref name="plans"/>' cores (#3412): a one-way car piece L whose traffic arrives at a node n
    /// counts when
    /// <list type="number">
    /// <item>n lies within <see cref="HalfReach"/> of a core's centre, is no node of any plan, and is not the core's node;</item>
    /// <item>the core has a departing one-way car arm A whose outward heading is within <see cref="HalfTurn"/> of the reverse of
    /// L's travel into n, and n lies outward of the core along A, at most <see cref="HalfAsideMax"/> to its side;</item>
    /// <item>L is a carriageway (<see cref="HalfClass"/>), not a slip road or ramp;</item>
    /// <item>no other car road at n leads anywhere but into the core: a third road makes n a junction of its own.</item>
    /// </list>
    /// A dead end counts. The proposal's fifth rule, the same official street name on both halves, is not applied: a divided
    /// road's halves often carry no name or two (a bridge's, a square's). Each line shows what it would have said, and the stats
    /// count it, so a later step can see whether it is missed.
    /// </summary>
    internal static List<HalfPair> ArrivingHalves(IReadOnlyList<JunctionPlan> plans, RoadNetwork net, HalfStats stats, bool log,
        Func<RoadLink, string?>? nameOf = null)
    {
        // the dropped fifth rule, shown and counted but never applied (the coordinator, Dec 29: to see whether it is missed)
        string NameRule(RoadLink half, ArmPlan arm, out int verdict)
        {
            string? a = nameOf?.Invoke(half), b = nameOf?.Invoke(net.Links[arm.LinkId]);
            verdict = a is null || b is null ? 0 : string.Equals(a, b, StringComparison.OrdinalIgnoreCase) ? 1 : -1;
            return verdict switch
            {
                1 => $"name rule: same name, \"{a}\"",
                -1 => $"name rule: differs, \"{a}\" against the arm's \"{b}\"",
                _ => $"name rule: cannot say, \"{a ?? "unnamed"}\" against the arm's \"{b ?? "unnamed"}\"",
            };
        }
        var planned = plans.SelectMany(p => p.Nodes).ToHashSet();
        var pairs = new List<HalfPair>();
        // the nodes a one-way carriageway's traffic arrives at, with the piece
        var arriving = new List<(RoadNode Node, RoadLink Link, Vec2 Into, bool Planned)>();
        foreach (var link in net.Links)
        {
            if (link.Layer != 0 || link.Tag is not Source s || !HalfClass(s.Segment.Class)) continue;
            int t = Travel(link);
            if (t == 0) continue;
            int nodeId = t > 0 ? link.EndNode : link.StartNode;
            if (nodeId < 0) continue;
            var c = link.Centreline;
            var into = t > 0 ? (c[^1] - c[^2]) : (c[0] - c[1]);
            arriving.Add((net.Nodes[nodeId], link, into, planned.Contains(nodeId)));
        }
        if (arriving.Count == 0) return pairs;
        var grid = new Dictionary<(int, int), List<int>>();
        const double Cell = 32;
        for (int i = 0; i < arriving.Count; i++)
        {
            var p = arriving[i].Node.Position;
            var key = ((int)Math.Floor(p.X / Cell), (int)Math.Floor(p.Y / Cell));
            (grid.TryGetValue(key, out var l) ? l : grid[key] = []).Add(i);
        }
        var taken = new HashSet<int>();
        // a near miss before the tests that name one (#3412, round 2): every one-way car piece arriving within reach of a core,
        // dropped for its node, for the core's arms or for its heading, logged with the test it failed and counted
        void Miss(int i, JunctionPlan plan, double dist, string why)
        {
            var (node, link, _, _) = arriving[i];
            stats.Missed++;
            stats.MissedWhy[why] = stats.MissedWhy.GetValueOrDefault(why) + 1;
            if (!log) return;
            string cls = link.Tag is Source sl ? sl.Segment.Class.ToString() : "?";
            Console.Error.WriteLine(FormattableString.Invariant(
                $"  [halves] miss at {PlaceAt(node.Position)}: {cls}, {dist:F1} m from the {(plan.Lights ? "lit " : "")}core at {PlaceAt(plan.Centre)}: {why}"));
        }
        foreach (var plan in plans)
        {
            if (plan.Core is null || plan.Beyond) continue;
            var members = plan.Nodes.ToHashSet();
            var departing = new List<ArmPlan>();
            foreach (var a in plan.Arms)
            {
                var al = net.Links[a.LinkId];
                if (al.Tag is not Source sa || !HalfClass(sa.Segment.Class)) continue;
                int t = Travel(al);
                if (a.AtEnd ? t < 0 : t > 0) departing.Add(a);
            }
            int cx = (int)Math.Floor(plan.Centre.X / Cell), cy = (int)Math.Floor(plan.Centre.Y / Cell);
            for (int gx = cx - 1; gx <= cx + 1; gx++)
                for (int gy = cy - 1; gy <= cy + 1; gy++)
                {
                    if (!grid.TryGetValue((gx, gy), out var list)) continue;
                    foreach (int i in list)
                    {
                        var (node, link, into, isPlanned) = arriving[i];
                        var off = node.Position - plan.Centre;
                        double dist = Math.Sqrt(off.LengthSquared);
                        if (dist < 0.5 || dist > HalfReach) continue;
                        if (members.Contains(node.Id)) { Miss(i, plan, dist, "its node is one of this plan's"); continue; }
                        if (plan.Arms.Any(a => a.LinkId == link.Id)) continue;   // an arm of this core
                        if (isPlanned) { Miss(i, plan, dist, "its node is in another plan"); continue; }
                        if (departing.Count == 0) { Miss(i, plan, dist, "the core has no departing one-way arm"); continue; }
                        double travel = Math.Atan2(into.Y, into.X);
                        ArmPlan? best = null; double bestTurn = double.MaxValue, bestAside = 0, nearTurn = double.MaxValue; bool behind = false;
                        foreach (var a in departing)
                        {
                            if (a.LinkId == link.Id) continue;
                            double turn = Math.Abs(Math.IEEERemainder(travel + Math.PI - a.Heading, 2 * Math.PI));
                            var dir = new Vec2(Math.Cos(a.Heading), Math.Sin(a.Heading));
                            double along = off.Dot(dir), aside = Math.Abs(off.X * dir.Y - off.Y * dir.X);
                            if (turn < nearTurn) { nearTurn = turn; behind = along <= 0; }
                            if (turn > HalfTurn || along <= 0) continue;
                            if (turn < bestTurn) (best, bestTurn, bestAside) = (a, turn, aside);
                        }
                        if (best is null)
                        {
                            Miss(i, plan, dist, nearTurn <= HalfTurn && behind ? "behind the core along its arm"
                                : FormattableString.Invariant($"no departing arm within 30 deg of its reverse (nearest {nearTurn * 180 / Math.PI:F0} deg)"));
                            continue;
                        }
                        var place = PlaceAt(node.Position);
                        string? why = bestAside > HalfAsideMax ? "too far beside the arm" : null;
                        // every other car road at n must lead into the core (a connector) or be the piece itself
                        string kind = node.Degree <= 1 ? "dead end" : node.IsJunction ? "junction with no plan" : "no junction";
                        if (why is null)
                            foreach (var ap in node.Approaches)
                            {
                                if (ap.LinkId == link.Id) continue;
                                var other = net.Links[ap.LinkId];
                                if (other.Tag is not Source so || so.Segment.Class is RoadClass.Path or RoadClass.Track or RoadClass.Railway
                                    || RoadFormat.IsWatercourse(so.Segment.Class)) continue;
                                int far = ap.End == LinkEnd.Start ? other.EndNode : other.StartNode;
                                if (members.Contains(far)) continue;
                                why = so.Segment.Class is RoadClass.Ramp ? "a ramp at its node" : "its node is a junction of its own";
                                break;
                            }
                        string cls = link.Tag is Source sl ? sl.Segment.Class.ToString() : "?";
                        string names = NameRule(link, best, out int byName);
                        if (why is not null)
                        {
                            stats.Refused++;
                            stats.RefusedWhy[why] = stats.RefusedWhy.GetValueOrDefault(why) + 1;
                            if (byName > 0) stats.MissNameSame++;
                            if (log) Console.Error.WriteLine(FormattableString.Invariant(
                                $"  [halves] not a half at {place}: {cls}, {dist:F1} m from the core at {PlaceAt(plan.Centre)}, {bestAside:F1} m beside arm {best.Arm}: {why}; {names}"));
                            continue;
                        }
                        if (!taken.Add(i)) continue;   // the nearest core claimed it first
                        if (byName > 0) stats.NameSame++; else if (byName < 0) stats.NameDiffers++; else stats.NameUnknown++;
                        int lanes = link.Tag is Source sx ? CrossSectionPlanner.Attributes(sx.Line) is var at ? Math.Max(at.LanesForward, at.LanesBackward) : 0 : 0;
                        var pair = new HalfPair(plan, best.Arm, link.Id, node.Id, dist, bestAside, ((Source)link.Tag!).Segment.Class, lanes, kind);
                        pairs.Add(pair);
                        stats.Pairs++;
                        if (plan.Lights) stats.PairsLit++;
                        stats.ByClass[cls] = stats.ByClass.GetValueOrDefault(cls) + 1;
                        stats.ByKind[kind] = stats.ByKind.GetValueOrDefault(kind) + 1;
                        if (dist < 10) stats.Under10++; else if (dist < 20) stats.Under20++; else stats.Under25++;
                        if (log) Console.Error.WriteLine(FormattableString.Invariant(
                            $"  [halves] half at {place}: {cls}{(lanes > 0 ? $" {lanes} lanes" : "")}, {dist:F1} m from the {(plan.Lights ? "lit " : "")}core at {PlaceAt(plan.Centre)}, {bestAside:F1} m beside arm {best.Arm}, ending {kind}; {names}"));
                    }
                }
        }
        return pairs;
    }
}
