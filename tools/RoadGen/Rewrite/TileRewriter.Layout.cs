namespace UnitSport.Tools.RoadGen.Rewrite;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Import;
using UnitSport.Tools.RoadGen.Junctions;
using UnitSport.Tools.RoadGen.Layout;
using UnitSport.Tools.RoadGen.Network;

/// <summary>
/// The junction planner (#818, <c>docs/plans/junction-layout.md</c>), step 1: each arm's mouth section from the data
/// (<see cref="NeedsOf"/>) on its street's normal section, the facing through lanes lined up across the junction, the
/// room measured beside each arm and the section shrunk to it. What it plans is written by <c>TileRewriter.LayoutWrite</c>
/// and <c>TileRewriter.ExteriorWrite</c>; it is the only junction layout (#2934: the pocket layout is gone).
/// </summary>
public static partial class TileRewriter
{
    /// <summary>Print the plan of the junction nearest this LV95 point (<c>--debug-junction E,N</c>), within 30 m.</summary>
    public static (double E, double N)? DebugJunction;

    /// <summary>Every single-node core failing a check (kerb outside its mouth, connector outside, outline crossing itself) described here (<c>--junction-failures FILE</c>).</summary>
    public static string? JunctionFailures;

    /// <summary>Every core written listed here, one line each (<c>--junction-list FILE</c>, for a review): LV95 centre, arms, lights, pockets, merged nodes.</summary>
    public static string? JunctionList;

    /// <summary>With <see cref="DebugJunction"/>, its plan drawn here as an SVG (<c>--junction-svg FILE</c>).</summary>
    public static string? JunctionSvg;

    /// <summary>The room beside an arm is measured this far out from its axis at most (m), every <see cref="TurnStation"/>.</summary>
    private const double RoomReach = 20, RoomStep = 0.25;

    /// <summary>The other side's share of a split lead-in, tried in turn (#700): half, a quarter, none.</summary>
    private static readonly double[] SplitShares = [0.5, 0.25];

