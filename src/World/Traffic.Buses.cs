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
    /// <summary>What runs it (#2070): buses on the road graph (<see cref="Traffic.BusLines"/>), trams on the tram graph (<see cref="Traffic.TramLines"/>), trains on the rail graph (#76, <see cref="Traffic.TrainLines"/>).</summary>
    public Terrain.Format.TransitMode Mode { get; init; } = Terrain.Format.TransitMode.Bus;
    /// <summary>A trolleybus line (#1107's <c>route=trolleybus</c>): its buses are #2071's articulated trolleybuses, poles up.</summary>
    public bool Trolleybus { get; init; }
    public string Number { get; init; } = "";
    /// <summary>
    /// The detailed model's livery (<see cref="Avatar.Transit.TransitBuses.Liveries"/>): 0 TPG's on a Swiss line, 1 the catalog
    /// operator's plain one on a line abroad (#2229: London Transit's buses, no foreign operator's look or logo).
    /// </summary>
    public int Livery { get; init; }
    public string Colour { get; init; } = "";
    public string TextColour { get; init; } = "";
    /// <summary>Each trip's destination (its sign), in the timetable's trip order; empty: the last stop's name.</summary>
    public string[] Headsigns { get; init; } = [];
    /// <summary>Each stop's name and the side it serves (+1 right of the route, -1 left).</summary>
    public string[] StopNames { get; init; } = [];
    public int[] StopSides { get; init; } = [];
    /// <summary>
    /// A train line's stops (#76 T2): each one's station (the ATLAS number, <c>RSTN</c>'s; 0 none), track (<c>"3"</c>; empty none)
    /// and the timetable's platform point (GTFS's), which the line is mapped by; empty on a bus or tram line.
    /// </summary>
    public int[] StopStations { get; init; } = [];
    public string[] StopTracks { get; init; } = [];
    public GlobalPos[] StopPoints { get; init; } = [];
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

    /// <summary>The old blocky bus's front is this far ahead of its middle (m); #2071's models have their own (<see cref="BusRide.Front"/>).</summary>
    private const float BusFront = TrafficBusMeshBuilder.Length * 0.5f;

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

    /// <summary>#2251: at most this many of a line set's vehicles spawned in one of its once-a-second passes (each builds a model and its signs).</summary>
    private const int LineSpawnsPerTick = 4;

    /// <summary>
    /// One mode's timetabled lines as the traffic runs them (#2064 the buses on the road graph, #2070 the trams on the tram graph):
    /// the lines mapped onto the graph in use, the mapping under way, the vehicles running trips, the trips live and done, and the
    /// counts the probes read. Everything else (the timetable, the pacing, the spawning out of sight, the snap, the drop) is the
    /// same code for both.
    /// </summary>
    private sealed class LineSet
    {
        public required bool Tram;
        /// <summary>Trains on the rail graph (#76 T2).</summary>
        public bool Train;
        public readonly List<Vehicle> Vehicles = new();
        public readonly List<BusMap> Maps = new();
        public LaneGraph? MapsOf;
        public IReadOnlyList<BusLine>? LinesMapped;
        /// <summary>The mapping under way (off the main thread), for which graph, frame and lines.</summary>
        public Task<List<BusMap>>? Mapping;
        public LaneGraph? MappingOf;
        public int MappingEpoch;
        public IReadOnlyList<BusLine>? MappingLines;
        public readonly HashSet<long> Live = new();
        /// <summary>AI trains dropped because a driver took their trip (#76 T3).</summary>
        public int TakenAway;
        public readonly Dictionary<long, double> Done = new();
        public double SpawnAt;
        public int Spawned, Dropped, Stuck, Snaps;
        public string Word => Train ? "trains" : Tram ? "trams" : "buses";
    }

    private readonly LineSet _busSet = new() { Tram = false }, _tramSet = new() { Tram = true };
    private List<Vehicle> _buses => _busSet.Vehicles;
    private List<BusMap> _busMaps => _busSet.Maps;
    private readonly List<BusRun> _busRuns = new();

    public int BusCount => _buses.Count;

    /// <summary>
    /// A bus as the server sends it (#2062 P6): as a car (<see cref="NetCar"/>: its head is its first section's middle), and its line
    /// (an index into <see cref="BusLines"/>, the same file on every peer), its trip (its destination), whether a trolleybus, its
    /// doors (open while it stands at a stop), its whole length.
    /// </summary>
    public readonly record struct NetBus(NetCar Car, int Line, int Trip, bool Trolleybus, bool Doors, float Length);

    /// <summary>Bus <paramref name="i"/> of <see cref="BusCount"/>, as the server sends it.</summary>
    public NetBus BusAt(int i)
    {
        var b = _buses[i];
        var ride = b.Bus!;
        int line = -1;
        for (int k = 0; k < BusLines.Count; k++)
            if (ReferenceEquals(BusLines[k], ride.Map.Line)) { line = k; break; }
        return new NetBus(NetOf(b), line, ride.Run.Trip, ride.Map.Line.Trolleybus, ride.ServiceDoors ?? !double.IsNaN(ride.StandSince), ride.Front + ride.Tail);
    }

    /// <summary><see cref="CarPath"/> for bus <paramref name="i"/>.</summary>
    public float BusPath(int i, float behind, float ahead, float step, List<Vector3> into, out int head) => PathOf(_buses[i], behind, ahead, step, into, out head, CarLine);

    /// <summary>
    /// The server's timetabled buses are drawn from what it sends (#2062 P6): this client runs none of its own (and drops those it
    /// had). Its trams stay its own until P4.
    /// </summary>
    public bool BusesFromServer
    {
        get => _busesFromServer;
        set
        {
            _busesFromServer = value;
            if (!value) return;
            foreach (var b in _buses)
            {
                foreach (var u in b.Units) _byBody.Remove(u.GetInstanceId());
                b.Free();
            }
            _buses.Clear();
            _busSet.Live.Clear();
        }
    }
    private bool _busesFromServer;

    /// <summary>How far <paramref name="p"/> is from what the traffic lives round (flat m): the nearest of its foci on a server (#2062), else the view.</summary>
    private float FromFoci(Vector3 p, Vector3 focus)
    {
        if (Foci == null || _foci.Count == 0) return MathX.Flat(p - focus).Length();
        float best = float.MaxValue;
        foreach (var f in _foci) best = Mathf.Min(best, MathX.Flat(p - f).Length());
        return best;
    }

    /// <summary>What a timetabled bus or tram keeps (#2064, #2070): its line, its trip, the next stop it serves, how long it has stood there.</summary>
    private sealed class BusRide
    {
        /// <summary>A tram on the tram graph (#2070), not a bus: its front is its route's head, its sections laid behind.</summary>
        public bool Tram;
        /// <summary>A train on the rail graph (#76 T2): its front is its route's head, its consist laid behind.</summary>
        public bool Train;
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
        /// <summary>A bus's front past its route's head and its tail behind it (m): the head is its first section's middle (#2071).</summary>
        public float Front = BusFront, Tail = BusFront;
        /// <summary>A trolleybus's poles are up (#1107: on the wire; down off it, on its battery).</summary>
        public bool PolesUp;
        /// <summary>The edge it last chose its poles on (#1107: they change only where its edge does).</summary>
        public LaneEdge? PolesOn;
        /// <summary>Its doors as the boarding service sets them (#2105 B1b); null where no service runs them: open while it stands.</summary>
        public bool? ServiceDoors;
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
        /// <summary>A train line's (#76 T3): how far each stop's platform runs on past its board (m; NaN unmapped): past it, a stop overrun.</summary>
        public float[] PlatformBeyond = [];
        /// <summary>How long it took (ms), and why it stopped short of the route's end (null: it did not).</summary>
        public double Ms;
        public string? Stopped;
        public Vector3 StoppedAt;
        /// <summary>Its bus ways (#2064: where the cars' graph does not follow the route), and their metres.</summary>
        public readonly List<LaneEdge> Ways = new();
        public float WayMetres;
        /// <summary>Which piece of its line (#2064: a line leaves the graph where its route runs on what cars may not, or past the graph).</summary>
        public int Piece;
        /// <summary>
        /// #1107: the metres of its legs in a bus lane or on a bus path; under a trolley wire, and off one (roads only: a junction's
        /// path without a wire record keeps the poles as they were).
        /// </summary>
        public float BusLaneMetres, Wired, Unwired;

        /// <summary>
        /// Whether its trolleybuses lower their poles off the wire (#1107, the runtime's "only under wire"): only where the piece has
        /// some wire at all (a piece the data gives no wire keeps them up: its tiles carry no wire tag, not a line off the wire).
        /// </summary>
        public bool PolesFollowWire => Line.Trolleybus && Wired > 0f;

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

    /// <summary>
    /// Before the cars step: the bus lines mapped onto each road graph built, the tram lines onto each tram graph (#2070), on the
    /// thread pool (#2064: 1.1 s for a 12 km line on Geneva's 35 000 edges), the route read in this frame; the vehicles re-laid on
    /// the new maps where they were along their lines. A mapping finished for a graph or frame that has since gone is thrown away
    /// and done again.
    /// </summary>
    private void PrepareBuses()
    {
        PrepareLines(_busSet, _roads, BusLines);
        PrepareLines(_tramSet, _tramLines, TramLines);
        PrepareLines(_trainSet, _rails, TrainLines);
    }

    private void PrepareLines(LineSet set, LaneGraph? graph, IReadOnlyList<BusLine> lines)
    {
        if (graph is null) return;
        if (set.Mapping is { IsCompleted: true } done)
        {
            List<BusMap>? maps = null;
            try { maps = done.Result; }
            catch (Exception x) { GD.PushError($"[{set.Word}] mapping the lines failed: {x.GetBaseException()}"); }
            if (maps is not null && set.MappingOf == graph && set.MappingEpoch == _origin.Epoch && ReferenceEquals(set.MappingLines, lines))
            {
                BusMemoryCheck.Note($"{set.Word} mapping done, {maps.Count} maps, before install");
                InstallBusMaps(set, maps, graph, lines);
                BusMemoryCheck.Note($"{set.Word} maps installed");
            }
            set.Mapping = null;
            // (a mapping that threw is not tried again on this graph)
            if (maps is null) (set.MapsOf, set.LinesMapped) = (graph, lines);
        }
        if (set.Mapping is not null || set.MapsOf == graph && ReferenceEquals(set.LinesMapped, lines)) return;
        if (lines.Count == 0)
        {
            InstallBusMaps(set, new(), graph, lines);
            return;
        }
        // the routes in this frame, read every BusMapStep m (the frame is the main thread's)
        var routes = new List<(BusLine Line, int Index, List<Vector3> Pts, List<float> At)>();
        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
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
        bool tram = set.Tram;
        (set.MappingOf, set.MappingEpoch, set.MappingLines) = (graph, _origin.Epoch, lines);
        if (set.Train)
        {
            // a train line is mapped by its stops' platforms (#76 T2): their timetable points in this frame too
            var stops = lines.Select(l => l.StopPoints.Select(p => _origin.ToWorld(p)).ToArray()).ToList();
            set.Mapping = Task.Run(() => MapTrainLines(graph, routes, stops));
        }
        else set.Mapping = Task.Run(() => MapBusLines(graph, routes, tram));
    }

    /// <summary>The maps in use from now on: the live vehicles re-laid on them where they were along their lines.</summary>
    private void InstallBusMaps(LineSet set, List<BusMap> maps, LaneGraph graph, IReadOnlyList<BusLine> lines)
    {
        var where = new List<(Vehicle Bus, double Line)>();
        foreach (var b in set.Vehicles) where.Add((b, b.Bus!.Map.LineOf(BusLaneFront(b))));
        set.Maps.Clear();
        set.Maps.AddRange(maps);
        set.MapsOf = graph;
        set.LinesMapped = lines;
        if (set.Tram) NoteTramLineEdges(maps);
        if (set.Train) NoteTrainLineEdges(maps);
        foreach (var m in maps)
            GD.Print($"[{set.Word}] mapped {m.Line.Name} piece {m.Piece} in {m.Ms:F0} ms: {m.TableLine.FirstOrDefault():F0}-{m.TableLine.LastOrDefault():F0} m of {m.Line.RouteAt[^1]:F0}, "
                + $"{m.Legs.Count} legs, {m.Ways.Count} {(set.Tram ? "tram" : "bus")} ways ({m.WayMetres:F0} m), {m.StopLane.Count(s => !float.IsNaN(s))}/{m.StopLane.Length} stops"
                + (set.Tram || set.Train ? "" : $", {m.BusLaneMetres:F0} m in bus lanes{(m.Line.Trolleybus ? m.Wired > 0f ? $", {m.Wired:F0} m under the wire, {m.Unwired:F0} m off it (poles down there)" : ", no wire data (poles up all along)" : "")}")
                + $"{(m.Stopped is { } why ? $"; stopped {why} (LV95 {_origin.ToLv95(m.StoppedAt).E:F0},{_origin.ToLv95(m.StoppedAt).N:F0})" : "")}");
        if (!set.Tram && !set.Train && RecordBusLanes) AuditBusLanes(maps, graph);
        foreach (var (b, line) in where)
        {
            var ride = b.Bus!;
            // (one standing at its stop stays there, its dwell kept: re-laid, it would count the stop as passed, #2070)
            var (next, since) = (ride.Next, ride.StandSince);
            if (PieceAt(set, ride.Map.Line, line) is not { } map || !LayBus(b, map, line)) ride.Left = true;
            else if (!double.IsNaN(since)) (ride.Next, ride.StandSince) = (next, since);
        }
    }

    /// <summary>
    /// Every line onto <paramref name="roads"/> (on the thread pool: reads the graph, writes nothing of the traffic's); a tram
    /// line (<paramref name="tram"/>, #2070) onto the tram graph, taking only the ways on that carry straight on (a tram cannot take
    /// a set of points backwards).
    /// </summary>
    private static List<BusMap> MapBusLines(LaneGraph roads, List<(BusLine Line, int Index, List<Vector3> Pts, List<float> At)> routes, bool tram = false)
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
                if (MapBusLine(roads, grid, line, index, pts, at, searchFrom, tram, out int stoppedAt) is { } map)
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
        List<Vector3> pts, List<float> at, int searchFrom, bool tram, out int stoppedAt)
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
                        if (Mathf.Abs(align) < 0.8f || !MayDrive(e, fwd, tram)) continue;
                        best = d;
                        start = (e, fwd, fwd ? arc : e.Length - arc);
                        from = i;
                    }
                }
        }
        if (start is not var (startEdge, startFwd, startArc)) return null;

        var map = new BusMap { Line = line, Index = index };
        // a leg or two behind the start (a bus at the first stop has its body behind its front; a tram's 45 m)
        var behind = new Route(startEdge, startFwd, startArc);
        BackFill(roads, behind, tram ? 60f : 30f);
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
        // (#2251) where the map last got on along the route: its table's length, its legs and ways then, the lane metres there
        int tableAtProgress = map.TableLine.Count, legsAtProgress = map.Legs.Count, waysAtProgress = 0;
        float laneAtProgress = lane, wayMetresAtProgress = 0f;
        for (int guard = 0; guard < 20000; guard++)
        {
            if (map.TableLine.Count > 0 && map.TableLine[^1] >= at[^1] - 1f) break;
            if (map.TableLine.Count > tableAtProgress)
                (tableAtProgress, legsAtProgress, waysAtProgress, laneAtProgress, wayMetresAtProgress)
                    = (map.TableLine.Count, map.Legs.Count, map.Ways.Count, lane, map.WayMetres);
            else if (lane - laneAtProgress > BusCircleMost)
            {
                // ways that each follow the route a little but never on along it (a loop of streets round a campus beside the
                // route's own loop: 20,000 legs and 2 s a line in London): the piece ends where it last got on, as at a gap
                var back = leg.Forward ? leg.Edge.Points[^1] : leg.Edge.Points[0];
                map.Legs.RemoveRange(legsAtProgress, map.Legs.Count - legsAtProgress);
                map.LegStart.RemoveRange(legsAtProgress, map.LegStart.Count - legsAtProgress);
                map.Ways.RemoveRange(waysAtProgress, map.Ways.Count - waysAtProgress);
                map.WayMetres = wayMetresAtProgress;
                map.StoppedAt = back;
                map.Stopped = $"at {map.TableLine[^1]:F0} m along: {lane - laneAtProgress:F0} m of roads that never got on along the route";
                stoppedAt = cursor;
                break;
            }
            BusOnward(roads, leg, options, tram);
            (LaneEdge, bool)? pick = null, busPick = null;
            float least = BusMapStray, closest = float.MaxValue, busLeast = BusMapStray;
            foreach (var o in options)
            {
                float score = Follows(o, pts, at, cursor);
                closest = Mathf.Min(closest, score);
                if (score >= BusMapStray) continue;
                if (!tram && o.Edge.BusOnly && o.Edge.Path is not null)
                {
                    // (a bus lane's path alone: the arm is no car approach, J24)
                    if (score < busLeast) (busLeast, busPick) = (score, o);
                    continue;
                }
                // (#1107) a trolleybus's way under the wire before one without, where both follow the route
                if (!tram && line.Trolleybus && o.Edge.TrolleyWire) score -= TrolleyFirst;
                if (score < least) (least, pick) = (score, o);
            }
            // (#1107) the move the route makes, then the bus lane's path for it where the bus lane has one (its lane a lane or two
            // right of the route's line: the cars' path beside it lies nearer, and a bus lane's paths through and right are close)
            if (!tram && pick is ({ Path: { } carPath } carEdge, _))
                foreach (var o in options)
                    if (o.Edge.BusOnly && o.Edge.Path is { } busPath && busPath.Move == carPath.Move
                        && (o.Edge.KeyEnd == carEdge.KeyEnd || MathX.Flat(o.Edge.Points[^1] - carEdge.Points[^1]).Length() < BusPathExit))
                    {
                        pick = o;
                        break;
                    }
            pick ??= busPick;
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
            if (Rejoin(grid, pts, at, cursor, lineAt, end, tram) is not var (onto, ontoAlong, ontoSeg))
            {
                map.StoppedAt = end;
                map.Stopped = $"at {lineAt:F0} m along: {options.Count} ways on, the closest {(closest == float.MaxValue ? "going back" : $"{closest:F1} m off")}, "
                    + $"no road takes the route up again within {BusWayMost:F0} m";
                stoppedAt = cursor;
                break;
            }
            var way = BusWay(end, onto, pts, at, lineAt, ontoAlong, tram);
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
        // (#1107) what of it runs in a bus lane, under a trolley wire, off it (the bus ways are neither: no road's data there)
        foreach (var (e, fwd) in map.Legs)
        {
            if (map.Ways.Contains(e)) continue;
            if (e.Path is null && e.BusLane(fwd) is not null || e.Path is not null && e.BusOnly) map.BusLaneMetres += e.Length;
            if (e.TrolleyWire) map.Wired += e.Length;
            else if (e.Path is null) map.Unwired += e.Length;
        }
        var stops = line.Timetable.StopAt;
        map.StopLane = new float[stops.Length];
        for (int s = 0; s < stops.Length; s++) map.StopLane[s] = map.LaneOf(stops[s]);
        return map;
    }

    /// <summary>
    /// #1107: how much nearer the route a trolleybus's way under the wire counts (m); a bus lane's path takes the cars' path's place
    /// where it makes the same move to an exit ending within <see cref="BusPathExit"/> m of it.
    /// </summary>
    private const float TrolleyFirst = 1.5f, BusPathExit = 10f;

    /// <summary>Whether a line's vehicle may drive <paramref name="e"/> <paramref name="forward"/>: a tram the track's way, a bus the cars' or its bus lane's (#1107).</summary>
    private static bool MayDrive(LaneEdge e, bool forward, bool tram) =>
        tram ? !(e.OneWay == 1 && !forward || e.OneWay == -1 && forward) : e.BusMay(forward);

    /// <summary>A bus way runs at most this far along the route before a road takes it up again (m); else the line's piece ends.</summary>
    private const float BusWayMost = 2000f;

    /// <summary>
    /// #2251: a map that drives this far (m) without getting on along its route ends its piece where it last did. Every leg that
    /// follows the route adds to the table within its own length; a bus way is at most <see cref="BusWayMost"/>, and adds as it goes.
    /// </summary>
    private const float BusCircleMost = 1000f;

    /// <summary>
    /// The road that takes the route up again past <paramref name="lineAt"/> line metres: the first route point from there on with a
    /// road on it running its way (within <see cref="BusMapNear"/> m, not a junction path) whose start, the way it is driven, lies on
    /// the route ahead (a bus way can end there). The leg, the line metres of its start, the route segment there; null within
    /// <see cref="BusWayMost"/> m.
    /// </summary>
    private static ((LaneEdge Edge, bool Forward) Leg, float Along, int Seg)? Rejoin(Dictionary<long, List<(LaneEdge Edge, float Arc)>> grid,
        List<Vector3> pts, List<float> at, int cursor, float lineAt, Vector3 from, bool tram)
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
                        if (Mathf.Abs(align) < 0.8f || !MayDrive(e, fwd, tram)) continue;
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
    /// the cars' graph makes otherwise). One-way, a town road's width; cars do not know it (they see the bus on it). A tram way
    /// (<paramref name="tram"/>, #2070: where the tram graph does not follow the line's track, a switch it does not hold) is a
    /// street track's width: a tram takes it at its street speed.
    /// </summary>
    private static LaneEdge BusWay(Vector3 from, (LaneEdge Edge, bool Forward) onto, List<Vector3> pts, List<float> at, float fromAlong, float toAlong,
        bool tram = false)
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
            Points = points.ToArray(), Cumulative = cumulative, Class = Terrain.Format.RoadClass.Road, Kind = tram ? MoverKind.Tram : MoverKind.Car,
            Width = tram ? 3f : 6f, OneWay = 1, LanesFwd = 1, LanesBwd = 0,
        };
    }

    /// <summary>Where a car may go on from <paramref name="leg"/> (as <see cref="Onward"/>, without the traffic's graph field), into <paramref name="into"/>.</summary>
    private static void BusOnward(LaneGraph roads, (LaneEdge Edge, bool Forward) leg, List<(LaneEdge Edge, bool Forward)> into, bool tram = false)
    {
        into.Clear();
        long key = leg.Forward ? leg.Edge.KeyEnd : leg.Edge.KeyStart;
        bool anyPath = false, anyRoad = false;
        var (_, dir) = leg.Edge.Sample(leg.Forward ? leg.Edge.Length : 0f);
        if (!leg.Forward) dir = -dir;
        foreach (var o in roads.Leaving(key, bus: !tram))
        {
            if (o.Edge == leg.Edge) continue;
            // a tram (#2070): only the tracks that carry straight on (the trains' rule, NextTrack)
            if (tram && (o.Forward ? o.Edge.Sample(0f).Item2 : -o.Edge.Sample(o.Edge.Length).Item2).Dot(dir) <= 0.5f) continue;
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

    /// <summary>After the cars step: buses and timetabled trams (#2070) spawned where their trips run, put back on time, dropped.</summary>
    private void StepBuses(Vector3 focus)
    {
        if (!_busesFromServer && (_busSet.Maps.Count > 0 || _busSet.Vehicles.Count > 0)) StepLines(_busSet, focus);
        if (!_tramsFromServer && (_tramSet.Maps.Count > 0 || _tramSet.Vehicles.Count > 0)) StepLines(_tramSet, focus);
        if (_trainSet.Maps.Count > 0 || _trainSet.Vehicles.Count > 0) StepLines(_trainSet, focus);
    }

    private void StepLines(LineSet set, Vector3 focus)
    {
        double now = BusClock();
        var list = set.Vehicles;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            var b = list[i];
            var ride = b.Bus!;
            if (ride.Holding) b.Stuck = 0f;
            ride.Holding = false;
            BusDue(b, ride, now);
            float far = FromFoci(b.Head, focus);
            // a trip a driver took (#76 T3): its AI copy goes at once
            bool taken = set.Train && TakenByADriver(ride.Map, ride.Run);
            if (taken) set.TakenAway++;
            // a bus with riders aboard (#2105 B1b) is never dropped for being far or stuck: its riders are where it is
            bool boarded = BoardedBus(b);
            if (!ride.Done && !ride.Left && !taken && (boarded || far < (set.Train ? TimedTrainDespawn : BusDespawn) && b.Stuck < 30f))
            {
                if (!set.Tram && !set.Train) FollowWire(b, ride);
                BusCatchUp(b, ride, now, focus);
                continue;
            }
            if (ride.Done) set.Done[ride.Key] = now;
            if (b.Stuck >= 30f) set.Stuck++;
            if (set.Dropped < 20)
                GD.Print($"[{set.Word}] dropped {ride.Map.Line.Name} trip {ride.Key}: {(ride.Done ? "done" : ride.Left ? "off its piece" : taken ? "taken by a driver" : b.Stuck >= 30f ? "stuck" : "far")} at {ride.Map.LineOf(BusLaneFront(b)):F0} m along, next stop {ride.Next}, {far:F0} m from the view");
            set.Dropped++;
            set.Live.Remove(ride.Key);
            foreach (var u in b.Units) _byBody.Remove(u.GetInstanceId());
            b.Free();
            list.RemoveAt(i);
            if (set.Tram) _trams.Remove(b);
            if (set.Train) _trains.Remove(b);
        }
        if (now < set.SpawnAt) return;
        set.SpawnAt = now + 1.0;
        // trips long finished are forgotten
        if (set.Done.Count > 0)
            foreach (var key in set.Done.Where(kv => now - kv.Value > 7200).Select(kv => kv.Key).ToList()) set.Done.Remove(key);
        int before = list.Count;
        foreach (var map in set.Maps)
        {
            map.Line.Timetable.Running(now, _busRuns);
            foreach (var run in _busRuns)
            {
                if (list.Count >= BusMost) return;
                // (#2251) a few a second: London's first second put 40 buses' models and signs in one physics frame (1.4 s)
                if (list.Count - before >= LineSpawnsPerTick) return;
                // its service by the sky's hour at its start (#2064, the user's decision): none at night's end, every other trip at night
                if (!BusService.Runs(run.Trip, BusLocalHourAt(map.Line.Timetable.ArriveAt(run, 0), map.Line))) continue;
                long key = BusKey(map, run);
                if (set.Live.Contains(key) || set.Done.ContainsKey(key)) continue;
                if (set.Train && TakenByADriver(map, run)) continue;
                if (set.Train) SpawnTimedTrain(map, run, key, now, focus);
                else if (set.Tram) SpawnTimedTram(map, run, key, now, focus);
                else SpawnBus(map, run, key, now, focus);
            }
        }
    }

    // ---- bus lanes at runtime (#1107): what --buscheck counts --------------------------------------

    /// <summary>Count who drives the bus lanes (#1107, <c>--buscheck</c>; off in the game: nothing sampled).</summary>
    public bool RecordBusLanes { get; set; }

    /// <summary>
    /// #1107: buses' seconds on a road with a bus lane their way, and of those in it (within <see cref="InBusLane"/> of its centre);
    /// the bus paths and the cars' paths they took at junctions; their stops at red (and of those on a bus group), their red runs; the
    /// cars' seconds on a road with a bus lane and inside one (either way's: a contraflow lane too) where they should not be, and how
    /// often one went in; besides, their seconds inside one where the junction plan gives the space to cars (<see cref="PlanDropsBusLane"/>)
    /// and easing out of one (after a path, a piece changing width); a bus's seconds where the plan dropped its lane.
    /// </summary>
    public float BusOnLaneRoad, BusInLane, BusLaneDropped, CarOnBusLaneRoad, CarInBusLane, CarInDroppedLane, CarEasingOut;
    public int BusPathsTaken, BusCarPathsTaken, BusRedStops, BusGroupStops, BusRedRuns, CarBusLaneEntries;

    /// <summary>A bus's line this close to its lane's centre is in it; a car's this close is in it (its body over the lane's line, m).</summary>
    private const float InBusLane = 0.6f, CarInBusLaneReach = 1.0f;

    /// <summary>One step's sample of where <paramref name="car"/> drives against the bus lanes (<paramref name="offLine"/>: m off its usual line).</summary>
    private void BusLaneSample(Vehicle car, float offLine, float dt)
    {
        var (e, f) = (car.Route.Edge, car.Route.Forward);
        if (e.Path is not null || float.IsNaN(e.BusFwd) && float.IsNaN(e.BusBwd)) { car.InBusLane = false; return; }
        float at = Keep(car, e, f) + offLine;
        // the approach ahead whose lane record has no bus lane (the junction plan dropped it, or was built without): from where its
        // lanes start, they are the cars' and a bus's lane there is a car lane
        bool dropped = PlanDropsBusLane(car);
        if (car.Bus is { Tram: false })
        {
            if (e.BusLane(f) is not { } mine) return;
            if (dropped) { BusLaneDropped += dt; return; }
            BusOnLaneRoad += dt;
            if (Mathf.Abs(at - mine) < InBusLane) BusInLane += dt;
            return;
        }
        if (car.Bus is not null) return;
        CarOnBusLaneRoad += dt;
        bool inside = InsideBusLane(e, f, at);
        if (inside)
        {
            // where it is going: out of the lane (easing over after a junction's path left it on a kerb lane, a piece changing
            // width under it), into the lane on the junction plan's car lane, or into the lane itself (the only wrong case)
            bool easing = !InsideBusLane(e, f, Keep(car, e, f) + car.Pull + car.LaneWanted);
            if (easing) CarEasingOut += dt;
            else if (dropped) CarInDroppedLane += dt;
            else
            {
                CarInBusLane += dt;
                if (!car.InBusLane)
                {
                    CarBusLaneEntries++;
                    if (CarBusLaneEntries <= 10)
                    {
                        var (ce, cn) = _origin.ToLv95(car.Head);
                        GD.Print(FormattableString.Invariant($"[buses] a car in a bus lane at {ce:F0},{cn:F0}: line {at:F2} m, lane {car.Lane:F2}/{car.LaneWanted:F2}, strip {car.Strip}, idx {car.LaneIndex}, {e.Class} oneway {e.OneWay} {(f ? "f" : "b")}{(e.Transition is not null ? " trans" : "")}, width {e.Width:F1}, bus {e.BusFwd:F2}/{e.BusBwd:F2}, keep {Keep(car, e, f):F2}, to line {(car.ToLine < 1e6f ? car.ToLine.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) : "-")}, approach {(car.Approach is { } ap ? $"{ap.LaneCentre:F2}: " + string.Join(" ", ap.Lanes.Select(l => $"{l.Kind}@{l.Offset:F1}")) : "none")}"));
                    }
                }
            }
        }
        car.InBusLane = inside;
    }

    /// <summary>Whether a line <paramref name="line"/> m right of <paramref name="e"/>'s centreline (driven <paramref name="f"/>) lies in a bus lane: its way's, or the other way's (a contraflow lane).</summary>
    private static bool InsideBusLane(LaneEdge e, bool f, float line) =>
        e.BusLane(f) is { } same && Mathf.Abs(line - same) < CarInBusLaneReach || e.BusLane(!f) is { } other && Mathf.Abs(line + other) < CarInBusLaneReach;

    /// <summary>
    /// Whether the approach a vehicle reads has no bus lane in its lane record while it is within its lanes' reach (#1107: the
    /// junction plan dropped the bus lane there, or the tiles were planned without bus lanes): the lanes are the cars' there.
    /// </summary>
    private static bool PlanDropsBusLane(Vehicle car)
    {
        if (car.Approach is not { MultiLane: true } ap || car.ToLine > ap.Reach + 15f) return false;
        foreach (var l in ap.Lanes) if (l.Kind == Terrain.Format.ApproachLaneKind.Bus) return false;
        return true;
    }

    /// <summary>
    /// <c>--buscheck</c> (#1107): where the bus lanes are in the graph and what each line meets at its junctions: the graph's edges
    /// with a bus lane, bus paths, transitions with a <c>BusLane</c> strip; per line, every junction it crosses whose arriving leg has a
    /// bus lane its way, or whose arm has bus paths: the place, the leg's lane, its transition's bus strips, the bus paths leaving,
    /// the path taken.
    /// </summary>
    private void AuditBusLanes(List<BusMap> maps, LaneGraph graph)
    {
        int laneEdges = 0, transBus = 0;
        foreach (var e in graph.Edges)
        {
            if (e.Path is not null) continue;
            if (!float.IsNaN(e.BusFwd) || !float.IsNaN(e.BusBwd)) laneEdges++;
            if (e.Transition is { } t && t.Strips.Exists(x => x.Kind == Terrain.Format.StripKind.BusLane)) transBus++;
        }
        GD.Print($"[buses] audit: graph {laneEdges} road edges with a bus lane, {graph.BusPaths.Count} bus paths, {transBus} transitions with a bus strip, {graph.BusOnlyApproaches} bus-only approaches");
        foreach (var m in maps)
        {
            int printed = 0, withLane = 0, busTaken = 0, carTaken = 0, noBusPath = 0;
            for (int k = 1; k < m.Legs.Count; k++)
            {
                var (path, _) = m.Legs[k];
                if (path.Path is null) continue;
                var (arr, fwd) = m.Legs[k - 1];
                long key = fwd ? arr.KeyEnd : arr.KeyStart;
                int busPaths = 0;
                foreach (var o in graph.Leaving(key, bus: true)) if (o.Edge.BusOnly && o.Edge.Path is not null) busPaths++;
                bool lane = arr.BusLane(fwd) is not null;
                int strips = arr.Transition?.Strips.Count(x => x.Kind == Terrain.Format.StripKind.BusLane) ?? 0;
                if (!lane && busPaths == 0 && strips == 0) continue;
                withLane++;
                if (path.BusOnly) busTaken++; else carTaken++;
                if (busPaths == 0) noBusPath++;
                if (printed++ < 25)
                {
                    var at = _origin.ToLv95(path.Points[0]);
                    string arriving = lane ? arr.BusLane(fwd)!.Value.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) : "none";
                    string other = arr.BusLane(!fwd) is { } o2 ? o2.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) : "none";
                    GD.Print(FormattableString.Invariant($"[buses] audit {m.Line.Name}: junction at {at.E:F0},{at.N:F0}: arriving lane {arriving} (other way {other}), {(arr.Transition is null ? "street" : $"transition, {strips} bus strips")}, {busPaths} bus paths leaving, took {(path.BusOnly ? "the bus path" : "a car path")} {path.Path.Move}"));
                }
            }
            GD.Print($"[buses] audit {m.Line.Name} piece {m.Piece}: {withLane} junctions with a bus lane or bus paths on its arm: took the bus path at {busTaken}, a car path at {carTaken}; no bus path there at {noBusPath}");
        }
    }

    /// <summary>Whether <paramref name="leg"/> is one of a bus's line's legs near where it is (#1107: its map's, from its leg on).</summary>
    private static bool OnLine(Vehicle bus, (LaneEdge, bool) leg)
    {
        var ride = bus.Bus!;
        var legs = ride.Map.Legs;
        for (int k = Math.Max(0, ride.Leg - 1); k < legs.Count && k < ride.Leg + 16; k++)
            if (legs[k] == leg) return true;
        return false;
    }

    /// <summary>The bus nearest <paramref name="at"/> within <paramref name="within"/> m (#1107, the probe's picture): its head, way and whether it is in its bus lane.</summary>
    public (Vector3 Pos, Vector3 Dir, bool InLane)? BusNear(Vector3 at, float within)
    {
        (Vector3, Vector3, bool)? best = null;
        float bestD = within;
        foreach (var b in _buses)
        {
            float d = MathX.Flat(b.Head - at).Length();
            if (d >= bestD) continue;
            var (e, f) = (b.Route.Edge, b.Route.Forward);
            bool inLane = e.Path is { } && e.BusOnly || e.Path is null && e.BusLane(f) is not null;
            (bestD, best) = (d, (b.Head, b.Route.At(0).Dir, inLane));
        }
        return best;
    }

    /// <summary>
    /// A trolleybus off the wire lowers its poles and raises them under it again (#1107: the runtime's "only under wire": Swiss
    /// trolleybuses carry a traction battery for the stretches without), read where it changes edge; on a junction's path or a bus
    /// way (no wire record) they stay as they were. Nothing where its piece has no wire data (<see cref="BusMap.PolesFollowWire"/>).
    /// </summary>
    private void FollowWire(Vehicle b, BusRide ride)
    {
        var edge = b.Route.Edge;
        if (ReferenceEquals(edge, ride.PolesOn)) return;
        ride.PolesOn = edge;
        if (!ride.Map.PolesFollowWire || b.Model is not { } model || edge.Path is not null || ride.Map.Ways.Contains(edge)) return;
        if (edge.TrolleyWire == ride.PolesUp) return;
        ride.PolesUp = edge.TrolleyWire;
        model.SetPoles(ride.PolesUp);
        if (ride.PolesUp) PolesRaised++; else PolesLowered++;
    }

    /// <summary>How often a trolleybus lowered its poles off the wire and raised them again (#1107, <c>--buscheck</c>).</summary>
    public int PolesLowered, PolesRaised;

    /// <summary>
    /// The sky's hour at a moment of the timetable's clock (<see cref="BusClock"/>, the simulation's): the world clock's, as every peer
    /// knows it; the sky's own hour where there is no world clock (offline before it starts). #2071's stops ask the same.
    /// </summary>
    public static double BusSkyHourAt(double clock) =>
        WorldClock.Active ? TimeCommand.HourOf(WorldClock.EnvAt(clock), WorldClock.HourShift) : WorldClock.CurrentHour;

    /// <summary>
    /// The hour on the wall where <paramref name="line"/> runs at a moment of the timetable's clock (#2229): <see cref="BusSkyHourAt"/>
    /// in the zone of its first stop's rules profile (Toronto time for London's buses, #2216), on the server too, so a line's
    /// service day and night thinning follow its own city's hours. The same hour as before in Switzerland.
    /// </summary>
    public static double BusLocalHourAt(double clock, BusLine line)
    {
        double swiss = BusSkyHourAt(clock);
        if (line.Route.Length == 0) return swiss;
        var zone = LocalHours.ZoneAt(line.Route[0], DayNight.RealSun);
        return zone.IsSwiss ? swiss : zone.FromSwiss(swiss, SunPath.Today());
    }

    private static long BusKey(BusMap map, BusRun run) => ((long)map.Index << 48) ^ run.Key;

    /// <summary>The piece of <paramref name="line"/> holding <paramref name="along"/> line metres, or null.</summary>
    private static BusMap? PieceAt(LineSet set, BusLine line, double along)
    {
        foreach (var m in set.Maps)
            if (ReferenceEquals(m.Line, line) && !float.IsNaN(m.LaneOf(along))) return m;
        return null;
    }

    private LineSet SetOf(BusRide ride) => ride.Train ? _trainSet : ride.Tram ? _tramSet : _busSet;

    /// <summary>How far its front is past its route's head (m): a bus's half length (its route is at its middle); a tram's route head is its nose.</summary>
    private static float FrontPast(BusRide ride) => ride.Tram || ride.Train ? 0f : ride.Front;

    /// <summary>Its front's lane metres on its map.</summary>
    private float BusLaneFront(Vehicle b)
    {
        var ride = b.Bus!;
        float past = FrontPast(ride);
        var legs = ride.Map.Legs;
        var here = (b.Route.Edge, b.Route.Forward);
        int k = -1;
        for (int j = Math.Max(0, ride.Leg - 1); j < legs.Count && j < ride.Leg + 8; j++)
            if (legs[j] == here) { k = j; break; }
        // a path beside the planned one, to the same exit (lanes side by side)
        if (k < 0 && here.Edge.Path is not null)
            for (int j = Math.Max(0, ride.Leg - 1); j < legs.Count && j < ride.Leg + 8; j++)
                if (legs[j].Item1.Path is not null && legs[j].Item1.KeyEnd == here.Edge.KeyEnd && legs[j].Item2 == here.Forward) { k = j; break; }
        if (k < 0) return ride.Map.LegStart[Math.Min(ride.Leg, legs.Count - 1)] + past;
        ride.Leg = k;
        return ride.Map.LegStart[k] + b.Route.Arc + past;
    }

    /// <summary>
    /// A trip running now, out of sight where its schedule puts it (#2064). Drawn as #2071's detailed model
    /// (<see cref="Avatar.Transit.TransitVehicleModels"/>: <see cref="BusKindOf"/> its kind, TPG's livery), each section a unit on
    /// its path at its offset as a tram's (an articulated bus's two are never hinged); the old blocky bus
    /// (<see cref="TrafficBusMeshBuilder"/>) where the factory fails.
    /// </summary>
    private void SpawnBus(BusMap map, BusRun run, long key, double now, Vector3 focus)
    {
        var tt = map.Line.Timetable;
        var place = tt.Where(run, now);
        float front = map.LaneOf(place.Distance);
        var kind = BusKindOf(map.Line);
        var spec = TransitSpec(kind);
        // its route's head at its first section's middle: that section's half ahead of it, the rest of the bus behind
        float head = spec is null ? BusFront : spec.SectionLengths[0] * 0.5f;
        float tail = spec is null ? BusFront : spec.Length - head;
        if (float.IsNaN(front) || map.LegAt(front - head) is not var (leg, arc)) return;
        // not in the last metres of a piece that ends short of the terminus: it would leave the line at once
        if (map.Stopped is not null && map.TableLane[^1] - front < 60f) return;
        var (spot, dir) = map.Legs[leg].Item1.Sample(map.Legs[leg].Item2 ? arc : map.Legs[leg].Item1.Length - arc);
        if (!map.Legs[leg].Item2) dir = -dir;
        float d = FromFoci(spot, focus);
        if (d < BusSpawnMin || d > BusSpawnMax) return;
        foreach (var (pos, _) in _obstacles)
            if (MathX.Flat(pos - spot).Length() < BusSpawnMin) return;
        if (RoomFor(spot, dir, (float)place.Speed) is not { } speed) return;
        foreach (var o in _buses)
            if (MathX.Flat(o.Head - spot).Length() < 2f * (head + tail)) return;
        Avatar.Transit.TransitVehicle? model = null;
        Node3D[]? units = null;
        float[] offsets = [0f];
        if (spec is not null)
        {
            // (undrawn, #2062 P1: bare nodes, no model built)
            units = Drawn ? ModelUnits(kind, BusDrawn, "Bus", out model, map.Line.Livery) : BareUnits(spec.SectionLengths.Length);
            offsets = SectionOffsets(spec, head);
        }
        if (units is null)
        {
            // the old bus: one livery a line, both ways (its id's characters summed: the same on every peer)
            (head, tail, offsets) = (BusFront, BusFront, [0f]);
            var (body, lamps) = Drawn ? TrafficBusMeshBuilder.Bus(map.Line.Id.Length > 0 ? map.Line.Id.Sum(c => c) : map.Index) : (null!, null!);
            units = [Unit(body, lamps, BusDrawn)];
        }
        var ride = new BusRide { Map = map, Run = run, Key = key, Front = head, Tail = tail };
        var v = new Vehicle(new Route(map.Legs[leg].Item1, map.Legs[leg].Item2, arc), BusTop, offsets, units)
        {
            // the same lane choices on every client: its habit from its trip
            Habit = (uint)(key * 2654435761L), Reaction = 0.6f, UnitHalf = 3f, Extra = head - CarFront, ExtraBack = tail - CarFront,
            Bus = ride, Planned = map.Legs, Model = model,
        };
        v.Trail = new Vector3[48];
        // its signs, once for the trip (#2064): the line's number and the trip's destination (none undrawn, #2062 P1)
        if (model is not null)
        {
            model.SetDestination(map.Line.Number, map.Line.Colour, map.Line.TextColour, map.Line.Destination(run.Trip));
            // a trolleybus's poles up (no wire to follow yet: up at the wire's height over its axis)
            if (kind == Avatar.Transit.TransitVehicleKind.Trolleybus18) { model.SetPoles(true); ride.PolesUp = true; }
        }
        else if (Drawn) TrafficBusMeshBuilder.Signs(v.Units[0], map.Line.Number, map.Line.Destination(run.Trip));
        if (!LayBus(v, map, place.Distance, place)) { v.Free(); return; }
        v.Speed = Mathf.Min(speed, (float)place.Speed);
        AddVehicle(v);
        _buses.Add(v);
        _busSet.Live.Add(key);
        _busSet.Spawned++;
        BusMemoryCheck.Note($"bus {_buses.Count} spawned ({map.Line.Number})");
    }

    /// <summary>
    /// A line's bus (#2071): a trolleybus line's the articulated trolleybus (TPG's trolleybuses are all 18 m), every other line's the
    /// 12 m city bus (the data says nothing of a diesel line's vehicle, so no 18 m diesel bus yet).
    /// </summary>
    internal static Avatar.Transit.TransitVehicleKind BusKindOf(BusLine line) =>
        line.Trolleybus ? Avatar.Transit.TransitVehicleKind.Trolleybus18 : Avatar.Transit.TransitVehicleKind.Bus12;

    /// <summary>A kind's layout (#2071), or null where the factory cannot give it (the old meshes then).</summary>
    internal static Avatar.Transit.TransitVehicleSpec? TransitSpec(Avatar.Transit.TransitVehicleKind kind)
    {
        try { return Avatar.Transit.TransitVehicleModels.Spec(kind); }
        catch (Exception x)
        {
            GD.PushWarning($"[traffic] no {kind} layout ({x.Message}): the old meshes");
            return null;
        }
    }

    /// <summary>Each section's middle behind the route's head (m), the head <paramref name="head"/> m behind the front: end to end, a gangway between.</summary>
    internal static float[] SectionOffsets(Avatar.Transit.TransitVehicleSpec spec, float head)
    {
        var offsets = new float[spec.SectionLengths.Length];
        float back = 0f;
        for (int i = 0; i < offsets.Length; i++)
        {
            offsets[i] = back + spec.SectionLengths[i] * 0.5f - head;
            back += spec.SectionLengths[i] + spec.Gangway;
        }
        return offsets;
    }

    /// <summary>The undrawn simulation's units (#2062 P1): bare nodes, as <see cref="Unit"/> gives undrawn.</summary>
    private static Node3D[] BareUnits(int n)
    {
        var units = new Node3D[n];
        for (int i = 0; i < n; i++) units[i] = new Node3D();
        return units;
    }

    /// <summary>The collision boxes of a kind's sections (#2071: the section's length x the spec's width x height), shared by every vehicle.</summary>
    private static readonly Dictionary<(Avatar.Transit.TransitVehicleKind, int), BoxShape3D> _sectionBoxes = new();

    /// <summary>
    /// #2071's model of <paramref name="kind"/> as the traffic's units (drawn only, TPG's livery): each of its sections in an
    /// <see cref="AnimatableBody3D"/> as <see cref="Unit"/> makes one, its box the section's length x the spec's width x height
    /// standing on the ground; its far boxes drawn to <paramref name="drawn"/> m; the model's own node (its doors, signs and poles)
    /// rides the head unit. Null, nothing left behind, where the factory fails.
    /// </summary>
    internal static Node3D[]? ModelUnits(Avatar.Transit.TransitVehicleKind kind, float drawn, string name, out Avatar.Transit.TransitVehicle? model, int livery = 0)
    {
        try { model = Avatar.Transit.TransitVehicleModels.Create(kind, livery); }
        catch (Exception x)
        {
            GD.PushWarning($"[traffic] no {kind} model ({x.Message}): the old meshes");
            model = null;
            return null;
        }
        var spec = model.Spec;
        var units = new Node3D[model.Sections.Length];
        for (int i = 0; i < units.Length; i++)
        {
            var unit = new AnimatableBody3D { SyncToPhysics = false, Name = $"{name}{i}" };
            var section = model.Sections[i];
            model.RemoveChild(section);
            // its origin on the ground under its middle, as the unit's
            section.Transform = Transform3D.Identity;
            unit.AddChild(section);
            // the far box (past the model's near range) only as far as the traffic draws this mover
            foreach (var node in section.FindChildren("*", "GeometryInstance3D", true, false))
                if (node is GeometryInstance3D { VisibilityRangeBegin: > 0f, VisibilityRangeEnd: 0f } far)
                {
                    far.VisibilityRangeEnd = drawn;
                    Styles.ZoomRanges.Track(far);
                }
            if (!_sectionBoxes.TryGetValue((kind, i), out var box))
                _sectionBoxes[(kind, i)] = box = new BoxShape3D { Size = new Vector3(spec.Width, spec.Height, spec.SectionLengths[i]) };
            unit.AddChild(new CollisionShape3D { Shape = box, Position = new Vector3(0f, spec.Height * 0.5f, 0f) });
            units[i] = unit;
        }
        units[0].AddChild(model);
        return units;
    }

    /// <summary>
    /// Puts bus <paramref name="b"/> on <paramref name="map"/> with its front at <paramref name="line"/> line metres: its route the
    /// map's legs there (a few behind), its next stop the one ahead (the one it stands at, with <paramref name="place"/> saying so).
    /// </summary>
    private bool LayBus(Vehicle b, BusMap map, double line, BusPlace? place = null)
    {
        var ride = b.Bus!;
        float front = map.LaneOf(line);
        if (float.IsNaN(front) || map.LegAt(front - FrontPast(ride)) is not var (leg, arc)) return false;
        int first = leg;
        float behind = arc;
        // the legs its body lies on: a bus's 12 m, a tram's sections (#2070, to its last one's tail)
        float body = ride.Train ? b.Offsets[^1] + (b.Halves?[^1] ?? TrainBogieHalf) + 6f : ride.Tram ? b.Offsets[^1] + 9f : ride.Front + ride.Tail + 4f;
        while (first > 0 && behind < body) { first--; behind += map.Legs[first].Item1.Length; }
        var route = new Route(map.Legs[first].Item1, map.Legs[first].Item2, 0f);
        for (int k = first + 1; k <= leg; k++) route.Legs.Add(map.Legs[k]);
        route.Leg = leg - first;
        route.Arc = arc;
        // a train at its line's first leg (#76 T2): the tracks behind it for its consist, as a random train's
        if (ride.Train && first == 0 && behind < body && _rails is { } rails) TrainBackFill(rails, route, body);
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
            b.Model?.SnapDoors(true);
        }
        else
        {
            int next = 0;
            while (next < stops.Length && stops[next] < line + 1.0) next++;
            ride.Next = Math.Min(next, stops.Length - 1);
            ride.StandSince = double.NaN;
            b.Model?.SnapDoors(false);
        }
        // the due samples only from what it drives from here (not the stops it was put past)
        var due = map.Line.Timetable;
        double clock = BusClock();
        ride.Due = 0;
        while (ride.Due < stops.Length && due.DepartAt(ride.Run, ride.Due) <= clock) ride.Due++;
        if (ride.Tram) b.Place(TramLateralFn);
        else if (ride.Train) b.Place(e => Terrain.Format.RoadFormat.TrackOffset(e.Flags));
        else b.Place(_ => b.Offset);
        return true;
    }

    /// <summary>
    /// The speed a bus may do for its line (#2064), called from <see cref="StepCar"/>: it stands at its stop until it may leave
    /// (<see cref="BusPacing.MayLeave"/>), else it paces to its next stop's time, up to its road's speed and never above, and
    /// brakes to stand with its front at it. +∞ where nothing of its line holds it.
    /// </summary>
    private float BusLimit(Vehicle bus, BusRide ride, float dt) => TransitLimit(bus, ride, Mathf.Min(BusTop, CruiseSpeed(bus.Route.Edge.Class)));

    /// <summary>
    /// <see cref="BusLimit"/>'s rule for any timetabled vehicle (a bus, a tram #2070): its stops and its times against
    /// <paramref name="limit"/>, the speed its way allows it here. Both brake at 1.2 m/s² (<see cref="BusTimetable.Brake"/>, a
    /// tram's service brake too).
    /// </summary>
    private float TransitLimit(Vehicle bus, BusRide ride, float limit)
    {
        var map = ride.Map;
        var tt = map.Line.Timetable;
        int last = tt.StopAt.Length - 1;
        double now = BusClock();
        float front = BusLaneFront(bus);
        // a train brakes gently for its stop and dwells at least half a minute (#76 T2)
        float brake = ride.Train ? TrainTimetable.Brake : (float)BusTimetable.Brake;
        double minDwell = ride.Train ? TrainTimetable.MinDwell : BusPacing.MinDwell;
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
                    if (!ride.Tram && !ride.Train) Boarding?.Departing(bus.Id, ride.Next, now - tt.ArriveAt(ride.Run, n));
                    continue;
                }
                // a stop nobody waits at nor asked for (#2105 B2): through it at a crawl, its time made up at the next one served
                if (!ride.Tram && !ride.Train && Boarding?.Serves(bus.Id, n) == false)
                {
                    double timeLeftThrough = tt.ArriveAt(ride.Run, n) - now;
                    float through = (float)BusPacing.Pace(Mathf.Max(0f, toStop), timeLeftThrough, limit);
                    float zone = Mathf.Max(0f, toStop - (float)StopRules.PassZone);
                    return Mathf.Min(through, Mathf.Sqrt((float)(StopRules.PassSpeed * StopRules.PassSpeed) + 2f * brake * zone));
                }
                if (toStop > BusAtStop || bus.Speed > 0.3f)
                {
                    double timeLeft = tt.ArriveAt(ride.Run, n) - now;
                    float pace = (float)BusPacing.Pace(Mathf.Max(0f, toStop), timeLeft, limit);
                    return Mathf.Min(pace, Mathf.Sqrt(2f * brake * Mathf.Max(0f, toStop - 0.3f)));
                }
                ride.StandSince = now;
                // its doors open as it stands at its stop (#2071: the model turns the leaves, nothing rebuilt); the boarding
                // service's (#2105) once it runs them
                if (ride.ServiceDoors == null) bus.Model?.SetDoors(true);
                if (!ride.Tram && !ride.Train) Boarding?.Arrived(bus.Id, n, tt.DepartAt(ride.Run, n), now - tt.ArriveAt(ride.Run, n));
                NoteBusArrival(now - tt.ArriveAt(ride.Run, n));
                BusEvent(ride, n, now, BusEventKind.Arrived, front, front - stopLane);
            }
            double stood = now - ride.StandSince;
            ride.Holding = true;
            // a train whose trips go on past the region (#76 T2: T1 cut the pattern at its last stop here) leaves as from any stop
            bool runsOn = ride.Train && !EndsAtLastStop(map.Line) && map.TableLane[^1] - stopLane > 50f;
            if (n == last && !runsOn)
            {
                // its riders get off at the terminus first (#2105 B1b)
                if (stood >= BusPacing.TerminusStand && !BoardedBus(bus)) ride.Done = true;
                return 0f;
            }
            if (!BusPacing.MayLeave(now, tt.DepartAt(ride.Run, n), stood, minDwell)) return 0f;
            // the boarding service's dwell (#2105 B1b): its doors shut, nobody on a step
            if (!ride.Tram && !ride.Train && Boarding?.MayLeave(bus.Id) == false) return 0f;
            BusEvent(ride, n, now, BusEventKind.Departed, front);
            if (ride.ServiceDoors == null) bus.Model?.SetDoors(false);
            if (!ride.Tram && !ride.Train) Boarding?.Departing(bus.Id, n + 1, now - tt.DepartAt(ride.Run, n));
            ride.Next++;
            ride.StandSince = double.NaN;
        }
        // past every stop the graph holds of its line (the rest is beyond what is built): done here; a train running on past
        // its last stop here to the end of its piece first (#76 T2)
        if (ride.Next > last)
        {
            if (ride.Train && map.TableLane[^1] - front > 1f) return limit;
            ride.Done = true;
        }
        return 0f;
    }

    /// <summary>Far behind while nobody sees it: put where its schedule says (#2064).</summary>
    private void BusCatchUp(Vehicle b, BusRide ride, double now, Vector3 focus)
    {
        var tt = ride.Map.Line.Timetable;
        if (ride.Next > tt.StopAt.Length - 1 || !double.IsNaN(ride.StandSince)) return;
        // never with riders aboard (#2105 B1b): it catches up by speed and shorter dwells
        if (BoardedBus(b)) return;
        double late = now - tt.ArriveAt(ride.Run, ride.Next);
        if (late <= BusPacing.SnapLate) return;
        bool seen = FromFoci(b.Head, focus) < BusSeen;
        foreach (var (pos, _) in _obstacles) seen |= MathX.Flat(pos - b.Head).Length() < BusSeen;
        if (!BusPacing.Snaps(late, seen)) return;
        var place = tt.Where(ride.Run, now);
        var set = SetOf(ride);
        if (PieceAt(set, ride.Map.Line, place.Distance) is { } piece && LayBus(b, piece, place.Distance, place))
        {
            b.Speed = (float)place.Speed;
            set.Snaps++;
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
    /// What a bus or timetabled tram did at a stop (#2064, #2070): its line, trip key, stop, kind, the clock then, how late against
    /// its time there (arrival or departure; s), where its front was along its line (m), and whether it is a tram.
    /// </summary>
    public readonly record struct BusStopEvent(string Line, long Trip, int Stop, BusEventKind Kind, double Now, double Late, double At, bool Tram = false,
        bool Train = false, float Off = float.NaN);

    /// <summary>The events since the probe last took them (only while <see cref="RecordBusEvents"/>).</summary>
    public List<BusStopEvent> BusEvents { get; } = new();
    public bool RecordBusEvents { get; set; }

    public int BusesSpawned => _busSet.Spawned;
    public int BusesDropped => _busSet.Dropped;
    public int BusesStuck => _busSet.Stuck;
    public int BusSnaps => _busSet.Snaps;

    /// <summary>The timetabled trams' counts (#2070), as the buses'.</summary>
    public int TimedTramCount => _tramSet.Vehicles.Count;
    public int TimedTramsSpawned => _tramSet.Spawned;
    public int TimedTramsDropped => _tramSet.Dropped;
    public int TimedTramsStuck => _tramSet.Stuck;
    public int TimedTramSnaps => _tramSet.Snaps;

    private void BusEvent(BusRide ride, int stop, double now, BusEventKind kind, float front, float off = float.NaN)
    {
        if (!RecordBusEvents) return;
        var tt = ride.Map.Line.Timetable;
        double late = kind switch
        {
            BusEventKind.Arrived or BusEventKind.Missed => now - tt.ArriveAt(ride.Run, stop),
            _ => now - tt.DepartAt(ride.Run, stop),
        };
        BusEvents.Add(new BusStopEvent(ride.Map.Line.Name, ride.Key, stop, kind, now, late, ride.Map.LineOf(front), ride.Tram, ride.Train, off));
    }

    /// <summary>A bus (or a timetabled tram, <paramref name="tram"/>) to watch (the probe's camera): its head and heading, the one nearest <paramref name="near"/>.</summary>
    public (Vector3 Pos, Vector3 Dir, bool Standing, string Stop)? WatchBus(Vector3 near, bool tram = false, bool train = false)
    {
        Vehicle? best = null;
        foreach (var b in train ? _trainSet.Vehicles : tram ? _tramSet.Vehicles : _buses)
            if (best is null || MathX.Flat(b.Head - near).LengthSquared() < MathX.Flat(best.Head - near).LengthSquared()) best = b;
        if (best is null) return null;
        var ride = best.Bus!;
        var names = ride.Map.Line.StopNames;
        string stop = $"{ride.Map.Line.Number} {(ride.Next < names.Length ? names[ride.Next] : $"stop {ride.Next}")}";
        return (best.Head, best.Route.At(0).Dir, !double.IsNaN(ride.StandSince), stop);
    }

    /// <summary>The bus and tram ways move with the origin (the graph's own edges move with it; these are the lines' own).</summary>
    private void ShiftBusWays(Core.OriginShift shift, int pass)
    {
        foreach (var set in (ReadOnlySpan<LineSet>)[_busSet, _tramSet])
            foreach (var m in set.Maps)
                foreach (var w in m.Ways) w.ShiftOnce(shift, pass);
    }

    /// <summary>
    /// Every bus goes (the graphs forgotten, a reseed, a teleport), and the tram lines' maps (the timetabled trams themselves go
    /// with the other trams, <see cref="ClearMovers"/>).
    /// </summary>
    private void ClearBuses()
    {
        foreach (var b in _buses)
        {
            foreach (var u in b.Units) _byBody.Remove(u.GetInstanceId());
            b.Free();
        }
        _buses.Clear();
        foreach (var set in (ReadOnlySpan<LineSet>)[_busSet, _tramSet])
        {
            set.Live.Clear();
            set.Maps.Clear();
            set.MapsOf = null;
            set.Mapping = null;
        }
        _tramLineEdges.Clear();
    }
}
