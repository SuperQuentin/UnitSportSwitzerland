using Godot;
using UnitSport.Avatar;
using UnitSport.Core;

namespace UnitSport.World;

/// <summary>
/// One bus line as the traffic runs it (#2064): its route on the Earth (GlobalPos, in route order) and its timetable, whose stop
/// distances are metres along that route (<see cref="RouteAt"/>, from the first point). Built from the baked line by its loader.
/// </summary>
public sealed class BusLine
{
    public string Name { get; }
    public GlobalPos[] Route { get; }
    /// <summary>Metres along the route at each of its points (from 0).</summary>
    public double[] RouteAt { get; }
    public BusTimetable Timetable { get; }

    public BusLine(string name, GlobalPos[] route, BusTimetable timetable, double[]? routeAt = null)
    {
        if (route.Length < 2) throw new ArgumentException("a route needs two points", nameof(route));
        Name = name;
        Route = route;
        Timetable = timetable;
        if (routeAt is null)
        {
            routeAt = new double[route.Length];
            for (int i = 1; i < route.Length; i++) routeAt[i] = routeAt[i - 1] + route[i - 1].HorizontalDistanceTo(route[i]);
        }
        RouteAt = routeAt;
    }
}

/// <summary>
/// Timetabled buses (#2064): cosmetic and local per client like the trams (#1057), each the same trip of its line's repeated hour
/// on every client (<see cref="BusTimetable"/> on the shared simulation clock). A bus is a car-like <see cref="Vehicle"/> on the
/// road graph (<see cref="StepCar"/>: its lane, the lights, the car ahead, the cars behind follow it), its legs planned along its
/// line (<see cref="BusMap"/>, mapped onto each graph built), its speed capped by its stops and its times (<see cref="BusLimit"/>,
/// <see cref="BusPacing"/>). Spawned out of sight where the schedule puts it, put back on its schedule when far behind and unseen,
/// dropped after its stand at the terminus. Docs: <c>docs/notes/world/traffic-buses.md</c>.
/// </summary>
public partial class Traffic
{
    /// <summary>The lines the buses run (set by the loader, or a probe's fixture line); none: no bus.</summary>
    public static IReadOnlyList<BusLine> BusLines { get; set; } = [];

    /// <summary>The clock the timetables read (#867's reasoning: a timetable hour is an hour of simulation, not of the sky).</summary>
    public static Func<double> BusClock { get; set; } = () => Net.ClockSync.SimNow;

    /// <summary>A bus's front is this far ahead of its middle (m); its body this much longer than a car's at each end.</summary>
    private const float BusFront = TrafficBusMeshBuilder.Length * 0.5f, BusExtra = BusFront - CarFront;

    /// <summary>Spawned this far out (m), as the trams; dropped past <see cref="BusDespawn"/>; drawn to <see cref="BusDrawn"/>.</summary>
    private const float BusSpawnMin = 300f, BusSpawnMax = 1500f, BusDespawn = 2000f, BusDrawn = 1000f;

    /// <summary>Someone within this of a bus sees it (m): it is not put back on its schedule then.</summary>
    private const float BusSeen = 400f;

    /// <summary>A town bus keeps to 50 km/h at most (m/s), under its road's own cruise.</summary>
    private const float BusTop = 50f / 3.6f;

    /// <summary>It pulls away at this (m/s²): a full bus's gentle start (the timetable's own profile is 1.0).</summary>
    private const float BusAccel = 1.2f;

    /// <summary>It stands at a stop with its front within this of the stop (m).</summary>
    private const float BusAtStop = 2.5f;

    private const int BusMost = 40;

    private readonly List<Vehicle> _buses = new();
    private readonly List<BusMap> _busMaps = new();
    private LaneGraph? _busMapsOf;
    private IReadOnlyList<BusLine>? _busLinesMapped;
    private readonly HashSet<long> _busLive = new();
    private readonly Dictionary<long, double> _busDone = new();
    private readonly List<BusRun> _busRuns = new();
    private double _busSpawnAt;

    public int BusCount => _buses.Count;