    private static List<JunctionPlan> PlanLayouts(PriorityResult priority, RoadGenResult result,
        Dictionary<int, (RoadSegment Segment, TileId Tile, RoadSegment Painted)> segmentOf, Dictionary<TileId, List<RoadSegment>> output,
        HashSet<TileId> block, HashSet<TileId> wanted, HashSet<int> near, IGround? grids, Footprints buildings,
        Func<int, LinkEnd, bool, RoadSide> streetSide, OsmOverlayReader? overlay, Restrictions? restrictions, Action<string>? log,
        CrossingNodes? crossings = null, IReadOnlyDictionary<int, JunctionPlan>? alone = null,
        Func<int, LinkEnd, bool, double, RoadSide>? streetSideAlong = null, IReadOnlySet<int>? capped = null, PlanReuse? reuse = null)
    {
        var net = result.Network;
        // a merged junction's members are all lit where it is (#818 phase 5c)
        var signalNodes = priority.Plans.Where(p => p.Plan.Kind == PriorityPlanner.Kind.Signal)
            .SelectMany(p => p.Junction.Members ?? (IEnumerable<int>)[p.Junction.NodeId]).ToHashSet();
        // the room beside an arm is measured against every line round it (#1660: the block's written lines and the band's, one
        // list in the block's one frame; a real tile's own lines as before)
        var wholeLines = output.Where(kv => BlockFrame.IsWhole(kv.Key)).OrderBy(kv => kv.Key.N).SelectMany(kv => kv.Value).ToList();
        var indexes = new Dictionary<TileId, EmbankmentPlanner.LineIndex>();
        List<RoadSegment> ListOf(TileId t) => BlockFrame.IsWhole(t) ? wholeLines : output[t];
        EmbankmentPlanner.LineIndex Lines(TileId t) =>
            indexes.TryGetValue(BlockFrame.IsWhole(t) ? BlockFrame.Lines : t, out var l) ? l
                : indexes[BlockFrame.IsWhole(t) ? BlockFrame.Lines : t] = new EmbankmentPlanner.LineIndex(ListOf(t));
        var scratchLanes = new LaneStats();
        var plans = new List<JunctionPlan>();
        // today's caps by node: a road joining an arm's street keeps its own (JoinHold)
        var capOf = result.Junctions.GroupBy(j => j.NodeId).ToDictionary(g => g.Key, g => g.First());

        // 1. what the data wants at every mouth of the block
        foreach (var (junction, plan) in priority.Plans)
        {
            var home = Plane.TileAt(junction.Centre.X, junction.Centre.Y);
            // the block's junctions, and those near it (#818: they may reach into it)
            bool beyond = !block.Contains(home) || !wanted.Contains(home);
            if (beyond && !near.Contains(junction.NodeId) || junction.Arms.Count < 3 || plan.Arms.Count != junction.Arms.Count) continue;
            var rules = JunctionRules.Of(plan.Kind);
            bool lights = plan.Kind == PriorityPlanner.Kind.Signal;
            bool bikesByRule = Plane.Rules(home).BikesByRule;   // #2505: riders' lanes and boxes by rule, or OSM's alone
            bool atCrossings = Plane.Rules(home).MouthsAtMappedCrossings;   // #2930: the mouth at OSM's marked crossing
            var main = Enumerable.Range(0, plan.Arms.Count).Where(k => plan.Arms[k].Role == PriorityPlanner.Role.Main).ToArray();
            var oldTight = junction.TightCorners.Select(k => (k, (k + 1) % junction.Arms.Count)).ToHashSet();
            var capAnchors = CapAnchors(junction, net);
            double oldSteepest = 0;
            foreach (var p in capAnchors)
                foreach (var q in capAnchors)
                    if (p.At.DistanceTo(q.At) > 1) oldSteepest = Math.Max(oldSteepest, Math.Abs(p.Height - q.Height) / p.At.DistanceTo(q.At));
            // every car arm a service road in OSM: a paved apron (#854)
            bool apron = overlay is not null && plan.Arms.Where(x => InfoOf(net.Links[x.LinkId]) is { } i && PriorityPlanner.IsCarRoad(i.Class))
                .Select(x => ApproachHighway(overlay, net.Links[x.LinkId], x.End)).ToList() is { Count: > 0 } kinds && kinds.All(k => k == "service");
            var jp = new JunctionPlan
            {
                Node = junction.NodeId, Merged = junction.Members is null ? null : junction, Centre = junction.Centre, Lights = lights, Beyond = beyond, SlabGuards = Plane.Rules(home).SlabGuards, MainArms = main, CentreLineThrough = plan.CentreLine is not null,
                Local = plan.Kind == PriorityPlanner.Kind.RightBeforeLeft || apron, Apron = apron,
                EdgeGuides = plan.Guides.Count > 0, HighSpeed = plan.Kind == PriorityPlanner.Kind.HighSpeed, OldOutline = junction.Boundary.ToList(), OldArea = junction.Area, OldTight = oldTight, OldSteepest = oldSteepest,
            };
            var armsHere = ArmsOf(junction, net);
            bool layout = plan.Kind is PriorityPlanner.Kind.Main or PriorityPlanner.Kind.Signal;
            for (int i = 0; i < junction.Arms.Count; i++)
            {
                var arm = plan.Arms[i];
                if (InfoOf(net.Links[arm.LinkId]) is not { } info || !PriorityPlanner.IsCarRoad(info.Class)) continue;
                if (!segmentOf.TryGetValue(arm.LinkId, out var so)) continue;
                bool atEnd = arm.End == LinkEnd.End;
                var normal = Section.Normal(ArmAttributes(so, arm.LinkId, arm.End, streetSide), so.Segment.Width, atEnd);
                var need = layout ? NeedsOf(junction, plan, i, rules, net, signalNodes, segmentOf, streetSide, overlay, restrictions, scratchLanes) : null;
                var can = CanOf(armsHere, i);
                var banned = need?.Banned ?? restrictions?.Banned(junction, i, net, scratchLanes) ?? SignalMoves.None;
                ArmWants wants;
                // a one-way or divided carriageway at the lights takes no pocket (TurnLaneRoad), but where the place's rules run
                // shared arrows (#2246, Ontario) OSM's turn:lanes still say what its own lanes do: a BRT road's left-only lane
                // beside its centre bus lane (Highbury Avenue), a divided arterial's left lanes for its protected arrows
                var ownData = need is null && lights && arm.Approach && Plane.Rules(Plane.TileAt(junction.Centre.X, junction.Centre.Y)).Timing.SharedArrows
                    && !Internal(net.Links[arm.LinkId], junction, signalNodes)
                    ? WishedLanes(overlay, net.Links[arm.LinkId], arm.End, can & ~banned) : null;
                if (ownData is { } own)
                {
                    var lanes = DataLanes.OwnFolded(own, CarLanesIn(so.Segment, atEnd), can & ~banned);
                    wants = new ArmWants(lights, can, banned, [], lanes, [], BikeBetween: false, LeftTurnBikeLane: false, FromData: true);
                }
                else if (need?.Wished is { } wished)
                {
                    // OSM's turn:lanes are the truth (the user): its lanes beyond the carriageway's are the pockets, at any speed
                    var data = DataLanes.Of(wished, need.OwnLanes, can & ~banned);
                    wants = new ArmWants(lights, can, banned, data.Left, data.Own, data.Right, need.BikeBetween, LeftTurnBikeLane: false, FromData: true);
                }
                else
                {
                    // from the rules: a left pocket where it is wanted and its through lane has an exit that takes turn lanes; a
                    // right pocket where the approach is fast enough (PocketRules)
                    bool leftPocket = need is { WantLeft: true, Exit: >= 0 } && TurnLaneRoad(net.Links[plan.Arms[need.Exit].LinkId]);
                    wants = new ArmWants(lights, can, banned, leftPocket ? [SignalMoves.Left] : [], need?.Inferred,
                        need?.WantRight == true ? [SignalMoves.Right] : [], need?.BikeBetween ?? false, LeftTurnBikeLane: false);
                }
                // (#2934) a bridge's or a tunnel's deck is as wide as it is: its street's own lanes at the mouth, no transition on it
                bool deck = (so.Segment.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) != 0;
                if (deck) wants = wants.OwnLanesOnly();
                var wantedSection = MouthPlanner.Wanted(normal, wants);
                if (deck) wantedSection = MouthPlanner.OnStreet(normal, wantedSection);
                var streetOn = StreetOn(net, arm.LinkId, atEnd).Links.TakeWhile(x => segmentOf.ContainsKey(x.Link)).ToList();
                // (#2930) the street beyond a merged median's own link, as its section arrives here
                Section? beyondSection = null;
                if (streetOn.Count > 0 && normal.Strips.Any(x => x.Kind == StripKind.Island && x.InCarriageway)
                    && segmentOf.TryGetValue(streetOn[0].Link, out var next))
                    beyondSection = Section.Normal(ArmAttributes(next, streetOn[0].Link, streetOn[0].AtEnd ? LinkEnd.End : LinkEnd.Start, streetSide),
                        next.Segment.Width, streetOn[0].AtEnd);
                jp.Arms.Add(new ArmPlan
                {
                    KeepsStreet = deck,
                    Arm = i, LinkId = arm.LinkId, EdgeLines = Meshing.PaintEmitter.OneWayEdgeLines(so.Segment), AtEnd = atEnd, Heading = junction.Arms[i].OutwardHeading, Normal = normal, Wants = wants,
                    Wanted = wantedSection, Mouth = wantedSection, Length = SegmentLength(so.Segment), StreetLength = SegmentLength(so.Segment), Exit = need?.Exit ?? -1,
                    Major = info.Class <= RoadClass.Major, Axis = AxisOf(net.Links[arm.LinkId], atEnd), OldTrim = junction.Arms[i].Trim,
                    Reach = Math.Min(ReachOf(net, net.Links[arm.LinkId], atEnd, out bool inner), JoinHold(net, AxisOf(net.Links[arm.LinkId], atEnd), arm.LinkId, atEnd, capOf)),
                    // (none on a street inside the lights or to a junction under 30 m: their ends draw no crosswalk of their own)
                    CrossingHold = inner || Internal(net.Links[arm.LinkId], junction, signalNodes) ? double.MaxValue : CrossingHold(junction, i, net, crossings, atCrossings),
                    Internal = inner, StreetOn = streetOn, Beyond = beyondSection,
                    InsideLights = Internal(net.Links[arm.LinkId], junction, signalNodes),
                    // round a merged core the arms lie in the order of where they leave it, not of their headings (#818 phase 5c)
                    Ring = junction.Members is null ? null : RingOf(junction, junction.Arms[i]),
                });
            }
            // beside a right pocket the through riders' lane runs between it and the through lane (layout b): without lights always;
            // at the lights only where the traffic arriving from the arm the pocket turns into cannot turn left (one-way out,
            // forbidden, no lane shows it), else at the kerb (the user, Oct 13 2026; replaces #351's coin flip); where OSM's
            // bicycle:lanes places it, there (#854). The signal plan follows the layout: a kerbside lane beside a right pocket
            // gets its bike signal there
            // a through bike lane added only where the straight-on exit carries one (a departing bike lane or path) on, or at the
            // lights, where every bike lane ends at an advanced line or in a bike box (the user)
            ArmPlan? Toward(ArmPlan a, SignalMoves turn)
            {
                int k = Enumerable.Range(0, armsHere.Count).FirstOrDefault(k => k != a.Arm && armsHere[k].Out
                    && SignalPlan.Turn(armsHere, a.Arm, k) == turn, -1);
                return jp.Arms.FirstOrDefault(x => x.Arm == k);
            }
            // (#3201) the two legs of one loop: an arm whose street comes back to this junction as another of its arms, or whose
            // street ends at the same node as another's (a drive joining the loop, or a loop with its own far end)
            // (two-way streets only: a divided road's halves meeting again, a slip road, keep their gore)
            var walks = jp.Arms.ToDictionary(a => a.Arm, a => net.Links[a.LinkId].Tag is Source { Segment: var seg }
                && seg.Attributes.OneWay == 0 && (seg.Flags & RoadFlags.Divided) == 0 ? LoopsBackAs(net, junction, a.LinkId, a.AtEnd) : null);
            foreach (var a in jp.Arms)
                if (walks[a.Arm] is { } w
                    && jp.Arms.FirstOrDefault(x => x.Arm != a.Arm && (w.Home ? x.LinkId == w.Link && x.AtEnd == w.AtEnd
                        : walks[x.Arm] is { Home: false } v && v.Node == w.Node && v.Link != w.Link)) is { } partner)
                    a.LoopPartner = partner.Arm;
            // an exit leaving within 30 degrees of the approach's own way out: its twin carriageway, back the way it came
            static bool UTurn(double approachOut, double exitOut) => Math.Abs(Math.IEEERemainder(exitOut - approachOut, 2 * Math.PI)) < Math.PI / 6;
            foreach (var a in jp.Arms)
            {
                foreach (var move in (ReadOnlySpan<SignalMoves>)[SignalMoves.Left, SignalMoves.Through, SignalMoves.Right])
                {
                    var to = Toward(a, move);
                    if (to is not null) a.Toward[move] = to.Arm;
                    // every exit making the move (#1903: the first alone left a second right with no path into it)
                    // (#1929: not a U-turn into the twin carriageway leaving back beside the approach, which a car cannot take;
                    // the first exit of the move stays the move's, as before)
                    var all = jp.Arms.Where(x => x.Arm != a.Arm && x.Arm < armsHere.Count && armsHere[x.Arm].Out
                        && SignalPlan.Turn(armsHere, a.Arm, x.Arm) == move
                        && (to is not null && x.Arm == to.Arm || !UTurn(armsHere[a.Arm].Heading, armsHere[x.Arm].Heading)))
                        .Select(x => x.Arm).ToList();
                    if (all.Count > 0) a.TowardAll[move] = all;
                }
                var straight = Toward(a, SignalMoves.Through);
                bool carriesOn = straight is not null && straight.Normal.CarriesBikesAway;
                bool between = a.Wants.BikeBetween;
                if (a.Wants.RightPocket.Length > 0)
                {
                    var into = Toward(a, SignalMoves.Right);
                    bool leftThere = into is not null && into.Wanted.CarLanes(StripWay.In).Any(l => (l.Strip.Moves & SignalMoves.Left) != 0);
                    between = !lights || !leftThere;
                    // OSM's bicycle:lanes says where it lies: the data wins, as turn:lanes does (the user, #854)
                    if (BikeLaneBetween(overlay, net.Links[a.LinkId], a.AtEnd ? LinkEnd.End : LinkEnd.Start) is { } mapped) between = mapped;
                }
                // one rule for the three bike moves (the user): beside the car lane making the move, where the street it goes into
                // carries riders on, or at the lights (an advanced line or a bike box ends it)
                // no riders on a motorway ramp's end at a lit interchange terminal (#2324: the lights gave the exit a bike lane)
                bool riders = net.Links[a.LinkId].Tag is not Source { Segment.Class: RoadClass.Ramp or RoadClass.Motorway or RoadClass.Expressway };
                // (#2505) where bike lanes are OSM's alone (the profile's BikesByRule off: Ontario, the user's London playtest) the mouth
                // adds none: no through, left-turn or right-turn bike lane; a tagged lane keeps its place beside a right pocket
                bool added = riders && bikesByRule;
                bool Carries(SignalMoves move) => added && (lights || Toward(a, move) is { Normal.CarriesBikesAway: true });
                a.Wants = a.Wants with
                {
                    BikeBetween = between && riders, ThroughBike = added && (carriesOn || lights),
                    LeftTurnBikeLane = Carries(SignalMoves.Left), RightTurnBike = Carries(SignalMoves.Right),
                    ArrowsAlong = lights && !bikesByRule,
                };
                if (a.KeepsStreet) a.Wants = a.Wants.OwnLanesOnly();
                a.Wanted = a.Mouth = a.WantedSection();
            }
            if (jp.Arms.Count >= 3) plans.Add(jp);
        }

        var byEnd = new Dictionary<(int Link, bool AtEnd), ArmPlan>();
        foreach (var jp in plans)
            foreach (var a in jp.Arms) byEnd[(a.LinkId, a.AtEnd)] = a;
        ArmPlan? Far(ArmPlan a) => byEnd.GetValueOrDefault((a.LinkId, !a.AtEnd));
        foreach (var a in plans.SelectMany(p => p.Arms)) a.Keep();
        var planOf0 = plans.SelectMany(p => p.Arms.Select(a => (a, p))).ToDictionary(x => x.a, x => x.p);
        // the arms are planned twice: from today's trims, then from the cores' mouths: a transition has the street between its
        // mouth and the far junction's (lengths, room), mouth first
        for (int pass = 0; pass < 2; pass++)
        {
            if (pass > 0)
                foreach (var a in plans.SelectMany(p => p.Arms))
                {
                    a.Reset();
                    a.Length = Math.Max(0, a.StreetLength - a.MouthShift - (Far(a)?.MouthShift ?? 0));
                }
            // 2. the exits each junction's pockets want (lined up as if there were room everywhere)
            foreach (var jp in plans.Where(p => p.Merged?.Ring is null)) Align(jp, a => a.Wanted);
            // 3. the pockets' lengths, the street shared with the junction at its other end
            foreach (var jp in plans) Lengths(jp, Far);
            // an exit hatch closes over TurnExit with TurnClear to spare, unless the pocket beyond merges with it (#325): else no pocket feeds it
            var mergedInto = plans.SelectMany(p => p.Arms).Where(a => a.MergedWith is not null).Select(a => a.MergedWith!).ToHashSet();
            foreach (var jp in plans)
                foreach (var b in jp.Arms)
                    if (b.Mouth.Strips.Any(x => x.Kind == StripKind.Hatch) && b.Length < TurnExit + TurnClear && !mergedInto.Contains(b)
                        && jp.Arms.FirstOrDefault(f => f.Exit == b.Arm && f.HasLeft && !f.Wants.FromData) is { } feeder)
                    {
                        NoPocket(feeder, PocketRules.Left);
                        feeder.Mouth = feeder.Base;
                        feeder.Steps.Add("7 left pocket: its exit is too short");
                        b.Mouth = MouthPlanner.WithExitHatch(b.Mouth, 0);
                    }
            // 4. the room beside every arm, as far out as its longest transition
            foreach (var jp in plans)
                foreach (var a in jp.Arms)
                {
                    var so = segmentOf[a.LinkId];
                    double reach = Math.Max(TurnExit, a.Sizes.Count > 0 ? a.Sizes.Max(z => z.Max(o => o.Taper * Lanes(z, o) + o.Storage)) : 0);
                    // the street's own sidewalk beside the section where its normal section has none on that side (#1879): the
                    // transition keeps it (#1770), at least SidewalkMin of it, so the carriageway widens only up to it
                    Func<double, bool, double>? keep = null;
                    bool lb = false, rb = false;
                    if (streetSideAlong is not null)
                    {
                        var n = a.Normal;
                        lb = n.Strips.Take(Math.Max(0, n.FirstCarriageway)).Any(x => x.Kind == StripKind.Sidewalk);
                        rb = n.Strips.Skip(n.LastCarriageway + 1).Any(x => x.Kind == StripKind.Sidewalk);
                        var link = a.LinkId;
                        var end = a.AtEnd ? LinkEnd.End : LinkEnd.Start;
                        keep = (d, driverRight) =>
                        {
                            if (driverRight ? rb : lb) return 0;
                            // driving in along the drawing (junction at its end) its right is the drawing's right
                            var side = streetSideAlong(link, end, driverRight == a.AtEnd, d);
                            return Math.Min(side.SidewalkDm / 10.0, MouthPlanner.SidewalkMin);
                        };
                    }
                    double span = Math.Min(reach, a.Length);
                    ArmRoom Measure() => MeasureRoom(so.Segment, so.Tile, ListOf(so.Tile).IndexOf(so.Segment), a.AtEnd, a.MouthShift, span, Lines(so.Tile), grids, buildings, keep);
                    a.Room = reuse?.Room(a.LinkId, a.AtEnd, a.MouthShift, span, lb, rb, Measure) ?? Measure();
                }
            // 5. line the through lanes up and fit each section to its room, trying the pockets' sizes longest first (step 6: a
            // shorter storage before no pocket); then line them up again as they fitted and fit once more. An exit that cannot
            // hold its hatch takes the pocket feeding it (its through lane would jog a lane across the junction; moving the pocket
            // all to the far side would jog the oncoming traffic as much: a share stays at most half), and all again
            int fitted = 0;
            foreach (var jp in plans)
            {
                BuildProgress.Within(pass * plans.Count + fitted++, 2 * plans.Count);
                // (a roundabout's entries are not lined up across it: each meets the ring)
                bool ring = jp.Merged?.Ring is not null;
                for (int round = 0; round < 6; round++)
                {
                    if (!ring) Align(jp, a => a.Base);
                    FitAll(jp, search: true);
                    if (!ring) Align(jp, a => MouthPlanner.Moved(MouthPlanner.WithExitHatch(a.Mouth, 0), a.Split));
                    FitAll(jp, search: false);
                    bool dropped = false;
                    foreach (var b in jp.Arms)
                        if ((b.FitSteps.Contains("does not fit") || b.FitSteps.Contains(MouthPlanner.FeederStep))
                            && jp.Arms.FirstOrDefault(f => f.Exit == b.Arm && !f.Wants.FromData && f.Base.Strips.Any(x => PocketRules.Left.Owns(x.Id))) is { } feeder)
                        {
                            NoPocket(feeder, PocketRules.Left);
                            feeder.Steps.Add("7 left pocket: no room for its exit");
                            dropped = true;
                        }
                    // a fit that gave up an arm's own left pocket: the arm planned again without it (its lanes were narrowed and
                    // moved for the pocket)
                    foreach (var a in jp.Arms)
                        foreach (var rule in PocketRules.All)
                            if (a.FitSteps.Contains(rule.DropStep) && a.Base.Strips.Any(x => rule.Owns(x.Id)))
                            {
                                NoPocket(a, rule);
                                a.Steps.Add(rule.DropStep + ": no room");
                                dropped = true;
                            }
                    if (!dropped) break;
                }
                if (jp.Lights) BikeStops(jp, Plane.Rules(Plane.TileAt(jp.Centre.X, jp.Centre.Y)).BikesByRule);
                // 6. the core between the mouths (step 2): connectors, kerb corners, the outline
                jp.Core = reuse?.Core(jp, alone, () => GuardedCore(jp, alone, buildings.Contains)) ?? GuardedCore(jp, alone, buildings.Contains);
            // its surface on the arms' heights at the mouths
            CorePlanner.Lift(jp.Core, m => MouthHeight(net, jp, m));
            }
            // where each mouth stands against today's trim; the second pass keeps the first's (it planned the transitions from
            // it) and records how far the final core moved it
            foreach (var jp in plans)
                foreach (var m in jp.Core!.Mouths)
                    if (jp.Arms.FirstOrDefault(a => a.Arm == m.Arm) is { } a)
                    {
                        if (pass == 0) a.MouthShift = m.Station - a.OldTrim;
                        else a.MouthDrift = m.Station - a.OldTrim - a.MouthShift;
                    }
            // a street between two junctions held each mouth at half of it: where both need less than all of it, each may take what
            // the other leaves (#854: one side's big turns beside the other's small T), the planning pass after laid with it
            if (pass == 0)
                foreach (var a in plans.SelectMany(p => p.Arms))
                    if (a.Reach < 1e9 && Far(a) is { } f && f.Reach < 1e9 && planOf0.TryGetValue(a, out var pa) && planOf0.TryGetValue(f, out var pf)
                        && pa.Core!.Needs.TryGetValue(a.Arm, out double na) && pf.Core!.Needs.TryGetValue(f.Arm, out double nf))
                    {
                        double street = a.Reach * 2;
                        if (na + nf + StreetSpare <= street) a.Reach = Math.Max(a.Reach, street - nf - StreetSpare * 0.5);
                    }
            // (#3298) a street running on past nodes that only continue it, to a junction at its end, leaves both mouths unbounded
            // (as above, it is no street between two junction nodes). Only where the two cores as main lays them lie over one
            // another in plan and stand 10 cm or more apart there does each take at most half of it: what does not collide does
            // not change (Sarnia Rd x Castlegrove's two Ts, 68 cm apart over 1.6 m). Never inside one merged core or one set of
            // lights (Southdale Rd W x Wharncliffe Rd S: its member nodes' 11 m streets halved tore the core)
            if (pass == 0)
                foreach (var a in plans.SelectMany(p => p.Arms))
                    if (a.Reach >= 1e9 && a.StreetOn.Count > 0 && byEnd.GetValueOrDefault((a.StreetOn[^1].Link, !a.StreetOn[^1].AtEnd)) is { } f
                        && planOf0.TryGetValue(a, out var pa) && planOf0.TryGetValue(f, out var pf)
                        && !ReferenceEquals(pa, pf) && !a.InsideLights && !f.InsideLights
                        && CoresApart(net, pa, pf) is var (gap, over) && gap >= CoresApartAtMost)
                    {
                        double street = AlongLength(net.Links[a.LinkId]) + a.StreetOn.Sum(x => AlongLength(net.Links[x.Link]));
                        a.Reach = street * 0.5;
                        var c = net.Links[a.LinkId].Centreline;
                        var at = a.AtEnd ? c[^1] : c[0];
                        StreetsShared[((long)Math.Round(at.X * 10), (long)Math.Round(at.Y * 10))] = (street, gap, over);
                    }
        }
        double? FinalMouth(ArmPlan x) => planOf0.TryGetValue(x, out var px) ? px.Core?.Mouths.FirstOrDefault(m => m.Arm == x.Arm)?.Station : null;
        // 7. each arm's transition from its mouth out (step 4), one for both ends where the street between is too short for two;
        // the street runs on past nodes where only two car roads meet
        foreach (var a in plans.SelectMany(p => p.Arms))
        {
            double on = 0;
            foreach (var (link, _) in a.StreetOn)
                on += net.Links[link].Alignment is { IsEmpty: false } al ? al.Length : PolylineLength(net.Links[link].Centreline);
            a.FarArm = a.StreetOn.Count > 0 ? byEnd.GetValueOrDefault((a.StreetOn[^1].Link, !a.StreetOn[^1].AtEnd)) : Far(a);
            // (#2998) the street between the final mouths, as the writer trims it to them: from the links' own length and each
            // core's mouth station, not today's trims (where they overlap, the roads stage's piece is not what lies between them:
            // London link 1614 was planned 20.80 m, its mouths 13.65 m apart), nor the second pass's mouths (the final core moves
            // them: a street of 24 m between two lit crossroads was planned 3.92 m, written over 1.10 m)
            double length = (net.Links[a.LinkId].Alignment is { IsEmpty: false } own ? own.Length : PolylineLength(net.Links[a.LinkId].Centreline)) + on;
            a.TransitionRoom = FinalMouth(a) is { } mouthHere && a.FarArm is { } farArm && FinalMouth(farArm) is { } mouthThere
                ? Math.Max(0, length - mouthHere - mouthThere)
                : Math.Max(0, a.Length + on - (a.StreetOn.Count > 0 ? a.FarArm?.MouthShift ?? 0 : 0) - a.MouthDrift - (a.FarArm?.MouthDrift ?? 0));
        }
        TransitionPlanner.PlanAll(plans);
        if (capped is not null)
            foreach (var jp in plans.Where(p => capped.Contains(p.Node)))
            {
                CapWithoutTransitions(jp, capOf[jp.Node], () => GuardedCore(jp, null, buildings.Contains).Connectors);
                CorePlanner.Lift(jp.Core!, m => MouthHeight(net, jp, m));
            }
        var planOf = plans.SelectMany(p => p.Arms.Select(a => (a, p))).ToDictionary(x => x.a, x => x.p);
        // 8. each arm's exterior (phase 4): its stack of bars from the mouth out
        var signalJunctions = priority.Plans.Where(p => p.Plan.Kind == PriorityPlanner.Kind.Signal).ToDictionary(p => p.Junction.NodeId, p => p.Junction);
        var priorityOf = priority.Plans.ToDictionary(p => p.Junction.NodeId);
        foreach (var jp in plans)
        {
            if (jp.Core is null || !priorityOf.TryGetValue(jp.Node, out var pp)) continue;
            var (junction, plan) = pp;
            bool mapped = jp.Lights && CrossingsMapped(junction, net, signalNodes, signalJunctions, crossings);
            jp.Exterior.Clear();
            // (#2991: a transition or an exterior that cannot be built ends in this junction not written, which the next round caps
            // without transitions or lays apart, as a core that throws does; never in the whole run stopped)
            try
            {
            if (ExteriorFaultForTests.Value?.Invoke(jp) == true) throw new InvalidOperationException("a fault a test asked for (#2991)");
            foreach (var a in jp.Arms)
                if (a.Transition?.FirstInvalid() is { } bad)
                    throw new InvalidOperationException(FormattableString.Invariant($"arm {a.Arm}'s transition: {bad.Why} at {bad.S:F2} m"));
            foreach (var a in jp.Arms)
            {
                double mouth = jp.Core.Mouths.FirstOrDefault(m => m.Arm == a.Arm)?.Station ?? a.OldTrim;
                // OSM's crossing node is the crosswalk's middle; one within a few metres of the mouth goes right outside it
                double? osm = crossings?.OnArm(junction, a.Arm, net) is { } d ? d + junction.Arms[a.Arm].Trim - mouth - ExteriorPlanner.CrosswalkDepth * 0.5 : null;
                if (osm is < ExteriorPlanner.CrosswalkFromMouth + 4) osm = ExteriorPlanner.CrosswalkFromMouth;
                // (#2930) a mouth held at its crossing and the crossing this arm draws must agree
                if (!jp.Beyond && jp.Core.HeldAtCrossing.Contains(a.Arm) && osm is not ExteriorPlanner.CrosswalkFromMouth) Interlocked.Increment(ref ClaimsMoved);
                bool sidewalk = a.Normal.Strips.Any(x => x.Kind == StripKind.Sidewalk);
                // none on a street inside the lights (#348): its ends are the junction's own
                double? at = a.InsideLights ? null : osm ?? (jp.Lights && !mapped && sidewalk && JunctionRules.Lights.Has(JunctionRule.CrosswalkOnSidewalkArms) ? ExteriorPlanner.CrosswalkFromMouth : null);
                var u = Vec2.FromHeading(a.Heading);
                var signs = plan.Signs.Where(x => x.LinkId == a.LinkId).Select(x => (x.Type, x.Variant, FacesArriving: x.Facing.Dot(u) > 0)).ToList();
                jp.Exterior.Add(ExteriorPlanner.Plan(jp, a, at, yields: jp.Merged?.Ring is null && plan.Teeth.Any(t => t.LinkId == a.LinkId), signs));
            }
            // the guides past the islands it laid (#1000)
            CorePlanner.IslandGuides(jp);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                NotBuilt(jp, e, "its exterior");
            }
        }
        // 9. each transition's paint, its solid stretches and arrows counted from where its arms' traffic stops (the exterior)
        double StopOf(ArmPlan? a) => a is null ? 0 : planOf[a].Exterior.FirstOrDefault(x => x.Arm == a)?.Bars
            .Where(b => b.Kind is BarKind.StopLine or BarKind.PocketBar or BarKind.GiveWay).Select(b => b.To).DefaultIfEmpty(0).Max() ?? 0;
        foreach (var t in plans.SelectMany(p => p.Arms).Select(a => a.Transition).OfType<Transition>().Distinct())
            try
            {
                t.Markings = TransitionPaint.Of(t, StreetPaint.Of(segmentOf[t.Arm.LinkId].Segment, segmentOf[t.Arm.LinkId].Tile)
                        .WithTracks(ArmAttributes(segmentOf[t.Arm.LinkId], t.Arm.LinkId, t.Arm.AtEnd ? LinkEnd.End : LinkEnd.Start, streetSide), t.Arm.AtEnd),
                    planOf[t.Arm].Lights,
                    t.Far is { } f && planOf[f].Lights, StopOf(t.Arm), StopOf(t.Far));
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // (#2991: both its ends' junctions, which share it)
                NotBuilt(planOf[t.Arm], e, "its transition's paint");
                if (t.Far is { } far && planOf.TryGetValue(far, out var there) && there != planOf[t.Arm]) NotBuilt(there, e, "its transition's paint");
            }
        if (JunctionFailures is { } failures)
            File.AppendAllText(failures, string.Concat(plans.Where(jp => !jp.Beyond && jp.Core is { } c && !jp.CoresOverlap
                && (c.KerbsNotTangent > 0 || c.ConnectorsOutside > 0 || !c.Simple)).Select(jp => jp.Describe() + "\n")));
        if (DebugJunction is { } at0 && plans.Where(jp => !jp.Beyond && jp.Lights).MinBy(jp => Math.Abs(at0.E - jp.Centre.X) + Math.Abs(at0.N - jp.Centre.Y)) is { } nearest
            && Math.Abs(at0.E - nearest.Centre.X) + Math.Abs(at0.N - nearest.Centre.Y) > 40)
            Console.WriteLine(FormattableString.Invariant($"debug junction {at0.E:F1},{at0.N:F1}: none within 30 m, the nearest lit one at {nearest.Centre.X:F1},{nearest.Centre.Y:F1}"));
        if (DebugJunction is { } dbg)
            foreach (var jp in plans.Where(jp => !jp.Beyond && Math.Abs(dbg.E - jp.Centre.X) < 30 && Math.Abs(dbg.N - jp.Centre.Y) < 30))
            {
                Console.WriteLine(jp.Describe());   // the console, past a caller's filtered log (#2930: the network stage's)
                if (JunctionSvg is { } svg)
                    File.WriteAllText(svg, PlanSvg.Draw(jp, FormattableString.Invariant($"junction plan at LV95 {jp.Centre.X:F0},{jp.Centre.Y:F0}{(jp.Lights ? ", lights" : "")} (#818)")));
            }
        return plans;
    }

