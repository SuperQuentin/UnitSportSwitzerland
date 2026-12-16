using Godot;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;

namespace UnitSport.World;

/// <summary>
/// Riders (#1056): bikes on bike lanes, bike paths and the overlay's cycleways (contraflow where OSM maps it), and in the car lane
/// of a street with none (cars follow them there), through junctions on their own paths (<c>JPTH</c> bike and path ways, #971)
/// and bike groups: the lead green and the bike group's own aspect, right on red where signal 5.18 stands (#711), the left turn
/// from the left-turn bike lane, the advanced stop line or the bike box (#351). Cars give way to them at their conflict points
/// (#1046, <see cref="CrosserComing"/>) with no change of theirs. Seams of the shared base (#1060, <c>Traffic.Modes.cs</c>); the
/// graph is <see cref="LaneGraph.BuildRides"/> (<c>LaneGraph.Riders.cs</c>). Docs: <c>docs/notes/world/traffic-riders.md</c>.
/// </summary>
public partial class Traffic
{
    /// <summary>Whether riders have landed: their density row shows in the settings (Settings → World, the solo screen).</summary>
    public static bool RidersReady => true;

    /// <summary>A rider: a 0.6 × 1.7 × 1.8 m green box at 5 m/s ± 25 %, spawned 40 m out while filling, then 100-600 m; dropped past 800 m, drawn to 400 m.</summary>
    private static readonly MoverLook RiderLook = new(new Vector3(0.6f, 1.7f, 1.8f), new Color(0.25f, 0.75f, 0.3f),
        Cruise: 5f, Spread: 0.25f, Near: 40f, SpawnMin: 100f, SpawnMax: 600f, Despawn: 800f, Drawn: 400f);

    /// <summary>A rider's own state (<see cref="SlowMover.State"/>): the leg it was placed on, the approach it reads.</summary>
    private sealed class RiderState
    {
        public LaneEdge? Edge;
        public bool Forward;
        public LaneApproach? Approach;
        public float ToLine = float.MaxValue;
        public bool WasAtRed, Clearing;
        /// <summary>The line it wanted when that last moved by 0.3 m, and how long since (s), for the probe's lateral check.</summary>
        public float Want, Steady;
        /// <summary>Moving over to its junction path's first lane (a mouth widened by a pocket may lie past the piece's own edge).</summary>
        public bool LeadingIn;
    }

    /// <summary>
    /// The first rider leaving its bike lane for the cars' left-turn path (#1192, for <c>--trafficcheck</c>): where it rode across
    /// its lane (m right of its line) as its lead-in began, 30 and 10 m before the path, the path's start, whether it stopped at a red
    /// and the group it crossed on.
    /// </summary>
    public sealed class CarLeftTrace
    {
        internal object? Rider;
        public bool Found => Rider is not null;
        public float SeenAt, LaneLateral = float.NaN, At55 = float.NaN, At30 = float.NaN, At10 = float.NaN, PathOffset;
        public bool StoppedAtRed;
        public string? Crossed;
        /// <summary>Forgets a rider that crossed without standing at its red: the trace waits for one that does.</summary>
        public void Reset()
        {
            Rider = null;
            (SeenAt, LaneLateral, At55, At30, At10, PathOffset, StoppedAtRed, Crossed) = (0f, float.NaN, float.NaN, float.NaN, float.NaN, 0f, false, null);
        }
    }
    public readonly CarLeftTrace CarLeft = new();
    /// <summary>The probe's junction: <see cref="CarLeft"/> traces only a rider within 100 m of it.</summary>
    public Vector3? CarLeftNear;

    /// <summary><c>--ride-trace DEG</c>: <see cref="CarLeft"/> traces only a rider heading that way (bearing from north), within 30 deg.</summary>
    private static readonly float? RideTraceBearing = CmdArgs.Value("--ride-trace") is { } rb
        && float.TryParse(rb, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float deg) ? deg : null;

    /// <summary>The traced rider (<see cref="CarLeft"/>) where it stands at its red, for the probe's picture; null otherwise.</summary>
    public (Vector3 Pos, Vector3 Dir)? CarLeftAtRed() => CarLeft.Rider is SlowMover { Holding: true } r && r.Vel.Length() < 0.3f && CarLeft.StoppedAtRed && CarLeft.Crossed is null
        ? (r.Head, r.Route.At(r.Route.Arc).Dir) : null;

