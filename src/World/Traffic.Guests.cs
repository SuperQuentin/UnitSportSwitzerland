using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;

namespace UnitSport.World;

/// <summary>
/// Guests (#2248): drivers the traffic does not move (a server-run bot at the wheel of a player's car) that obey the same junction
/// rules as its cars. A guest is a <see cref="Vehicle"/> kept on the lane graph where its driver is, on the legs that follow the
/// driver's own route (<see cref="Planned"/>, mapped as a bus line is: <see cref="BusOnward"/>, <see cref="Follows"/>), and stepped
/// each tick through <see cref="JunctionRules"/> after the cars; the speed that step allows is the guest's
/// <see cref="Guest.Limit"/>, which the driver's pilot obeys. Its turns at an all-way stop are taken in the junction's turn order
/// with the cars. The driver's body is already one of the traffic's obstacles; the guest's own rules leave it out.
/// </summary>
public partial class Traffic
{
    /// <summary>A guest's handle: the driver writes where it is and where it goes, the traffic writes what the rules allow.</summary>
    public sealed class Guest
    {
        /// <summary>The driver's head (front middle) and velocity in this traffic's world, and its route from there on (≥ 2 points, in driving order).</summary>
        public Vector3 Position, Velocity;
        public readonly List<Vector3> Ahead = new();
        /// <summary>The speed the junction rules allow now (m/s, +∞ none), and what holds it ("" when nothing does).</summary>
        public float Limit = float.MaxValue;
        public string Why = "";
        /// <summary>With <c>--botlog</c>: its leg, the next junction path ahead, its turn's state and the limit, for a check's trace.</summary>
        public string Trace = "";
        /// <summary>Whether it is on the lane graph, and the metres to its next stop line (+∞ none).</summary>
        public bool OnGraph;
        public float ToLine = float.MaxValue;
        /// <summary>Since it was made (#2248, the checks): times it stood for a red, a yield, its turn, a gap or a zebra; times it crossed a stop line on red, and turned on red.</summary>
        public int RedWaits, YieldWaits, TurnWaits, GapWaits, RedRuns, RedTurns;
        /// <summary>Full stops made at a stop line or all-way stop's line, and how far short of the line (m) the last was made.</summary>
        public int TurnStops;
        public float StoppedAt = float.NaN;
        /// <summary>Its driver's id, for the log.</summary>
        public long Id { get; internal init; }
        internal double Seen;
        internal double MappedAt = double.NegativeInfinity;
        internal string Held = "";
    }

    private readonly Dictionary<long, Guest> _guests = new();
    /// <summary>Each guest's car on the lane graph (none until it is first mapped).</summary>
    private readonly Dictionary<Guest, Vehicle> _guestCars = new();
    private readonly List<(Vector3 Pos, Vector3 Vel)> _guestObstacles = new();
    private Dictionary<long, List<(LaneEdge Edge, float Arc)>>? _guestGrid;
    private LaneGraph? _guestGridOf;

    /// <summary>Logs each wait a guest stands for (<c>--botlog</c>: the bots' junction waits in a server's log).</summary>
    public static bool LogGuests { get; set; } = Core.CmdArgs.Has("--botlog");

    /// <summary>A guest is dropped after this long without its driver writing to it (s).</summary>
    private const double GuestForget = 2.0;

    /// <summary>A guest's legs are mapped again every this (s), or at once once the driver is this far off them (m) or they run out within this (m).</summary>
    private const double GuestRemap = 1.0;
    private const float GuestOff = 5f, GuestPlanAhead = 150f;

    /// <summary>The guest <paramref name="id"/> (made the first time): the driver writes to it before each tick it means to obey.</summary>
    public Guest GuestOf(long id)
    {
        if (!_guests.TryGetValue(id, out var g)) _guests[id] = g = new Guest { Id = id };
        g.Seen = _now;
        return g;
    }

    /// <summary>Drops guest <paramref name="id"/> (its driver got out): out of any turn order it stood in.</summary>
    public void DropGuest(long id)
    {
        if (!_guests.Remove(id, out var g)) return;
        if (_guestCars.Remove(g, out var car)) LeaveTurn(car);
    }

