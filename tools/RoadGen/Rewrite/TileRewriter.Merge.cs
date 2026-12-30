namespace UnitSport.Tools.RoadGen.Rewrite;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Import;
using UnitSport.Tools.RoadGen.Junctions;
using UnitSport.Tools.RoadGen.Layout;
using UnitSport.Tools.RoadGen.Network;

/// <summary>
/// Junctions under 30 m apart whose cores overlap (#818 phase 5c, the user, Oct 15 2026: "merge only if overlapping"): each
/// group is planned again as one junction, its arms the members' arms but the short streets between them, which lie under
/// the one core. A group (or a tight roundabout) no core holds whole is laid apart again, each node its own core (#2934).
/// </summary>
public static partial class TileRewriter
{
    /// <summary>
    /// The junctions planned: each node on its own, then, where cores overlap, every group of them merged and the block
    /// planned again with the merged junctions in place of their members. A merge is only kept where its core can be written
    /// (<see cref="Settle"/>, #2934): one that cannot is taken back and the block planned again with its nodes apart, each its own
    /// core, plain core or today's cap; a tight roundabout alike.
    /// </summary>
    private static List<JunctionPlan> PlanAndMerge(PriorityResult priority, RoadGenResult result,
        Dictionary<int, (RoadSegment Segment, TileId Tile, RoadSegment Painted)> segmentOf, Dictionary<TileId, List<RoadSegment>> output,
        HashSet<TileId> block, HashSet<TileId> wanted, HashSet<int> near, IReadOnlyList<RoundaboutShaper.Ring> rings,
        IGround? grids, Footprints buildings,
        Func<int, LinkEnd, bool, RoadSide> streetSide, OsmOverlayReader? overlay, Restrictions? restrictions, CrossingNodes? crossings,
        MergeStats stats, Func<int, LinkEnd, bool, double, RoadSide>? streetSideAlong = null, bool reusePlans = true,
        Func<RoadLink, string?>? nameOf = null)
    {
        // (what planning the block again need not plan again, #2980)
        var reuse = reusePlans ? new PlanReuse() : null;
        var apart = new HashSet<int>();
        List<(HashSet<int> Core, int Node)>? joinHalves = null;
        HalfStats? found = null;
        while (true)
        {
            var tried = new MergeStats();
            int before = apart.Count;
            var plans = PlanAndMerge(priority, result, segmentOf, output, block, wanted, near, rings, grids, buildings, streetSide, overlay, restrictions, crossings,
                tried, streetSideAlong, apart, reuse, joinHalves);
            if (apart.Count > before)
            {
                stats.Plannings += tried.Plannings;
                continue;
            }
            // (#3412) the divided roads' arriving halves left outside their core: found, then each one's node joined to its core and
            // the block planned again; a join whose core cannot be written is taken back as any merge (Writable)
            if (joinHalves is null)
            {
                found = new HalfStats();
                var pairs = ArrivingHalves(plans, result.Network, found, log: true, nameOf);
                if (!JoinHalves)
                    foreach (var h in pairs.Where(h => !h.Core.Beyond))
                        if (plans.FirstOrDefault(p => p.Nodes.Contains(h.Core.Node)) is { } owner)
                            Console.WriteLine($"  [halves] apart at {PlaceAt(result.Network.Nodes[h.Node].Position)} to the core at {PlaceAt(owner.Centre)}, print {Print(owner)}");
                if (JoinHalves && pairs.Count > 0)
                {
                    joinHalves = pairs.Select(h => (h.Core.Nodes.ToHashSet(), h.Node)).ToList();
                    stats.Plannings += tried.Plannings;
                    continue;
                }
            }
            else
            {
                // a pair's node in a merged core holding its pair's core: joined; the rest were taken back as any merge
                foreach (var (core, node) in joinHalves)
                {
                    bool joined = plans.FirstOrDefault(p => p.Nodes.Contains(node)) is { } now && core.All(now.Nodes.Contains);
                    if (joined) found!.Joined++; else found!.TakenBack++;
                    if (plans.FirstOrDefault(p => p.Nodes.Contains(core.First())) is { Beyond: false } owner)
                        Console.WriteLine($"  [halves] {(joined ? "joined" : "taken back")} at {PlaceAt(result.Network.Nodes[node].Position)} to the core at {PlaceAt(owner.Centre)}, print {Print(owner)}");
                }
            }
            stats.Halves.Add(found!);
            stats.Add(tried);
            stats.CoresPlanned += reuse?.Planned ?? 0;
            stats.CoresReused += reuse?.Reused ?? 0;
            return plans;
        }
    }