    /// <summary>What riders did, for <c>--trafficcheck --mover rider</c> (#1056).</summary>
    public sealed class RiderCounts
    {
        public int RedStops, RedRuns, AmberClears, GreenCrossings, RightOnRed, Leads, BikeLefts, CarsWaited;
        /// <summary>Rider ticks per where they rode (<see cref="RideSide"/>: road, lane, track, way; then riders' and cars' junction paths).</summary>
        public readonly long[] On = new long[6];
        /// <summary>The furthest a settled rider was from its line (m), and how many ticks over 1 m.</summary>
        public float LateralOff;
        public int LateralOver;
        /// <summary>The furthest a rider was past its street's outer edge (its sides included), m (negative: always on it).</summary>
        public float OffWay = float.MinValue;
    }

    public RiderCounts Riders { get; } = new();

    /// <summary>A rider decelerates this hard for a red (m/s²), and judges an amber by it.</summary>
    private const float RideBrake = 2.5f;

    /// <summary>A rider chooses its legs this far ahead (m), and reads the lights this far before its line.</summary>
    private const float RidePlan = 60f, RideLook = 50f;

    /// <summary>A rider moves over to its junction path's first lane (a left-turn bike lane, the kerbside car lane) over these last metres.</summary>
    private const float RideLeadIn = 30f;

    /// <summary>
    /// A rider turning left on a cars' junction path (no left-turn bike lane or box of its own, or riding in the car lane, #1192: "bikes turning
    /// left take the car lane") moves over earlier, over these last metres, before the pocket opens (within <see cref="RidePlan"/>).
    /// </summary>
    private const float RideLeadInCar = 55f;

    /// <summary><c>--ride-turns L,T,R</c> (#1192, for a probe): how riders share left, straight on and right (their destinations ignored).</summary>
    private static readonly float[]? RideTurns = CmdArgs.Value("--ride-turns") is { } rt
        && rt.Split(',').Select(x => float.TryParse(x, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float f) ? f : -1f).ToArray() is { Length: 3 } t
        && t.All(f => f >= 0f) && t.Sum() > 0f ? t : null;
    private readonly List<(long Key, SignalMoves Move)> _rideExits = new();

    /// <summary>
    /// The ride graph (on a worker thread): bike lanes, bike paths, cycleways, <c>JPTH</c> bike paths, roads riders share, in
    /// <c>tiles.Origin</c>'s frame (<see cref="LaneGraph.BuildRides"/>).
    /// </summary>
    private static LaneGraph? BuildRideGraph(ModeTiles tiles) => LaneGraph.BuildRides(tiles.Near, tiles.Origin, tiles.Roads);

    /// <summary>How likely a rider spawns on an edge: its bike lanes and paths most, the tracks less, a street with none little, junctions never.</summary>
    private static float RiderWeight(LaneEdge edge)
    {
        if (edge.Connector || LaneGraph.RideOf(edge) is not { } w) return 0f;
        static float Of(RideSide s) => s switch { RideSide.Lane or RideSide.Track => 1f, RideSide.Way => 0.4f, RideSide.Road => 0.15f, _ => 0f };
        return Mathf.Max(Of(w.Fwd), Of(w.Bwd));
    }

    /// <summary>A rider just placed on its route: on its line at once, its state fresh.</summary>
    private void RiderSpawned(SlowMover m)
    {
        // a side nobody rides that way (a one-way street's): the other way
        if (LaneGraph.RideOf(m.Route.Edge)?.Side(m.Route.Forward) == RideSide.None)
            m.Route = new Route(m.Route.Edge, !m.Route.Forward, m.Route.Edge.Length - m.Route.Arc);
        m.State = new RiderState { Edge = m.Route.Edge, Forward = m.Route.Forward };
        m.Lateral = RideTarget(m);
    }