    /// <summary>Mouths counted by <see cref="MouthHeight"/> that stood past their arm's own line and took the street beyond (#3298).</summary>
    public static int MouthsPastTheirLink => MouthsMoved.Count;

    /// <summary>
    /// The network stage's lines on <see cref="MouthsMoved"/> (#3298): how many, by how much, the largest <paramref name="top"/>
    /// with their place; none when no mouth changed. With <paramref name="tsv"/>, every one of them in that file (E, N, delta in m).
    /// </summary>
    public static IEnumerable<string> MouthHeightReport(int top = 10, string? tsv = null)
    {
        if (!StreetsShared.IsEmpty)
        {
            var sh = StreetsShared.OrderByDescending(kv => kv.Value.Gap).ToList();
            yield return FormattableString.Invariant(
                $"    streets shared (#3298): {sh.Count:N0} arms whose street runs on to a junction past nodes that only continue it, held at half of it where the two cores lay over one another 10 cm or more apart");
            foreach (var kv in sh.Take(top))
                yield return FormattableString.Invariant($"      {kv.Value.Gap * 100:F0} cm apart over {kv.Value.Over:F1} m2, street {kv.Value.Street:F1} m, at LV95 {kv.Key.E / 10.0:F1},{kv.Key.N / 10.0:F1}");
        }
        if (MouthsMoved.IsEmpty) yield break;
        var d = MouthsMoved.Select(kv => (kv.Key, Abs: Math.Abs(kv.Value), kv.Value)).OrderByDescending(x => x.Abs).ToList();
        yield return FormattableString.Invariant(
            $"    mouth heights (#3298): {d.Count:N0} mouths read another height than their own line's, from the street beyond; changed under 3 cm {d.Count(x => x.Abs < 0.03)}, 3-10 cm {d.Count(x => x.Abs is >= 0.03 and < 0.10)}, 10-20 cm {d.Count(x => x.Abs is >= 0.10 and < 0.20)}, 20-40 cm {d.Count(x => x.Abs is >= 0.20 and < 0.40)}, 40 cm or more {d.Count(x => x.Abs >= 0.40)}");
        foreach (var x in d.Take(top))
            yield return FormattableString.Invariant($"      {x.Value * 100:+0;-0} cm at LV95 {x.Key.E / 10.0:F1},{x.Key.N / 10.0:F1}");
        if (tsv != null)
            File.WriteAllLines(tsv, d.Select(x => FormattableString.Invariant($"{x.Key.E / 10.0:F1}\t{x.Key.N / 10.0:F1}\t{x.Value:F3}")));
    }