    /// <summary>The traffic's world position of <paramref name="at"/> (the guests' drivers live in their own frames).</summary>
    public Vector3 ToSim(GlobalPos at) => _origin.ToWorld(at);

    /// <summary>Whether <paramref name="origin"/> is this traffic's own (positions need no conversion).</summary>
    public bool SameOrigin(WorldOrigin? origin) => ReferenceEquals(origin, _origin);

    private List<long>? _guestDrop;

    /// <summary>After the cars: every guest on its legs, through the cars' junction step.</summary>
    private void StepGuests(float dt, List<(Vector3 Pos, Vector3 Vel)> obstacles)
    {
        if (_guests.Count == 0 || _roads is not { } roads) return;
        _guestDrop?.Clear();
        foreach (var (id, g) in _guests)
        {
            if (_now - g.Seen > GuestForget) { (_guestDrop ??= new()).Add(id); continue; }
            StepGuest(g, roads, dt, obstacles);
        }
        if (_guestDrop is { Count: > 0 }) foreach (var id in _guestDrop) DropGuest(id);
    }

    private void StepGuest(Guest g, LaneGraph roads, float dt, List<(Vector3 Pos, Vector3 Vel)> obstacles)
    {
        g.Limit = float.MaxValue;
        g.Why = "";
        g.ToLine = float.MaxValue;
        if (g.Ahead.Count < 2) { g.OnGraph = false; return; }
        var car = _guestCars.GetValueOrDefault(g);
        // on its legs: carried on by how far the driver went along them
        if (car is not null && g.OnGraph)
        {
            var (head, dir) = car.Route.At(0);
            float along = MathX.Flat(g.Position - head).Dot(MathX.Flat(dir));
            if (along > 0f) car.Route.Advance(along, leg => PlannedAfter(car, leg));
            else car.Route.Arc = Mathf.Max(0f, car.Route.Arc + along);
            car.Route.Trim(30f);
        }
        if (car is null || !g.OnGraph || _now - g.MappedAt > GuestRemap || MathX.FlatLength(g.Position - car.Route.At(0).Pos) > GuestOff
            || PlannedLeft(car) < GuestPlanAhead && g.Ahead.Count > 2)
        {
            g.MappedAt = _now;
            if (!MapGuest(g, roads)) { g.OnGraph = false; if (car is not null) LeaveTurn(car); return; }
            car = _guestCars[g];
        }
        g.OnGraph = true;
        car.Speed = MathX.FlatLength(g.Velocity);
        car.Vel = MathX.Flat(g.Velocity);
        car.Head = g.Position;
        car.Route.Plan(ApproachLookAhead + 20f, leg => PlannedAfter(car, leg));
        // the obstacles less the driver's own body
        _guestObstacles.Clear();
        foreach (var o in obstacles) if (MathX.FlatLength(o.Pos - g.Position) > 3f) _guestObstacles.Add(o);
        int runs = RedRuns, turns = RedTurns;
        bool wasHeld = g.Held.Length > 0, wasStopped = car.TurnStopped;
        g.Limit = JunctionRules(car, dt, _guestObstacles, out _, out _);
        // a full stop at a stop line (HTA s. 136(1)(a)) lifts the limit in the same step when nobody else is there: count it as a wait
        if (!wasStopped && car.TurnStopped) { g.TurnStops++; g.StoppedAt = car.ToLine; }
        g.ToLine = car.ToLine;
        if (LogGuests) g.Trace = GuestTrace(car, g.Limit);
        g.RedRuns += RedRuns - runs;
        g.RedTurns += RedTurns - turns;
        g.Why = car.AtRed ? "red" : car.GivingWay ? "yield" : car.TurnHeld || car.TurnAt is not null && !car.TurnStopped && g.Limit < 3f ? "turn"
            : car.GapWaiting || car.GapHeld ? "gap" : g.Limit < 3f ? "zebra" : "";
        // a wait counted once, when it first holds the guest to a stand
        string held = car.Speed < 0.5f && g.Limit < 1f ? g.Why : "";
        if (held.Length > 0 && held != g.Held)
            switch (held)
            {
                case "red": g.RedWaits++; break;
                case "yield": g.YieldWaits++; break;
                case "turn": g.TurnWaits++; break;
                case "gap": g.GapWaits++; break;
            }
        if (held.Length > 0 && held != g.Held && LogGuests)
            GD.Print($"[traffic] guest {g.Id} stands for {held}, {car.ToLine:F1} m to its line (waits red {g.RedWaits} yield {g.YieldWaits} turn {g.TurnWaits} gap {g.GapWaits}, red runs {g.RedRuns})");
        if (held.Length > 0 || !wasHeld || car.Speed > 1f) g.Held = held;
    }

