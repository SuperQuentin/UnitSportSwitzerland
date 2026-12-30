namespace UnitSport.Tools.RoadGen.Rewrite;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Import;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Junctions;
using UnitSport.Tools.RoadGen.Layout;
using UnitSport.Tools.RoadGen.Meshing;
using UnitSport.Tools.RoadGen.Network;

/// <summary>
/// The planner's exterior written (#818 phase 4): each arm's bars (<see cref="ExteriorPlanner"/>) as paint across the arm at their
/// stations, its refuge as an island, its signs; points from the arm's axis out from the mouth, heights from the line's own. The
/// crosswalk is <see cref="EmitCrossing"/>'s (its zebra, the path's stop line and the path surface over the grass beside it).
/// </summary>
public static partial class TileRewriter
{
    /// <summary>
    /// A point of the plane as a place to look up on a map, for the log lines (#3415): LV95 metres and latitude and longitude in
    /// Switzerland, else latitude and longitude alone. On a cube frame the plane turns against LV95 (about 1 degree at Geneva), so
    /// its own coordinates read as LV95 offsets would be up to 40 m off.
    /// </summary>
    internal static string PlaceAt(Vec2 p)
    {
        // a block runs under its BlockFrame (#1660), whose plane is the real units' own: unwrap it, or a frame build's
        // places print as plane metres labelled LV95 (#3412)
        var units = Plane.Units is BlockFrame bf ? bf.Real : Plane.Units;
        if (units is not FrameUnits fu) return FormattableString.Invariant($"LV95 {p.X:F0},{p.Y:F0}");
        var (lat, lon) = fu.Frame.Plane.FromPlane(p.X, p.Y);
        if (lat is < 45.8 or > 47.9 || lon is < 5.9 or > 10.6) return FormattableString.Invariant($"{lat:F6},{lon:F6}");
        var (e, n) = SwissGeodesy.ToLv95(lat, lon);
        return FormattableString.Invariant($"LV95 {e:F0},{n:F0} ({lat:F6},{lon:F6})");
    }

    /// <summary>
    /// The street's sides at an arm's junction end, as a driver arriving sees them (left, right): its first piece's, the drawing's
    /// right being the driver's where the junction is at the link's last point.
    /// </summary>
    private static (RoadSide Left, RoadSide Right) SidesAtMouth(ArmPlan a, RoadSegment piece) =>
        a.AtEnd ? (piece.Attributes.Left, piece.Attributes.Right) : (piece.Attributes.Right, piece.Attributes.Left);

    /// <summary>
    /// A lit junction's lights (#818 phase 4): its plan from every arm's mouth section (<see cref="SignalPlan.Build"/>, validated
    /// as the old layout's), its poles at the kerb beside each cars' line (the second at the other kerb or on the refuge), the
    /// cars' line's middle per arm (<c>SGNL</c> stops), and each approach's lanes (<c>LANE</c>) as its transition lays them out.
    /// </summary>
    /// <summary>Riders following the cars' lights get a bike group of their own where they lengthen a conflict time by more than this (s, #979).</summary>
    private const float LongRiders = 2f;

    /// <summary>
    /// Riders may turn right on red (the user's rule, #711: SSV Art. 69a, signal 5.18; the old layout's, ported to the junction
    /// planner for #1165) where the approach gives them a line of their own (a path at the kerb beside a crosswalk, or a bike lane at
    /// the kerb that turns right, ahead of the cars' line: a kerbside lane or the riders' own right-turn lane; or, with no bike lane,
    /// a right-turn lane of the cars' at the kerb, which the riders turn from: the user) and the street directly on the right carries
    /// riders away on the side they join (a departing bike lane or path).
    /// </summary>
    /// <summary>
    /// Whether an approach (its <paramref name="mouth"/>) gives riders turning right a place of their own to do it from on red (#711,
    /// #1165): a path at the kerb beside a crosswalk, a bike lane at the kerb turning right with its riders' line, or, with no bike
    /// lane turning right, a right-turn car lane at the kerb.
    /// </summary>
    public static bool RidersTurnRightFrom(Section mouth, bool crosswalk, bool ridersLine)
    {
        int last = mouth.LastCarriageway;
        if (last < 0) return false;
        bool path = crosswalk && mouth.Strips.Skip(last + 1).Any(x => x.Kind == StripKind.Path);
        bool lane = ridersLine && mouth.Strips[last] is { Kind: StripKind.BikeLane, Way: StripWay.In } kerb && (kerb.Moves & SignalMoves.Right) != 0;
        bool pocket = mouth.Strips[last] is { Kind: StripKind.CarLane, Way: StripWay.In, Moves: SignalMoves.Right }
            && !mouth.Strips.Any(x => x is { Kind: StripKind.BikeLane, Way: StripWay.In } && (x.Moves & SignalMoves.Right) != 0);
        return path || lane || pocket;
    }

    private static void RidersRightOnRed(JunctionPlan jp, List<SignalArm> arms, List<ArmExterior> exterior, LayoutWriteStats stats)
    {
        for (int k = 0; k < arms.Count; k++)
        {
            if (!arms[k].In) continue;
            var ex = exterior[k];
            if (!RidersTurnRightFrom(ex.Arm.Mouth, ex.Crosswalk is not null, ex.RiderStop is not null)) continue;
            int target = -1;
            double sharpest = 0;
            for (int j = 0; j < arms.Count; j++)
            {
                if (j == k || !arms[j].Out || SignalPlan.Turn(arms, k, j) != SignalMoves.Right) continue;
                double delta = Math.IEEERemainder(arms[j].Heading - (arms[k].Heading + Math.PI), 2 * Math.PI);
                if (target < 0 || delta < sharpest) (target, sharpest) = (j, delta);
            }
            if (target < 0 || exterior[target].Arm.InsideLights || !exterior[target].Arm.Mouth.CarriesBikesAway) continue;
            arms[k] = arms[k] with { BikeRightOnRed = true };
            stats.RidersRightOnRed++;
        }
    }

    /// <summary>
    /// Where a tram lane crossing the stop line <paramref name="lateral"/> m right of the arm's axis lies beside the arriving car lanes
    /// of <paramref name="mouth"/> (#1161, <see cref="SignalArm.TramSide"/>): -1 left of them all, +1 right, 0 among them.
    /// </summary>
    public static sbyte TramSide(Section mouth, double lateral)
    {
        double x = mouth.CarriagewayLeft, left = double.NaN, right = double.NaN;
        for (int k = Math.Max(0, mouth.FirstCarriageway); k < mouth.Strips.Count; k++)
        {
            var strip = mouth.Strips[k];
            if (strip.IsCarLane && strip.Way == StripWay.In)
            {
                if (double.IsNaN(left)) left = x;
                right = x + strip.Width;
            }
            x += strip.Width;
        }
        return double.IsNaN(left) ? (sbyte)0 : lateral < left ? (sbyte)-1 : lateral > right ? (sbyte)1 : (sbyte)0;
    }

    /// <summary>A tram head's own pole stands this far right of its track's centre (m): past a tram's side (1.2 m) and its sway.</summary>
    public const double TramPoleAside = 1.7;

    /// <summary>...and at least this far off the carriageway's kerb (m).</summary>
    public const double TramPoleKerb = 0.5;

    /// <summary>
    /// Where a tram head's own pole stands across its arm (#1161, m right of the axis) for a track crossing the stop line
    /// <paramref name="lateral"/> m right of it, beside a carriageway from <paramref name="left"/> to <paramref name="right"/>:
    /// <see cref="TramPoleAside"/> right of the track, where that is off the carriageway (a reservation between the track and the
    /// cars, a bed's far side); null where it would stand in the carriageway (a track in the street: the kerb pole then).
    /// </summary>
    public static double? TramPoleSpot(double left, double right, double lateral)
    {
        double at = lateral + TramPoleAside;
        return at < left - TramPoleKerb || at > right + TramPoleKerb ? at : null;
    }

    /// <summary>OSM's uncontrolled walkers' crossings of a tram track (#1176), LV95: a middle stage within <see cref="UncontrolledReach"/> stays unlit.</summary>
    /// <summary>A run's walkers' crossings over a tram track left without lights, per thread (#1508: frames run side by side).</summary>
    internal static List<Vec2> UncontrolledTramCrossings { get => _uncontrolled ?? []; set => _uncontrolled = value; }
    [ThreadStatic] private static List<Vec2>? _uncontrolled;

    /// <summary>OSM's walkers' crossings over a tram track left without lights (#1176: railway=tram_crossing, crossing=uncontrolled).</summary>
    internal static List<Vec2> UncontrolledCrossings(OsmNodesReader? nodes) => nodes is null ? [] : nodes.All.Where(e => e.Kind == OsmNodesReader.NodeKind.Crossing
        && e.Value == "uncontrolled" && e.Tags.GetValueOrDefault("railway") == "tram_crossing").Select(e => new Vec2(e.E, e.N)).ToList();

    private const double UncontrolledReach = 12;

    /// <summary>A refuge between a carriageway and the tram bed (#1179): at most and at least this wide (m), and running on this far past its crosswalk either way (room for its pole).</summary>
    private const double RefugeMost = 4, RefugeLeast = 1.5, RefugeBeyond = 2.5;

    /// <summary>An island's own pole for a middle stage stands this far out along the arm past its zebra's edge (m).</summary>
    private const double IslandPoleBack = 1.2;

    /// <summary>A leaving carriageway's crossing's own pole stands this far out of its kerb (m).</summary>
    private const double KerbPoleOut = 0.5;

    /// <summary>The unlit middle stages of each signal written (#1176): their walkers' lines go with the signal's, no group (255).</summary>
    internal static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SignalPlan, List<(Vec2 A, Vec2 B)>> UnlitStages = new();

    /// <summary>A shared-arrow plan's turns for the region report (#2246): an arrow green with its own ball is an advance, else a dual left.</summary>
    private static void CountShared(SignalPlan plan, LayoutWriteStats stats)
    {
        bool any = false, brt = false;
        for (int g = 0; g < plan.Groups.Count; g++)
        {
            var group = plan.Groups[g];
            // (a bus transit group under these rules is a BRT road's centre lane's: kerb-side buses go on the car ball)
            if (group is { Kind: SignalGroupKind.Transit, Bus: true }) brt = true;
            if (group.Kind == SignalGroupKind.RightArrow) { stats.SharedRightArrows++; any = true; }
            if (group.Kind != SignalGroupKind.LeftArrow) continue;
            any = true;
            if (group.OwnHead) { stats.SharedBrtLefts++; brt = true; continue; }
            int ball = plan.HeadsOf(group.Arm).Ball;
            bool withBall = ball >= 0 && group.Intervals.Any(iv => iv.Aspect == SignalAspect.Green
                && plan.Groups[ball].Intervals.Any(b => b.Aspect == SignalAspect.Green && b.From < iv.To - 0.05f && b.To > iv.From + 0.05f));
            if (withBall) stats.SharedAdvanceLefts++;
            else stats.SharedDualLefts++;
        }
        if (brt) stats.SharedBrtJunctions++;
        if (any) stats.SharedProtected++;
        else stats.SharedPermissive++;
    }