    /// <summary>
    /// Each mouth whose height changed (#3298), by where it stands (LV95, decimetres): its height now (the street beyond, or the
    /// height shared with the mouth across a short street) less the one its own line gave it before, m. Printed by the network stage, the largest ten with their place.
    /// </summary>
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<(long E, long N), double> MouthsMoved = new();

    /// <summary>Each arm held at half its street because its core and the far one lay over one another apart in height (#3298), by
    /// where the arm leaves its node (LV95, decimetres): the street's length (m), the largest gap (m) and the overlap (m2).</summary>
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<(long E, long N), (double Street, double Gap, double Over)> StreetsShared = new();

    /// <summary>How far apart in height two cores may lie where they overlap in plan before their street is shared (#3298), m.</summary>
    private const double CoresApartAtMost = 0.10;

    /// <summary>
    /// Two pass-0 cores against one another (#3298): the largest height gap where their outlines overlap in plan (m) and how much
    /// overlaps (m2), on a 0.5 m grid, each surface as main lifts it (its mouths on their own arm's line). (0, 0) where they do not overlap.
    /// </summary>
    private static (double Gap, double Over) CoresApart(RoadNetwork net, JunctionPlan pa, JunctionPlan pf)
    {
        var ca = pa.Core!; var cf = pf.Core!;
        if (ca.Outline.Count < 3 || cf.Outline.Count < 3) return (0, 0);
        double x0 = Math.Max(ca.Outline.Min(p => p.X), cf.Outline.Min(p => p.X)), x1 = Math.Min(ca.Outline.Max(p => p.X), cf.Outline.Max(p => p.X));
        double y0 = Math.Max(ca.Outline.Min(p => p.Y), cf.Outline.Min(p => p.Y)), y1 = Math.Min(ca.Outline.Max(p => p.Y), cf.Outline.Max(p => p.Y));
        if (x0 >= x1 || y0 >= y1) return (0, 0);
        var ha = Anchors(pa); var hf = Anchors(pf);
        double gap = 0; int n = 0;
        const double step = 0.5;
        for (double x = x0 + step * 0.5; x < x1; x += step)
            for (double y = y0 + step * 0.5; y < y1; y += step)
            {
                var q = new Vec2(x, y);
                if (!Inside(ca.Outline, q) || !Inside(cf.Outline, q)) continue;
                n++;
                gap = Math.Max(gap, Math.Abs(CorePlanner.HeightAt(ha, q) - CorePlanner.HeightAt(hf, q)));
            }
        return (gap, n * step * step);

        List<(Vec2 Left, Vec2 Right, double Height)> Anchors(JunctionPlan jp) => jp.Core!.Mouths.Select(m =>
        {
            var mid = (m.Left + m.Right) * 0.5;
            double h = net.Links[jp.Arms.First(a => a.Arm == m.Arm).LinkId].Tag is Source s ? s.SampleHeight(mid) : 0;
            return (m.Left, m.Right, h);
        }).ToList();
    }

    private static double AlongLength(RoadLink link) => link.Alignment is { IsEmpty: false } al ? al.Length : PolylineLength(link.Centreline);

    /// <summary>
    /// A core mouth's height (#3298): the street's original line where the mouth stands. A mouth can stand past its arm's own
    /// link (a link of a few metres to a node that only continues the street, the mouth 18 m out): the height then comes from
    /// the link beyond that the mouth stands on, followed through such nodes, not the arm's line clamped at its end. Two
    /// junctions whose mouths meet on one short street so take one height there (Sarnia Rd x Castlegrove: 52 cm apart).
    /// </summary>
    private static double MouthHeight(RoadNetwork net, JunctionPlan jp, CoreMouth m)
    {
        var arm = jp.Arms.First(a => a.Arm == m.Arm);
        var link = net.Links[arm.LinkId];
        if (link.Tag is not Source own) return 0;
        var mid = (m.Left + m.Right) * 0.5;
        Source best = own;
        double bestOff = Off(own, mid);
        string stop = "";
        if (bestOff > PastOwnLine)
        {
            // the street on from the arm's far end, through nodes that only continue it, as far as the mouth can reach
            var at = link; int node = link.StartNode == jp.Node ? link.EndNode : link.StartNode;
            for (double walked = Length(link); walked < m.Station + PastOwnLine && node >= 0; )
            {
                var n = net.Nodes[node];
                if (n.Degree != 2 || n.Layer != link.Layer) { stop = $"node {node} degree {n.Degree} layer {n.Layer}"; break; }   // a real junction (or a level change) ends the street
                var nextId = n.Approaches[0].LinkId == at.Id ? n.Approaches[1].LinkId : n.Approaches[0].LinkId;
                if (nextId == at.Id) { stop = $"node {node} loops"; break; }
                at = net.Links[nextId];
                // the same carriageway on: one-way or not as the arm. Not its class: through a node that only continues it the
                // asphalt is one, and a class can change there with the lane count (Sarnia Rd: Major on, Road beyond); the
                // rewrite has no street names for OSM rows
                if (at.Tag is not Source s || (s.Segment.Attributes.OneWay != 0) != (own.Segment.Attributes.OneWay != 0))
                {
                    stop = at.Tag is Source t ? $"link {at.Id} one-way {t.Segment.Attributes.OneWay} against {own.Segment.Attributes.OneWay}" : $"link {at.Id} has no source";
                    break;
                }
                // only a line the mouth stands on: not one beside it (Dundas St x Edmonton St, a knot of short links: one 2 m off)
                if (Off(s, mid) is var off && off <= PastOwnLine && off < bestOff - PastOwnLine) { best = s; bestOff = off; }
                walked += Length(at);
                node = at.StartNode == node ? at.EndNode : at.StartNode;
            }
        }
        double h = best.SampleHeight(mid);
        if (!ReferenceEquals(best, own))
            MouthsMoved[((long)Math.Round(mid.X * 10), (long)Math.Round(mid.Y * 10))] = h - own.SampleHeight(mid);
        if (DebugJunction is { } dj && Math.Abs(dj.E - jp.Centre.X) < 30 && Math.Abs(dj.N - jp.Centre.Y) < 30)
            Console.WriteLine(FormattableString.Invariant(
                $"  mouth height (#3298) node {jp.Node} arm {m.Arm} link {link.Id} ({link.StartNode}->{link.EndNode}, {Length(link):F1} m): mouth {m.Station:F1} m out at {mid.X:F1},{mid.Y:F1}, its own line {Off(own, mid):F1} m off (h {own.SampleHeight(mid):F2}){(ReferenceEquals(best, own) ? "" : $", the street beyond {bestOff:F1} m off")}{(stop.Length > 0 ? $", walk stopped: {stop}" : "")} -> h {h:F2}"));
        return h;

        static double Length(RoadLink l)
        {
            double sum = 0;
            for (int k = 1; k < l.Centreline.Count; k++) sum += l.Centreline[k].DistanceTo(l.Centreline[k - 1]);
            return sum;
        }
        static double Off(Source s, Vec2 p)
        {
            double off = s.Plan.Length == 1 ? s.Plan[0].DistanceTo(p) : double.MaxValue;
            for (int k = 1; k < s.Plan.Length; k++)
            {
                var ab = s.Plan[k] - s.Plan[k - 1];
                double t = ab.LengthSquared < 1e-12 ? 0 : Math.Clamp((p - s.Plan[k - 1]).Dot(ab) / ab.LengthSquared, 0, 1);
                off = Math.Min(off, (s.Plan[k - 1] + ab * t).DistanceTo(p));
            }
            return off;
        }
    }

    /// <summary>How far a mouth may stand off its arm's own line before the street beyond is asked (#3298), m.</summary>
    private const double PastOwnLine = 1.0;

    /// <summary>
    /// A junction whose transition cannot be written (#2934): today's cap written by the planner, every arm on its street's own
    /// section with no transition, the moves between those lanes. A junction it shared one with has its own, planned alone.
    /// </summary>
    /// <param name="moves">The junction's connectors, asked for once its arms are back on their streets.</param>
    public static void CapWithoutTransitions(JunctionPlan jp, Junction today, Func<IReadOnlyList<Connector>> moves)
    {
        var shared = new List<(ArmPlan Here, ArmPlan There)>();
        foreach (var a in jp.Arms)
        {
            if (a.Transition is not { } t) continue;
            if ((t.Arm == a ? t.Far : t.Arm) is { } there && !jp.Arms.Contains(there)) shared.Add((a, there));
            a.GiveUpTransition();
        }
        double Mouth(ArmPlan a) => jp.Core?.Mouths.FirstOrDefault(m => m.Arm == a.Arm)?.Station ?? a.OldTrim;
        var before = shared.Select(s => Mouth(s.Here)).ToList();
        jp.Core = CorePlanner.CapOf(jp, today, moves());
        // (the street between is as much shorter as the cap reaches further out along it than the core did)
        for (int k = 0; k < shared.Count; k++)
            TransitionPlanner.PlanAlone(shared[k].There, Math.Max(0, shared[k].There.TransitionRoom - Math.Max(0, Mouth(shared[k].Here) - before[k])));
    }

    /// <summary>Junction plans that threw on degenerate geometry and fell back (#1427); logged in the stage's summary.</summary>
    private static int _plannerFailures;

    /// <summary>Of them, junctions whose transition, exterior or transition paint threw (#2991): not written, so capped or laid apart.</summary>
    private static int _notBuilt;

    /// <summary>
    /// Tests only (#2991): true for a junction whose exterior is to throw, as one that cannot be built does. Flows with the run
    /// that sets it (an async local), so tests side by side never see each other's.
    /// </summary>
    public static readonly AsyncLocal<Func<JunctionPlan, bool>?> ExteriorFaultForTests = new();

    /// <summary>
    /// Junctions still not written once <see cref="PlanAndMerge"/> has tried all it can (a capped one whose exterior throws again,
    /// #2991): this run's count, and since the process started the count and the first places (LV95 or the region's metres).
    /// Their place keeps the roads stage's cap with the streets up to it, plainly painted, as a junction the planner plans none for.
    /// </summary>
    public static (int Count, IReadOnlyList<Vec2> At) StillNotWrittenAll
    {
        get { lock (_stillLock) return (_stillNotWrittenAll, _stillAt.ToList()); }
    }
    private static int _stillNotWritten, _stillNotWrittenAll;
    private static readonly List<Vec2> _stillAt = new();
    private static readonly object _stillLock = new();

    private static void StillNotWritten(Vec2 at)
    {
        Interlocked.Increment(ref _stillNotWritten);
        lock (_stillLock)
        {
            _stillNotWrittenAll++;
            if (_stillAt.Count < 10) _stillAt.Add(at);
        }
    }

