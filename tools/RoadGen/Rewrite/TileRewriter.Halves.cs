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
        /// <summary>Pairs whose node ended in their core's merged junction, and pairs whose join was taken back (#3412 step 2).</summary>
        public int Joined, TakenBack;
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
                Pairs += o.Pairs; PairsLit += o.PairsLit; Refused += o.Refused; Missed += o.Missed; Joined += o.Joined; TakenBack += o.TakenBack;
                NameSame += o.NameSame; NameDiffers += o.NameDiffers; NameUnknown += o.NameUnknown; MissNameSame += o.MissNameSame;
                Under10 += o.Under10; Under20 += o.Under20; Under25 += o.Under25;
                foreach (var (k, v) in o.ByClass) ByClass[k] = ByClass.GetValueOrDefault(k) + v;
                foreach (var (k, v) in o.ByKind) ByKind[k] = ByKind.GetValueOrDefault(k) + v;
                foreach (var (k, v) in o.RefusedWhy) RefusedWhy[k] = RefusedWhy.GetValueOrDefault(k) + v;
                foreach (var (k, v) in o.MissedWhy) MissedWhy[k] = MissedWhy.GetValueOrDefault(k) + v;
            }
        }

        public string Format() => string.Create(CultureInfo.InvariantCulture,
            $"arriving halves outside their core (#3412): {Joined:N0} joined to it, {TakenBack:N0} taken back; found {Pairs:N0} ({PairsLit:N0} at lights; by class {Join(ByClass)}; " +
            $"ending {Join(ByKind)}; {Under10:N0} under 10 m out, {Under20:N0} 10-20 m, {Under25:N0} 20-25 m; the name rule: " +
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
    /// A dead end counts. Last, the name: where the arm carries one, the half carries the same (an unnamed one-way piece beside a
    /// named road is a service road); where the arm has none, the name decides nothing.
    /// </summary>
    internal static List<HalfPair> ArrivingHalves(IReadOnlyList<JunctionPlan> plans, RoadNetwork net, HalfStats stats, bool log,
        Func<RoadLink, string?>? nameOf = null)
    {
        // the name rule's verdict: 1 the same name, -1 two names, 0 one or both unnamed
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
        var planOf = new Dictionary<int, JunctionPlan>();
        foreach (var p in plans) foreach (int nd in p.Nodes) planOf.TryAdd(nd, p);
        var pairs = new List<HalfPair>();
        // the nodes a one-way car piece's traffic arrives at, with the piece: slip roads and ramps too, so a line can name them
        var arriving = new List<(RoadNode Node, RoadLink Link, Vec2 Into, int From)>();
        foreach (var link in net.Links)
        {
            if (link.Layer != 0 || link.Tag is not Source s || !CarClass(s.Segment.Class)) continue;
            int t = Travel(link);
            if (t == 0) continue;
            int nodeId = t > 0 ? link.EndNode : link.StartNode, from = t > 0 ? link.StartNode : link.EndNode;
            if (nodeId < 0) continue;
            var c = link.Centreline;
            var into = t > 0 ? (c[^1] - c[^2]) : (c[0] - c[1]);
            arriving.Add((net.Nodes[nodeId], link, into, from));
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
        string Member(int nodeId, JunctionPlan plan) =>
            nodeId < 0 ? "none" : !planOf.TryGetValue(nodeId, out var q) ? "free" : ReferenceEquals(q, plan) || plan.Nodes.Contains(nodeId) ? "this plan" : "another plan";
        var taken = new HashSet<int>();
        int reach = (int)Math.Ceiling(LogReach / Cell);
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
            for (int gx = cx - reach; gx <= cx + reach; gx++)
                for (int gy = cy - reach; gy <= cy + reach; gy++)
                {
                    if (!grid.TryGetValue((gx, gy), out var list)) continue;
                    foreach (int i in list)
                    {
                        var (node, link, into, from) = arriving[i];
                        var off = node.Position - plan.Centre;
                        double dist = Math.Sqrt(off.LengthSquared);
                        if (dist < 0.5 || dist > LogReach) continue;
                        if (plan.Arms.Any(a => a.LinkId == link.Id)) continue;   // an arm of this core
                        var srcClass = ((Source)link.Tag!).Segment.Class;
                        string endIn = Member(node.Id, plan), startIn = Member(from, plan);
                        if (endIn == "this plan" && startIn == "this plan") continue;   // a piece inside the core
                        // the arm nearest the reverse of its travel, every value whether or not a test passes
                        double travel = Math.Atan2(into.Y, into.X);
                        ArmPlan? best = null; double bestTurn = double.MaxValue, bestAlong = 0, bestAside = 0;
                        foreach (var a in departing)
                        {
                            if (a.LinkId == link.Id) continue;
                            double turn = Math.Abs(Math.IEEERemainder(travel + Math.PI - a.Heading, 2 * Math.PI));
                            var dir = new Vec2(Math.Cos(a.Heading), Math.Sin(a.Heading));
                            double along = off.Dot(dir), aside = Math.Abs(off.X * dir.Y - off.Y * dir.X);
                            // the nearest in heading among those outward, else the nearest at all
                            bool better = best is null || (along > 0 && bestAlong <= 0) || ((along > 0) == (bestAlong > 0) && turn < bestTurn);
                            if (better) (best, bestTurn, bestAlong, bestAside) = (a, turn, along, aside);
                        }
                        string kind = node.Degree <= 1 ? "dead end" : node.IsJunction ? "junction with no plan" : "no junction";
                        // the car roads at n leading anywhere but into the core: a slip road (Link) is the junction's own turning
                        // road and allowed; a carriageway or a ramp makes n a junction of its own (Geneva round 2: V1, V2, O1 and
                        // O8, real halves, each end on a Link out of the core)
                        var outs = new List<RoadClass>();
                        foreach (var ap in node.Approaches)
                        {
                            if (ap.LinkId == link.Id) continue;
                            var other = net.Links[ap.LinkId];
                            if (other.Tag is not Source so || !CarClass(so.Segment.Class)) continue;
                            int far = ap.End == LinkEnd.Start ? other.EndNode : other.StartNode;
                            if (members.Contains(far)) continue;
                            outs.Add(so.Segment.Class);
                        }
                        RoadClass? blocking = outs.Any(c => c != RoadClass.Link) ? outs.First(c => c != RoadClass.Link) : null;
                        string? foreign = outs.Count == 0 ? null : string.Join("+", outs.Select(c => c.ToString()));
                        // its other end: back up the piece, and out along the arm, through plain joints; a half rejoins the arm's road
                        string farEnd = best is null ? "no arm to follow" : Rejoins(net, link, from, best, members);
                        int byName = 0;
                        string names = best is null ? "name rule: no arm" : NameRule(link, best, out byName);
                        // the arm's own name, when it has one, is the half's too (Geneva round 3: V10 and O5 were unnamed one-way
                        // service roads beside a named road; every real half carried its arm's name)
                        bool nameRefuses = best is not null && nameOf is not null && nameOf(net.Links[best.LinkId]) is not null && byName <= 0;
                        // the tests in order: the first that fails names the line
                        string? why = dist > HalfReach ? FormattableString.Invariant($"over {HalfReach:F0} m from the core")
                            : !HalfClass(srcClass) ? $"a {srcClass}, not a carriageway"
                            : endIn == "this plan" ? "its node is one of this plan's"
                            : endIn == "another plan" ? "its node is in another plan"
                            : departing.Count == 0 ? "the core has no departing one-way arm"
                            : best is null || bestTurn > HalfTurn ? "no departing arm within 30 deg of its reverse"
                            : bestAlong <= 0 ? "behind the core along its arm"
                            : bestAside > HalfAsideMax ? "too far beside the arm"
                            : blocking is { } bc ? (bc == RoadClass.Ramp ? "a ramp at its node" : "its node is a junction of its own")
                            : nameRefuses ? "not the arm's name"
                            : null;
                        string values = FormattableString.Invariant(
                            $"{srcClass}, {dist:F1} m from the {(plan.Lights ? "lit " : "")}core at {PlaceAt(plan.Centre)}; end {endIn}, start {startIn}; ")
                            + (best is null ? "no departing arm; " : FormattableString.Invariant(
                                $"arm {best.Arm} turn {bestTurn * 180 / Math.PI:F0} deg, along {bestAlong:F1}, aside {bestAside:F1} m; "))
                            + $"node {kind}{(foreign is null ? "" : $" ({foreign} out of the core)")}; far end {farEnd}; {names}";
                        if (why is not null)
                        {
                            bool counted = dist <= HalfReach && HalfClass(srcClass);
                            if (counted)
                            {
                                stats.Refused++;
                                stats.RefusedWhy[why] = stats.RefusedWhy.GetValueOrDefault(why) + 1;
                                if (byName > 0) stats.MissNameSame++;
                            }
                            else
                            {
                                stats.Missed++;
                                stats.MissedWhy[why] = stats.MissedWhy.GetValueOrDefault(why) + 1;
                            }
                            if (log) Console.Error.WriteLine($"  [halves] not a half at {PlaceAt(node.Position)}: {why}; {values}");
                            continue;
                        }
                        if (!taken.Add(i)) continue;   // the nearest core claimed it first
                        if (byName > 0) stats.NameSame++; else if (byName < 0) stats.NameDiffers++; else stats.NameUnknown++;
                        int lanes = CrossSectionPlanner.Attributes(((Source)link.Tag!).Line) is var at ? Math.Max(at.LanesForward, at.LanesBackward) : 0;
                        pairs.Add(new HalfPair(plan, best!.Arm, link.Id, node.Id, dist, bestAside, srcClass, lanes, kind));
                        stats.Pairs++;
                        if (plan.Lights) stats.PairsLit++;
                        stats.ByClass[srcClass.ToString()] = stats.ByClass.GetValueOrDefault(srcClass.ToString()) + 1;
                        stats.ByKind[kind] = stats.ByKind.GetValueOrDefault(kind) + 1;
                        if (dist < 10) stats.Under10++; else if (dist < 20) stats.Under20++; else stats.Under25++;
                        if (log) Console.Error.WriteLine($"  [halves] half at {PlaceAt(node.Position)}: {lanes} lanes; {values}");
                    }
                }
        }
        return pairs;
    }

    /// <summary>How far from a core the pass logs one-way pieces arriving, whatever it decides (m; the pairs stay within <see cref="HalfReach"/>).</summary>
    public const double LogReach = 40.0;

    /// <summary>A road a car drives: the carriageways, slip roads and ramps.</summary>
    private static bool CarClass(RoadClass c) => HalfClass(c) || c is RoadClass.Link or RoadClass.Ramp;

    /// <summary>How far each road is followed for <see cref="Rejoins"/> (m).</summary>
    private const double FollowM = 300;

    /// <summary>How far from the straight on a followed road may turn at a junction (radians, 30 degrees).</summary>
    private const double FollowTurn = Math.PI / 6;

    /// <summary>
    /// Whether the arriving piece's road, followed back from its start, and the arm's road, followed out, each for
    /// <see cref="FollowM"/> along the straightest way (through junctions too, never into the core), share a node or end within
    /// 35 m of each other: a divided road's halves run on side by side, a slip road leaves for another. Logged, not applied.
    /// </summary>
    private static string Rejoins(RoadNetwork net, RoadLink piece, int from, ArmPlan arm, HashSet<int> members)
    {
        var back = Follow(net, piece, from, members);
        var al = net.Links[arm.LinkId];
        int armFar = arm.AtEnd ? al.StartNode : al.EndNode;
        var outw = Follow(net, al, armFar, members);
        var outSet = outw.Nodes.ToHashSet();
        foreach (int n in back.Nodes)
            if (outSet.Contains(n)) return FormattableString.Invariant($"rejoins the arm's road ({back.Length:F0} m back, at a shared node)");
        double gap = Math.Sqrt((back.End - outw.End).LengthSquared);
        if (gap <= 35) return FormattableString.Invariant($"runs beside the arm's road ({back.Length:F0}/{outw.Length:F0} m followed, {gap:F0} m apart at the ends)");
        return FormattableString.Invariant($"leaves the arm's road ({back.Length:F0} m back to a {back.Stop}, the arm's {outw.Length:F0} m out to a {outw.Stop}, {gap:F0} m apart)");
    }

    /// <summary>
    /// Walks from <paramref name="node"/> away from <paramref name="link"/>, at each node on the car road nearest straight on
    /// (within <see cref="FollowTurn"/>), never into the core, until <see cref="FollowM"/>; where it ends, cut to that length.
    /// </summary>
    private static (List<int> Nodes, double Length, Vec2 End, string Stop) Follow(RoadNetwork net, RoadLink link, int node, HashSet<int> members)
    {
        var nodes = new List<int>();
        double length = Length(link);
        var current = link;
        string stop = "dead end";
        Vec2 end = node >= 0 ? net.Nodes[node].Position : link.Last;
        while (node >= 0 && nodes.Count < 200)
        {
            nodes.Add(node);
            var n = net.Nodes[node];
            end = n.Position;
            if (length >= FollowM) { stop = "follow's end"; break; }
            if (members.Contains(node)) { stop = "core"; break; }
            // the heading we arrive with: along the current link into n
            var c = current.Centreline;
            bool atEnd = current.EndNode == node;
            var into = atEnd ? c[^1] - c[^2] : c[0] - c[1];
            double h = Math.Atan2(into.Y, into.X);
            Approach? next = null; double bestTurn = FollowTurn;
            foreach (var ap in n.Approaches)
            {
                if (ap.LinkId == current.Id) continue;
                var l = net.Links[ap.LinkId];
                if (l.Tag is not Source so || !CarClass(so.Segment.Class)) continue;
                double turn = Math.Abs(Math.IEEERemainder(ap.OutwardHeading - h, 2 * Math.PI));
                if (turn < bestTurn) (next, bestTurn) = (ap, turn);
            }
            if (next is not { } go) { stop = n.Degree <= 1 ? "dead end" : "junction with no straight on"; break; }
            current = net.Links[go.LinkId];
            node = go.End == LinkEnd.Start ? current.EndNode : current.StartNode;
            length += Length(current);
        }
        return (nodes, Math.Min(length, FollowM), end, stop);
    }

    private static double Length(RoadLink l)
    {
        double s = 0;
        for (int k = 1; k < l.Centreline.Count; k++) s += Math.Sqrt((l.Centreline[k] - l.Centreline[k - 1]).LengthSquared);
        return s;
    }
}
