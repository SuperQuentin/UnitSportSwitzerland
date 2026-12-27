using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;
using UnitSport.World.Rules;

namespace UnitSport.World;

/// <summary>One road or rail centreline in world space, ready to be driven along.</summary>
public sealed class LaneEdge
{
    public required Vector3[] Points { get; init; }
    /// <summary>Cumulative length to each point; <c>[^1]</c> is the whole edge.</summary>
    public required float[] Cumulative { get; init; }
    public RoadClass Class { get; init; }

    /// <summary>
    /// Who moves on it (#1060): <see cref="MoverKind.Car"/> on the roads and their junction paths, <see cref="MoverKind.Train"/>
    /// on the railway; the walk, ride and tram graphs (#1033, #1056, #1057) give their own edges their kind.
    /// </summary>
    public MoverKind Kind { get; init; }
    public RoadFlags Flags { get; init; }
    /// <summary>A track's direction of running (#2063, <c>RATR</c>): +1 along its points, -1 against, 0 both ways or unknown.</summary>
    public sbyte Running { get; internal set; }
    /// <summary>The track's rail record (#2063, <c>RATR</c>): partner side, generated or not; null on a road and an older tile.</summary>
    public RoadRail? Rail { get; init; }
    public float Width { get; init; }
    public long KeyStart { get; init; }
    public long KeyEnd { get; init; }

    /// <summary>
    /// Which way traffic may use it: +1 only in drawing order, −1 only against it, 0 both.
    /// Read from the tile (v3 <see cref="RoadAttributes.OneWay"/>); a divided carriageway the
    /// tile gives no direction (v1/v2) gets one from where its partner lies (see
    /// <see cref="LaneGraph.OrientDivided"/>).
    /// </summary>
    public int OneWay { get; set; }

    /// <summary>The measured AADT of the stretch it runs along (#2229, <see cref="TrafficCounts"/>); 0 where none was counted.</summary>
    public int Aadt { get; set; }

    /// <summary>
    /// Metres right of the centreline, in the direction of travel, of the rightmost lane when the
    /// edge is one-way (<see cref="RoadCrossSection.RightLaneOffset"/>, #117); 0 for a v1/v2 tile's
    /// narrow carriageway.
    /// </summary>
    public float RightLane { get; init; }

    /// <summary>
    /// An undivided two-way road (#700): the rightmost car lane's centre, metres right of the centreline in the
    /// direction of travel (drawing order <c>Fwd</c>, against it <c>Bwd</c>), clear of a painted bike lane; the car
    /// lanes each way and one lane's width (also the lane width of a one-way edge with <see cref="OneWayLanes"/> lanes).
    /// </summary>
    public float RightLaneFwd { get; init; }
    public float RightLaneBwd { get; init; }
    public int LanesFwd { get; init; } = 1;
    public int LanesBwd { get; init; } = 1;
    public int OneWayLanes { get; init; } = 1;
    public float LaneWidth { get; init; }

    /// <summary>
    /// A bus lane's centre (#1107, <see cref="RoadSide.BusDm"/>/<see cref="RoadSide.BusTravel"/>): metres right of the centreline for a
    /// bus travelling in drawing order (<c>Fwd</c>) or against it (<c>Bwd</c>), inside a painted bike lane; NaN where that way has none.
    /// A one-way's contraflow lane is the <c>Bwd</c> (or <c>Fwd</c>) lane of the way its cars may not go: only buses go that way.
    /// </summary>
    public float BusFwd { get; init; } = float.NaN;
    public float BusBwd { get; init; } = float.NaN;

    /// <summary>For buses only (#1107): a road OSM tags <c>highway=busway</c> (<see cref="RoadAttrFlags.BusOnly"/>), or a junction's bus path (<c>JPTH</c> Bus). Cars never choose it.</summary>
    public bool BusOnly { get; init; }

    /// <summary>A trolleybus's overhead runs along it (#1107: <see cref="RoadAttrFlags2.TrolleyWire"/>, or a tile's trolley <see cref="CatenaryWire"/> over it).</summary>
    public bool TrolleyWire { get; set; }

    /// <summary>The bus lane's centre for a bus driving it <paramref name="forward"/> (m right of the centreline in its travel), or null.</summary>
    public float? BusLane(bool forward)
    {
        float b = forward ? BusFwd : BusBwd;
        return float.IsNaN(b) ? null : b;
    }

    /// <summary>Whether a bus may drive it <paramref name="forward"/> (#1107): the cars' way, or a bus lane's against a one-way.</summary>
    public bool BusMay(bool forward) => OneWay == 0 || OneWay > 0 == forward || !float.IsNaN(forward ? BusFwd : BusBwd);

    /// <summary>
    /// Traffic leaving this edge at its first (<see cref="RoadAttrFlags.YieldAtStart"/>) or last
    /// point (<see cref="RoadAttrFlags.YieldAtEnd"/>) gives way there: the side road of a junction
    /// with a main road (#121, v3 tiles; none in v1/v2).
    /// </summary>
    public RoadAttrFlags Yield { get; init; }

    /// <summary>How traffic leaving it at its first and last point is controlled (#2231's <c>JCTL</c>, read by #2228); null where the tile says nothing.</summary>
    public RoadEndControl? StartControl { get; init; }
    public RoadEndControl? EndControl { get; init; }

    /// <summary>The control at the end a car leaves it by, driving it <paramref name="forward"/> (or against its drawing).</summary>
    public RoadEndControl? ControlLeaving(bool forward) => forward ? EndControl : StartControl;

    /// <summary>
    /// The approach (#353) this edge's last (<see cref="ApproachAtEnd"/>) or first point
    /// (<see cref="ApproachAtStart"/>) leads into: its lanes, its traffic lights if any, and how
    /// far before that end its stop line lies. Null where none ends.
    /// </summary>
    public (LaneApproach Approach, float StopBack)? ApproachAtEnd { get; set; }
    public (LaneApproach Approach, float StopBack)? ApproachAtStart { get; set; }

    /// <summary>A straight link across a junction between two trimmed road ends (<see cref="LaneGraph.JoinTrimmedEnds"/>), or a junction path.</summary>
    public bool Connector { get; init; }

    /// <summary>
    /// A path through a junction core (#818 phase 5, <c>JPTH</c>): a lane-to-lane line the junction's paint draws, driven on its
    /// own line (no lane offset) from its lane at one arm's mouth to its lane at the exit's. Null on a road or a plain connector.
    /// </summary>
    public JunctionPathInfo? Path { get; init; }

    /// <summary>
    /// A junction path's own roads at its start and its end (#3020, <see cref="PathRoadTie"/>): the roads its lanes are on, of all the
    /// roads ending within the lane graph's cells there. Null where none resolved (a road, an older tile, a road not loaded): then
    /// every road there is its, as before. See <see cref="LaneGraph.Joins"/>.
    /// </summary>
    public LaneEdge[]? StartRoads { get; internal set; }
    public LaneEdge[]? EndRoads { get; internal set; }

    public float Length => Cumulative[^1];

    /// <summary>
    /// The transition this piece is (#818 phase 5, <c>TRNS</c>): its lanes from station to station, which cars follow; null for a
    /// street at its normal section.
    /// </summary>
    public RoadTransition? Transition { get; init; }

    private const float OpenLane = TransitionLanes.OpenLane;
    /// <summary>
    /// The id of the transition's car lane, of a car travelling <paramref name="forward"/>, whose centre lies nearest
    /// <paramref name="driverRight"/> (m right of that driver) at the end it travels to (or from); -1 for none. A bus
    /// (<paramref name="bus"/>, #1107) takes the bus lanes too.
    /// </summary>
    public int StripAt(bool forward, bool atTravelEnd, float driverRight, bool bus = false) =>
        Transition is { } tr ? TransitionLanes.StripAt(tr, forward, TransitionLanes.StationAtEnd(tr, forward, atTravelEnd), driverRight, bus) : -1;

    /// <summary>The transition's station at <paramref name="arc"/> m along a car's way travelling <paramref name="forward"/>.</summary>
    private float StationAt(bool forward, float arc) =>
        Transition is not { } tr || Length < 1e-3f ? 0f : tr.Stations[^1] * Mathf.Clamp(forward ? arc : Length - arc, 0f, Length) / Length;

    /// <summary>
    /// The transition's car lanes of a car travelling <paramref name="forward"/> at <paramref name="arc"/> m along its way that are at
    /// least <paramref name="wide"/> m wide, rightmost first, each with its centre (m right of the driver) (#2451). Empty off a transition.
    /// </summary>
    public List<(int Id, float Centre)> CarLanesAt(bool forward, float arc, float wide = OpenLane)
    {
        var result = new List<(int, float)>();
        if (Transition is not { } tr) return result;
        double s = StationAt(forward, arc);
        for (int k = 0; k < tr.Strips.Count; k++)
        {
            var x = tr.Strips[k];
            if (x.Kind != StripKind.CarLane || x.Travel != (forward ? 1 : -1) || tr.WidthAt(k, s) < wide) continue;
            var (from, to) = tr.SpanAt(k, s);
            float centre = (from + to) * 0.5f;
            result.Add((x.Id, forward ? centre : -centre));
        }
        result.Sort((a, b) => b.Item2.CompareTo(a.Item2));
        return result;
    }