    /// <summary>Plans that threw and fell back since the process started, and of them those not built (#2991); for stages that run many blocks.</summary>
    public static (int Threw, int NotBuilt) PlannerFailuresAll => (_plannerFailuresAll, _notBuiltAll);
    private static int _plannerFailuresAll, _notBuiltAll;

    /// <summary>
    /// A junction whose transition, exterior or transition paint threw (#2991): warned of with its place and the message, its
    /// exterior dropped, and settled as not written, so that <see cref="PlanAndMerge"/> plans it again as today's cap without
    /// transitions (one node) or lays it apart (merged); the run goes on.
    /// </summary>
    private static void NotBuilt(JunctionPlan jp, Exception e, string what)
    {
        if (jp.Settled && jp.NotWritten is { } already && already.StartsWith("the planner threw building", StringComparison.Ordinal)) return;
        Interlocked.Increment(ref _notBuilt);
        Interlocked.Increment(ref _notBuiltAll);
        WarnJunction(jp, e, $"not writing it ({what} threw, #2991): capped without transitions or laid apart next");
        if (Environment.GetEnvironmentVariable("NOTBUILTDBG") is not null)
            Console.Error.WriteLine(string.Join("\n", jp.Arms.Select(a => a.Transition?.Describe()).OfType<string>().Distinct()) + "\n" + jp.Describe());
        jp.Exterior.Clear();
        jp.Settled = true;
        jp.NotWritten = "the planner threw building " + what;
    }

    private static void WarnJunction(JunctionPlan jp, Exception e, string fellBackTo)
    {
        Interlocked.Increment(ref _plannerFailures);
        Interlocked.Increment(ref _plannerFailuresAll);
        Console.Error.WriteLine(FormattableString.Invariant(
            $"  [WARN] junction planner: {e.GetType().Name}: {e.Message} at LV95 {jp.Centre.X:F1},{jp.Centre.Y:F1} (tile {Plane.TileAt(jp.Centre.X, jp.Centre.Y)}, node {jp.Node}); fell back to {fellBackTo}"));
    }

    /// <summary>
    /// One junction's core, never throwing (#1427: two degenerate lines aborted a nationwide pass of hours): where its planner
    /// throws it is laid whole, and where that throws too it is refused: today's cap then (<see cref="CorePlanner.CapOf"/>).
    /// A pure function of the junction, so a fallback is as deterministic as the plan.
    /// </summary>
    private static JunctionCore GuardedCore(JunctionPlan jp, IReadOnlyDictionary<int, JunctionPlan>? alone, Func<Vec2, bool> blocked)
    {
        var core = HeldCore(jp, alone, blocked);
        // (#2930) a mouth held at its mapped crossing whose core then fails the checks that leave it to the old layout: that mouth
        // goes out as the turns need, one at a time, until the core passes (the layout is kept, the crosswalk moves with the mouth)
        static bool Fails(JunctionCore c) => c.Refused is not null || !c.AsLaid && (!c.Simple || c.KerbsNotTangent > 0 || c.ConnectorsOutside > 0);
        while (Fails(core) && jp.Arms.FirstOrDefault(a => core.HeldAtCrossing.Contains(a.Arm) && !a.ReleaseHold) is { } held)
        {
            if (DebugJunction is { } dj && Math.Abs(dj.E - jp.Centre.X) + Math.Abs(dj.N - jp.Centre.Y) < 60)
                Console.WriteLine(FormattableString.Invariant($"[hold] node {jp.Node} arm {held.Arm} held at {held.CrossingHold:F1} m fails: simple {core.Simple}, kerbs not tangent {core.KerbsNotTangent}, connectors outside {core.ConnectorsOutside}, refused {core.Refused}; needs {string.Join(" ", core.Needs.Select(kv => $"{kv.Key}:{kv.Value:F1}"))}"));
            held.ReleaseHold = true;
            if (!jp.Beyond) Interlocked.Increment(ref HoldsReleased);
            core = HeldCore(jp, alone, blocked);
        }
        return core;
    }

    /// <summary>Mouths let go of their mapped crossing (#2930) because their core failed its checks held there.</summary>
    public static int HoldsReleased;

    /// <summary>Held transitions (#2944) that ended more than 2 m before their link's end and were left as planned: a warning.</summary>
    public static int HeldSeamsShort;
    /// <summary>Merged cores refused for paving far more than their members (#3019).</summary>
    public static int MergesTooLarge;
    /// <summary>Failing cores whose plain core paves far more than today's caps to the same mouths: written, counted (#3019).</summary>
    public static int FallbacksLarge;
    /// <summary>
    /// Merged junctions whose core failed its checks and whose plain core would pave far more than today's caps to the same mouths:
    /// taken apart, their members planned alone (#3197).
    /// </summary>
    public static int MergesWrittenTooLarge;
    /// <summary>Why such a merge is not written (#3197).</summary>
    public const string MergedSlab = "its plain core paves far more than today's caps";

    /// <summary>
    /// Whether a failing core's plain core, run out to its mouths, paves far more than today's caps to the same mouths (#3019),
    /// where the profile guards against slabs.
    /// </summary>
    public static bool PlainSlab(JunctionPlan jp, double plainArea) =>
        jp.SlabGuards && jp.OldAreaToMouths > 0 && PavesFarMore(plainArea, jp.OldAreaToMouths);

    /// <summary>
    /// (#3197) Whether a failing junction with that plain core is taken apart instead of written: a merged one, not a ring. Rule 2
    /// (<c>Oversized</c>) bounds the merged core as planned, and this one failed its checks: a slab across a London block,
    /// 2,900 m² over a 93 m drive where today's caps paved 604. Its members are planned alone (<c>Refused</c>).
    /// </summary>
    public static bool TakenApart(JunctionPlan jp, double plainArea) => jp.Merged is { Ring: null } && PlainSlab(jp, plainArea);

    /// <summary>Gores in written cores where the profile guards against slabs, and of them those between a loop's two legs (#3201).</summary>
    public static int GoresWritten, LoopGoresWritten;
    /// <summary>Cores failing their checks when written (a ring as laid, any other plain or as today's cap): a count (#3019).</summary>
    public static int FailingWritten;

    /// <summary>
    /// Transitions written over less street than they were planned for, by more than <see cref="Layout.TransitionPlanner.MouthTolerance"/>
    /// (#2998): their far end would lie in the street's middle, not on its mouth. Since the process started.
    /// </summary>
    public static int TransitionsWrittenShort;

    /// <summary>Joined transitions with no street left between their two mouths (#2998): the mouths meet, one junction (#3017).</summary>
    public static int MouthsMeeting;

    /// <summary>Arms held at their mapped crossing whose crosswalk was then drawn elsewhere (#2930): a check, none expected.</summary>
    public static int ClaimsMoved;

    private static JunctionCore HeldCore(JunctionPlan jp, IReadOnlyDictionary<int, JunctionPlan>? alone, Func<Vec2, bool> blocked)
    {
        try { return jp.Merged?.Ring is { } circle ? RoundaboutCore.Plan(jp, circle) : MergedOrWhole(jp, alone, blocked); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            try
            {
                var whole = CorePlanner.Plan(jp, blocked);
                WarnJunction(jp, e, "the whole-junction plan");
                return whole;
            }
            catch (Exception again) when (again is not OutOfMemoryException)
            {
                WarnJunction(jp, e, "today's cap");
                return new JunctionCore { Refused = "the planner threw: " + e.GetType().Name };
            }
        }
    }

    /// <summary>
    /// A core as <see cref="CorePlanner"/> lays it; a merged junction's laid as one node fails its checks (elongated groups,
    /// parallel arms): member by member (<see cref="MergedCore"/>, #854) from its members' plans alone (<paramref name="alone"/>,
    /// by node) where that passes them. Where both pass, one node's is kept: its through lanes run straight from mouth to mouth.
    /// </summary>
    private static JunctionCore MergedOrWhole(JunctionPlan jp, IReadOnlyDictionary<int, JunctionPlan>? alone, Func<Vec2, bool> blocked)
    {
        var whole = CorePlanner.Plan(jp, blocked);
        if (alone is null || jp.Merged is null) return whole;
        JunctionCore? members;
        try { members = MergedCore.Plan(jp, alone, blocked); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // degenerate geometry in the member-by-member plan (the nationwide pass aborted on one, #1427): laid whole
            WarnJunction(jp, e, "the whole-junction plan");
            return whole;
        }
        if (members is not { } byMembers) return whole;
        static bool Fails(JunctionCore c) => !c.Simple || c.KerbsNotTangent > 0 || c.ConnectorsOutside > 0;
        if (Environment.GetEnvironmentVariable("MERGEDDBG") is not null)
            Console.WriteLine(FormattableString.Invariant($"[merged] {jp.Centre.X:F0},{jp.Centre.Y:F0} {jp.Merged.Members?.Count} members: by members simple {byMembers.Simple} kerbs {byMembers.KerbsNotTangent} outside {byMembers.ConnectorsOutside} (most {byMembers.Connectors.Select(c => c.Outside).DefaultIfEmpty(0).Max():F2} m) area {byMembers.Area:F0}; whole simple {whole.Simple} kerbs {whole.KerbsNotTangent} outside {whole.ConnectorsOutside} area {whole.Area:F0}"));
        if (Environment.GetEnvironmentVariable("MERGEDFORCE") is not null) return byMembers;
        return Fails(whole) && !Fails(byMembers) ? byMembers : whole;
    }

    /// <summary>
    /// How far out an arm's mouth may go before a road that is no car road joins its street (#854, the user, Oct 19: a slip lane,
    /// TLM's Verbindung, is its own roadway outside the core, leaving and joining the arm past its mouth; a footpath crossing too):
    /// <see cref="JoinMargin"/> (or today's cap there, whichever cuts the street further back) and half a metre short of the first such node along the street (on past nodes where only two
    /// car roads meet), unbounded where none comes before a junction of car roads or that leaves under <see cref="LeastHold"/>.
    /// </summary>
    private static double JoinHold(RoadNetwork net, ArmAxis axis, int linkId, bool atEnd, IReadOnlyDictionary<int, Junction> capOf)
    {
        var (links, _) = StreetOn(net, linkId, atEnd);
        foreach (var (link, end) in links.Prepend((linkId, atEnd)))
        {
            var l = net.Links[link];
            int node = end ? l.StartNode : l.EndNode;
            if (node < 0 || node >= net.Nodes.Count) break;
            var n = net.Nodes[node];
            if (n.Approaches.Count(a => InfoOf(net.Links[a.LinkId]) is { } i && PriorityPlanner.IsCarRoad(i.Class)) >= 3) break;
            // (nearer, it is the junction's own: a link between a divided road's carriageways at the node, no core held short of it)
            if (n.Degree <= 2) continue;
            // short of today's cap there too, which the street's lanes stop at (its arm's trim on this link)
            double trim = capOf.TryGetValue(node, out var cap) ? cap.Arms.Where(x => x.LinkId == link).Select(x => x.Trim).DefaultIfEmpty(0).Max() : 0;
            double hold = axis.StationPast(n.Position) - Math.Max(JoinMargin, trim + 0.5) - 0.5;
            return hold >= LeastHold ? hold : double.MaxValue;
        }
        return double.MaxValue;
    }

    /// <summary>The least a mouth is held at short of a road joining its street (m, <see cref="JoinHold"/>).</summary>
    private const double LeastHold = 4;

    /// <summary>Two mouths sharing a street keep at least this much of it between them (m).</summary>
    private const double StreetSpare = 1;

    /// <summary>A street shorter than this between two junction nodes makes them one core (the plan: phase 5's multi-node cores).</summary>
    private const double InternalLink = 30;

    /// <summary>
    /// How far out an arm's mouth may go (#818): half its street where a junction stands at the far end, else unbounded. A
    /// street under <see cref="InternalLink"/> to another junction is <paramref name="inner"/> (unbounded until phase 5 joins the two).
    /// </summary>
    private static double ReachOf(RoadNetwork net, RoadLink link, bool atEnd, out bool inner)
    {
        double length = link.Alignment is { IsEmpty: false } al ? al.Length : PolylineLength(link.Centreline);
        int far = atEnd ? link.StartNode : link.EndNode;
        // a junction of car roads (paths and tracks joining a street make a node, not a junction core)
        bool junction = far >= 0 && far < net.Nodes.Count
            && net.Nodes[far].Approaches.Count(a => InfoOf(net.Links[a.LinkId]) is { } info && PriorityPlanner.IsCarRoad(info.Class)) >= 3;
        inner = junction && length < InternalLink;
        // half the street where a junction stands at its other end (a link under InternalLink too: its two cores stay apart where
        // both fit, the user, Oct 15); on past a node that is no junction of car roads (an end may only be the block's edge)
        return junction ? length * 0.5 : double.MaxValue;
    }