    /// <summary>What a timetabled bus keeps (#2064): its line, its trip, the next stop it serves, how long it has stood there.</summary>
    private sealed class BusRide
    {
        public required BusMap Map;
        public required BusRun Run;
        public required long Key;
        public int Next;
        /// <summary>When it began standing at <see cref="Next"/> (clock s), NaN while it is not.</summary>
        public double StandSince = double.NaN;
        /// <summary>Its leg on <see cref="BusMap.Legs"/> (a hint: searched from here on).</summary>
        public int Leg;
        /// <summary>The first stop whose departure time has not come yet (the two-client probe's sample).</summary>
        public int Due;
        public bool Holding, Done;
    }

    /// <summary>
    /// A line mapped onto one road graph (#2064): the legs a bus takes along it (the route followed edge by edge, through the
    /// junction paths that turn its way), each leg's start in lane metres, and a table between lane metres and line metres (of a
    /// bus's front), so its stops and its schedule read on the legs. Covers what of the line the graph holds.
    /// </summary>
    private sealed class BusMap
    {
        public required BusLine Line;
        public required int Index;
        public readonly List<(LaneEdge, bool)> Legs = new();
        public readonly List<float> LegStart = new();
        public readonly List<float> TableLane = new(), TableLine = new();
        public float[] StopLane = [];

        public float LaneEnd => LegStart.Count == 0 ? 0f : LegStart[^1] + Legs[^1].Item1.Length;

        /// <summary>Line metres at <paramref name="lane"/> lane metres (clamped to what the table covers).</summary>
        public double LineOf(float lane) => Interp(TableLane, TableLine, lane);

        /// <summary>Lane metres at <paramref name="line"/> line metres; NaN outside what the graph holds.</summary>
        public float LaneOf(double line)
        {
            if (TableLine.Count < 2 || line < TableLine[0] - 0.5 || line > TableLine[^1] + 0.5) return float.NaN;
            return (float)Interp(TableLine, TableLane, (float)line);
        }

        private static double Interp(List<float> from, List<float> to, float x)
        {
            if (from.Count == 0) return double.NaN;
            if (x <= from[0]) return to[0];
            if (x >= from[^1]) return to[^1];
            int lo = 0, hi = from.Count - 1;
            while (hi - lo > 1) { int mid = (lo + hi) / 2; if (from[mid] <= x) lo = mid; else hi = mid; }
            float span = from[hi] - from[lo];
            return span <= 1e-4f ? to[lo] : to[lo] + (to[hi] - to[lo]) * (x - from[lo]) / span;
        }

        /// <summary>The leg holding lane metres <paramref name="lane"/>, and the arc on it; null outside the legs.</summary>
        public (int Leg, float Arc)? LegAt(float lane)
        {
            for (int k = 0; k < Legs.Count; k++)
                if (lane >= LegStart[k] && lane <= LegStart[k] + Legs[k].Item1.Length) return (k, lane - LegStart[k]);
            return null;
        }
    }

    // ---- mapping a line onto the graph ---------------------------------------------------

    /// <summary>How far apart the route is read when it is mapped (m), and how far a leg may stray from it and still follow it.</summary>
    private const float BusMapStep = 5f, BusMapStray = 7f;