    /// <summary>
    /// How far along a car's way from <paramref name="arc"/> lane <paramref name="id"/> stays open (at least <see cref="OpenLane"/>
    /// wide), m; to the piece's end where it never closes on it (#2451), 0 where it is closed already or missing.
    /// </summary>
    public float OpenAhead(bool forward, float arc, int id)
    {
        if (Transition is not { } tr || Length < 1e-3f) return 0f;
        int k = tr.Strips.FindIndex(x => x.Id == id);
        if (k < 0) return 0f;
        float scale = Length / Mathf.Max(1e-3f, tr.Stations[^1]);
        float s0 = StationAt(forward, arc);
        if (tr.WidthAt(k, s0) < OpenLane) return 0f;
        // the stations ahead in travel order; the width is linear between them
        int n = tr.Stations.Length;
        float prevS = s0, prevW = tr.WidthAt(k, s0);
        for (int j = 0; j < n; j++)
        {
            int i = forward ? j : n - 1 - j;
            float st = tr.Stations[i];
            if (forward ? st <= s0 : st >= s0) continue;
            float w = tr.Strips[k].Widths[i];
            if (w < OpenLane)
            {
                float f = (prevW - OpenLane) / Mathf.Max(1e-4f, prevW - w);
                return Mathf.Abs(prevS + (st - prevS) * f - s0) * scale;
            }
            (prevS, prevW) = (st, w);
        }
        return (forward ? Length - arc : arc);
    }

    /// <summary>
    /// Where lane <paramref name="id"/>'s centre lies <paramref name="arc"/> m along the car's way (m right of its driver). A lane
    /// opening or closing (a pocket's taper, an exit's lane merging) takes the car from the nearest open lane of its direction
    /// (the one it branches from or merges into) over to its own as it widens: no jump where it opens. Null without the lane.
    /// </summary>
    public float? LaneAt(bool forward, float arc, int id) =>
        Transition is { } tr && Length >= 1e-3f ? TransitionLanes.LaneAt(tr, forward, tr.Stations[^1] * Mathf.Clamp(forward ? arc : Length - arc, 0f, Length) / Length, id) : null;

    /// <summary>The origin moved (#185): the line is somewhere else in world space, the same shape.</summary>
    public void Shift(OriginShift shift)
    {
        var t = shift.Transform;
        var points = Points;
        for (int i = 0; i < points.Length; i++) points[i] = t * points[i];
    }

    /// <summary>The last shift pass that moved it (<see cref="ShiftOnce"/>): 0 for none.</summary>
    private int _shiftPass;

    /// <summary>A fresh pass for <see cref="ShiftOnce"/>: one per whole move of the lane graphs, never reused.</summary>
    public static int NewShiftPass() => System.Threading.Interlocked.Increment(ref _passes);
    private static int _passes;

    /// <summary>
    /// Moves it once per <paramref name="pass"/> (#1764): a mode's graph shares the roads' and rails' edges, and a vehicle may still
    /// drive on an edge of an older graph, but an edge must move exactly once. Safe from several threads (the graphs' edges are
    /// moved in parallel); replaces a set of every edge moved, which cost more than the move itself on a city's 110,000 edges.
    /// </summary>
    public bool ShiftOnce(OriginShift shift, int pass)
    {
        if (System.Threading.Interlocked.Exchange(ref _shiftPass, pass) == pass) return false;
        Shift(shift);
        return true;
    }

    /// <summary>Position and unit tangent at arc length <paramref name="s"/> along the drawing order.</summary>
    public (Vector3 Pos, Vector3 Tangent) Sample(float s)
    {
        int n = Points.Length;
        if (s <= 0) return (Points[0], Dir(0));
        if (s >= Length) return (Points[n - 1], Dir(n - 2));
        int lo = 0, hi = n - 1;
        while (lo < hi - 1)
        {
            int mid = (lo + hi) / 2;
            if (Cumulative[mid] <= s) lo = mid; else hi = mid;
        }
        float span = Cumulative[hi] - Cumulative[lo];
        float t = span > 1e-5f ? (s - Cumulative[lo]) / span : 0f;
        return (Points[lo].Lerp(Points[hi], t), Dir(lo));
    }

    private Vector3 Dir(int i)
    {
        var d = Points[i + 1] - Points[i];
        return d.LengthSquared() > 1e-8f ? d.Normalized() : Vector3.Forward;
    }
}

/// <summary>
/// What traffic needs of a junction path (#818 phase 5): its move, where its lane lies at each end (metres right of a driver
/// arriving on that arm, from the road's centreline), and the lights and group it goes on (null and -1 without lights).
/// </summary>
public sealed record JunctionPathInfo(SignalMoves Move, float FromOffset, float ToOffset, SignalSite? Site, int Group)
{
    /// <summary>Where its cars give way to another movement on its green (#1046, <see cref="ConflictPoints"/>), nearest first.</summary>
    public PathYield[] Yields { get; set; } = [];

    /// <summary>
    /// Where its cars give way when their own signal does not protect them (#2228, <see cref="ConflictPoints.OnRed"/>): turning on their
    /// red (right turn on red), or turning left on an advance arrow gone dark (permissive after a protected-permissive arrow). Every
    /// other group's movement its path meets, nearest first; whichever of them has its green then is the one that comes. Empty where
    /// neither can happen.
    /// </summary>
    public PathYield[] Unprotected { get; set; } = [];

    /// <summary>
    /// The unlit junction whose drivers take turns that this path crosses (#2228: stops, all-way stops, first to arrive), its index there,
    /// the rule and stop line (m back from the mouth) of the arm it leaves, and its heading into the junction (x east, y north). Null off one.
    /// </summary>
    public JunctionTurnSite? TurnSite { get; set; }
    public int TurnIndex { get; set; }
    public ArmRule Arm { get; set; }
    public float StopBack { get; set; }
    public Vector2 Heading { get; set; }
}

/// <summary>
/// A point on a junction path where its cars give way (#1046): along the path to where a car's body first enters the other
/// movement's band and where it has left it (m), that movement's group and movers; for cars, their path and how far along it
/// their body enters this path's lane.
/// </summary>
public sealed record PathYield(float At, float Out, int Group, ConflictMover Mover, LaneEdge? Edge, float Enter);

/// <summary>
/// A signalised junction as traffic sees it (#353): its plan (#349, shared with the lamps, a
/// function of the server clock) and, per arm, the way out of the junction along it (world, flat).
/// </summary>
public sealed class SignalSite
{
    public required SignalPlan Plan { get; init; }
    public required Vector3[] Out { get; init; }

    /// <summary>The rules its drivers follow (#2228): its tile's leaf's profile (<see cref="LaneGraph.RulesOf"/>), right turn on red among them.</summary>
    public RulesProfile Rules { get; init; } = RulesProfile.Switzerland;

    /// <summary>The riders' paths through it (#971, the debug drawing; riders are not traffic): their line (world) and group.</summary>
    public List<(Vector3[] Points, int Group, SignalMoves Move)> Rides { get; } = new();

    /// <summary>
    /// Its crossings (#971, the debug drawing): kerb to kerb between the arm's pedestrian heads (world), the arm and the pedestrian
    /// group; a two-stage crossing's halves each from its kerb to the island's edge (#1030: the island is no crossing).
    /// </summary>
    public List<(Vector3 From, Vector3 To, int Arm, int Group)> Walks { get; } = new();

    /// <summary>Its movements as its timing took them (#979, <c>CPAR</c>), their lines in world space, for the debug view's trails.</summary>
    public List<(RoadConflictLine Line, Vector3[] Points)> Lines { get; } = new();

    /// <summary>The pairs of those that set its groups' green starts and ends (#979, <c>CPAR</c>), on the same world lines, for the movers.</summary>
    public List<(RoadConflictPair Pair, Vector3[] Ending, Vector3[] Starting)> Pairs { get; } = new();

    public void Shift(OriginShift shift)
    {
        foreach (var (points, _, _) in Rides)
            for (int i = 0; i < points.Length; i++) points[i] = shift.Point(points[i]);
        for (int i = 0; i < Walks.Count; i++) Walks[i] = Walks[i] with { From = shift.Point(Walks[i].From), To = shift.Point(Walks[i].To) };
        // (the pairs' lines are these same arrays)
        foreach (var (_, points) in Lines)
            for (int i = 0; i < points.Length; i++) points[i] = shift.Point(points[i]);
        // its arms' ways out turn with a turning frame (#1636: the earth world's re-anchors, #1512)
        if (shift.Turns) for (int i = 0; i < Out.Length; i++) Out[i] = shift.Direction(Out[i]);
    }
}

/// <summary>
/// One approach to a junction as traffic drives it (#353): the lanes the tile's <c>LANE</c> record
/// gives it (<see cref="RoadApproach"/>; one lane with every movement for a signalised approach
/// of an older tile), its traffic lights and plan arm if any, the turns it may not take, and what
/// <c>--trafficcheck</c> counts there.
/// </summary>
public sealed class LaneApproach
{
    public required ApproachLane[] Lanes { get; init; }
    public SignalSite? Site { get; init; }
    public int Arm { get; init; }
    public SignalMoves Banned { get; init; }
    /// <summary>A sign forbids turning on red here (#2228: OTM Rb-79, OSM <c>restriction=no_right_turn_on_red</c>).</summary>
    public bool NoTurnOnRed { get; set; }
    /// <summary>Its cars may enter without room past the junction (#1134, <see cref="RoadApproach.AllowBlock"/>).</summary>
    public bool AllowBlock { get; init; }
    /// <summary>The original lane's centre, metres right of the road's centre line; the lanes' offsets are from it.</summary>
    public float LaneCentre { get; init; }
    /// <summary>Out of the junction along the arm (world, flat, unit).</summary>
    public Vector3 Out { get; init; }
    /// <summary>Where the stop line is (world), for the probe.</summary>
    public Vector3 Stop { get; set; }

    /// <summary>
    /// Per lane, the lane its traffic rides until it opens (-1: none, it moves off the original lane):
    /// the next car lane beside it that starts further back. A left pocket opening beside the
    /// through lane, a right pocket branching off it.
    /// </summary>
    public int[] Parent { get; private init; } = [];
    /// <summary>More than one car lane: cars choose one and move to it.</summary>
    public bool MultiLane { get; private init; }
    /// <summary>The furthest a car lane starts before the stop line.</summary>
    public float Reach { get; private init; }