    /// <summary>
    /// A plan with a riders' group that never turns green fails, and a failed plan leaves the junction without its lights. So the
    /// riders' own groups go, in steps, until none is left without green, each step only where the last was not enough: their
    /// through signals first (they follow the cars'), then their own right turns and their one group off a lone lane (#1165,
    /// #1184), last their own left turns from a bike box (#3262: Acacias, a box's left-turn group finding no phase at a node
    /// beside a merged core). The riders then follow the cars' heads, which is what a junction without those groups shows.
    /// </summary>
    public static SignalPlan WithoutRidersNeverGreen(List<SignalArm> arms, SignalPlan plan, Func<SignalPlan> build, LayoutWriteStats? stats = null, string? where = null)
    {
        static bool RidersNeverGreen(SignalPlan p) => p.Validate().Any(e => e.Contains("(Bike arm"));
        Func<SignalArm, SignalArm>[] steps =
        [
            a => a with { BikeSignal = false },
            a => a with { RiderRight = false, RiderAll = false },
            a => a with { RiderLeft = false },
        ];
        for (int s = 0; s < steps.Length && RidersNeverGreen(plan); s++)
        {
            for (int k = 0; k < arms.Count; k++) arms[k] = steps[s](arms[k]);
            plan = build();
            if (s == steps.Length - 1 && !RidersNeverGreen(plan))
            {
                if (stats is not null) Interlocked.Increment(ref stats.RiderLeftsDropped);
                if (where is not null) Console.Error.WriteLine($"  [lights] (#3262): {where}: kept by dropping its riders' left-turn groups");
            }
        }
        return plan;
    }