    /// <param name="ringsApart">The nodes of the tight roundabouts laid apart; a ring refused here is added, its plans to be made again.</param>
    private static List<JunctionPlan> PlanAndMerge(PriorityResult priority, RoadGenResult result,
        Dictionary<int, (RoadSegment Segment, TileId Tile, RoadSegment Painted)> segmentOf, Dictionary<TileId, List<RoadSegment>> output,
        HashSet<TileId> block, HashSet<TileId> wanted, HashSet<int> near, IReadOnlyList<RoundaboutShaper.Ring> rings,
        IGround? grids, Footprints buildings,
        Func<int, LinkEnd, bool, RoadSide> streetSide, OsmOverlayReader? overlay, Restrictions? restrictions, CrossingNodes? crossings,
        MergeStats stats, Func<int, LinkEnd, bool, double, RoadSide>? streetSideAlong, HashSet<int> ringsApart, PlanReuse? reuse,
        List<(HashSet<int> Core, int Node)>? halves = null)
    {
        var junctions = result.Junctions.ToDictionary(j => j.NodeId);
        // a tight roundabout is one junction, its ring's nodes its members (#854, the user, Oct 18): laid whole by RoundaboutCore
        bool Planned(Junction j) => block.Contains(Home(j)) && wanted.Contains(Home(j)) || near.Contains(j.NodeId);
        var capped = new HashSet<int>();
        if (rings.Count > 0 && Rings(priority, rings, result.Network, Planned, stats, ringsApart, capped) is { } withRings)
        {
            priority = withRings;
            near = new HashSet<int>(near);
            foreach (var (j, _) in priority.Plans) if (j.Ring is not null && j.Members!.Any(near.Contains)) near.Add(j.NodeId);
        }
        stats.Plannings++;
        var plans = PlanLayouts(priority, result, segmentOf, output, block, wanted, near, grids, buildings, streetSide, overlay, restrictions, null, crossings, streetSideAlong: streetSideAlong, capped: capped, reuse: reuse);
        // (a ring no core paves is seen here already: planned again without it at once, not after every merge)
        foreach (var p in plans.Where(p => p.Merged?.Ring is not null && RingUnpaved(p))) RingApart(p, "its ring's carriageway is not all paved");
        if (plans.Any(p => p.Merged?.Ring is not null && ringsApart.Contains(p.Node))) return plans;
        // overlapping cores are first laid apart, each mouth held at half the street between (turns tighter than their vehicle):
        // only a group where that fails a check merges (the user, Oct 17: two junctions across a grass strip at Sion
        // 2505653,1137735 are two, not one paved triangle)
        // a car road joining an arm short of its mouth: its node and the junction are one (the user, Oct 18: a lane between two car
        // parks, a link of a divided road), merged where the streets between form a tree as any group
        var byNode = plans.ToDictionary(p => p.Node);
        var joins = new List<(JunctionPlan, JunctionPlan)>();
        foreach (var p in plans)
            if (p.Core is { } core)
                foreach (var a in p.Arms)
                    if (a.Axis is not null && core.Mouths.FirstOrDefault(m => m.Arm == a.Arm) is { } mouth
                        && NodeShortOfMouth(result, a, mouth.Station) is int node && byNode.TryGetValue(node, out var q) && q != p)
                        joins.Add((p, q));
        // a tram track across the street between two overlapping cores (#1161: on a central reservation between a divided road's
        // carriageways; #1176: under 30 m apart, overlapping or not): one junction, so its trams are an approach lane of the
        // carriageway beside them, under one plan
        TramNet? trams = null;
        var planOfArm = plans.SelectMany(p => p.Arms.Select(a => (a, p))).ToDictionary(x => x.a, x => x.p);
        foreach (var p in plans.Where(p => p.Arms.Any(a => a.Internal)))
            foreach (var a in p.Arms.Where(a => a.Internal))
                if (a.FarArm is { } f && planOfArm.TryGetValue(f, out var q2) && q2 != p
                    && TramAcross(trams ??= new TramNet(result), p.Centre, q2.Centre))
                {
                    joins.Add((p, q2));
                    if (p.Beyond || p.Node > q2.Node) continue;
                    stats.ForTrams++;
                    if (stats.ForTramsAt.Count < 30) stats.ForTramsAt.Add(new Vec2(Math.Round((p.Centre.X + q2.Centre.X) / 2), Math.Round((p.Centre.Y + q2.Centre.Y) / 2)));
                }
        var joined = joins.SelectMany(j => new[] { j.Item1, j.Item2 }).ToHashSet();
        var groups = JunctionPlan.OverlapGroups(plans, joins).Where(g => g.Any(p => p.CoresOverlap && p.CoreFails || joined.Contains(p))).ToList();
        stats.HeldApart += plans.Count(p => !p.Beyond && p.CoresOverlap && !p.CoreFails);
        var planned = plans.Select(p => p.Node).ToHashSet();
        var sets = new List<HashSet<int>>();
        // a set refused with halves in it is tried again without them, so a take-back leaves the merge there was before (#3412)
        var halfNodes = halves?.Select(h => h.Node).ToHashSet() ?? new HashSet<int>();
        void Strip(IEnumerable<HashSet<int>> gone)
        {
            foreach (var x in gone.ToList())
                if (x.Overlaps(halfNodes) && x.Where(n => !halfNodes.Contains(n)).ToHashSet() is { Count: >= 2 } without
                    && !sets.Any(y => y.Overlaps(without)))
                    sets.Add(without);
        }
        // (#3412) each arriving half's node a member of its core: a stand-in junction of its roads, merged with the core's nodes
        var withHalves = priority;
        if (halves is { Count: > 0 })
        {
            withHalves = new PriorityResult();
            withHalves.Plans.AddRange(priority.Plans);
            foreach (var (k, v) in priority.Yield) withHalves.Yield[k] = v;
            foreach (var (_, node) in halves)
                if (!withHalves.Plans.Any(p => p.Junction.NodeId == node) && StandIn(result.Network, node) is { } j)
                {
                    withHalves.Plans.Add((j, PriorityPlanner.Decide(j, result.Network, InfoOf)));
                    planned.Add(node);
                }
        }
        if (groups.Count == 0 && halves is not { Count: > 0 }) return Writable(plans);
        foreach (var group in groups)
        {
            var nodes = group.Select(p => p.Node).ToHashSet();
            bool counted = group.Any(p => !p.Beyond);
            if (Merge(withHalves, nodes, result.Network, planned, out string? no) is not null)
            {
                sets.Add(nodes);
                if (counted) { stats.Merged++; stats.Members += nodes.Count; }
            }
            else
            {
                if (counted) stats.Why[no!] = stats.Why.GetValueOrDefault(no!) + 1;
                if (counted && Environment.GetEnvironmentVariable("OVERLAPDBG") is not null)
                    foreach (var p in group.Where(p => !p.Beyond))
                        Console.WriteLine(FormattableString.Invariant($"[overlap-group] {p.Centre.X:F0},{p.Centre.Y:F0} {group.Count} members: {no}"));
            }
        }
        if (halves is not null)
            foreach (var (core, node) in halves)
            {
                void Why(string no) => Console.WriteLine($"  [halves] not joined at {PlaceAt(result.Network.Nodes[node].Position)}: {no}");
                if (sets.Any(x => x.Contains(node))) continue;
                if (!planned.Contains(node))
                {
                    var own = withHalves.Plans.FirstOrDefault(p => p.Junction.NodeId == node);
                    Why(own.Junction is null ? "no junction there" : own.Plan.Arms.Count != own.Junction.Arms.Count
                        ? $"its priority plan has {own.Plan.Arms.Count} arms, the junction {own.Junction.Arms.Count}"
                        : own.Junction.Arms.Count < 3 ? $"{own.Junction.Arms.Count} arms" : "beyond the block");
                    continue;
                }
                var into = sets.FirstOrDefault(x => x.Overlaps(core));
                var tryNodes = new HashSet<int>(into ?? core) { node };
                tryNodes.UnionWith(core);
                if (Merge(withHalves, tryNodes, result.Network, planned, out string? refused) is null) { Why(refused ?? "?"); continue; }
                if (into is not null) sets.Remove(into);
                sets.Add(tryNodes);
            }
        if (sets.Count == 0) return Writable(plans);
        BuildProgress.Enter(BuildProgress.Stage.Merge);
        var again = Replan(sets);
        var refusedOnce = new HashSet<string>(); // (each refusal counted once per block, though a later round refuses it again)
        if (Oversized(plans, again, sets) is { Count: > 0 } tooLarge)
        {
            sets.RemoveAll(tooLarge.Contains);
            Strip(tooLarge);
            again = Replan(sets);
        }
        // the merged cores' mouths reach further than their members' did: a junction they now reach short of a mouth joins them
        // too, and the block is planned again (#854)
        for (int round = 0; round < 2 && Grown(again, sets) is { } grown; round++)
        {
            var next = Replan(grown);
            // (a growth paving far more than the cores it took in: those stay as they were, #3019)
            if (Oversized(again, next, grown) is { Count: > 0 } tooLargeGrown)
            {
                grown.RemoveAll(tooLargeGrown.Contains);
                grown.AddRange(sets.Where(x => tooLargeGrown.Any(t => t.IsSupersetOf(x)) && !grown.Any(g => g.Overlaps(x))));
                if (grown.Count == sets.Count && grown.All(g => sets.Any(x => x.SetEquals(g)))) break;
                next = Replan(grown);
            }
            sets = grown;
            stats.Regrown++;
            again = next;
        }
        // (only once they have grown: a group refused may be written with the junction it reaches in it too, #2934: 62 taken back on
        // Geneva's quay block instead of 45)
        again = Writable(again);
        stats.ByMembers += again.Count(p => !p.Beyond && p.Core?.ByMembers == true);
        return again;

        // what cannot be written planned again, until all can be (#2934): the merges whose core cannot taken back, then a node alone
        // whose transition cannot laid as today's cap without one (CapWithoutTransitions)
        List<JunctionPlan> Writable(List<JunctionPlan> tried)
        {
            while (true)
            {
                int rings = ringsApart.Count;
                var refused = Refused(tried);
                var gone = sets.Where(x => refused.Any(p => x.Overlaps(p.Nodes))).ToList();
                int taken = sets.RemoveAll(gone.Contains);
                Strip(gone);
                if (taken == 0)
                {
                    // (a ring to lay apart: the block is planned again without it first)
                    if (ringsApart.Count > rings) return tried;
                    int before = capped.Count;
                    capped.UnionWith(tried.Where(p => p.Merged is null && Settle(p, result, segmentOf, junctions) is not null && junctions.ContainsKey(p.Node)).Select(p => p.Node));
                    // (nothing new to change: planning again would refuse the same for ever)
                    if (capped.Count == before) return tried;
                }
                tried = Replan(sets);
            }
        }

        // (#3019) the merges whose core paves far more than the cores they take in laid as they were (parallel arms meeting in a
        // gore, their mouths pushed out to MostMouth: a slab of asphalt across a block, 3,117 m² where its members paved 782 and
        // 167): refused, the members kept as they were
        List<HashSet<int>> Oversized(List<JunctionPlan> before, List<JunctionPlan> after, List<HashSet<int>> nodeSets)
        {
            var refused = new List<HashSet<int>>();
            foreach (var set in nodeSets)
                if (after.FirstOrDefault(p => p.Merged is not null && set.SetEquals(p.Nodes)) is { Core: { } merged } mp
                    && before.Where(p => p.Core is not null && p.Nodes.All(set.Contains)).ToList() is { Count: > 0 } parts
                    && parts.Any(p => p.SlabGuards) && !(parts.Count == 1 && parts[0].Nodes.Count() == set.Count)
                    && parts.Sum(p => p.Core!.Area) is var apart && PavesFarMore(merged.Area, apart))
                {
                    refused.Add(set);
                    if (mp.Beyond || !refusedOnce.Add(string.Join(",", set.Order()))) continue;
                    stats.TooLarge++;
                    Interlocked.Increment(ref MergesTooLarge);
                    string at = FormattableString.Invariant($"{mp.Centre.X:F0},{mp.Centre.Y:F0} {merged.Area:F0} m² for {apart:F0} m² as {string.Join(" + ", parts.Select(p => $"{p.Core!.Area:F0}{(p.CoreFails ? " failing" : "")}"))}");
                    if (stats.TooLargeAt.Count < 60) stats.TooLargeAt.Add(at);
                    Console.WriteLine("[merge-refused] " + at);
                }
            return refused;
        }

        // the groups with every junction one of their cores' mouths reaches short of in them too; null where none is
        List<HashSet<int>>? Grown(List<JunctionPlan> tried, List<HashSet<int>> merges)
        {
            var byAnyNode = new Dictionary<int, JunctionPlan>();
            foreach (var p in tried) foreach (int n in p.Nodes) byAnyNode[n] = p;
            var pairs = new List<(JunctionPlan, JunctionPlan)>();
            foreach (var p in tried)
                if (p.Core is { } core)
                    foreach (var a in p.Arms)
                        if (a.Axis is not null && core.Mouths.FirstOrDefault(m => m.Arm == a.Arm) is { } mouth
                            && NodeShortOfMouth(result, a, mouth.Station) is int node && byAnyNode.TryGetValue(node, out var q) && q != p
                            && p.Merged?.Ring is null && q.Merged?.Ring is null)
                            pairs.Add((p, q));
            var grown = new List<HashSet<int>>(merges.Select(x => new HashSet<int>(x)));
            bool changed = false;
            foreach (var (p, q) in pairs)
            {
                var both = p.Nodes.Concat(q.Nodes).ToHashSet();
                var touching = grown.Where(x => x.Overlaps(both)).ToList();
                foreach (var x in touching) { both.UnionWith(x); grown.Remove(x); }
                if (Merge(withHalves, both, result.Network, planned, out _) is not null) { grown.Add(both); changed = true; }
                else grown.AddRange(touching);
            }
            return changed ? grown : null;
        }

        void RingApart(JunctionPlan p, string no)
        {
            Note(p, no);
            ringsApart.UnionWith(p.Nodes);
        }

        void Note(JunctionPlan p, string no)
        {
            if (Environment.GetEnvironmentVariable("WHYDBG") is not null && !p.Beyond)
                Console.WriteLine(FormattableString.Invariant($"[apart] {p.Centre.X:F0},{p.Centre.Y:F0} {p.Nodes.Count()} nodes, {p.Arms.Count} arms{(p.Merged!.Ring is null ? "" : ", a roundabout")}: {no}"));
        }

        // every merged core settled: the groups refused; a ring refused is noted as laid apart
        List<JunctionPlan> Refused(List<JunctionPlan> tried)
        {
            var refused = new List<JunctionPlan>();
            foreach (var p in tried.Where(p => p.Merged is not null))
            {
                if (Settle(p, result, segmentOf, junctions) is not { } no) continue;
                if (p.Merged!.Ring is not null) { RingApart(p, no); continue; }
                Note(p, no);
                refused.Add(p);
                if (p.Beyond) continue;
                stats.Apart++;
                stats.ApartWhy[no] = stats.ApartWhy.GetValueOrDefault(no) + 1;
            }
            return refused;
        }

        // the block planned again with each set of nodes one merged junction
        List<JunctionPlan> Replan(List<HashSet<int>> nodeSets)
        {
            stats.Plannings++;
            var merged = new PriorityResult();
            var gone = new HashSet<int>();
            foreach (var nodes in nodeSets)
                if (Merge(withHalves, nodes, result.Network, planned, out _) is { } m)
                {
                    merged.Plans.Add(m);
                    gone.UnionWith(nodes);
                }
            merged.Plans.InsertRange(0, priority.Plans.Where(p => !gone.Contains(p.Junction.NodeId)));
            foreach (var (k, v) in priority.Yield) merged.Yield[k] = v;
            // (a merged junction homed beyond the block, near it, is planned as its members were)
            var nearMerged = new HashSet<int>(near);
            foreach (var (j, _) in merged.Plans.Where(p => p.Junction.Members is { } ms && ms.Any(near.Contains))) nearMerged.Add(j.NodeId);
            return PlanLayouts(merged, result, segmentOf, output, block, wanted, nearMerged, grids, buildings, streetSide, overlay, restrictions, null, crossings, byNode, streetSideAlong, capped, reuse);
        }
    }