    // ---- --trafficcheck (#353) ----
    public int RedStops, RedRuns, RedTurns, AmberClears, GreenCrossings, PocketLefts, PermissiveWaits, RoomWaits;
    /// <summary>The furthest a car crossed the line from where its lane is, m.</summary>
    public float LaneError;
    /// <summary>Per lane: cars that crossed the line in it, and the sum of how far right of their usual line they were then, m.</summary>
    public int[] Crossings { get; private init; } = [];
    public float[] OffsetSum { get; private init; } = [];
    /// <summary>Per lane (#1046, queue discharge): when the last car that had stood at red crossed the line (traffic time, s), and its place in the queue.</summary>
    public double[] LastDischarge { get; private init; } = [];
    public int[] QueuePlace { get; private init; } = [];

    public static LaneApproach Make(ApproachLane[] lanes, SignalSite? site, int arm, SignalMoves banned, float centre, Vector3 outDir,
        bool allowBlock = false)
    {
        var parent = new int[lanes.Length];
        int cars = 0;
        float reach = 0f;
        for (int i = 0; i < lanes.Length; i++)
        {
            parent[i] = -1;
            if (lanes[i].Kind != ApproachLaneKind.Car) continue;
            cars++;
            reach = Mathf.Max(reach, lanes[i].TaperFrom);
            float best = lanes[i].TaperFrom + 0.5f;
            foreach (int step in (ReadOnlySpan<int>)[-1, 1])
                for (int k = i + step; k >= 0 && k < lanes.Length; k += step)
                {
                    if (lanes[k].Kind != ApproachLaneKind.Car) continue;
                    if (lanes[k].TaperFrom > best) { best = lanes[k].TaperFrom; parent[i] = k; }
                    break;   // only the next car lane on that side
                }
        }
        return new LaneApproach
        {
            Lanes = lanes, Site = site, Arm = arm, Banned = banned, LaneCentre = centre, Out = outDir, AllowBlock = allowBlock,
            Parent = parent, MultiLane = cars > 1, Reach = reach, Crossings = new int[lanes.Length], OffsetSum = new float[lanes.Length],
            LastDischarge = Enumerable.Repeat(double.NegativeInfinity, Math.Max(1, lanes.Length)).ToArray(), QueuePlace = new int[Math.Max(1, lanes.Length)],
        };
    }

    /// <summary>A lane change into a pocket that appears at once beside its lane takes this long, m (from a few metres before it opens).</summary>
    private const float Change = 12f;

    /// <summary>
    /// Where a car bound for lane <paramref name="lane"/> drives <paramref name="d"/> m before the
    /// stop line, metres right of the original lane's centre: the lane it branches from until it
    /// opens, then over to its own over the taper (or a short lane change).
    /// </summary>
    public float Lateral(int lane, float d)
    {
        var l = Lanes[lane];
        float from = l.TaperFrom, full = l.FullFrom;
        int p = Parent[lane];
        if (p < 0) return l.Offset * Ramp(d, from, full);
        if (from - full < Change * 0.5f)
        {
            from = full + Change * 0.3f;
            full = Mathf.Max(0f, full - Change * 0.7f);
        }
        return Mathf.Lerp(Lateral(p, d), l.Offset, Ramp(d, from, full));
    }

    /// <summary>0 at <paramref name="from"/> m before the line, 1 from <paramref name="full"/> on.</summary>
    private static float Ramp(float d, float from, float full) =>
        from <= full + 0.01f ? (d <= full ? 1f : 0f) : Mathf.Clamp((from - d) / (from - full), 0f, 1f);

    /// <summary>The car lane for a turn: the one whose arrows show it and fewest others; else the one carrying the original lane on.</summary>
    public int LaneFor(SignalMoves turn, uint habit = 0)
    {
        int best = -1, bestCount = int.MaxValue, root = -1, ties = 0;
        for (int i = 0; i < Lanes.Length; i++)
        {
            var l = Lanes[i];
            if (l.Kind != ApproachLaneKind.Car) continue;
            if (Parent[i] < 0 && (root < 0 || l.TaperFrom > Lanes[root].TaperFrom)) root = i;
            if ((l.Moves & turn) == 0) continue;
            int count = System.Numerics.BitOperations.PopCount((uint)l.Moves);
            if (count < bestCount) { best = i; bestCount = count; ties = 1; }
            // several lanes show it equally (#700: two through lanes): the car's habit picks, so both carry cars
            else if (count == bestCount && habit % (uint)++ties == 0) best = i;
        }
        return best >= 0 ? best : root;
    }

    /// <summary>The bus lane for a turn (#1107): the first whose moves show it; -1 for none.</summary>
    public int BusLaneFor(SignalMoves turn)
    {
        for (int i = 0; i < Lanes.Length; i++)
            if (Lanes[i].Kind == ApproachLaneKind.Bus && (Lanes[i].Moves & turn) != 0) return i;
        return -1;
    }

    /// <summary>
    /// The car lane whose centre at the stop line lies nearest <paramref name="offset"/> (metres right of the road's centreline):
    /// the lane a junction path starts from (#818 phase 5); -1 without a car lane. A bus (<paramref name="bus"/>, #1107) takes a bus lane too.
    /// </summary>
    public int LaneNearest(float offset, bool bus = false)
    {
        int best = -1;
        float bestGap = float.MaxValue;
        for (int i = 0; i < Lanes.Length; i++)
        {
            if (Lanes[i].Kind != ApproachLaneKind.Car && !(bus && Lanes[i].Kind == ApproachLaneKind.Bus)) continue;
            float gap = Mathf.Abs(LaneCentre + Lanes[i].Offset - offset);
            if (gap < bestGap) { best = i; bestGap = gap; }
        }
        return best;
    }
}

/// <summary>
/// The drivable roads (or the railway) around the player, stitched into a graph traffic can
/// follow. Built from the same <c>.road</c> tiles the renderer draws, straight into world
/// coordinates, with endpoints snapped onto a half-metre lattice so a line cut at a kilometre
/// seam carries on into the next tile instead of ending there.
///
/// <para>
/// Immutable once built, except that it follows the origin (<see cref="Shift"/>). The traffic
/// manager rebuilds it as the player moves and simply swaps the reference; a vehicle keeps the
/// edge it is on and finds its next one by the endpoint key, which means the same junction in any
/// rebuild: keys are cells of the LV95 grid, so they do not change when the origin moves (#185).
/// </para>
/// </summary>
public sealed partial class LaneGraph
{
    public List<LaneEdge> Edges { get; } = new();

    /// <summary>The origin frame the edges' points are in.</summary>
    public OriginFrame Frame { get; private set; }

    /// <summary>Built from leaves' stand-in tiles (#1636): its keys are Earth places (<see cref="TilePlace.EarthKey"/>), not LV95.</summary>
    public bool OnLeaves { get; set; }

    private readonly Dictionary<long, List<(LaneEdge Edge, bool AtStart)>> _incident = new();

    /// <summary>RoadMeshBuilder's raised rail height (0.18) less the paint lift (0.02): RoadGen's RailRoadOverlap.RailTop.</summary>
    private const float EmbeddedRailSink = 0.16f;

    private LaneGraph(OriginFrame frame) => Frame = frame;

    /// <summary>
    /// An empty graph in <paramref name="origin"/>'s frame, for a mode's builder (#1060: the walk, ride and tram graphs of
    /// <c>Traffic.Walkers</c>, <c>Riders</c>, <c>Trams</c>) to fill with <see cref="Add"/>, off the main thread like <see cref="Build"/>.
    /// </summary>
    public static LaneGraph Empty(OriginFrame origin) => new(origin);

    /// <summary>
    /// Adds an edge a mode built (#1060) and ties both its ends to whatever else meets there: give its <see cref="LaneEdge.KeyStart"/>
    /// and <see cref="LaneEdge.KeyEnd"/> from <see cref="Key"/> on its LV95 ends, so it joins across tile seams and rebuilds.
    /// </summary>
    public LaneEdge Add(LaneEdge edge)
    {
        Edges.Add(edge);
        Link(edge.KeyStart, edge, true);
        Link(edge.KeyEnd, edge, false);
        return edge;
    }

    /// <summary>The traffic lights of the tiles it was built from (#353).</summary>
    public List<SignalSite> Signals { get; } = new();

    /// <summary>An approach's stop line is matched to an edge end this close to it.</summary>
    private const float StopReach = 15f;

    /// <summary>The snap cell of an LV95 point, laid out like world X/Z (east, then south).</summary>
    public static long Key(double e, double n) => TilePlace.Lv95Key(e, n);

    /// <summary>The snap cell of an LV95 point as a tile answers it (<see cref="TileId.Global"/>).</summary>
    public static long Key((double E, double N) p) => Key(p.E, p.N);