    /// <summary>
    /// Where the profile holds mouths at mapped crossings (<see cref="RulesProfile.MouthsAtMappedCrossings"/>, #2930): the farthest
    /// the arm's mouth may go, so that its crosswalk (<see cref="ExteriorPlanner.CrosswalkFromMouth"/> out, its depth) is centred on
    /// the marked crossing OSM maps on the arm; none where it maps none, or one so near the node that the junction's own corners
    /// would stand on it (under <see cref="LeastMouthAtCrossingM"/>, where the mouth goes as the turns need and the crosswalk outside it).
    /// </summary>
    private static double CrossingHold(Junction junction, int arm, RoadNetwork net, CrossingNodes? crossings, bool atCrossings)
    {
        if (!atCrossings || crossings?.OnArm(junction, arm, net) is not { } d) return double.MaxValue;
        double mouth = d + junction.Arms[arm].Trim - ExteriorPlanner.CrosswalkFromMouth - ExteriorPlanner.CrosswalkDepth * 0.5;
        return mouth >= LeastMouthAtCrossingM ? mouth : double.MaxValue;
    }

    /// <summary>The nearest a mouth is held to a mapped crossing (m from the node, #2930): nearer, the crossing is the core's.</summary>
    private const double LeastMouthAtCrossingM = 5;

    /// <summary>
    /// How far along its arms a junction's own records reach (#1660: its core, pockets, transitions, poles, and the street's paint
    /// laid again past a transition; at 150 m the tiling check found dashes moved), m; with <see cref="WriteReach"/> beside them.
    /// </summary>
    private const double JunctionReach = 300;

    /// <summary>
    /// Junctions this close along their street may become one core (#818 phase 5c: overlapping cores, a tram between them, a
    /// node short of a mouth): the band follows such streets on, so every block plans a group whole (#1660), m.
    /// </summary>
    private const double MergeReach = 80;

    /// <summary>A transition runs on along its street at most this far past its own link (m).</summary>
    private const double StreetOnMost = 150;

    /// <summary>
    /// The halo's links the junction planner reads (#818: a junction is laid out alike from every block it reaches, each writing its
    /// share): the arms and the street on (<see cref="StreetOn"/>) of every junction of the block, of every junction outside it
    /// one of whose arms or streets on lies in it (what it writes goes on those), and of the junction one street on from either
    /// (a transition may be shared with it); and the lines beside them in their tiles (the room beside an arm). Built as their
    /// own block builds them, never written. <c>Near</c>: those junctions homed outside the block.
    /// </summary>
    private static (HashSet<int> Links, HashSet<int> Near) Band(PriorityResult priority, RoadGenResult result, HashSet<TileId> block, HashSet<TileId> wanted)
    {
        var net = result.Network;
        bool InBlock(int link) => net.Links[link].Tag is Source s && s.Line.Write;
        var planOf = new Dictionary<int, (Junction Junction, PriorityPlanner.Plan Plan)>();
        foreach (var p in priority.Plans) planOf[p.Junction.NodeId] = p;
        var near = new HashSet<int>();
        var planned = new HashSet<int>();
        foreach (var p in priority.Plans)
        {
            var home = Home(p.Junction);
            if (block.Contains(home) && wanted.Contains(home)) planned.Add(p.Junction.NodeId);
            else if (p.Plan.Arms.Any(arm => Reaches(arm.LinkId, arm.End == LinkEnd.End)))
            {
                near.Add(p.Junction.NodeId);
                planned.Add(p.Junction.NodeId);
            }
        }
        // (#1660) a junction reaches the block where its arm runs into it (or past it within WriteReach) within JunctionReach of
        // the junction: what it writes lies there (core, pockets, transitions, poles); an arm is a whole line, often far longer
        bool Near(Vec2 q)
        {
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    if (block.Contains(Plane.TileAt(q.X + dx * WriteReach, q.Y + dy * WriteReach))) return true;
            return false;
        }
        // (#1691) and all along the arm's own link: its paint is laid from the junction's mouth, so the dashes' phase anywhere on
        // the street is the junction's (a 355 m street's dashes 3.6 m apart in a block 333 m from the junction)
        bool Reaches(int linkId, bool atEnd)
        {
            double gone = 0;
            foreach (var (link, end) in StreetOn(net, linkId, atEnd).Links.Prepend((linkId, atEnd)))
            {
                var c = net.Links[link].Centreline;
                bool own = link == linkId;
                for (int i = 1; i < c.Count && (own || gone <= JunctionReach); i++)
                {
                    var (a, b) = end ? (c[c.Count - i], c[c.Count - 1 - i]) : (c[i - 1], c[i]);
                    double len = a.DistanceTo(b);
                    int steps = Math.Max(1, (int)Math.Ceiling(len / 10));
                    for (int k = 0; k <= steps; k++)
                        if (Near(a + (b - a) * ((double)k / steps))) return true;
                    gone += len;
                }
                if (gone > JunctionReach) break;
            }
            return false;
        }
        var links = new HashSet<int>();
        void Arms(PriorityPlanner.Plan plan, bool onward)
        {
            foreach (var arm in plan.Arms)
            {
                links.Add(arm.LinkId);
                var on = StreetOn(net, arm.LinkId, arm.End == LinkEnd.End).Links;
                foreach (var (l, _) in on) links.Add(l);
                if (!onward) continue;
                // the junction where the street on ends: a transition may be shared with it; and (#1660) on past it while the
                // street is short enough to make the two one core (a merged group is planned whole by every block it reaches)
                var (last, atEnd) = on.Count > 0 ? on[^1] : (arm.LinkId, arm.End == LinkEnd.End);
                int node = atEnd ? net.Links[last].StartNode : net.Links[last].EndNode;
                if (planOf.TryGetValue(node, out var far) && planned.Add(node))
                {
                    near.Add(node);
                    double street = PolylineLength(net.Links[arm.LinkId].Centreline) + on.Sum(x => PolylineLength(net.Links[x.Link].Centreline));
                    Arms(far.Plan, street < MergeReach);
                }
            }
        }
        foreach (int node in planned.ToList()) Arms(planOf[node].Plan, true);

        // the lines beside them in their own tiles: the room beside an arm is measured against those
        var byTile = new Dictionary<TileId, List<int>>();
        for (int l = 0; l < net.Links.Count; l++)
            if (net.Links[l].Tag is Source s && !s.Line.Write && net.Links[l].Centreline.Count > 0)
                (byTile.TryGetValue(s.Tile, out var list) ? list : byTile[s.Tile] = []).Add(l);
        static (double X0, double Y0, double X1, double Y1) Box(List<Vec2> line, double grow) =>
            (line.Min(p => p.X) - grow, line.Min(p => p.Y) - grow, line.Max(p => p.X) + grow, line.Max(p => p.Y) + grow);
        var boxes = new Dictionary<int, (double X0, double Y0, double X1, double Y1)>();
        foreach (var list in byTile.Values)
            foreach (int o in list) boxes[o] = Box(net.Links[o].Centreline, 0);
        foreach (int l in links.ToList())
        {
            if (net.Links[l].Tag is not Source s || s.Line.Write || !byTile.TryGetValue(s.Tile, out var others)) continue;
            var box = Box(net.Links[l].Centreline, RoomReach + 5);
            foreach (int o in others)
            {
                var b = boxes[o];
                if (b.X1 >= box.X0 && b.X0 <= box.X1 && b.Y1 >= box.Y0 && b.Y0 <= box.Y1) links.Add(o);
            }
        }
        links.RemoveWhere(l => net.Links[l].Tag is not Source s || s.Line.Write);
        return (links, near);
    }

    /// <summary>
    /// (#3201) Where the street of the arm on <paramref name="linkId"/> (its junction end <paramref name="atEnd"/>) ends, through
    /// nodes with two car roads only: the node, the link it arrives on and that link's end there as an arm would name it, and
    /// whether the node is <paramref name="junction"/>'s own (the street came back). Null where it runs off the network.
    /// </summary>
    private static (int Node, int Link, bool AtEnd, bool Home)? LoopsBackAs(RoadNetwork net, Junctions.Junction junction, int linkId, bool atEnd)
    {
        var seen = new HashSet<int> { linkId };
        int link = linkId;
        bool end = atEnd;
        for (int step = 0; step < 200; step++)
        {
            var l = net.Links[link];
            int node = end ? l.StartNode : l.EndNode;
            if (node < 0 || node >= net.Nodes.Count) return null;
            if (junction.Holds(node)) return (node, link, !end, true);
            var cars = net.Nodes[node].Approaches.Where(a => InfoOf(net.Links[a.LinkId]) is { } info && PriorityPlanner.IsCarRoad(info.Class)).ToList();
            if (cars.Count != 2) return (node, link, !end, false);
            var here = end ? LinkEnd.Start : LinkEnd.End;
            var next = cars.FirstOrDefault(a => a.LinkId != link || a.End != here);
            if (!seen.Add(next.LinkId)) return null;
            link = next.LinkId;
            end = next.End == LinkEnd.End;
        }
        return null;
    }

    /// <summary>
    /// The links a street runs on past an arm's own link, junction side first (#818: a transition may run on there): on through
    /// every node where only two car roads meet (TLM splits a street wherever an attribute changes, or a path joins), up to
    /// <see cref="StreetOnMost"/> m, each with whether the junction side is its last point; and their length.
    /// </summary>
    private static (List<(int Link, bool AtEnd)> Links, double Length) StreetOn(RoadNetwork net, int linkId, bool atEnd)
    {
        var links = new List<(int, bool)>();
        double length = 0;
        var seen = new HashSet<int> { linkId };
        int link = linkId;
        bool end = atEnd;
        while (length < StreetOnMost)
        {
            var l = net.Links[link];
            int node = end ? l.StartNode : l.EndNode;
            if (node < 0 || node >= net.Nodes.Count) break;
            var cars = net.Nodes[node].Approaches.Where(a => InfoOf(net.Links[a.LinkId]) is { } info && PriorityPlanner.IsCarRoad(info.Class)).ToList();
            if (cars.Count != 2) break;
            var here = end ? LinkEnd.Start : LinkEnd.End;   // where this link meets the node
            var next = cars.FirstOrDefault(a => a.LinkId != link || a.End != here);
            if (next.LinkId == link || !seen.Add(next.LinkId)) break;
            // (not onto a bridge or into a tunnel: a transition is written on the street at grade, #854)
            if (net.Links[next.LinkId].Tag is Source { Segment: { } seg } && (seg.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) != 0) break;
            // the next link leaves this node: its junction side is the end at this node
            link = next.LinkId;
            end = next.End == LinkEnd.End;
            links.Add((link, end));
            var nl = net.Links[link];
            length += nl.Alignment is { IsEmpty: false } al ? al.Length : PolylineLength(nl.Centreline);
        }
        return (links, length);
    }

    private static double PolylineLength(List<Vec2> line)
    {
        double sum = 0;
        for (int k = 1; k < line.Count; k++) sum += line[k].DistanceTo(line[k - 1]);
        return sum;
    }

    /// <summary>An arm's axis from its node outward (#818): its link's alignment (its drawing where it has none), a point a metre.</summary>
    private static ArmAxis AxisOf(RoadLink link, bool atEnd)
    {
        var points = new List<Vec2>();
        if (link.Alignment is { IsEmpty: false } al)
        {
            double length = al.Length;
            for (double s = 0; ; s += 1)
            {
                double at = Math.Min(s, length);
                points.Add(al.PointAt(atEnd ? length - at : at));
                if (at >= length || s >= 150) break;
            }
        }
        else
        {
            points.AddRange(link.Centreline);
            if (atEnd) points.Reverse();
        }
        return new ArmAxis(points);
    }

    /// <summary>The planner's step naming an arm whose lone bike lane serves every riders' move into a box (#1184).</summary>
    internal const string LoneBikeStep = "4 lone bike lane: all moves, into a box";