    /// <summary>
    /// One tick of a rider's rules: its legs chosen ahead, a slower rider or (in the car lane) a car ahead followed, bends taken
    /// gently, the lights of its approach read (<see cref="RideLights"/>), its line eased toward (<see cref="RideTarget"/>).
    /// </summary>
    private float StepRider(SlowMover m, float dt)
    {
        var st = (RiderState)m.State!;
        m.Holding = false;
        m.Route.Plan(RidePlan, m.Next);
        var (_, dir) = m.Route.At(0f);
        float target = m.Cruise;
        // a bend ahead: no more than ~2.5 m/s² sideways over the next 10 m
        var (_, aheadDir) = m.Route.At(-10f);
        float bend = Mathf.Acos(Mathf.Clamp(dir.Dot(aheadDir), -1f, 1f));
        if (bend > 0.1f) target = Mathf.Min(target, Mathf.Max(2.5f, Mathf.Sqrt(2.5f * 10f / bend)));
        target = Mathf.Min(target, RideLights(m, st));
        var edge = m.Route.Edge;
        var way = LaneGraph.RideOf(edge);
        var side = way?.Side(m.Route.Forward) ?? RideSide.Road;
        m.InLane = edge.Path is null ? side == RideSide.Road && way?.Segment is not null : way is { Bike: null };
        float follow = RideFollow(m, dir);
        if (WhyAt is { } whyAt) LogRiderWhy(m, whyAt, target, follow, dir, dt);
        // standing behind one who waits (a red, a queue of cars): waiting too, not stuck
        if (follow < 0.5f && target > 0.5f) m.Holding = true;
        target = Mathf.Min(target, follow);

        float want = RideTarget(m);
        // (far from it, as after turning round at a dead end on the other side of the street, it swings across faster)
        m.Lateral = Mathf.MoveToward(m.Lateral, want, (0.4f + 0.25f * m.Speed + 0.4f * Mathf.Abs(want - m.Lateral)) * dt);
        if (Mathf.Abs(want - st.Want) > 0.3f) (st.Want, st.Steady) = (want, 0f);
        else st.Steady += dt;
        // --trafficcheck: where it rides; whether it keeps to its way (never past the street's outer edge, its sides included,
        // once 1.5 s on its leg and not moving over to its junction path: a junction path may start or end a little outside its
        // piece, at a mouth widened by a pocket); how far from its line once that line has held still for 3 s
        int on = edge.Path is not null ? (way?.Bike is not null ? 4 : 5) : side == RideSide.None ? 0 : (int)side;
        Riders.On[Math.Clamp(on, 0, 5)]++;
        if (edge.Path is null && way is not null && st.Steady > 1.5f && !st.LeadingIn)
        {
            float past = Mathf.Abs(m.Lateral) - LaneGraph.RideReach(edge, way, m.Route.Forward, m.Route.Arc);
            Riders.OffWay = Mathf.Max(Riders.OffWay, past);
        }
        if (edge.Path is null && st.Steady > 3f && m.Speed > 1f)
        {
            float off = Mathf.Abs(m.Lateral - want);
            Riders.LateralOff = Mathf.Max(Riders.LateralOff, off);
            if (off > 1f) Riders.LateralOver++;
        }
        return target;
    }

    /// <summary>
    /// Where a rider wants to ride across its leg (m right of its line): its lane, path or the car lane's right part
    /// (<see cref="LaneGraph.RideLateral"/>), moving over in the last <see cref="RideLeadIn"/> m to where its junction path starts
    /// (the left-turn bike lane for a left, #351); a junction path's own line.
    /// </summary>
    private float RideTarget(SlowMover m)
    {
        static bool Heading(SlowMover m)
        {
            if (RideTraceBearing is not { } want) return true;
            var d = m.Route.At(m.Route.Arc).Dir;
            float bearing = Mathf.RadToDeg(Mathf.Atan2(d.X, -d.Z));
            return Mathf.Abs(Mathf.Wrap(bearing - want, -180f, 180f)) < 30f;
        }
        var (edge, forward) = (m.Route.Edge, m.Route.Forward);
        var way = LaneGraph.RideOf(edge);
        // the path ahead, and how far
        var legs = m.Route.Legs;
        JunctionPathInfo? path = null;
        bool carPath = false;
        float to = edge.Length - m.Route.Arc;
        if (edge.Path is null)
            for (int i = m.Route.Leg + 1; i < legs.Count && to < RideLeadInCar + 5f; i++)
            {
                if (legs[i].Edge.Path is { } p) { path = p; carPath = LaneGraph.RideOf(legs[i].Edge)?.Bike is null; break; }
                if (legs[i].Edge.Connector) break;
                to += legs[i].Edge.Length;
            }
        float lateral = LaneGraph.RideLateral(edge, way, forward, m.Route.Arc, path?.Move ?? SignalMoves.None);
        // (a left on the cars' path, into the left-turn lane before its pocket opens: earlier, #1192)
        float leadIn = path is not null && carPath && path.Move == SignalMoves.Left ? RideLeadInCar : RideLeadIn;
        bool leading = path is not null && to < leadIn;
        if (path is { Move: SignalMoves.Left } && leadIn == RideLeadInCar && (CarLeft.Rider == m || CarLeft.Rider is null && to >= 25f && Heading(m)
            && CarLeftNear is { } near && MathX.Flat(m.Head - near).Length() < 100f))
        {
            if (CarLeft.Rider is null) (CarLeft.Rider, CarLeft.PathOffset, CarLeft.LaneLateral, CarLeft.SeenAt) = (m, path.FromOffset, lateral, to);
            if (to <= 55f && float.IsNaN(CarLeft.At55)) CarLeft.At55 = m.Lateral;
            if (to <= 30f && float.IsNaN(CarLeft.At30)) CarLeft.At30 = m.Lateral;
            if (to <= 10f && float.IsNaN(CarLeft.At10)) CarLeft.At10 = m.Lateral;
        }
        if (leading) lateral = Mathf.Lerp(lateral, path!.FromOffset, Mathf.Clamp((leadIn - to) / (leadIn - 5f), 0f, 1f));
        if (m.State is RiderState st) st.LeadingIn = leading;
        return lateral;
    }