    /// <summary>
    /// Builds in one origin frame, taken once by the caller (a worker must not read a live origin
    /// that may move under it). Shift the result if the origin has moved since.
    /// </summary>
    public static LaneGraph Build(IEnumerable<RoadTile> tiles, OriginFrame origin, Func<RoadSegment, bool> keep, MoverKind kind = MoverKind.Car)
    {
        var g = new LaneGraph(origin);
        foreach (var tile in tiles)
        {
            var place = TilePlace.Of(origin, tile);
            g.OnLeaves |= place.OnLeaf;
            // the transitions' pieces (#818 phase 5): their lanes, which cars follow
            var transitionOf = tile.Transitions.Count == 0 ? null
                : tile.Transitions.ToDictionary(t => t.Segment, t => t, ReferenceEqualityComparer.Instance);
            foreach (var seg in tile.Segments)
            {
                if (seg.PointCount < 2 || !keep(seg)) continue;
                var pts = new Vector3[seg.PointCount];
                var cum = new float[seg.PointCount];
                // a rail embedded in a road (#124) lies at the road's height and its rail head is
                // the groove paint, not the raised rail a train's lift is measured from
                float sink = seg.Attributes.Has(RoadAttrFlags.Embedded) ? EmbeddedRailSink : 0f;
                long keyStart = 0, keyEnd = 0;
                for (int i = 0; i < pts.Length; i++)
                {
                    float x = seg.Points[i * 3], y = seg.Points[i * 3 + 1], z = seg.Points[i * 3 + 2];
                    pts[i] = place.World(x, y - sink, z);
                    if (i > 0) cum[i] = cum[i - 1] + pts[i].DistanceTo(pts[i - 1]);
                    if (i == 0) keyStart = place.Key(x, y, z);
                    if (i == pts.Length - 1) keyEnd = place.Key(x, y, z);
                }
                if (cum[^1] < 1f) continue;

                // an undivided road: each direction keeps to its rightmost lane, clear of a painted bike lane
                // (#700) and of a bus lane inside it (#1107: the edge lanes, as the paint shares the width); under 4.5 m the two
                // share the road and keep 0.3 m over, as before
                var at = seg.Attributes;
                var transition = transitionOf?.GetValueOrDefault(seg);
                // (#1107) a transition's piece (a junction's mouth) has the bus lane its strips have: where the junction plan dropped
                // it (Fit, room) or was built without bus lanes, its lanes are cars' there, whatever the line's attributes say
                if (transition is not null) at = WithoutPlannedAway(at, transition);
                int back = Math.Max(1, (int)at.LanesBackward), fwd = Math.Max(1, (int)at.LanesForward);
                bool shared = seg.Width < 4.5f;
                float leftBike = at.Left.EdgeLanes, rightBike = at.Right.EdgeLanes;
                int oneWayLanes = Math.Max(1, (int)Math.Max(at.LanesForward, at.LanesBackward));
                float rightLane = RoadCrossSection.RightLaneOffset(seg.Class, seg.Width, Math.Max(at.LanesForward, at.LanesBackward));
                float oneWayLane = RoadCrossSection.LaneWidth(seg.Class);
                // a one-way with a bus lane (#1107): its car lanes share what the edge lanes leave, as PaintEmitter paints them
                if (at.OneWay != 0 && (at.Left.HasBusLane || at.Right.HasBusLane))
                    (rightLane, oneWayLane) = OneWayBesideBus(at, seg.Width, oneWayLanes);
                var edge = new LaneEdge
                {
                    RightLaneFwd = shared ? 0.3f : RoadCrossSection.TwoWayLaneOffset(seg.Width, rightBike, leftBike, fwd, back),
                    RightLaneBwd = shared ? 0.3f : RoadCrossSection.TwoWayLaneOffset(seg.Width, leftBike, rightBike, back, fwd),
                    LanesFwd = shared ? 1 : fwd, LanesBwd = shared ? 1 : back,
                    OneWayLanes = oneWayLanes,
                    LaneWidth = at.OneWay != 0 ? oneWayLane
                        : shared ? 0f : RoadCrossSection.TwoWayLaneWidth(seg.Width, leftBike, rightBike, back, fwd),
                    BusFwd = BusCentre(at, seg.Width, 1), BusBwd = BusCentre(at, seg.Width, -1),
                    BusOnly = at.Has(RoadAttrFlags.BusOnly), TrolleyWire = at.Has(RoadAttrFlags2.TrolleyWire),
                    Points = pts, Cumulative = cum, Class = seg.Class, Flags = seg.Flags, Kind = kind,
                    Width = seg.Width, KeyStart = keyStart, KeyEnd = keyEnd,
                    OneWay = seg.Attributes.OneWay,
                    Running = seg.Rail?.Running ?? 0,
                    Rail = seg.Rail,
                    Yield = seg.Attributes.Flags & (RoadAttrFlags.YieldAtStart | RoadAttrFlags.YieldAtEnd),
                    StartControl = seg.Attributes.StartControl, EndControl = seg.Attributes.EndControl,
                    RightLane = rightLane,
                    Transition = transition,
                };
                g.Edges.Add(edge);
                if (edge.Transition is not null) g.Transitions++;
                g.Link(edge.KeyStart, edge, true);
                g.Link(edge.KeyEnd, edge, false);
            }
        }
        g.OrientDivided();
        // switches and crossings (#2063 phase 4, RNOD): each node's legs, their roles and the way each leaves the node
        foreach (var tile in tiles)
        {
            if (tile.Switches.Count == 0) continue;
            var place = TilePlace.Of(origin, tile);
            foreach (var sw in tile.Switches)
            {
                if (sw.Kind == SwitchKind.BufferStop) continue;
                var at = place.World(sw.X, sw.Y, sw.Z);
                var legs = new (SwitchLegRole Role, Vector3 Out)[sw.Legs.Length];
                for (int i = 0; i < legs.Length; i++)
                {
                    var d = place.World(sw.Legs[i].FarX, sw.Legs[i].FarY, sw.Legs[i].FarZ) - at;
                    d.Y = 0;
                    legs[i] = (sw.Legs[i].Role, d.Normalized());
                }
                g.Switches[place.Key(sw.X, sw.Y, sw.Z)] = new SwitchSite(sw.Kind, sw.SwitchId, sw.DivergingKmh, legs)
                {
                    Node = at, Hand = sw.Hand, ToeM = sw.ToeM, FrogM = sw.FrogM, RadiusM = sw.RadiusM, Ref = sw.Ref,
                };
            }
        }
        CollectPlatforms(g, tiles, origin);   // #2063 phase 5
        if (kind == MoverKind.Train) CollectRailSignals(g, tiles, origin);   // #2063 phase 6: signals on the edges, their blocks
        // #2191: running lines made consistent, after the signals (an edge with a block signal keeps its direction);
        // --runningfix off lists the changes without making them, to compare
        if (kind == MoverKind.Train) g.JudgeRunning(Core.CmdArgs.Value("--runningfix") != "off");
        // what follows is the cars' alone (#2251): the lights, the junction paths, their yields and approaches, the trolley wires.
        // A rail graph (read over the wide square) took every car path there as an edge: 31,854 "rail" edges round London for
        // 712 rail segments, seconds of build and hundreds of MB, and a random train could be put on a junction's car path
        if (kind != MoverKind.Car) return g;
        var matched = new Dictionary<(LaneEdge, bool), float>();
        var ends = new PointGrid(StopReach + 1f);
        int filed = 0;   // the edges whose ends are in it: two numbers each, the end before the start
        var unlit = new List<(RoadJunctionPath, LaneEdge)>();   // car paths of cores without lights (#1057: they give way to trams)
        var busLit = new List<(RoadJunctionPath Path, LaneEdge Edge)>();   // bus paths at the lights (#1107)
        var tie = new List<(LaneEdge Path, Vector3 From, Vector3 To)>();   // every car and bus path, its ends tied to their roads once all are in (#3020)
        foreach (var tile in tiles)
        {
            var place = TilePlace.Of(origin, tile);
            var sites = new SignalSite[tile.Signals.Count];
            for (int k = 0; k < sites.Length; k++)
            {
                var plan = tile.Signals[k].Plan;
                var outs = new Vector3[plan.Arms.Count];
                for (int a = 0; a < outs.Length; a++) outs[a] = place.Out(plan.Arms[a].Heading);
                g.Signals.Add(sites[k] = new SignalSite { Plan = plan, Out = outs, Rules = RulesOf(tile) });
                Vector3[] World(float[] f)
                {
                    var v = new Vector3[f.Length / 3];
                    for (int i = 0; i < v.Length; i++) v[i] = place.World(new Vector3(f[i * 3], f[i * 3 + 1], f[i * 3 + 2]));
                    return v;
                }
                var worldOf = new Dictionary<float[], Vector3[]>(ReferenceEqualityComparer.Instance);
                foreach (var line in tile.Signals[k].ConflictLines) sites[k].Lines.Add((line, worldOf[line.Points] = World(line.Points)));
                foreach (var pair in tile.Signals[k].ConflictPairs)
                    if (worldOf.TryGetValue(pair.EndingLine, out var ending) && worldOf.TryGetValue(pair.StartingLine, out var starting))
                        sites[k].Pairs.Add((pair, ending, starting));
                // its crossings (the debug drawing, #971): kerb to kerb between each arm's two pedestrian heads, moved along the arm
                // onto the zebra, which RoadGen paints 0.3 m on from the cars' stop line and 3 m deep (TileRewriter.Crossings)
                var sg = tile.Signals[k];
                foreach (var arm in sg.Poles.Where(p => (p.Flags & SignalPoleFlags.Pedestrian) != 0).GroupBy(p => p.Arm))
                {
                    var heads = arm.Select(p => place.World(new Vector3(p.X, p.Y, p.Z))).ToList();
                    if (heads.Count < 2 || arm.Key * 3 + 2 >= sg.Stops.Length || float.IsNaN(sg.Stops[arm.Key * 3])) continue;
                    var (a0, b0) = heads.SelectMany(x => heads, (x, y) => (x, y)).MaxBy(xy => xy.x.DistanceSquaredTo(xy.y));
                    var stop = place.World(new Vector3(sg.Stops[arm.Key * 3], sg.Stops[arm.Key * 3 + 1], sg.Stops[arm.Key * 3 + 2]));
                    var u = outs[arm.Key];
                    // the zebra's own bars where the tile has them: the yellow paint across the arm nearest the stop line
                    var zebra = stop - u * 1.8f;
                    float best = 8f;
                    foreach (var paint in tile.Paint)
                    {
                        if (paint.Type != PaintType.YellowSolid || paint.Shape != PaintShape.Triangles || paint.Vertices.Length < 9) continue;
                        var c = Vector3.Zero;
                        int nv = paint.Vertices.Length / 3;
                        for (int v = 0; v < nv; v++)
                            c += new Vector3(paint.Vertices[v * 3], paint.Vertices[v * 3 + 1], paint.Vertices[v * 3 + 2]);
                        c /= nv;
                        var at = place.World(c);
                        var d = at - stop;
                        float along = d.Dot(u), across = (d - u * along).Length();
                        if (along < 0.5f && -along < best && across < 15f) { best = -along; zebra = at; }
                    }
                    Vector3 On(Vector3 p) => p + u * (zebra - p).Dot(u);
                    int HalfOf(CrossingHalf half) => sg.Plan.Groups.FindIndex(g => g.Kind == SignalGroupKind.Pedestrian && g.Arm == arm.Key && g.Half == half);
                    // a two-stage crossing (#1030): each half from its kerb's head to the island's edge, where its walkers' line ends
                    const SignalPoleFlags Both = SignalPoleFlags.ArrivingHalf | SignalPoleFlags.DepartingHalf;
                    var poles = arm.ToList();
                    int island = poles.FindIndex(p => (p.Flags & Both) == Both);
                    if (island >= 0 && HalfOf(CrossingHalf.Arriving) is var inHalf and >= 0 && HalfOf(CrossingHalf.Departing) is var outHalf and >= 0)
                    {
                        var middle = heads[island];
                        foreach (var (half, walkers) in (ReadOnlySpan<(SignalPoleFlags, int)>)[(SignalPoleFlags.ArrivingHalf, inHalf), (SignalPoleFlags.DepartingHalf, outHalf)])
                        {
                            int kerb = poles.FindIndex(p => (p.Flags & Both) == half);
                            if (kerb < 0) continue;
                            var edge = middle;
                            float nearest = float.MaxValue;
                            foreach (var (line, points) in sites[k].Lines)
                                if (line.Group == walkers && line.Mover == ConflictMover.Walker)
                                    foreach (var end in (ReadOnlySpan<Vector3>)[points[0], points[^1]])
                                        if (end.DistanceSquaredTo(middle) < nearest) (nearest, edge) = (end.DistanceSquaredTo(middle), end);
                            sites[k].Walks.Add((On(heads[kerb]), On(edge), arm.Key, walkers));
                        }
                        continue;
                    }
                    int whole = sg.Plan.Groups.FindIndex(g => g.Kind == SignalGroupKind.Pedestrian && g.Arm == arm.Key);
                    sites[k].Walks.Add((On(a0), On(b0), arm.Key, whole));
                }
            }
            // the junction paths (#818 phase 5): each a one-way edge from the road end at its arm's mouth to the exit's; their ends meet
            // those roads, so JoinTrimmedEnds leaves the junction to them. Cars only (riders are not traffic)
            // (per lit junction, its movements for the points where its turning cars give way, #1046)
            var ways = sites.Select(_ => new List<(ConflictWay Way, LaneEdge? Edge)>()).ToArray();
            foreach (var jpath in tile.JunctionPaths)
            {
                // a riders' path at the lights: kept for the debug drawing only (#971)
                if (jpath.Kind is JunctionPathKind.Bike or JunctionPathKind.Path && jpath.PointCount >= 2 && jpath.Signal >= 0 && jpath.Signal < sites.Length)
                {
                    var ride = new Vector3[jpath.PointCount];
                    for (int i = 0; i < ride.Length; i++)
                        ride[i] = place.World(new Vector3(jpath.Points[i * 3], jpath.Points[i * 3 + 1], jpath.Points[i * 3 + 2]));
                    sites[jpath.Signal].Rides.Add((ride, jpath.Group, jpath.Move));
                    ways[jpath.Signal].Add((new ConflictWay(jpath.Points, jpath.Group, ConflictMover.Bike, jpath.Move, jpath.Width * 0.5f), null));
                }
                // a tram path at the lights (#1057): its trams are a movement the turning cars give way to; the trams drive it (BuildTrams)
                if (jpath.Kind == JunctionPathKind.Tram && jpath.PointCount >= 2 && jpath.Signal >= 0 && jpath.Signal < sites.Length)
                    ways[jpath.Signal].Add((new ConflictWay(jpath.Points, jpath.Group, ConflictMover.Tram, jpath.Move, jpath.Width * 0.5f), null));
                bool busPath = jpath.Kind == JunctionPathKind.Bus;   // #1107: a bus lane's path, for buses only
                if (jpath.Kind != JunctionPathKind.Car && !busPath || jpath.PointCount < 2) continue;
                int n = jpath.PointCount;
                var pts = new Vector3[n];
                var cum = new float[n];
                for (int i = 0; i < n; i++)
                {
                    pts[i] = place.World(new Vector3(jpath.Points[i * 3], jpath.Points[i * 3 + 1], jpath.Points[i * 3 + 2]));
                    if (i > 0) cum[i] = cum[i - 1] + pts[i].DistanceTo(pts[i - 1]);
                }
                if (cum[^1] < 0.5f) continue;
                var site = jpath.Signal >= 0 && jpath.Signal < sites.Length ? sites[jpath.Signal] : null;
                var edge = new LaneEdge
                {
                    Points = pts, Cumulative = cum, Class = jpath.Junction.Class, Width = Math.Max(jpath.Width, jpath.ToWidth), OneWay = 1, Connector = true,
                    KeyStart = place.Key(jpath.From.X, jpath.From.Y, jpath.From.Z), KeyEnd = place.Key(jpath.To.X, jpath.To.Y, jpath.To.Z),
                    Path = new JunctionPathInfo(jpath.Move, jpath.From.Offset, jpath.To.Offset, site, site is null ? -1 : jpath.Group),
                    BusOnly = busPath,
                };
                if (busPath)
                {
                    // (#1107) not in the cars' graph: in its own list and ends, which only a bus's way on reads (Leaving with bus)
                    g.BusPaths.Add(edge);
                    Link(g._busIncident, edge.KeyStart, edge, true);
                    Link(g._busIncident, edge.KeyEnd, edge, false);
                    tie.Add((edge, place.World(new Vector3(jpath.From.X, jpath.From.Y, jpath.From.Z)), place.World(new Vector3(jpath.To.X, jpath.To.Y, jpath.To.Z))));
                    // its buses a movement the cars turning across the bus lane give way to (they read who is on its edge)
                    if (site is not null)
                    {
                        ways[jpath.Signal].Add((new ConflictWay(jpath.Points, jpath.Group, ConflictMover.Bus, jpath.Move, jpath.Width * 0.5f), edge));
                        busLit.Add((jpath, edge));
                    }
                    continue;
                }
                g.Edges.Add(edge);
                g.Link(edge.KeyStart, edge, true);
                g.Link(edge.KeyEnd, edge, false);
                g.Paths++;
                tie.Add((edge, place.World(new Vector3(jpath.From.X, jpath.From.Y, jpath.From.Z)), place.World(new Vector3(jpath.To.X, jpath.To.Y, jpath.To.Z))));
                if (site is not null) ways[jpath.Signal].Add((new ConflictWay(jpath.Points, jpath.Group, ConflictMover.Car, jpath.Move, jpath.Width * 0.5f), edge));
                else unlit.Add((jpath, edge));
            }
            for (int k = 0; k < sites.Length; k++)
                if (ways[k].Any(w => w.Edge is not null)) Yields(sites[k].Plan, sites[k].Rules, tile.Signals[k].ConflictLines, ways[k]);
            // without lights its cars give way to its trams (#1057)
            TramYields(tile, unlit);
            // (#2228) the junctions without lights whose drivers take turns: stops, all-way stops, first to arrive
            if (kind == MoverKind.Car) g.TurnSitesOf(tile, unlit);
            unlit.Clear();
            // the lanes of every approach the tile records (#353), then any signalised approach it does not (an older tile)
            var recorded = new HashSet<(int, int)>();
            foreach (var r in tile.Approaches)
            {
                var site = r.Signal >= 0 && r.Signal < sites.Length && r.SignalArm < sites[r.Signal].Out.Length ? sites[r.Signal] : null;
                if (site is not null) recorded.Add((r.Signal, r.SignalArm));
                var approach = LaneApproach.Make(r.Lanes.ToArray(), site, r.SignalArm, r.Banned, r.LaneCentre, place.Out(r.Heading), r.AllowBlock);
                g.Attach(approach, place.World(new Vector3(r.X, r.Y, r.Z)), matched, ends, ref filed);
            }
            // a bus path at the lights from an arm with no car approach (#1107: a one-way out with a contraflow bus lane in, J24): the
            // bus lane's own approach, so its buses stop at its line for their group
            g.BusApproaches(busLit, sites, place);
            busLit.Clear();
            for (int k = 0; k < sites.Length; k++)
            {
                var signal = tile.Signals[k];
                for (int a = 0; a < sites[k].Out.Length; a++)
                {
                    if (!signal.Plan.Arms[a].In || float.IsNaN(signal.Stops[a * 3]) || recorded.Contains((k, a))) continue;
                    var moves = SignalMoves.None;
                    for (int to = 0; to < signal.Plan.Arms.Count; to++)
                        if (to != a && signal.Plan.Arms[to].Out) moves |= SignalPlan.Turn(signal.Plan.Arms, a, to);
                    var approach = LaneApproach.Make([new ApproachLane(0f, 0f, 0f, moves, ApproachLaneKind.Car)], sites[k], a, SignalMoves.None, 0f, sites[k].Out[a]);
                    g.Attach(approach, place.World(new Vector3(signal.Stops[a * 3], signal.Stops[a * 3 + 1], signal.Stops[a * 3 + 2])), matched, ends, ref filed);
                }
            }
        }
        g.TiePathEnds(tie);   // #3020
        MarkTrolleyWires(g, tiles, origin);   // #1107
        return g;
    }