    /// <summary>
    /// Where every arriving bike lane's riders stop at the lights (the user's rule, the same for the three moves): at an
    /// advanced line where the street their move goes into carries their way on (a departing bike lane or path), else in a
    /// bike box. A lane for several moves (kerbside, straight on and right) goes by its straight-on move.
    /// A lone kerbside bike lane that would be turn-only (no straight on: a T's stem, J8 N's right-only one) while its riders'
    /// other moves get no lane of their own (no left-turn bike lane, no pocket shared with them) serves them all and leads into
    /// a bike box (the user, #1184: "a short bike lane leading into a bike box, serving all movements"; only turn-only lanes:
    /// a lane straight on keeps its advanced line or box): riders wait in front of the cars and leave every way from it. Riders
    /// turning left take the car lane (#1192) unless the car lane the bike lane leads into turns left too (a single lane).
    /// Where bike lanes are OSM's alone (<paramref name="byRule"/> false: Ontario, #2505) none of this: a tagged lane's riders stop
    /// level with the cars, no box and no advanced line (OSM maps no ASL at London's lights; OTM Book 18 makes a box a choice of
    /// the road authority's, not a default).
    /// </summary>
    private static void BikeStops(JunctionPlan jp, bool byRule = true)
    {
        if (!byRule) return;
        foreach (var a in jp.Arms)
        {
            var strips = a.Mouth.Strips.ToList();
            bool changed = false;
            var lone = strips.Select((x, k) => (x, k)).Where(p => p.x.Kind == StripKind.BikeLane && p.x.Way == StripWay.In).ToList();
            if (lone.Count == 1 && lone[0].k == a.Mouth.LastCarriageway && lone[0].x.Moves != SignalMoves.None
                && (lone[0].x.Moves & SignalMoves.Through) == 0)
            {
                var cars = strips.Where(x => x.IsCarLane && x.Way == StripWay.In).Aggregate(SignalMoves.None, (m, x) => m | x.Moves);
                var served = lone[0].x.Moves | (strips.Any(x => x.SharedWithBikes) ? SignalMoves.Right : SignalMoves.None);
                // riders turning left take the car lane (the user, #1192: "bikes turning left take the car lane"): only where the car
                // lane beside the bike lane, the one it leads into, turns left too (a single lane, J8 N's LR) does its box serve them
                int beside = strips.FindLastIndex(lone[0].k, x => x.IsCarLane && x.Way == StripWay.In);
                if (beside < 0 || (strips[beside].Moves != SignalMoves.None && (strips[beside].Moves & SignalMoves.Left) == 0)) cars &= ~SignalMoves.Left;
                var missing = cars & ~served;
                if (missing != SignalMoves.None)
                {
                    strips[lone[0].k] = lone[0].x with { Moves = lone[0].x.Moves | missing, Stop = BikeStop.Box };
                    if (!a.Steps.Contains(LoneBikeStep)) a.Steps.Add(LoneBikeStep);
                    changed = true;
                }
            }
            for (int k = 0; k < strips.Count; k++)
            {
                var s = strips[k];
                if (s.Kind != StripKind.BikeLane || s.Way != StripWay.In || s.Moves == SignalMoves.None || s.Stop == BikeStop.Box) continue;
                var move = (s.Moves & SignalMoves.Through) != 0 ? SignalMoves.Through : (s.Moves & SignalMoves.Left) != 0 ? SignalMoves.Left : SignalMoves.Right;
                bool carries = a.Toward.TryGetValue(move, out int to) && jp.Arms.FirstOrDefault(x => x.Arm == to) is { } dest && dest.Normal.CarriesBikesAway;
                // a box only where the bike lane lies beside a car lane making its riders' move, the lane the box covers (the user,
                // Oct 17: J1 south's kerb lane lies beside the right-turn lane, its riders going straight on)
                bool Serves(int j) => j >= 0 && j < strips.Count && strips[j].IsCarLane && strips[j].Way == StripWay.In
                    && (strips[j].Moves == SignalMoves.None || (strips[j].Moves & move) != 0);
                bool beside = Serves(k - 1) || Serves(k + 1);
                strips[k] = s with { Stop = !carries && beside ? BikeStop.Box : BikeStop.Advanced };
                changed = true;
            }
            if (changed) a.Mouth = new Section(strips, a.Mouth.CarriagewayLeft) { KerbLeftCm = a.Mouth.KerbLeftCm, KerbRightCm = a.Mouth.KerbRightCm };
        }
    }

    /// <summary>
    /// Fits every arm's aligned section to its room (<see cref="MouthPlanner.Fit"/>): with <paramref name="search"/> the pockets'
    /// sizes from the longest still allowed, the first that keeps every pocket; else the size settled on.
    /// </summary>
    private static void FitAll(JunctionPlan jp, bool search)
    {
        foreach (var a in jp.Arms)
        {
            var aligned = a.Mouth;
            // (#2934) a bridge or a tunnel keeps its street's section: it holds no hatch, so the pocket feeding it goes
            if (a.KeepsStreet)
            {
                if (search) a.FitSteps.Clear();
                if (aligned.Strips.Any(x => x.Kind == StripKind.Hatch && x.Way == StripWay.None) && !a.FitSteps.Contains(MouthPlanner.FeederStep)) a.FitSteps.Add(MouthPlanner.FeederStep);
                a.Mouth = a.Base;
                continue;
            }
            var tries = a.Sizes.Count > 0 ? a.Sizes : [new List<Opening>()];
            int from = search ? 0 : Math.Min(a.SizeTried, tries.Count - 1);
            for (int t = from; t < tries.Count; t++)
            {
                a.Openings.Clear();
                a.Openings.AddRange(tries[t]);
                var steps = new List<string>();
                // OSM's pockets are kept, and the hatch of an exit one of them feeds (the user: the data is the truth)
                bool fedByData = jp.Arms.Any(f => f.Exit == a.Arm && f.Wants.FromData && f.HasLeft);
                a.Mouth = MouthPlanner.Fit(aligned, a.Normal, a.Room, LeftStretch(a), RightStretch(a), steps, jp.Lights,
                    keepPockets: a.Wants.FromData, keepHatch: fedByData);
                bool kept = !PocketRules.All.Any(r => steps.Contains(r.DropStep));
                if (!kept && t + 1 < tries.Count) continue;
                a.SizeTried = t;
                if (t > 0) steps.Insert(0, FormattableString.Invariant($"6 pockets shorter: {string.Join(", ", tries[t].Select(o => $"{o.Taper:F0}+{o.Storage:F0}"))}"));
                // the second fit starts from the first's lanes: its steps add to the first's
                if (search) a.FitSteps.Clear();
                a.FitSteps.RemoveAll(x => x.StartsWith("6 ", StringComparison.Ordinal));
                foreach (var step in steps)
                    if (!a.FitSteps.Contains(step)) a.FitSteps.Add(step);
                // what the fit dropped no longer opens
                a.Openings.RemoveAll(o => !a.Mouth.Strips.Any(x => x.Id == o.Id));
                // the report (#1879): would it have kept more without the street's sidewalk beside it?
                if (search)
                    a.SidewalkHeld = a.Room.Keeps && steps.Count > 0
                        && !MouthPlanner.Same(MouthPlanner.Fit(aligned, a.Normal, a.Room.WithoutKeep(), LeftStretch(a), RightStretch(a), [], jp.Lights,
                            keepPockets: a.Wants.FromData, keepHatch: fedByData), a.Mouth);
                break;
            }
        }
    }

    /// <summary>
    /// The street's attributes at the arm's end as built: the sides the street planner cut there (#119, #120), with the
    /// painted bike lane of the paint copy (a street that got paths has none, #351).
    /// </summary>
    private static RoadAttributes ArmAttributes((RoadSegment Segment, TileId Tile, RoadSegment Painted) so, int linkId, LinkEnd end,
        Func<int, LinkEnd, bool, RoadSide> streetSide)
    {
        RoadSide Side(bool right)
        {
            var built = streetSide(linkId, end, right);
            var painted = right ? so.Painted.Attributes.Right : so.Painted.Attributes.Left;
            return !built.HasTrack && painted.HasLane ? built with { Bike = BikeKind.Lane, BikeDm = painted.BikeDm } : built;
        }
        return so.Segment.Attributes with { Left = Side(false), Right = Side(true) };
    }

    /// <summary>
    /// The pockets' lengths (<see cref="PocketRule.Sizes"/>, longest first): every combination whose taper (per lane) and
    /// storage fit the street with <see cref="TurnClear"/> to spare, the kerb side's pocket reaching at most
    /// <see cref="RightEarlier"/> past the centre side's storage (#682); the fit tries them in turn (step 6). Where the junction
    /// at the street's other end (<paramref name="far"/>) lays an exit hatch on the same side, a centre-side pocket leaves it
    /// <see cref="TurnExit"/> + <see cref="TurnRejoin"/>; where then no size fits, the two merge (#325): one transition from that
    /// exit to this pocket, the pocket opening out of the hatch over <see cref="TurnEntry"/>. A pocket no size fits is dropped
    /// ("street too short"), unless OSM's lanes ask for it: then its shortest size, however long the street.
    /// </summary>
    public static void Lengths(JunctionPlan jp, Func<ArmPlan, ArmPlan?> far)
    {
        foreach (var a in jp.Arms)
        {
            var other = far(a);
            bool exitBeyond = other is not null && other.Mouth.Strips.Any(x => x.Kind == StripKind.Hatch);
            double room = a.Length - TurnClear;
            // the centre side's sizes first (its storage bounds the kerb side's), then the kerb side's beside each
            var inner = PocketRules.Left;
            var outer = PocketRules.Right;
            int innerLanes = a.Mouth.Strips.Count(x => inner.Owns(x.Id)), outerLanes = a.Mouth.Strips.Count(x => outer.Owns(x.Id));
            var inners = new List<(double Taper, double Storage)?>();
            if (innerLanes > 0)
            {
                double innerRoom = room - (exitBeyond ? TurnExit + TurnRejoin : 0);
                inners.AddRange(inner.Sizes.Where(z => z.Taper * innerLanes + z.Storage <= innerRoom).Select(z => ((double, double)?)z));
                double merged = Math.Min(inner.Sizes[0].Storage, a.Length - TurnEntry - TurnMinHatch);
                if (inners.Count == 0 && exitBeyond && merged >= inner.Sizes[^1].Storage)
                {
                    // one strip mouth to mouth (2+1 kept): no taper, the pocket opens out of the exit's hatch; the rule's shorter
                    // storages after it, so that the fit shortens it before it drops it (#3157: a street run on to 64 m wanted 40 m,
                    // the room narrowed at 30 m, and with one size to try the pocket was dropped)
                    inners.Add((0, merged));
                    foreach (var z in inner.Sizes)
                        if (z.Storage < merged) inners.Add((0, z.Storage));
                    a.MergedWith = other;
                    a.Steps.Add(FormattableString.Invariant($"merged with the exit beyond (#325), storage {merged:F0} m"));
                }
                if (inners.Count == 0 && a.Wants.FromData)
                {
                    inners.Add(inner.Sizes[^1]);
                    a.Steps.Add(inner.DropStep + ": street too short, kept (OSM lanes)");
                }
                if (inners.Count == 0) { a.Steps.Add(inner.DropStep + ": street too short"); NoPocket(a, inner); innerLanes = 0; }
            }
            if (inners.Count == 0) inners.Add(null);
            bool anyOuter = false;
            foreach (var l in inners)
            {
                var set = new List<Opening>();
                if (l is { } ls) set.AddRange(a.Mouth.Strips.Where(x => inner.Owns(x.Id)).Select(lane => new Opening(lane.Id, ls.Taper, ls.Storage)));
                (double Taper, double Storage)? r = null;
                // never beside a merged strip (#348)
                if (outerLanes > 0 && a.MergedWith is null)
                {
                    foreach (var z in outer.Sizes)
                        if (z.Taper * outerLanes + z.Storage <= room && (l is null || z.Taper * outerLanes + z.Storage <= l.Value.Storage + RightEarlier)) { r = z; break; }
                    if (r is null && a.Wants.FromData) r = outer.Sizes[^1];
                }
                if (r is { } rs)
                {
                    set.AddRange(a.Mouth.Strips.Where(x => outer.Owns(x.Id)).Select(lane => new Opening(lane.Id, rs.Taper, rs.Storage)));
                    anyOuter = true;
                }
                if (set.Count > 0) a.Sizes.Add(set);
            }
            if (outerLanes > 0 && !anyOuter) { a.Steps.Add(outer.DropStep + ": street too short"); NoPocket(a, outer); }
            a.Base = a.WantedSection();
            a.Openings.Clear();
            if (a.Sizes.Count > 0) a.Openings.AddRange(a.Sizes[0]);
        }
    }