    /// <summary>
    /// Where a rider rides across its edge: <see cref="SlowMover.Lateral"/>, eased in <see cref="StepRider"/>. On a new leg it
    /// carries on from where it is (a path starts on its lane, a road's lane lies where the path ended), then eases to its line.
    /// </summary>
    private float RiderLateral(SlowMover m)
    {
        if (m.State is RiderState st && (m.Route.Edge != st.Edge || m.Route.Forward != st.Forward))
        {
            // (m.Head is still where it was placed last tick)
            var (pos, dir) = m.Route.At(0f);
            var right = new Vector3(-dir.Z, 0f, dir.X).Normalized();
            m.Lateral = Mathf.Clamp(MathX.Flat(m.Head - pos).Dot(right), -8f, 8f);
            (st.Edge, st.Forward, st.Steady) = (m.Route.Edge, m.Route.Forward, 0f);
        }
        return m.Lateral;
    }

    /// <summary>
    /// The speed a rider may still do behind the rider ahead on its line, and in the car lane behind the car ahead (+∞ with none).
    /// </summary>
    /// <summary>(#2381, <c>TRAFFICWHY</c>) a rider standing 3 s near the point: its lights' limit, what it follows (a car's own reason).</summary>
    private void LogRiderWhy(SlowMover m, (double E, double N) at, float lights, float follow, Vector3 dir, float dt)
    {
        m.StandFor = m.Speed < 0.3f ? m.StandFor + dt : 0f;
        if (m.StandFor < 3f) { m.WhyLogged = false; return; }
        if (m.WhyLogged || _whyLogged > 200) return;
        var (e, n) = _origin.ToLv95(m.Head);
        if (Math.Abs(e - at.E) > 120 || Math.Abs(n - at.N) > 120) return;
        m.WhyLogged = true;
        _whyLogged++;
        var right = new Vector3(-dir.Z, 0f, dir.X);
        var line = new System.Text.StringBuilder($"[why-rider] t {Core.GameClock.Now:F1} at {e:F0},{n:F0} inlane {m.InLane} lights {(lights > 1e5f ? "-" : lights.ToString("F1"))} follow {(follow > 1e5f ? "-" : follow.ToString("F1"))} path {m.Route.Edge.Path is not null}");
        foreach (var c in _cars)
        {
            var d = c.Head - m.Head;
            if (d.Length() > 12f) continue;
            line.Append($" | car {c.Habit % 1000} along {d.Dot(dir):F1} across {d.Dot(right):F1} v {c.Speed:F1} by {c.LimitBy}");
        }
        GD.Print(line.ToString());
    }

    private float RideFollow(SlowMover m, Vector3 dir)
    {
        float best = float.MaxValue;
        var right = new Vector3(-dir.Z, 0f, dir.X);
        foreach (var o in _riders)
        {
            if (o == m) continue;
            var d = o.Head - m.Head;
            if (Mathf.Abs(d.X) > 14f || Mathf.Abs(d.Z) > 14f || Mathf.Abs(d.Y) > 3f) continue;
            float along = d.Dot(dir);
            if (along < 0.3f || along > 12f || Mathf.Abs(d.Dot(right)) > 0.9f || o.Vel.Dot(dir) < -0.5f) continue;
            float gap = along - RiderLook.Size.Z - 0.8f;
            best = Mathf.Min(best, Mathf.Max(0f, o.Speed + gap * 0.8f));
        }
        if (!m.InLane || _byX.Count == 0) return best;
        _xKey.Head.X = m.Head.X - 25f;
        int from = _byX.BinarySearch(_xKey, ByX);
        for (int o = from < 0 ? ~from : from; o < _byX.Count && _byX[o].Head.X <= m.Head.X + 25f; o++)
        {
            var c = _byX[o];
            var d = c.Head - m.Head;
            float along = d.Dot(dir);
            if (along < 0.5f || along > 25f || Mathf.Abs(d.Y) > 3f || Mathf.Abs(d.Dot(right)) > 1.6f || c.Vel.Dot(dir) < -0.5f) continue;
            float gap = along - CarFront - RiderLook.Size.Z * 0.5f - 1.5f;
            best = Mathf.Min(best, Mathf.Max(0f, Mathf.Max(0f, c.Vel.Dot(dir)) + gap * 0.6f));
        }
        return best;
    }