    private static string GuestTrace(Vehicle car, float limit)
    {
        var legs = car.Route.Legs;
        var (here, f0) = legs[car.Route.Leg];
        float along = here.Length - car.Route.Arc;
        string next = "none";
        for (int i = car.Route.Leg + 1; i < legs.Count; i++)
        {
            var (e, f) = legs[i];
            if (e.Path is { } p) { next = $"path {p.Move} site {(p.TurnSite is { } ts ? ts.Rule.ToString() : "-")} arm {p.Arm} fwd {f} in {along:F0} m"; break; }
            along += e.Length;
        }
        return $"leg {car.Route.Leg}/{legs.Count} arc {car.Route.Arc:F0}/{here.Length:F0} {(here.Path is { } hp ? $"on path {hp.Move}" : "on road")}; next {next}; "
            + $"turnAt {car.TurnAt is not null} stopped {car.TurnStopped} arrived {car.TurnArrived} v {car.Speed:F1} limit {(limit > 1e6f ? "inf" : limit.ToString("F1"))}";
    }

    /// <summary>Metres of planned legs left ahead of the guest's head.</summary>
    private static float PlannedLeft(Vehicle car)
    {
        if (car.Planned is not { } way) return 0f;
        int k = way.IndexOf(car.Route.Legs[car.Route.Leg]);
        if (k < 0) return 0f;
        float left = way[k].Item1.Length - car.Route.Arc;
        for (int i = k + 1; i < way.Count; i++) left += way[i].Item1.Length;
        return left;
    }