    /// <summary>A core's shape to the centimetre, its nodes and arms (#3412: a take-back must leave a place exactly as it was).</summary>
    private static string Print(JunctionPlan p)
    {
        uint h = 2166136261;
        void Add(long v) { for (int i = 0; i < 8; i++) { h = (h ^ (byte)(v >> (i * 8))) * 16777619; } }
        foreach (int n in p.Nodes.Order()) Add(n);
        Add(p.Arms.Count);
        if (p.Core is { } c)
            foreach (var v in c.Outline) { Add((long)Math.Round(v.X * 100)); Add((long)Math.Round(v.Y * 100)); }
        return h.ToString("x8");
    }

    /// <summary>Whether arriving halves are joined to their cores (#3412); <c>--no-join-halves</c> leaves them as before.</summary>
    public static bool JoinHalves = true;

    /// <summary>
    /// A stand-in junction for a node no junction was built at (#3412: an arriving half's end, a plain joint or a dead end): an arm
    /// for each of its roads, cut where the road is trimmed, its corners across the road's width. Only ever a merge's member.
    /// </summary>
    private static Junction? StandIn(RoadNetwork net, int nodeId)
    {
        if (nodeId < 0 || nodeId >= net.Nodes.Count) return null;
        var node = net.Nodes[nodeId];
        if (node.Approaches.Count == 0) return null;
        var j = new Junction { NodeId = nodeId, Centre = node.Position, Layer = node.Layer };
        foreach (var ap in node.Approaches.OrderBy(a => Angles.Normalize(a.OutwardHeading)))
        {
            var link = net.Links[ap.LinkId];
            double half = link.Profile.HalfWidth, trim = ap.End == LinkEnd.Start ? link.TrimStart : link.TrimEnd;
            var u = Vec2.FromHeading(ap.OutwardHeading);
            var left = new Vec2(-u.Y, u.X);
            var at = node.Position + u * trim;
            j.Arms.Add(new JunctionArm(ap.LinkId, ap.OutwardHeading, half, trim, at + left * half, at - left * half, false));
            j.Boundary.Add(at - left * half);
            j.Boundary.Add(at + left * half);
        }
        return j;
    }