    /// <summary>
    /// The traffic lights of the approach a rider's route leads into (#353, read on the server clock like the cars'): its bike
    /// group where its path or approach has one (their lead green, a left-turn bike lane's own phase, #979), else the cars' group of
    /// its move. Red, it stops at its line: the bike lane's (an advanced stop line ahead of the cars', #351), else the stop line (a
    /// bike box lies in front of the cars). A right turn on red goes where signal 5.18 stands (#711). Amber: it stops if it can at
    /// <see cref="RideBrake"/>. +∞ when nothing holds it.
    /// </summary>
    private float RideLights(SlowMover m, RiderState st)
    {
        var legs = m.Route.Legs;
        LaneApproach? approach = null;
        float toLine = float.MaxValue, toEnd = 0f, along = 0f;
        int leg = -1;
        for (int i = m.Route.Leg; i < legs.Count && along < RideLook; i++)
        {
            var (e, f) = legs[i];
            float rem = i == m.Route.Leg ? e.Length - m.Route.Arc : e.Length;
            if (e.Path is null && (f ? e.ApproachAtEnd : e.ApproachAtStart) is var (a, back))
            {
                approach = a; toEnd = along + rem; toLine = toEnd - back; leg = i;
                break;
            }
            along += rem;
        }
        bool same = approach is not null && approach == st.Approach;
        float before = same ? st.ToLine : float.MaxValue;
        if (!same) (st.Approach, st.WasAtRed, st.Clearing) = (approach, false, false);
        st.ToLine = toLine;
        if (approach?.Site is not { } site || approach.Arm >= site.Plan.Arms.Count) return float.MaxValue;

        // its move and group: the path it takes past the line (a short piece over the crosswalk may lie between)
        JunctionPathInfo? path = null;
        for (int k = leg + 1; k < legs.Count; k++)
        {
            if (legs[k].Edge.Path is { } p) { path = p; break; }
            if (legs[k].Edge.Length > PathGap) break;
        }
        // (without a junction path, where it is 20 m past the approach's end along its legs: an older junction's short pieces and
        // links across it would read as straight on from their first metre)
        var turn = path?.Move ?? TurnOf(approach, m.Route.At(-(toEnd + 20f)).Pos - (legs[leg].Forward ? legs[leg].Edge.Points[^1] : legs[leg].Edge.Points[0]));
        // its own line: the bike lane's (an advanced stop line lies ahead of the cars')
        toLine -= StopBehindFor(approach, turn);
        st.ToLine = toLine;
        var plan = site.Plan;
        int group = path is { Site: { } ps, Group: >= 0 } && ps == site ? path.Group : BikeGroupFor(site, approach.Arm, turn);
        if (group < 0 || group >= plan.Groups.Count) return float.MaxValue;
        double now = _signalNow;
        var aspect = plan.State(group, now);
        bool red = aspect is SignalAspect.Red or SignalAspect.RedAmber;
        bool rightOnRed = turn == SignalMoves.Right && plan.Arms[approach.Arm].BikeRightOnRed;
        if (before > 0f && before < float.MaxValue && toLine <= 0f)
        {
            if (red && rightOnRed) Riders.RightOnRed++;
            else if (st.Clearing && (red || aspect == SignalAspect.Amber)) Riders.AmberClears++;
            else if (red) Riders.RedRuns++;
            else
            {
                Riders.GreenCrossings++;
                // the bike group's lead green: its riders away while the cars beside them still stand
                int cars = GroupFor(site, approach.Arm, SignalMoves.Through);
                if (plan.Groups[group].Kind == SignalGroupKind.Bike && cars >= 0 && plan.State(cars, now) is SignalAspect.Red or SignalAspect.RedAmber)
                    Riders.Leads++;
                if (turn == SignalMoves.Left && plan.Groups[group].Kind == SignalGroupKind.Bike) Riders.BikeLefts++;
                if (CarLeft.Rider == m && CarLeft.Crossed is null)
                {
                    if (CarLeft.StoppedAtRed) CarLeft.Crossed = $"{plan.Groups[group].Kind} {plan.Groups[group].Moves}";
                    else CarLeft.Reset();
                }
            }
        }
        if (toLine > RideLook || toLine < -0.5f) return float.MaxValue;
        if (!red && aspect != SignalAspect.Amber) { st.Clearing = false; return float.MaxValue; }
        // right on red (5.18): slowly round the corner, on its own way
        if (red && rightOnRed) return 3f;
        float stopAt = toLine - RiderLook.Size.Z * 0.5f - 0.3f;
        bool cannotStop = m.Speed * m.Speed / (2f * RideBrake * 1.6f) > stopAt;
        if (st.Clearing && cannotStop || before >= RideLook && cannotStop
            || aspect == SignalAspect.Amber && m.Speed * m.Speed / (2f * RideBrake) > stopAt)
        {
            st.Clearing = true;
            return float.MaxValue;
        }
        st.Clearing = false;
        if (!st.WasAtRed) { st.WasAtRed = true; Riders.RedStops++; }
        if (CarLeft.Rider == m && m.Vel.Length() < 0.3f) CarLeft.StoppedAtRed = true;
        m.Holding = true;
        return Mathf.Sqrt(2f * RideBrake * Mathf.Max(0f, stopAt));
    }