    private static SignalPlan? WriteSignals(JunctionPlan jp, RoadGenResult result, Dictionary<TileId, List<RoadSignal>> signals,
        Dictionary<TileId, List<RoadApproach>> approaches, Cantons? cantons, SignalStats signalStats, LayoutWriteStats stats,
        Dictionary<TileId, List<RoadPointProp>> signs, Func<Vec2, bool> clear, Func<Vec2, bool>? building = null,
        IReadOnlyDictionary<(int Arm, TransitMode Mode), (SignalMoves Moves, double Lateral)>? transit = null, GantryContext? gantries = null,
        Dictionary<TileId, List<RoadAreaProp>>? areas = null, Func<Vec2, string?>? why = null)
    {
        var net = result.Network;
        var home = Plane.TileAt(jp.Centre.X, jp.Centre.Y);
        var arms = new List<SignalArm>();
        var exterior = new List<ArmExterior>();
        foreach (var a in jp.Arms)
        {
            var ex = jp.Exterior.First(x => x.Arm == a);
            exterior.Add(ex);
            var mouth = a.Mouth;
            var ins = mouth.CarLanes(StripWay.In).Select(l => l.Strip).ToList();
            bool approach = ins.Count > 0 && ex.CarStop is not null, leaves = mouth.CarLanes(StripWay.Out).Any();
            var info = InfoOf(net.Links[a.LinkId]);
            bool urban = mouth.KerbLeftCm > 0 || mouth.KerbRightCm > 0;
            // riders get their own signal on a path, or on a bike lane kerbside of a right pocket (layout a); layout (b)'s right-turn
            // bike lane at the kerb a group of its own, turning right only (#1165, the user; #854: as the through riders' it held the
            // right arrow back)
            int last = mouth.LastCarriageway;
            bool path = mouth.Strips.Skip(last + 1).Any(x => x.Kind == StripKind.Path);
            bool kerbside = a.HasRight && last >= 0 && mouth.Strips[last] is { Kind: StripKind.BikeLane, Way: StripWay.In } kerbLane
                && kerbLane.Moves != SignalMoves.Right;
            // the bike lane between the through lane and the right pocket (layout b): no conflict with that pocket's arrow (#979)
            bool between = a.HasRight && !kerbside && mouth.Strips.Any(x => x.Kind == StripKind.BikeLane && x.Way == StripWay.In && x.Moves != SignalMoves.Right && x.Moves != SignalMoves.Left);
            bool riderRight = approach && mouth.Strips.Any(x => x is { Kind: StripKind.BikeLane, Way: StripWay.In, Moves: SignalMoves.Right });
            // a lone bike lane serving all the riders' moves into a bike box (#1184): one bike group with them all
            var bikesIn = mouth.Strips.Where(x => x is { Kind: StripKind.BikeLane, Way: StripWay.In }).ToList();
            bool riderAll = approach && bikesIn.Count == 1 && bikesIn[0].Stop == BikeStop.Box
                && (bikesIn[0].Moves & SignalMoves.Left) != 0 && bikesIn[0].Moves != SignalMoves.Left;
            // a two-stage crossing's halves (#1030): from where its walkers set off on the arriving side to the island, from the
            // island to the departing side, as they are timed (ConflictTimes.WalkSpan)
            var zebra = ex.Bars.FirstOrDefault(b => b.Kind == BarKind.Crosswalk);
            var (halfIn, halfOut) = ex.StageIsland is var (il, ir) && zebra is not null && ConflictTimes.WalkSpan(a, zebra) is var (wf, wt)
                ? ((float)(wt - ir), (float)(il - wf)) : (0f, 0f);
            // the queue each lane holds behind its line (#982): a pocket over its storage, a lane of the street's own (the through
            // lane, a turn lane from OSM's lanes) back along the street to the junction behind; at least a car
            double stop = ex.CarStop ?? 0;
            float Room(double m) => approach ? (float)Math.Max(SignalPlan.CarSpacing, m - stop) : 0f;
            double Run(PocketRule rule) => a.Openings.Where(o => rule.Owns(o.Id)).Select(o => o.Storage).DefaultIfEmpty(a.Length).Max();
            arms.Add(new SignalArm(a.Heading, approach, leaves, ins.Any(l => l.Moves == SignalMoves.Left), ins.Any(l => l.Moves == SignalMoves.Right),
                Pedestrians: ex.Crosswalk is not null, BikeSignal: approach && (path || kerbside) && !riderAll, SpeedKmh: urban ? 50 : 60,
                CrossingM: (float)(mouth.CarriagewayWidth), Rank: (byte)Math.Clamp(info is { } i ? PriorityPlanner.Rank(i) / 4 : 1, 1, 255),
                Banned: approach ? a.Wants.Banned : SignalMoves.None, BikeBetween: between,
                StorageM: Room(a.Length), LeftStorageM: Room(Run(PocketRules.Left)), RightStorageM: Room(Run(PocketRules.Right)),
                HalfInM: halfIn, HalfOutM: halfOut, RiderBox: ex.Bars.Any(b => b.Kind == BarKind.BikeBox),
                TramMoves: transit?.GetValueOrDefault((arms.Count, TransitMode.Tram)).Moves ?? SignalMoves.None,
                TramSide: transit is not null && transit.TryGetValue((arms.Count, TransitMode.Tram), out var tram) ? TramSide(mouth, tram.Lateral) : (sbyte)0, RiderRight: riderRight,
                RiderAll: riderAll,
                // a bus lane's buses (#1107): their transit groups, on their side of the cars as a tram's (TramSide keys on the place alone)
                BusMoves: transit?.GetValueOrDefault((arms.Count, TransitMode.Bus)).Moves ?? SignalMoves.None,
                BusSide: transit is not null && transit.TryGetValue((arms.Count, TransitMode.Bus), out var bus) ? TramSide(mouth, bus.Lateral) : (sbyte)0,
                // a big junction's approaches have two through lanes at least (#2246: Ontario's protected lefts)
                ThroughLanes: (byte)Math.Min(255, ins.Count(l => (l.Moves & SignalMoves.Through) != 0))));
        }
        if (arms.Count(x => x.In) < 2) return null;
        RidersRightOnRed(jp, arms, exterior, stats);
        // a crossing over a divided road with its tram on the central reservation (#1176, the user: "a multi step crossing with
        // islands on both sides of the center running tram lanes"): each carriageway's crossing its own group, and between their
        // islands a middle stage over the tracks, lit (a group of its own, stopped only by the trams over it) or, where OSM maps the
        // walkers' crossing of the tracks uncontrolled, unlit (the walkers give way to the trams: no group, a line of its own)
        var unlitStages = new List<(Vec2 A, Vec2 B)>();
        var stageOf = new Dictionary<int, (int Twin, Vec2 A, Vec2 B)>();
        for (int k = 0; k < arms.Count; k++)
        {
            if (!arms[k].In || !arms[k].Pedestrians || arms[k].TramSide >= 0) continue;
            int twin = Enumerable.Range(0, arms.Count).FirstOrDefault(x => x != k && arms[x].Out && !arms[x].In && arms[x].Pedestrians
                && Math.Abs(Math.IEEERemainder(arms[x].Heading - arms[k].Heading, 2 * Math.PI)) < Math.PI / 6, -1);
            if (twin < 0 || ConflictTimes.MiddleStage(jp, jp.Arms[k], jp.Arms[twin]) is not var (sa, sb)) continue;
            stageOf[k] = (twin, sa, sb);
            var mid = (sa + sb) * 0.5;
            if (UncontrolledTramCrossings.Any(u => u.DistanceTo(mid) < UncontrolledReach)) { unlitStages.Add((sa, sb)); stats.StagesUnlit++; continue; }
            arms[k] = arms[k] with { MiddleM = (float)sa.DistanceTo(sb) };
            stats.StagesLit++;
        }
        string? canton = cantons?.CodeAt(jp.Centre.X, jp.Centre.Y);
        bool amber = PedestrianAmber(canton), tramT = RomandyTramHead(canton, jp.Centre.X);
        // North American heads across the junction where the place's rules say so (#2223, Ontario P6a): walkers' heads of two
        // aspects (walking person, hand), no bike heads or riders' groups (OTM Book 12 has none at London's junctions)
        bool farSide = Plane.Rules(home).SignalHeads == SignalHeadSide.FarSide;
        if (farSide)
        {
            (amber, tramT) = (false, false);
            for (int k = 0; k < arms.Count; k++)
                arms[k] = arms[k] with { BikeSignal = false, BikeRightOnRed = false, RiderRight = false, RiderAll = false, RiderLeft = false };
        }
        uint seed = (uint)(long)Math.Round(jp.Centre.X) * 73856093u ^ (uint)(long)Math.Round(jp.Centre.Y) * 19349663u;
        var timing = Plane.Rules(Plane.TileAt(jp.Centre.X, jp.Centre.Y)).Timing;   // #2231
        var plan = SignalPlan.Build(arms, seed, amber, tramT, timing);
        // a kerbside bike lane keeps its signal only where a phase holds the right arrow while its riders go; a bike group that
        // finds no phase goes without its signal, not the junction without its plan (as the old layout)
        for (int k = 0; k < arms.Count; k++)
            if (arms[k].BikeSignal && !plan.ThroughWithRightHeld(k) && exterior[k].Arm.HasRight)
            {
                arms[k] = arms[k] with { BikeSignal = false };
                plan = SignalPlan.Build(arms, seed, amber, tramT, timing);
            }
        // riders who follow the cars' lights (a bike lane with no signal of its own, a left-turn bike lane) and whose slow clearing
        // would lengthen their cars' conflict times by more than LongRiders get a bike group of their own, which can end earlier
        // (the user, #979: only where it is long)
        if (!farSide && jp.Core is { } ridersCore && ridersCore.Connectors.Any(c => c.Kind == ConnectorKind.Bike))
        {
            int GroupOfPath(Connector c) => PathGroup(plan, jp.Arms.FindIndex(x => x.Arm == c.FromArm), c.Move, c.Kind);
            bool Shared(ConflictTimes.Line l) => l.Mover == ConflictTimes.Mover.Bike && plan.Groups[l.Group].Kind != SignalGroupKind.Bike;
            var with = ConflictTimes.Of(jp, plan, [], GroupOfPath);
            var without = ConflictTimes.Of(jp, plan, [], GroupOfPath, l => !Shared(l));
            bool rebuild = false;
            foreach (var c in ridersCore.Connectors.Where(c => c.Kind == ConnectorKind.Bike))
            {
                int k = jp.Arms.FindIndex(x => x.Arm == c.FromArm), g = GroupOfPath(c);
                if (k < 0 || g < 0 || plan.Groups[g].Kind == SignalGroupKind.Bike) continue;
                float most = 0;
                for (int h = 0; h < plan.Groups.Count; h++)
                    if (!float.IsNaN(with[g, h])) most = Math.Max(most, with[g, h] - (float.IsNaN(without[g, h]) ? 0f : without[g, h]));
                if (most <= LongRiders) continue;
                if (c.Move == SignalMoves.Left && !arms[k].RiderLeft) { arms[k] = arms[k] with { RiderLeft = true }; rebuild = true; }
                else if (c.Move != SignalMoves.Left && !arms[k].BikeSignal) { arms[k] = arms[k] with { BikeSignal = true }; rebuild = true; }
            }
            if (rebuild) { plan = SignalPlan.Build(arms, seed, amber, tramT, timing); stats.RiderGroups++; }
        }
        plan = WithoutRidersNeverGreen(arms, plan, () => SignalPlan.Build(arms, seed, amber, tramT, timing), stats,
            FormattableString.Invariant($"node {jp.Node} at {jp.Centre.X:F1},{jp.Centre.Y:F1}"));

        // a two-stage crossing whose island wait the cycle cannot keep (3 s longer at most) crosses in one go, as without the
        // island: never worse (#1030, the user; Geneva: a junction at its minimum greens missed the far half by 0.7 s)
        // (a two-stage crossing's halves: a tram reservation's stages, #1176, keep theirs, reported)
        var oneStage = plan.IslandWaits().Where(w => w.Wait > plan.Cycle * SignalPlan.IslandWaitShare + 0.1f
            && plan.Groups[w.Group].Half is CrossingHalf.Arriving or CrossingHalf.Departing).Select(w => plan.Groups[w.Group].Arm).Distinct().ToList();
        if (oneStage.Count > 0)
        {
            foreach (int k in oneStage)
            {
                arms[k] = arms[k] with { HalfInM = 0, HalfOutM = 0 };
                ExteriorPlanner.OneStage(exterior[k]);
            }
            plan = SignalPlan.Build(arms, seed, amber, tramT, timing);
            stats.TwoStageDropped += oneStage.Count;
        }
        if (plan.Validate() is { Count: > 0 })
        {
            stats.SignalsInvalid++;
            // (#3262) never silently: a junction whose plan fails goes without its lights, so say where and why
            Console.Error.WriteLine(FormattableString.Invariant(
                $"  [WARN] lights (#3262): node {jp.Node} at {jp.Centre.X:F1},{jp.Centre.Y:F1}: signal plan invalid ({string.Join("; ", plan.Validate())}); written without its lights"));
            if (stats.InvalidAt.Count < 5) stats.InvalidAt.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{jp.Centre.X:F0},{jp.Centre.Y:F0}{(arms.Any(a => a.TramMoves != SignalMoves.None) ? " (trams)" : "")}{(arms.Any(a => a.BusMoves != SignalMoves.None) ? " (buses)" : "")}: {plan.Validate()[0]}"));
            return null;
        }
        plan.ArrowPlates = ArrowPlates(canton);
        stats.TwoStage += arms.Count(x => x.TwoStage);
        stats.RiderRights += plan.Groups.Count(g => g is { Kind: SignalGroupKind.Bike, Moves: SignalMoves.Right });
        stats.RiderBoxes += Enumerable.Range(0, arms.Count).Count(k => arms[k].RiderBox && plan.Groups.Any(g => g.Kind == SignalGroupKind.Bike && g.Arm == k && g.Moves == SignalMoves.Left));
        stats.RiderBoxAll += plan.Groups.Count(SignalPlan.BoxRiders);
        if (plan.Timing.SharedArrows) CountShared(plan, stats);
        plan.PoleColour = farSide ? SignalPoleColour.Galvanised : PoleColour(canton);
        plan.FarSide = farSide;

        float SampleAt(ArmPlan a, Vec2 p) => net.Links[a.LinkId].Tag is Source s ? s.SampleHeight(p) : 0f;
        var stops = new float[arms.Count * 3];
        var poles = new List<SignalPole>();
        var overheads = new List<SignalOverhead>();
        var gantryList = new List<SignGantry>();
        var records = new List<(int Arm, Vec2 At, double Stop)>();
        var blockedBy = new Dictionary<int, string>();   // (#3395) what kept each approach's main pole off every spot it tried
        // (#3395) an approach whose car heads went on a fallback: the line names it and what kept its main pole off the kerb
        void Fallback(int arm, string what) => Console.Error.WriteLine(FormattableString.Invariant(
            $"  [info] lights (#3395): node {jp.Node} at {PlaceAt(jp.Centre)}: approach {arm}'s car heads on {what} ({blockedBy.GetValueOrDefault(arm, "no spot tried")} blocked its main pole)"));
        for (int k = 0; k < arms.Count; k++)
        {
            var ex = exterior[k];
            var a = ex.Arm;
            double m0 = jp.Core!.Mouths.First(m => m.Arm == a.Arm).Station;
            var axis = a.Axis!;
            Vec2 P(double s, double o) => axis.At(m0 + s, o);
            if (arms[k].In && ex.CarStop is { } stop)
            {
                var sec = ExteriorPlanner.SectionAt(a, stop);
                var runs = ExteriorPlanner.Runs(sec, x => x.IsCarLane && x.Way == StripWay.In);
                var at = P(stop, (runs.Min(r => r.Left) + runs.Max(r => r.Right)) * 0.5);
                var local = Local(home, [at], p => SampleAt(a, p), 0f);
                Array.Copy(local, 0, stops, k * 3, 3);
                records.Add((k, at, stop));
            }
            else for (int j = 0; j < 3; j++) stops[k * 3 + j] = float.NaN;
            var u = axis.DirAt(m0);
            var right = axis.RightAt(m0);
            (Vec2 Foot, float Y)? mainFoot = null, leftFoot = null, refugeFoot = null;   // for an overhead structure (#1037)
            (int From, int Count) mainSigns = (0, 0);   // the main pole's priority signs, moved out onto a post standing on it
            foreach (var p in ex.Poles)
            {
                // the foot (the old layout's PlacePole, #350/#711, restored by #1000): on the refuge; else half a metre out of the kerb,
                // the main pole past the approach's path where that path stops at its own line (riders wait beside it, it is not
                // between them and the road), never on a path; stepping out, then back along the arm, until clear of every
                // carriageway, junction, widening strip and building; none where nothing is clear
                Vec2 foot;
                float lift;
                if (p.OnRefuge && ex.Refuge is { } rf)
                {
                    // in the middle of the island where it stands (#1000)
                    var (il, ir) = ex.Islands.Count > 0 ? ExteriorPlanner.IslandEdges(a, p.Station) ?? (rf.Left, rf.Right) : (rf.Left, rf.Right);
                    foot = P(p.Station, (il + ir) * 0.5);
                    lift = 0.12f;
                }
                else if (ClearFoot(p, ex, a, P, clear) is var (spot, kerbLift)) (foot, lift) = (spot, kerbLift);
                else
                {
                    stats.PolesRejected++;
                    // (#1709) what kept a main pole off every spot it tried
                    if (why is not null && arms[k].In && (p.Flags & SignalPoleFlags.Main) != 0)
                    {
                        var blocks = new SortedSet<string>(StringComparer.Ordinal);
                        ClearFoot(p, ex, a, P, q => { if (why(q) is { } b) blocks.Add(b); return false; });
                        string key = blocks.Count == 0 ? "no spot tried" : string.Join("+", blocks);
                        stats.MainPolesBlocked[key] = stats.MainPolesBlocked.GetValueOrDefault(key) + 1;
                        blockedBy[k] = key;
                    }
                    continue;
                }
                var local = Local(home, [foot], q => SampleAt(a, q), lift);
                // car heads face the arriving drivers; a pedestrian head faces across its crossing
                // the second pole carries the left arrow where a lane turns left only (the check: every such arm has one)
                // (on the island where there is one, the left kerb's pole keeping the walkers' head alone, #1000)
                var flags = p.Flags | (!p.RightKerb && (p.OnRefuge || ex.Refuge is null) && arms[k].LeftPocket ? SignalPoleFlags.Second : SignalPoleFlags.None);
                if (!arms[k].In) flags &= ~(SignalPoleFlags.Main | SignalPoleFlags.Second);
                // (far side, #2223: the corner poles keep their walkers' heads; the cars' heads stand across the junction)
                if (farSide && (flags &= ~(SignalPoleFlags.Main | SignalPoleFlags.Second)) == SignalPoleFlags.None) continue;
                var pole = new SignalPole(local[0], local[1], local[2], Heading(home, foot, u), Heading(home, foot, p.RightKerb ? -right : right), (byte)k, flags);
                poles.Add(pole);
                if (p.OnRefuge) refugeFoot = (foot, local[1]);
                else if (p.RightKerb) mainFoot = (foot, local[1]);
                else leftFoot = (foot, local[1]);
                stats.Poles++;
                // the approach's priority signs for when the lights are off (#121) on its main pole: below the heads, or above them
                // where a bike head takes the room below (the old layout's, #350/#711)
                if ((flags & SignalPoleFlags.Main) == 0) continue;
                mainSigns = (Get(signs, home).Count, ex.Signs.Count(x => x.OnMainPole));
                bool bikeHead = plan.Groups.Any(g => g.Kind == SignalGroupKind.Bike && g.Arm == k && g.Moves != SignalMoves.Left);
                bool pedHead = (flags & SignalPoleFlags.Pedestrian) != 0 && plan.Groups.Any(g => g.Kind == SignalGroupKind.Pedestrian && g.Arm == k);
                foreach (var sign in ex.Signs.Where(x => x.OnMainPole))
                {
                    float top = bikeHead ? (pedHead ? CarHeadsTopAbovePedestrian : CarHeadsTop) + SignAboveHeads + RoadSigns.PlateHeight(sign.Type, sign.Variant)
                        : SignOnPoleTop;
                    Get(signs, home).Add(new RoadPointProp(sign.Type, sign.Variant, PropFlags.Solid | PropFlags.OnSignalPole, pole.X, pole.Y, pole.Z,
                        pole.CarHeading, top));
                    stats.SignsOnPoles++;
                }
            }
            if (farSide) continue;   // no near-side fallback, gantry or Swiss overhead (#2223)
            // (#1709) no spot on the right kerb is clear (a crossing road's carriageway, a core, a building): the approach's main head
            // goes on its left, the second head's place (SSV Art. 68: heads stand on the right and may be repeated on the left;
            // a head on neither side leaves the drivers without one): on the left pole, else a pole of its own at the left kerb
            if (arms[k].In && mainFoot is null && ex.Poles.FirstOrDefault(q => q.RightKerb && (q.Flags & SignalPoleFlags.Main) != 0) is { } wanted)
            {
                int leftPole = poles.FindLastIndex(q => q.Arm == k);
                if (leftPole >= 0 && (leftFoot is not null || refugeFoot is not null))
                {
                    poles[leftPole] = poles[leftPole] with { Flags = poles[leftPole].Flags | SignalPoleFlags.Second };
                    stats.MainHeadsLeft++;
                }
                else if (ClearFoot(wanted with { RightKerb = false, Flags = 0 }, ex, a, P, clear) is var (lf2, lLift2))
                {
                    var local = Local(home, [lf2], q => SampleAt(a, q), lLift2);
                    poles.Add(new SignalPole(local[0], local[1], local[2], Heading(home, lf2, u), Heading(home, lf2, right), (byte)k, SignalPoleFlags.Second));
                    leftFoot = (lf2, local[1]);
                    stats.Poles++;
                    stats.MainHeadsLeft++;
                }
                else if (NearestClear(P(wanted.Station, ExteriorPlanner.SectionAt(a, wanted.Station).CarriagewayRight + PoleClear), clear) is { } near)
                {
                    // last, the clear spot nearest the right kerb's (a median, a corner of a core several streets share)
                    var local = Local(home, [near], q => SampleAt(a, q), 0f);
                    poles.Add(new SignalPole(local[0], local[1], local[2], Heading(home, near, u), Heading(home, near, -right), (byte)k, SignalPoleFlags.Main));
                    mainFoot = (near, local[1]);
                    stats.Poles++;
                    stats.MainHeadsNear++;
                }
                else if (ex.Refuge is { } rf3 && refugeFoot is null)
                {
                    // (#3395) then on the refuge in front of the line, as Swiss junctions have them: the island's middle there
                    var (il, ir) = ex.Islands.Count > 0 ? ExteriorPlanner.IslandEdges(a, wanted.Station) ?? (rf3.Left, rf3.Right) : (rf3.Left, rf3.Right);
                    var at = P(wanted.Station, (il + ir) * 0.5);
                    var local = Local(home, [at], q => SampleAt(a, q), 0.12f);
                    poles.Add(new SignalPole(local[0], local[1], local[2], Heading(home, at, u), Heading(home, at, right), (byte)k, SignalPoleFlags.Main));
                    refugeFoot = (at, local[1]);
                    stats.Poles++;
                    stats.MainHeadsRefuge++;
                    Fallback(k, "a pole on the refuge");
                }
                else if (MastArmBack(ex, a, wanted, (byte)k, P, u, right, home, q => SampleAt(a, q), clear) is var (mast, back))
                {
                    // (#3395) last, a mast arm over the arriving lanes from a clear spot further back along a kerb
                    overheads.Add(mast);
                    stats.MainHeadsMastArm++;
                    Fallback(k, FormattableString.Invariant($"a mast arm {back:F1} m further back"));
                    continue;   // its heads are the approach's: no gantry or second overhead over them
                }
                else stats.MainHeadsNone++;
            }
            // the far kerb's foot found as a pole's where no pole stands there: for an overhead structure or a gantry
            if (arms[k].In && (ex.Overhead.Count > 0 || gantries is not null) && leftFoot is null && ex.Poles.Count > 0
                && ClearFoot(new PoleSpot(ex.Poles[0].Station, RightKerb: false, OnRefuge: false, 0), ex, a, P, clear) is var (lf, lLift))
                leftFoot = (lf, Local(home, [lf], q => SampleAt(a, q), lLift)[1]);
            // a gantry of lane signs with a head in each lane's band (#1110): where SITG has one (Geneva) or the rule wants one; the
            // approach then has no other overhead heads
            if (arms[k].In && gantries is not null && ex.CarStop is { } gStop
                && PlaceGantry(gantries, jp, ex, (byte)k, gStop, P, u, right, mainFoot, leftFoot, canton, net, home, q => SampleAt(a, q), clear, result, stats) is { } gantry)
            {
                gantryList.Add(gantry);
                continue;
            }
            // the heads over its lanes (#1037): on a mast arm, a portal or a tram street's span wire
            if (arms[k].In && ex.Overhead.Count > 0)
            {
                bool tram = net.Links[a.LinkId].Tag is Source { Line.Osm.Tram: true };   // OSM railway=tram along the arm
                if (PlaceOverhead(ex, (byte)k, P, u, right, mainFoot, leftFoot, refugeFoot, tram, home, q => SampleAt(a, q), clear, building, stats) is { } o)
                {
                    overheads.Add(o);
                    // a post on the main pole carries its signs: their plates out in front of its face (the user)
                    var list = Get(signs, home);
                    for (int i = mainSigns.From; i < mainSigns.From + mainSigns.Count && i < list.Count; i++)
                        if (o.StandsOn(list[i].X, list[i].Z))
                        {
                            var p0 = list[i];
                            float shift = SignalOverhead.PostHalf - RoadSigns.PoleDiameter * 0.5f;
                            list[i] = p0 with { X = p0.X - MathF.Sin(p0.Heading) * shift, Z = p0.Z - MathF.Cos(p0.Heading) * shift };
                        }
                }
            }
        }
        if (farSide) FarSideHeads(jp, exterior, arms, plan, home, clear, poles, overheads, stats, SampleAt, Get(signs, home));   // #2223
        // the trams' heads (#1161, the user: "as long as it sits at least on the right of the stop line, the closer the better (if
        // there is an island)"): on a pole of their own right of the tram's stop line, as close to its track as the tram allows, where
        // that spot is off the carriageway and clear (a central reservation, a bed's side); else on the arm's pole nearest to the
        // right of the track (the right kerb's main pole). A repeat left of its line where the cars have one (the user: "a tram head
        // can be on the left pole, just like for cars. It's just not mandatory"): on the approach's repeater pole (#1057's rule)
        // a bus lane's heads by the same rule (#1107): a kerb lane's on the main pole right of it; a lane no pole stands right of (a
        // one-way out with a contraflow lane in: no main pole) on a pole of its own past the kerb right of it
        // (the pole flag is the arm's: each flagged pole carries all its transit groups' heads, trams' and buses')
        foreach (var ((k, mode), (moves, lateral)) in transit ?? new Dictionary<(int, TransitMode), (SignalMoves, double)>())
        {
            bool bus = mode == TransitMode.Bus;
            int groups = plan.Groups.Count(g => g.Kind == SignalGroupKind.Transit && g.Bus == bus && g.Arm == k);
            if (moves == SignalMoves.None || groups == 0) continue;
            if (bus) stats.BusGroups += groups; else stats.TramGroups += groups;
            var ex = exterior[k];
            var a = ex.Arm;
            double m0 = jp.Core!.Mouths.First(m => m.Arm == a.Arm).Station;
            var axis = a.Axis!;
            double stop = (bus ? ex.BusStop ?? ex.CarStop : ex.CarStop) ?? 0;
            var sec = ExteriorPlanner.SectionAt(a, stop);
            double own = TramPoleSpot(sec.CarriagewayLeft, sec.CarriagewayRight, lateral) ?? double.NaN;
            var foot = axis.At(m0 + stop, own);
            // (each pole's place across the arm, m right of its axis at the stop line)
            double Across(SignalPole p) => (new Vec2(p.X + Plane.West(home), Plane.North(home) - p.Z) - axis.At(m0 + stop, 0)).Dot(axis.RightAt(m0 + stop));
            for (int i = 0; i < poles.Count; i++)
                if (poles[i].Arm == k && (poles[i].Flags & SignalPoleFlags.Second) != 0 && Across(poles[i]) < lateral)
                    poles[i] = poles[i] with { Flags = poles[i].Flags | SignalPoleFlags.Transit };
            if (!double.IsNaN(own) && clear(foot))
            {
                AddOwn(foot);
                if (bus) stats.BusPolesOwn++; else stats.TramPolesOwn++;
                continue;
            }
            int best = -1;
            double near = double.MaxValue;
            for (int i = 0; i < poles.Count; i++)
                if (poles[i].Arm == k && Across(poles[i]) - lateral is var d and > -0.1 && d < near) (near, best) = (d, i);
            if (best < 0 && bus && axis.At(m0 + stop, sec.CarriagewayRight + TramPoleKerb) is var kerb && clear(kerb))
            {
                AddOwn(kerb);
                stats.BusPolesOwn++;
                continue;
            }
            if (best < 0) best = poles.FindIndex(p => p.Arm == k && (p.Flags & SignalPoleFlags.Main) != 0);
            if (best < 0) best = poles.FindIndex(p => p.Arm == k);
            if (best >= 0) poles[best] = poles[best] with { Flags = poles[best].Flags | SignalPoleFlags.Transit };
            else if (bus) stats.BusHeadsNone++;

            void AddOwn(Vec2 at)
            {
                var local = Local(home, [at], q => SampleAt(a, q), 0f);
                var u = axis.DirAt(m0);
                poles.Add(new SignalPole(local[0], local[1], local[2], Heading(home, at, u), Heading(home, at, axis.RightAt(m0)), (byte)k, SignalPoleFlags.Transit));
            }
        }
        // the middle stages' heads (#1176): on each island's pole, back to back with its carriageway crossing's head
        foreach (var (k, (twin, sa, sb)) in stageOf)
        {
            if (arms[k].MiddleM <= 0) continue;
            foreach (var (arm, end) in (ReadOnlySpan<(int, Vec2)>)[(k, sa), (twin, sb)])
            {
                int best = -1;
                double near = 4;
                for (int i = 0; i < poles.Count; i++)
                    if (poles[i].Arm == arm && (poles[i].Flags & SignalPoleFlags.Pedestrian) != 0
                        && new Vec2(poles[i].X + Plane.West(home), Plane.North(home) - poles[i].Z).DistanceTo(end) is var d && d < near) (near, best) = (d, i);
                if (best >= 0) { poles[best] = poles[best] with { Flags = poles[best].Flags | SignalPoleFlags.MiddleStage }; continue; }
                // (none there, a leaving carriageway's island: a pole of its own on the island beside the crossing, its head for the
                // carriageway's walkers facing its far kerb, the middle stage's back to back with it)
                var a = jp.Arms[arm];
                double m0 = jp.Core!.Mouths.First(m => m.Arm == a.Arm).Station;
                // (on the raised part of its refuge beside the crosswalk, #1179: the refuge is the pole's own ground)
                double past = ConflictTimes.Crosswalk(jp, a, left: false) is var (_, half, _) ? half + IslandPoleBack : 2 * IslandPoleBack;
                var foot = end + a.Axis!.DirAt(m0) * past;
                if (areas is null && !clear(foot)) continue;
                var local = Local(home, [foot], q => SampleAt(a, q), 0.12f);
                poles.Add(new SignalPole(local[0], local[1], local[2], Heading(home, foot, a.Axis.DirAt(m0)), Heading(home, foot, -a.Axis.RightAt(m0)), (byte)arm,
                    SignalPoleFlags.Pedestrian | SignalPoleFlags.MiddleStage));
                stats.Poles++;
            }
        }
        // a leaving carriageway's crossing (a divided road's exit, a one-way street out, #1179: "they 'cover' the tram tracks, but not
        // one of the exit roads"): its walkers' heads at both ends, each facing the walkers about to cross from the other, where no
        // pole of its stands there (an arm with no approach has none of its own)
        for (int k = 0; k < arms.Count; k++)
        {
            if (arms[k].In || !arms[k].Pedestrians || !plan.Groups.Any(g => g is { Kind: SignalGroupKind.Pedestrian, Half: CrossingHalf.Whole } && g.Arm == k)) continue;
            var a = jp.Arms[k];
            double m0 = jp.Core!.Mouths.First(m => m.Arm == a.Arm).Station;
            foreach (bool left in (ReadOnlySpan<bool>)[true, false])
            {
                if (ConflictTimes.Crosswalk(jp, a, left) is not var (sm, half, kerb)) continue;
                var end = a.Axis!.At(sm, kerb);
                bool has = poles.Any(q => q.Arm == k && (q.Flags & SignalPoleFlags.Pedestrian) != 0
                    && new Vec2(q.X + Plane.West(home), Plane.North(home) - q.Z).DistanceTo(end) < half + IslandPoleBack + 2.5);
                if (has) continue;
                // (on a tram reservation's refuge, its own ground: in from its kerb)
                bool refuge = !left && areas is not null && stageOf.Values.Any(v => v.Twin == k);
                var foot = a.Axis.At(sm + half + IslandPoleBack, left ? kerb - KerbPoleOut : kerb + KerbPoleOut);
                if (!refuge && !clear(foot)) continue;
                var local = Local(home, [foot], q => SampleAt(a, q), 0.12f);
                var right = a.Axis.RightAt(m0);
                poles.Add(new SignalPole(local[0], local[1], local[2], Heading(home, foot, a.Axis.DirAt(m0)), Heading(home, foot, left ? right : -right), (byte)k, SignalPoleFlags.Pedestrian));
                stats.Poles++;
                stats.ExitCrossingPoles++;
            }
        }
        if (unlitStages.Count > 0) UnlitStages.AddOrUpdate(plan, unlitStages);
        // the refuges the stages meet on (#1179, the user: paved, kerbed, the walkers' waits on them): on the reservation beside each
        // carriageway's crosswalk, from its kerb to the tram bed's clearance, raised either side of the crosswalk, flush across it
        if (areas is not null)
            foreach (var (k, (twin, sa, sb)) in stageOf)
            {
                double kerbToKerb = sa.DistanceTo(sb) + 2 * ConflictTimes.IslandIn;
                double width = Math.Min(RefugeMost, (kerbToKerb - 2 * (RoadFormat.TrackOffset(RoadFlags.Tramway | RoadFlags.DoubleTrack) + TramPoleAside)) / 2);
                if (width < RefugeLeast) continue;
                foreach (var (arm, left) in (ReadOnlySpan<(int, bool)>)[(k, true), (twin, false)])
                {
                    var a = jp.Arms[arm];
                    if (ConflictTimes.Crosswalk(jp, a, left) is not var (sm, half, kerb)) continue;
                    double o0 = left ? kerb - width : kerb, o1 = left ? kerb : kerb + width;
                    double reach = half + RefugeBeyond;
                    var refugeHome = Plane.TileAt(a.Axis!.At(sm, (o0 + o1) / 2).X, a.Axis.At(sm, (o0 + o1) / 2).Y);
                    foreach (var (s0, s1, raised) in (ReadOnlySpan<(double, double, bool)>)[(sm - reach, sm - half, true), (sm - half, sm + half, false), (sm + half, sm + reach, true)])
                    {
                        var ring = new[] { a.Axis.At(s0, o0), a.Axis.At(s1, o0), a.Axis.At(s1, o1), a.Axis.At(s0, o1) };
                        Get(areas, refugeHome).Add(new RoadAreaProp
                        {
                            Type = raised ? AreaPropType.Island : AreaPropType.Pavement, Variant = (byte)(raised ? 2 : 0),
                            Flags = raised ? PropFlags.Solid : PropFlags.None, Height = raised ? 0.12f : 0f,
                            Vertices = Local(refugeHome, ring, q => SampleAt(a, q), 0f), Indices = [0, 1, 2, 0, 2, 3],
                        });
                    }
                    stats.StageRefuges++;
                }
            }
        var centre = Local(home, [jp.Centre], p => SampleAt(jp.Arms[0], p), 0f);
        var record = new RoadSignal { X = centre[0], Y = centre[1], Z = centre[2], Stops = stops, Plan = plan, Poles = poles };
        record.Overheads.AddRange(overheads);
        record.Gantries.AddRange(gantryList);
        // (#3395) never silently: an approach with a stop line and no car head facing it is named, with what kept its pole off
        // (far side, #2223: the heads stand on the other arms' corners, FarSideHeads counts its own misses)
        if (!farSide)
            foreach (var (k, at, _) in records)
            {
                if (record.HasCarHead(k)) continue;
                stats.ApproachesHeadless++;
                string reason = blockedBy.TryGetValue(k, out var b) ? $"its main pole found no clear spot ({b}), nor any spot within {NearReach:F0} m"
                    : exterior[k].Poles.Any(q => (q.Flags & SignalPoleFlags.Main) != 0) ? "its poles stand but none faces the drivers" : "no main pole planned";
                Console.Error.WriteLine(FormattableString.Invariant(
                    $"  [WARN] lights (#3395): node {jp.Node} at {PlaceAt(jp.Centre)}: approach {k} (line at {PlaceAt(at)}, out at {arms[k].Heading * 180 / Math.PI:F0} deg) has no car head facing it: {reason}"));
            }
        Get(signals, home).Add(record);
        short index = (short)(Get(signals, home).Count - 1);
        foreach (var (k, at, stop) in records)
            Get(approaches, home).Add(ApproachOf(exterior[k], at, stop, home, index, (byte)k, net, Served(plan, k), BusServed(plan, k)));
        stats.Signals++;
        signalStats.Junctions++;
        return plan;
    }