    /// <summary>
    /// One junction of <paramref name="nodes"/> with its priority plan: the members' arms but the streets between two members (each
    /// under <see cref="InternalLink"/>), their signs and give-way rows on those arms, lit where any member is. Null (and why)
    /// where it cannot be: a member without its plan, not planned with the block, a roundabout, a longer street between two members,
    /// or streets between members closing a loop (an island). No tile decides it (#1660).
    /// </summary>
    private static (Junction Junction, PriorityPlanner.Plan Plan)? Merge(PriorityResult priority, HashSet<int> nodes, RoadNetwork net,
        HashSet<int> planned, out string? no, RoundaboutShaper.Ring? ring = null)
    {
        no = null;
        var members = priority.Plans.Where(p => nodes.Contains(p.Junction.NodeId)).ToList();
        if (members.Count != nodes.Count || members.Any(p => p.Plan.Arms.Count != p.Junction.Arms.Count)) { no = "a member without its plan"; return null; }
        if (members.Any(p => !planned.Contains(p.Junction.NodeId))) { no = "a member beyond the block"; return null; }
        if (ring is null && members.Any(p => p.Plan.Kind == PriorityPlanner.Kind.Roundabout)) { no = "a roundabout"; return null; }
        var inner = new HashSet<int>();
        foreach (var (j, _) in members)
            foreach (var arm in j.Arms)
            {
                var link = net.Links[arm.LinkId];
                // (a ring's links are its own whatever node splits them: a tile's edge, #854)
                bool OnRing(int node) => ring is { } r && node >= 0 && Math.Abs(net.Nodes[node].Position.DistanceTo(r.Centre) - r.Radius) <= 2.5;
                if (!(nodes.Contains(link.StartNode) || OnRing(link.StartNode)) || !(nodes.Contains(link.EndNode) || OnRing(link.EndNode))) continue;
                if (link.StartNode == link.EndNode || ring is null && LinkLength(link) >= InternalLink) { no = "a longer street between two members"; return null; }
                inner.Add(arm.LinkId);
            }
        // streets between the members that close a loop enclose an island (a triangle, a divided road's square): real, so the
        // members stay as they are (the user, Oct 16, against the aerials); a tree of them (a pair, a chain) is one junction
        if (ring is null && inner.Count >= nodes.Count) { no = "streets between members enclose an island"; return null; }
        var centre = ring?.Centre ?? new Vec2(members.Average(p => p.Junction.Centre.X), members.Average(p => p.Junction.Centre.Y));
        // the member nearest the centre stands for it, whatever tile each member is in (#1660: a tile edge between two members
        // chose another one, or refused the merge); the core's records go in its centre's tile (WriteLayouts)
        var rep = members.OrderBy(p => p.Junction.Centre.DistanceTo(centre)).ThenBy(p => p.Junction.Centre.X).ThenBy(p => p.Junction.Centre.Y).First();

        var junction = new Junction { NodeId = rep.Junction.NodeId, Centre = centre, Layer = rep.Junction.Layer, Members = nodes, Ring = ring };
        var plan = new PriorityPlanner.Plan
        {
            // lit where any member is (one set of lights for the whole core), else the strongest member's kind
            Kind = members.Max(p => p.Plan.Kind),
            CentreUrban = members.Any(p => p.Plan.CentreUrban),
        };
        foreach (var (j, p) in members)
        {
            for (int i = 0; i < j.Arms.Count; i++)
                if (!inner.Contains(j.Arms[i].LinkId))
                {
                    junction.Arms.Add(j.Arms[i]);
                    plan.Arms.Add(p.Arms[i]);
                }
            plan.Teeth.AddRange(p.Teeth.Where(t => !inner.Contains(t.LinkId)));
            plan.Signs.AddRange(p.Signs.Where(x => !inner.Contains(x.LinkId)));
            junction.Boundary.AddRange(j.Boundary);
        }
        // the members' arms in their order round the core, as one node's are
        var order = Enumerable.Range(0, junction.Arms.Count).OrderBy(k => Angles.Normalize(RingOf(junction, junction.Arms[k]))).ToList();
        var arms = order.Select(k => junction.Arms[k]).ToList();
        var planArms = order.Select(k => plan.Arms[k]).ToList();
        junction.Arms.Clear();
        junction.Arms.AddRange(arms);
        plan.Arms.Clear();
        plan.Arms.AddRange(planArms);
        return (junction, plan);
    }