    /// <summary>The group riders of a move go on (as RoadGen's <c>PathGroup</c>): the arm's bike group with it, else the cars'.</summary>
    private static int BikeGroupFor(SignalSite site, int arm, SignalMoves turn)
    {
        var groups = site.Plan.Groups;
        for (int g = 0; g < groups.Count; g++)
            if (groups[g].Arm == arm && groups[g].Kind == SignalGroupKind.Bike && (groups[g].Moves & turn) != 0) return g;
        return GroupFor(site, arm, turn);
    }

    /// <summary>How far behind the stop line riders of <paramref name="turn"/> stop: their bike lane's (negative: an advanced line ahead), else on it.</summary>
    private static float StopBehindFor(LaneApproach approach, SignalMoves turn)
    {
        float any = 0f;
        bool found = false;
        foreach (var l in approach.Lanes)
        {
            if (l.Kind != ApproachLaneKind.Bike) continue;
            if ((l.Moves & turn) != 0) return l.StopBehind;
            if (!found) (any, found) = (l.StopBehind, true);
        }
        return any;
    }

    private readonly List<(LaneEdge Edge, bool Forward)> _rideOptions = new();

    /// <summary>
    /// A rider's next leg at a junction of the ride graph. Arriving on a road where junction paths start, one of them: the riders'
    /// own of its kind (a lane's bike path, a path's way round the core), else any of theirs, else the cars' (from the lane nearest
    /// its line), one exit at random, straight on likelier. Off a path, its road. Elsewhere the ways on at random, bike lanes and
    /// paths likelier; never straight back unless it is a dead end.
    /// </summary>
    private (LaneEdge, bool)? NextRide(SlowMover m, (LaneEdge Edge, bool Forward) leg)
    {
        if (_rides is not { } g) return null;
        long key = leg.Forward ? leg.Edge.KeyEnd : leg.Edge.KeyStart;
        var (_, inDir) = leg.Edge.Sample(leg.Forward ? leg.Edge.Length : 0f);
        if (!leg.Forward) inDir = -inDir;
        var options = _rideOptions;
        options.Clear();
        bool anyPath = false;
        foreach (var o in g.Leaving(key))
        {
            if (o.Edge == leg.Edge) continue;
            if (leg.Edge.Path is not null && o.Edge.Path is not null) continue;   // a path ends on its road
            if (LaneGraph.RideOf(o.Edge)?.Side(o.Forward) == RideSide.None) continue;
            var (_, outDir) = o.Edge.Sample(o.Forward ? 0f : o.Edge.Length);
            if (!o.Forward) outDir = -outDir;
            if (MathX.Flat(outDir).Normalized().Dot(MathX.Flat(inDir).Normalized()) < -0.8f) continue;   // not straight back
            options.Add(o);
            anyPath |= o.Edge.Path is not null;
        }
        if (options.Count == 0)
            return leg.Edge.OneWay != 0 || LaneGraph.RideOf(leg.Edge)?.Side(!leg.Forward) is RideSide.None ? null : (leg.Edge, !leg.Forward);
        if (anyPath && leg.Edge.Path is null)
        {
            // which paths: the kind its side leads into (a lane's bike path, a path's way), else any riders' own, else the cars'
            var side = LaneGraph.RideOf(leg.Edge)?.Side(leg.Forward) ?? RideSide.Road;
            var kind = side == RideSide.Track ? JunctionPathKind.Path : JunctionPathKind.Bike;
            // a rider from an endpoint (#1134): the move on its shortest way to its destination, by any path's (its own kind's may
            // end elsewhere than the cars' its way was found along)
            var wanted = RideTurns is null ? TowardGoal(m, options)?.Edge.Path?.Move : null;
            for (int i = options.Count - 1; i >= 0; i--)
                if (options[i].Edge.Path is null) options.RemoveAt(i);
            // one exit at random (straight on twice as likely), or the one on its way to its destination (#1134); then, for that
            // exit, the best kind of path (the riders' own where they have one, else the cars': riders turning left take the car
            // lane where no left-turn bike lane or box serves them, #1192), the lane nearest the rider's line
            // (each exit once, whatever kinds of path lead there)
            var exits = _rideExits;
            exits.Clear();
            foreach (var o in options)
                if (!exits.Exists(x => x.Key == o.Edge.KeyEnd)) exits.Add((o.Edge.KeyEnd, o.Edge.Path!.Move));
            float total = 0f;
            foreach (var x in exits) total += ExitWeight(x.Move);
            float pick = (float)_rng.NextDouble() * total;
            long exit = exits[^1].Key;
            foreach (var x in exits) if ((pick -= ExitWeight(x.Move)) <= 0f) { exit = x.Key; break; }
            if (wanted is { } move)
                foreach (var o in options)
                    if (o.Edge.Path!.Move == move) { exit = o.Edge.KeyEnd; break; }
            int tier = 3;
            foreach (var o in options)
                if (o.Edge.KeyEnd == exit) tier = Math.Min(tier, PathTier(o.Edge, kind, side));
            (LaneEdge, bool)? best = null;
            float bestGap = float.MaxValue;
            foreach (var o in options)
            {
                if (o.Edge.KeyEnd != exit || PathTier(o.Edge, kind, side) != tier) continue;
                float gap = Mathf.Abs(o.Edge.Path!.FromOffset - m.Lateral);
                if (gap < bestGap) (best, bestGap) = (o, gap);
            }
            return best;
        }
        if (leg.Edge.Path is not null)
            for (int i = options.Count - 1; i >= 0 && options.Count > 1; i--)
                if (options[i].Edge.Path is not null) options.RemoveAt(i);
        if (TowardGoal(m, options) is { } toward) return toward;
        float sum = 0f;
        foreach (var o in options) sum += RoadWeight(o);
        float at = (float)_rng.NextDouble() * sum;
        foreach (var o in options) if ((at -= RoadWeight(o)) <= 0f) return o;
        return options[^1];

        // 0 the best: for a rider on a lane or a path the riders' own of its kind, then any of theirs, then the cars'; for one in
        // the car lane the cars' (it rides with them), then the riders'
        static int PathTier(LaneEdge e, JunctionPathKind kind, RideSide side)
        {
            var bike = LaneGraph.RideOf(e)?.Bike;
            if (side == RideSide.Road) return bike is null ? 0 : 1;
            return bike == kind ? 0 : bike is not null ? 1 : 2;
        }
        // (--ride-turns L,T,R: a probe's weights, #1192)
        static float ExitWeight(SignalMoves move) => RideTurns is { } w
            ? w[move == SignalMoves.Left ? 0 : move == SignalMoves.Through ? 1 : 2] : move == SignalMoves.Through ? 2f : 1f;
        static float RoadWeight((LaneEdge Edge, bool Forward) o) =>
            LaneGraph.RideOf(o.Edge)?.Side(o.Forward) is RideSide.Lane or RideSide.Track or RideSide.Way ? 3f : 1f;
    }