    /// <summary>The path ends tied to their own roads (#3020) and those left open (no road resolved: every road there stays theirs).</summary>
    public int PathEndsTied { get; private set; }
    public int PathEndsOpen { get; private set; }

    /// <summary>
    /// Ties each junction path's ends to its own roads (#3020): of the roads ending within the cells there and drivable the path's way
    /// (into the core at its start, out of it at its end), the ones <see cref="PathRoadTie"/> finds its lane on. Once per build.
    /// </summary>
    private void TiePathEnds(List<(LaneEdge Path, Vector3 From, Vector3 To)> paths)
    {
        var roads = new List<LaneEdge>();
        var ends = new List<PathRoadTie.RoadEnd>();
        Span<int> own = stackalloc int[8];
        foreach (var (path, from, to) in paths)
        {
            if (path.Path is not { } info || path.Points.Length < 2) continue;
            for (int side = 0; side < 2; side++)
            {
                bool start = side == 0;
                var at = start ? from : to;
                var lane = start ? path.Points[0] : path.Points[^1];
                var outward = start ? path.Points[0] - path.Points[1] : path.Points[^1] - path.Points[^2];
                roads.Clear();
                ends.Clear();
                foreach (var (road, atStart) in Incident(start ? path.KeyStart : path.KeyEnd))
                {
                    if (road.Path is not null || road.Points.Length < 2) continue;
                    // driven into the core at the path's start (toward this end of it), out of it at the path's end
                    bool forward = start ? !atStart : atStart;
                    if (road.OneWay == 1 && !forward || road.OneWay == -1 && forward) continue;
                    var p = atStart ? road.Points[0] : road.Points[^1];
                    var o = (atStart ? road.Points[1] : road.Points[^2]) - p;
                    o.Y = 0f;
                    if (o.LengthSquared() < 1e-8f) continue;
                    o = o.Normalized();
                    roads.Add(road);
                    ends.Add(new PathRoadTie.RoadEnd(p.X, p.Z, o.X, o.Z, road.Width * 0.5f));
                }
                if (roads.Count == 0) continue;
                outward.Y = 0f;
                if (outward.LengthSquared() < 1e-8f) { PathEndsOpen++; continue; }
                outward = outward.Normalized();
                int n = PathRoadTie.Own(at.X, at.Z, start ? info.FromOffset : info.ToOffset, lane.X, lane.Z, outward.X, outward.Z,
                    System.Runtime.InteropServices.CollectionsMarshal.AsSpan(ends), own);
                if (n == 0) { PathEndsOpen++; continue; }
                var tied = new LaneEdge[n];
                for (int i = 0; i < n; i++) tied[i] = roads[own[i]];
                if (start) path.StartRoads = tied;
                else path.EndRoads = tied;
                PathEndsTied++;
            }
        }
    }