    /// <summary>The moves an arm's car groups let go (#1709): its car, left-arrow and right-arrow groups'.</summary>
    private static SignalMoves Served(SignalPlan plan, int arm)
    {
        var served = SignalMoves.None;
        foreach (var g in plan.Groups)
            if (g.Arm == arm && g.Kind is SignalGroupKind.Car or SignalGroupKind.LeftArrow or SignalGroupKind.RightArrow) served |= g.Moves;
        return served;
    }

    /// <summary>The moves an arm's bus groups let go (#1107): its bus lane's transit groups'.</summary>
    private static SignalMoves BusServed(SignalPlan plan, int arm)
    {
        var served = SignalMoves.None;
        foreach (var g in plan.Groups)
            if (g.Arm == arm && g is { Kind: SignalGroupKind.Transit, Bus: true }) served |= g.Moves;
        return served;
    }

    /// <summary>
    /// An approach's lane record (<c>LANE</c>, #353) as its transition lays the lanes out: every arriving car and bike lane at
    /// the cars' line left to right, offsets from the street's own arriving lane, each lane full from where it stops changing
    /// (out from the line) and starting where it leaves the street's normal section; riders' lanes stop at their own line.
    /// </summary>
    private static RoadApproach ApproachOf(ArmExterior ex, Vec2 at, double stop, TileId home, short signal, byte planArm, RoadNetwork net,
        SignalMoves served = SignalMoves.Left | SignalMoves.Through | SignalMoves.Right, SignalMoves busServed = SignalMoves.None)
    {
        var a = ex.Arm;
        var (centre, lanes) = ApproachLanes(ex, stop, served, busServed);
        float y = net.Links[a.LinkId].Tag is Source s ? s.SampleHeight(at) : 0f;
        var local = Local(home, [at], _ => y, 0f);
        return new RoadApproach
        {
            X = local[0], Y = local[1], Z = local[2], Heading = (float)Plane.AngleToTile(home, at, a.Heading), Signal = signal, SignalArm = planArm, Banned = a.Wants.Banned,
            LaneCentre = (float)centre, Lanes = lanes,
        };
    }