    // ---- --trafficcheck ------------------------------------------------------------------------

    private readonly List<(LaneEdge Edge, bool Forward)> _litInto = new();
    private LaneGraph? _litIntoOf;

    /// <summary>
    /// <c>--trafficcheck --at ... --dense</c> with riders (#1056): one more rider on a ride edge leading into a lit approach within
    /// <paramref name="within"/> m of <paramref name="at"/> (up to 40 m before its line), so riders reach its lights from every arm
    /// and turn every way, while fewer than the density asks (the farthest go first once there are too many).
    /// </summary>
    public void SpawnRiderNear(Vector3 at, float within)
    {
        if (_rides is not { } g || _riders.Count >= Want(MoverKind.Rider, 0f)) return;
        if (_litIntoOf != g)
        {
            _litIntoOf = g;
            _litInto.Clear();
            foreach (var e in g.Edges)
                foreach (bool forward in (ReadOnlySpan<bool>)[true, false])
                    if ((forward ? e.ApproachAtEnd : e.ApproachAtStart) is var (a, _) && a.Site is not null && MathX.Flat(a.Stop - at).Length() < within
                        && LaneGraph.RideOf(e)?.Side(forward) is { } side && side != RideSide.None)
                        _litInto.Add((e, forward));
        }
        if (_litInto.Count == 0) return;
        var (edge, fwd) = _litInto[_rng.Next(_litInto.Count)];
        float arc = Mathf.Max(0f, edge.Length - 15f - 25f * (float)_rng.NextDouble());
        foreach (var o in _riders)
            if (o.Route.Edge == edge && Mathf.Abs(o.Route.Arc - arc) < 4f) return;
        var m = TakeMover(MoverKind.Rider);
        m.Route = new Route(edge, fwd, arc);
        m.Cruise = m.Speed = RiderLook.Cruise * (1f + RiderLook.Spread * (2f * (float)_rng.NextDouble() - 1f));
        m.Lateral = 0f;
        m.Habit = (uint)_rng.Next();
        RiderSpawned(m);
        PlaceMover(m);
        m.Vel = Vector3.Zero;
        _riders.Add(m);
    }