    /// <summary>
    /// Whether a mover may go from <paramref name="from"/> straight on along <paramref name="to"/> where they meet (#3020): a junction
    /// path only onto its own road, a road only into the paths that start on it. True where a path's end left its roads open.
    /// </summary>
    public static bool Joins(LaneEdge from, LaneEdge to)
    {
        if (from.Path is not null && to.Path is null) return from.EndRoads is not { } r || Array.IndexOf(r, to) >= 0;
        if (from.Path is null && to.Path is not null) return to.StartRoads is not { } s || Array.IndexOf(s, from) >= 0;
        return true;
    }

    /// <summary>The junction paths it holds (#818 phase 5).</summary>
    public int Paths { get; private set; }

    // ---- bus lanes (#1107) ----------------------------------------------------------------------

    /// <summary>The bus lane's centre for a bus travelling <paramref name="travel"/> (#1107; <see cref="RoadCrossSection.BusCentre"/>, shared with RoadGen's export).</summary>
    internal static float BusCentre(RoadAttributes at, float width, int travel) => RoadCrossSection.BusCentre(at, width, travel);

    /// <summary>
    /// A transition piece's attributes without the bus lanes its strips do not have (#1107): a side's lane stays only where a
    /// <see cref="StripKind.BusLane"/> strip runs its way. Bus lanes the junction plan dropped are not driven as bus lanes there.
    /// </summary>
    internal static RoadAttributes WithoutPlannedAway(RoadAttributes at, RoadTransition tr)
    {
        if (!at.Left.HasBusLane && !at.Right.HasBusLane) return at;
        bool Has(sbyte travel) => tr.Strips.Exists(x => x.Kind == StripKind.BusLane && x.Travel == travel);
        if (at.Left.HasBusLane && !Has(at.Left.BusTravel)) at = at with { Left = at.Left with { BusDm = 0, BusTravel = 0 } };
        if (at.Right.HasBusLane && !Has(at.Right.BusTravel)) at = at with { Right = at.Right with { BusDm = 0, BusTravel = 0 } };
        return at;
    }

    /// <summary>A one-way with a bus lane: its rightmost car lane and the lanes' width (#1107; <see cref="RoadCrossSection.OneWayBesideBus"/>, shared with RoadGen's export).</summary>
    internal static (float Right, float Lane) OneWayBesideBus(RoadAttributes at, float width, int lanes) => RoadCrossSection.OneWayBesideBus(at, width, lanes);

    /// <summary>
    /// The bus paths of a lit junction whose arm has no approach of the cars' (#1107: a one-way out with a contraflow bus lane in,
    /// J24): the bus lane's own approach on the road arriving there, one lane of kind Bus with the paths' moves, its line at the
    /// road's end where the paths start, so a bus stops there for its group (<see cref="Traffic"/> reads the group off its path).
    /// Not in <see cref="Approaches"/> (the cars' counts).
    /// </summary>
    private void BusApproaches(List<(RoadJunctionPath Path, LaneEdge Edge)> paths, SignalSite[] sites, TilePlace place)
    {
        if (paths.Count == 0) return;
        var wanted = new Dictionary<(LaneEdge, bool), (SignalSite Site, int Arm, SignalMoves Moves, float Centre)>();
        foreach (var (jpath, edge) in paths)
        {
            if (edge.Path is not { Site: { } site, Group: >= 0 } info || info.Group >= site.Plan.Groups.Count) continue;
            foreach (var (road, atStart) in Incident(edge.KeyStart))
            {
                bool forward = !atStart;   // driven toward the path's start
                if (road.Path is not null || road.BusLane(forward) is not { } centre) continue;
                if ((forward ? road.ApproachAtEnd : road.ApproachAtStart) is not null) continue;   // the cars' approach has its bus lane (J23)
                int arm = site.Plan.Groups[info.Group].Arm;
                var key = (road, forward);
                wanted[key] = wanted.TryGetValue(key, out var w) ? w with { Moves = w.Moves | info.Move } : (site, arm, info.Move, centre);
            }
        }
        foreach (var ((road, forward), (site, arm, moves, centre)) in wanted)
        {
            if (arm < 0 || arm >= site.Out.Length) continue;
            var approach = LaneApproach.Make([new ApproachLane(0f, 0f, 0f, moves, ApproachLaneKind.Bus)], site, arm, SignalMoves.None, centre, site.Out[arm]);
            approach.Stop = forward ? road.Points[^1] : road.Points[0];
            if (forward) road.ApproachAtEnd = (approach, 0f);
            else road.ApproachAtStart = (approach, 0f);
            BusOnlyApproaches++;
        }
    }

    /// <summary>The bus lanes' own approaches it made (#1107, <see cref="BusApproaches"/>).</summary>
    public int BusOnlyApproaches { get; private set; }

    /// <summary>A road counts as under a trolley wire when this share of its points has a trolley wire within <see cref="WireCell"/> or so (#1107).</summary>
    private const float WiredShare = 0.6f, WireCell = 4f;

    /// <summary>
    /// The roads and bus paths under a trolleybus overhead (#1107, <see cref="LaneEdge.TrolleyWire"/>): besides the attribute's
    /// (<see cref="RoadAttrFlags2.TrolleyWire"/>), those along a tile's trolley <see cref="CatenaryWire"/>s (a junction's core, a
    /// line drawn without the tag), most of their points within a few metres of a wire.
    /// </summary>
    private static void MarkTrolleyWires(LaneGraph g, IEnumerable<RoadTile> tiles, OriginFrame origin)
    {
        HashSet<long>? cells = null;
        foreach (var tile in tiles)
        {
            if (tile.CatenaryWires.Count == 0) continue;
            var place = TilePlace.Of(origin, tile);
            foreach (var w in tile.CatenaryWires)
            {
                if (w.Line != CatenaryLine.Trolley || w.Points.Length < 6) continue;
                cells ??= new();
                for (int i = 3; i + 2 < w.Points.Length; i += 3)
                {
                    var a = place.World(w.Points[i - 3], w.Points[i - 2], w.Points[i - 1]);
                    var b = place.World(w.Points[i], w.Points[i + 1], w.Points[i + 2]);
                    int n = Math.Max(1, (int)Math.Ceiling(a.DistanceTo(b) / (WireCell * 0.5f)));
                    for (int k = 0; k <= n; k++) cells.Add(WireKey(a.Lerp(b, k / (float)n), 0, 0));
                }
            }
        }
        if (cells is null) return;
        bool Near(Vector3 p)
        {
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                    if (cells.Contains(WireKey(p, dx, dz))) return true;
            return false;
        }
        foreach (var list in (ReadOnlySpan<List<LaneEdge>>)[g.Edges, g.BusPaths])
            foreach (var e in list)
            {
                if (e.TrolleyWire || e.Kind != MoverKind.Car) continue;
                int n = Math.Max(1, (int)(e.Length / WireCell)), near = 0;
                for (int k = 0; k <= n; k++) if (Near(e.Sample(e.Length * k / n).Pos)) near++;
                if (near >= WiredShare * (n + 1)) e.TrolleyWire = true;
            }
    }

    private static long WireKey(Vector3 p, int dx, int dz) =>
        ((long)(Mathf.FloorToInt(p.X / WireCell) + dx) << 32) ^ (uint)(Mathf.FloorToInt(p.Z / WireCell) + dz);

    /// <summary>Half the depth of a zebra (m): RoadGen paints them 3 m deep (<c>TileRewriter.Crossings</c>).</summary>
    private const float ZebraHalf = 1.5f;