    /// <summary>
    /// An approach's lanes for its record (<see cref="ApproachOf"/>), and the street's own arriving lane's centre they are offset
    /// from: its arriving car, bike and bus lanes (#1107: <see cref="ApproachLaneKind.Bus"/>, its moves its transit groups'
    /// <paramref name="busServed"/>) at the cars' line <paramref name="stop"/>, left to right.
    /// </summary>
    public static (double Centre, List<ApproachLane> Lanes) ApproachLanes(ArmExterior ex, double stop,
        SignalMoves served = SignalMoves.Left | SignalMoves.Through | SignalMoves.Right, SignalMoves busServed = SignalMoves.None)
    {
        var a = ex.Arm;
        var sec = ExteriorPlanner.SectionAt(a, stop);
        double centre = a.Normal.CarLanes(StripWay.In).Select(l => a.Normal.Span(l.Index)).Select(s => (s.From + s.To) * 0.5).DefaultIfEmpty(0).First();
        var all = SignalMoves.None;
        foreach (var x in a.Mouth.CarLanes(StripWay.In)) all |= x.Strip.Moves;
        // (#1709) the arrows are the mouth's, lane by lane: a transition the street shares with the junction at its other end is
        // that junction's, seen mirrored, and its lanes there carry none (a left pocket's lane read every move, its plan an arrow)
        var mouthIn = a.Mouth.CarLanes(StripWay.In).Select(l => l.Strip.Moves).ToList();
        bool byMouth = mouthIn.Count == sec.Strips.Count(x => x.Way == StripWay.In && x.IsCarLane);
        int carIn = 0;
        var lanes = new List<ApproachLane>();
        for (int k = 0; k < sec.Strips.Count; k++)
        {
            var x = sec.Strips[k];
            if (x.Way != StripWay.In || !(x.IsCarLane || x.Kind == StripKind.BikeLane || x.IsBusLane)) continue;
            var (f, t) = sec.Span(k);
            var (full, from) = Reach(a, x.Id, stop);
            // a bus lane (#1107): the moves its transit groups let go (its lane's where they name none), its buses stopping at their line
            if (x.IsBusLane)
            {
                var buses = (x.Moves & busServed) is var both && both != SignalMoves.None ? both : busServed != SignalMoves.None ? busServed : x.Moves;
                double line = ex.BusLines.FirstOrDefault(b => b.StripId == x.Id)?.Station ?? stop;
                lanes.Add(new ApproachLane((float)((f + t) * 0.5 - centre), (float)full, (float)Math.Max(full, from), buses, ApproachLaneKind.Bus, (float)(line - stop)));
                continue;
            }
            var own = x.IsCarLane && byMouth ? mouthIn[carIn] : x.Moves;
            if (x.IsCarLane) carIn++;
            // without arrows, the moves its plan lets go (#1709: not all three where a turn has no group, its plan leaving it out)
            var any = all != SignalMoves.None ? all : SignalMoves.Left | SignalMoves.Through | SignalMoves.Right;
            if ((any & served) is var go && go != SignalMoves.None) any = go;
            var moves = own != SignalMoves.None ? own : x.Moves != SignalMoves.None ? x.Moves : any;
            // and never a move its plan has no green for (a mouth lane's arrows can name a turn with no street to go into)
            if (x.IsCarLane && (moves & served) is var lit && lit != SignalMoves.None) moves = lit;
            bool bike = x.Kind == StripKind.BikeLane;
            lanes.Add(new ApproachLane((float)((f + t) * 0.5 - centre), (float)full, (float)Math.Max(full, from), moves,
                bike ? ApproachLaneKind.Bike : ApproachLaneKind.Car, bike && ex.RiderStop is { } r ? (float)(r - stop) : 0f));
        }
        return (centre, lanes);
    }