    private readonly HashSet<Vehicle> _waitedForRider = new();

    /// <summary>
    /// For the probe, each frame (#1056): counts the cars standing at a conflict point of their junction path for a rider coming
    /// (a turn giving way to a bike way, #1046), each wait once.
    /// </summary>
    public void RiderProbeTick()
    {
        if (_riders.Count == 0) return;
        foreach (var car in _cars)
        {
            if (!car.GapWaiting || car.GapPath is not { } p || car.Speed > 0.5f) { _waitedForRider.Remove(car); continue; }
            if (_waitedForRider.Contains(car)) continue;
            LaneEdge? edge = null;
            foreach (var (e, _) in car.Route.Legs) if (ReferenceEquals(e.Path, p)) { edge = e; break; }
            if (edge is null) continue;
            foreach (var y in p.Yields)
            {
                if (y.Mover != ConflictMover.Bike) continue;
                var (at, _) = edge.Sample((y.At + y.Out) * 0.5f);
                if (!CrosserComing(at, (y.Out - y.At) * 0.5f + 1f, ConflictMover.Bike)) continue;
                _waitedForRider.Add(car);
                Riders.CarsWaited++;
                break;
            }
        }
    }

    /// <summary>The loaded lights' approaches where riders may turn right on red (5.18, #711), and the first one's stop line (LV95), for the probe.</summary>
    public (int Count, string? First) RightOnRedArms()
    {
        int n = 0;
        string? first = null;
        if (_roads is null) return (0, null);
        foreach (var a in _roads.Approaches)
            if (a.Site is { } site && a.Arm < site.Plan.Arms.Count && site.Plan.Arms[a.Arm].BikeRightOnRed)
            {
                n++;
                if (first is null) { var (e, nn) = _origin.ToLv95(a.Stop); first = $"{e:F0},{nn:F0}"; }
            }
        return (n, first);
    }

    /// <summary>The ride graph's make-up (#1056, the probe): street pieces with a lane, with a path, with neither; ways; riders' and cars' junction paths.</summary>
    public (int Lanes, int Tracks, int Roads, int Ways, int BikePaths, int CarPaths) RideGraphMakeUp()
    {
        int lanes = 0, tracks = 0, roads = 0, ways = 0, bikePaths = 0, carPaths = 0;
        if (_rides is null) return default;
        foreach (var e in _rides.Edges)
        {
            var w = LaneGraph.RideOf(e);
            if (e.Path is not null) { if (w?.Bike is not null) bikePaths++; else carPaths++; continue; }
            if (w is null || e.Connector) continue;
            if (w.Fwd == RideSide.Way) ways++;
            else if (w.Fwd == RideSide.Lane || w.Bwd == RideSide.Lane) lanes++;
            else if (w.Fwd == RideSide.Track || w.Bwd == RideSide.Track) tracks++;
            else roads++;
        }
        return (lanes, tracks, roads, ways, bikePaths, carPaths);
    }
}