    /// <summary>
    /// The points where each car path of a lit junction gives way (#1046): its <paramref name="ways"/> (car paths with their edges,
    /// riders' paths) and its walkers' lines (<c>CPAR</c>, #979; none in an older tile), all in the signal's tile's frame.
    /// </summary>
    private static void Yields(SignalPlan plan, RulesProfile rules, List<RoadConflictLine> lines, List<(ConflictWay Way, LaneEdge? Edge)> ways)
    {
        foreach (var line in lines)
            if (line.Mover == ConflictMover.Walker) ways.Add((new ConflictWay(line.Points, line.Group, ConflictMover.Walker, SignalMoves.None, ZebraHalf), null));
        var all = ways.Select(w => w.Way).ToList();
        var conflicts = plan.Conflicts();
        for (int i = 0; i < ways.Count; i++)
        {
            if (ways[i].Edge is not { Path: { } path }) continue;
            path.Yields = ConflictPoints.For(plan, conflicts, all, i)
                .Select(y => new PathYield(y.At, y.Out, all[y.Other].Group, all[y.Other].Mover, ways[y.Other].Edge, y.Enter)).ToArray();
            // (#2228) where it turns on its red, or on a left arrow gone dark, it gives way to everything it meets
            bool arrow = path.Group >= 0 && path.Group < plan.Groups.Count && plan.Groups[path.Group].Kind == SignalGroupKind.LeftArrow;
            if (rules.RightTurnOnRed && path.Move is SignalMoves.Right or SignalMoves.Left || arrow)
                path.Unprotected = ConflictPoints.OnRed(all, i)
                    .Select(y => new PathYield(y.At, y.Out, all[y.Other].Group, all[y.Other].Mover, ways[y.Other].Edge, y.Enter)).ToArray();
        }
    }

    /// <summary>
    /// The rules a tile's roads follow (#2228): <c>--rules</c>' profile where one is forced (a fixture or test region laid out under
    /// another profile, <see cref="PlaceRules.Override"/>), else the profile of the leaf the tile came from (#2216).
    /// </summary>
    public static RulesProfile RulesOf(RoadTile tile) => RulesProfile.Of(PlaceRules.Override ?? tile.Profile);

    /// <summary>Its edges that are a transition's pieces, whose lanes cars follow (#818 phase 5).</summary>
    public int Transitions { get; private set; }

    /// <summary>A rail node's switch (#2063 phase 4, <c>RNOD</c>): its kind, id, diverging speed, and its legs' roles and directions out of the node.</summary>
    public sealed class SwitchSite(SwitchKind kind, ulong id, byte divergingKmh, (SwitchLegRole Role, Vector3 Out)[] legs)
    {
        public SwitchKind Kind { get; } = kind;
        public ulong Id { get; } = id;
        public byte DivergingKmh { get; } = divergingKmh;
        public (SwitchLegRole Role, Vector3 Out)[] Legs { get; } = legs;
        /// <summary>The node in world space (moved with the graph), and the record's measures, for the debug view.</summary>
        public Vector3 Node { get; set; }
        public SwitchHand Hand { get; init; }
        public float ToeM { get; init; }
        public float FrogM { get; init; }
        public float RadiusM { get; init; }
        public string? Ref { get; init; }

        public void Shift(OriginShift shift)
        {
            Node = shift.Point(Node);
            var basis = shift.Transform.Basis;
            for (int i = 0; i < Legs.Length; i++) Legs[i].Out = (basis * Legs[i].Out).Normalized();
        }

        /// <summary>The leg a direction out of the node runs along (the nearest), -1 when none is within 45 degrees.</summary>
        public int LegOf(Vector3 dir)
        {
            dir.Y = 0;
            dir = dir.Normalized();
            int best = -1;
            float bestDot = 0.7f;
            for (int i = 0; i < Legs.Length; i++)
            {
                float d = Legs[i].Out.Dot(dir);
                if (d > bestDot) (bestDot, best) = (d, i);
            }
            return best;
        }

        /// <summary>
        /// Whether a train arriving along leg <paramref name="from"/> may leave along leg <paramref name="to"/>: through a turnout
        /// trunk to straight or diverging and back, never straight to diverging; through a diamond each straight pair (legs 0-1,
        /// 2-3); through a slip any leg on the far side.
        /// </summary>
        public bool Allows(int from, int to)
        {
            if (from < 0 || to < 0 || from == to) return false;
            var (a, b) = (Legs[from].Role, Legs[to].Role);
            return Kind switch
            {
                SwitchKind.Diamond => (from ^ 1) == to,
                SwitchKind.SingleSlip or SwitchKind.DoubleSlip => Legs[from].Out.Dot(Legs[to].Out) < -0.5f,
                _ => a == SwitchLegRole.Trunk ? b != SwitchLegRole.Trunk : b == SwitchLegRole.Trunk,
            };
        }
    }

    /// <summary>The rail graph's switches by their node's key (#2063 phase 4); empty on a road graph and an older tile.</summary>
    public Dictionary<long, SwitchSite> Switches { get; } = new();

    /// <summary>Every approach tied to an edge (#353).</summary>
    public List<LaneApproach> Approaches { get; } = new();

    /// <summary>
    /// Ties an approach (#353) to the edge that ends at it: the end nearest its stop point, of an
    /// edge driven toward the junction along the arm (the nearest approach wins an end). Where the
    /// stop line lies before that end is what a car stops at. The ends come from <paramref name="ends"/>, not from a walk over
    /// every edge (#2844: approaches x edges was the hottest method of a launch in a city); edges only get added while a graph
    /// is built, so those since the last call are filed first (<paramref name="filed"/>).
    /// </summary>
    private void Attach(LaneApproach approach, Vector3 stop, Dictionary<(LaneEdge, bool), float> matched, PointGrid ends, ref int filed)
    {
        LaneEdge? best = null;
        bool bestAtEnd = false;
        float bestDist = StopReach, bestBack = 0f;
        int bestNo = -1;
        for (; filed < Edges.Count; filed++)
        {
            ends.Add(Edges[filed].Points[^1], filed * 2);
            ends.Add(Edges[filed].Points[0], filed * 2 + 1);
        }
        foreach (int no in ends.Near(stop))
        {
            var e = Edges[no >> 1];
            bool atEnd = (no & 1) == 0;
            if (atEnd ? e.OneWay < 0 : e.OneWay > 0) continue;   // driven toward that end
            var end = atEnd ? e.Points[^1] : e.Points[0];
            float d = new Vector2(end.X - stop.X, end.Z - stop.Z).Length();
            if (d > bestDist || d == bestDist && no >= bestNo) continue;   // of two as near, the first in the list
            var dir = atEnd ? e.Sample(e.Length).Tangent : -e.Sample(0f).Tangent;
            var flat = new Vector3(dir.X, 0f, dir.Z).Normalized();
            if (flat.Dot(-approach.Out) < 0.7f) continue;   // driving into the junction along this arm
            best = e; bestAtEnd = atEnd; bestDist = d; bestNo = no;
            bestBack = (end - stop).Dot(flat);
        }
        if (best is null || matched.TryGetValue((best, bestAtEnd), out float taken) && taken <= bestDist) return;
        matched[(best, bestAtEnd)] = bestDist;
        if ((bestAtEnd ? best.ApproachAtEnd : best.ApproachAtStart) is { } displaced) Approaches.Remove(displaced.Approach);
        approach.Stop = stop;
        Approaches.Add(approach);
        if (bestAtEnd) best.ApproachAtEnd = (approach, bestBack);
        else best.ApproachAtStart = (approach, bestBack);
    }

    private void Link(long key, LaneEdge edge, bool atStart) => Link(_incident, key, edge, atStart);

    private static void Link(Dictionary<long, List<(LaneEdge Edge, bool AtStart)>> into, long key, LaneEdge edge, bool atStart)
    {
        if (!into.TryGetValue(key, out var list)) into[key] = list = new();
        list.Add((edge, atStart));
    }

    /// <summary>How many edge ends meet at a point: 2 is a road carrying on (a tile seam, a split line), 3 or more a junction.</summary>
    public int Degree(long key) => Incident(key).Count();

    /// <summary>
    /// Whether another road meeting at <paramref name="key"/> is more important than <paramref name="edge"/> (a lower
    /// class): the car on <paramref name="edge"/> gives way. Also across a short connector (<see cref="JoinTrimmedEnds"/>):
    /// a side road trimmed back from the main road meets only its connectors, of its own class.
    /// </summary>
    public bool GivesWay(long key, LaneEdge edge) => Incident(key).Any(o => o.Edge != edge
        && (o.Edge.Class < edge.Class
            || (o.Edge.Length < 20f && Incident(o.AtStart ? o.Edge.KeyEnd : o.Edge.KeyStart).Any(f => f.Edge != o.Edge && f.Edge != edge && f.Edge.Class < edge.Class))));