    /// <summary>
    /// How far out from the line (at <paramref name="stop"/>) a lane keeps its width and place, and from where out it starts (where
    /// the street's normal section takes over): its transition's stations; 15 m and 30 m (the old records') without one.
    /// </summary>
    private static (double Full, double From) Reach(ArmPlan a, int id, double stop)
    {
        if (a.Transition is not { } t) return (15, 30);
        var sections = new List<(double S, double Mid, double W)>();
        for (double s = 0; s <= t.Length + 1e-6; s += 0.5)
        {
            var sec = ExteriorPlanner.SectionAt(a, s);
            int k = sec.Strips.ToList().FindIndex(x => x.Id == id);
            if (k < 0) { sections.Add((s, double.NaN, 0)); continue; }
            var (f, to) = sec.Span(k);
            sections.Add((s, (f + to) * 0.5, to - f));
        }
        // a line past the transition's end stands on the street's own lanes: as without one
        int at = sections.FindIndex(x => x.S >= stop - 1e-6);
        if (at < 0 || double.IsNaN(sections[at].Mid)) return (15, 30);
        var first = sections[at];
        double full = sections.TakeWhile(x => x.S < stop - 1e-6 || (!double.IsNaN(x.Mid) && Math.Abs(x.Mid - first.Mid) < 0.02 && Math.Abs(x.W - first.W) < 0.02)).Last().S;
        double from = t.Length;
        return (Math.Max(0, full - stop), Math.Max(0, from - stop));
    }

    /// <summary>
    /// The lines painted through a core (#818 phase 2's, connector edges chosen by <c>JunctionRules</c>): the main road's centre
    /// line (the street's dashes), the edge guides (dashed across a joining road, solid else, none in towns), the left-turn, pair
    /// and through guides (dashed); on the core's surface, its heights blended from the mouths.
    /// </summary>
    private static void WriteCoreLines(JunctionPlan jp, RoadGenResult result, RoadJunction? cap, Dictionary<TileId, List<RoadPaint>> paint, LayoutWriteStats stats)
    {
        var core = jp.Core!;
        var home = Plane.TileAt(jp.Centre.X, jp.Centre.Y);
        var anchors = new List<(Vec2 At, float Height)>();
        foreach (var m in core.Mouths)
            if (result.Network.Links[jp.Arms.First(a => a.Arm == m.Arm).LinkId].Tag is Source s)
            {
                var mid = (m.Left + m.Right) * 0.5;
                anchors.Add((mid, s.SampleHeight(mid)));
            }
        if (anchors.Count == 0) return;
        bool urban = jp.Arms.Any(a => a.Normal.KerbLeftCm > 0 || a.Normal.KerbRightCm > 0);
        var rules = MarkingRules.For(home);
        float Height(Vec2 p) => cap is null ? HeightAt(anchors, p) : CapHeightAt(cap, home, p);
        // a roundabout's entries give way at the ring's edge (#854): whole teeth, centred, apexes toward the arriving driver
        foreach (var (left, right) in core.Teeth)
        {
            double period = RoadSigns.ToothBase + RoadSigns.ToothGap, length = left.DistanceTo(right);
            int count = (int)Math.Floor((length + RoadSigns.ToothGap) / period);
            if (count < 1) continue;
            double used = count * period - RoadSigns.ToothGap;
            var u = (right - left) / length;
            var a0 = left + u * ((length - used) * 0.5);
            Get(paint, home).Add(new RoadPaint
            {
                Shape = PaintShape.Polyline, Type = PaintType.SharkTooth, Rgba = PaintEmitter.White, Width = RoadSigns.ToothHeight,
                Dash = RoadSigns.ToothBase, Gap = RoadSigns.ToothGap, Vertices = Local(home, [a0, a0 + u * used], Height, 0f),
            });
            stats.Bars++;
        }
        foreach (var line in core.Lines)
        {
            if (line.Points.Count < 2 || ClipToRing(line.Points, core.Outline, core.Mouths).Count < 2) continue;
            // (#2381: a free right turn's lane lines carried on as the street's Leitlinien)
            bool centre = line.Kind is "centre" or "lane";
            if (!centre && !line.Dashed && urban) continue;
            // a profile's guides (#2441, OTM Book 11 s. 3.8 p. 80): Ontario's only between two lanes of one turn; a free right
            // turn's street lines (#2381) are no guides and stay
            if (!centre && !rules.PaintsGuide(line.Kind, line.Move)) { stats.CoreLinesLeftOut++; continue; }
            if (line.SingleLeft) stats.SingleLeftGuides++;   // (#2930) painted
            float dash = centre ? (line.Dashed ? 3f : 0f) : line.Dashed ? GuideDash : 0f, gap = centre ? (line.Dashed ? urban ? 3f : 6f : 0f) : line.Dashed ? GuideDash : 0f;
            // the line between the directions in the profile's colour (#2441: Ontario's yellow, the Swiss white)
            bool between = line.Kind == "centre";
            Get(paint, home).Add(new RoadPaint
            {
                Shape = PaintShape.Polyline, Type = between ? rules.CentreType(solid: dash == 0) : dash > 0 ? PaintType.WhiteDashed : PaintType.WhiteSolid,
                Rgba = between ? rules.CentreRgba : PaintEmitter.White,
                Width = PaintEmitter.LineWidth, Dash = dash, Gap = gap,
                // cut to the core's surface: none off the road (the user, Oct 17)
                Vertices = RoadPaintGeometry.Simplify(Local(home, ClipToRing(line.Points, core.Outline, core.Mouths), p => cap is null ? HeightAt(anchors, p) : CapHeightAt(cap, home, p), 0f)),
            });
            stats.CoreLines++;
        }
    }