    /// <summary>
    /// The priority plans with each tight roundabout (<see cref="RoundaboutCore.Tight"/>) one junction: the ring's nodes (the
    /// roundabout plans standing on its circle) merged, every other link an arm. A ring some of whose nodes are not planned with
    /// the block, or that will not merge, or whose core could not be written (<paramref name="apart"/>, #2934), keeps its nodes; so does one with
    /// under three car roads out, each of its nodes today's cap (#2980). Null where no ring changed anything.
    /// </summary>
    /// <param name="capped">The nodes to write as today's cap: such a ring's are added.</param>
    private static PriorityResult? Rings(PriorityResult priority, IReadOnlyList<RoundaboutShaper.Ring> rings, RoadNetwork net,
        Func<Junction, bool> planned, MergeStats stats, IReadOnlySet<int> apart, HashSet<int> capped)
    {
        var made = new List<(Junction, PriorityPlanner.Plan)>();
        var gone = new HashSet<int>();
        foreach (var ring in rings)
        {
            if (!RoundaboutCore.Tight(ring.Radius, ring.Width)) continue;
            var members = priority.Plans.Where(p => p.Plan.Kind == PriorityPlanner.Kind.Roundabout && !gone.Contains(p.Junction.NodeId)
                && Math.Abs(p.Junction.Centre.DistanceTo(ring.Centre) - ring.Radius) <= 2.5).ToList();
            if (members.Count < 2) continue;
            var nodes = members.Select(p => p.Junction.NodeId).ToHashSet();
            // a splitter island's tip: a node off the ring that two of the ring's nodes lead to directly (TLM draws an arm's entry
            // and exit apart up to there)
            var leadsTo = new Dictionary<int, int>();
            foreach (var (j, _) in members)
                foreach (var arm in j.Arms)
                {
                    var l = net.Links[arm.LinkId];
                    int other = l.StartNode == j.NodeId ? l.EndNode : l.StartNode;
                    if (other >= 0 && !nodes.Contains(other)) leadsTo[other] = leadsTo.GetValueOrDefault(other) + 1;
                }
            foreach (var (tip, count) in leadsTo)
                if (count >= 2 && priority.Plans.FirstOrDefault(p => p.Junction.NodeId == tip) is { Junction: not null } t && !gone.Contains(tip)
                    && t.Junction.Centre.DistanceTo(ring.Centre) <= ring.Radius + ring.Width * 0.5 + RoundaboutCore.TipReach)
                {
                    members.Add(t);
                    nodes.Add(tip);
                }
            if (!members.All(p => planned(p.Junction)) || nodes.Overlaps(apart)) continue;
            if (Merge(priority, nodes, net, nodes, out string? no, ring) is { } m)
            {
                // (#2980) a ring with one or two car roads out is no junction of its own, as a node with as many is none: its nodes stay,
                // each planned where three car roads meet at it (the ring's two and the road out). As today's cap: a core of their own
                // draws its kerbs straight between the mouths, across a circle this small and its island (Geneva 2500362,1118198)
                if (m.Junction.Arms.Count(x => InfoOf(net.Links[x.LinkId]) is { } i && PriorityPlanner.IsCarRoad(i.Class)) < 3)
                {
                    capped.UnionWith(nodes);
                    continue;
                }
                made.Add(m);
                gone.UnionWith(nodes);
                stats.Rings++;
            }
            else stats.Why["a roundabout: " + no] = stats.Why.GetValueOrDefault("a roundabout: " + no) + 1;
        }
        if (made.Count == 0) return null;
        var result = new PriorityResult();
        result.Plans.AddRange(made);
        result.Plans.AddRange(priority.Plans.Where(p => !gone.Contains(p.Junction.NodeId)));
        foreach (var (k, v) in priority.Yield) result.Yield[k] = v;
        return result;
    }

