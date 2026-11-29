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
    /// <summary>The line's id (<c>tpg-8</c>), its number as signs show it, its colours (<c>#RRGGBB</c>), as the data gives them.</summary>
    public string Id { get; init; } = "";
    public string Number { get; init; } = "";
    public string Colour { get; init; } = "";
    public string TextColour { get; init; } = "";
    /// <summary>Each trip's destination (its sign), in the timetable's trip order; empty: the last stop's name.</summary>
    public string[] Headsigns { get; init; } = [];
    /// <summary>Each stop's name and the side it serves (+1 right of the route, -1 left).</summary>
    public string[] StopNames { get; init; } = [];
    public int[] StopSides { get; init; } = [];
    /// <summary>Where the data matched the route badly (line metres; <c>Bridged</c>: across a gap in OSM's route, else off our roads): the debug view's red.</summary>
    public (double From, double To, bool Bridged)[] BadSpans { get; init; } = [];

    /// <summary>Where trip <paramref name="trip"/> goes: its headsign, else the last stop's name, else the line's number.</summary>
    public string Destination(int trip) =>
        trip >= 0 && trip < Headsigns.Length && Headsigns[trip].Length > 0 ? Headsigns[trip] : StopNames.Length > 0 ? StopNames[^1] : Number;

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
        /// <summary>When it was last put back on its schedule (clock s; NaN never): the debug label says so a while.</summary>
        public double SnappedAt = double.NaN;
        /// <summary>Off its piece of the line (its end, where the route leaves the graph): dropped, not finished (the trip may show again further on).</summary>
        public bool Left;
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
        /// <summary>How long it took (ms), and why it stopped short of the route's end (null: it did not).</summary>
        public double Ms;
        public string? Stopped;
        public Vector3 StoppedAt;
        /// <summary>Its bus ways (#2064: where the cars' graph does not follow the route), and their metres.</summary>
        public readonly List<LaneEdge> Ways = new();
        public float WayMetres;
        /// <summary>Which piece of its line (#2064: a line leaves the graph where its route runs on what cars may not, or past the graph).</summary>
        public int Piece;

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

    /// <summary>
    /// How far apart the route is read when it is mapped (m); how far a road may lie from it and still be it (a carriageway's
    /// line on the route's); how far, on average, a way on may stray from it and still follow it (a junction path cuts the
    /// corner the route's lines make at the junction's node, on its lane).
    /// </summary>
    private const float BusMapStep = 5f, BusMapNear = 7f, BusMapStray = 14f;

    /// <summary>The mapping under way (#2064: off the main thread, 1.1 s for a 12 km line on Geneva's 35 000 edges), for which graph and frame.</summary>
    private Task<List<BusMap>>? _busMapping;
    private LaneGraph? _busMappingOf;
    private int _busMappingEpoch;
    private IReadOnlyList<BusLine>? _busMappingLines;

    /// <summary>
    /// Before the cars step: the lines mapped onto each graph built (on the thread pool, the route read in this frame), the
    /// buses re-laid on the new maps where they were along their lines. A mapping finished for a graph or frame that has
    /// since gone is thrown away and done again.
    /// </summary>
    private void PrepareBuses()
    {
        if (_roads is null) return;
        if (_busMapping is { IsCompleted: true } done)
        {
            List<BusMap>? maps = null;
            try { maps = done.Result; }
            catch (Exception x) { GD.PushError($"[buses] mapping the lines failed: {x.GetBaseException()}"); }
            if (maps is not null && _busMappingOf == _roads && _busMappingEpoch == _origin.Epoch && ReferenceEquals(_busMappingLines, BusLines))
                InstallBusMaps(maps, _roads);
            _busMapping = null;
            // (a mapping that threw is not tried again on this graph)
            if (maps is null) (_busMapsOf, _busLinesMapped) = (_roads, BusLines);
        }
        if (_busMapping is not null || _busMapsOf == _roads && ReferenceEquals(_busLinesMapped, BusLines)) return;
        if (BusLines.Count == 0)
        {
            InstallBusMaps(new(), _roads);
            return;
        }
        // the routes in this frame, read every BusMapStep m (the frame is the main thread's)
        var routes = new List<(BusLine Line, int Index, List<Vector3> Pts, List<float> At)>();
        for (int i = 0; i < BusLines.Count; i++)
        {
            var line = BusLines[i];
            var pts = new List<Vector3>();
            var at = new List<float>();
            for (int k = 0; k + 1 < line.Route.Length; k++)
            {
                var a = _origin.ToWorld(line.Route[k]);
                var b = _origin.ToWorld(line.Route[k + 1]);
                double da = line.RouteAt[k], db = line.RouteAt[k + 1];
                int n = Math.Max(1, (int)Math.Ceiling((db - da) / BusMapStep));
                for (int j = 0; j < n; j++) { pts.Add(a.Lerp(b, j / (float)n)); at.Add((float)(da + (db - da) * j / n)); }
            }
            pts.Add(_origin.ToWorld(line.Route[^1]));
            at.Add((float)line.RouteAt[^1]);
            routes.Add((line, i, pts, at));
        }
        var roads = _roads;
        (_busMappingOf, _busMappingEpoch, _busMappingLines) = (roads, _origin.Epoch, BusLines);
        _busMapping = Task.Run(() => MapBusLines(roads, routes));
    }

    /// <summary>The maps in use from now on: the live buses re-laid on them where they were along their lines.</summary>
    private void InstallBusMaps(List<BusMap> maps, LaneGraph roads)
    {
        var where = new List<(Vehicle Bus, double Line)>();
        foreach (var b in _buses) where.Add((b, b.Bus!.Map.LineOf(BusLaneFront(b))));
        _busMaps.Clear();
        _busMaps.AddRange(maps);
        _busMapsOf = roads;
        _busLinesMapped = BusLines;
        foreach (var m in maps)
            GD.Print($"[buses] mapped {m.Line.Name} piece {m.Piece} in {m.Ms:F0} ms: {m.TableLine.FirstOrDefault():F0}-{m.TableLine.LastOrDefault():F0} m of {m.Line.RouteAt[^1]:F0}, "
                + $"{m.Legs.Count} legs, {m.Ways.Count} bus ways ({m.WayMetres:F0} m), {m.StopLane.Count(s => !float.IsNaN(s))}/{m.StopLane.Length} stops{(m.Stopped is { } why ? $"; stopped {why} (LV95 {_origin.ToLv95(m.StoppedAt).E:F0},{_origin.ToLv95(m.StoppedAt).N:F0})" : "")}");
        foreach (var (b, line) in where)
        {
            var ride = b.Bus!;
            if (PieceAt(ride.Map.Line, line) is not { } map || !LayBus(b, map, line)) ride.Left = true;
        }
    }

    /// <summary>Every line onto <paramref name="roads"/> (on the thread pool: reads the graph, writes nothing of the traffic's).</summary>
    private static List<BusMap> MapBusLines(LaneGraph roads, List<(BusLine Line, int Index, List<Vector3> Pts, List<float> At)> routes)
    {
        // the graph's road points on a 20 m grid (paths left out: a bus starts on a road)
        var grid = new Dictionary<long, List<(LaneEdge Edge, float Arc)>>();
        foreach (var e in roads.Edges)
        {
            if (e.Path is not null || e.Connector) continue;
            for (int k = 0; k < e.Points.Length; k++)
            {
                long c = BusCell(e.Points[k], 0, 0);
                if (!grid.TryGetValue(c, out var list)) grid[c] = list = new();
                list.Add((e, e.Cumulative[k]));
            }
        }
        var maps = new List<BusMap>();
        foreach (var (line, index, pts, at) in routes)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            // in pieces: where the route leaves the graph (a bus-only street, a gap, the graph's edge), the next piece starts where it
            // comes back on a road
            int searchFrom = 0;
            for (int piece = 0; piece < 32 && searchFrom < pts.Count - 1; piece++)
            {
                if (MapBusLine(roads, grid, line, index, pts, at, searchFrom, out int stoppedAt) is { } map)
                {
                    map.Piece = piece;
                    map.Ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    maps.Add(map);
                }
                if (stoppedAt < 0) break;
                // on 40 m past where it stopped (off the junction it could not get through), never back over a piece
                float past = (maps.Count > 0 && ReferenceEquals(maps[^1].Line, line) ? maps[^1].TableLine[^1] : at[stoppedAt]) + 40f;
                int next = Math.Max(stoppedAt, searchFrom) + 1;
                while (next < at.Count - 1 && at[next] < past) next++;
                searchFrom = next;
            }
        }
        return maps;
    }

    private static long BusCell(Vector3 p, int dx, int dz) =>
        ((long)(Mathf.FloorToInt(p.X / 20f) + dx) << 32) ^ (uint)(Mathf.FloorToInt(p.Z / 20f) + dz);

    /// <summary>
    /// One piece of a line on the graph, from the first point at or past <paramref name="searchFrom"/> on a road its way to where it
    /// leaves the graph: <paramref name="stoppedAt"/> the route point there (-1: it reached the route's end, or found no road).
    /// </summary>
    private static BusMap? MapBusLine(LaneGraph roads, Dictionary<long, List<(LaneEdge Edge, float Arc)>> grid, BusLine line, int index,
        List<Vector3> pts, List<float> at, int searchFrom, out int stoppedAt)
    {
        stoppedAt = -1;
        // the start: the first point of the route on a road running its way
        (LaneEdge Edge, bool Forward, float Arc)? start = null;
        int from = 0;
        for (int i = searchFrom; i + 1 < pts.Count && start is null; i++)
        {
            var dir = MathX.Flat(pts[i + 1] - pts[i]).Normalized();
            float best = BusMapNear;
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (!grid.TryGetValue(BusCell(pts[i], dx, dz), out var list)) continue;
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
        int cursor = from;
        AddLegToTable(map, behind.Leg, pts, at, ref cursor);

        // on, leg by leg: of the ways on, the one that follows the route
        var leg = behind.Legs[^1];
        var options = new List<(LaneEdge Edge, bool Forward)>();
        for (int guard = 0; guard < 20000; guard++)
        {
            if (map.TableLine.Count > 0 && map.TableLine[^1] >= at[^1] - 1f) break;
            BusOnward(roads, leg, options);
            (LaneEdge, bool)? pick = null;
            float least = BusMapStray, closest = float.MaxValue;
            foreach (var o in options)
            {
                float score = Follows(o, pts, at, cursor);
                closest = Mathf.Min(closest, score);
                if (score < least) (least, pick) = (score, o);
            }
            if (pick is { } next)
            {
                map.Legs.Add(next);
                map.LegStart.Add(lane);
                lane += next.Item1.Length;
                AddLegToTable(map, map.Legs.Count - 1, pts, at, ref cursor);
                leg = next;
                continue;
            }
            // none follows it here (a bus-only street, a lane against a one-way, a junction the cars cross otherwise): a bus way
            // along the route itself to where a road takes it up again
            float lineAt = map.TableLine.Count > 0 ? map.TableLine[^1] : at[cursor];
            var end = leg.Forward ? leg.Edge.Points[^1] : leg.Edge.Points[0];
            if (Rejoin(grid, pts, at, cursor, lineAt, end) is not var (onto, ontoAlong, ontoSeg))
            {
                map.StoppedAt = end;
                map.Stopped = $"at {lineAt:F0} m along: {options.Count} ways on, the closest {(closest == float.MaxValue ? "going back" : $"{closest:F1} m off")}, "
                    + $"no road takes the route up again within {BusWayMost:F0} m";
                stoppedAt = cursor;
                break;
            }
            var way = BusWay(end, onto, pts, at, lineAt, ontoAlong);
            map.Ways.Add(way);
            map.WayMetres += way.Length;
            foreach (var l in new[] { (way, true), onto })
            {
                map.Legs.Add(l);
                map.LegStart.Add(lane);
                lane += l.Item1.Length;
                AddLegToTable(map, map.Legs.Count - 1, pts, at, ref cursor);
            }
            cursor = Math.Max(cursor, ontoSeg);
            leg = onto;
        }
        if (map.TableLine.Count < 2) { stoppedAt = Math.Max(stoppedAt, from); return null; }
        var stops = line.Timetable.StopAt;
        map.StopLane = new float[stops.Length];
        for (int s = 0; s < stops.Length; s++) map.StopLane[s] = map.LaneOf(stops[s]);
        return map;
    }

    /// <summary>A bus way runs at most this far along the route before a road takes it up again (m); else the line's piece ends.</summary>
    private const float BusWayMost = 2000f;

    /// <summary>
    /// The road that takes the route up again past <paramref name="lineAt"/> line metres: the first route point from there on with a
    /// road on it running its way (within <see cref="BusMapNear"/> m, not a junction path) whose start, the way it is driven, lies on
    /// the route ahead (a bus way can end there). The leg, the line metres of its start, the route segment there; null within
    /// <see cref="BusWayMost"/> m.
    /// </summary>
    private static ((LaneEdge Edge, bool Forward) Leg, float Along, int Seg)? Rejoin(Dictionary<long, List<(LaneEdge Edge, float Arc)>> grid,
        List<Vector3> pts, List<float> at, int cursor, float lineAt, Vector3 from)
    {
        int i = cursor;
        while (i < pts.Count - 1 && at[i] < lineAt + 4f) i++;
        for (; i + 1 < pts.Count && at[i] < lineAt + BusWayMost; i++)
        {
            var dir = MathX.Flat(pts[i + 1] - pts[i]).Normalized();
            ((LaneEdge, bool) Leg, float Along, int Seg)? best = null;
            float nearest = BusMapNear;
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (!grid.TryGetValue(BusCell(pts[i], dx, dz), out var list)) continue;
                    foreach (var (e, arc) in list)
                    {
                        var (p, t) = e.Sample(arc);
                        float d = MathX.Flat(p - pts[i]).Length();
                        if (d >= nearest || Mathf.Abs(p.Y - pts[i].Y) > 6f) continue;
                        float align = t.Dot(dir);
                        bool fwd = align > 0f;
                        if (Mathf.Abs(align) < 0.8f || e.OneWay == 1 && !fwd || e.OneWay == -1 && fwd) continue;
                        // its start (as driven) on the route ahead of where the bus way begins
                        var startAt = fwd ? e.Points[0] : e.Points[^1];
                        var (sd, sAlong, sSeg) = Project(startAt, pts, at, cursor, BusWayMost + 200f);
                        if (sd > BusMapNear || sAlong < lineAt + 1f || MathX.Flat(startAt - from).Length() < 0.5f) continue;
                        (nearest, best) = (d, ((e, fwd), sAlong, sSeg));
                    }
                }
            if (best is { } found) return found;
        }
        return null;
    }

    /// <summary>
    /// A bus way (#2064): a lane edge of the line's own along its route from <paramref name="from"/> (the end of the road it leaves)
    /// to the start of <paramref name="onto"/>, through the route's points between (the bus streets cars may not take, a turn
    /// the cars' graph makes otherwise). One-way, a town road's width; cars do not know it (they see the bus on it).
    /// </summary>
    private static LaneEdge BusWay(Vector3 from, (LaneEdge Edge, bool Forward) onto, List<Vector3> pts, List<float> at, float fromAlong, float toAlong)
    {
        var to = onto.Forward ? onto.Edge.Points[0] : onto.Edge.Points[^1];
        var points = new List<Vector3> { from };
        for (int i = 0; i < pts.Count; i++)
            if (at[i] > fromAlong + 3f && at[i] < toAlong - 3f) points.Add(pts[i]);
        points.Add(to);
        var cumulative = new float[points.Count];
        for (int i = 1; i < points.Count; i++) cumulative[i] = cumulative[i - 1] + (points[i] - points[i - 1]).Length();
        if (cumulative[^1] < 0.1f) cumulative[^1] = 0.1f;   // (a join on the spot: still an edge of some length)
        return new LaneEdge
        {
            Points = points.ToArray(), Cumulative = cumulative, Class = Terrain.Format.RoadClass.Road, Kind = MoverKind.Car,
            Width = 6f, OneWay = 1, LanesFwd = 1, LanesBwd = 0,
        };
    }

    /// <summary>Where a car may go on from <paramref name="leg"/> (as <see cref="Onward"/>, without the traffic's graph field), into <paramref name="into"/>.</summary>
    private static void BusOnward(LaneGraph roads, (LaneEdge Edge, bool Forward) leg, List<(LaneEdge Edge, bool Forward)> into)
    {
        into.Clear();
        long key = leg.Forward ? leg.Edge.KeyEnd : leg.Edge.KeyStart;
        bool anyPath = false, anyRoad = false;
        foreach (var o in roads.Leaving(key))
        {
            if (o.Edge == leg.Edge) continue;
            into.Add(o);
            if (o.Edge.Path is not null) anyPath = true; else anyRoad = true;
        }
        // a path ends on a road; a road arriving where paths start takes one of them
        if (leg.Edge.Path is not null && anyRoad) into.RemoveAll(o => o.Edge.Path is not null);
        else if (leg.Edge.Path is null && anyPath) into.RemoveAll(o => o.Edge.Path is null);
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
            if (dist > BusMapStray) continue;
            cursor = seg;
            float laneAt = start + arc;
            if (map.TableLine.Count > 0 && (along <= map.TableLine[^1] || laneAt <= map.TableLane[^1])) continue;
            map.TableLane.Add(laneAt);
            map.TableLine.Add(along);
        }
    }

    /// <summary>
    /// How closely <paramref name="o"/> follows the route from <paramref name="cursor"/> on: its mean distance from it over its first
    /// 40 m, a junction path over all of it (+∞ where it goes back along the route).
    /// </summary>
    private static float Follows((LaneEdge Edge, bool Forward) o, List<Vector3> pts, List<float> at, int cursor)
    {
        var e = o.Edge;
        float reach = e.Path is not null ? e.Length : Mathf.Min(e.Length, 40f), sum = 0f;
        int n = 0, c = cursor;
        float last = at[cursor] - 4f;
        for (float s = Mathf.Min(2f, reach); s <= reach + 1e-3f; s += 3f)
        {
            var (p, _) = e.Sample(o.Forward ? s : e.Length - s);
            var (dist, along, seg) = Project(p, pts, at, c);
            if (along < last - 2f) return float.MaxValue;
            (last, c) = (Mathf.Max(last, along), seg);
            sum += dist;
            n++;
        }
        return n == 0 ? float.MaxValue : sum / n;
    }

    /// <summary>The nearest point of the route to <paramref name="p"/> over its next 200 m from segment <paramref name="from"/>: flat distance, line metres, segment.</summary>
    private static (float Dist, float Along, int Seg) Project(Vector3 p, List<Vector3> pts, List<float> at, int from, float ahead = 200f)
    {
        float best = float.MaxValue, along = at[Math.Min(from, at.Count - 1)];
        int seg = from;
        for (int i = Math.Max(0, from - 2); i + 1 < pts.Count && at[i] < at[from] + ahead; i++)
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
            if (!ride.Done && !ride.Left && far < BusDespawn && b.Stuck < 30f)
            {
                BusCatchUp(b, ride, now, focus);
                continue;
            }
            if (ride.Done) _busDone[ride.Key] = now;
            if (b.Stuck >= 30f) BusesStuck++;
            if (BusesDropped < 20)
                GD.Print($"[buses] dropped {ride.Map.Line.Name} trip {ride.Key}: {(ride.Done ? "done" : ride.Left ? "off its piece" : b.Stuck >= 30f ? "stuck" : "far")} at {ride.Map.LineOf(BusLaneFront(b)):F0} m along, next stop {ride.Next}, {far:F0} m from the view");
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
                // its service by the sky's hour at its start (#2064, the user's decision): none at night's end, every other trip at night
                if (!BusService.Runs(run.Trip, BusSkyHourAt(map.Line.Timetable.ArriveAt(run, 0)))) continue;
                long key = BusKey(map, run);
                if (_busLive.Contains(key) || _busDone.ContainsKey(key)) continue;
                SpawnBus(map, run, key, now, focus);
            }
        }
    }

    /// <summary>
    /// The sky's hour at a moment of the timetable's clock (<see cref="BusClock"/>, the simulation's): the world clock's, as every peer
    /// knows it; the sky's own hour where there is no world clock (offline before it starts). #2071's stops ask the same.
    /// </summary>
    public static double BusSkyHourAt(double clock) =>
        WorldClock.Active ? TimeCommand.HourOf(WorldClock.EnvAt(clock), WorldClock.HourShift) : WorldClock.CurrentHour;

    private static long BusKey(BusMap map, BusRun run) => ((long)map.Index << 48) ^ run.Key;

    /// <summary>The piece of <paramref name="line"/> holding <paramref name="along"/> line metres, or null.</summary>
    private BusMap? PieceAt(BusLine line, double along)
    {
        foreach (var m in _busMaps)
            if (ReferenceEquals(m.Line, line) && !float.IsNaN(m.LaneOf(along))) return m;
        return null;
    }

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
        // not in the last metres of a piece that ends short of the terminus: it would leave the line at once
        if (map.Stopped is not null && map.TableLane[^1] - front < 60f) return;
        var (spot, dir) = map.Legs[leg].Item1.Sample(map.Legs[leg].Item2 ? arc : map.Legs[leg].Item1.Length - arc);
        if (!map.Legs[leg].Item2) dir = -dir;
        float d = MathX.Flat(spot - focus).Length();
        if (d < BusSpawnMin || d > BusSpawnMax) return;
        foreach (var (pos, _) in _obstacles)
            if (MathX.Flat(pos - spot).Length() < BusSpawnMin) return;
        if (RoomFor(spot, dir, (float)place.Speed) is not { } speed) return;
        foreach (var o in _buses)
            if (MathX.Flat(o.Head - spot).Length() < 2f * TrafficBusMeshBuilder.Length) return;
        // one livery a line, both ways (its id's characters summed: the same on every peer)
        var (body, lamps) = TrafficBusMeshBuilder.Bus(map.Line.Id.Length > 0 ? map.Line.Id.Sum(c => c) : map.Index);
        var ride = new BusRide { Map = map, Run = run, Key = key };
        var v = new Vehicle(new Route(map.Legs[leg].Item1, map.Legs[leg].Item2, arc), BusTop, [0f], [Unit(body, lamps, BusDrawn)])
        {
            // the same lane choices on every client: its habit from its trip
            Habit = (uint)(key * 2654435761L), Reaction = 0.6f, UnitHalf = 3f, Extra = BusExtra, Bus = ride, Planned = map.Legs,
        };
        v.Trail = new Vector3[48];
        // its signs, once for the trip (#2064): the line's number and the trip's destination
        TrafficBusMeshBuilder.Signs(v.Units[0], map.Line.Number, map.Line.Destination(run.Trip));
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
            if (float.IsNaN(stopLane))
            {
                // a stop before this piece: passed
                if (tt.StopAt[n] < map.TableLine[0]) { ride.Next++; continue; }
                // past this piece's end: on to the end at its pace, and off the line there
                if (map.TableLane[^1] - front < 1f) { ride.Left = true; return 0f; }
                return (float)BusPacing.Pace(tt.StopAt[n] - map.LineOf(front), tt.ArriveAt(ride.Run, n) - now, limit);
            }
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
                NoteBusArrival(now - tt.ArriveAt(ride.Run, n));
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
        if (PieceAt(ride.Map.Line, place.Distance) is { } piece && LayBus(b, piece, place.Distance, place))
        {
            b.Speed = (float)place.Speed;
            BusSnaps++;
            NoteBusSnap(ride, now);
        }
        else ride.Left = true;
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

    /// <summary>The bus ways move with the origin (the graph's own edges move with it; these are the lines' own).</summary>
    private void ShiftBusWays(Core.OriginShift shift, int pass)
    {
        foreach (var m in _busMaps)
            foreach (var w in m.Ways) w.ShiftOnce(shift, pass);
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
        _busMapping = null;
    }
}