    /// <summary>
    /// Puts the guest on the lane graph where its driver is, facing its way (a road or a junction path within
    /// <see cref="BusMapNear"/> m, cars allowed that way), and plans its legs along the driver's route as a bus line's are mapped.
    /// False when no lane carries it there (off the roads, a car park, the wrong way up a one-way).
    /// </summary>
    private bool MapGuest(Guest g, LaneGraph roads)
    {
        var grid = GuestGrid(roads);
        var pts = g.Ahead;
        var at = new List<float>(pts.Count) { 0f };
        for (int i = 1; i < pts.Count; i++) at.Add(at[i - 1] + MathX.FlatLength(pts[i] - pts[i - 1]));
        // its heading: along its route over the first few metres
        int k0 = 1;
        while (k0 < pts.Count - 1 && at[k0] < 4f) k0++;
        var heading = MathX.Flat(pts[k0] - pts[0]);
        if (heading.LengthSquared() < 1e-4f) return false;
        heading = heading.Normalized();
        (LaneEdge Edge, bool Forward, float Arc)? start = null;
        float best = BusMapNear;
        for (int dx = -1; dx <= 1; dx++)
            for (int dz = -1; dz <= 1; dz++)
            {
                if (!grid.TryGetValue(BusCell(g.Position, dx, dz), out var list)) continue;
                foreach (var (e, arc) in list)
                {
                    // the nearest point of the edge's segment from this sample on
                    float s = NearestArc(e, arc, g.Position);
                    var (p, t) = e.Sample(s);
                    float d = MathX.FlatLength(p - g.Position);
                    // (a path's line is its lane's: the driver is anywhere across the junction, so a path counts a little nearer only when it is the way)
                    if (d >= best || Mathf.Abs(p.Y - g.Position.Y) > 4f) continue;
                    float align = MathX.Flat(t).Normalized().Dot(heading);
                    bool fwd = align > 0f;
                    if (Mathf.Abs(align) < 0.8f || !CarMay(e, fwd) || e.Path is not null && !fwd) continue;
                    best = d;
                    start = (e, fwd, fwd ? s : e.Length - s);
                }
            }
        if (start is not var (edge, forward, startArc)) return false;
        var legs = new List<(LaneEdge, bool)> { (edge, forward) };
        var options = new List<(LaneEdge Edge, bool Forward)>();
        var leg = (edge, forward);
        int cursor = 0;
        float planned = edge.Length - startArc;
        for (int guard = 0; guard < 64 && planned < at[^1] + 20f; guard++)
        {
            BusOnward(roads, leg, options);
            (LaneEdge, bool)? pick = null;
            float least = BusMapStray;
            foreach (var o in options)
            {
                if (o.Edge.BusOnly || !CarMay(o.Edge, o.Forward)) continue;
                float score = Follows(o, pts, at, cursor);
                if (score < least) (least, pick) = (score, o);
            }
            if (pick is not { } next) break;
            legs.Add(next);
            planned += next.Item1.Length;
            var end = next.Item2 ? next.Item1.Points[^1] : next.Item1.Points[0];
            cursor = Project(end, pts, at, cursor, 400f).Seg;
            leg = next;
        }
        if (!_guestCars.TryGetValue(g, out var car))
            _guestCars[g] = car = new Vehicle(new Route(edge, forward, startArc), 0f, new[] { 0f }, Array.Empty<Node3D>()) { Guest = true, Reaction = 0.75f };
        else car.Route = new Route(edge, forward, startArc);
        car.Planned = legs;
        return true;
    }

    /// <summary>
    /// A junction to drive a guest through (#2248, <c>--botjunctioncheck</c>): where to start (<paramref name="before"/> m before its
    /// stop line, on a road into it), which way, where to go (50 m into the road the straight-on path, else any, leads onto), the stop
    /// line, and how long its arm's car groups stay red from now (lights; null elsewhere).
    /// </summary>
    public sealed record GuestSite(Vector3 Start, Vector3 Dir, Vector3 Goal, Vector3 Line, Vector3 Junction, string What, Func<double>? RedLeft);

    /// <summary>How far past the junction a guest site's goal lies, along the roads, m (#2248).</summary>
    private const float GoalInto = 110f;

    /// <summary>
    /// The point <paramref name="into"/> m along the road from the start of <paramref name="first"/> (driven <paramref name="fwd"/>),
    /// on through the straightest edge a car may take at each end (a junction's path included), on a road edge; null where the
    /// roads end first.
    /// </summary>
    private Vector3? GoalAlong(LaneGraph roads, LaneEdge first, bool fwd, float into)
    {
        var (edge, ahead, left) = (first, fwd, into);
        for (int hop = 0; hop < 16; hop++)
        {
            if (edge.Path is null && !edge.Connector && edge.Length >= left) return edge.Sample(ahead ? left : edge.Length - left).Pos;
            left -= edge.Length;
            var end = edge.Sample(ahead ? edge.Length : 0f).Tangent * (ahead ? 1f : -1f);
            var heading = MathX.Flat(end).Normalized();
            (LaneEdge Edge, bool Fwd)? next = null;
            float straightest = 0.5f;
            foreach (var (o, of) in roads.Leaving(ahead ? edge.KeyEnd : edge.KeyStart))
            {
                if (o == edge || o.BusOnly || !CarMay(o, of)) continue;
                var t = MathX.Flat(o.Sample(of ? 0f : o.Length).Tangent * (of ? 1f : -1f)).Normalized();
                if (t.Dot(heading) > straightest) (straightest, next) = (t.Dot(heading), (o, of));
            }
            if (next is not { } n) return null;
            (edge, ahead) = n;
        }
        return null;
    }