    /// <summary>Maps every line onto <paramref name="roads"/> (when the graph or the lines change).</summary>
    private void MapBusLines(LaneGraph roads)
    {
        _busMaps.Clear();
        _busMapsOf = roads;
        _busLinesMapped = BusLines;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < BusLines.Count; i++)
            if (MapBusLine(roads, BusLines[i], i) is { } map) _busMaps.Add(map);
        double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        if (BusLines.Count > 0)
            GD.Print($"[buses] mapped {_busMaps.Count} of {BusLines.Count} lines in {ms:F1} ms: "
                + string.Join(", ", _busMaps.Select(m => $"{m.Line.Name} {m.TableLine.FirstOrDefault():F0}-{m.TableLine.LastOrDefault():F0} m of {m.Line.Timetable.Length:F0}, {m.Legs.Count} legs, {m.StopLane.Count(s => !float.IsNaN(s))}/{m.StopLane.Length} stops")));
    }

    private BusMap? MapBusLine(LaneGraph roads, BusLine line, int index)
    {
        // the route in this frame, read every BusMapStep m
        var pts = new List<Vector3>();
        var at = new List<float>();
        for (int i = 0; i + 1 < line.Route.Length; i++)
        {
            var a = _origin.ToWorld(line.Route[i]);
            var b = _origin.ToWorld(line.Route[i + 1]);
            double da = line.RouteAt[i], db = line.RouteAt[i + 1];
            int n = Math.Max(1, (int)Math.Ceiling((db - da) / BusMapStep));
            for (int k = 0; k < n; k++) { pts.Add(a.Lerp(b, k / (float)n)); at.Add((float)(da + (db - da) * k / n)); }
        }
        pts.Add(_origin.ToWorld(line.Route[^1]));
        at.Add((float)line.RouteAt[^1]);

        // the graph's road points on a 20 m grid (paths left out: a bus starts on a road)
        var grid = new Dictionary<long, List<(LaneEdge Edge, float Arc)>>();
        static long Cell(Vector3 p) => ((long)Mathf.FloorToInt(p.X / 20f) << 32) ^ (uint)Mathf.FloorToInt(p.Z / 20f);
        foreach (var e in roads.Edges)
        {
            if (e.Path is not null || e.Connector) continue;
            for (int k = 0; k < e.Points.Length; k++)
            {
                long c = Cell(e.Points[k]);
                if (!grid.TryGetValue(c, out var list)) grid[c] = list = new();
                list.Add((e, e.Cumulative[k]));
            }
        }
        if (grid.Count == 0) return null;

        // the start: the first point of the route on a road running its way
        (LaneEdge Edge, bool Forward, float Arc)? start = null;
        int from = 0;
        for (int i = 0; i + 1 < pts.Count && start is null; i++)
        {
            var dir = MathX.Flat(pts[i + 1] - pts[i]).Normalized();
            float best = BusMapStray;
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    long c = ((long)(Mathf.FloorToInt(pts[i].X / 20f) + dx) << 32) ^ (uint)(Mathf.FloorToInt(pts[i].Z / 20f) + dz);
                    if (!grid.TryGetValue(c, out var list)) continue;
                    foreach (var (e, arc) in list)
                    {
                        var (p, t) = e.Sample(arc);
                        float d = MathX.Flat(p - pts[i]).Length();
                        if (d >= best || Mathf.Abs(p.Y - pts[i].Y) > 6f) continue;
                        float align = t.Dot(dir);
                        bool fwd = align > 0f;
                        if (Mathf.Abs(align) < 0.8f || e.OneWay == 1 && !fwd || e.OneWay == -1 && fwd) continue;
                        best = d;
                        start = (e, fwd, fwd ? arc : e.Length - arc);
                        from = i;
                    }
                }
        }
        if (start is not var (startEdge, startFwd, startArc)) return null;

        var map = new BusMap { Line = line, Index = index };
        // a leg or two behind the start (a bus at the first stop has its body behind its front)
        var behind = new Route(startEdge, startFwd, startArc);
        BackFill(roads, behind, 30f);
        float lane = 0f;
        for (int k = 0; k < behind.Legs.Count; k++)
        {
            map.Legs.Add(behind.Legs[k]);
            map.LegStart.Add(lane);
            lane += behind.Legs[k].Edge.Length;
        }
        // lane metres from the start leg's start, line metres: the table starts where the route met the road
        float origin = map.LegStart[behind.Leg];
        int cursor = from;
        AddLegToTable(map, behind.Leg, pts, at, ref cursor);

        // on, leg by leg: of the ways on, the one that follows the route
        var leg = behind.Legs[^1];
        for (int guard = 0; guard < 4000; guard++)
        {
            if (map.TableLine.Count > 0 && map.TableLine[^1] >= at[^1] - 1f) break;
            (LaneEdge, bool)? pick = null;
            float least = BusMapStray;
            foreach (var o in Onward(leg))
            {
                float score = Follows(o, pts, at, cursor);
                if (score < least) (least, pick) = (score, o);
            }
            if (pick is not { } next) break;
            map.Legs.Add(next);
            map.LegStart.Add(lane);
            lane += next.Item1.Length;
            AddLegToTable(map, map.Legs.Count - 1, pts, at, ref cursor);
            leg = next;
        }
        _ = origin;
        if (map.TableLine.Count < 2) return null;
        var stops = line.Timetable.StopAt;
        map.StopLane = new float[stops.Length];
        for (int s = 0; s < stops.Length; s++) map.StopLane[s] = map.LaneOf(stops[s]);
        return map;
    }

    /// <summary>Adds the points of leg <paramref name="k"/> to the table: its lane metres, the route's line metres where each projects.</summary>
    private static void AddLegToTable(BusMap map, int k, List<Vector3> pts, List<float> at, ref int cursor)
    {
        var (e, fwd) = map.Legs[k];
        float start = map.LegStart[k];
        for (int j = 0; j < e.Points.Length; j++)
        {
            int idx = fwd ? j : e.Points.Length - 1 - j;
            float arc = fwd ? e.Cumulative[idx] : e.Length - e.Cumulative[idx];
            var (dist, along, seg) = Project(e.Points[idx], pts, at, cursor);
            if (dist > BusMapStray * 1.5f) continue;
            cursor = seg;
            float laneAt = start + arc;
            if (map.TableLine.Count > 0 && (along <= map.TableLine[^1] || laneAt <= map.TableLane[^1])) continue;
            map.TableLane.Add(laneAt);
            map.TableLine.Add(along);
        }
    }

    /// <summary>
    /// How closely <paramref name="o"/> follows the route from <paramref name="cursor"/> on: its mean distance from it over its first
    /// 40 m (+∞ where it goes back along it or away from it).
    /// </summary>
    private static float Follows((LaneEdge Edge, bool Forward) o, List<Vector3> pts, List<float> at, int cursor)
    {
        var e = o.Edge;
        float reach = Mathf.Min(e.Length, 40f), sum = 0f;
        int n = 0, c = cursor;
        float last = at[cursor] - 2f;
        for (float s = Mathf.Min(2f, reach); s <= reach + 1e-3f; s += 4f)
        {
            var (p, _) = e.Sample(o.Forward ? s : e.Length - s);
            var (dist, along, seg) = Project(p, pts, at, c);
            if (along < last - 1f) return float.MaxValue;
            (last, c) = (along, seg);
            sum += dist;
            n++;
        }
        return n == 0 ? float.MaxValue : sum / n;
    }

    /// <summary>The nearest point of the route to <paramref name="p"/> over its next 200 m from segment <paramref name="from"/>: flat distance, line metres, segment.</summary>
    private static (float Dist, float Along, int Seg) Project(Vector3 p, List<Vector3> pts, List<float> at, int from)
    {
        float best = float.MaxValue, along = at[Math.Min(from, at.Count - 1)];
        int seg = from;
        for (int i = Math.Max(0, from - 2); i + 1 < pts.Count && at[i] < at[from] + 200f; i++)
        {
            var a = MathX.Flat(pts[i]);
            var ab = MathX.Flat(pts[i + 1]) - a;
            float len2 = ab.LengthSquared();
            float u = len2 < 1e-6f ? 0f : Mathf.Clamp((MathX.Flat(p) - a).Dot(ab) / len2, 0f, 1f);
            float d = (MathX.Flat(p) - (a + ab * u)).Length();
            if (Mathf.Abs(p.Y - pts[i].Y) > 6f) d += 50f;   // a road over or under the route is not it
            if (d < best) (best, along, seg) = (d, at[i] + (at[i + 1] - at[i]) * u, i);
        }
        return (best, along, seg);
    }

    // ---- the loop --------------------------------------------------------------------------

    /// <summary>Before the cars step: the lines mapped onto the graph just built, the buses re-laid on it.</summary>
    private void PrepareBuses()
    {
        if (_roads is null) return;
        if (_busMapsOf == _roads && ReferenceEquals(_busLinesMapped, BusLines)) return;
        // where each bus is along its line, on the old map
        var where = new List<(Vehicle Bus, double Line)>();
        foreach (var b in _buses) where.Add((b, b.Bus!.Map.LineOf(BusLaneFront(b))));
        MapBusLines(_roads);
        foreach (var (b, line) in where)
        {
            var ride = b.Bus!;
            var map = _busMaps.FirstOrDefault(m => ReferenceEquals(m.Line, ride.Map.Line));
            if (map is null || !LayBus(b, map, line)) ride.Done = true;
        }
    }

    /// <summary>After the cars step: buses spawned where their trips run, put back on time, dropped.</summary>
    private void StepBuses(Vector3 focus)
    {
        double now = BusClock();
        for (int i = _buses.Count - 1; i >= 0; i--)
        {
            var b = _buses[i];
            var ride = b.Bus!;
            if (ride.Holding) b.Stuck = 0f;
            ride.Holding = false;
            BusDue(b, ride, now);
            float far = MathX.Flat(b.Head - focus).Length();
            if (!ride.Done && far < BusDespawn && b.Stuck < 30f)
            {
                BusCatchUp(b, ride, now, focus);
                continue;
            }
            if (ride.Done) _busDone[ride.Key] = now;
            if (b.Stuck >= 30f) BusesStuck++;
            if (BusesDropped < 20)
                GD.Print($"[buses] dropped {ride.Map.Line.Name} trip {ride.Key}: {(ride.Done ? "done" : b.Stuck >= 30f ? "stuck" : "far")} at {ride.Map.LineOf(BusLaneFront(b)):F0} m along, next stop {ride.Next}, {far:F0} m from the view");
            BusesDropped++;
            _busLive.Remove(ride.Key);
            foreach (var u in b.Units) _byBody.Remove(u.GetInstanceId());
            b.Free();
            _buses.RemoveAt(i);
        }
        if (now < _busSpawnAt) return;
        _busSpawnAt = now + 1.0;
        // trips long finished are forgotten
        if (_busDone.Count > 0)
            foreach (var key in _busDone.Where(kv => now - kv.Value > 7200).Select(kv => kv.Key).ToList()) _busDone.Remove(key);
        foreach (var map in _busMaps)
        {
            map.Line.Timetable.Running(now, _busRuns);
            foreach (var run in _busRuns)
            {
                if (_buses.Count >= BusMost) return;
                long key = BusKey(map, run);
                if (_busLive.Contains(key) || _busDone.ContainsKey(key)) continue;
                SpawnBus(map, run, key, now, focus);
            }
        }
    }

    private static long BusKey(BusMap map, BusRun run) => ((long)map.Index << 48) ^ run.Key;

    /// <summary>Its front's lane metres on its map.</summary>
    private float BusLaneFront(Vehicle b)
    {
        var ride = b.Bus!;
        var legs = ride.Map.Legs;
        var here = (b.Route.Edge, b.Route.Forward);
        int k = -1;
        for (int j = Math.Max(0, ride.Leg - 1); j < legs.Count && j < ride.Leg + 8; j++)
            if (legs[j] == here) { k = j; break; }
        // a path beside the planned one, to the same exit (lanes side by side)
        if (k < 0 && here.Edge.Path is not null)
            for (int j = Math.Max(0, ride.Leg - 1); j < legs.Count && j < ride.Leg + 8; j++)
                if (legs[j].Item1.Path is not null && legs[j].Item1.KeyEnd == here.Edge.KeyEnd && legs[j].Item2 == here.Forward) { k = j; break; }
        if (k < 0) return ride.Map.LegStart[Math.Min(ride.Leg, legs.Count - 1)] + BusFront;
        ride.Leg = k;
        return ride.Map.LegStart[k] + b.Route.Arc + BusFront;
    }

    /// <summary>A trip running now, out of sight where its schedule puts it (#2064).</summary>
    private void SpawnBus(BusMap map, BusRun run, long key, double now, Vector3 focus)
    {
        var tt = map.Line.Timetable;
        var place = tt.Where(run, now);
        float front = map.LaneOf(place.Distance);
        if (float.IsNaN(front) || map.LegAt(front - BusFront) is not var (leg, arc)) return;
        var (spot, dir) = map.Legs[leg].Item1.Sample(map.Legs[leg].Item2 ? arc : map.Legs[leg].Item1.Length - arc);
        if (!map.Legs[leg].Item2) dir = -dir;
        float d = MathX.Flat(spot - focus).Length();
        if (d < BusSpawnMin || d > BusSpawnMax) return;
        foreach (var (pos, _) in _obstacles)
            if (MathX.Flat(pos - spot).Length() < BusSpawnMin) return;
        if (RoomFor(spot, dir, (float)place.Speed) is not { } speed) return;
        foreach (var o in _buses)
            if (MathX.Flat(o.Head - spot).Length() < 2f * TrafficBusMeshBuilder.Length) return;
        var (body, lamps) = TrafficBusMeshBuilder.Bus(map.Index);
        var ride = new BusRide { Map = map, Run = run, Key = key };
        var v = new Vehicle(new Route(map.Legs[leg].Item1, map.Legs[leg].Item2, arc), BusTop, [0f], [Unit(body, lamps, BusDrawn)])
        {
            // the same lane choices on every client: its habit from its trip
            Habit = (uint)(key * 2654435761L), Reaction = 0.6f, UnitHalf = 3f, Extra = BusExtra, Bus = ride, Planned = map.Legs,
        };
        v.Trail = new Vector3[48];
        if (!LayBus(v, map, place.Distance, place)) { v.Free(); return; }
        v.Speed = Mathf.Min(speed, (float)place.Speed);
        AddVehicle(v);
        _buses.Add(v);
        _busLive.Add(key);
        BusesSpawned++;
    }

    /// <summary>
    /// Puts bus <paramref name="b"/> on <paramref name="map"/> with its front at <paramref name="line"/> line metres: its route the
    /// map's legs there (a few behind), its next stop the one ahead (the one it stands at, with <paramref name="place"/> saying so).
    /// </summary>
    private bool LayBus(Vehicle b, BusMap map, double line, BusPlace? place = null)
    {
        var ride = b.Bus!;
        float front = map.LaneOf(line);
        if (float.IsNaN(front) || map.LegAt(front - BusFront) is not var (leg, arc)) return false;
        int first = leg;
        float behind = arc;
        while (first > 0 && behind < BusFront * 2f + 4f) { first--; behind += map.Legs[first].Item1.Length; }
        var route = new Route(map.Legs[first].Item1, map.Legs[first].Item2, 0f);
        for (int k = first + 1; k <= leg; k++) route.Legs.Add(map.Legs[k]);
        route.Leg = leg - first;
        route.Arc = arc;
        b.Route = route;
        b.Planned = map.Legs;
        b.ClearTrail();
        b.Placed = false;
        ride.Map = map;
        ride.Leg = leg;
        var stops = map.Line.Timetable.StopAt;
        if (place is { AtStop: >= 0 } p)
        {
            ride.Next = p.AtStop;
            // standing there since it was due (on time): it leaves when its time comes
            ride.StandSince = Math.Min(BusClock(), map.Line.Timetable.ArriveAt(ride.Run, p.AtStop));
        }
        else
        {
            int next = 0;
            while (next < stops.Length && stops[next] < line + 1.0) next++;
            ride.Next = Math.Min(next, stops.Length - 1);
            ride.StandSince = double.NaN;
        }
        // the due samples only from what it drives from here (not the stops it was put past)
        var due = map.Line.Timetable;
        double clock = BusClock();
        ride.Due = 0;
        while (ride.Due < stops.Length && due.DepartAt(ride.Run, ride.Due) <= clock) ride.Due++;
        b.Place(_ => b.Offset);
        return true;
    }

    /// <summary>
    /// The speed a bus may do for its line (#2064), called from <see cref="StepCar"/>: it stands at its stop until it may leave
    /// (<see cref="BusPacing.MayLeave"/>), else it paces to its next stop's time, up to its road's speed and never above, and
    /// brakes to stand with its front at it. +∞ where nothing of its line holds it.
    /// </summary>
    private float BusLimit(Vehicle bus, BusRide ride, float dt)
    {
        var map = ride.Map;
        var tt = map.Line.Timetable;
        int last = tt.StopAt.Length - 1;
        double now = BusClock();
        float front = BusLaneFront(bus);
        float limit = Mathf.Min(BusTop, CruiseSpeed(bus.Route.Edge.Class));
        for (int guard = 0; guard <= last + 1 && ride.Next <= last; guard++)
        {
            int n = ride.Next;
            float stopLane = map.StopLane[n];
            // a stop the graph does not hold: not served here (it is far, out of what is built)
            if (float.IsNaN(stopLane)) { ride.Next++; continue; }
            float toStop = stopLane - front;
            if (double.IsNaN(ride.StandSince))
            {
                if (toStop < -3f)
                {
                    // past it without standing there
                    BusEvent(ride, n, now, BusEventKind.Missed, front);
                    ride.Next++;
                    continue;
                }
                if (toStop > BusAtStop || bus.Speed > 0.3f)
                {
                    double timeLeft = tt.ArriveAt(ride.Run, n) - now;
                    float pace = (float)BusPacing.Pace(Mathf.Max(0f, toStop), timeLeft, limit);
                    return Mathf.Min(pace, Mathf.Sqrt(2f * (float)BusTimetable.Brake * Mathf.Max(0f, toStop - 0.3f)));
                }
                ride.StandSince = now;
                BusEvent(ride, n, now, BusEventKind.Arrived, front);
            }
            double stood = now - ride.StandSince;
            ride.Holding = true;
            if (n == last)
            {
                if (stood >= BusPacing.TerminusStand) ride.Done = true;
                return 0f;
            }
            if (!BusPacing.MayLeave(now, tt.DepartAt(ride.Run, n), stood)) return 0f;
            BusEvent(ride, n, now, BusEventKind.Departed, front);
            ride.Next++;
            ride.StandSince = double.NaN;
        }
        // past every stop the graph holds of its line (the rest is beyond what is built): done here
        if (ride.Next > last) ride.Done = true;
        return 0f;
    }

    /// <summary>Far behind while nobody sees it: put where its schedule says (#2064).</summary>
    private void BusCatchUp(Vehicle b, BusRide ride, double now, Vector3 focus)
    {
        var tt = ride.Map.Line.Timetable;
        if (ride.Next > tt.StopAt.Length - 1 || !double.IsNaN(ride.StandSince)) return;
        double late = now - tt.ArriveAt(ride.Run, ride.Next);
        if (late <= BusPacing.SnapLate) return;
        bool seen = MathX.Flat(b.Head - focus).Length() < BusSeen;
        foreach (var (pos, _) in _obstacles) seen |= MathX.Flat(pos - b.Head).Length() < BusSeen;
        if (!BusPacing.Snaps(late, seen)) return;
        var place = tt.Where(ride.Run, now);
        if (LayBus(b, ride.Map, place.Distance, place))
        {
            b.Speed = (float)place.Speed;
            BusSnaps++;
        }
        else ride.Done = true;
    }

    /// <summary>Notes where a bus is when a stop's departure time comes (the two-client probe compares the copies).</summary>
    private void BusDue(Vehicle b, BusRide ride, double now)
    {
        var tt = ride.Map.Line.Timetable;
        while (ride.Due < tt.StopAt.Length && tt.DepartAt(ride.Run, ride.Due) <= now)
        {
            BusEvent(ride, ride.Due, now, BusEventKind.Due, BusLaneFront(b));
            ride.Due++;
        }
    }

    // ---- the probe's record ------------------------------------------------------------

    public enum BusEventKind { Arrived, Departed, Missed, Due }

    /// <summary>
    /// What a bus did at a stop (#2064): its line, trip key, stop, kind, the clock then, how late against its time there (arrival
    /// or departure; s), and where its front was along its line (m).
    /// </summary>
    public readonly record struct BusStopEvent(string Line, long Trip, int Stop, BusEventKind Kind, double Now, double Late, double At);

    /// <summary>The events since the probe last took them (only while <see cref="RecordBusEvents"/>).</summary>
    public List<BusStopEvent> BusEvents { get; } = new();
    public bool RecordBusEvents { get; set; }

    public int BusesSpawned { get; private set; }
    public int BusesDropped { get; private set; }
    public int BusesStuck { get; private set; }
    public int BusSnaps { get; private set; }

    private void BusEvent(BusRide ride, int stop, double now, BusEventKind kind, float front)
    {
        if (!RecordBusEvents) return;
        var tt = ride.Map.Line.Timetable;
        double late = kind switch
        {
            BusEventKind.Arrived or BusEventKind.Missed => now - tt.ArriveAt(ride.Run, stop),
            _ => now - tt.DepartAt(ride.Run, stop),
        };
        BusEvents.Add(new BusStopEvent(ride.Map.Line.Name, ride.Key, stop, kind, now, late, ride.Map.LineOf(front)));
    }

    /// <summary>A bus to watch (the probe's camera): its head and heading, the one nearest <paramref name="near"/>.</summary>
    public (Vector3 Pos, Vector3 Dir, bool Standing)? WatchBus(Vector3 near)
    {
        Vehicle? best = null;
        foreach (var b in _buses)
            if (best is null || MathX.Flat(b.Head - near).LengthSquared() < MathX.Flat(best.Head - near).LengthSquared()) best = b;
        return best is null ? null : (best.Head, best.Route.At(0).Dir, !double.IsNaN(best.Bus!.StandSince));
    }

    /// <summary>Every bus goes (the graphs forgotten, a reseed, a teleport).</summary>
    private void ClearBuses()
    {
        foreach (var b in _buses)
        {
            foreach (var u in b.Units) _byBody.Remove(u.GetInstanceId());
            b.Free();
        }
        _buses.Clear();
        _busLive.Clear();
        _busMaps.Clear();
        _busMapsOf = null;
    }
}