    /// <summary>
    /// The arm without the pocket of <paramref name="rule"/>: planned again from its data without it (the street's own lanes,
    /// as wide as they are), its sizes without it.
    /// </summary>
    private static void NoPocket(ArmPlan a, PocketRule rule)
    {
        a.Wants = a.Wants.Without(rule);
        a.Base = a.WantedSection();
        for (int k = 0; k < a.Sizes.Count; k++) a.Sizes[k] = a.Sizes[k].Where(o => !rule.Owns(o.Id)).ToList();
        a.Sizes.RemoveAll(z => z.Count == 0);
        // sizes that differed only by the dropped pocket are now the same: keep one of each
        for (int k = a.Sizes.Count - 1; k > 0; k--)
            if (a.Sizes.Take(k).Any(z => z.SequenceEqual(a.Sizes[k]))) a.Sizes.RemoveAt(k);
        a.Openings.RemoveAll(o => rule.Owns(o.Id));
        a.SizeTried = 0;
    }

    /// <summary>The right side's transition: the pockets' storage held, then their longest taper (an exit alone: <see cref="TurnExit"/>).</summary>
    private static Stretch RightStretch(ArmPlan a) =>
        a.Openings.Count > 0 ? new Stretch(a.Openings.Max(o => o.Storage), a.Openings.Max(o => o.Taper * Lanes(a, o)))
        : a.Mouth.Strips.Any(x => x.Id == MouthPlanner.AddedBikeId) ? AddedBikeStretch : new Stretch(0, TurnExit);

    /// <summary>
    /// A through bike lane the mouth adds (#818) runs as far back as the lights' solid centre line (<see cref="CentreSolidAtLights"/>)
    /// and comes in over 1:6 before it.
    /// </summary>
    internal static readonly Stretch AddedBikeStretch = new(CentreSolidAtLights, MouthPlanner.LeftBikeLane * LeadInPerMetre);

    /// <summary>The left side's: a split lead-in's as the pocket's, an exit hatch closing over <see cref="TurnExit"/>.</summary>
    private static Stretch LeftStretch(ArmPlan a)
    {
        var pocket = RightStretch(a);
        return a.Split > 0 && a.Openings.Count > 0 ? new Stretch(pocket.Hold, Math.Max(pocket.Ease, TurnExit)) : new Stretch(0, TurnExit);
    }

    private static int Lanes(ArmPlan a, Opening o) => Lanes(a.Openings, o);
    private static int Lanes(IReadOnlyList<Opening> openings, Opening o) =>
        PocketRules.Of(o.Id) is { } rule ? openings.Count(x => rule.Owns(x.Id)) : 1;

    /// <summary>What the centre side's pockets (and the left-turn bike lane beside them) add: the through lane moves out by it.</summary>
    private static double PocketWidth(Section s) =>
        s.Strips.Where(x => PocketRules.Of(x.Id) is { CentreSide: true } || x.Id == MouthPlanner.LeftBikeId).Sum(x => x.Width);

    /// <summary>
    /// The facing through lanes on one line (#818, replacing #700's veer share and #682's exit hatch): an approach with a
    /// left pocket moves its section left by a share of the pocket where the room on its left allows (half, a quarter,
    /// none: the approach side always takes at least half); the exit it feeds gets a hatch between its centre line and its
    /// departing lanes as wide as the through lane stands further right than that exit's lane (at the lights at least
    /// <see cref="IslandKeepHatch"/> where an island will stand, the shares giving way alike). Starts from the sections
    /// <paramref name="from"/> gives, unmoved and without a hatch: the planned ones, or the fitted ones to line them up as they fitted.
    /// </summary>
    private static void Align(JunctionPlan jp, Func<ArmPlan, Section> from)
    {
        static int ThroughLane(Section s) =>
            s.Strips.Select((x, k) => (x, k)).Where(p => p.x.IsCarLane && p.x.Way == StripWay.In && PocketRules.Of(p.x.Id) is null)
                .Select(p => p.k).DefaultIfEmpty(-1).First();
        static int InnerOut(Section s) =>
            s.Strips.Select((x, k) => (x, k)).Where(p => p.x.IsCarLane && p.x.Way == StripWay.Out).Select(p => p.k).DefaultIfEmpty(-1).Last();

        // each section where the street's axis has it, without a hatch
        var bare = new Dictionary<ArmPlan, Section>();
        foreach (var a in jp.Arms) bare[a] = from(a);
        // the shares: what the room on the approach's left takes
        foreach (var a in jp.Arms)
        {
            a.Split = 0;
            double pocket = PocketWidth(bare[a]);
            if (pocket <= 0) continue;
            foreach (double share in SplitShares)
            {
                a.Split = share * pocket;
                var (roomL, _) = MouthPlanner.MouthRoom(a.Normal, a.Room, LeftStretch(a), RightStretch(a));
                if (MouthPlanner.Reach(MouthPlanner.Moved(bare[a], -a.Split)).Left <= roomL + 1e-6) break;
                a.Split = 0;
            }
        }
        // the hatches, and at the lights the island's width they keep
        var hatch = new Dictionary<ArmPlan, double>();
        for (int pass = 0; pass < 2; pass++)
        {
            hatch.Clear();
            foreach (var b in jp.Arms)
            {
                var feeder = jp.Arms.FirstOrDefault(a => a.Exit == b.Arm && ThroughLane(bare[a]) >= 0 && PocketWidth(bare[a]) > 0);
                if (feeder is null) continue;
                var aSec = MouthPlanner.Moved(bare[feeder], -feeder.Split);
                var (f0, f1) = aSec.Span(ThroughLane(aSec));
                var bSec = MouthPlanner.Moved(bare[b], -b.Split);
                int o = InnerOut(bSec);
                if (o < 0) continue;
                var (o0, o1) = bSec.Span(o);
                double h = (o0 + o1) * 0.5 + (f0 + f1) * 0.5;   // the exit's lane stands at minus the through lane's offset, mirrored
                if (jp.Lights && pass == 0 && h < IslandKeepHatch && feeder.Split + b.Split > 0)
                {
                    double f = Math.Max(0, 1 - (IslandKeepHatch - h) / (feeder.Split + b.Split));
                    feeder.Split *= f;
                    b.Split *= f;
                }
                hatch[b] = h;
            }
        }
        foreach (var a in jp.Arms)
        {
            double h = hatch.GetValueOrDefault(a);
            a.Mouth = MouthPlanner.Moved(MouthPlanner.WithExitHatch(bare[a], Math.Max(0, h)), -a.Split);
        }
        // the facing edges in line across the whole junction (the user, Oct 14 2026): where an arm's arriving side stops short of
        // the departing side of the arm whose through traffic comes into it (a split lead-in moved that one out), its arriving
        // lanes move out behind a hatch right of its centre line by its share of the jog: one slope from LineUpTaper out on it
        // to the other mouth, the core taking the rest; as far as its room allows
        foreach (var b in jp.Arms)
        {
            if (jp.Arms.FirstOrDefault(x => x != b && x.Exit == b.Arm) is not { } a || b.Mouth.CentreLine is null) continue;
            double jog = -a.Mouth.CarriagewayLeft - b.Mouth.CarriagewayRight;
            if (jog < LineUpMin) continue;
            // (a merged core: plus the way between the two arms' nodes)
            double core = Math.Max(0, a.OldTrim + a.MouthShift) + Math.Max(0, b.OldTrim + b.MouthShift)
                + (a.Axis is { } aa && b.Axis is { } ba ? aa.PointAt(0).DistanceTo(ba.PointAt(0)) : 0);
            var (_, roomR) = MouthPlanner.MouthRoom(b.Normal, b.Room, LeftStretch(b), RightStretch(b));
            double w = Math.Min(jog * LineUpTaper / (LineUpTaper + core), roomR - MouthPlanner.Reach(b.Mouth).Right);
            if (w >= LineUpMin) b.Mouth = MouthPlanner.WithLineUpHatch(b.Mouth, w);
        }
    }

    /// <summary>A jog between facing edges under this is left to the core (m); a line-up hatch closes over <see cref="LineUpTaper"/> (m).</summary>
    internal const double LineUpMin = 0.25, LineUpTaper = TransitionPlanner.ExitTaper;

    /// <summary>
    /// The room beside an arm (#818): at every <see cref="TurnStation"/> from its junction end out to <paramref name="reach"/>,
    /// the first offset from the axis on each side where a building stands, another line's ribbon lies, the ground is
    /// more than <see cref="TurnGroundStep"/> off the road (never a tile edge: the arm is a whole line, #1660); per station (the transition checks its own width there).
    /// </summary>
    private static ArmRoom MeasureRoom(RoadSegment seg, TileId tile, int self, bool atEnd, double from, double reach, EmbankmentPlanner.LineIndex lines,
        IGround? grids, Footprints buildings, Func<double, bool, double>? keep = null)
    {
        var keepLefts = keep is null ? null : new List<double>();
        var keepRights = keep is null ? null : new List<double>();
        double half = seg.Width * 0.5;
        double length = SegmentLength(seg);
        var stations = new List<double>();
        var lefts = new List<double>();
        var rights = new List<double>();
        for (double d = 0; d <= Math.Max(0, Math.Min(reach, length - Math.Max(0, from))) + 1e-6; d += TurnStation)
        {
            var (x, y, z, rx, rz) = ArmPoint(seg, atEnd, Math.Max(0, from + d));
            double left = RoomReach, right = RoomReach;
            for (int side = -1; side <= 1; side += 2)
            {
                double limit = RoomReach;
                for (double o = half + RoomStep; o <= limit; o += RoomStep)
                {
                    double px = x + rx * o * side, pz = z + rz * o * side;
                    var lv95 = new Vec2(Plane.West(tile) + px, Plane.North(tile) - pz);
                    bool blocked = buildings.Contains(lv95)
                        || lines.Covering(px, pz, self, x, z, half + 1.0) is not null
                        || grids is not null && SampleGround(grids, lv95.X, lv95.Y) is var g && !double.IsNaN(g) && Math.Abs(g - y) > TurnGroundStep;
                    if (!blocked) continue;
                    limit = o - RoomStep;
                    break;
                }
                if (side < 0) left = limit; else right = limit;
            }
            stations.Add(d);
            lefts.Add(left);
            rights.Add(right);
            // (stations count from the mouth; the street from today's trim)
            keepLefts?.Add(keep!(Math.Max(0, from + d), false));
            keepRights?.Add(keep!(Math.Max(0, from + d), true));
        }
        return new ArmRoom(stations.ToArray(), lefts.ToArray(), rights.ToArray(), keepLefts?.ToArray(), keepRights?.ToArray());
    }

    /// <summary>
    /// The point <paramref name="d"/> metres along a segment from its junction end (its last point when <paramref name="atEnd"/>),
    /// tile-local, and the unit vector to the right of a driver arriving there.
    /// </summary>
    private static (double X, double Y, double Z, double Rx, double Rz) ArmPoint(RoadSegment seg, bool atEnd, double d)
    {
        var p = seg.Points;
        int n = seg.PointCount;
        int Idx(int k) => atEnd ? n - 1 - k : k;
        double run = 0;
        for (int k = 0; k + 1 < n; k++)
        {
            int a = Idx(k), b = Idx(k + 1);
            double ax = p[a * 3], az = p[a * 3 + 2], bx = p[b * 3], bz = p[b * 3 + 2];
            double len = Math.Sqrt(Sq(bx - ax) + Sq(bz - az));
            if (len < 1e-9) continue;
            if (run + len >= d || k + 2 == n)
            {
                double t = Math.Clamp((d - run) / len, 0, 1);
                // walking away from the junction (a -> b); the driver arriving goes b -> a
                double dx = (ax - bx) / len, dz = (az - bz) / len;
                return (ax + (bx - ax) * t, p[a * 3 + 1] + (p[b * 3 + 1] - p[a * 3 + 1]) * t, az + (bz - az) * t, -dz, dx);
            }
            run += len;
        }
        return (p[Idx(0) * 3], p[Idx(0) * 3 + 1], p[Idx(0) * 3 + 2], 0, 0);
    }
}