    /// <summary>
    /// The nearest junction to <paramref name="near"/> of a kind: <c>red</c> a lit approach, <c>yield</c> a give-way line (no lights),
    /// <c>allway</c> an arm of an all-way stop. The road into it runs straight for <paramref name="before"/> m and more; null with none.
    /// </summary>
    public GuestSite? FindGuestSite(string kind, Vector3 near, float before = 70f)
    {
        LastSiteSearch = "no road graph";
        if (_roads is not { } roads) return null;
        GuestSite? best = null;
        float bestD = float.MaxValue;
        int ofKind = 0, tooShort = 0, bent = 0, noGoal = 0, shortRed = 0;
        foreach (var e in roads.Edges)
        {
            if (e.Path is not null || e.Connector || e.BusOnly) continue;
            foreach (bool fwd in (ReadOnlySpan<bool>)[true, false])
            {
                if (!CarMay(e, fwd)) continue;
                var end = fwd ? e.Points[^1] : e.Points[0];
                float d = MathX.FlatLength(end - near);
                if (d >= bestD) continue;
                long key = fwd ? e.KeyEnd : e.KeyStart;
                var paths = new List<LaneEdge>();
                foreach (var (o, of) in roads.Leaving(key)) if (of && o.Path is not null && !o.BusOnly) paths.Add(o);
                if (paths.Count == 0) continue;
                float stopBack;
                Func<double>? redLeft = null;
                LaneApproach? litArm = null;
                var approach = fwd ? e.ApproachAtEnd : e.ApproachAtStart;
                switch (kind)
                {
                    case "red":
                        if (approach is not { Approach: { Site: not null } a, StopBack: var sb }) continue;
                        stopBack = sb;
                        litArm = a;
                        break;
                    case "yield":
                        if ((e.Yield & (fwd ? RoadAttrFlags.YieldAtEnd : RoadAttrFlags.YieldAtStart)) == 0 || approach is { Approach.Site: not null }) continue;
                        if (paths.Exists(p => p.Path is { TurnSite: not null } || p.Path?.Site is not null)) continue;
                        stopBack = 2f;
                        break;
                    case "allway":
                        if (!paths.Exists(p => p.Path is { TurnSite.Rule: TurnRule.AllWayStop })) continue;
                        stopBack = paths.Find(p => p.Path is { TurnSite: not null })!.Path!.StopBack;
                        break;
                    default: return null;
                }
                ofKind++;
                if (e.Length < before + 10f) { tooShort++; continue; }
                // straight into it over the last `before` m
                var (lineAt, lineDir) = e.Sample(fwd ? e.Length - stopBack : stopBack);
                var (startAt, startDir) = e.Sample(fwd ? e.Length - stopBack - before : stopBack + before);
                if (!fwd) { lineDir = -lineDir; startDir = -startDir; }
                if (MathX.Flat(lineDir).Normalized().Dot(MathX.Flat(startDir).Normalized()) < 0.95f) { bent++; continue; }
                // where to: past the straight-on path (else the first), GoalInto m along the road it leads onto (on through the
                // edges after it), so a driver arriving within Bots.BotDriving.Arrive (45 m) of it is already past the junction
                var path = paths.Find(p => p.Path!.Move == SignalMoves.Through) ?? paths[0];
                Vector3? goal = null;
                foreach (var (o, of) in roads.Leaving(path.KeyEnd))
                    if (o.Path is null && !o.Connector && CarMay(o, of) && GoalAlong(roads, o, of, GoalInto) is { } g) { goal = g; break; }
                if (goal is not { } to) { noGoal++; continue; }
                // the lights: how long the group the car will drive under (its path's, as the car takes it) stays red from now
                if (litArm is { Site: { } lit } arm)
                {
                    var pp = path.Path!;
                    int grp = pp.Site == lit && pp.Group >= 0 ? pp.Group : GroupFor(lit, arm.Arm, pp.Move);
                    if (grp < 0) continue;
                    // a red too short to drive up to its line during it (the probe starts the car as it turns red): not this one
                    double longest = 0, run = 0, clock = Terrain.SignalLamps.Clock();
                    for (double s = 0; s < 240; s += 0.5)
                    {
                        run = lit.Plan.State(grp, clock + s) is SignalAspect.Red or SignalAspect.RedAmber ? run + 0.5 : 0;
                        longest = Math.Max(longest, run);
                    }
                    if (longest < 20) { shortRed++; continue; }
                    redLeft = () =>
                    {
                        double now = Terrain.SignalLamps.Clock(), t = 0;
                        while (t < 120 && lit.Plan.State(grp, now + t) is SignalAspect.Red or SignalAspect.RedAmber) t += 0.5;
                        return t;
                    };
                }
                bestD = d;
                best = new GuestSite(startAt, MathX.Flat(startDir).Normalized(), to, lineAt, end,
                    $"{kind}: {e.Class} {e.Length:F0} m into {(approach is { Approach.Site: not null } ? "lights" : paths.Exists(p => p.Path?.TurnSite is not null) ? $"a {paths.Find(p => p.Path?.TurnSite is not null)!.Path!.TurnSite!.Rule}" : "a give-way line")}, {d:F0} m from the spot, going {path.Path!.Move}", redLeft);
            }
        }
        LastSiteSearch = $"{kind}: {ofKind} approaches of the kind nearer than the best, {tooShort} shorter than {before + 10f:F0} m, {bent} bent, {noGoal} with no road on, {shortRed} lit with no red of 20 s";
        return best;
    }