    private static TileId Home(Junction j) => Plane.TileAt(j.Centre.X, j.Centre.Y);

    /// <summary>Where an arm of a merged junction leaves its core, seen from the core's centre: its mouth 10 m on along it.</summary>
    private static double RingOf(Junction j, JunctionArm arm) =>
        ((arm.Left + arm.Right) * 0.5 + Vec2.FromHeading(arm.OutwardHeading) * 10 - j.Centre).Heading;

    /// <summary>A merged core is refused where it paves more than this many times its members' cores together (#3019)...</summary>
    public const double MergedGrowth = 1.5;
    /// <summary>... and more than this beyond them (m²): a small crossroads' merge may double.</summary>
    public const double MergedSpare = 300;

    /// <summary>
    /// A core paving <paramref name="area"/> m² where what it replaces paved <paramref name="before"/>: far more, over both
    /// <see cref="MergedGrowth"/> and <see cref="MergedSpare"/> (#3019: a slab of asphalt across a block, not a junction grown).
    /// </summary>
    public static bool PavesFarMore(double area, double before) => area > MergedGrowth * before && area > before + MergedSpare;

    /// <summary>The merges of a region (#818 phase 5c).</summary>
    public sealed class MergeStats
    {
        public int Merged, Members, HeldApart, Rings, ByMembers, Regrown, ForTrams, Apart, Plannings, CoresPlanned, CoresReused, TooLarge;
        /// <summary>The merges refused for paving far more than their members (#3019), where and what the members became (the first 60).</summary>
        public readonly List<string> TooLargeAt = new();
        public readonly Dictionary<string, int> Why = new();
        /// <summary>Why merged cores were taken back, their nodes laid apart (#2934).</summary>
        public readonly Dictionary<string, int> ApartWhy = new();
        /// <summary>Pairs joined for a tram between them (#1161), where (the first few).</summary>
        public readonly List<Vec2> ForTramsAt = new();
        /// <summary>The divided roads' arriving halves outside their core (#3412).</summary>
        public readonly HalfStats Halves = new();