    /// <summary>
    /// Joins road ends that stop short of each other with a straight connector edge: the road
    /// generator trims every road back from its junction polygon, so the roads meeting at a junction
    /// no longer share an endpoint (<see cref="UnitSport.Player.RaceRoute"/> looks 18 m around for the
    /// same reason). Without it every such junction was a dead end to the traffic: cars turned round on
    /// the spot in the middle of the junction, in front of the racers (#85). Only ends nothing else
    /// meets, only within <paramref name="reach"/> m, and only where both roads point at the gap (no
    /// connector turns a car back the way it came).
    /// </summary>
    public void JoinTrimmedEnds(float reach = 18f)
    {
        var ends = new List<(LaneEdge Edge, bool AtStart, Vector3 At, Vector3 Out)>();
        foreach (var e in Edges)
        {
            if (Degree(e.KeyStart) == 1) ends.Add((e, true, e.Points[0], -e.Sample(0f).Tangent));
            if (Degree(e.KeyEnd) == 1) ends.Add((e, false, e.Points[^1], e.Sample(e.Length).Tangent));
        }
        for (int i = 0; i < ends.Count; i++)
            for (int j = i + 1; j < ends.Count; j++)
            {
                var (a, b) = (ends[i], ends[j]);
                if (a.Edge == b.Edge) continue;
                var gap = b.At - a.At;
                float d = new Vector2(gap.X, gap.Z).Length();
                if (d < 1f || d > reach || Mathf.Abs(gap.Y) > 3f) continue;
                var dir = new Vector3(gap.X, 0, gap.Z) / d;
                if (new Vector3(a.Out.X, 0, a.Out.Z).Normalized().Dot(dir) < 0.3f
                    || new Vector3(b.Out.X, 0, b.Out.Z).Normalized().Dot(-dir) < 0.3f) continue;
                var link = new LaneEdge
                {
                    Points = new[] { a.At, b.At }, Cumulative = new[] { 0f, gap.Length() },
                    Class = (RoadClass)Mathf.Max((int)a.Edge.Class, (int)b.Edge.Class),
                    Width = Mathf.Min(a.Edge.Width, b.Edge.Width),
                    KeyStart = a.AtStart ? a.Edge.KeyStart : a.Edge.KeyEnd,
                    KeyEnd = b.AtStart ? b.Edge.KeyStart : b.Edge.KeyEnd,
                    Connector = true,
                };
                Edges.Add(link);
                Link(link.KeyStart, link, true);
                Link(link.KeyEnd, link, false);
            }
    }

    /// <summary>
    /// The origin moved (#185): every edge follows, and the graph is in the frame <paramref name="now"/>. Each edge moves once per
    /// <paramref name="pass"/> (<see cref="LaneEdge.ShiftOnce"/>), since a vehicle may still drive on an edge of an older graph
    /// and a mode's graph holds the roads' own. A city's graphs hold a million points (Geneva: 110,000 edges, 1.1 million
    /// points; 100-380 ms a re-anchor on one thread, #1764): they move in parallel, in blocks.
    /// </summary>
    public void Shift(OriginShift shift, OriginFrame now, int pass)
    {
        var edges = Edges;
        if (edges.Count < ParallelShiftEdges)
            foreach (var e in edges) e.ShiftOnce(shift, pass);
        else
            System.Threading.Tasks.Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(0, edges.Count, ShiftBlock), range =>
            {
                for (int i = range.Item1; i < range.Item2; i++) edges[i].ShiftOnce(shift, pass);
            });
        foreach (var e in BusPaths) e.ShiftOnce(shift, pass);   // #1107
        foreach (var a in Approaches) a.Stop = shift.Point(a.Stop);
        foreach (var s in Signals) s.Shift(shift);
        foreach (var sw in Switches.Values) sw.Shift(shift);   // #2063 phase 4
        foreach (var st in Stations) st.At = shift.Point(st.At);   // #2063 phase 5
        foreach (var pl in Platforms) pl.Shift(shift);
        ShiftRailSignals(shift);   // #2063 phase 6
        Frame = now;
    }

    /// <summary>Under this many edges a graph moves on the calling thread; past it, in blocks of <see cref="ShiftBlock"/> on the pool.</summary>
    private const int ParallelShiftEdges = 4096, ShiftBlock = 2048;

    /// <summary>Road ends with nothing joining them: cul-de-sacs, and the edge of what is loaded.</summary>
    public int DeadEnds => Edges.Sum(e => (Degree(e.KeyStart) == 1 ? 1 : 0) + (Degree(e.KeyEnd) == 1 ? 1 : 0));

    /// <summary>
    /// The edge ends at a point: its snap cell and the eight around it. Two ends 0.1 m apart can round
    /// into neighbouring 0.5 m cells, and a road then "ended" there — measured on the Mollendruz pass,
    /// traffic turned round on the spot in mid-road in front of the racers (#85).
    /// </summary>
    private IEnumerable<(LaneEdge Edge, bool AtStart)> Incident(long key) => Incident(_incident, key);

    private static IEnumerable<(LaneEdge Edge, bool AtStart)> Incident(Dictionary<long, List<(LaneEdge Edge, bool AtStart)>> ends, long key)
    {
        if (ends.Count == 0) yield break;
        int x = (int)(key >> 32), z = (int)(uint)key;
        for (int dx = -1; dx <= 1; dx++)
            for (int dz = -1; dz <= 1; dz++)
                if (ends.TryGetValue(((long)(x + dx) << 32) ^ (uint)(z + dz), out var list))
                    foreach (var end in list) yield return end;
    }

    /// <summary>
    /// Everything leaving a junction that may be driven away from it. A car never takes a bus-only road (#1107); a bus
    /// (<paramref name="bus"/>) does, and the junction's bus paths, and a one-way against its cars along a contraflow bus lane.
    /// </summary>
    public IEnumerable<(LaneEdge Edge, bool Forward)> Leaving(long key, bool bus = false)
    {
        foreach (var (edge, atStart) in Incident(key))
        {
            bool forward = atStart;   // leaving from its start means driving in drawing order
            if (bus ? !edge.BusMay(forward) : edge.BusOnly || edge.OneWay == 1 && !forward || edge.OneWay == -1 && forward) continue;
            yield return (edge, forward);
        }
        if (!bus) yield break;
        foreach (var (edge, atStart) in Incident(_busIncident, key))
            if (atStart) yield return (edge, true);
    }

    /// <summary>The junctions' bus paths (#1107, <c>JPTH</c> Bus): one-way edges a bus takes from its bus lane, not in <see cref="Edges"/>.</summary>
    public List<LaneEdge> BusPaths { get; } = new();

    private readonly Dictionary<long, List<(LaneEdge Edge, bool AtStart)>> _busIncident = new();

    /// <summary>Everything that may be driven into a junction (for <c>--trafficcheck --feed</c>, #353).</summary>
    public IEnumerable<(LaneEdge Edge, bool Forward)> Entering(long key)
    {
        foreach (var (edge, atStart) in Incident(key))
        {
            bool forward = !atStart;   // arriving at its end means driving in drawing order
            if (edge.BusOnly) continue;   // (#1107) no car comes off a bus-only road
            if (edge.OneWay == 1 && !forward) continue;
            if (edge.OneWay == -1 && forward) continue;
            yield return (edge, forward);
        }
    }

    /// <summary>
    /// swissTLM3D draws a divided road as two centrelines and records nothing about which way
    /// each carries traffic. Switzerland drives on the right, so each carriageway runs with the
    /// other one on its LEFT: find the partner beside the middle of each line and read the
    /// direction off which side it is on. Guessing instead sends half of all motorway traffic
    /// the wrong way down its carriageway.
    /// </summary>
    private void OrientDivided()
    {
        const float Cell = 30f;
        var grid = new Dictionary<long, List<(LaneEdge Edge, Vector3 P)>>();
        long CellKey(Vector3 p) => ((long)Mathf.FloorToInt(p.X / Cell) << 32) ^ (uint)Mathf.FloorToInt(p.Z / Cell);

        var divided = Edges.Where(e => (e.Flags & RoadFlags.Divided) != 0).ToList();
        foreach (var e in divided)
            foreach (var p in e.Points)
            {
                long k = CellKey(p);
                if (!grid.TryGetValue(k, out var l)) grid[k] = l = new();
                l.Add((e, p));
            }

        foreach (var e in divided)
        {
            if (e.OneWay != 0) continue;   // stored in the tile (v3): the build already decided
            var (mid, t) = e.Sample(e.Length * 0.5f);
            var right = new Vector3(-t.Z, 0, t.X).Normalized();
            float votes = 0;
            int cx = Mathf.FloorToInt(mid.X / Cell), cz = Mathf.FloorToInt(mid.Z / Cell);
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    long k = ((long)(cx + dx) << 32) ^ (uint)(cz + dz);
                    if (!grid.TryGetValue(k, out var l)) continue;
                    foreach (var (other, p) in l)
                    {
                        if (other == e) continue;
                        var d = p - mid;
                        float along = Mathf.Abs(d.Dot(t)), side = d.Dot(right);
                        // beside it, a carriageway's width away, not ahead on the same line
                        if (along > 25f || Mathf.Abs(side) < 3f || Mathf.Abs(side) > 30f) continue;
                        votes += side > 0 ? -1 : 1;   // partner on the right: we run against the drawing
                    }
                }
            e.OneWay = votes > 0 ? 1 : votes < 0 ? -1 : 0;
        }
    }

    /// <summary>
    /// Gives each car lane the AADT of the counted stretch it runs along (#2229, <see cref="TrafficCounts"/>), once built;
    /// nothing where the region has no counts.
    /// </summary>
    public void AssignCounts(OriginFrame origin)
    {
        if (!TrafficCounts.Any) return;
        var lanes = Edges.Where(e => !e.Connector).ToList();
        var aadt = TrafficCounts.Match(lanes.Select(e => e.Points).ToList(), TrafficCounts.InFrame(origin));
        int counted = 0;
        for (int i = 0; i < lanes.Count; i++) if ((lanes[i].Aadt = aadt[i]) > 0) counted++;
        GD.Print($"[traffic] {counted} of {lanes.Count} car lanes on a counted stretch");
    }

    /// <summary>A random edge with a point inside the given distance band from <paramref name="around"/>.</summary>
    public (LaneEdge Edge, float Arc)? RandomSpot(Random rng, Vector3 around, float minDist, float maxDist,
        Func<LaneEdge, float> weight)
    {
        if (Edges.Count == 0) return null;
        for (int attempt = 0; attempt < 40; attempt++)
        {
            var e = Edges[rng.Next(Edges.Count)];
            if (rng.NextDouble() > weight(e)) continue;
            float s = (float)rng.NextDouble() * e.Length;
            var (p, _) = e.Sample(s);
            float d = new Vector2(p.X - around.X, p.Z - around.Z).Length();
            if (d >= minDist && d <= maxDist) return (e, s);
        }
        return null;
    }
}