    private static void WriteExterior(JunctionPlan jp, RoadGenResult result, Dictionary<int, (RoadSegment Segment, TileId Tile, RoadSegment Painted)> segmentOf,
        Dictionary<RoadSegment, List<RoadSegment>> finalPieces, Dictionary<TileId, List<RoadPaint>> paint, Dictionary<TileId, List<RoadAreaProp>> areas,
        Dictionary<TileId, List<RoadPointProp>> signs, SignalStats signalStats, LayoutWriteStats stats, Func<Vec2, bool>? clear = null)
    {
        var net = result.Network;
        foreach (var ex in jp.Exterior)
        {
            var a = ex.Arm;
            if (a.Axis is not { } axis || net.Links[a.LinkId].Tag is not Source source || jp.Core!.Mouths.FirstOrDefault(m => m.Arm == a.Arm) is not { } mouth)
                continue;
            double m0 = mouth.Station;
            Vec2 P(double s, double o) => axis.At(m0 + s, o);
            var tile = source.Tile;
            var into = Get(paint, tile);
            var so = segmentOf[a.LinkId];
            var pieces = finalPieces.TryGetValue(so.Segment, out var ps) && ps.Count > 0 ? ps : [so.Segment];
            var (leftSide, rightSide) = SidesAtMouth(a, a.AtEnd ? pieces[^1] : pieces[0]);
            RoadPaint Across(double s, double l, double r, PaintType type, uint rgba, float width) => new()
            {
                Shape = PaintShape.Polyline, Type = type, Rgba = rgba, Width = width,
                Vertices = Local(tile, [P(s, l), P(s, r)], source.SampleHeight, 0f),
            };
            // a hatch wide at the mouth (an exit's, a line-up's) closed by a solid line across it, as the old layout's (#123): where
            // its stripes and borders start (the line on their ends), past what the transition's paint keeps clear (the cars' line at the lights, a crosswalk)
            double barsTo = ex.Bars.Where(b => b.Kind is BarKind.StopLine or BarKind.RidersLine).Select(b => b.To).DefaultIfEmpty(0).Max();
            double closeAt = jp.Lights && barsTo > 0 ? barsTo : ex.Crosswalk is { } zebra && zebra.From - 0.3 < 0.5 ? zebra.To + 0.3 : 0;
            var atMouth = ExteriorPlanner.SectionAt(a, closeAt);
            for (int k = 0; k < atMouth.Strips.Count; k++)
                if (atMouth.Strips[k].Kind == StripKind.Hatch && atMouth.Strips[k].Width >= 0.5)
                {
                    var (hl, hr) = atMouth.Span(k);
                    into.Add(Across(closeAt, hl, hr, PaintType.WhiteSolid, PaintEmitter.White, PaintEmitter.LineWidth));
                    stats.Marks++;
                }
            foreach (var b in ex.Bars)
            {
                switch (b.Kind)
                {
                    case BarKind.Crosswalk:
                        EmitCrossing(paint, source, axis.PointAt(m0), axis.DirAt(m0), axis.RightAt(m0), b.To + ZebraClear, b.Left, b.Right, rightSide, leftSide,
                            signalStats, gap: b.Gap is { } g ? (g.Left, g.Right) : null, riderStop: ex.RiderStop ?? ex.CarStop);
                        break;
                    case BarKind.RidersLine:
                        into.Add(Across(b.Middle, b.Left + 0.05, b.Right - 0.05, PaintType.StopLine, PaintEmitter.Yellow, (float)(b.To - b.From)));
                        break;
                    case BarKind.StopLine:
                    case BarKind.PocketBar:
                        into.Add(Across(b.Middle, b.Left + 0.1, b.Right - 0.1, PaintType.StopLine, PaintEmitter.White, (float)(b.To - b.From)));
                        break;
                    case BarKind.BikeBox:
                    {
                        // the box's yellow sides and the bike symbol in it, the riders facing the junction; no red surface (the user, Oct 17)
                        double c = (b.Left + b.Right) * 0.5;
                        // #2323: a profile with crossrides (Ontario) fills the box in its conflict colour (green), under its lines
                        if (MarkingRules.For(tile) is { Crossrides: true } boxRules && b.Right - b.Left > 2 * BikePlanner.LineWidth)
                            into.Add(new RoadPaint
                            {
                                Shape = PaintShape.Polyline, Type = PaintType.BikeCrossing, Rgba = boxRules.BikeConflictRgba,
                                Width = (float)(b.Right - b.Left - 2 * BikePlanner.LineWidth),
                                Vertices = Local(tile, [P(b.From, c), P(b.To, c)], source.SampleHeight, 0f),
                            });
                        foreach (double o in (ReadOnlySpan<double>)[b.Left + 0.075, b.Right - 0.075])
                            into.Add(new RoadPaint
                            {
                                Shape = PaintShape.Polyline, Type = PaintType.YellowSolid, Rgba = PaintEmitter.Yellow, Width = BikePlanner.LineWidth,
                                Vertices = Local(tile, [P(b.From, o), P(b.To, o)], source.SampleHeight, 0f),
                            });
                        double mid = b.Middle;
                        into.Add(new RoadPaint
                        {
                            Shape = PaintShape.Polyline, Type = PaintType.BikeSymbol, Rgba = PaintEmitter.Yellow, Width = BikePlanner.SymbolSize,
                            Vertices = Local(tile, [P(mid + BikePlanner.SymbolSize * 0.5, c), P(mid - BikePlanner.SymbolSize * 0.5, c)], source.SampleHeight, 0f),
                        });
                        break;
                    }
                    case BarKind.GiveWay:
                    {
                        // whole teeth, centred in the row; apexes toward the arriving driver (on the right of left-to-right)
                        double period = RoadSigns.ToothBase + RoadSigns.ToothGap, length = b.Right - b.Left;
                        int count = (int)Math.Floor((length + RoadSigns.ToothGap) / period);
                        if (count < 1) break;
                        double used = count * period - RoadSigns.ToothGap, l = b.Left + (length - used) * 0.5;
                        into.Add(new RoadPaint
                        {
                            Shape = PaintShape.Polyline, Type = PaintType.SharkTooth, Rgba = PaintEmitter.White, Width = RoadSigns.ToothHeight,
                            Dash = RoadSigns.ToothBase, Gap = RoadSigns.ToothGap,
                            Vertices = Local(tile, [P(b.From, l), P(b.From, l + used)], source.SampleHeight, 0f),
                        });
                        break;
                    }
                }
                stats.Bars++;
            }
            // a lit arm's island in its pieces, rounded where they stand free (#1000); else the refuge whole
            foreach (var piece in ex.Islands)
            {
                var ring = IslandRing(piece, st => ExteriorPlanner.IslandEdges(a, st) ?? (piece.Left, piece.Right)).Select(q => P(q.S, q.O)).ToList();
                var indices = Junctions.EarClip.Triangulate(ring).Select(i => (ushort)i).ToList();
                Get(areas, tile).Add(new RoadAreaProp
                {
                    Type = AreaPropType.Island, Variant = 2, Flags = PropFlags.Solid, Height = 0.12f,
                    Vertices = Local(tile, ring, source.SampleHeight, 0f), Indices = indices.ToArray(),
                });
                stats.Refuges++;
            }
            if (ex.Islands.Count == 0 && ex.Refuge is { } rf)
            {
                Get(areas, tile).Add(new RoadAreaProp
                {
                    Type = AreaPropType.Island, Variant = 2, Flags = PropFlags.Solid, Height = 0.12f,
                    Vertices = Local(tile, [P(rf.From, rf.Left), P(rf.To, rf.Left), P(rf.To, rf.Right), P(rf.From, rf.Right)], source.SampleHeight, 0f),
                    Indices = [0, 1, 2, 0, 2, 3],
                });
                stats.Refuges++;
            }
            foreach (var sign in ex.Signs)
            {
                // (a lit approach's goes on its main pole: WriteSignals)
                if (sign.OnMainPole) continue;
                // beside the kerb, its plate clear of the carriageway, on the sidewalk where the side has one
                var side = sign.RightKerb ? rightSide : leftSide;
                bool urban = side.KerbCm > 0;
                double clearOut = RoadSigns.Clearance(urban) + RoadSigns.Side(sign.Type, sign.Variant) * 0.5;
                // its pole clear of every car's way, as a signal pole's (#1929: a give-way sign of a divided Minor stood 1.4 m into
                // the core, on the path into the Major, and stopped the long drive): out from the kerb, then back along the arm;
                // none written where nothing is clear
                if (SignFoot(a, sign, clearOut, P, clear) is not { } spot)
                {
                    stats.SignsNoRoom++;
                    continue;
                }
                var (station, o, moved) = spot;
                if (moved) stats.SignsMoved++;
                var at = P(station, o);
                bool onSidewalk = !moved && side.OuterDm / 10.0 >= clearOut;
                float road = source.SampleHeight(P(station, 0));
                float kerb = onSidewalk ? side.KerbCm / 100f : 0f;
                var facing = sign.FacesArriving ? axis.DirAt(m0 + station) : -axis.DirAt(m0 + station);
                var local = Local(tile, [at], _ => road, 0f);
                Get(signs, tile).Add(new RoadPointProp(sign.Type, sign.Variant, PropFlags.Solid, local[0], road + kerb, local[2],
                    (float)Math.Atan2(-facing.X, facing.Y), (onSidewalk ? RoadSigns.LowerEdgeSidewalk : RoadSigns.LowerEdge) + RoadSigns.PlateHeight(sign.Type, sign.Variant)));
                stats.Signs++;
            }
        }
    }

    /// <summary>
    /// A sign's spot (#1929): its station and offset beside the kerb, its plate clear of the carriageway; where
    /// <paramref name="clear"/> says a car's way, a core or a building is there, stepped out from the kerb by
    /// <see cref="PoleStep"/> up to <see cref="PoleTries"/> times, then <see cref="PoleBackStep"/> further out along the arm,
    /// as a signal pole's (<see cref="ClearFoot"/>). Moved: not where it was planned. Null where nothing is clear.
    /// </summary>
    private static (double Station, double Offset, bool Moved)? SignFoot(ArmPlan a, SignSpot sign, double clearOut,
        Func<double, double, Vec2> at, Func<Vec2, bool>? clear)
    {
        foreach (double back in (ReadOnlySpan<double>)[0, PoleBackStep, 2 * PoleBackStep, 3 * PoleBackStep, 4 * PoleBackStep])
        {
            double station = sign.Station + back;
            var sec = ExteriorPlanner.SectionAt(a, station);
            for (int k = 0; k < PoleTries; k++)
            {
                double off = clearOut + k * PoleStep;
                double o = sign.RightKerb ? sec.CarriagewayRight + off : sec.CarriagewayLeft - off;
                if (clear is null || clear(at(station, o))) return (station, o, back > 0 || k > 0);
            }
        }
        return null;
    }

    /// <summary>Where nothing beside either kerb is clear, a main pole looks this far round its right kerb's spot (m, #1709), in rings this far apart.</summary>
    private const double NearReach = 4.0, NearStep = 0.5;

    /// <summary>The clear spot nearest <paramref name="from"/> within <see cref="NearReach"/>, on rings of 16 points; null where none is.</summary>
    private static Vec2? NearestClear(Vec2 from, Func<Vec2, bool> clear)
    {
        for (double r = NearStep; r <= NearReach + 1e-9; r += NearStep)
            for (int i = 0; i < 16; i++)
            {
                double t = i * Math.PI / 8;
                var q = new Vec2(from.X + r * Math.Cos(t), from.Y + r * Math.Sin(t));
                if (clear(q)) return q;
            }
        return null;
    }

    /// <summary>
    /// A pole's foot beside its kerb (the old layout's <c>PlacePole</c>, #350/#711, restored by #1000): <see cref="PoleClear"/> out of
    /// the kerb, the main one past the approach's path where the arm has a crosswalk, never on a path, stepping out by
    /// <see cref="PoleStep"/> up to <see cref="PoleTries"/> times, then <see cref="PoleBackStep"/> further out along the arm up to four
    /// times, until <paramref name="clear"/> says the spot is clear; its kerb's lift; null when none is.
    /// </summary>
    private static (Vec2 Foot, float Lift)? ClearFoot(PoleSpot p, ArmExterior ex, ArmPlan a, Func<double, double, Vec2> at, Func<Vec2, bool> clear) =>
        ClearFootAt(p, ex, a, at, clear) is var (foot, lift, _, _) ? (foot, lift) : null;

    /// <summary>How far behind the main pole's place a mast arm's post may stand (#3395): looked for from each of these (m) back by
    /// <see cref="ClearFoot"/>'s own steps, so 7.5-13.5 and 15-21 m; never forward, past the line onto the junction side.</summary>
    private static readonly double[] MastBack = [7.5, 15.0];

    /// <summary>
    /// The last place for an approach's car heads when no spot near its line is clear (#3395, the coordinator's rule): a mast arm
    /// from a clear spot further back along the right kerb, else the left, a head over each arriving lane there; an arm reaching
    /// no further than <see cref="ArmReach"/>. Never on a carriageway, a crosswalk or a building (<paramref name="clear"/>).
    /// Null where nothing is clear or the lanes lie out of reach.
    /// </summary>
    private static (SignalOverhead Mast, double Back)? MastArmBack(ArmExterior ex, ArmPlan a, PoleSpot wanted, byte arm, Func<double, double, Vec2> P,
        Vec2 u, Vec2 right, TileId home, Func<Vec2, float> height, Func<Vec2, bool> clear)
    {
        foreach (bool rightKerb in (ReadOnlySpan<bool>)[true, false])
            foreach (double back in MastBack)
            {
                var spot = wanted with { Station = wanted.Station + back, RightKerb = rightKerb, Flags = SignalPoleFlags.Main };
                if (ClearFootAt(spot, ex, a, P, clear) is not var (foot, lift, station, lateral)) continue;
                var sec = ExteriorPlanner.SectionAt(a, station);
                var lanes = sec.CarLanes(StripWay.In)
                    .Select(l => sec.Span(l.Index) is var (from, to) ? ((from + to) * 0.5, l.Strip.Moves) : (double.NaN, l.Strip.Moves))
                    .Where(l => !double.IsNaN(l.Item1)).ToList();
                if (lanes.Count == 0) continue;
                // toward the lanes: from the right kerb leftward, from the left rightward
                double side = rightKerb ? -1 : 1, reach = lanes.Max(l => Math.Abs(l.Item1 - lateral));
                if (reach + ArmBeyond > ArmReach) continue;
                var dir = right * side;
                var end = foot + dir * (reach + ArmBeyond);
                var heads = lanes.Select(l => new OverheadHead((float)((l.Item1 - lateral) * side), l.Moves)).ToList();
                float road = heads.Max(h => Local(home, [foot + dir * h.Along], height, 0f)[1]);
                var post = Local(home, [foot], height, lift);
                var tip = Local(home, [end], _ => post[1], 0f);
                return (new SignalOverhead
                {
                    Kind = OverheadKind.Arm, Arm = arm, X = post[0], Y = post[1], Z = post[2], EndX = tip[0], EndY = tip[1], EndZ = tip[2],
                    Bottom = road + HeadLowerEdge, Heading = Heading(home, foot, u), Heads = heads,
                }, station - wanted.Station);
            }
        return null;
    }