        public void Add(MergeStats o)
        {
            Halves.Add(o.Halves);
            (Merged, Members, HeldApart, Rings) = (Merged + o.Merged, Members + o.Members, HeldApart + o.HeldApart, Rings + o.Rings);
            (ByMembers, Regrown, ForTrams, Apart) = (ByMembers + o.ByMembers, Regrown + o.Regrown, ForTrams + o.ForTrams, Apart + o.Apart);
            (Plannings, CoresPlanned, CoresReused, TooLarge) = (Plannings + o.Plannings, CoresPlanned + o.CoresPlanned, CoresReused + o.CoresReused, TooLarge + o.TooLarge);
            TooLargeAt.AddRange(o.TooLargeAt.Take(Math.Max(0, 60 - TooLargeAt.Count)));
            foreach (var (k, n) in o.Why) Why[k] = Why.GetValueOrDefault(k) + n;
            foreach (var (k, n) in o.ApartWhy) ApartWhy[k] = ApartWhy.GetValueOrDefault(k) + n;
            ForTramsAt.AddRange(o.ForTramsAt.Take(Math.Max(0, 30 - ForTramsAt.Count)));
        }

        public string Summary() =>
            $"    merged cores (#818 phase 5c): {Merged:N0} of {Members:N0} junctions ({ByMembers:N0} laid member by member, #854; grown again {Regrown:N0} times where a merged core reached another junction; {HeldApart:N0} overlapping ones laid apart, held at half the street between); tight roundabouts laid whole {Rings:N0} (#854); pairs joined for a tram between them {ForTrams:N0} (#1161{(ForTramsAt.Count > 0 ? ": " + string.Join(" ", ForTramsAt.Select(v => FormattableString.Invariant($"{v.X:F0},{v.Y:F0}"))) : "")})"
            + (Apart > 0 ? $"; taken back, their nodes laid apart {Apart:N0} (#2934: {string.Join(", ", ApartWhy.OrderBy(w => w.Key).Select(w => $"{w.Key} {w.Value:N0}"))})" : "")
            + $"; blocks planned {Plannings:N0} times{(CoresReused > 0 ? $", {CoresPlanned:N0} cores laid and {CoresReused:N0} taken as laid before (#2980)" : "")}"
            + (Why.Count > 0 ? $"; not merged: {string.Join(", ", Why.OrderBy(w => w.Key).Select(w => $"{w.Key} {w.Value:N0}"))}" : "")
            + (TooLarge > 0 ? $"; refused for paving far more than their members {TooLarge:N0} (#3019: {string.Join("; ", TooLargeAt)})" : "")
            + "; " + Halves.Format();
    }
}