    /// <summary>What the last <see cref="FindGuestSite"/> saw (for a check's failure line).</summary>
    public string LastSiteSearch { get; private set; } = "";

    /// <summary>Whether a car may drive <paramref name="e"/> <paramref name="forward"/> (not against a one-way, not a bus-only way).</summary>
    private static bool CarMay(LaneEdge e, bool forward) => !e.BusOnly && (e.OneWay == 0 || e.OneWay > 0 == forward);

    /// <summary>The arc on <paramref name="e"/> nearest <paramref name="p"/>, from the sample at <paramref name="arc"/> over its two segments.</summary>
    private static float NearestArc(LaneEdge e, float arc, Vector3 p)
    {
        int i = Array.BinarySearch(e.Cumulative, arc);
        if (i < 0) i = ~i;
        i = Math.Clamp(i, 0, e.Points.Length - 1);
        float bestS = arc, bestD = float.MaxValue;
        for (int j = Math.Max(0, i - 1); j <= Math.Min(e.Points.Length - 2, i); j++)
        {
            var a = MathX.Flat(e.Points[j]);
            var ab = MathX.Flat(e.Points[j + 1]) - a;
            float len2 = ab.LengthSquared();
            float u = len2 < 1e-6f ? 0f : Mathf.Clamp((MathX.Flat(p) - a).Dot(ab) / len2, 0f, 1f);
            float d = (MathX.Flat(p) - (a + ab * u)).Length();
            if (d < bestD) (bestD, bestS) = (d, e.Cumulative[j] + (e.Cumulative[j + 1] - e.Cumulative[j]) * u);
        }
        return bestS;
    }

    /// <summary>
    /// The road graph's roads and junction paths on the 20 m bus grid, a sample every 5 m (a straight's points lie far apart; connectors
    /// left out), built once per graph and again after an origin shift.
    /// </summary>
    private Dictionary<long, List<(LaneEdge Edge, float Arc)>> GuestGrid(LaneGraph roads)
    {
        if (_guestGrid is { } grid && ReferenceEquals(_guestGridOf, roads)) return grid;
        grid = new();
        foreach (var e in roads.Edges)
        {
            if (e.Connector) continue;
            for (float s = 0f; ; s = Mathf.Min(s + 5f, e.Length))
            {
                long c = BusCell(e.Sample(s).Pos, 0, 0);
                if (!grid.TryGetValue(c, out var list)) grid[c] = list = new();
                list.Add((e, s));
                if (s >= e.Length) break;
            }
        }
        (_guestGrid, _guestGridOf) = (grid, roads);
        return grid;
    }
}