    /// <summary><see cref="ClearFoot"/> with the station and offset it found the foot at (the arm's, m).</summary>
    private static (Vec2 Foot, float Lift, double Station, double Offset)? ClearFootAt(PoleSpot p, ArmExterior ex, ArmPlan a, Func<double, double, Vec2> at,
        Func<Vec2, bool> clear)
    {
        double r = RoadSigns.PoleDiameter * 0.5;
        foreach (double back in (ReadOnlySpan<double>)[0, PoleBackStep, 2 * PoleBackStep, 3 * PoleBackStep, 4 * PoleBackStep])
        {
            var sec = ExteriorPlanner.SectionAt(a, p.Station + back);
            var bands = p.RightKerb ? sec.Strips.Skip(sec.LastCarriageway + 1).ToList() : sec.Strips.Take(Math.Max(0, sec.FirstCarriageway)).Reverse().ToList();
            // the side's path, out from the kerb
            double from = 0, pathFrom = -1, pathTo = -1;
            foreach (var b in bands)
            {
                if (b.Kind == StripKind.Sidewalk) break;
                if (b.Kind == StripKind.Path && pathFrom < 0) (pathFrom, pathTo) = (from, from + b.Width);
                from += b.Width;
            }
            bool pastPath = pathFrom >= 0 && ex.Crosswalk is not null && (p.Flags & SignalPoleFlags.Main) != 0;
            double start = pastPath ? pathTo + PoleClear : PoleClear;
            for (int k = 0; k < PoleTries; k++)
            {
                double off = start + k * PoleStep;
                if (pathFrom >= 0 && off + r > pathFrom && off - r < pathTo) continue;
                double lateral = p.RightKerb ? sec.CarriagewayRight + off : sec.CarriagewayLeft - off;
                var foot = at(p.Station + back, lateral);
                if (clear(foot)) return (foot, (p.RightKerb ? sec.KerbRightCm : sec.KerbLeftCm) / 100f, p.Station + back, lateral);
            }
        }
        return null;
    }

    /// <summary>
    /// An overhead structure's post stands on its pole (the user: the pole's heads and signs are mounted on it, no pole beside it);
    /// an arm reaches at most this far (Basel-Landschaft's mast arms: 3-4.5 m over one lane, 5.5-7.5 m over two, to 10 m with a tie
    /// rod) and runs on this far past its last head; the plates' lower edge stands this high over the road (SSV Art. 71: 4.50-5.50
    /// m), on a span wire higher (tram wires, Bern: 5.50-6.00 m) (m, #1037).
    /// </summary>
    private const double ArmReach = 10.0, ArmBeyond = 0.4;
    /// <summary>A span wire's facades stand at most this far out from the kerb poles (m), looked for in steps of <see cref="FacadeStep"/>.</summary>
    private const double FacadeReach = 8.0, FacadeStep = 0.25;
    private const float HeadLowerEdge = 5.0f, SpanLowerEdge = 5.5f;

    /// <summary>
    /// The approach's overhead structure (#1037, <c>docs/plans/overhead-traffic-lights.md</c>), first that fits: a mast arm from the
    /// post by the main pole, reaching left over every head; one from the refuge reaching right; on a tram street between two
    /// facades, a span wire anchored on their walls; else a portal from the main pole's post to the far kerb's. Span wires only where
    /// an arm cannot reach, on tram streets, between buildings, never on poles (the user, Oct 21 2026: rare in Switzerland; Bern's
    /// handbook mentions carriers hung from span points and heads on house fronts). Each head over its lanes
    /// (<see cref="OverheadSpot.Offset"/>), measured along the structure from its post. Null (counted) where none fits.
    /// </summary>
    private static SignalOverhead? PlaceOverhead(ArmExterior ex, byte arm, Func<double, double, Vec2> P, Vec2 u, Vec2 right,
        (Vec2 Foot, float Y)? main, (Vec2 Foot, float Y)? left, (Vec2 Foot, float Y)? refuge, bool tram, TileId home,
        Func<Vec2, float> height, Func<Vec2, bool> clear, Func<Vec2, bool>? building, LayoutWriteStats stats)
    {
        // the facade outward from a kerb pole: the last point before a building, within FacadeReach
        Vec2? Facade(Vec2 from, Vec2 away)
        {
            if (building is null) return null;
            for (double d = FacadeStep; d <= FacadeReach; d += FacadeStep)
                if (building(from + away * d)) return from + away * (d - FacadeStep);
            return null;
        }
        if (main is not var (m, mY)) { stats.OverheadsRejected++; return null; }
        var origin = P(0, 0);
        double Off(Vec2 q) => (q - origin).Dot(right);
        var heads = ex.Overhead;
        var post = m;
        float y = mY, endY = mY;
        double reach = heads.Max(h => Off(post) - h.Offset);
        OverheadKind kind;
        Vec2 end;
        if (reach + ArmBeyond <= ArmReach) (kind, end) = (OverheadKind.Arm, post - right * (reach + ArmBeyond));
        else if (refuge is var (r, rY) && r is var rPost && heads.All(h => h.Offset > Off(rPost))
                 && heads.Max(h => h.Offset - Off(rPost)) + ArmBeyond <= ArmReach)
        {
            (kind, post, y, endY) = (OverheadKind.RefugeArm, rPost, rY, rY);
            end = post + right * (heads.Max(h => h.Offset - Off(rPost)) + ArmBeyond);
        }
        else if (tram && left is var (lf, _) && Facade(m, right) is { } wallA && Facade(lf, right * -1) is { } wallB)
            (kind, post, end, y, endY) = (OverheadKind.Span, wallA, wallB, height(wallA), height(wallB));
        else if (left is var (l2, l2Y)) (kind, end, endY) = (OverheadKind.Portal, l2, l2Y);
        else { stats.OverheadsRejected++; return null; }

        // along the structure: a metre of it moves (dir . right) across the arm
        var dir = end - post;
        double length = Math.Sqrt(dir.Dot(dir));
        dir = dir * (1 / length);
        double across = dir.Dot(right);
        var placed = heads.Select(h => (Along: (h.Offset - Off(post)) / across, h.Moves)).ToList();
        // the plates' lower edge over the highest road under them
        float road = placed.Max(h => Local(home, [post + dir * h.Along], height, 0f)[1]);
        var a = Local(home, [post], _ => y, 0f);
        var b = Local(home, [end], _ => endY, 0f);
        switch (kind)
        {
            case OverheadKind.Arm: stats.OverheadArms++; break;
            case OverheadKind.RefugeArm: stats.OverheadRefugeArms++; break;
            case OverheadKind.Portal: stats.OverheadPortals++; break;
            default: stats.OverheadSpans++; break;
        }
        return new SignalOverhead
        {
            Kind = kind, Arm = arm, X = a[0], Y = a[1], Z = a[2], EndX = b[0], EndY = b[1], EndZ = b[2],
            Bottom = road + (kind == OverheadKind.Span ? SpanLowerEdge : HeadLowerEdge), Heading = Heading(home, post, u),
            Heads = placed.Select(h => new OverheadHead((float)h.Along, h.Moves)).ToList(),
        };
    }

    /// <summary>
    /// An island piece's outline (#1000) in its arm's stations and offsets, going round: its two long sides along
    /// <paramref name="edges"/> (the gore's, so it tapers with it), a half circle at an end that stands free (as wide as the piece
    /// there, no longer than half of it), square at one the crosswalk cuts.
    /// </summary>
    private static List<(double S, double O)> IslandRing(IslandPiece p, Func<double, (double Left, double Right)> edges)
    {
        const int Steps = 8;
        double len = p.To - p.From;
        var (fl, fr) = edges(p.From);
        var (tl, tr) = edges(p.To);
        double rFrom = p.RoundFrom ? Math.Min((fr - fl) * 0.5, len * 0.5) : 0, rTo = p.RoundTo ? Math.Min((tr - tl) * 0.5, len * 0.5) : 0;
        double from = p.From + rFrom, to = p.To - rTo;
        var ring = new List<(double, double)>();
        // along the left side, tapering with the gore, round the far end, back along the right side, round the near end
        for (double s = from; s < to; s += 0.5) ring.Add((s, edges(s).Left));
        var (el, er) = edges(to);
        ring.Add((to, el));
        if (p.RoundTo)
            for (int k = 1; k < Steps; k++)
            {
                double t = -Math.PI / 2 + Math.PI * k / Steps;
                ring.Add((to + rTo * Math.Cos(t), (el + er) * 0.5 + (er - el) * 0.5 * Math.Sin(t)));
            }
        ring.Add((to, er));
        for (double s = to - 0.5; s > from; s -= 0.5) ring.Add((s, edges(s).Right));
        var (sl, sr) = edges(from);
        ring.Add((from, sr));
        if (p.RoundFrom)
            for (int k = 1; k < Steps; k++)
            {
                double t = Math.PI / 2 + Math.PI * k / Steps;
                ring.Add((from + rFrom * Math.Cos(t), (sl + sr) * 0.5 + (sr - sl) * 0.5 * Math.Sin(t)));
            }
        if (Math.Abs(ring[0].Item2 - sl) > 1e-6 || Math.Abs(ring[0].Item1 - from) > 1e-6) ring.Add((from, sl));
        // (no point twice in a row, nor the first again at the end)
        var outline = ring.Where((q, i) => i == 0 || Math.Abs(q.Item1 - ring[i - 1].Item1) + Math.Abs(q.Item2 - ring[i - 1].Item2) > 1e-6).ToList();
        if (outline.Count > 1 && Math.Abs(outline[^1].Item1 - outline[0].Item1) + Math.Abs(outline[^1].Item2 - outline[0].Item2) < 1e-6) outline.RemoveAt(outline.Count - 1);
        return outline;
    }
}
