using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;

namespace UnitSport.World;

/// <summary>
/// A path through a <see cref="LaneGraph"/>, grown at the front as the vehicle reaches each
/// junction and trimmed at the back once nothing is on the old legs. A car is one body on it; a
/// train is a locomotive and carriages at fixed distances behind the head, which is what keeps a
/// train on one line through a set of points instead of each carriage choosing its own.
/// </summary>
public sealed class Route
{
    public readonly List<(LaneEdge Edge, bool Forward)> Legs = new();
    public int Leg;
    public float Arc;   // along the current leg, in the direction of travel

    public Route(LaneEdge edge, bool forward, float arc)
    {
        Legs.Add((edge, forward));
        Arc = arc;
    }

    /// <summary>Position and direction <paramref name="back"/> m behind the head (negative: ahead, over the legs already chosen).</summary>
    public (Vector3 Pos, Vector3 Dir) At(float back)
    {
        var (p, d, _) = AtLeg(back);
        return (p, d);
    }

    /// <summary><see cref="At"/>, with the leg the point lies on.</summary>
    public (Vector3 Pos, Vector3 Dir, int Leg) AtLeg(float back)
    {
        int i = Leg;
        float s = Arc - back;
        while (s < 0 && i > 0) { i--; s += Legs[i].Edge.Length; }
        while (s > Legs[i].Edge.Length && i < Legs.Count - 1) { s -= Legs[i].Edge.Length; i++; }
        s = Mathf.Max(0f, s);
        var (edge, fwd) = Legs[i];
        var (p, t) = edge.Sample(fwd ? s : edge.Length - s);
        return (p, fwd ? t : -t, i);
    }

    /// <summary>Moves the head on, choosing the next leg with <paramref name="next"/> at each junction.</summary>
    public bool Advance(float distance, Func<(LaneEdge Edge, bool Forward), (LaneEdge, bool)?> next)
    {
        Arc += distance;
        while (Arc > Legs[Leg].Edge.Length)
        {
            Arc -= Legs[Leg].Edge.Length;
            if (Leg + 1 >= Legs.Count)
            {
                var chosen = next(Legs[Leg]);
                if (chosen == null) { Arc = Legs[Leg].Edge.Length; return false; }
                Legs.Add(chosen.Value);
            }
            Leg++;
        }
        return true;
    }

    /// <summary>
    /// Chooses the legs ahead now, so that <paramref name="ahead"/> m of the road to come is known:
    /// a driver looks down the road and knows where it turns off (and so does a racer reading it).
    /// </summary>
    public void Plan(float ahead, Func<(LaneEdge Edge, bool Forward), (LaneEdge, bool)?> next)
    {
        int i = Leg;
        float left = Legs[i].Edge.Length - Arc;
        while (left < ahead)
        {
            if (i + 1 >= Legs.Count)
            {
                if (next(Legs[i]) is not { } chosen) return;
                Legs.Add(chosen);
            }
            i++;
            left += Legs[i].Edge.Length;
        }
    }

    /// <summary>
    /// The first junction (3+ road ends meeting) within <paramref name="within"/> m ahead on the legs chosen: where, how
    /// far, and whether this car gives way there (#159): a road meeting a more important one (a lower
    /// <see cref="RoadClass"/>). ponytail: class only; stored one-way and yield arms (#117 / #121) when the road overhaul lands.
    /// </summary>
    public (Vector3 At, float Distance, bool Yields)? NextJunction(LaneGraph g, float within)
    {
        float d = Legs[Leg].Edge.Length - Arc;
        for (int i = Leg; i < Legs.Count; i++)
        {
            if (i > Leg) d += Legs[i].Edge.Length;
            if (d > within) break;
            var (edge, fwd) = Legs[i];
            long key = fwd ? edge.KeyEnd : edge.KeyStart;
            if (g.Degree(key) >= 3)
                return (fwd ? edge.Points[^1] : edge.Points[0], d, g.GivesWay(key, edge));
        }
        return null;
    }

    /// <summary>Drops legs the tail (<paramref name="length"/> behind the head) has fully left.</summary>
    public void Trim(float length)
    {
        float behind = Arc;
        int keep = Leg;
        while (keep > 0 && behind < length) { keep--; behind += Legs[keep].Edge.Length; }
        if (keep > 0) { Legs.RemoveRange(0, keep); Leg -= keep; }
    }

    public LaneEdge Edge => Legs[Leg].Edge;
    public bool Forward => Legs[Leg].Forward;
}

/// <summary>
/// Cars on the real roads and trains on the real railway, around whoever is playing.
///
/// <para>
/// Cosmetic and local: each client runs its own, spawned in a band around its own player and
/// cleared once far behind, so no bandwidth goes to it and nobody has to agree on where a car
/// is. It is still solid — every vehicle carries a kinematic collision box, so a cyclist who
/// rides into one crashes and a train is not something to stand in front of.
/// </para>
///
/// <para>
/// Everything runs from <see cref="LaneGraph"/>s rebuilt off the thread pool whenever the
/// player moves into a new kilometre tile: the roads within 2 km for cars, 3 km for trains.
/// Density follows the clock — about half the cars at night (<see cref="DayNight"/>).
/// </para>
/// </summary>
public partial class Traffic : Node3D, Core.IOriginContainer, Core.IOriginShiftAware
{
    private readonly ChunkManager _chunks;
    private readonly WorldOrigin _origin;

    /// <summary>Where the player is: traffic lives around this point.</summary>
    public Func<Vector3?>? Focus { get; set; }

    /// <summary>
    /// Bodies the cars must mind — players, racers, race NPCs — where each is and how it moves: a
    /// car makes way for one closing from behind or coming at it on a narrow road, and waits at a
    /// junction for one about to pass it.
    /// </summary>
    public Func<IEnumerable<(Vector3 Pos, Vector3 Vel)>>? Obstacles { get; set; }
    private readonly List<(Vector3 Pos, Vector3 Vel)> _obstacles = new();

    /// <summary>
    /// The traffic of this client, for the race pilots that drive among it (one world per process).
    /// Local and cosmetic like the traffic itself: a pilot reads it only on the peer simulating it.
    /// </summary>
    public static Traffic? Current { get; private set; }
    public override void _EnterTree()
    {
        // the server's undrawn simulations (#2062) are nobody's "the traffic here" and nothing a film records
        if (!Drawn) return;
        Current = this;
        Movie.ReplayWatch.Container(this);   // recorded for the movie studio (#775)
    }
    public override void _ExitTree()
    {
        if (Current == this) Current = null;
        Core.RunSeeds.Reseeded -= OnReseeded;
    }

    /// <summary>
    /// A car as a race pilot sees it: where it is, how it moves, where its lane takes it over the next
    /// <see cref="PathSteps"/> × 0.5 s at its speed (up to the end of the roads it has chosen), and
    /// whether it is waiting for someone (then its path is not where it is going).
    /// </summary>
    public readonly record struct CarView(Vector3 Pos, Vector3 Vel, Vector3[] Path, bool Holding);
    public const int PathSteps = 12;

    public IEnumerable<CarView> CarsNear(Vector3 at, float range)
    {
        foreach (var c in _cars.Concat(_trains).Concat(_buses))   // a train at a level crossing too
            if (new Vector2(c.Head.X - at.X, c.Head.Z - at.Z).LengthSquared() < range * range)
                yield return new CarView(c.Head, c.Vel, c.Path, c.Holding);
        // online, the server's cars (#2208): this client's own sim then has none
        if (TrafficNet.Instance?.View is { } view)
            foreach (var c in view.CarsNear(at, range)) yield return c;
    }

    /// <summary>
    /// Every moving body of the traffic within <paramref name="range"/> (flat) of <paramref name="at"/>, into
    /// <paramref name="into"/> (cleared first): cars, trains, trams, walkers and riders. A trainer's ride ghosts through
    /// them (#1467); no allocation, it is asked a few times a second.
    /// </summary>
    public void MovingBodiesNear(Vector3 at, float range, List<PhysicsBody3D> into)
    {
        into.Clear();
        float r2 = range * range;
        foreach (var list in (ReadOnlySpan<List<Vehicle>>)[_cars, _trains, _trams, _buses])
            foreach (var v in list)
            {
                if (new Vector2(v.Head.X - at.X, v.Head.Z - at.Z).LengthSquared() >= r2) continue;
                foreach (var u in v.Units)
                    if (u is PhysicsBody3D body && IsInstanceValid(body)) into.Add(body);
            }
        foreach (var list in (ReadOnlySpan<List<SlowMover>>)[_walkers, _riders])
            foreach (var m in list)
                if (IsInstanceValid(m.Body) && m.Body.IsInsideTree()
                    && new Vector2(m.Body.GlobalPosition.X - at.X, m.Body.GlobalPosition.Z - at.Z).LengthSquared() < r2)
                    into.Add(m.Body);
        TrafficNet.Instance?.View?.MovingBodiesNear(at, range, into);
    }

    /// <summary>
    /// How the traffic vehicle with this body moves (world, m/s), or null when the body is not traffic's: the client's own sim's,
    /// else the server's as drawn (#2062 P5: a player on foot is knocked by it as by any vehicle).
    /// </summary>
    public Vector3? VelocityOf(ulong body) => _byBody.TryGetValue(body, out var v) ? v.Vel : TrafficNet.Instance?.View?.VelocityOf(body);

    /// <summary>Whether a traffic vehicle (this sim's or the server's) is within <paramref name="range"/> (flat) of <paramref name="at"/>. No allocation.</summary>
    public bool VehicleNear(Vector3 at, float range)
    {
        float r2 = range * range;
        foreach (var list in (ReadOnlySpan<List<Vehicle>>)[_cars, _trains, _trams, _buses])
            foreach (var v in list)
                if (new Vector2(v.Head.X - at.X, v.Head.Z - at.Z).LengthSquared() < r2) return true;
        return TrafficNet.Instance?.View?.VehicleNear(at, range) == true;
    }

    /// <summary>Whether the traffic car with this body is making way for someone (pulled over, slowing): a racer may pass it anywhere it fits.</summary>
    public bool Yielding(ulong body) => _byBody.TryGetValue(body, out var v) ? v.Yield : TrafficNet.Instance?.View?.Yielding(body) == true;
    private readonly Dictionary<ulong, Vehicle> _byBody = new();

    /// <summary>A traffic car's state in a few words (for crash logs).</summary>
    public string? Describe(ulong body) => _byBody.TryGetValue(body, out var v)
        ? $"{v.Speed * 3.6f:F0} km/h, {v.Route.Edge.Class} {v.Route.Edge.Width:F1} m, pull {v.Pull:F1}, hold {v.Holding}, yield {v.Yield}, startle {v.Startle > 0f}, alert {v.Alert:F1}, arc {v.Route.Arc:F0}/{v.Route.Edge.Length:F0}, end degree {_roads?.Degree(v.Route.Forward ? v.Route.Edge.KeyEnd : v.Route.Edge.KeyStart)}, age {(Time.GetTicksMsec() - v.Born) / 1000f:F0} s"
        : TrafficNet.Instance?.View?.Describe(body);

    private LaneGraph? _roads, _rails;
    private TileId? _builtAround;
    private bool _building;
    private Random _rng = new(20260929);
    private readonly List<Vehicle> _cars = new(), _trains = new();
    private double _spawnTimer;
    private Material? _bodyMaterial, _lampMaterial;

    /// <summary>The braking a driver counts on to stop for a body in its lane (m/s²): its look ahead covers that stopping distance.</summary>
    private const float BodyBrake = 6f;
    // #2717: cars live to just past the drawn range, not to 950 m (60 % of that disc held cars nobody saw)
    private const float CarNear = TrafficRings.CarNear, CarSpawnMin = TrafficRings.CarSpawnMin, CarSpawnMax = TrafficRings.CarSpawnMax,
        CarDespawn = TrafficRings.CarLive;
    private const float TrainSpawnMin = 700f, TrainSpawnMax = 2500f, TrainDespawn = 3200f;
    /// <summary>
    /// A car is drawn to here (#221): past it, 4 m of car is a few pixels, and cars live out to
    /// <see cref="CarDespawn"/>. Trains, 50-120 m long, stay drawn as far as they run: seeing one
    /// cross the valley is the point of them.
    /// </summary>
    private const float CarDrawn = 600f;

    public Traffic(ChunkManager chunks, WorldOrigin origin)
    {
        Name = "Traffic";
        _chunks = chunks;
        _origin = origin;
    }

    public override void _Ready()
    {
        Core.RunSeeds.Reseeded += OnReseeded;
        if (Core.CmdArgs.Has("--showpaths")) ShowPaths = true;   // (#2451) the debug menu's Vehicle paths from the start, for shots
        // --rules in the flat frame too (#2228: a course's LV95 tiles under Ontario's rules); the earth world sets it as well
        if (!World.Rules.PlaceRules.Apply(Core.CmdArgs.Value("--rules"), out var rulesError)) GD.PushError($"[traffic] {rulesError}");
        _bodyMaterial = HumanMeshBuilder.VehicleMaterial(plain: true);
        _lampMaterial = TrafficMeshBuilder.LampMaterial();
    }

    /// <summary>
    /// The origin moved (#185). The car and train nodes are children and have moved; their lanes,
    /// where they are on them and where they are heading are kept here, in world space.
    /// </summary>
    public void OnOriginShifted(Core.OriginShift shift)
    {
        int pass = LaneEdge.NewShiftPass();
        _guestGridOf = null;   // (#2248: its cells are positions)
        _roads?.Shift(shift, _origin.Frame, pass);
        _rails?.Shift(shift, _origin.Frame, pass);
        ShiftModes(shift, pass);
        ShiftBusWays(shift, pass);
        _wayShifts++;
        foreach (var v in _cars.Concat(_trains).Concat(_buses))
        {
            // a vehicle may still be on an edge of an older graph
            foreach (var (edge, _) in v.Route.Legs) edge.ShiftOnce(shift, pass);
            v.Head = shift.Point(v.Head);
            v.Vel = shift.Direction(v.Vel);
            for (int i = 0; i < v.Path.Length; i++) v.Path[i] = shift.Point(v.Path[i]);
            v.ShiftTrail(shift);
        }
    }

    // ---- roads ---------------------------------------------------------------------------

    internal static bool IsCarRoad(RoadSegment s) =>
        s.Class is RoadClass.Motorway or RoadClass.Expressway or RoadClass.Ramp or RoadClass.Major
            or RoadClass.Road or RoadClass.Minor or RoadClass.Lane
        && (s.Flags & RoadFlags.Stairs) == 0;

    private static bool IsRail(RoadSegment s) =>
        s.Class == RoadClass.Railway && (s.Flags & (RoadFlags.Disused | RoadFlags.Tramway)) == 0;

    private int _epoch;

    /// <summary>
    /// Removes every car and train and forgets the lane graphs, for when the roads they were
    /// built from are replaced (the generated fallback retiring). They rebuild on the next frame.
    /// </summary>
    public void Forget()
    {
        _epoch++;
        foreach (var v in _cars) v.Free();
        foreach (var v in _trains) v.Free();
        _byBody.Clear();
        _cars.Clear();
        _generatedLive = 0;
        _trains.Clear();
        ClearMovers();
        ClearBuses();
        _roads = _rails = _walks = _rides = _tramLines = null;
        _modesBuilt = 0;
        _builtAround = null;
        _builtLeaf = null;
        _building = false;
    }

    /// <summary>
    /// A film's shot pinned its seeds (#924): every car and train goes, the lane graphs stay, and the
    /// cars come again from the shot's own stream, so its traffic never depends on the shots filmed
    /// before it or on how long its ground took to stream in (<see cref="Forget"/> alone did neither).
    /// </summary>
    private void OnReseeded()
    {
        foreach (var v in _cars) v.Free();
        foreach (var v in _trains) v.Free();
        _byBody.Clear();
        _cars.Clear();
        _trains.Clear();
        ClearMovers();
        ClearBuses();
        _rng = Core.RunSeeds.Rng("traffic");
        _spawnTimer = 0;
        _refill = true;
    }

    /// <summary>After a reseed: the next tick fills the roads at once, as a shot starts (not four cars a second).</summary>
    private bool _refill;

    private void RebuildIfMoved(Vector3 focus)
    {
        if (_building) return;
        // in orbit (the Space regime, above 50-60 km) no car is seen: the view crosses a 1 km tile every 0.13 s, and building
        // the graphs under it, several a second, was work nobody sees (#1869); the old graphs stay, their cars culled by range
        if (Core.OriginShifter.Instance?.InSpace == true) return;
        // the roads are the Earth's: with the anchor on another body (#1848) there are none round the view
        if (_origin.Body != Core.BodyId.Earth) return;
        // the earth world (#1636): the graphs from the leaves round the view, not LV95 tiles
        if (LeafRoads is { } leafRoads)
        {
            RebuildOnLeaves(focus, leafRoads);
            return;
        }
        if (_chunks.Source is not { } source) return;
        int epoch = _epoch;
        var (e, n) = _origin.ToLv95(focus);
        var here = TileId.FromLv95(e, n);
        // (a mode wanted since the last build, its density raised from 0, rebuilds here too: #1060)
        uint wanted = ModesWanted();
        if (_builtAround is { } b && b.E == here.E && b.N == here.N && (wanted & ~_modesBuilt) == 0) return;
        _building = true;
        // one frame for the whole build: the origin may move while it runs (#185)
        var origin = _origin.Frame;

        Task.Run(async () =>
        {
            var tiles = new List<RoadTile>();
            for (int dx = -3; dx <= 3; dx++)
                for (int dz = 3; dz >= -3; dz--)
                {
                    try
                    {
                        if (await source.LoadRoadsAsync(here.Neighbour(dx, dz)) is { } t) tiles.Add(t);
                    }
                    catch (Exception) { /* no roads there */ }
                }
            var near = tiles.Where(t => Math.Abs(t.Id.E - here.E) <= 2 && Math.Abs(t.Id.N - here.N) <= 2).ToList();
            // S1's settlement maps of the walk graph's 3 x 3 tiles (#2285): how busy the sidewalks are by place
            var (placeAt, solidAt) = (wanted & Bit(MoverKind.Walker)) != 0 ? await PlacesAround(source, here, origin) : default;
            BuildGraphs(tiles, near, origin, wanted, epoch, here.ToString(), null, () => _builtAround = here, placeAt, solidAt);
        });
    }

    /// <summary>
    /// On a worker: S1's settlement maps (#2252) of the 3 x 3 tiles round <paramref name="here"/> (the walk graph's reach), as a
    /// sampler of <paramref name="origin"/>'s frame for <see cref="WalkerPlaces"/>. The caching source keeps the decoded
    /// tiles, and the maps are cached per tile: a rebuild on the next tile reads mostly the same ones. With it, whether a point
    /// lies in a building's footprint (#2620: the village lane walkways keep off them).
    /// </summary>
    private static async Task<(Func<Vector3, SettlementClass?>? PlaceAt, Func<Vector3, bool>? SolidAt)> PlacesAround(IChunkSource source,
        TileId here, OriginFrame origin)
    {
        var maps = new Dictionary<TileId, SettlementMap>();
        var footprints = new Dictionary<TileId, BuildingFootprints>();
        for (int dx = -1; dx <= 1; dx++)
            for (int dz = -1; dz <= 1; dz++)
            {
                var id = here.Neighbour(dx, dz);
                try
                {
                    if (await source.LoadBuildingsAsync(id) is { } b)
                    {
                        maps[id] = SettlementMap.For(b, id);
                        footprints[id] = BuildingFootprints.Of(b);
                    }
                }
                catch (Exception) { /* no buildings there: the walkers' own stand-in */ }
            }
        if (maps.Count == 0) return default;
        return (at =>
        {
            var (e, n) = origin.ToLv95(at);
            var id = TileId.FromLv95(e, n);
            if (!maps.TryGetValue(id, out var map)) return null;
            var local = origin.TileLocal(id, at);
            return map.At(local.X, local.Z);
        }, at =>
        {
            var (e, n) = origin.ToLv95(at);
            var id = TileId.FromLv95(e, n);
            if (!footprints.TryGetValue(id, out var f)) return false;
            var local = origin.TileLocal(id, at);
            return f.Covers(local.X, local.Z);
        });
    }

    /// <summary>
    /// On a worker: the graphs from the road tiles read (<paramref name="tiles"/> the wide set for rails, trams and the modes,
    /// <paramref name="near"/> the roads'), handed to the main thread in its current frame; <paramref name="built"/> there records
    /// what they were built around. A build that throws is logged and counts as built there: it is tried again once the view
    /// moves on (before, the exception was lost and the traffic never rebuilt again).
    /// </summary>
    private void BuildGraphs(List<RoadTile> tiles, List<RoadTile> near, OriginFrame origin, uint wanted, int epoch, string here,
        Vector3? around, Action built, Func<Vector3, SettlementClass?>? placeAt = null, Func<Vector3, bool>? solidAt = null)
    {
        try
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            double Ms() => System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            var roads = LaneGraph.Build(near, origin, IsCarRoad);
            roads.AssignCounts(origin);
            int deadBefore = roads.DeadEnds;
            roads.JoinTrimmedEnds();
            double roadsMs = Ms();
            var rails = LaneGraph.Build(tiles, origin, IsRail, MoverKind.Train);
            double railsMs = Ms();
            // the modes' own graphs (#1060), each from its builder in its own file: none unless its density asks for movers
            var (walks, rides, trams) = wanted == 0 ? default
                : BuildModeGraphs(new ModeTiles(tiles, near, origin, roads, rails) { Around = around, PlaceAt = placeAt, SolidAt = solidAt }, wanted);
            if (walks is not null || rides is not null || trams is not null)
                GD.Print($"[traffic] around {here}: {walks?.Edges.Count ?? 0} walk edges, {rides?.Edges.Count ?? 0} ride edges, {trams?.Edges.Count ?? 0} tram edges");
            int divided = roads.Edges.Count(x => (x.Flags & RoadFlags.Divided) != 0);
            int oriented = roads.Edges.Count(x => (x.Flags & RoadFlags.Divided) != 0 && x.OneWay != 0);
            int yielding = roads.Edges.Count(x => x.Yield != 0);
            // origin-free fingerprint of every one-way edge's direction, so two peers can be compared
            long directions = roads.Edges.Where(x => x.OneWay != 0).Sum(x => (long)Mathf.RoundToInt(x.Length * 10) * 3 + x.OneWay);
            GD.Print($"[traffic] around {here}: {roads.Edges.Count} road edges ({oriented}/{divided} divided "
                + $"carriageways oriented, {yielding} giving way at an end), {rails.Edges.Count} rail edges, dead ends {deadBefore} -> {roads.DeadEnds} joined across junctions, one-way fingerprint {directions}");
            GD.Print($"[traffic] built around {here} in {Ms():F0} ms (roads {roadsMs:F0}, rails {railsMs - roadsMs:F0}, modes {Ms() - railsMs:F0})");
            Callable.From(() =>
            {
                if (epoch != _epoch) return;   // built from the world that was replaced
                if (origin.Epoch != _origin.Epoch)
                {
                    // the origin moved while it was being built: bring it into the current frame
                    var shift = _origin.Since(origin);
                    // (a mode's graph may hold the roads' or rails' own edges: each moves once in a pass)
                    int pass = LaneEdge.NewShiftPass();
                    roads.Shift(shift, _origin.Frame, pass);
                    rails.Shift(shift, _origin.Frame, pass);
                    walks?.Shift(shift, _origin.Frame, pass);
                    rides?.Shift(shift, _origin.Frame, pass);
                    trams?.Shift(shift, _origin.Frame, pass);
                }
                _roads = roads;
                _rails = rails;
                (_walks, _rides, _tramLines, _modesBuilt) = (walks, rides, trams, wanted);
                built();
                _building = false;
            }).CallDeferred();
        }
        catch (Exception x)
        {
            GD.PushError($"[traffic] building the graphs around {here} failed: {x}");
            // (not tried again until the view moves on: a broken tile would fail every frame)
            Callable.From(() => { if (epoch != _epoch) return; built(); _building = false; }).CallDeferred();
        }
    }

    // ---- the loop ------------------------------------------------------------------------

    /// <summary>
    /// Whether the vehicles are drawn and solid (#2062 P1): a client's traffic, offline or online. False for a simulation
    /// nobody looks at here (the server's, P2): every unit a bare <see cref="Node3D"/> with no mesh and no body, so moving
    /// it costs next to nothing (55 % of a car's step was the engine moving a drawn, solid unit: plan section 2.1).
    /// </summary>
    public bool Drawn { get; init; } = true;

    /// <summary>
    /// Several foci (#2062 P1: a server region's players and bots), in this traffic's world: cars and trains spawn round one of
    /// them drawn by its share of their union (<see cref="TrafficRings.Shares"/>, recomputed once a second) and are culled only
    /// past every one. Null: the one <see cref="Focus"/> (a client's camera), exactly as before. The walkers', riders' and trams'
    /// spawns stay round <see cref="Focus"/> for now.
    /// </summary>
    public Func<IReadOnlyList<Vector3>>? Foci { get; set; }

    /// <summary>The cars wanted, if not the settings' density (#2062 P1: the server's per-region budget).</summary>
    public Func<int>? CarBudget { get; set; }

    /// <summary>
    /// Only the junction rules for its guests (#2248: a server without <c>--servertraffic</c>, its bots at the wheel): no cars, trains,
    /// walkers, riders, trams or buses of its own.
    /// </summary>
    public bool RulesOnly { get; set; }

    /// <summary>
    /// The lane graphs are handed in (<see cref="UseGraphs"/>: the server builds them per region, <c>ServerTrafficGraphs</c>)
    /// instead of built round <see cref="Focus"/>.
    /// </summary>
    public bool ExternalGraphs { get; private set; }

    /// <summary>
    /// The car, rail and tram graphs to drive on, built elsewhere in this traffic's frame (#2062 P1, trams P4); vehicles on older
    /// graphs drive on. The tram lines are mapped onto the tram graph as a client's are (<c>PrepareBuses</c>).
    /// </summary>
    public void UseGraphs(LaneGraph roads, LaneGraph rails, LaneGraph? trams = null)
    {
        ExternalGraphs = true;
        _roads = roads;
        _rails = rails;
        if (trams is not null) _tramLines = trams;
    }

    private readonly List<Vector3> _foci = new();
    private float[] _shares = System.Array.Empty<float>();
    private double _sharesAt = double.NegativeInfinity;

    /// <summary>This tick's foci: <see cref="Foci"/>'s, or the one focus; their shares once a second.</summary>
    private void RefreshFoci(Vector3 focus)
    {
        _foci.Clear();
        if (Foci?.Invoke() is { Count: > 0 } many) _foci.AddRange(many);
        else _foci.Add(focus);
        if (Foci == null || _now - _sharesAt < 1.0 && _shares.Length == _foci.Count) return;
        _sharesAt = _now;
        var flat = new Vector2[_foci.Count];
        for (int i = 0; i < flat.Length; i++) flat[i] = new Vector2(_foci[i].X, _foci[i].Z);
        _shares = TrafficRings.Shares(flat, CarDespawn);
    }

    /// <summary>The focus a spawn goes round: the one focus, or one of several drawn by its share (only then is the RNG drawn).</summary>
    private Vector3 SpawnFocus(Vector3 focus)
    {
        if (Foci == null || _foci.Count < 2 || _shares.Length != _foci.Count) return _foci.Count > 0 ? _foci[0] : focus;
        int k = TrafficRings.PickFocus(_rng, _shares);
        return k >= 0 ? _foci[k] : _foci[0];
    }

    /// <summary>The signals' clock this tick (<see cref="Terrain.SignalLamps.Clock"/>), read once (#2062 P1: 17 % of a car's step was reading it per call).</summary>
    private double _signalNow;

    /// <summary>
    /// Physics ticks a step (#2062 P2: the server's simulation steps at 30 Hz, every 2nd tick, its step the ticks' time
    /// together); 1, every tick, a client's.
    /// </summary>
    public int TickEvery { get; init; } = 1;

    /// <summary>The simulation clock's time of the last step: the time the cars' state is at (#2062 P3 stamps what it sends with it).</summary>
    public double SteppedAt { get; private set; }

    /// <summary>
    /// Step by the simulation clock (<c>ClockSync.SimNow</c>) instead of the physics ticks' time (#2062 P3): the server's sims,
    /// whose state the clients draw at that clock's now. A stalled server runs fewer physics ticks than its clock (Godot caps
    /// the catch-up), so its cars fell behind the time they were stamped with and every client drew them up to a second ahead.
    /// A step is at most <see cref="MaxClockStep"/> s: after a longer stall the sim catches up that much a step, its state
    /// stamped with the time it has reached.
    /// </summary>
    public bool ClockSteps { get; init; }
    public const double MaxClockStep = 0.25;

    /// <summary>With <see cref="ClockSteps"/>: how far the sim's time is behind the clock after its last step (s), 0 unless it is catching up after a stall.</summary>
    public double ClockBehind { get; private set; }
    private double _clockAt = double.NaN;
    private int _tickPhase;
    private double _tickCarry;

    public override void _PhysicsProcess(double delta)
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        _tStep = _tCull = _tRest = 0;
        Tick(delta);
        CostTick(t0);   // #2717 --carcount: the cost split
        // a server's sim (#2062): its step in the server's frame costs (--serverstats)
        if (!Drawn) Net.ServerStats.Ran("traffic sim", t0);
    }

    private void Tick(double delta)
    {
        if (TickEvery > 1)
        {
            _tickCarry += delta;
            if (++_tickPhase % TickEvery != 0) return;
            delta = _tickCarry;
            _tickCarry = 0;
        }
        if (ClockSteps)
        {
            double clock = Net.ClockSync.SimNow;
            if (clock <= _clockAt) return;   // a paused clock (or one read twice in a millisecond): no step
            // after a stall the sim's own time lags the clock: it catches up a capped step at a time, and its state is stamped
            // with the time it is at (SteppedAt), never the clock's
            delta = double.IsNaN(_clockAt) ? delta : Math.Min(clock - _clockAt, MaxClockStep);
            _clockAt = double.IsNaN(_clockAt) ? clock : _clockAt + delta;
            ClockBehind = clock - _clockAt;
        }
        float dt = (float)delta;
        if (Focus?.Invoke() is not { } focus) return;
        if (!ExternalGraphs) RebuildIfMoved(focus);
        if (_roads == null || _rails == null) return;
        _signalNow = Terrain.SignalLamps.Clock();
        SteppedAt = ClockSteps ? _clockAt : Net.ClockSync.SimNow;
        RefreshFoci(focus);
        PrintCarCount(focus);
        long whole = Core.CpuClock.Now();

        var s = GameSettings.Current;
        float night = DayNight.Instance?.Night ?? 0f;
        RefreshPieces();   // #2717: where the cars spawn, and how much road the view has
        int wantCars = RulesOnly ? 0 : CarBudget?.Invoke() ?? Mathf.RoundToInt(s.TrafficCars * Mathf.Lerp(1f, 0.45f, night) * PlaceFactor);
        int wantTrains = RulesOnly ? 0 : TrainTarget ?? (s.Trains ? 3 : 0);

        if (_refill)
        {
            for (int i = 0; i < wantCars && _cars.Count < wantCars; i++) SpawnCarOnPiece(focus, true, Obstacles?.Invoke());
            _refill = false;   // after: a refill's cars are not counted as appearing in view (#2717)
        }
        _spawnTimer -= dt;
        if (_spawnTimer <= 0)
        {
            _spawnTimer = 0.25;
            // first fill anywhere out of arm's reach; after that only out of sight range (in a town never in view: #2717)
            bool filling = _cars.Count < wantCars / 2 && !InTown;
            // in a town the cars leave round the corners, a few a second: a burst for the shortfall, each spot hidden (#2717)
            int burst = InTown ? Math.Clamp((wantCars - _cars.Count) / 6, 1, 8) : 1;
            long spawnAt = CarCountOn ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            for (int b = 0; b < burst && !GeneratorsOnly && _cars.Count < wantCars; b++) SpawnCarOnPiece(focus, filling, Obstacles?.Invoke());
            if (CarCountOn) SpawnStepMs = Math.Max(SpawnStepMs, (System.Diagnostics.Stopwatch.GetTimestamp() - spawnAt) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
            if (_trains.Count < wantTrains) SpawnTrain(SpawnFocus(focus));
        }

        StepEndpoints(dt, focus);

        // one list for the traffic's life, refilled each tick (#221)
        var obstacles = _obstacles;
        obstacles.Clear();
        if (Obstacles?.Invoke() is { } seen) obstacles.AddRange(seen);
        _tStep = CostNow();
        long tick = System.Diagnostics.Stopwatch.GetTimestamp(), tickCpu = Core.CpuClock.Now();
        PrepareBuses();
        _byX.Clear();
        _byX.AddRange(_cars);
        _byX.AddRange(_buses);
        _byX.Sort(ByX);
        // the walkers, riders and trams where they are now, for the cars to mind (#1060; none without the modes)
        CollectCrossers();
        DoubledNow = 0;
        _now += dt;
        long carsAt = CostNow();
        StepCars(dt, obstacles);
        _costCars += CostNow() - carsAt;
        foreach (var bus in _buses) StepCar(bus, dt, obstacles);
        AuditTurns(dt);
        StepGuests(dt, obstacles);   // #2248: bots at the wheel, through the same junction step
        DoubledMost = Math.Max(DoubledMost, DoubledNow);
        SignalTrains(dt);   // #2063 phase 6: each train's limit from the signal ahead
        foreach (var train in _trains) StepTrain(train, dt);
        _tickCars += _cars.Count;
        _tickUs[_ticks++ % _tickUs.Length] = (float)((System.Diagnostics.Stopwatch.GetTimestamp() - tick) * 1e6 / System.Diagnostics.Stopwatch.Frequency);
        _modeUs[(int)MoverKind.Train] += Core.CpuClock.Us(Core.CpuClock.Now() - tickCpu);   // (#2062: the car and train steps in CPU time)

        long cullAt = CostNow();
        _tCull = cullAt;
        Cull(_cars, _foci[0], CarDespawn, GeneratorsOnly ? int.MaxValue : wantCars);
        CullTown(wantCars);   // #2717: a town's cars thinned only well over the want, the far ones first
        _costCull += CostNow() - cullAt;
        _tRest = CostNow();
        // the timetabled buses (#2064): spawned where their trips run, dropped at the terminus
        StepBuses(focus);   // (and the timetabled trams, #2070: each mode only with its maps or vehicles)
        // the modes beyond cars and trains (#1060): walkers, riders, trams, each on its own graph
        // (the test world's walkers and riders come from its endpoints alone, #1134: no graph to spawn on, none culled for number)
        long mode = Core.CpuClock.Now();
        if (_walks is not null || _walkers.Count > 0)
        {
            int wantWalkers = GeneratorsOnly ? int.MaxValue : WantWalkers(focus, night);
            StepMovers(MoverKind.Walker, GeneratorsOnly ? null : _walks, focus, dt, wantWalkers);
            if (!GeneratorsOnly) KeepCrowdNear(focus, wantWalkers);
        }
        mode = ModeTime(MoverKind.Walker, mode, _walkers.Count);
        if (_rides is not null || _riders.Count > 0)
            StepMovers(MoverKind.Rider, GeneratorsOnly ? null : _rides, focus, dt, GeneratorsOnly ? int.MaxValue : Want(MoverKind.Rider, night));
        mode = ModeTime(MoverKind.Rider, mode, _riders.Count);
        if (!_tramsFromServer && (_tramLines is not null || _trams.Count > 0)) StepTrams(focus, dt, Want(MoverKind.Tram, night));
        ModeTime(MoverKind.Tram, mode, _trams.Count);
        StepDebugDraw(delta);
        StepBusDebug(delta);
        Cull(_trains, _foci[0], TrainDespawn, wantTrains);
        ModeTime(MoverKind.Car, whole, _cars.Count);   // (the whole tick, spawns and culls included, #2062)
    }

    /// <summary>The cost of the last ticks' car and train steps, µs (#353, <c>perf-traffic-tick</c>): a ring, read by <c>--trafficcheck</c>.</summary>
    private readonly float[] _tickUs = new float[8192];
    private int _ticks;
    private long _tickCars;

    /// <summary>Forgets the ticks measured so far (the probe starts measuring once the cars are spawned).</summary>
    public void ResetTickCost() { _ticks = 0; _tickCars = 0; Array.Clear(_modeUs); Array.Clear(_modeCount); _modeTicks = 0; }

    // #2062 phase 1: per mode the summed step µs of the thread's CPU time (Core.CpuClock) and movers over the ticks (walkers,
    // riders, trams); Car's slot holds the whole tick, Train's the car and train steps (the wall-clock TickCost's block)
    private readonly double[] _modeUs = new double[5];
    private readonly long[] _modeCount = new long[5];
    private long _modeTicks;

    private long ModeTime(MoverKind kind, long from, int count)
    {
        long now = Core.CpuClock.Now();
        _modeUs[(int)kind] += Core.CpuClock.Us(now - from);
        _modeCount[(int)kind] += count;
        if (kind == MoverKind.Car) _modeTicks++;
        return now;
    }

    /// <summary>Per mode (walkers, riders, trams; Car = the whole tick, Train = the car and train steps), the mean CPU µs a tick and the mean movers over the measured ticks (#2062).</summary>
    public (double Us, double Count) ModeCost(MoverKind kind) => _modeTicks == 0 ? (0, 0)
        : (_modeUs[(int)kind] / _modeTicks, _modeCount[(int)kind] / (double)_modeTicks);

    /// <summary>Mean, median and 99th percentile of the measured ticks, µs, how many, and the mean number of cars over them.</summary>
    public (float Mean, float P50, float P99, int Ticks, float Cars) TickCost()
    {
        int n = Math.Min(_ticks, _tickUs.Length);
        if (n == 0) return (0f, 0f, 0f, 0, 0f);
        var sorted = _tickUs[..n];
        Array.Sort(sorted);
        return (sorted.Average(), sorted[n / 2], sorted[Math.Min(n - 1, (int)(n * 0.99f))], n, _tickCars / (float)Math.Max(1, _ticks));
    }

    private void Cull(List<Vehicle> list, Vector3 focus, float range, int want)
    {
        for (int i = list.Count - 1; i >= 0; i--)
        {
            var v = list[i];
            if (v.Bus is not null) continue;   // a timetabled tram (#2070): its line drops it (StepBuses)
            // the nearest focus (one, as a client has, unless several are given: #2062 P1)
            float d = new Vector2(v.Head.X - focus.X, v.Head.Z - focus.Z).Length();
            for (int k = 1; k < _foci.Count; k++)
                d = Mathf.Min(d, new Vector2(v.Head.X - _foci[k].X, v.Head.Z - _foci[k].Z).Length());
            // too many: the far ones go; a stuck one too, in a town only once out of sight (#2717: one taken in view after 90 s
            // was a car vanishing before the player's eyes; the queue count shows whether any stands for good)
            bool town = list == _cars && InTown;
            bool stuck = v.Stuck > 20f && (!town || Hidden(v.Head));
            // (a town thins its own, CullTown)
            if (d > range || stuck || (!town && list.Count > want && d > range * 0.6f))
            {
                if (list == _cars) Removed[(int)(d > range ? RemoveWhy.Range : stuck ? RemoveWhy.Stuck : RemoveWhy.TooMany)]++;
                if (v.Stuck > 20f)
                {
                    int kind = list == _trams ? (int)MoverKind.Tram : list == _trains ? (int)MoverKind.Train : (int)MoverKind.Car;
                    if (StuckDropped[kind]++ < 12 && v.FromEndpoint)
                    {
                        var (se, sn) = _origin.ToLv95(v.Head);
                        GD.Print($"[traffic] dropped a stuck {(MoverKind)kind} from endpoint #{v.FromId} at {se:F0},{sn:F0} ({v.Route.Edge.Class}, to #{v.ToId})");
                    }
                }
                if (CarCountOn && town && !Hidden(v.Head))
                {
                    VanishedInView++;   // #2717: should stay 0 in a town
                    var (ve, vn) = _origin.ToLv95(v.Head);
                    GD.Print(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                        $"[traffic] a car vanished in view at {ve:F0},{vn:F0}, {d:F0} m off: {(d > range ? "past the range" : stuck ? $"stuck {v.Stuck:F0} s" : "too many")}"));
                }
                foreach (var u in v.Units) _byBody.Remove(u.GetInstanceId());
                if (v.FromEndpoint) _generatedLive--;
                v.Free();
                list.RemoveAt(i);
            }
        }
    }

    // ---- cars ----------------------------------------------------------------------------

    private static float CruiseSpeed(RoadClass c) => c switch
    {
        RoadClass.Motorway => 33f, RoadClass.Expressway => 27f, RoadClass.Ramp => 17f,
        RoadClass.Major => 21f, RoadClass.Road => 16f, RoadClass.Minor => 12f, _ => 8f,
    };

    /// <summary>Busier roads get more of the cars, as they do.</summary>
    // (never on a junction path: a car out of thin air inside a junction cuts across those with a green light, #854)
    // (#2229: a lane under a counted stretch takes the count's share instead of its class's)
    private static float CarWeight(LaneEdge e) => e.Connector || e.BusOnly ? 0f : TrafficCounts.Weight(e.Aadt, e.Class switch   // (#1107: none on a bus-only road)
    {
        RoadClass.Motorway or RoadClass.Expressway => 1f, RoadClass.Major => 0.9f,
        RoadClass.Road => 0.7f, RoadClass.Ramp => 0.5f, RoadClass.Minor => 0.35f, _ => 0.12f,
    });

    /// <summary>
    /// <c>--trafficcheck --at</c> (#353): one more car within <paramref name="within"/> m of a point, while there are
    /// fewer than the settings ask, so a junction there sees traffic before the 40 s are up.
    /// </summary>
    /// <summary>The probe's extra cars appear at least this far from its point (m): out of its camera's view (#854).</summary>
    private const float ProbeSpawnMin = 120f;

    /// <summary>A car appears no nearer another than this (m): the 10 m it was put one in front of a car at 50 km/h, too close to stop (#854).</summary>
    private const float SpawnClear = 30f;

    public void SpawnNear(Vector3 at, float within)
    {
        if (_roads is not null && _cars.Count < GameSettings.Current.TrafficCars) SpawnCar(at, ProbeSpawnMin, Obstacles?.Invoke(), within);
    }

    private void SpawnCar(Vector3 focus, float minDist, IEnumerable<(Vector3 Pos, Vector3 Vel)>? obstacles, float maxDist = CarSpawnMax)
    {
        if (_roads!.RandomSpot(_rng, focus, minDist, maxDist, CarWeight) is not var (edge, arc)) return;
        PlaceCar(edge, arc, obstacles);
    }

    /// <summary>
    /// A car on a piece of road drawn by its weighted length within the drawn range (#2717: a lane picked at random, then a spot,
    /// put most cars out where nobody saw them and as many on a 20 m stub as on a 500 m avenue); the old draw round one focus
    /// while no piece is cut yet.
    /// </summary>
    private void SpawnCarOnPiece(Vector3 focus, bool filling, IEnumerable<(Vector3 Pos, Vector3 Vel)>? obstacles)
    {
        if (PieceSpot(filling) is var (edge, arc)) PlaceCar(edge, arc, obstacles);
        else if (_pieces.Count == 0) SpawnCar(SpawnFocus(focus), filling ? CarNear : CarSpawnMin, obstacles);
    }

    private void PlaceCar(LaneEdge edge, float arc, IEnumerable<(Vector3 Pos, Vector3 Vel)>? obstacles)
    {
        // never out of thin air beside a player: a car filled in 5 m in front of a racer is a crash. 60 m
        // and the 4 s a fast one covers: at 150 km/h 60 m is 1.4 s, less than a racer needs to see it and stop (#159)
        var (spot, _) = edge.Sample(arc);
        if (obstacles != null && obstacles.Any(o => new Vector2(o.Pos.X - spot.X, o.Pos.Z - spot.Z).Length() < 60f + 4f * new Vector2(o.Vel.X, o.Vel.Z).Length())) return;
        // nor on top of another car, or so close in front of one that it cannot stop: two filled in on one spot drove as one (#854)
        foreach (var c in _cars)
            if (new Vector2(c.Head.X - spot.X, c.Head.Z - spot.Z).LengthSquared() < SpawnClear * SpawnClear) return;
        bool forward = edge.OneWay switch { 1 => true, -1 => false, _ => _rng.Next(2) == 0 };
        AddCar(new Route(edge, forward, forward ? arc : edge.Length - arc));
    }

    private void AddCar(Route route)
    {
        // one of the player's own models (#2746), by how common it is in this country and on this road
        ushort look = TrafficCars.Pick(Rules.Id, route.Edge.Class, _rng.NextDouble(), _rng.Next());
        var model = TrafficCars.Models[TrafficCars.ModelOf(look)];
        uint habit = (uint)_rng.Next();
        var drawn = Drawn ? TrafficCar.Create(look, CarDrawn, habit) : null;
        var v = new Vehicle(route, CruiseSpeed(route.Edge.Class) * 0.8f, new[] { 0f }, new[] { drawn?.Node ?? new Node3D() })
        {
            Reaction = 0.5f + 0.5f * (float)_rng.NextDouble(), Habit = habit, UnitHalf = model.HalfBase,
            // a pickup is longer than the others: the cars keep that much further off it
            Extra = Mathf.Max(0f, model.Front - CarFront), ExtraBack = Mathf.Max(0f, model.Back - CarFront),
        };
        (v.Look, v.Drawn) = (look, drawn);
        v.Trail = new Vector3[24];
        v.SpawnedAt = _now;
        AddVehicle(v);
        _cars.Add(v);
        if (CarCountOn && InTown && !_refill && !Hidden(v.Head)) AppearedInView++;   // #2717: should stay 0 in a town
    }

    /// <summary>
    /// <c>--trafficcheck --feed</c> (#353, the queue capture only): one more car on the road into
    /// <paramref name="approach"/>, <paramref name="from"/> to <paramref name="to"/> m before its
    /// line (back over the junctions upstream where its edge is shorter), its route already through
    /// the approach; none while there are as many cars as the settings ask, or a car within <see cref="SpawnClear"/> m of the spot.
    /// With <paramref name="move"/>, the car takes a path with that move at the approach's junction (#854, <c>--feed-turns</c>).
    /// </summary>
    public bool SpawnInto(LaneApproach approach, float from, float to, SignalMoves move = SignalMoves.None)
    {
        if (_roads is null || _cars.Count >= GameSettings.Current.TrafficCars) { FeedFails[0]++; return false; }
        foreach (var e in _roads.Edges)
        {
            bool atEnd = e.ApproachAtEnd?.Approach == approach;
            if (!atEnd && e.ApproachAtStart?.Approach != approach) continue;
            // a few spots tried: the first is often near a car already (#854: 189 of 225 feeds at J10 found none)
            for (int attempt = 0; attempt < FeedTries; attempt++)
            {
            float before = from + (float)_rng.NextDouble() * (to - from);
            // the legs back from the approach's edge, in the order they are driven; the line is
            // `behind` m from the start of the first
            var legs = new List<(LaneEdge Edge, bool Forward)> { (e, atEnd) };
            float behind = e.Length - (atEnd ? e.ApproachAtEnd : e.ApproachAtStart)!.Value.StopBack;
            while (behind < before && legs.Count < 8)
            {
                var (first, forward) = legs[0];
                var options = _roads.Entering(forward ? first.KeyStart : first.KeyEnd).Where(o => o.Edge != first).ToList();
                if (options.Count == 0) break;
                var pick = options[_rng.Next(options.Count)];
                legs.Insert(0, pick);
                behind += pick.Edge.Length;
            }
            if (behind < from) { FeedFails[1]++; continue; }
            var route = new Route(legs[0].Edge, legs[0].Forward, Mathf.Max(0f, behind - before));
            for (int i = 1; i < legs.Count; i++) route.Legs.Add(legs[i]);
            var (spot, way) = route.At(0f);
            // room for it on its way (#854: the 30 m round any car, oncoming and leaving ones too, let few in): none within a car
            // of the spot, none coming up behind it within 30 m, and from one ahead going its way it starts no faster than it can
            // still brake from
            float speed = CruiseSpeed(route.Edge.Class) * 0.8f;
            bool room = true;
            foreach (var c in _cars)
            {
                var d = c.Head - spot;
                if (new Vector2(d.X, d.Z).LengthSquared() < 8f * 8f) { room = false; break; }
                if (c.Route.At(0).Dir.Dot(way) < 0.5f) continue;
                float along = d.Dot(way);
                if (Mathf.Abs(along) > 60f || (d - way * along).Length() > 6f) continue;
                if (along < 0f && along > -SpawnClear) { room = false; break; }
                if (along > 0f) speed = Mathf.Min(speed, Mathf.Sqrt(c.Speed * c.Speed + 2f * 4f * Mathf.Max(0f, along - 9f)));
            }
            if (!room) { FeedFails[2]++; continue; }
            AddCar(route);
            _cars[^1].Speed = speed;
            _cars[^1].Wants = (approach, move);
            return true;
            }
            return false;
        }
        return false;
    }

    /// <summary>Spots <see cref="SpawnInto"/> tries before it gives up.</summary>
    private const int FeedTries = 6;

    /// <summary><c>--trafficcheck</c> (#854): the cars within <paramref name="radius"/> m of a point.</summary>
    public int CarsWithin(Vector3 at, float radius) => _cars.Count(c => MathX.Flat(c.Head - at).Length() < radius);

    /// <summary>Braking a traffic driver plans with, m/s²: the speed from which it stops within <paramref name="gap"/> m.</summary>
    private static float StopWithin(float gap) => Mathf.Sqrt(2f * 4f * Mathf.Max(0f, gap));

    /// <summary>
    /// The cars by east-west position, for the gap to the car ahead: a car looks only at those
    /// within <see cref="GapWindow"/> m of it that way instead of at every car (O(n²) at traffic
    /// 150, #221). The window is the <see cref="FollowLook"/> m it looks ahead with room for a tick's travel.
    /// </summary>
    private readonly List<Vehicle> _byX = new();
    private static readonly Comparer<Vehicle> ByX = Comparer<Vehicle>.Create((a, b) => a.Head.X.CompareTo(b.Head.X));
    private const float GapWindow = FollowLook + 5f;

    /// <summary>How far ahead a car looks for the one it follows (m): 40 was under the 37 m it takes to stop from 75 km/h (#854).</summary>
    private const float FollowLook = 70f;

    /// <summary>
    /// (#2717) How far ahead a car waits for one still across its way, turning into its lane or crossing it (m): the 8 m it takes to
    /// stop from 30 km/h and a queue's spacing. Further out the one crossing is gone by the time it gets there.
    /// </summary>
    private const float CrossLook = 15f;

    /// <summary>
    /// (#2717) Whether <paramref name="car"/> goes first past <paramref name="other"/> crossing its way: <paramref name="other"/>,
    /// heading <paramref name="otherDir"/>, has it (<paramref name="toCar"/> from it) on its line within <see cref="CrossLook"/> m ahead
    /// too, and <paramref name="car"/> has the higher habit. Two crossing each other's line both waiting stood for good.
    /// </summary>
    private static bool GoesFirst(Vehicle other, Vector3 otherDir, Vector3 toCar, Vehicle car)
    {
        float along = toCar.Dot(otherDir);
        if (along < 1f || along >= CrossLook) return false;
        return MathX.Flat(toCar - otherDir * along).Length() <= AheadWidth && car.Habit > other.Habit;
    }

    /// <summary>How far apart cars stand in a queue, middle to middle (m).</summary>
    private const float QueueSpacing = 7.5f;

    /// <summary>A car further than this sideways from the line ahead is not in the way (m): a body's width and a little.</summary>
    private const float AheadWidth = 2.0f;

    /// <summary>How far a car's front stands before its middle (m): half a van's 5 m.</summary>
    private const float CarFront = 2.5f;

    /// <summary>Two cars' lines further apart than this are in two lanes (m): a body's 1.9 m and a little (#1172, the box rule's lanes).</summary>
    private const float LaneApart = 2.0f;

    /// <summary>Two cars whose middles are closer than this along the way are side by side (m), not one behind the other (#1172).</summary>
    private const float SideBySide = 2.0f;
    private readonly Vehicle _xKey = new(0f);

    /// <summary>This car's road from 80 m behind to 120 m ahead, every 4 m (<see cref="Behind"/> is the index of the car).</summary>
    private readonly Vector3[] _roadPos = new Vector3[51], _roadDir = new Vector3[51];
    private const int Behind = 20;

    /// <summary>
    /// (#2717) Beyond this distance from every focus a car is stepped every few ticks, with their time together. A town's 88 cars
    /// are mostly specks this far out (76 of 88 at Servette); stepped at 60 Hz their steering was the dearest part of the tick, and
    /// the slower frames then ran more physics ticks each (2.4 at main, 3.5 here at Lausanne). Out there nobody sees a car move by
    /// a metre more or less: the speck level of <see cref="UnitSport.Avatar.CarLevels"/> starts at the same distance.
    /// </summary>
    public const float ThinStepFrom = 190f;

    /// <summary>The longest step a far car gets (s): 20 Hz, at town speeds under a metre a step.</summary>
    public const float ThinStepMost = 0.05f;

    private int _thinPhase;

    /// <summary>Whether a car this far out is stepped every few ticks; off in the rules checks, which step one car at a time.</summary>
    public bool ThinFarSteps { get; init; } = true;

    private void StepCars(float dt, List<(Vector3 Pos, Vector3 Vel)> obstacles)
    {
        int every = ThinFarSteps && dt > 0f ? Math.Max(1, Mathf.RoundToInt(ThinStepMost / dt)) : 1;
        _thinPhase++;
        foreach (var car in _cars)
        {
            float step = dt + car.Unstepped;
            if (every > 1 && FarFromFoci(car.Head) && (car.Habit + (uint)_thinPhase) % (uint)every != 0)
            {
                car.Unstepped = step;
                continue;
            }
            car.Unstepped = 0f;
            StepCar(car, step, obstacles);
        }
        EndOverlaps();
    }

    private bool FarFromFoci(Vector3 p)
    {
        const float far = ThinStepFrom * ThinStepFrom;
        foreach (var f in _foci)
        {
            float dx = p.X - f.X, dz = p.Z - f.Z;
            if (dx * dx + dz * dz < far) return false;
        }
        return true;
    }

    /// <summary>
    /// One car, one step: cruise for the road, slow for bends and for the car ahead, and around a
    /// race behave like a driver who has seen it coming (#85) —
    /// <list type="bullet">
    /// <item>something fast closing from behind: pull over to the right edge and slow down, so it can
    /// pass (marked <see cref="Vehicle.Yield"/>: a racer may pass it anywhere it fits);</item>
    /// <item>something coming the other way: pull over; on a narrow road crawl, and stop, tucked in,
    /// if it will be in this car's lane when they meet;</item>
    /// <item>at a junction: stay short of it while someone fast is about to pass through it — never
    /// pull out in front of a racer;</item>
    /// <item>something standing in its lane: stop behind it, pulled over; still there after 5 s (a racer is reset after 10),
    /// turn round and leave (one waits, one goes: nobody waits for the other forever).</item>
    /// </list>
    /// </summary>
    private void StepCar(Vehicle car, float dt, List<(Vector3 Pos, Vector3 Vel)> obstacles)
    {
        car.Route.Plan(ApproachLookAhead + 20f, leg => NextRoad(leg, car));
        var (pos, dir) = car.Route.At(0);
        var edge = car.Route.Edge;
        float cruise = CruiseSpeed(edge.Class);
        float target = cruise;
        // (#2381) which rule set the target last, for the stall log (TRAFFICWHY=E,N): constant strings, no allocation
        (car.LimitPrev, car.LimitOtherPrev) = (car.LimitBy, car.LimitOther);
        car.LimitBy = "cruise";
        car.LimitOther = null;
        void Cap(float v, string why, Vehicle? by = null)
        {
            if (v < target) { target = v; car.LimitBy = why; car.LimitOther = by; }
        }

        // slow for the bend ahead: its radius ~ 18 m over the turn, at the sideways acceleration the lights are timed for (#979)
        var (_, aheadDir) = car.Route.At(-18f);
        float turn = Mathf.Acos(Mathf.Clamp(dir.Dot(aheadDir), -1f, 1f));
        if (turn > 0.05f) Cap((float)Terrain.Format.TurnSpeed.Of(18f / turn), "bend");

        // keep a gap to the car ahead in its lane, going its way. Measured from the centreline, a car
        // coming the other way in the other lane (1.5 m over) counted as "in the lane": two met nose to
        // nose, stopped for each other for good and blocked the whole road — racers stopped behind
        // both (#85)
        // only the cars within reach east-west (sorted at the start of the tick; none moves a metre in one)
        _xKey.Head.X = car.Head.X - GapWindow;
        int from = _byX.BinarySearch(_xKey, ByX);
        var rightOf = new Vector3(-dir.Z, 0f, dir.X).Normalized();   // right of its way, as Vehicle.Place offsets the lane
        // a car alongside on the side it is easing over to (#854): it holds its line until there is room, or it slid onto it
        float sideTaken = 0f, easing = car.LaneWanted - car.Lane;
        bool queued = false, overlapping = false;
        // the nearest car ahead in its way that stands or crawls: the tail of the queue it joins (#1172: its lane changes are planned to
        // end there, not at the line; a car only moves over while it rolls, so one that reached the tail first kept its lane)
        float tailAhead = float.MaxValue;
        // (#2299) the nearest car ahead in its way that the filter below skipped, for the contact and overlap lines
        car.SkipNow = SkipNote.None;
        // the nearest car coming the other way on a narrow carriageway the two pass on, moved over (#1180): how far ahead, and how
        // far right of this car it is (its middle's)
        bool squeezes = Narrow(edge) && NarrowPass.Fits(edge.Width);
        float meetAhead = float.MaxValue, meetAcross = 0f;
        for (int o = from < 0 ? ~from : from; o < _byX.Count && _byX[o].Head.X <= car.Head.X + GapWindow; o++)
        {
            var other = _byX[o];
            if (other == car) continue;
            var d = other.Head - car.Head;
            NoteBodies(car, other, dir, d);
            float along = d.Dot(dir);
            // (until its tail is past: its body beside this one's from 6 m ahead to 6 m behind)
            if (squeezes && along > -6f && along < NarrowPass.Look && along < meetAhead && Mathf.Abs(d.Y) < 3f
                && d.Dot(rightOf) is var meetSide && meetSide < 0.5f && meetSide > -(edge.Width + 2f) && other.Route.At(0).Dir.Dot(dir) < -0.7f)
                (meetAhead, meetAcross) = (along, meetSide);
            // (#1134, the user's two cars at a lane split: also one coming up behind in the lane it moves into, close enough to be
            // driven into: it waits for a gap that holds it, from 8 m behind to 6 m ahead of it)
            if (along > -8f && along < 6f && Mathf.Abs(easing) > 0.05f && d.Dot(rightOf) is var beside && Mathf.Abs(beside) < 3.2f
                && Mathf.Sign(beside) == Mathf.Sign(easing) && Mathf.Abs(beside) > 0.4f && Mathf.Abs(d.Y) < 3f && other.Route.At(0).Dir.Dot(dir) > 0.3f)
                sideTaken = Mathf.Sign(easing);
            // closer than a metre: the one behind (on one spot, the one with the lower habit) waits as if the other were just
            // ahead. Skipping it, as it did, a car that got that close drove on through the queue, or the two as one (#854)
            if (along > -1f && along < 1f && car.Habit < other.Habit && (d - dir * along).Length() < 1f)
            {
                DoubledNow++;
                if (LogSteps && _doubledLogged++ < 40)
                    GD.Print(FormattableString.Invariant($"[onespot] at {car.Head.X:F1},{car.Head.Z:F1}: two cars within 1 m, {car.Speed * 3.6f:F0} and {other.Speed * 3.6f:F0} km/h, on a path {car.Route.Edge.Path is not null}/{other.Route.Edge.Path is not null}, lines {car.Lane:F2}/{other.Lane:F2}, strips {car.Strip}/{other.Strip}, turns {car.Turn}/{other.Turn}"));
            }
            // (#1134: two standing body on body, the probe's overlap watch)
            if (car.Speed < 0.3f && other.Speed < 0.3f && Mathf.Abs(d.Dot(dir)) < 3.5f && Mathf.Abs(d.Dot(rightOf)) < 1.7f && Mathf.Abs(d.Y) < 3f)
                (overlapping, car.OverlapWith) = (true, other);
            // (#1172) the first time one rolls onto a car ahead of it, body on body: what each was doing then
            if (car.Speed >= 0.3f && d.Dot(dir) > 0f && d.Dot(dir) < 4f && Mathf.Abs(d.Dot(rightOf)) < 1.7f && Mathf.Abs(d.Y) < 3f && other.Route.At(0).Dir.Dot(dir) > 0.3f
                && !car.ContactLogged && ContactsLogged < 40)
            {
                car.ContactLogged = true;
                ContactsLogged++;
                var (ce, cn) = _origin.ToLv95(car.Head);
                GD.Print($"[traffic] contact at {ce:F0},{cn:F0}: behind v {car.Speed:F1} lane {car.Lane:F2}/{car.LaneWanted:F2}/aim {car.LaneAim:F2} step {car.StepTarget:F2} idx {car.LaneIndex} strip {car.Strip} turn {car.Turn} habit {car.Habit % 1000} edge {car.Route.Edge.GetHashCode() % 10000} arc {car.Route.Arc:F1}"
                    + $"; ahead v {other.Speed:F1} lane {other.Lane:F2}/{other.LaneWanted:F2}/aim {other.LaneAim:F2} idx {other.LaneIndex} strip {other.Strip} turn {other.Turn} habit {other.Habit % 1000} edge {other.Route.Edge.GetHashCode() % 10000} arc {other.Route.Arc:F1}"
                    + $"; along {d.Dot(dir):F2} across {d.Dot(rightOf):F2} dirdot {other.Route.At(0).Dir.Dot(dir):F2} t {Core.GameClock.Now:F1}; last tick {car.SkipPrev}, limited by {car.LimitPrev}{(car.LimitOtherPrev == other ? " (this one)" : car.LimitOtherPrev is null ? "" : " (another)")}; moved {car.LastJump:F2} m over its speed from edge {car.LastFrom % 10000}");
            }
            // (#2299) by which one is further back as each sees the other: two on converging edges (Highbury's two lanes joining at
            // a transition) read each other ahead, one 0.8 m in front by its own heading, the other 0.3 m behind but the lower habit,
            // and both waited for good. Taken this way exactly one waits; on one heading it is the same as along > 0 (ties by habit)
            if (along > -1f && along < 1f && (-d).Dot(other.Route.At(0).Dir) is var back && (along > back || along == back && car.Habit < other.Habit)) along = 1f;
            // in the way: within a body's width of its line now, or of the lane it is heading for at the line. One for a turn pocket
            // eases over only in the last metres and met the car standing in it from the side, on top of it (#854). One coming
            // the other way is not in the way, by its direction below
            // (#1172) or of where its lane takes it by the time it gets there: one easing over onto a lane where a car stands (a pocket
            // not open yet rides the through lane, a transition's strip leads onto it) saw it only once within 2 m of its line, 12 m
            // short of it at 40 km/h, and stopped on top of it; or one ahead on a bend or a junction path, measured across its heading now)
            float across = d.Dot(rightOf), toward = car.LaneAim - car.Lane;
            // (#2717) one still across its way, turning into its lane or crossing it close ahead: skipped by its heading, it was driven
            // into as it straightened out in front (the denser town's commonest contact, 4 m apart at 8 m/s). Waited for if it is on
            // this one's line; two that each have the other on their line ahead, the lower habit waits
            var otherDir = other.Route.At(0).Dir;
            float dirDot = otherDir.Dot(dir);
            bool crossingIn = dirDot < 0.3f && dirDot > -0.2f && along >= 1f && along < CrossLook && Mathf.Abs(d.Y) <= 3f
                && (Mathf.Abs(across) <= AheadWidth || OnLineAhead(car, other.Head, d.Length())) && !GoesFirst(other, otherDir, -d, car);
            bool skip = along < 1f || along > FollowLook || Mathf.Abs(d.Y) > 3f || dirDot < 0.3f && !crossingIn
                || !crossingIn && Mathf.Abs(across) > AheadWidth && Mathf.Abs(across - toward) > AheadWidth
                   && !OnLineAhead(car, other.Head, d.Length());
            // (#2299) a car entering a transition drove onto the one standing on it: the nearest car ahead, whatever the filter made of it
            if ((NoteLeaders || CarCountOn) && d.Dot(dir) is var rawAlong && rawAlong > -0.5f && rawAlong < SkipNoteLook && rawAlong < car.SkipNow.Along
                && Mathf.Abs(across) < 6f && Mathf.Abs(d.Y) < 5f)
            {
                var (_, lat, now, then, off) = OnLineAheadWhy(car, other.Head, d.Length());
                car.SkipNow = new SkipNote(rawAlong, across, toward, lat, now, then, off, other.Habit, car.Route.Leg, car.Route.Edge.GetHashCode(),
                    skip, other.Route.At(0).Dir.Dot(dir), d.Y, car.Speed);
            }
            if (skip) continue;
            // side by side, each in the other's way (#1134, the user: two cars at a lane split, one moving over into the other's lane,
            // both stopped for good): only one gives way. The one changing lanes yields to the one keeping its lane; both or neither
            // changing, the lower habit yields. The other drives on as if it were not there
            // (side by side only, in two lanes: in one lane the one behind always waits, else the one ahead was driven into, as at J5b;
            // #1172: and truly beside, middle within SideBySide m of middle: one whose middle is further ahead goes first, the one behind
            // waits. Read up to 5 m, a car ignored one 2-4 m ahead of it as it merged in or two junction paths joined, and drove onto it)
            if (d.Dot(dir) < SideBySide && Mathf.Abs(across) > 1.2f && (-d).Dot(other.Route.At(0).Dir) > -1f)
            {
                bool meMoving = Mathf.Abs(car.LaneWanted - car.Lane) > 0.05f, otherMoving = Mathf.Abs(other.LaneWanted - other.Lane) > 0.05f;
                // (#2717) neither or both changing lanes: the one further back yields, by #2299's measure (each one's middle along the
                // other's heading), the habit only on a tie. By the habit alone, at a merge the one a metre behind drove on into the
                // other as both entered one edge (Servette's commonest contact once the crossing ones waited)
                float mineAlong = d.Dot(dir), theirsAlong = (-d).Dot(otherDir);
                bool further = Mathf.Abs(mineAlong - theirsAlong) > 0.2f ? mineAlong > theirsAlong : car.Habit < other.Habit;
                bool iYield = meMoving != otherMoving ? meMoving : further;
                if (!iYield) continue;
            }
            // standing 7.5 m apart, middle to middle: about 2.5 m between bumpers, as a queue stands (#971: 9 m left 4.5 m)
            // (#2064: a bus's body is longer than a car's at each end, the one ahead's rear and this one's front)
            along -= other.ExtraBack + car.Extra;
            // (#2717) one crossing in goes this one's way only by as much as it heads that way
            float lead = crossingIn ? other.Speed * Mathf.Max(0f, dirDot) : other.Speed;
            Cap(Mathf.Max(0f, lead + (along - QueueSpacing) * 0.6f), crossingIn ? "follow-crossing" : "follow", other);
            // and no faster than it can still shed before the gap (4 m/s², under the 6 it brakes at): the line above alone
            // let one come at a queue at 50 km/h from 40 m, too late to stop (#854)
            Cap(Mathf.Sqrt(lead * lead + 2f * 4f * Mathf.Max(0f, along - QueueSpacing + 1f)), "follow-brake", other);
            if (other.Speed < 2f) tailAhead = Mathf.Min(tailAhead, along);
            // standing right behind one that waits (a red, a gap, a queue of its own): queued, not stuck (#1134: a queue behind a
            // long red reaches past where the cars read the lights, and its back vanished after 20 s)
            // (truly ahead, not one on the same spot: two on one spot each reading the other as ahead would hold each other
            // queued for good, where being dropped as stuck untangles them)
            if (other.Speed < 0.5f && d.Dot(dir) > 2f && along < QueueSpacing + 6f && (other.AtRed || other.RoomHeld || other.NarrowHeld || other.Queued || other.GapWaiting || other.GapHeld)) queued = true;
        }
        // and behind a rider or tram in its lane (#1060: the modes' crossers; +∞ without them): standing behind one, queued too
        // (#1134: a tram at its stop, a rider at a red)
        float behindCrosser = FollowCrossers(car, dir, rightOf, squeezes);
        car.SkipPrev = car.SkipNow;
        car.Queued = queued || behindCrosser < 0.5f && car.Speed < 0.5f;
        car.Overlap = overlapping ? car.Overlap + dt : 0f;
        if (car.Overlap > OverlapFails && OverlapLongest <= OverlapFails)
        {
            var (oe, on) = _origin.ToLv95(car.Head);
            string Who(Vehicle v) => $"lane {v.Lane:F1}/{v.LaneWanted:F1} idx {v.LaneIndex} strip {v.Strip} turn {v.Turn} red {v.AtRed} q {v.Queued} gap {(v.GapWaiting ? "wait" : v.GapHeld ? "held" : "-")} dark {v.DarkArrow} room {v.RoomHeld} toline {(v.ToLine < float.MaxValue ? v.ToLine : -999):F1} edge {v.Route.Edge.GetHashCode() % 10000} {(v.Route.Forward ? "f" : "b")} arc {v.Route.Arc:F1}{(v.Route.Edge.Path is not null ? " path" : "")}{(v.Route.Edge.Transition is not null ? " trans" : "")} habit {v.Habit % 1000}";
            var w = car.OverlapWith;
            GD.Print($"[traffic] two cars body on body for {OverlapFails:F0} s at {oe:F0},{on:F0}: A {Who(car)}; B {(w is null ? "-" : Who(w))}; d along {(w is null ? 0 : (w.Head - car.Head).Dot(dir)):F2} across {(w is null ? 0 : (w.Head - car.Head).Dot(rightOf)):F2}; A last tick {car.SkipPrev}; B last tick {w?.SkipPrev}");
        }
        OverlapLongest = Mathf.Max(OverlapLongest, car.Overlap);
        Cap(behindCrosser, "crosser");

        float half = edge.Width * 0.5f, keep = Keep(car, edge, car.Route.Forward);
        bool twoWay = (edge.Flags & RoadFlags.Divided) == 0 && edge.OneWay == 0;
        // a lane of its own each way is 7.5 m of road; on less, meeting means someone makes room
        bool narrow = twoWay && edge.Width < 7.5f;
        // how far over it can go: its body (0.95 m) on the edge of the tarmac
        float maxPull = twoWay ? Mathf.Max(0f, half - 0.95f - keep) : 0f;
        float mine = keep + car.Pull;   // this car's centre, right of the centreline
        float wantPull = 0f, makeWay = float.MaxValue;
        // meeting one on a narrow carriageway (#1180, the user): a crawl, over to the right edge (wheels on the verge or the kerb by
        // what it takes) until the two bodies pass with room between; back to its line once its tail is past
        if (squeezes) MeetCrossers(car, dir, rightOf, ref meetAhead, ref meetAcross);
        if (meetAhead < float.MaxValue)
        {
            float centre = NarrowPass.Centre(edge.Width, keep, -(mine + meetAcross));
            maxPull = Mathf.Max(maxPull, centre - keep);
            wantPull = centre - keep;
            target = Mathf.Min(target, NarrowPass.Approach(edge.Width, centre, meetAhead));
            if (!car.Squeezing && ++NarrowPasses <= 20)
            {
                var (pe, pn) = _origin.ToLv95(car.Head);
                GD.Print($"[traffic] narrow pass (#1180) at {pe:F0},{pn:F0}, t {Core.GameClock.Now:F1}: {edge.Width:F1} m road, one coming {meetAhead:F0} m ahead, over to {centre:F2} m right of the middle at {NarrowPass.Crawl(edge.Width, centre) * 3.6f:F0} km/h");
            }
            car.Squeezing = true;
        }
        else car.Squeezing = false;
        // walkers on a village lane's tarmac (#2620): passed with room, or waited behind while they step aside
        PassLaneWalkers(car, dir, rightOf, edge, keep, twoWay, dt, ref target, ref wantPull, ref maxPull);
        bool yield = false, hold = false, blocked = false, stopFor = false;
        (Vector3 At, float Distance, bool Yields)? junction = null;
        bool junctionLooked = false;
        // what this driver has noticed: someone in sight (no crest, hillside or building between), and then
        // only after its reaction time. Seen late — little time left — it is startled (see below)
        bool threat = false, threatBrake = false, racerRight = false;
        float threatTtc = float.MaxValue;
        car.SawAgo += dt;
        car.LookIn -= dt;
        bool Noticed(Vector3 oPos, float ttc, bool brake)
        {
            if (!Sees(car, oPos)) return false;
            threat = true;
            if (ttc < threatTtc) { threatTtc = ttc; threatBrake = brake; }
            return car.Alert >= car.Reaction;
        }
        // the junction's rules: give way, its turn, its lane and the lights, a gap, a zebra (one step, shared with guests: #2248)
        Cap(JunctionRules(car, dt, obstacles, out float lights, out string rule), rule);
        FollowTransition(car);
        PassCrossers(car, edge, car.Route.Forward, dir, rightOf);
        // a car just spawned starts on the lane it would be in (#818 phase 5: else one spawned close to a junction reaches its path
        // off its lane); after that it eases
        bool first = !car.Placed;
        if (first) (car.Lane, car.Placed) = (car.LaneWanted, true);
        // a timetabled bus (#2064): its stops and its times
        if (car.Bus is { } ride) target = Mathf.Min(target, BusLimit(car, ride, dt));

        bool sampled = false;
        foreach (var (oPos, oVel) in obstacles)
        {
            var rel = oPos - pos;
            // a racer 9 s from a junction at 50 m/s is 450 m away
            if (new Vector2(rel.X, rel.Z).LengthSquared() > 450f * 450f) continue;
            // the road is sampled only for a car with someone that near: the local player alone is
            // an obstacle, and sampling for every car every tick was most of the traffic's cost (#221)
            if (!sampled)
            {
                for (int k = 0; k < _roadPos.Length; k++) (_roadPos[k], _roadDir[k]) = car.Route.At(4f * (Behind - k));
                sampled = true;
            }
            float oSpeed = new Vector2(oVel.X, oVel.Z).Length();

            // where it is on this car's road (bends and all): metres ahead (- behind), and right of the centreline
            int best = 0;
            for (int k = 1; k < _roadPos.Length; k++)
                if (MathX.Flat(oPos - _roadPos[k]).LengthSquared() < MathX.Flat(oPos - _roadPos[best]).LengthSquared()) best = k;
            var t = _roadDir[best];
            var side = new Vector3(-t.Z, 0, t.X).Normalized();
            var r = MathX.Flat(oPos - _roadPos[best]);
            float along = 4f * (best - Behind) + r.Dot(t), lat = r.Dot(side);
            float ov = oVel.X * t.X + oVel.Z * t.Z;   // its speed along this car's way
            // on this road (not past either end of what was sampled) and not on a bridge over it
            bool onRoad = r.Length() < half + 2.5f && Mathf.Abs(oPos.Y - _roadPos[best].Y) < 4f;

            // whatever the road says, never drive into a body: anything in front of its own nose, within
            // a car's width of where it actually is (a kinematic box shoves a car it drives into)
            // looking a second of closing speed ahead, or its stopping distance where that is longer (above 12 m/s): a car at 20 m/s
            // braked 25 m short of a car standing in its lane and drove into it (#2211)
            var nose = MathX.Flat(oPos - car.Head);
            float noseAhead = nose.Dot(dir), noseSide = Mathf.Abs(nose.X * -dir.Z + nose.Z * dir.X);
            float closingIn = Mathf.Max(0f, car.Speed - (oVel.X * dir.X + oVel.Z * dir.Z));
            if (noseAhead > 0f && noseAhead < 6f + car.Extra + Mathf.Max(closingIn, closingIn * closingIn / (2f * BodyBrake)) && noseSide < 2.1f && Mathf.Abs(rel.Y) < 3f)
            {
                target = 0f;
                wantPull = maxPull;
                blocked |= oSpeed < 0.5f;
            }

            // giving way to someone coming along the road this car is about to turn into (#159): beyond the
            // junction it is "on this road", and the oncoming rule below waited for sight and a reaction time —
            // a car stood in the junction mouth in front of racers at 120-150 km/h. At the line a driver looks
            if (onRoad && ov < -2f)
            {
                if (!junctionLooked) { junction = car.Route.NextJunction(_roads!, 60f); junctionLooked = true; }
                if (junction is var (_, jD, jGives) && jGives && jD >= 5f && along > jD + 2f && (along - jD) / -ov < 9f)
                {
                    hold = true;
                    target = Mathf.Min(target, StopWithin(jD - 12f));
                    continue;
                }
            }
            if (onRoad && along > 0.5f && ov < -2f)
            {
                // coming the other way: they meet in this many seconds
                float meet = along / Mathf.Max(car.Speed - ov, 1f);
                if (meet > 7f || !Noticed(oPos, meet, brake: true)) continue;
                racerRight |= lat > mine + 0.5f && along < 30f;
                wantPull = maxPull;
                yield = true;
                if (!narrow) continue;
                // someone fast on a road too narrow to meet at speed: over to the edge and stop there until
                // it has gone by — a car still rolling, however slowly, is one a racer has to judge (#85)
                if (oSpeed > 8f) { stopFor = true; continue; }
                target = Mathf.Min(target, 4f);
                // where it will be across the road when they meet, its sideways drift carried on
                float across = lat + (oVel.X * side.X + oVel.Z * side.Z) * Mathf.Min(meet, 2f);
                // in this car's lane: wait for it, tucked in
                if (across > mine - 2.1f) target = Mathf.Min(target, StopWithin(along - 12f));
                continue;
            }
            if (onRoad && along > 0.5f)
            {
                // in the lane ahead (a racer, a player), going its way or standing
                if (along > 35f || Mathf.Abs(lat - mine) > 2.0f) continue;
                float follow = Mathf.Max(0f, Mathf.Max(ov, 0f) + (along - 7f) * 0.7f);
                if (follow < target) { target = follow; blocked = oSpeed < 0.5f; }
                if (oSpeed < 0.5f) wantPull = maxPull;
                continue;
            }
            if (onRoad)
            {
                // behind on this road, closing: make way — over to the edge, and slow so the pass is short
                // (on a narrow road also one that has caught up and follows: slowing only until it no longer
                // closed, the car sped up again and the racer sat behind it waiting for a gap)
                float closing = ov - car.Speed;
                bool following = narrow && along > -40f && ov > 1f;
                if (along > 0.5f || (!following && (closing < 2f || -along / closing > 8f))) continue;
                // one bursting up from behind: a start, a swerve, but a lift rather than a stamp on the brakes
                // in front of it
                if (!Noticed(oPos, closing > 0.5f ? -along / closing : 99f, brake: false)) continue;
                racerRight |= lat > mine + 0.5f && along > -30f;
                wantPull = maxPull;
                yield = true;
                // narrow: stop at the edge, a standing car is passed at speed wherever one fits beside it
                if (narrow) stopFor = true;
                else makeWay = Mathf.Min(makeWay, cruise * 0.6f);
                continue;
            }
            // off this road: someone fast about to pass through the junction ahead? wait short of it
            if (oSpeed < 2f) continue;
            if (!junctionLooked) { junction = car.Route.NextJunction(_roads!, 60f); junctionLooked = true; }
            if (junction is not var (j, dj, gives)) continue;
            var toJ = MathX.Flat(j - oPos);
            float dJ = toJ.Length(), towards = dJ > 0.1f ? (oVel.X * toJ.X + oVel.Z * toJ.Z) / dJ : oSpeed;
            // giving way (#159): look left and right over what a racer covers while this car pulls out (from the
            // line to clear the main road: ~3.5 s from standing, and a margin) — 9 s, not 7
            if (dJ > 15f && (towards < 3f || dJ / towards > (gives ? 9f : 7f))) continue;
            // committed (the nose is in it): clear it rather than stop across the road
            if (dj < 5f) continue;
            // a driver at the line has stopped to look: no reaction time, and a crest or a bend hiding the
            // racer (the line of sight rule) is no excuse to pull out in front of it
            if (!gives && !Noticed(oPos, towards > 0.5f ? dJ / towards : 99f, brake: true)) continue;
            hold = true;
            target = Mathf.Min(target, StopWithin(dj - 12f));
        }

        // making way for one behind is a gentle lift (2.5 m/s²): braking at 6 in front of a racer following
        // at a gap planned for 5 m/s² is how one was rear-ended at 63 km/h (#85)
        float accel = target > car.Speed ? (car.Bus is null ? 2.2f : BusAccel) : 6f;
        if (makeWay < target) { target = makeWay; accel = car.Speed > target ? 2.5f : 2.2f; }
        if (stopFor && target > 0f) { target = 0f; accel = 3.5f; }
        // seen early the reaction is the calm one above; seen with under 2.5 s left (out of a blind bend, over
        // a crest) the driver is startled: brakes hard to a stop for someone coming at it or across its way,
        // swerves for the verge faster (never towards the racer: not if it is on that side), and wobbles a
        // little — a fright, not a plan. Staying on the tarmac, it never goes off a drop
        bool reacted = car.Alert >= car.Reaction;
        car.Alert = threat ? car.Alert + dt : 0f;
        if (threat && !reacted && car.Alert >= car.Reaction && threatTtc < 2.5f) { car.Startle = 1.2f; car.StartleBrake = threatBrake; }
        if (car.Startle > 0f)
        {
            car.Startle -= dt;
            if (car.StartleBrake) { target = 0f; accel = 8f; }
        }
        if (racerRight) wantPull = Mathf.Min(wantPull, car.Pull);
        // a queue starts car by car (#1046): a standing car let go (its light turns green, the car ahead moves off) starts its
        // driver's reaction time later, so a queue stretches out as it discharges (it moved off as one train of cars)
        // one carriageway too narrow for two cars side by side (#1134, the user): not into it while one comes the other way on it or
        // is about to; it waits at the stretch's end (before the junction's core where the stretch starts past one)
        car.NarrowHeld = false;
        if (NarrowAhead(car) is { } narrowStop)
        {
            target = Mathf.Min(target, StopWithin(narrowStop));
            car.NarrowHeld = car.Speed < 0.5f;
        }
        if (car.Speed < StartSpeed)
        {
            if (target <= StartSpeed) car.Starting = 0f;
            else if ((car.Starting += dt) < car.Reaction + StartLag) target = car.Speed;
        }
        car.Speed = Mathf.MoveToward(car.Speed, target, accel * dt);
        if (WhyAt is { } whyAt) LogWhy(car, whyAt, dt);
        // waiting for a race is not stuck: a car dropped after 20 s of it vanished in front of the racers.
        // Nor is waiting at a red (#353): a car 20 s at one vanished from the line (a red always ends;
        // a wait on green for room still counts, the way out of a gridlock), nor in a junction for a gap (#1046: it vanished
        // there; the green it gives way to ends too). A car held by the lights (a red, a wait at the line) in a queue does not
        // turn round either
        bool atLights = lights < float.MaxValue;
        car.Stuck = car.Speed < 0.3f && !stopFor && !hold && !car.AtRed && !car.RoomHeld && !car.NarrowHeld && !car.Queued && !car.GapWaiting && !car.GapHeld ? car.Stuck + dt : 0f;
        car.Holding = hold;
        car.Yield = yield;
        // (#1134, J1: why a car stands at its line through a green) logged a few times, with what holds it
        if (car.Approach is { Site: { } gs } && car.Group >= 0 && car.ToLine < 4f && car.ToLine > -1f && car.Speed < 0.3f
            && gs.Plan.State(car.Group, _signalNow) == SignalAspect.Green)
        {
            car.GreenStand += dt;
            if (car.GreenStand > 12f && !car.GreenStandLogged && GreenStandsLogged++ < 12)
            {
                car.GreenStandLogged = true;
                var (ge, gn) = _origin.ToLv95(car.Head);
                GD.Print($"[traffic] a car stands 12 s at its line on green at {ge:F0},{gn:F0}: turn {car.Turn}, lane {car.LaneIndex}, room-held {car.RoomHeld}, "
                    + $"narrow-held {car.NarrowHeld}, queued {car.Queued}, gap waiting {car.GapWaiting}/{car.GapHeld}, holding {hold}, stop-for {stopFor}, "
                    + $"waited permissive {car.WaitedPermissive}, target {target:F1}, next legs {string.Join(" > ", car.Route.Legs.Skip(car.Route.Leg).Take(4).Select(l => $"{l.Item1.Class}{(l.Item1.Path is not null ? "/path" : l.Item1.Connector ? "/link" : "")} {l.Item1.Length:F0}m w{l.Item1.Width:F1}"))}");
            }
        }
        else car.GreenStand = 0f;
        car.Stale = blocked && car.Speed < 0.3f && !atLights ? car.Stale + dt : 0f;
        if (car.Stale > 5f && twoWay)
        {
            car.Stale = 0f;
            // (#2299) turned round on the spot it lands in the other lane: only with room there, as a car filled in gets (RoomFor).
            // Without it, one stuck in the oncoming lane turned round 3.7 m in front of a car coming at 23 km/h, which drove onto it
            var back = new Route(edge, !car.Route.Forward, edge.Length - car.Route.Arc);
            var (bspot, bway) = back.At(0f);
            bspot += new Vector3(-bway.Z, 0f, bway.X).Normalized() * Keep(car, edge, back.Forward);
            if (TurnRoom(car, bspot, bway))
            {
                TurnRounds++;
                if (TurnRounds <= 12)
                {
                    var (te, tn) = _origin.ToLv95(bspot);
                    GD.Print($"[traffic] turned round at {te:F0},{tn:F0}: habit {car.Habit % 1000} edge {edge.GetHashCode() % 10000} arc {back.Arc:F1}");
                }
                car.Route = back;
                car.ClearTrail();
            }
            else TurnRoundsHeld++;
        }
        // sideways only while it rolls, as a car steers (#854: a standing car slid over)
        float rolling = Mathf.Clamp(car.Speed / 3f, 0f, 1f);
        car.Pull = Mathf.MoveToward(car.Pull, Mathf.Min(wantPull, maxPull), (car.Startle > 0f ? 2.2f : 0.8f) * rolling * dt);

        var before = car.Head;
        var (legEdge, legForward) = (car.Route.Edge, car.Route.Forward);
        int legBefore = car.Route.Leg;
        // (at the end of its way: dropped this tick, queued or not, #1134)
        car.Odo += car.Speed * dt;
        if (!car.Route.Advance(car.Speed * dt, leg => NextRoad(leg, car))) car.Stuck += 21f;
        if (car.Route.Edge != legEdge) HandOver(car, legEdge, legForward);
        // (#3020) the legs it passed this tick: a step between a junction path and a road, and one onto a road or path not its own
        bool pathStep = false, wrongStep = false;
        for (int k = legBefore; k < car.Route.Leg; k++)
        {
            var (a, b) = (car.Route.Legs[k].Edge, car.Route.Legs[k + 1].Edge);
            if ((a.Path is null) == (b.Path is null)) continue;
            pathStep = true;
            if (!LaneGraph.Joins(a, b))   // WrongJoinCount
            {
                wrongStep = true;
                if (WrongJoins < 12)
                {
                    var (we, wn) = _origin.ToLv95(car.Head);
                    GD.Print($"[traffic] step onto a road or path not its own (#3020) at {we:F0},{wn:F0}: {(a.Path is not null ? "path" : "road")} {a.GetHashCode() % 10000} -> {(b.Path is not null ? "path" : "road")} {b.GetHashCode() % 10000}; "
                        + $"{(car.Bus is not null ? "bus" : car.Guest ? "guest" : car.Planned is not null ? "planned" : "free")}, its ends tied to {(a.Path is not null ? a.EndRoads?.Length : b.StartRoads?.Length) ?? -1} roads");
                }
            }
        }
        car.Route.Trim(90f);   // the road behind it too: whoever is closing from behind is found on it
        float pull = car.Startle > 0f ? Mathf.Clamp(car.Pull + 0.12f * Mathf.Sin(car.Startle * 14f), Mathf.Min(0f, car.Pull), maxPull) : car.Pull;
        // lane changes (#353): following a taper at its speed, else over ~2.5 s; after the line back to its usual line
        // (#1134, the user: one lane at a time, the changes spaced, planned ahead: LaneChoice.Aim)
        float planTo = Mathf.Min(car.ToLine, tailAhead - QueueSpacing);
        float aim = LaneChoice.Aim(car.Lane, car.LaneWanted, car.StepTarget, car.SinceStep, planTo, out bool steps);
        if (steps)
        {
            if (Mathf.Abs(aim - car.Lane) > LaneChoice.LaneWidth * 1.4f) MultiLaneJumps++;
            (car.StepTarget, car.SinceStep) = (aim, 0f);
            LaneChanges++;
        }
        car.SinceStep += car.Speed * dt;
        if (sideTaken == 0f || Mathf.Sign(aim - car.Lane) != sideTaken)
            car.Lane = Mathf.MoveToward(car.Lane, aim, 0.35f * car.Speed * dt);
        float lane = car.Lane;
        long placeAt = CostNow();
        car.Place(e => Keep(car, e, car.Route.Forward) + pull + lane);
        _costPlace += CostNow() - placeAt;
        car.Accel = dt > 0f ? Mathf.Lerp(car.Accel, (car.Speed - car.SpeedBefore) / dt, 0.4f) : 0f;
        car.SpeedBefore = car.Speed;
        long driveAt = CostNow();
        car.Drawn?.Drive(car.Head, dt, car.Speed, car.Accel, Indicates(car));
        _costDrive += CostNow() - driveAt;
        if (RecordBusLanes) BusLaneSample(car, pull + lane, dt);
        // (#2299) a body put down further from where it was than it drove: onto a car it never saw coming
        if (!first) (car.LastJump, car.LastFrom) = (MathX.Flat(car.Head - before).Length() - car.Speed * dt, legEdge.GetHashCode());
        if (!first && wrongStep)
        {
            WrongJoins++;
            WrongJoinStep = Mathf.Max(WrongJoinStep, MathX.Flat(car.Head - before).Length() - car.Speed * dt);
        }
        if (!first && MathX.Flat(car.Head - before).Length() - car.Speed * dt is var jump && jump > BodyJump)
        {
            BodyJumps++;
            if (pathStep) BodyJumpsAtPaths++;
            if (BodyJumps <= 12)
            {
                var (je, jn) = _origin.ToLv95(car.Head);
                var d = MathX.Flat(car.Head - before);
                GD.Print($"[traffic] body jump {jump:F2} m at {je:F0},{jn:F0}: v {car.Speed:F1} along {d.Dot(car.Route.At(0).Dir):F2} across {d.Dot(new Vector3(-car.Route.At(0).Dir.Z, 0f, car.Route.At(0).Dir.X)):F2}; "
                    + $"edge {legEdge.GetHashCode() % 10000}{(legEdge.Path is not null ? " path" : "")}{(legEdge.Transition is not null ? " trans" : "")} -> {car.Route.Edge.GetHashCode() % 10000}{(car.Route.Edge.Path is not null ? " path" : "")}{(car.Route.Edge.Transition is not null ? " trans" : "")} "
                    + $"arc {car.Route.Arc:F1}; lane {lane:F2}/{car.LaneWanted:F2} keep {Keep(car, car.Route.Edge, car.Route.Forward):F2} strip {car.Strip} habit {car.Habit % 1000}");
            }
        }
        car.Vel = dt > 0f ? MathX.Flat(car.Head - before) / dt : Vector3.Zero;
        if (first && car.FromEndpoint) CheckStart(car);
        // where its lane takes it, 0.5 s apart at this speed: a racer reads it to see it coming out of a side road
        for (int k = 0; k < PathSteps; k++) car.Path[k] = car.Route.At(-car.Speed * 0.5f * (k + 1)).Pos;
    }


    /// <summary>The longest road piece between an approach's end and its junction path that the car looks past for the path (m).</summary>
    private const float PathGap = 12f;

    /// <summary>A car with no lane record to steer by eases onto a junction path's first lane over this many metres before it (#818 phase 5).</summary>
    private const float PathLeadIn = 40f;

    /// <summary>How far a driver notices a car coming, m.</summary>
    private const float SightRange = 250f;

    /// <summary>
    /// Whether this car's driver has <paramref name="at"/> in sight: within <see cref="SightRange"/> and
    /// no terrain or building on the line from the driver's eyes (trees, cars and people do not hide it).
    /// One ray per car every 0.2 s, remembered for 1.5 s.
    /// ponytail: one sight per car, not per racer: a driver who has seen one racer "sees" the others
    /// near it too; per-racer memory if that ever shows.
    /// </summary>
    private bool Sees(Vehicle car, Vector3 at)
    {
        var eye = car.Head + Vector3.Up * 1.2f;
        if (eye.DistanceSquaredTo(at) > SightRange * SightRange) return false;
        if (car.LookIn <= 0f)
        {
            car.LookIn = 0.2f;
            var query = PhysicsRayQueryParameters3D.Create(eye, at + Vector3.Up, ~(TreeColliders.Layer | Player.Hurtbox.Layer));
            var hit = GetWorld3D().DirectSpaceState.IntersectRay(query);
            _costRays++;
            bool hidden = hit.Count > 0 && hit["collider"].AsGodotObject() is StaticBody3D and not AnimatableBody3D;
            if (!hidden) car.SawAgo = 0f;
        }
        return car.SawAgo < 1.5f;
    }

    // ---- giving way (#121) -----------------------------------------------------------------

    /// <summary>A side road's car starts looking this far before the end of its road.</summary>
    private const float YieldLookAhead = 40f;

    /// <summary>
    /// Pull out only if no main-road car arrives within this many seconds: the gap a driver
    /// accepts before turning in front of oncoming traffic (gap-acceptance studies put the
    /// critical gap for a minor-road manoeuvre at about 6-7 s; 6 s here).
    /// </summary>
    private const float YieldGap = 6f;

    /// <summary>Main-road traffic is watched this far from the junction at most (a 120 km/h gap).</summary>
    private const float YieldWatch = 200f;

    /// <summary>
    /// The speed a car on a side road may still do as it nears the junction it must give way at
    /// (the edge's end flagged by the tile): it slows to look, and stops short of the Wartelinie
    /// while a car on the main road would reach the junction within <see cref="YieldGap"/> s, or
    /// is in it, or a player stands in it. Cars on yielding roads do not wait for one another
    /// (each sees the other stopped at its own line). +∞ when there is nothing to give way to.
    /// </summary>
    private float GiveWay(Vehicle car, List<(Vector3 Pos, Vector3 Vel)> obstacles)
    {
        car.GivingWay = false;
        var (edge, forward) = car.Route.Legs[car.Route.Leg];
        if ((edge.Yield & (forward ? RoadAttrFlags.YieldAtEnd : RoadAttrFlags.YieldAtStart)) == 0) return float.MaxValue;
        // a signalised approach (#353): the lights decide, the yield signs are for when they are off
        if ((forward ? edge.ApproachAtEnd : edge.ApproachAtStart) is { Approach.Site: not null }) return float.MaxValue;
        // and on a short piece past the lights' line into a lit junction's path (the crosswalk's at J2, #971: the yield sat on it,
        // and a car past its line on green gave way to the cross road's cars standing at their red, for good)
        var legs = car.Route.Legs;
        if (car.Route.Leg + 1 < legs.Count && legs[car.Route.Leg + 1].Edge.Path is { Site: not null }) return float.MaxValue;
        float remaining = edge.Length - car.Route.Arc;
        if (remaining > YieldLookAhead) return float.MaxValue;
        var junction = forward ? edge.Points[^1] : edge.Points[0];

        bool conflict = false;
        foreach (var o in obstacles)
            if (MathX.FlatLength(o.Pos - junction) < 8f) { conflict = true; break; }
        foreach (var other in _cars)
        {
            if (conflict) break;
            if (other == car || IsWaiting(other, junction)) continue;
            var to = junction - other.Head;
            float d = MathX.FlatLength(to);
            if (d > YieldWatch) continue;
            var (_, dir) = other.Route.At(0);
            bool coming = new Vector2(dir.X, dir.Z).Dot(new Vector2(to.X, to.Z)) > 0;
            if (d < 10f || coming && d < Mathf.Max(other.Speed, 3f) * YieldGap) conflict = true;
        }
        car.GivingWay = conflict;
        // slow to look; stop 2 m short of the end (the teeth stand at the main road's edge, past it)
        float look = 3f + remaining * 0.35f;
        return conflict ? Mathf.Max(0f, (remaining - 2f) * 0.7f) : look;
    }

    /// <summary>
    /// The speed a car may still do under the junction rules ahead of it (+∞ none hold it), in this order: give way at a yield line
    /// (<see cref="GiveWay"/>), its turn at a stop or an all-way stop (<see cref="TurnWait"/>), its lane and the lights, right on red
    /// included (<see cref="Approach"/>, its own result in <paramref name="lights"/>), the lit junction's speed (<see cref="LitLimit"/>),
    /// a gap on a path that gives way (<see cref="GapWait"/>), a zebra with a walker (<see cref="ZebraWait"/>). The traffic's cars and
    /// the guests (#2248: bots driving players' cars) go through this one step; none of it reads the car's lane offset.
    /// </summary>
    private float JunctionRules(Vehicle car, float dt, List<(Vector3 Pos, Vector3 Vel)> obstacles, out float lights, out string rule)
    {
        // (#2381) which rule held it, for the stall log: constant strings, no allocation
        float limit = float.PositiveInfinity;
        string held = "cruise";
        void Hold(float v, string why) { if (v < limit) (limit, held) = (v, why); }
        Hold(GiveWay(car, obstacles), "giveway");
        // (#2228) stop signs, all-way stops and first-to-arrive junctions: its turn
        Hold(TurnWait(car), "turnwait");
        // its lane, and the traffic lights (#353)
        lights = Approach(car, obstacles: obstacles);
        Hold(lights, car.RoomHeld ? "lights-room" : car.AtRed ? "lights-red" : "lights");
        Hold(LitLimit(car, car.Route.Edge), "litlimit");
        // a turn that gives way on its green: in to the conflict point, and wait there for a gap (#1046)
        Hold(GapWait(car, dt, obstacles), "gapwait");
        // a zebra without lights a walker stands at or crosses: stop short of it (#1033; +∞ without walkers)
        Hold(ZebraWait(car, dt), "zebra");
        rule = held;
        return limit;
    }

    // ---- junctions drivers take turns at (#2228) -----------------------------------------------

    /// <summary>A car looks this far ahead for an unlit junction it takes its turn at (m).</summary>
    private const float TurnLook = 60f;

    /// <summary>At a first-to-arrive junction a car has arrived this far from its mouth (m), and it slows to look as it comes.</summary>
    private const float TurnArrive = 12f;

    /// <summary>It counts as stopped at its line within this (m) of where it stops.</summary>
    private const float TurnAtLine = 2f;

    /// <summary>Ids in the turn orders (a car's own, kept for its life).</summary>
    private int _turnIds;

    /// <summary>Turn-taking junctions' arrivals, cars stopped at a stop line, and cars held for their turn since the start (#2228, the checks).</summary>
    public int TurnArrivals { get; private set; }
    public int TurnStops { get; private set; }
    public int TurnHolds { get; private set; }

    /// <summary>
    /// The speed a car may still do toward an unlit junction where drivers take turns (#2228, <see cref="JunctionTurnSite"/>): at a stop
    /// sign or an all-way stop it comes to a full stop at its line first (HTA s. 136(1)(a)) and arrives there; at a first-to-arrive
    /// junction it arrives <see cref="TurnArrive"/> m out, slowing to look. Then it waits until the turn order lets it go (first to arrive,
    /// the right on a tie, nobody in the junction on a crossing path). On the junction's path it is in it; past it, it leaves. A
    /// two-way stop's through road takes no turns (its stop arms give way to it as at a give-way line, <see cref="GiveWay"/>). +∞ when
    /// nothing holds it.
    /// </summary>
    private float TurnWait(Vehicle car)
    {
        double now = Core.GameClock.Now;
        var legs = car.Route.Legs;
        var (here, hereForward) = legs[car.Route.Leg];
        // on a turn junction's path: in it
        if (hereForward && here.Path is { TurnSite: { } inSite })
        {
            if (car.TurnAt == inSite)
            {
                inSite.Turns.Enter(car.TurnId);
                inSite.Turns.Seen(car.TurnId, now);
            }
            return float.MaxValue;
        }
        // the next one on its route within reach
        JunctionPathInfo? path = null;
        float along = here.Length - car.Route.Arc;   // (Arc runs in its direction of travel)
        for (int i = car.Route.Leg + 1; i < legs.Count && along < TurnLook; i++)
        {
            var (e, f) = legs[i];
            if (f && e.Path is { TurnSite: not null } p) { path = p; break; }
            if (e.Path is not null) break;   // another junction first
            along += e.Length;
        }
        if (path?.TurnSite is not { } site)
        {
            LeaveTurn(car);
            return float.MaxValue;
        }
        if (car.TurnAt != site)
        {
            LeaveTurn(car);
            car.TurnAt = site;
            if (car.TurnId == 0) car.TurnId = ++_turnIds;
        }
        bool stops = path.Arm == ArmRule.Stop || site.Rule == TurnRule.AllWayStop;
        // a two-way stop's through road: no turns
        if (!stops && site.Rule == TurnRule.TwoWayStop) return float.MaxValue;
        float stopAt = along - path.StopBack - CarFront - 0.5f;
        float limit = float.MaxValue;
        if (stops && !car.TurnStopped)
        {
            if (car.Speed < StartSpeed && stopAt < TurnAtLine) { car.TurnStopped = true; TurnStops++; }
            else return StopWithin(stopAt);
        }
        if (!car.TurnArrived)
        {
            if (stops || along < TurnArrive + CarFront)
            {
                var move = path.Move switch { SignalMoves.Left => World.Rules.JunctionTurns.Move.Left, SignalMoves.Right => World.Rules.JunctionTurns.Move.Right, _ => World.Rules.JunctionTurns.Move.Through };
                site.Turns.Arrive(car.TurnId, path.TurnIndex, path.Heading.X, path.Heading.Y, move, now);
                car.TurnArrived = true;
                TurnArrivals++;
            }
            // coming to a first-to-arrive junction: slows to look
            else return 4f + Mathf.Max(0f, along - TurnArrive) * 0.4f;
        }
        site.Turns.Seen(car.TurnId, now);
        site.Turns.Forget(now);
        if (site.Turns.MayGo(car.TurnId)) return stops ? float.MaxValue : 6f + Mathf.Max(0f, along) * 0.3f;
        if (!car.TurnHeld) { car.TurnHeld = true; TurnHolds++; }
        // held: at its line, or short of the junction's mouth
        return StopWithin(stops ? stopAt : along - CarFront - 1f);
    }

    /// <summary>
    /// Since the start (#2228, the checks): ticks on which two cars were inside one turn-taking junction on crossing paths (must stay 0),
    /// and the longest a car has been held for its turn (s).
    /// </summary>
    public int TurnClashes { get; private set; }
    public float LongestTurnHold { get; private set; }

    /// <summary>Turn-taking junctions in the road graph (#2228), by rule.</summary>
    public (int TwoWay, int AllWay, int First) TurnSiteCounts => _roads is not { } g ? default
        : (g.TurnSites.Count(t => t.Rule == TurnRule.TwoWayStop), g.TurnSites.Count(t => t.Rule == TurnRule.AllWayStop),
            g.TurnSites.Count(t => t.Rule == TurnRule.FirstToArrive));

    private void AuditTurns(float dt)
    {
        if (_roads is not { TurnSites.Count: > 0 } g) return;
        foreach (var site in g.TurnSites) if (site.Turns.InsideClashes() > 0) TurnClashes++;
        foreach (var car in _cars)
            if (car.TurnHeld && car.Speed < StartSpeed) { car.TurnHeldFor += dt; LongestTurnHold = Mathf.Max(LongestTurnHold, car.TurnHeldFor); }
    }

    /// <summary>The car is past (or off the way to) the junction it took its turn at: out of the turn order.</summary>
    private static void LeaveTurn(Vehicle car)
    {
        if (car.TurnAt is null) return;
        car.TurnAt.Turns.Leave(car.TurnId);
        car.TurnAt = null;
        car.TurnStopped = car.TurnArrived = car.TurnHeld = false;
        car.TurnHeldFor = 0f;
    }

    // ---- approaches: lanes and traffic lights (#353) -----------------------------------------

    /// <summary>A car finds the approach its route leads into this far ahead: its lanes start up to ~80 m before the line.</summary>
    private const float ApproachLookAhead = 300f;

    /// <summary>How hard a car eases down to a lit junction's limit on its way to the line (m/s²).</summary>
    private const float LimitEase = 2f;

    /// <summary>
    /// The speed limit a car keeps to at traffic lights (#979, the user): its arm's (the signal plan's, 50 km/h in town) through the
    /// junction, eased down to on the approach so it crosses its line no faster: the lights are timed for a first car entering at
    /// that limit (SN 640 838), and a car arriving on a green does no more. +∞ elsewhere.
    /// </summary>
    private static float LitLimit(Vehicle car, LaneEdge edge)
    {
        if (edge.Path is { Site: { } here, Group: >= 0 } p && p.Group < here.Plan.Groups.Count)
            return here.Plan.Arms[here.Plan.Groups[p.Group].Arm].SpeedKmh / 3.6f;
        if (car.Approach is { Site: { } site } a && a.Arm < site.Plan.Arms.Count && car.ToLine < float.MaxValue)
        {
            float limit = site.Plan.Arms[a.Arm].SpeedKmh / 3.6f;
            return Mathf.Sqrt(limit * limit + 2f * LimitEase * Mathf.Max(0f, car.ToLine));
        }
        return float.MaxValue;
    }

    /// <summary>A car reads the lights this far before the stop line.</summary>
    private const float SignalLookAhead = 80f;

    /// <summary>On yellow a car stops if it can at this deceleration (m/s²), else it clears the junction.</summary>
    private const float AmberBrake = 3f;

    /// <summary>On green a car looks this far before the line whether there is room past the junction for it.</summary>
    private const float RoomLook = 30f;

    /// <summary>
    /// The speed a car may still do toward the approach its route leads into (#353), and its lane
    /// there. Once per approach it takes its next turn (<see cref="TurnOf"/>), the lane for it
    /// (<see cref="LaneApproach.LaneFor"/>) and, at traffic lights, the group for it; then it
    /// moves to that lane as the lanes open (<see cref="LaneApproach.Lateral"/>). At lights it
    /// reads the group on the server clock, so every peer's traffic stops for the same red: red or
    /// red and yellow, it stops half a metre short of its lane's stop line; yellow, it stops if it
    /// can at <see cref="AmberBrake"/>, else goes; green, it goes, unless it turns left across
    /// oncoming traffic from a shared lane, or there is no room for it past the junction. +∞ when
    /// nothing holds it. With <paramref name="laneOnly"/> only its lane (<see cref="StartLine"/>: no lights read, nothing counted).
    /// </summary>
    private float Approach(Vehicle car, bool laneOnly = false, List<(Vector3 Pos, Vector3 Vel)>? obstacles = null)
    {
        car.AtRed = car.RoomHeld = false;
        // the next approach on its route within reach: it may be a short edge after another (a
        // split line, a junction just before), read before the car is on it
        LaneApproach? approach = null;
        float toLine = float.MaxValue, toEnd = 0f, along = 0f;
        int leg = -1;
        var legs = car.Route.Legs;
        for (int i = car.Route.Leg; i < legs.Count && along < ApproachLookAhead; i++)
        {
            var (e, f) = legs[i];
            // (#1134: read from as far as 300 m, so a car settles in its lane early, but not past a junction before it)
            if (i > car.Route.Leg && e.Path is not null) break;
            // (#1107) a bus not past its line's legs (beyond its terminus its route turns round: no lane to take for that)
            if (i > car.Route.Leg && OnBusLanes(car) && !OnLine(car, legs[i])) break;
            float rem = i == car.Route.Leg ? e.Length - car.Route.Arc : e.Length;
            if ((f ? e.ApproachAtEnd : e.ApproachAtStart) is var (a, back))
            {
                approach = a; toEnd = along + rem; toLine = toEnd - back; leg = i;
                break;
            }
            along += rem;
        }
        // the path its route takes past this approach (#818 phase 5): planned later than the approach is seen, the lane follows it
        // (past the short road pieces between the approach's end and the path: at J2 a 4 m piece over the crosswalk hid it, so the
        // car guessed its move from the road's line and waited for another group than the one it drove on, #971)
        JunctionPathInfo? pathAhead = null;
        if (approach is not null)
            for (int k = leg + 1; k < legs.Count; k++)
            {
                if (legs[k].Edge.Path is { } p) { pathAhead = p; break; }
                if (legs[k].Edge.Length > PathGap) break;
            }
        bool same = approach is not null && approach == car.Approach;
        bool laneAgain = !same || pathAhead != car.PathAhead;
        car.PathAhead = pathAhead;
        float before = same ? car.ToLine : float.MaxValue;
        car.ToLine = toLine;
        car.LaneWanted = car.LaneAim = 0f;
        if (!same)
        {
            car.Approach = approach;
            car.ClearingAmber = car.WasAtRed = car.WaitedPermissive = car.WaitedRoom = car.TurningOnRed = car.DarkArrow = false;
            car.RedStoodSince = -1;
        }
        if (laneAgain)
        {
            if (approach is not null && pathAhead is { } path)
            {
                // a junction path chosen (#818 phase 5): its move, the lane it starts from, the group it goes on
                car.Turn = path.Move;
                car.LaneIndex = approach.LaneNearest(path.FromOffset, OnBusLanes(car));
                int group = path.Site is not null && path.Site == approach.Site && path.Group >= 0 ? path.Group
                    : approach.Site is { } s ? GroupFor(s, approach.Arm, car.Turn) : -1;
                if (group != car.Group) { car.GroupWas = car.Group; car.GroupChangedAt = _signalNow; }
                car.Group = group;
            }
            else if (approach is not null)
            {
                car.Turn = TurnOf(approach, WayPast(legs, leg));
                // (#1107) a bus keeps to the bus lane where it takes its turn (its path not in sight yet: past a transition's piece)
                car.LaneIndex = OnBusLanes(car) && approach.BusLaneFor(car.Turn) is var busLane and >= 0 ? busLane : approach.LaneFor(car.Turn, car.Habit);
                int group = approach.Site is { } s ? GroupFor(s, approach.Arm, car.Turn) : -1;
                if (group != car.Group) { car.GroupWas = car.Group; car.GroupChangedAt = _signalNow; }
                car.Group = group;
            }
        }
        // (#818 phase 5) the path ahead with no lane record to steer by (an unlit junction, an arm without pockets): the car eases
        // from its usual line onto the path's first lane over the last PathLeadIn metres, so it reaches the path on its lane
        if (approach is null || !approach.MultiLane || car.LaneIndex < 0)
        {
            float toPath = 0f;
            for (int i = car.Route.Leg; i < legs.Count && toPath < PathLeadIn; i++)
            {
                var (e, f) = legs[i];
                if (e.Path is { } next && i > car.Route.Leg)
                {
                    var (road, roadForward) = legs[i - 1];
                    float onto = Mathf.Clamp((PathLeadIn - toPath) / (PathLeadIn - 10f), 0f, 1f);
                    car.LaneAim = next.FromOffset - Keep(car, road, roadForward);
                    car.LaneWanted = car.LaneAim * onto;
                    break;
                }
                if (e.Path is not null) break;   // on a path: its own line
                toPath += i == car.Route.Leg ? e.Length - car.Route.Arc : e.Length;
            }
        }
        if (approach is null) return float.MaxValue;

        // its lane: from its usual line onto the original lane's centre, then where its lane goes
        if (approach.MultiLane && car.LaneIndex >= 0)
        {
            float d = Mathf.Max(0f, toLine);
            float onto = Mathf.Clamp((approach.Reach + 15f - d) / 15f, 0f, 1f);
            float centre = approach.LaneCentre - Keep(car, car.Route.Edge, car.Route.Forward);
            car.LaneWanted = centre * onto + approach.Lateral(car.LaneIndex, d);
            car.LaneAim = centre + approach.Lateral(car.LaneIndex, 0f);
            // (#1172) on a road that already has its lane here (an artery's lanes run on before the record's 24 m of them): straight to
            // it, not to the original lane's centre first. Upstream every car rode its usual line, so a queue longer than the record
            // stood in one or two lanes (J13's west arm: L 0, T 5, T 9, TR 20 at its longest)
            if (HasLane(car.Route.Edge, car.Route.Forward, Keep(car, car.Route.Edge, car.Route.Forward) + car.LaneAim))
                car.LaneWanted = car.LaneAim;
            // a bus in the bus lane (#1107): the lane runs along the road, so it stays in it (its usual line is the lane's centre)
            if (approach.Lanes[car.LaneIndex].Kind == ApproachLaneKind.Bus) car.LaneWanted = car.LaneAim;
        }
        if (laneOnly) return float.MaxValue;
        bool crossed = before > 0f && before < float.MaxValue && toLine <= 0f;
        bool pocketLeft = car.Turn == SignalMoves.Left && car.LaneIndex >= 0 && approach.Parent[car.LaneIndex] >= 0
            && approach.Lanes[car.LaneIndex].Moves == SignalMoves.Left;
        if (crossed && pocketLeft) { approach.PocketLefts++; PocketLefts++; }
        // how far from its lane it crossed the line (the lane change lagging the taper), for the probe
        if (crossed && approach.MultiLane && car.LaneIndex >= 0)
        {
            approach.LaneError = Mathf.Max(approach.LaneError, Mathf.Abs(car.Lane - car.LaneWanted));
            approach.Crossings[car.LaneIndex]++;
            // from the original lane's centre, as the records give the lanes (car.Lane is from its usual line)
            approach.OffsetSum[car.LaneIndex] += car.Lane - (approach.LaneCentre - Keep(car, car.Route.Edge, car.Route.Forward));
        }

        if (approach.Site is not { } site || car.Group < 0)
        {
            if (crossed) { approach.GreenCrossings++; LinesCrossed++; }
            return float.MaxValue;
        }
        if (toLine > SignalLookAhead || toLine < -0.5f) return float.MaxValue;
        // (#2291) a shared arrow red behind its approach's amber ball reads amber: a left that went on the dark arrow clears on it
        var aspect = site.Plan.DriverState(car.Group, _signalNow);
        // crossing the line on red, unless it was already clearing a yellow it could not stop for
        if (crossed)
        {
            // (#2291) --arrowcheck-brt: each timetabled bus's lane, group and aspect at a lit stop line (a few an hour)
            if (LogBusCrossings && car.Bus is { Tram: false } ride)
            {
                var bg = site.Plan.Groups[car.Group];
                string laneKind = car.LaneIndex >= 0 && car.LaneIndex < approach.Lanes.Length ? approach.Lanes[car.LaneIndex].Kind.ToString() : "none";
                GD.Print($"[buses] stop line: bus {car.Id} line {ride.Map.Line.Number} arm {approach.Arm} lane {car.LaneIndex} ({laneKind}), "
                    + $"on a bus path {OnBusPath(legs, leg)}, group {car.Group} ({bg.Kind}{(bg.Bus ? ", bus" : "")}) {aspect}, at "
                    + $"{_origin.ToLv95(car.Route.Edge.Points[0]).E:F0},{_origin.ToLv95(car.Route.Edge.Points[0]).N:F0}");
            }
            if (car.TurningOnRed) { RedTurns++; approach.RedTurns++; }
            else if (aspect is SignalAspect.Red && !car.ClearingAmber)
            {
                RedRuns++; approach.RedRuns++; if (OnBusLanes(car)) BusRedRuns++;
                // which car, group and phase, for the probe's verdict (a rare line)
                var g = site.Plan.Groups[car.Group];
                GD.Print($"[trafficcheck] red run: car {car.Id} arm {approach.Arm} lane {car.LaneIndex} turn {car.Turn} group {car.Group} ({g.Kind}, "
                    + $"{g.Moves}) red, changes in {site.Plan.UntilChange(car.Group, _signalNow):0.0} s, was group {car.GroupWas} "
                    + $"({(car.GroupWas >= 0 ? site.Plan.State(car.GroupWas, _signalNow).ToString() : "-")}) changed {(car.GroupChangedAt >= 0 ? _signalNow - car.GroupChangedAt : -1):0.0} s ago, "
                    + $"speed {car.Speed:0.0} m/s, at red before {car.WasAtRed}, path ahead {(pathAhead is null ? "none" : pathAhead.Move.ToString())}, cycle {site.Plan.Cycle:0} s at {_signalNow % site.Plan.Cycle:0.0}");
            }
            else if (car.ClearingAmber) { AmberClears++; approach.AmberClears++; if (aspect is SignalAspect.Red or SignalAspect.RedAmber) ClearedOnRed++; }
            else
            {
                LinesCrossed++;
                approach.GreenCrossings++;
                if (car.WasAtRed) Discharged(approach, car.LaneIndex);
                // (#2265) turn arrows: protected on a shared head's arrow or a BRT left's own head, permissive on a dark one; buses on their transit group
                var crossedOn = site.Plan.Groups[car.Group];
                if (crossedOn.Kind is SignalGroupKind.LeftArrow or SignalGroupKind.RightArrow)
                {
                    if (aspect == SignalAspect.Off) DarkArrowTurns++;
                    else if (crossedOn.OwnHead) OwnHeadTurns++;
                    else ArrowTurns++;
                }
                else if (crossedOn.Kind == SignalGroupKind.Transit && crossedOn.Bus) TransitBusCrossings++;
            }
        }
        // its lane's line: a bike box in front of it keeps cars back
        // (by its front: the line is where its bumper stops, not its middle, #854)
        float stopAt = toLine - 0.5f - CarFront - (car.LaneIndex >= 0 ? Mathf.Max(0f, approach.Lanes[car.LaneIndex].StopBehind) : 0f);
        // (#2228) a turn arrow gone dark: the turn goes on its approach's green, permissive, yielding to what crosses it (OTM Book 12's
        // protected-permissive left; #2246's shared right arrow the same)
        // (#2313) read at its line: one that went in on the arrow's green or amber stays protected and clears the junction when the arrow
        // goes dark behind it; read inside, it gave way mid-turn to the oncoming through cars, which stopped behind it in their band,
        // and each waited for the other (J8's leading dual left: 116 s body on body)
        bool dark = aspect == SignalAspect.Off && site.Plan.Groups[car.Group].Kind is SignalGroupKind.LeftArrow or SignalGroupKind.RightArrow;
        car.DarkArrow = dark && (toLine > 0f || car.DarkArrow);
        // (#2228: Ontario's flashing green, an advance green, is a go: HTA s. 144(12))
        if (aspect is SignalAspect.Green or SignalAspect.FlashingGreen or SignalAspect.FlashingAmber or SignalAspect.Off)
        {
            car.ClearingAmber = false;
            if (toLine <= 0f) return float.MaxValue;
            // a left turn from the shared lane gives way to oncoming traffic: it waits at the line, where its path has no points to
            // wait at inside the junction (#1046: an older tile, no junction paths)
            if (car.Turn == SignalMoves.Left && site.Plan.Groups[car.Group].Kind == SignalGroupKind.Car && pathAhead is not { Yields.Length: > 0 }
                && Oncoming(car, site, approach.Arm))
            {
                if (!car.WaitedPermissive) { car.WaitedPermissive = true; approach.PermissiveWaits++; PermissiveWaits++; }
                return StopWithin(stopAt);
            }
            // a queue does not block the junction: no entering it without room past it (only while it
            // can still stop calmly; one already too close goes)
            if (toLine < RoomLook && car.Speed * car.Speed / 8f < Mathf.Max(stopAt, 0f) + 0.5f && !RoomPast(car, approach, leg, toEnd))
            {
                car.RoomHeld = true;
                if (!car.WaitedRoom) { car.WaitedRoom = true; approach.RoomWaits++; RoomWaits++; }
                return StopWithin(stopAt);
            }
            return float.MaxValue;
        }
        // first sight of it too close to stop even hard (a car just spawned or turned in): it clears
        bool firstSight = before >= SignalLookAhead;
        // one clearing goes on only while it still cannot stop even hard: held up by the car ahead before its line, it stops
        // (#971: kept for good, 15 of 28 cars clearing an amber at J2 crossed their line on red, after the car ahead moved on)
        bool cannotStop = car.Speed * car.Speed / (2f * 6f) > stopAt;
        // and on amber only one that reaches its line before the red, with half a second to spare, at the speed it will have
        // (its own, or the bend's ahead if lower: one that decided at 7.7 m/s slowed to 5.8 for its turn and crossed 0.1 s into
        // the red), else it stops if it can (#971: 8 more crossed on red)
        var (_, bendDir) = car.Route.At(-18f);
        float bend = Mathf.Acos(Mathf.Clamp(car.Route.At(0).Dir.Dot(bendDir), -1f, 1f));
        float reaching = bend > 0.05f ? Mathf.Min(car.Speed, (float)Terrain.Format.TurnSpeed.Of(18f / bend)) : car.Speed;
        bool inTime = aspect == SignalAspect.Amber && reaching > 0.5f
            && (toLine - CarFront) / reaching <= site.Plan.UntilChange(car.Group, _signalNow) - 0.5;
        if (car.ClearingAmber && cannotStop || firstSight && cannotStop
            || aspect == SignalAspect.Amber && car.Speed * car.Speed / (2f * AmberBrake) > stopAt && (inTime || cannotStop))
        {
            car.ClearingAmber = true;
            return float.MaxValue;
        }
        car.ClearingAmber = false;
        // (#2228) where the rules allow it, a right turn (a left from a one-way into a one-way) on red: stopped at the line, into a gap
        if (aspect == SignalAspect.Red && TurnOnRed(car, approach, leg, pathAhead, stopAt, obstacles))
        {
            car.AtRed = false;
            return float.MaxValue;
        }
        if (!car.WasAtRed)
        {
            RedStops++;
            approach.RedStops++;
            if (OnBusLanes(car)) { BusRedStops++; if (site.Plan.Groups[car.Group].Bus) BusGroupStops++; }
        }
        car.AtRed = car.WasAtRed = true;
        return StopWithin(stopAt);
    }

    /// <summary>A car stands this long at its red line (s) before it turns on red: a full stop (HTA s. 144(19): "after stopping").</summary>
    private const double RedTurnStop = 1.0;

    /// <summary>It counts as at its line within this (m) of where it stops for the red: the first in the queue.</summary>
    private const float RedTurnAtLine = 2f;

    /// <summary>
    /// Whether a car at its red may turn now (#2228): its junction's rules allow a turn on red (<see cref="RulesProfile.RightTurnOnRed"/>,
    /// HTA s. 144(19)) and its approach no sign forbids it (<see cref="LaneApproach.NoTurnOnRed"/>, OTM Rb-79); it turns right, or
    /// left from a one-way into a one-way; it is first in the queue and has stood at the line <see cref="RedTurnStop"/> s; and
    /// nothing it would meet on its path (<see cref="JunctionPathInfo.Unprotected"/>: walkers on the crossing, the cross road's cars,
    /// riders and trams on their green, a player) comes within the gap. Once let go it keeps going (<see cref="Vehicle.TurningOnRed"/>),
    /// as one clearing an amber does.
    /// </summary>
    private bool TurnOnRed(Vehicle car, LaneApproach approach, int leg, JunctionPathInfo? path, float stopAt,
        List<(Vector3 Pos, Vector3 Vel)>? obstacles)
    {
        if (car.TurningOnRed) return true;
        if (approach.Site is not { } site || car.Bus is not null) return false;
        if (path is not { } p || p.Site != site) return false;
        if (car.Turn is not (SignalMoves.Right or SignalMoves.Left)) return false;
        // the approach's own flags where the tile states them (#2231's JCTL: the profile, the one-ways and a NO RIGHT TURN ON RED sign
        // already weighed), else the profile's rule: right on red, left one-way into one-way
        var (edge0, forward0) = car.Route.Legs[leg];
        if (!site.Rules.RightTurnOnRed) return false;   // the rules the drivers follow first (--rules, the tile's profile)
        if (edge0.ControlLeaving(forward0) is { } stated)
        {
            if ((stated.Flags & (car.Turn == SignalMoves.Right ? ArmFlags.RightOnRed : ArmFlags.LeftOnRed)) == 0) return false;
        }
        else if (approach.NoTurnOnRed
            || car.Turn == SignalMoves.Left && !OneWayIntoOneWay(car.Route.Legs, leg)) return false;
        double now = Core.GameClock.Now;
        if (car.Speed > StartSpeed || stopAt > RedTurnAtLine) { car.RedStoodSince = -1; return false; }
        if (car.RedStoodSince < 0) car.RedStoodSince = now;
        if (now - car.RedStoodSince < RedTurnStop + car.Reaction) return false;
        var edge = PathEdge(car.Route.Legs, leg, p);
        if (edge is null) return false;
        var none = obstacles ?? _noObstacles;
        foreach (var y in p.Unprotected)
            if (Coming(car, edge, y, none)) return false;
        car.TurningOnRed = true;
        return true;
    }

    private static readonly List<(Vector3 Pos, Vector3 Vel)> _noObstacles = new();

    /// <summary>The edge of the route's legs past <paramref name="leg"/> that is junction path <paramref name="p"/>; null when not within reach.</summary>
    private static LaneEdge? PathEdge(List<(LaneEdge Edge, bool Forward)> legs, int leg, JunctionPathInfo p)
    {
        for (int k = leg + 1; k < legs.Count && k <= leg + 4; k++)
            if (ReferenceEquals(legs[k].Edge.Path, p)) return legs[k].Edge;
        return null;
    }

    /// <summary>
    /// Whether the route turns from a one-way road into a one-way road at the junction after leg <paramref name="leg"/> (#2228: the left
    /// on red Ontario allows, HTA s. 144(19.1)): the road it arrives on and the road past the junction path both one-way.
    /// </summary>
    private static bool OneWayIntoOneWay(List<(LaneEdge Edge, bool Forward)> legs, int leg)
    {
        if (legs[leg].Edge.OneWay == 0) return false;
        for (int k = leg + 1; k < legs.Count && k <= leg + 6; k++)
        {
            var e = legs[k].Edge;
            if (e.Path is not null || e.Connector || e.Length < PathGap) continue;
            return e.OneWay != 0;
        }
        return false;
    }

    /// <summary>
    /// Which way a route goes past a junction: from the end of leg <paramref name="leg"/> to 15 m
    /// into the road it takes (across a connector between trimmed ends, onto the road beyond).
    /// Zero when the legs do not reach that far.
    /// </summary>
    private static Vector3 WayPast(List<(LaneEdge Edge, bool Forward)> legs, int leg)
    {
        var (e, f) = legs[leg];
        var end = f ? e.Points[^1] : e.Points[0];
        for (int i = leg + 1; i < legs.Count; i++)
        {
            var (n, nf) = legs[i];
            if (n.Connector && i + 1 < legs.Count) continue;
            return Into(end, n, nf);
        }
        return Vector3.Zero;
    }

    /// <summary>From a junction point to 15 m into an edge leaving it, flat.</summary>
    private static Vector3 Into(Vector3 from, LaneEdge edge, bool forward)
    {
        float s = Mathf.Min(15f, edge.Length);
        var (p, _) = edge.Sample(forward ? s : edge.Length - s);
        return new Vector3(p.X - from.X, 0f, p.Z - from.Z);
    }

    /// <summary>
    /// The turn a way past the junction makes from an approach: at traffic lights as the plan
    /// names it (the arm it leaves along, <see cref="SignalPlan.Turn"/>); elsewhere within 45
    /// degrees of straight on is through.
    /// </summary>
    private static SignalMoves TurnOf(LaneApproach approach, Vector3 way)
    {
        if (way.LengthSquared() < 1f) return SignalMoves.Through;
        if (approach.Site is { } site)
        {
            var arms = site.Plan.Arms;
            int exit = -1;
            float best = -2f;
            for (int k = 0; k < arms.Count; k++)
            {
                if (k == approach.Arm || !arms[k].Out) continue;
                float d = site.Out[k].Dot(way);
                if (d > best) { best = d; exit = k; }
            }
            return exit < 0 ? SignalMoves.Through : SignalPlan.Turn(arms, approach.Arm, exit);
        }
        var w = way.Normalized();
        var a = -approach.Out;
        if (a.Dot(w) > 0.707f) return SignalMoves.Through;
        return a.Z * w.X - a.X * w.Z > 0f ? SignalMoves.Left : SignalMoves.Right;   // the driver's left is (a.Z, 0, -a.X)
    }

    /// <summary>The group for a turn on an approach: its pocket's arrow, else the main head that carries it.</summary>
    public static int GroupFor(SignalSite site, int arm, SignalMoves turn)
    {
        int any = -1;
        for (int g = 0; g < site.Plan.Groups.Count; g++)
        {
            var group = site.Plan.Groups[g];
            if (group.Arm != arm || (group.Moves & turn) == 0) continue;
            if (group.Kind is SignalGroupKind.LeftArrow or SignalGroupKind.RightArrow) return g;
            if (group.Kind == SignalGroupKind.Car && any < 0) any = g;
        }
        return any;
    }

    /// <summary>
    /// Whether there is room for a car past the junction its leg <paramref name="leg"/> ends at
    /// (<paramref name="toEnd"/> m ahead), the box rule (#1134, <see cref="BoxRule"/>, the user): its exit, from the core up to the
    /// next stop line or junction (as far as its way is planned; <see cref="BoxRule.Reach"/> at most), holds it past every car
    /// on it going its way and every car in the core committed to it. An approach or exit arm flagged <c>AllowBlock</c> lets it go.
    /// </summary>
    private bool RoomPast(Vehicle car, LaneApproach approach, int leg, float toEnd)
    {
        if (approach.AllowBlock) return true;
        // its way planned past the core to the exit's end, so the exit is measured, not guessed free (#1134)
        car.Route.Plan(toEnd + 40f + BoxRule.Reach, l => NextRoad(l, car));
        var legs = car.Route.Legs;
        float across = 0f;
        int i = leg + 1;
        // across the junction: its paths or connectors (#818's cores are paths), and a short road piece before one (the crosswalk's
        // at J2, #971)
        for (; i < legs.Count; i++)
        {
            var e = legs[i].Edge;
            if (!e.Connector && e.Path is null && !(e.Length <= PathGap && i + 1 < legs.Count && (legs[i + 1].Edge.Connector || legs[i + 1].Edge.Path is not null))) break;
            across += e.Length;
        }
        if (i >= legs.Count) return true;
        var (exitAt, exitDir) = car.Route.At(-(toEnd + across + 1f));
        // the exit arm it drives into: the site's arm whose way out is its way
        if (approach.Site is { } site)
        {
            int arm = -1;
            float best = 0.7f;
            for (int k = 0; k < site.Out.Length; k++)
                if (site.Out[k].Dot(exitDir) is var dot && dot > best) (best, arm) = (dot, k);
            if (arm >= 0 && arm < site.Plan.Arms.Count && site.Plan.Arms[arm].AllowBlock) return true;
        }
        // its exit, leg by leg from the core (the user: "look forward through all nodes until it either finds enough space or the
        // stop line"): each leg's road up to the next stop line or junction, less the cars on it going its way (those in the core
        // heading onto it on the first), until one more car fits; a way planned no further than the room found is free beyond
        _exitRoom.Clear();
        float measured = 0f;
        bool open = true;
        LaneApproach? lineAt = null;
        int lineLeg = -1;
        for (int k = i; k < legs.Count && measured < BoxRule.Reach; k++)
        {
            var (e, f) = legs[k];
            // (#2717) the core of the next junction a few metres on (a divided road's two crossings, a junction split in two): no room
            // in it, its cars counted, and the road past it measured on, as far as a stop line or the reach. Stopped at that core, the
            // exit was the 4 m between the two and held a car at its line through every green (Lausanne, 2537633,1152966: 12 s and on)
            if (e.Connector || e.Path is not null) { _exitRoom.Add((legs[k], 0f, 0)); continue; }
            // (#2381, the user: "cars on the left lane kinda get stuck during their green phase") a road with two lanes its way holds
            // two queues: the cars on it count from both, so its room is its length per lane (the leg of a next approach whose lanes
            // count apart, below, keeps one lane's)
            int lanes = Math.Max(1, e.OneWay != 0 ? e.OneWayLanes : f ? e.LanesFwd : e.LanesBwd);
            float room = e.Length * lanes;
            bool line = false;
            if ((f ? e.ApproachAtEnd : e.ApproachAtStart) is var (lineApproach, back))
                (line, room, lineAt, lineLeg) = (true, Mathf.Max(0f, e.Length - back) * (lineApproach.MultiLane ? 1 : lanes), lineApproach, k);
            _exitRoom.Add((legs[k], room, 0));
            measured += room / (line && lineAt!.MultiLane ? 1 : lanes);   // (metres along the road, not lane-metres)
            if (line) { open = false; break; }
        }
        if (_exitRoom.Count == 0) return open;
        // the lane it will stand in at that line, chosen as Approach will choose it there: the lane its junction path past it starts
        // from, else the one whose arrows show its turn
        int myLane = -1;
        if (lineAt is { MultiLane: true })
        {
            for (int k = lineLeg + 1; k < legs.Count && myLane < 0; k++)
            {
                if (legs[k].Edge.Path is { } p) myLane = lineAt.LaneNearest(p.FromOffset);
                else if (legs[k].Edge.Length > PathGap) break;
            }
            if (myLane < 0) myLane = lineAt.LaneFor(TurnOf(lineAt, WayPast(legs, lineLeg)), car.Habit);
        }
        float reach = measured + 10f;
        foreach (var other in _cars)
        {
            if (other == car || MathX.Flat(other.Head - exitAt).LengthSquared() > reach * reach) continue;
            int at = _exitRoom.FindIndex(x => x.Leg == (other.Route.Edge, other.Route.Forward));
            if (at < 0 && (other.Route.Edge.Connector || other.Route.Edge.Path is not null))
            {
                var olegs = other.Route.Legs;
                for (int k = other.Route.Leg + 1; k < olegs.Count && k <= other.Route.Leg + 4; k++)
                    if (_exitRoom.FindIndex(x => x.Leg == olegs[k]) is >= 0 and var onto) { at = onto; break; }
                if (at > 0) at = 0;   // (committed from the core: it stands at the exit's start first)
            }
            // (#1172) on an exit whose next approach has lanes side by side, only the cars in the lane this car will stand in: a car
            // in the other lane takes none of its room (the strip from J5a to J5b, a left pocket beside the through lane: each car
            // counted 7.5 m of the one lane, the strip "filled" at half its cars)
            if (at >= 0 && myLane >= 0 && other.Approach == lineAt && other.LaneIndex >= 0 && other.Route.Edge.Path is null && !other.Route.Edge.Connector
                && Mathf.Max(0f, other.ToLine) is var od && Mathf.Abs(lineAt!.Lateral(other.LaneIndex, od) - lineAt.Lateral(myLane, od)) > LaneApart) continue;
            if (at >= 0) _exitRoom[at] = _exitRoom[at] with { Cars = _exitRoom[at].Cars + 1 };
        }
        _exitSpans.Clear();
        foreach (var x in _exitRoom) _exitSpans.Add((x.Room, x.Cars));
        return BoxRule.Fits(_exitSpans, open);
    }

    /// <summary>The legs of an exit being measured, each its room and the cars on it (<see cref="RoomPast"/>), one list for the traffic's life.</summary>
    private readonly List<(( LaneEdge, bool) Leg, float Room, int Cars)> _exitRoom = new();
    private readonly List<(float Room, int Cars)> _exitSpans = new();

    /// <summary>
    /// The longest two standing cars have stood body on body (heads under 2.5 m apart, s, #1134): the probe fails over
    /// <see cref="OverlapFails"/> (two cars that block each other for good).
    /// </summary>
    public float OverlapLongest { get; private set; }
    public const float OverlapFails = 15f;

    /// <summary>
    /// Generated cars that started, where their lane put them, too fast to stop behind a car ahead in it even braking hard (#1195: the
    /// probe fails on any; they stop on its last car).
    /// </summary>
    public int HotStarts { get; private set; }

    /// <summary>A generated car on its first step, placed on its lane (#1195): whether it can still stop behind the car ahead on its way.</summary>
    private void CheckStart(Vehicle car)
    {
        var (_, dir) = car.Route.At(0);
        var right = new Vector3(-dir.Z, 0f, dir.X).Normalized();
        foreach (var other in _cars)
        {
            if (other == car) continue;
            var d = other.Head - car.Head;
            float along = d.Dot(dir);
            if (along <= 0f || along > FollowLook || Mathf.Abs(d.Y) > 3f || other.Route.At(0).Dir.Dot(dir) < 0.3f) continue;
            // in its way as StepCar follows: by its line now, or on its route's line where its lane takes it (a strip opening)
            if (Mathf.Abs(d.Dot(right)) > AheadWidth && !OnLineAhead(car, other.Head, d.Length())) continue;
            // bodies touch at a car's length apart; it brakes at 6 m/s²
            if (car.Speed * car.Speed <= other.Speed * other.Speed + 2f * 6f * Mathf.Max(0f, along - 2f * CarFront)) continue;
            if (++HotStarts <= 5)
            {
                var (e, n) = _origin.ToLv95(car.Head);
                GD.Print($"[traffic] a car started too fast behind one in its lane (#1195) at {e:F0},{n:F0}: v {car.Speed:F1}, {along:F1} m behind one at {other.Speed:F1}, lane {car.Lane:F2} strip {car.Strip}, t {Core.GameClock.Now:F1}");
            }
            return;
        }
    }

    /// <summary>Lane changes begun, and those that crossed more than one lane at once (#1134: must stay 0).</summary>
    public int LaneChanges { get; private set; }

    /// <summary>Riders or walkers in a car lane passed by moving into the lane beside (#2381).</summary>
    public int CrosserPasses { get; private set; }

    /// <summary>A car looks this far ahead for a slower rider in its lane to pass (m), and is past one this far behind it (#2381).</summary>
    private const float PassLook = 30f, PassBack = 10f;

    /// <summary>
    /// Passing a rider (#2381, the user: cars stood behind riders on green and stopped mid-turn; "cars pass riders"): on an ordinary
    /// stretch, where nothing else steers its lane (no lane record, transition or junction path), a car with a slower rider or walker
    /// ahead in its line moves into a same-way lane beside it that is clear of cars and riders, the left first, and back to its usual
    /// line once nothing slow is left in that from <see cref="PassBack"/> m behind to <see cref="PassLook"/> m ahead and it is clear.
    /// The lane change itself goes as every other does (<see cref="LaneChoice.Aim"/>); the following of the rider ends once it is
    /// beside (<see cref="FollowCrossers"/> reads only its line). Where the lanes are steered, it drops the pass.
    /// </summary>
    private void PassCrossers(Vehicle car, LaneEdge edge, bool forward, Vector3 dir, Vector3 rightOf)
    {
        if (_crossersInLane == 0 && car.Passing == 0f) return;
        if (edge.Path is not null || edge.Transition is not null || car.LaneWanted != 0f || car.LaneAim != 0f || car.Bus is not null || edge.LaneWidth <= 0f)
        {
            car.Passing = 0f;
            return;
        }
        float keep = Keep(car, edge, forward);
        if (car.Passing == 0f)
        {
            if (!SlowCrosser(car, dir, rightOf, 0f, 0.5f, PassLook, CruiseSpeed(edge.Class) * 0.8f)) return;
            for (int side = 0; side < 2; side++)
            {
                float shift = side == 0 ? -edge.LaneWidth : edge.LaneWidth;
                if (!HasLane(edge, forward, keep + shift)) continue;
                float lateral = shift - car.Lane;
                if (!LaneClear(car, dir, rightOf, lateral) || SlowCrosser(car, dir, rightOf, lateral, -5f, PassLook, float.MaxValue)) continue;
                car.Passing = shift;
                CrosserPasses++;
                break;
            }
        }
        else if (!SlowCrosser(car, dir, rightOf, -car.Lane, -PassBack, PassLook, float.MaxValue) && LaneClear(car, dir, rightOf, -car.Lane))
            car.Passing = 0f;
        car.LaneWanted += car.Passing;
    }

    /// <summary>Whether a rider or walker in the road, slower than <paramref name="slower"/> along the car's way, is in the line
    /// <paramref name="lateral"/> m right of the car from <paramref name="from"/> to <paramref name="to"/> m ahead of its nose.</summary>
    private bool SlowCrosser(Vehicle car, Vector3 dir, Vector3 rightOf, float lateral, float from, float to, float slower)
    {
        for (int o = CrosserFrom(car.Head.X - to); o < _crossers.Count && _crossers[o].Pos.X <= car.Head.X + to; o++)
        {
            var c = _crossers[o];
            if (!c.InLane) continue;
            var d = c.Pos - car.Head;
            float along = d.Dot(dir), v = c.Vel.Dot(dir);
            if (along < from || along > to || Mathf.Abs(d.Y) > 3f || Mathf.Abs(d.Dot(rightOf) - lateral) > AheadWidth || v < -0.3f || v > slower) continue;
            return true;
        }
        return false;
    }

    /// <summary>Whether no car going this way is in the line <paramref name="lateral"/> m right of the car from 15 m behind to 20 m ahead.</summary>
    private bool LaneClear(Vehicle car, Vector3 dir, Vector3 rightOf, float lateral)
    {
        foreach (var o in _cars)
        {
            if (o == car) continue;
            var d = o.Head - car.Head;
            if (Mathf.Abs(d.X) > 25f || Mathf.Abs(d.Z) > 25f || Mathf.Abs(d.Y) > 3f) continue;
            float along = d.Dot(dir);
            if (along < -15f || along > 20f || Mathf.Abs(d.Dot(rightOf) - lateral) > 1.8f || o.Route.At(0).Dir.Dot(dir) < 0.3f) continue;
            return false;
        }
        return true;
    }
    public int MultiLaneJumps { get; private set; }

    /// <summary>
    /// Cars whose body was put down more than <see cref="BodyJump"/> m further than they drove in a tick (#2299: one at a transition's
    /// start stood inside the car ahead the moment after): counted, the first logged.
    /// </summary>
    public int BodyJumps { get; private set; }
    /// <summary>Of <see cref="BodyJumps"/>, those in a tick the car stepped between a junction path and a road (#3020).</summary>
    public int BodyJumpsAtPaths { get; private set; }

    /// <summary>
    /// Steps between a junction path and a road that is not its own (#3020: <see cref="LaneGraph.Joins"/>), and the largest
    /// distance one put the body down further than the car drove (m). Counted only when a car changes edge.
    /// </summary>
    public int WrongJoins { get; private set; }
    public float WrongJoinStep { get; private set; }

    /// <summary>Cars stuck 5 s on a two-way road that turned round (#2299), and the times one waited for room in the other lane first.</summary>
    public int TurnRounds { get; private set; }
    public int TurnRoundsHeld { get; private set; }

    /// <summary>
    /// Room for <paramref name="car"/> to turn round onto <paramref name="spot"/>, heading <paramref name="way"/> (#2299): no car going that
    /// way within a lane of it from <see cref="SpawnClear"/> m behind to 8 m ahead (one behind could not stop; one ahead it would stand on).
    /// </summary>
    private bool TurnRoom(Vehicle car, Vector3 spot, Vector3 way)
    {
        foreach (var c in _cars)
        {
            if (c == car || c.Route.At(0).Dir.Dot(way) < 0.5f) continue;
            var d = MathX.Flat(c.Head - spot);
            float along = d.Dot(way);
            if (along > -SpawnClear && along < 8f && (d - way * along).Length() < 3f) return false;
        }
        return true;
    }
    private const float BodyJump = 1f;

    /// <summary>
    /// Of the paths side by side to one exit with one move (<paramref name="same"/>), the one a car takes (#1134, LaneChoice.Pick): the
    /// lane with the fewest cars already heading for it, biased to the side its next turn after the junction lies on.
    /// </summary>
    private (LaneEdge, bool) PickLane(List<(LaneEdge Edge, bool Forward)> same, Vehicle? car, (LaneEdge Edge, bool Forward)? road = null)
    {
        if (same.Count == 1) return same[0];
        var lanes = new List<(float Offset, int Queued)>(same.Count);
        foreach (var o in same)
        {
            int queued = 0;
            foreach (var c in _cars) if (ReferenceEquals(c.PathAhead, o.Edge.Path)) queued++;
            lanes.Add((o.Edge.Path!.FromOffset, queued));
        }
        var next = SignalMoves.None;
        if (car?.Planned is { } way)
        {
            int at = way.FindIndex(w => w.Item1.Path is not null && w.Item1.KeyEnd == same[0].Edge.KeyEnd);
            for (int k = at + 1; at >= 0 && k < way.Count; k++)
                if (way[k].Item1.Path is { } p) { next = p.Move; break; }
        }
        // (where the car drives now, in the paths' frame: its lane off its usual line on the road leading in, #2381)
        float current = car is not null && road is { } r ? car.Lane + Keep(car, r.Edge, r.Forward) : float.NaN;
        return same[LaneChoice.Pick(lanes, next, car?.Habit ?? 0u, current)];
    }

    /// <summary>(#2381) Where to log why cars stand still (<c>TRAFFICWHY=E,N</c>, within 120 m), else null.</summary>
    private static readonly (double E, double N)? WhyAt = System.Environment.GetEnvironmentVariable("TRAFFICWHY") is { } w
        && w.Split(',') is [var we, var wn] ? (double.Parse(we, System.Globalization.CultureInfo.InvariantCulture), double.Parse(wn, System.Globalization.CultureInfo.InvariantCulture)) : null;
    private int _whyLogged;

    /// <summary>(#2381) A car standing 3 s near <see cref="WhyAt"/>: once per stop, the rule that holds it and the chain of cars ahead.</summary>
    private void LogWhy(Vehicle car, (double E, double N) at, float dt)
    {
        car.StandFor = car.Speed < 0.3f ? car.StandFor + dt : 0f;
        if (car.StandFor < 3f || car.WhyLogged || _whyLogged > 200) { if (car.StandFor < 3f) car.WhyLogged = false; return; }
        var (e, n) = _origin.ToLv95(car.Head);
        if (Math.Abs(e - at.E) > 120 || Math.Abs(n - at.N) > 120) return;
        car.WhyLogged = true;
        _whyLogged++;
        var line = new System.Text.StringBuilder($"[why] t {Core.GameClock.Now:F1} at {e:F0},{n:F0}");
        var v = car;
        for (int k = 0; k < 6 && v is not null; k++)
        {
            var (ve, vn) = _origin.ToLv95(v.Head);
            line.Append($" | {(k == 0 ? "car" : "ahead")} {v.Habit % 1000} {ve:F0},{vn:F0} v {v.Speed:F1} by {v.LimitBy} turn {v.Turn} lane {v.Lane:F1}/{v.LaneWanted:F1}{(v.Route.Edge.Path is not null ? " path" : "")}{(v.Route.Edge.Transition is not null ? " trans" : "")} red {v.AtRed} room {v.RoomHeld} gap {v.GapWaiting}/{v.GapHeld} q {v.Queued}");
            if (v.LimitBy == "crosser")
            {
                var (_, vd) = v.Route.At(0);
                var vr = new Vector3(-vd.Z, 0f, vd.X);
                foreach (var c in _crossers)
                    if ((c.Pos - v.Head).Length() < 15f)
                        line.Append($" [{c.Kind} along {(c.Pos - v.Head).Dot(vd):F1} across {(c.Pos - v.Head).Dot(vr):F1} v {c.Vel.Dot(vd):F1} inlane {c.InLane}]");
            }
            v = v.LimitOther;
        }
        GD.Print(line.ToString());
    }

    /// <summary>Green stands logged so far (#1134).</summary>
    private int GreenStandsLogged, ContactsLogged;

    /// <summary>Cars that passed one coming the other way on a narrow carriageway, moved over at a crawl (#1180).</summary>
    public int NarrowPasses { get; private set; }

    /// <summary>A carriageway narrower than this holds no two cars side by side (m): two 1.9 m cars and 0.6 m between them (#1134).</summary>
    public const float TwoCarsWide = 4.4f;

    private static bool Narrow(LaneEdge e) =>
        !e.Connector && e.Path is null && e.OneWay == 0 && (e.Flags & RoadFlags.Divided) == 0 && e.Width < TwoCarsWide && e.Length > 6f;

    /// <summary>
    /// The one-carriageway stretch rule (#1134): where a car's way within 60 m leads into a two-way edge too narrow for two cars side
    /// by side (<see cref="TwoCarsWide"/>) and a car is on it the other way, or nearer to it the other way (the lower habit first on a
    /// tie), how far it may still go: to the stretch's start, or to the start of the junction's core before it. Null: it goes. A car
    /// on the stretch or in a core goes on: whoever is on it first has it. Since #1180 only on a road under
    /// <see cref="NarrowPass.MinWidth"/>: on a wider one the two pass each other, moved over at a crawl.
    /// </summary>
    private float? NarrowAhead(Vehicle car)
    {
        var cur = car.Route.Edge;
        if (Narrow(cur) || cur.Path is not null || cur.Connector) return null;
        var legs = car.Route.Legs;
        float along = cur.Length - car.Route.Arc, coreAt = -1f;
        for (int i = car.Route.Leg + 1; i < legs.Count && along < 60f; i++)
        {
            var (e, f) = legs[i];
            if (e.Connector || e.Path is not null) { if (coreAt < 0f) coreAt = along; along += e.Length; continue; }
            if (Narrow(e))
            {
                float entry = coreAt >= 0f ? coreAt : along;
                // (where the two pass each other moved over, #1180, nobody waits: only a road too narrow even for that)
                if (NarrowPass.Fits(e.Width)) return null;
                return NarrowTaken(car, e, f, entry) ? Mathf.Max(0f, entry - 2f) : null;
            }
            coreAt = -1f;
            along += e.Length;
        }
        return null;
    }

    /// <summary>Whether a car is on <paramref name="e"/> against <paramref name="f"/>, or about to enter it that way before <paramref name="car"/> (<paramref name="entry"/> m off).</summary>
    private bool NarrowTaken(Vehicle car, LaneEdge e, bool f, float entry)
    {
        foreach (var other in _cars)
        {
            if (other == car || MathX.Flat(other.Head - car.Head).LengthSquared() > (e.Length + 80f) * (e.Length + 80f)) continue;
            if (other.Route.Edge == e) { if (other.Route.Forward != f) return true; continue; }
            var olegs = other.Route.Legs;
            float d = other.Route.Edge.Length - other.Route.Arc;
            for (int k = other.Route.Leg + 1; k < olegs.Count && k <= other.Route.Leg + 4 && d < 60f; k++)
            {
                if (olegs[k].Item1 == e)
                {
                    if (olegs[k].Item2 != f && (d < entry || d == entry && other.Habit < car.Habit)) return true;
                    break;
                }
                d += olegs[k].Item1.Length;
            }
        }
        return false;
    }



    /// <summary>Whether a car comes the other way through a signalised junction: on the opposite approach, near its line and moving.</summary>
    private bool Oncoming(Vehicle car, SignalSite site, int arm)
    {
        int opposite = -1;
        float most = 0f;
        for (int k = 0; k < site.Out.Length; k++)
        {
            float d = -site.Out[k].Dot(site.Out[arm]);
            if (k != arm && d > most) { most = d; opposite = k; }
        }
        if (opposite < 0 || most < 0.7f) return false;
        foreach (var other in _cars)
            if (other != car && other.Approach is { } oa && oa.Site == site && oa.Arm == opposite && other.ToLine < 40f && other.ToLine > -12f
                && other.Speed > 1f && !other.AtRed)
                return true;
        return false;
    }

    // ---- permissive turns: in to the conflict point, and wait there for a gap (#1046) ---------

    /// <summary>The gap a turning car accepts (s): it goes unless a mover it gives way to reaches the conflict sooner (a permissive left's critical gap is ~4-5 s).</summary>
    private const float AcceptGap = 4.5f;

    /// <summary>Its front stands this far short of the other's band (m).</summary>
    private const float GapMargin = 1f;

    /// <summary>A car looks this far ahead for a junction path with points to give way at, and as far along the movers' ways (m).</summary>
    private const float GapLook = 60f;

    /// <summary>A start (#1046): under this speed (m/s) a car stands; let go, it starts its <see cref="Vehicle.Reaction"/> and this later (s): 0.75-1.25 s.</summary>
    private const float StartSpeed = 0.5f, StartLag = 0.25f;

    /// <summary>
    /// The speed a car may still do toward a point on the junction path ahead where it gives way (#1046): on its green a turn that
    /// yields (<see cref="JunctionPathInfo.Yields"/>) pulls into the junction up to just short of the first such point a mover is
    /// coming to (<see cref="Coming"/>), not into an earlier band it would stand in, and goes once the gap comes; already past its
    /// line, it clears on amber or red. One still before its line waits there unless it would stand fully past it behind the cars
    /// already waiting in the junction. +∞ when nothing holds it.
    /// </summary>
    private float GapWait(Vehicle car, float dt, List<(Vector3 Pos, Vector3 Vel)> obstacles)
    {
        var inside = car.GapWaiting ? car.GapPath : null;
        car.GapWaiting = car.GapHeld = false;
        float result = float.MaxValue;
        var legs = car.Route.Legs;
        float along = -car.Route.Arc;
        for (int i = car.Route.Leg; i < legs.Count && along < GapLook && result == float.MaxValue; i++)
        {
            var (e, forward) = legs[i];
            if (forward && e.Path is { } p && (car.TurningOnRed || car.DarkArrow ? p.Unprotected : p.Yields) is { Length: > 0 } yields)
            {
                float stop = float.MaxValue;
                for (int k = 0; k < yields.Length; k++)
                {
                    float wait = along + yields[k].At - CarFront - GapMargin;
                    if (wait < -1.5f || !Coming(car, e, yields[k], obstacles)) continue;
                    // not standing in an earlier band it has not passed yet: it waits short of that one
                    for (int j = 0; j < k; j++)
                    {
                        float earlier = along + yields[j].At - CarFront - GapMargin;
                        if (earlier >= -1.5f && wait - CarFront < along + yields[j].Out) wait = Mathf.Min(wait, earlier);
                    }
                    stop = wait;
                    break;
                }
                // (too close to stop even hard: committed, it goes)
                if (stop < float.MaxValue && car.Speed * car.Speed / 12f <= Mathf.Max(stop, 0f) + 1f)
                {
                    car.GapPath = p;
                    result = StopWithin(stop);
                    // before its line, behind the cars waiting in the junction: it goes in only to stand fully past its line
                    if (car.ToLine <= 0f || car.Approach?.Site != p.Site) car.GapWaiting = true;
                    else if (WaitingOn(car, p) is var ahead and > 0 && stop - ahead * QueueSpacing - CarFront < car.ToLine + 0.5f)
                    {
                        car.GapHeld = true;
                        result = Mathf.Min(result, StopWithin(car.ToLine - 0.5f - CarFront));
                    }
                }
            }
            along += e.Length;
        }
        // --trafficcheck: cars that stood in a junction for a gap, the longest wait, those that left it on amber or red
        if (car.GapWaiting && car.Speed < StartSpeed)
        {
            if (car.GapFor == 0f) InsideWaits++;
            car.GapFor += dt;
        }
        else if (inside is not null && !(car.GapWaiting && car.GapPath == inside) && car.GapFor > 0f)
        {
            LongestInsideWait = Mathf.Max(LongestInsideWait, car.GapFor);
            if (inside.Site is { } site && site.Plan.State(inside.Group, _signalNow) != SignalAspect.Green) ClearedInside++;
            car.GapFor = 0f;
        }
        return result;
    }

    /// <summary>
    /// Whether a mover the car on <paramref name="path"/> gives way to at <paramref name="y"/> is in the conflict or reaches it within
    /// <see cref="AcceptGap"/>: a car whose way goes onto that movement's path (by where its body comes into this car's lane), a
    /// player or a racer at the conflict or closing on it, a walker, rider or tram of the point's kind (<see cref="CrosserComing"/>,
    /// #1060: the modes' movers, from <see cref="_crossers"/>).
    /// </summary>
    private bool Coming(Vehicle car, LaneEdge path, PathYield y, List<(Vector3 Pos, Vector3 Vel)> obstacles)
    {
        var (at, _) = path.Sample((y.At + y.Out) * 0.5f);
        float zone = (y.Out - y.At) * 0.5f + 1f;
        foreach (var (pos, vel) in obstacles)
        {
            var d = MathX.Flat(at - pos);
            float dist = d.Length();
            if (dist < zone) return true;
            float closing = (vel.X * d.X + vel.Z * d.Z) / dist;
            if (dist < GapLook && closing > 0.5f && (dist - zone) / closing < AcceptGap) return true;
        }
        if (CrosserComing(at, zone, y.Mover)) return true;
        if (y.Edge is not { } other) return false;
        _xKey.Head.X = at.X - GapLook - 20f;
        int from = _byX.BinarySearch(_xKey, ByX);
        for (int o = from < 0 ? ~from : from; o < _byX.Count && _byX[o].Head.X <= at.X + GapLook + 20f; o++)
        {
            var c = _byX[o];
            if (c == car) continue;
            var cl = c.Route.Legs;
            float d = -c.Route.Arc;
            int i = c.Route.Leg;
            for (; i < cl.Count && d < GapLook && cl[i].Edge != other; i++) d += cl[i].Edge.Length;
            if (i >= cl.Count || cl[i].Edge != other) continue;
            // one whose light does not let it in (red, or an amber it stops for) and that can still stop short of the path will stop
            // there: not coming (#1046: lefts waited inside a whole green for oncoming cars 90 m out, on their way to their red)
            if (i > c.Route.Leg && other.Path is { Site: { } site, Group: >= 0 } op && op.Group < site.Plan.Groups.Count
                && site.Plan.State(op.Group, _signalNow) is var aspect
                && !(aspect is SignalAspect.Green or SignalAspect.FlashingGreen or SignalAspect.FlashingAmber or SignalAspect.Off || aspect == SignalAspect.Amber && c.ClearingAmber)
                && c.Speed * c.Speed / 12f < d - 1f)
                continue;
            d += y.Enter;
            // in this car's lane now, until it is past by its length and the lane
            if (d <= 0f)
            {
                if (d > -(2f * CarFront + 2f * ConflictPoints.CarBody + 3.5f)) return true;
                continue;
            }
            if (d / Mathf.Max(c.Speed, 0.1f) < AcceptGap) return true;
        }
        return false;
    }

    /// <summary>For <c>--trafficcheck</c>'s gap shot (#1046): a car that has stood over a second in a junction for a gap, its light not red yet, within <paramref name="within"/> m.</summary>
    public Vector3? StandingForGap(Vector3 near, float within)
    {
        foreach (var c in _cars)
            if (c.GapWaiting && c.GapFor > 1f && MathX.Flat(c.Head - near).Length() < within
                && c.GapPath is { Site: { } site, Group: >= 0 } p && site.Plan.State(p.Group, _signalNow) is not (SignalAspect.Red or SignalAspect.RedAmber))
                return c.Head;
        return null;
    }

    /// <summary>Cars standing in the junction for a gap on path <paramref name="p"/> (#1046), near <paramref name="car"/>.</summary>
    private int WaitingOn(Vehicle car, JunctionPathInfo p)
    {
        int n = 0;
        _xKey.Head.X = car.Head.X - GapLook;
        int from = _byX.BinarySearch(_xKey, ByX);
        for (int o = from < 0 ? ~from : from; o < _byX.Count && _byX[o].Head.X <= car.Head.X + GapLook; o++)
        {
            var c = _byX[o];
            if (c != car && c.GapWaiting && ReferenceEquals(c.GapPath, p) && c.Speed < 2f) n++;
        }
        return n;
    }

    /// <summary>Two queued cars crossing their lane's line further apart than this (s) are two queues (#1046).</summary>
    private const double DischargeGap = 6;

    /// <summary>
    /// A car that stood at red crossed its line on green (#1046, <c>--trafficcheck</c>): the time since the car before it in that
    /// lane's queue did, by its place in the queue (the second car's, the third's, ...; the fifth's and later together).
    /// </summary>
    private void Discharged(LaneApproach approach, int lane)
    {
        int i = Math.Clamp(lane, 0, approach.LastDischarge.Length - 1);
        double gap = _now - approach.LastDischarge[i];
        approach.LastDischarge[i] = _now;
        approach.QueuePlace[i] = gap < DischargeGap ? approach.QueuePlace[i] + 1 : 1;
        if (approach.QueuePlace[i] < 2) return;
        int place = Math.Min(approach.QueuePlace[i], HeadwaySum.Length - 1);
        HeadwaySum[place] += gap;
        HeadwayCount[place]++;
    }

    /// <summary>Queue discharge headways (#1046): their sum (s) and count by place in the queue, 2 to 5 (5: the fifth and later).</summary>
    public double[] HeadwaySum { get; } = new double[6];
    public int[] HeadwayCount { get; } = new int[6];
    /// <summary>Cars that stood in a junction for a gap (#1046), the longest such wait (s), and those that left it on amber or red.</summary>
    public int InsideWaits { get; private set; }
    public float LongestInsideWait { get; private set; }
    public int ClearedInside { get; private set; }

    /// <summary>The traffic's own time (s), for the probe's headways.</summary>
    private double _now;

    /// <summary>
    /// For <c>--trafficcheck</c>'s capture (#353): the cars on an approach that read group
    /// <paramref name="group"/> there, from 2 m past its line to <paramref name="within"/> m before
    /// it: standing (under 0.5 m/s), and all of them.
    /// </summary>
    public (int Standing, int All) Queue(LaneApproach approach, int group, float within)
    {
        int standing = 0, all = 0;
        foreach (var c in _cars)
            if (c.Approach == approach && c.Group == group && c.ToLine > -2f && c.ToLine < within)
            {
                all++;
                if (c.Speed < 0.5f) standing++;
            }
        return (standing, all);
    }

    /// <summary>Movers dropped for standing still too long (cars 20 s, walkers and riders 30 s), by <see cref="MoverKind"/> (#1134, the probe).</summary>
    public readonly int[] StuckDropped = new int[5];

    /// <summary>
    /// For the probe (#1134): the cars standing (under 0.5 m/s) on an approach within <paramref name="within"/> m before its line,
    /// whatever their group.
    /// </summary>
    public int Standing(LaneApproach approach, float within)
    {
        int n = 0;
        foreach (var c in _cars)
            if (c.Approach == approach && c.ToLine > -2f && c.ToLine < within && c.Speed < 0.5f) n++;
        return n;
    }

    /// <summary>
    /// <see cref="Standing"/> by the lane each car stands in (#1172, the probe: lanes filling evenly): the lane whose centre where it
    /// stands is nearest its line (before a pocket opens, the lane it branches from; a lane the road has there already, at its place), into <paramref name="counts"/> (one per lane of the approach).
    /// </summary>
    public void StandingByLane(LaneApproach approach, float within, int[] counts)
    {
        Array.Clear(counts);
        foreach (var c in _cars)
        {
            if (c.Approach != approach || c.ToLine <= -2f || c.ToLine >= within || c.Speed >= 0.5f) continue;
            float off = c.Lane - (approach.LaneCentre - Keep(c, c.Route.Edge, c.Route.Forward));
            int best = -1;
            float bestGap = float.MaxValue, d = Mathf.Max(0f, c.ToLine);
            for (int k = 0; k < approach.Lanes.Length; k++)
                if (approach.Lanes[k].Kind == ApproachLaneKind.Car
                    && Mathf.Min(Mathf.Abs(approach.Lateral(k, d) - off),
                        HasLane(c.Route.Edge, c.Route.Forward, approach.LaneCentre + approach.Lanes[k].Offset) ? Mathf.Abs(approach.Lanes[k].Offset - off) : float.MaxValue)
                       + (approach.Parent[k] >= 0 ? 0.01f : 0f) is var gap && gap < bestGap) (best, bestGap) = (k, gap);
            if (best >= 0 && best < counts.Length) counts[best]++;
        }
    }

    /// <summary>Cars waiting at a red light now (#353).</summary>
    public int AtRedCars => _cars.Count(c => c.AtRed);
    /// <summary>Signalised approaches in the road graph (#353).</summary>
    public int SignalApproaches => _roads?.Approaches.Count(a => a.Site is not null) ?? 0;
    /// <summary>Since the start (#353): cars that crossed a stop line on red (must stay 0), came to read red and stopped, cleared a yellow they could not stop for, crossed on green (or at a junction without lights), turned left from a pocket, waited at the line to turn left across oncoming traffic, waited for room past the junction.</summary>
    public int RedRuns { get; private set; }

    /// <summary>Since the start (#2228): cars that turned on their red after stopping (right turn on red, left one-way into one-way).</summary>
    public int RedTurns { get; private set; }

    /// <summary>Cars onto a junction path (#818 phase 5), and the largest sideways step at the hand-over onto one and off one (m).</summary>
    public int PathEntries { get; private set; }

    /// <summary><c>--feed-turns</c> (#854): the moves fed cars took at their junction (left, straight on, right), and how many not the one they drew.</summary>
    public readonly int[] FedMoves = new int[3];
    public readonly int[] FeedFails = new int[3];
    public int FedMovesMissed { get; private set; }
    /// <summary>Cars that crossed their line on red while clearing an amber they had not stopped for (#971).</summary>
    public int ClearedOnRed { get; private set; }

    /// <summary><c>--trafficcheck</c> (#854): pairs of cars on one spot this tick (within 1 m), and the most in any tick.</summary>
    public int DoubledNow { get; private set; }
    private static readonly bool LogSteps = CmdArgs.Has("--log-steps");
    private int _doubledLogged;
    public int DoubledMost { get; private set; }
    public float PathStepIn { get; private set; }
    public float PathStepOut { get; private set; }
    public int PathStepsOver1m { get; private set; }
    /// <summary>Cars that took a transition's lane to follow toward a junction path (#818 phase 5), and the transitions' pieces in the graph.</summary>
    public int TransitionFollows { get; private set; }
    public int TransitionPieces => _roads?.Transitions ?? 0;
    public int RedStops { get; private set; }
    public int AmberClears { get; private set; }
    public int LinesCrossed { get; private set; }
    /// <summary>#2265: stop lines crossed on a shared head's turn arrow (green or amber), on a BRT left's own arrow head, on a dark arrow (permissive, giving way), and by buses on their transit group.</summary>
    public int ArrowTurns { get; private set; }
    public int OwnHeadTurns { get; private set; }
    public int DarkArrowTurns { get; private set; }
    public int TransitBusCrossings { get; private set; }
    public int PocketLefts { get; private set; }
    public int PermissiveWaits { get; private set; }
    public int RoomWaits { get; private set; }

    /// <summary>A car itself on a yielding approach to that junction (waiting at its own line or about to).</summary>
    private static bool IsWaiting(Vehicle v, Vector3 junction)
    {
        var (edge, forward) = v.Route.Legs[v.Route.Leg];
        if ((edge.Yield & (forward ? RoadAttrFlags.YieldAtEnd : RoadAttrFlags.YieldAtStart)) == 0) return false;
        var end = forward ? edge.Points[^1] : edge.Points[0];
        return MathX.FlatLength(end - junction) < 30f;
    }


    /// <summary>Cars stopped or slowing at a side road's Wartelinie for main-road traffic right now.</summary>
    public int GivingWayCars => _cars.Count(c => c.GivingWay);

    /// <summary>
    /// Whether edge <paramref name="e"/>, driven <paramref name="forward"/>, has a car lane of that way whose centre lies within 1 m of
    /// <paramref name="right"/> m right of its centreline (#1172).
    /// </summary>
    private static bool HasLane(LaneEdge e, bool forward, float right)
    {
        if (e.Path is not null || e.Connector || e.LaneWidth <= 0f) return false;
        bool oneWay = e.OneWay != 0;
        if ((e.Flags & RoadFlags.Divided) != 0 && !oneWay) return false;
        int lanes = oneWay ? e.OneWayLanes : forward ? e.LanesFwd : e.LanesBwd;
        float first = oneWay ? e.RightLane : forward ? e.RightLaneFwd : e.RightLaneBwd;
        for (int k = 0; k < lanes; k++)
            if (Mathf.Abs(first - k * e.LaneWidth - right) < 1f) return true;
        return false;
    }

    /// <summary>
    /// Right-hand traffic: an undivided road is shared, so each car keeps to the rightmost lane of its
    /// direction (#700: where the road has the lanes and a car's habit takes the next lane in: a third of
    /// them on 2+ lanes), clear of a painted bike lane and a bus lane (#1107). A timetabled bus (<paramref name="bus"/>) keeps to the
    /// bus lane's centre where its way has one.
    /// </summary>
    internal static float KeepRight(LaneEdge e, bool forward, uint habit, bool bus = false)
    {
        if (bus && e.Path is null && e.BusLane(forward) is { } busLane) return busLane;
        // the next lane in only where it lies on the carriageway (#1937): a one-way of two lanes narrower than them has its line
        // on the centre (RightLaneOffset 0), and a lane in from there stood 3.3 m left, on the twin carriageway beside it
        if (e.OneWay != 0)
            return e.OneWayLanes > 1 && !RoadCrossSection.IsHighSpeed(e.Class) && habit % 3 == 0
                && e.RightLane - e.LaneWidth * 1.5f >= -e.Width * 0.5f - 0.05f ? e.RightLane - e.LaneWidth : e.RightLane;
        if ((e.Flags & RoadFlags.Divided) != 0 || e.Class == RoadClass.Ramp) return 0f;
        float right = forward ? e.RightLaneFwd : e.RightLaneBwd;
        int lanes = forward ? e.LanesFwd : e.LanesBwd;
        return lanes > 1 && habit % 3 == 0 ? right - e.LaneWidth : right;
    }

    /// <summary>A car's (or a bus's, #1107) usual line on <paramref name="e"/> driven <paramref name="forward"/>: <see cref="KeepRight"/>.</summary>
    private static float Keep(Vehicle car, LaneEdge e, bool forward) => KeepRight(e, forward, car.Habit, OnBusLanes(car));

    /// <summary>A timetabled bus (#1107; not a timetabled tram): it drives the bus lanes, takes the bus paths.</summary>
    private static bool OnBusLanes(Vehicle car) => car.Bus is { Tram: false };
    private static readonly bool LogBusCrossings = CmdArgs.Has("--arrowcheck-brt");
    private static bool OnBusPath(List<(LaneEdge Edge, bool Forward)> legs, int leg)
    {
        for (int k = leg; k < legs.Count; k++) if (legs[k].Edge.Path is not null) return legs[k].Edge.BusOnly;
        return false;
    }

    /// <summary>
    /// A car moved onto another edge: onto a junction path (#818 phase 5) or off one, its line carries over (a path has no lane
    /// offset of its own: it starts on its lane and ends on the exit's), and it eases back to its usual line from there.
    /// </summary>
    private void HandOver(Vehicle car, LaneEdge from, bool fromForward)
    {
        var to = car.Route.Edge;
        if (to.Path is { } onto && from.Path is null)
        {
            float usual = Keep(car, from, fromForward), was = car.Lane;
            car.Lane = usual + was - onto.FromOffset;
            PathEntries++;
            // (--log-steps, #2944: every step over 1 m onto a path, with what the car was doing on its lane)
            if (LogSteps && Mathf.Abs(car.Lane) > 1f)
                GD.Print(FormattableString.Invariant($"[pathstep] {Mathf.Abs(car.Lane):F2} m at {car.Head.X:F1},{car.Head.Z:F1}: onto a {onto.Move} path from offset {onto.FromOffset:F2}, the car at {usual + was:F2} (usual line {usual:F2}, easing {was:F2}, aim {car.LaneAim:F2}, wanted {car.LaneWanted:F2}), strip {car.Strip}, lane {car.LaneIndex}, turn {car.Turn}, {car.Speed * 3.6f:F0} km/h"));
            if (OnBusLanes(car)) { if (to.BusOnly) BusPathsTaken++; else BusCarPathsTaken++; }
            if (car.Wants is var (wantAt, want) && want != SignalMoves.None && (fromForward ? from.ApproachAtEnd : from.ApproachAtStart) is var (here, _) && here == wantAt)
            {
                FedMoves[onto.Move switch { SignalMoves.Left => 0, SignalMoves.Through => 1, _ => 2 }]++;
                if (onto.Move != want) FedMovesMissed++;
            }
            PathStepIn = Mathf.Max(PathStepIn, Mathf.Abs(car.Lane));
            if (Mathf.Abs(car.Lane) > 1f) PathStepsOver1m++;
        }
        else if (from.Path is { } off && to.Path is null)
        {
            // the path ends on the exit lane: -ToOffset right of a driver leaving along the exit (ToOffset is right of one arriving)
            PathStepOut = Mathf.Max(PathStepOut, Mathf.Abs(car.Lane));
            car.Lane = car.Lane - off.ToOffset - Keep(car, to, car.Route.Forward);
            // leaving onto a transition (an exit's hatch, lanes merging): the lane the path ends on, followed along it
            car.Strip = to.StripAt(car.Route.Forward, atTravelEnd: false, -off.ToOffset, OnBusLanes(car));
        }
        else if (from.Path is null && to.Path is null && from.Connector == to.Connector)
            // from one piece of a road to the next: it stays where it is (the pieces' usual lines differ with their widths), then
            // eases on from there, steering (#854: it jumped over where a road widens; was only where a transition steers it)
            car.Lane += Keep(car, from, fromForward) - Keep(car, to, car.Route.Forward);
    }

    /// <summary>
    /// Where a car starting on <paramref name="route"/> will stand on its first step (#1195), m right of the road's line: its usual line,
    /// or the lane its approach or the transition's strip puts it on at once (<c>Placed</c>: a car just spawned starts on the lane it would
    /// be in). Read through a car with no body (lanes only: no lights read, nothing counted); its plan stays on the route.
    /// </summary>
    private float StartLine(Route route, uint habit, List<(LaneEdge, bool)>? planned)
    {
        var car = new Vehicle(route, 0f, Array.Empty<float>(), Array.Empty<Node3D>()) { Habit = habit, Planned = planned };
        route.Plan(ApproachLookAhead + 20f, leg => NextRoad(leg, car));
        Approach(car, laneOnly: true);
        FollowTransition(car, count: false);
        return KeepRight(route.Edge, route.Forward, habit) + car.LaneWanted;
    }

    /// <summary>
    /// Whether <paramref name="at"/> lies on this car's way <paramref name="ahead"/> m on (#1172): its route's line at that distance (round
    /// a bend, along a junction path), and across it anywhere from where the car drives now to the lane it will be in there
    /// (<see cref="LineAhead"/>), with <see cref="AheadWidth"/> either side: its lane lags the one it wants, so it may still be anywhere
    /// between the two when it gets there.
    /// </summary>
    private static bool OnLineAhead(Vehicle car, Vector3 at, float ahead) => OnLineAheadWhy(car, at, ahead).On;

    /// <summary><see cref="OnLineAhead"/> with its numbers (#2299): <c>at</c>'s lateral off the route's line there, the car's lateral now and
    /// where it will drive there, and <c>at</c>'s distance along the line from the point read (over 4 m: not on it).</summary>
    private static (bool On, float Lat, float Now, float Then, float Off) OnLineAheadWhy(Vehicle car, Vector3 at, float ahead)
    {
        var (p, t, leg) = car.Route.AtLeg(-ahead);
        var side = new Vector3(-t.Z, 0f, t.X).Normalized();
        var r = MathX.Flat(at - p);
        var (edge, forward) = (car.Route.Edge, car.Route.Forward);
        float now = edge.Path is not null ? car.Lane : Keep(car, edge, forward) + car.Pull + car.Lane;
        float then = LineAhead(car, leg, ahead);
        float lat = r.Dot(side), off = r.Dot(t);
        bool on = Mathf.Abs(off) <= 4f && lat >= Mathf.Min(now, then) - AheadWidth && lat <= Mathf.Max(now, then) + AheadWidth;
        return (on, lat, now, then, off);
    }

    /// <summary>s ahead (m) within which a skipped car is noted for the contact line (#2299).</summary>
    private const float SkipNoteLook = 15f;

    /// <summary>
    /// The nearest car ahead in its way that the follow filter skipped in a tick (#2299): its distance along and across, the way the car
    /// was easing (<c>toward</c>), and <see cref="OnLineAheadWhy"/>'s numbers. Printed only on a contact or an overlap.
    /// </summary>
    public readonly record struct SkipNote(float Along, float Across, float Toward, float Lat, float Now, float Then, float Off, uint Habit, int Leg, int Edge,
        bool Skipped, float DirDot, float Dy, float Speed)
    {
        public static readonly SkipNote None = new(float.MaxValue, 0f, 0f, 0f, 0f, 0f, 0f, 0u, -1, 0, false, 0f, 0f, 0f);
        public override string ToString() => Along == float.MaxValue ? "none ahead within 15 m"
            : $"nearest ahead habit {Habit % 1000} {(Skipped ? "SKIPPED" : "followed")} along {Along:F2} across {Across:F2} dirdot {DirDot:F2} dy {Dy:F2} toward {Toward:F2} v {Speed:F1}; "
              + $"on line: lat {Lat:F2} now {Now:F2} then {Then:F2} off {Off:F2}; leg {Leg} edge {Edge % 10000}";
    }

    /// <summary>(#2299) cars note the nearest car ahead each tick for the contact line: only under <c>--trafficcheck</c>.</summary>
    public static bool NoteLeaders;

    /// <summary>
    /// Where a car will drive on leg <paramref name="leg"/> of its route, <paramref name="ahead"/> m on, m right of that leg's line (#1172),
    /// as <see cref="Approach"/> and <see cref="FollowTransition"/> will set its lane there: on a junction path the path's line; on a
    /// transition's piece (this one or one ahead) the strip it follows at that station (a pocket not open yet rides the through lane);
    /// else its approach lane there, or its wanted line on this piece, or the next piece's usual line.
    /// </summary>
    private static float LineAhead(Vehicle car, int leg, float ahead)
    {
        var legs = car.Route.Legs;
        var (e, f) = legs[leg];
        bool here = leg == car.Route.Leg;
        if (e.Path is not null) return here ? car.LaneWanted : 0f;
        if (e.Transition is not null)
        {
            float s = car.Route.Arc + ahead;
            for (int i = car.Route.Leg; i < leg; i++) s -= legs[i].Edge.Length;
            int strip = here ? car.Strip : -1;
            for (int i = leg + 1; strip < 0 && i < legs.Count; i++)
            {
                if (legs[i].Edge.Path is { } path) { strip = legs[i - 1].Edge.StripAt(legs[i - 1].Forward, atTravelEnd: true, path.FromOffset, OnBusLanes(car)); break; }
                if (legs[i].Edge.Transition is null) break;
            }
            if (strip >= 0 && e.LaneAt(f, Mathf.Clamp(s, 0f, e.Length), strip) is { } lane) return lane;
        }
        var (edge, forward) = (car.Route.Edge, car.Route.Forward);
        if (edge.Path is null && car.Approach is { MultiLane: true } a && car.LaneIndex >= 0 && car.ToLine < float.MaxValue)
        {
            float keep = Keep(car, edge, forward);
            if (HasLane(edge, forward, keep + car.LaneAim) || a.Lanes[car.LaneIndex].Kind == ApproachLaneKind.Bus) return keep + car.LaneAim;
            float d = Mathf.Max(0f, car.ToLine - ahead);
            float onto = Mathf.Clamp((a.Reach + 15f - d) / 15f, 0f, 1f);
            return a.LaneCentre * onto + keep * (1f - onto) + a.Lateral(car.LaneIndex, d);
        }
        return here ? Keep(car, e, f) + car.Pull + car.LaneWanted : Keep(car, e, f);
    }

    /// <summary>
    /// On a transition's piece (#818 phase 5): the car follows its own lane from station to station, the one its path ahead
    /// starts from at the mouth (carried back over the transition's pieces before it), or the one the path behind ended on;
    /// while it opens or closes, between it and the lane it branches from or merges into. Overrides the lane record and the lead-in there.
    /// </summary>
    private void FollowTransition(Vehicle car, bool count = true)
    {
        var (edge, forward) = (car.Route.Edge, car.Route.Forward);
        if (edge.Transition is null || edge.Path is not null) { car.Strip = -1; return; }
        car.Route.Plan(BranchLook, l => NextRoad(l, car));   // (#2451) far enough to see a junction's path or a fork ahead
        var legs = car.Route.Legs;
        for (int i = car.Route.Leg + 1; i < legs.Count; i++)
        {
            var (e, _) = legs[i];
            if (e.Path is { } path)
            {
                var (mouth, mouthForward) = legs[i - 1];
                int strip = mouth.StripAt(mouthForward, atTravelEnd: true, path.FromOffset, OnBusLanes(car));
                // (#3004) back over the pieces before the mouth by where the lane is, not by its id: a piece numbered from its own
                // end has another lane by that id, even one of the other direction, and a car followed it across the median
                if (strip >= 0) strip = TransitionLanes.CarryBackAll(new LegPieces(legs, car.Route.Leg), i - car.Route.Leg, strip, OnBusLanes(car));
                if (strip >= 0 && car.Strip < 0 && count) TransitionFollows++;
                // (#2451) on a motorway or ramp a car already in a lane moves to the path's only near it, into a gap, one lane at a time
                if (strip >= 0 && car.Strip >= 0 && strip != car.Strip && RoadCrossSection.IsHighSpeed(edge.Class) && edge.OpenAhead(forward, car.Route.Arc, car.Strip) > 0f)
                {
                    float toMouth = edge.Length - car.Route.Arc;
                    for (int k = car.Route.Leg + 1; k < i; k++) toMouth += legs[k].Edge.Length;
                    StepToward(car, edge, forward, [strip], toMouth, count);
                }
                else car.Strip = strip;
                break;
            }
            if (e.Transition is null) break;   // a stretch of street at its normal section before the junction
        }
        // (#2451) no junction path ahead: the transition's own lanes, the one its branch or a closing lane asks for
        if (!PathAhead(car)) OwnLane(car, edge, forward, count);
        if (car.Strip < 0 || edge.LaneAt(forward, car.Route.Arc, car.Strip) is not { } lane) return;
        car.LaneWanted = lane - Keep(car, edge, forward);
    }

    /// <summary>A car's legs from its own on, as <see cref="TransitionLanes.IPieces"/> (#3004).</summary>
    private readonly struct LegPieces(List<(LaneEdge Edge, bool Forward)> legs, int from) : TransitionLanes.IPieces
    {
        public (RoadTransition? Transition, bool Forward) this[int k] => (legs[from + k].Edge.Transition, legs[from + k].Forward);
    }

    private (LaneEdge, bool)? NextRoad((LaneEdge Edge, bool Forward) leg, Vehicle? car = null)
    {
        // a timetabled bus keeps to its line (#2064): its planned legs, its bus ways included (the graph knows none of those)
        if (car?.Bus is not null && PlannedAfter(car, leg) is { } onLine) return onLine;
        // a guest (#2248) goes where its driver's route goes, and nowhere past it
        if (car is { Guest: true }) return PlannedAfter(car, leg);
        long key = leg.Forward ? leg.Edge.KeyEnd : leg.Edge.KeyStart;
        var options = _roads!.Leaving(key).Where(o => o.Edge != leg.Edge).ToList();
        // at a junction with paths (#818 phase 5): a road arriving takes one of them, a path ends on its road (never on another
        // path back into the junction, which starts at the same mouth)
        // (#3020) and onto its own road: the roads and paths of a neighbouring arm whose ends lie within the cells are not its
        if (leg.Edge.Path is not null)
        {
            var roads = options.Where(o => o.Edge.Path is null && LaneGraph.Joins(leg.Edge, o.Edge)).ToList();
            if (roads.Count == 0) roads = options.Where(o => o.Edge.Path is null).ToList();
            if (roads.Count > 0) options = roads;
        }
        else if (options.Any(o => o.Edge.Path is not null && LaneGraph.Joins(leg.Edge, o.Edge)))
            options = options.Where(o => o.Edge.Path is not null && LaneGraph.Joins(leg.Edge, o.Edge)).ToList();
        else if (options.Any(o => o.Edge.Path is not null)) options = options.Where(o => o.Edge.Path is null).ToList() is { Count: > 0 } on ? on : options.Where(o => o.Edge.Path is not null).ToList();
        // a turn a timed ban forbids at this hour (#2265, OSM restriction:conditional by local time): not taken, if anything else is left;
        // a generated car whose plan turns there drops it and drives on
        var timed = TimedBanned(leg);
        if (timed != SignalMoves.None)
        {
            options = WithoutTimedBans(leg, options, timed);
            if (car?.Planned is not null && PlannedAfter(car, leg) is { } closed && !options.Contains(closed)
                && (closed.Item1.Path is null || !options.Exists(o => o.Edge.Path?.Move == closed.Item1.Path.Move && o.Edge.KeyEnd == closed.Item1.KeyEnd)))
            {
                car.Planned = null;
                TimedBanReplans++;
            }
        }
        // a generated car on its way to a destination (#971): the next leg of it, where it may go there
        if (car is not null && PlannedAfter(car, leg) is { } planned && options.Contains(planned))
        {
            // (its way was found along one lane's path: where lanes side by side make the same move to the same exit, the car's
            // habit picks one, as LaneFor does, so they all carry cars, #1134)
            if (planned.Item1.Path is not { } p) return planned;
            var same = options.Where(o => o.Edge.Path!.Move == p.Move && o.Edge.KeyEnd == planned.Item1.KeyEnd).OrderBy(o => o.Edge.Path!.FromOffset).ToList();
            return same.Count > 1 ? PickLane(same, car, leg) : planned;
        }
        if (options.Count == 0)
        {
            // a dead end — a real cul-de-sac, or the edge of what is loaded: turn round
            if (leg.Edge.OneWay != 0) return null;
            return (leg.Edge, !leg.Forward);
        }
        // a turn an OSM restriction forbids from this approach (#353) is not taken, if anything else is left
        if ((leg.Forward ? leg.Edge.ApproachAtEnd : leg.Edge.ApproachAtStart) is var (approach, _) && approach.Banned != 0 && options.Count > 1)
        {
            var end = leg.Forward ? leg.Edge.Points[^1] : leg.Edge.Points[0];
            var allowed = options.Where(o => (TurnOf(approach, WayInto(end, o)) & approach.Banned) == 0).ToList();
            if (allowed.Count > 0) options = allowed;
        }
        // mostly stay on roads of the same size; a motorway rarely turns off into a lane. Paths are chosen by their exit (one
        // weight each, however many lanes lead there), then the lane nearest the car's usual line
        if (options.All(o => o.Edge.Path is not null) && options.Count > 0)
        {
            // a fed car that wants a move here takes it, where a path has it (#854, --feed-turns)
            if (car?.Wants is var (wantAt, want) && want != SignalMoves.None
                && (leg.Forward ? leg.Edge.ApproachAtEnd : leg.Edge.ApproachAtStart) is var (here, _) && here == wantAt
                && options.Where(o => o.Edge.Path!.Move == want).ToList() is { Count: > 0 } wanted)
                options = wanted;
            var exits = options.GroupBy(o => o.Edge.KeyEnd).Select(g => g.ToList()).ToList();
            var junction = leg.Forward ? leg.Edge.Points[^1] : leg.Edge.Points[0];
            bool home = car is not null && InTown;   // #2717: a town's cars lean to the players
            float ExitWeight(List<(LaneEdge Edge, bool)> g) => (Mathf.Abs((int)ExitClass(g[0].Edge) - (int)leg.Edge.Class) <= 1 ? 4f : 1f)
                * (home ? Homing(junction, FarEnd(g[0])) : 1f);
            float sum = exits.Sum(ExitWeight), at = (float)_rng.NextDouble() * sum;
            var exit = exits[^1];
            foreach (var g in exits) { at -= ExitWeight(g); if (at <= 0) { exit = g; break; } }
            return PickLane(exit, car, leg);
        }
        var turnAt = leg.Forward ? leg.Edge.Points[^1] : leg.Edge.Points[0];
        bool homing = car is not null && InTown;   // #2717
        float Weight((LaneEdge Edge, bool) o) =>
            (Mathf.Abs((int)o.Edge.Class - (int)leg.Edge.Class) <= 1 ? 4f : 1f) * (homing ? Homing(turnAt, FarEnd(o)) : 1f);
        float total = options.Sum(Weight), pick = (float)_rng.NextDouble() * total;
        foreach (var o in options)
        {
            pick -= Weight(o);
            if (pick <= 0) return o;
        }
        return options[^1];
    }

    /// <summary>The class of the road a junction path leads onto (its own is the junction's): the road leaving its far end.</summary>
    private RoadClass ExitClass(LaneEdge path)
    {
        foreach (var (next, _) in _roads!.Leaving(path.KeyEnd))
            if (next.Path is null && !next.Connector) return next.Class;
        return path.Class;
    }

    /// <summary>
    /// Which way a road leaving a junction takes a car (#353), as <see cref="WayPast"/> does along a
    /// route: across a connector between trimmed ends, onto the road it leads to.
    /// </summary>
    private Vector3 WayInto(Vector3 junction, (LaneEdge Edge, bool Forward) option)
    {
        var (edge, forward) = option;
        if (edge.Connector)
        {
            long far = forward ? edge.KeyEnd : edge.KeyStart;
            foreach (var (next, nf) in _roads!.Leaving(far))
                if (next != edge && !next.Connector) return Into(junction, next, nf);
        }
        return Into(junction, edge, forward);
    }

    // ---- trains --------------------------------------------------------------------------

    private void SpawnTrain(Vector3 focus)
    {
        if (SpawnTrainBySignal(focus)) return;   // #2063 phase 6: on signalled rails a train starts short of a signal
        if (_rails!.RandomSpot(_rng, focus, TrainSpawnMin, TrainSpawnMax, _ => 1f) is not var (edge, arc)) return;
        SpawnTrainOn(edge, arc);
    }

    /// <summary>
    /// <c>--trafficcheck --crossing</c> (#124): a train with its head on the rail nearest
    /// <paramref name="at"/>, so the whole train rolls over that point. False before the rails load.
    /// </summary>
    public bool SpawnTrainAt(Vector3 at)
    {
        if (_rails == null || _rails.Edges.Count == 0) return false;
        var (edge, arc) = _rails.Edges
            .SelectMany(e => Enumerable.Range(0, (int)(e.Length / 0.5f) + 1).Select(k => (e, s: k * 0.5f)))
            .MinBy(x => x.e.Sample(x.s).Pos.DistanceTo(at));
        if (!SpawnTrainOn(edge, arc)) return false;
        _trains[^1].Came = "probe";
        return true;
    }

    public IEnumerable<Vector3> TrainUnits => _trains.SelectMany(t => t.Units.Select(u => u.GlobalPosition));

    /// <summary>
    /// Every train unit's two bogie points (#2063, <c>--trafficcheck --tracks</c>): its wheels, on the line where the unit's middle
    /// is not (a 16 m wheelbase cuts a curve or a switch's kink by L²/8R).
    /// </summary>
    public IEnumerable<(Vector3 At, LaneEdge Edge, string Who)> TrainBogies => _trains.SelectMany(t => t.Units.SelectMany((u, i) =>
    {
        var x = u.GlobalTransform;
        // each rail vehicle's own pivot span (#71); the old box carriages' 8 m
        float half = t.Halves is { } halves ? halves[i] : TrainBogieHalf;
        var along = -x.Basis.Z.Normalized() * half;
        // each bogie with the edge it stands on (#2191: the head's edge told nothing of a bogie on the leg behind)
        var front = t.Route.Legs[t.Route.AtLeg(t.Offsets[i] - half).Leg].Edge;
        var rear = t.Route.Legs[t.Route.AtLeg(t.Offsets[i] + half).Leg].Edge;
        string who = $"{t.Came}{(t.Bus is { } ride ? " " + ride.Map.Line.Number : "")} unit {i} at {t.Speed * 3.6f:F0} km/h";
        return new[] { (x.Origin + along, front, who), (x.Origin - along, rear, who) };
    }));

    /// <summary>Half a carriage's wheelbase, as <see cref="Vehicle.Place"/> sets a train's units between their ends.</summary>
    private const float TrainBogieHalf = 8f;

    /// <summary>
    /// Each train's lead unit, the way it travels, its track's direction of running (#2063, <c>--trafficcheck --tracks</c>), and
    /// whether it is crossing in a station throat (#76 T2): on a piece under <see cref="ThroatPiece"/> m of a running line within two
    /// legs of a station track (no direction), the way a train reaches a platform across the other line.
    /// </summary>
    public IEnumerable<(Vector3 Pos, Vector3 Dir, sbyte Running, bool Throat)> TrainFronts =>
        _trains.Select(t => (t.Head, t.Route.At(0).Dir, t.Route.Edge.Running, InThroat(t.Route)));

    /// <summary>
    /// A running line's piece this short (m) joined to a station track is a throat's piece: Lausanne's east throat leads out over
    /// ladder pieces and a 110 m piece judged the other way before the open line (#76 T2, the timetable's way has no other).
    /// </summary>
    private const float ThroatPiece = 150f;

    private static bool InThroat(Route route)
    {
        var e = route.Edge;
        if (e.Running == 0 || e.Length >= ThroatPiece) return false;
        // a station track within two legs either way
        for (int k = Math.Max(0, route.Leg - 2); k <= Math.Min(route.Legs.Count - 1, route.Leg + 2); k++)
            if (k != route.Leg && route.Legs[k].Edge.Running == 0) return true;
        return false;
    }

    private readonly List<(LaneEdge Edge, bool Forward)> _backMoves = new();

    /// <summary>
    /// Grows <paramref name="route"/> backwards until <paramref name="length"/> m lie behind its head (#2191): each leg behind one
    /// whose legal moves (<see cref="LaneGraph.LegalMoves"/>) lead onto the first, a line run its way first, then the straightest.
    /// Stops at a buffer stop or the data's edge (the rear units stand at its end, as before). False when a leg it would take is
    /// held by another train.
    /// </summary>
    private bool TrainBackFill(LaneGraph graph, Route route, float length)
    {
        float behind = route.Arc;
        while (behind < length && route.Legs.Count < 64)
        {
            var first = route.Legs[0];
            long key = first.Forward ? first.Edge.KeyStart : first.Edge.KeyEnd;
            var (_, t) = first.Edge.Sample(first.Forward ? 0f : first.Edge.Length);
            var dir = first.Forward ? t : -t;
            (LaneEdge Edge, bool Forward)? best = null;
            float score = float.MinValue;
            foreach (var o in graph.Entering(key))
            {
                if (ReferenceEquals(o.Edge, first.Edge)) continue;
                graph.LegalMoves(o, _backMoves);
                if (!_backMoves.Contains(first)) continue;
                var (_, u) = o.Edge.Sample(o.Forward ? o.Edge.Length : 0f);
                float s = (o.Forward ? u : -u).Dot(dir) + (o.Edge.Running == 0 ? 0f : o.Edge.Running > 0 == o.Forward ? 2f : -2f);
                if (s > score) (best, score) = (o, s);
            }
            if (best is not { } b) return true;
            if (_rails is { RailSignals.Count: > 0 } && HeldBy(b.Edge, 0f, b.Edge.Length, null)) { SpawnsRefused++; return false; }
            route.Legs.Insert(0, b);
            route.Leg++;
            behind += b.Edge.Length;
        }
        return true;
    }

    /// <summary>
    /// A train with its head <paramref name="arc"/> m along <paramref name="edge"/> (in its drawing), its whole consist on track;
    /// <paramref name="consist"/> a <see cref="Player.RollingStock.Consists"/> index (a timetabled train's, #76 T2), else drawn for
    /// the track (a goods train on a line's track: the passenger trains there are the timetable's). False where it may not start.
    /// </summary>
    private bool SpawnTrainOn(LaneEdge edge, float arc, bool? along = null, int? consist = null)
    {
        if (!TrainSpawnClear(edge)) return false;   // #2063 phase 6: never onto a track another train holds
        bool narrow = (edge.Flags & RoadFlags.NarrowGauge) != 0;
        bool rack = (edge.Flags & RoadFlags.RackRailway) != 0;
        // the track's direction of running where the tile has one (#2063: Swiss double track runs on the left), else either way
        bool coin = _rng.Next(2) == 0;   // drawn either way: the random stream stays as a pinned film's seed had it (#924)
        bool forward = along ?? (edge.Running != 0 ? edge.Running > 0 : coin);
        var route = new Route(edge, forward, forward ? arc : edge.Length - arc);

        // real Swiss rolling stock (#71): the metre-gauge unit on metre gauge and racks, else a FLIRT, an InterCity or a goods train
        int pick = Player.RollingStock.ForTrack(narrow, rack, _rng.NextDouble());
        if (consist is null && _trainLineEdges.Contains(edge)) pick = Freight;
        var train = Player.RollingStock.Consists[consist ?? pick];
        var places = Player.RollingStock.Layout(train);
        var offsets = new float[places.Length];
        var halves = new float[places.Length];
        var units = new Node3D[places.Length];
        var rigs = new TrainCarRig[places.Length];
        var open = Player.TrainInterior.OpenEnds(train);
        for (int i = 0; i < places.Length; i++)
        {
            var p = places[i];
            offsets[i] = p.Mid;
            halves[i] = p.Half;
            if (!Drawn) { units[i] = new Node3D { Name = $"Train{i}" }; continue; }
            var rig = rigs[i] = TrainCarRig.Create(p.Vehicle, p.Flipped, p.BogieFront, p.BogieRear);
            rig.SetGangways(open[i].Front, open[i].Rear);
            rig.SetLamps(i == 0 ? TrainCarRig.Lamp.Head : TrainCarRig.Lamp.Off, i == places.Length - 1 ? TrainCarRig.Lamp.Tail : TrainCarRig.Lamp.Off);
            // a loco runs on its rear pantograph, a unit on its own
            rig.SetPantographs(TrainMeshBuilder.WireHeight, rig.Parts.PantoAt.Length > 1 ? (p.Flipped ? 0 : 1) : 0);
            units[i] = RailUnit(rig);
            units[i].Name = $"Train{i}";   // so a knock can tell a train from a car
        }
        float top = train.TopKmh / 3.6f;
        float speed = Mathf.Min(top, rack ? 7f : narrow ? 16f : train.Name.Contains("freight") ? 22f : consist is not null ? top : 30f);
        // the whole train on track: legs behind the spawn edge for the units past its start (#2191: they were bunched at the
        // edge's start, a carriage's chord collapsed and its bogies off the rail in a curve); a held one refuses the spawn
        if (_rails is { } rails && !TrainBackFill(rails, route, offsets[^1] + halves[^1])) return false;
        var v = new Vehicle(route, speed, offsets, units)
        {
            Lift = 0.2f,
            Offset = RoadFormat.TrackOffset(edge.Flags),
            Halves = halves,
            Rigs = Drawn ? rigs : null,
        };
        AddVehicle(v);
        _trains.Add(v);
        return true;
    }

    /// <summary>The goods train's index in <see cref="Player.RollingStock.Consists"/>.</summary>
    private const int Freight = 3;

    /// <summary>A rail vehicle as a solid unit (#71): its rig and a box from its own meshes' bounds.</summary>
    private static Node3D RailUnit(TrainCarRig rig)
    {
        var node = new AnimatableBody3D { SyncToPhysics = false };
        node.AddChild(rig);
        var box = rig.NodeBox();
        node.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = box.Size }, Position = box.GetCenter() });
        Styles.ZoomRanges.TrackTree(rig);
        return node;
    }

    private void StepTrain(Vehicle train, float dt)
    {
        _railFor = train;
        var (_, dir) = train.Route.At(0);
        var (_, aheadDir) = train.Route.At(-40f);
        float turn = Mathf.Acos(Mathf.Clamp(dir.Dot(aheadDir), -1f, 1f));
        float target = train.Cruise;
        if (turn > 0.05f) target = Mathf.Min(target, Mathf.Sqrt(1.2f * 40f / turn));
        // a timetabled train (#76 T2): its tracks' line speeds, then its timetable's (stand at the stop, pace, brake to the board)
        if (train.Bus is { } ride)
        {
            target = Mathf.Min(target, TrainLineSpeed(train));
            target = Mathf.Min(target, TransitLimit(train, ride, target));
        }
        train.Speed = Mathf.MoveToward(train.Speed, target, 0.8f * dt);
        if (_signalLimit.TryGetValue(train, out float red)) train.Speed = Mathf.Min(train.Speed, red);   // #2063 phase 6: short of a red signal

        // the end of the loaded railway: the train leaves the world there
        train.Odo += train.Speed * dt;
        if (!train.Route.Advance(train.Speed * dt, NextRail)) train.Stuck += 99f;
        train.Route.Trim(train.Offsets[^1] + 30f);
        // the head's track's offset (#2063: a train from an older tile's doubled axis onto a rewritten tile's own track runs on it)
        train.Place(e => RoadFormat.TrackOffset(e.Flags));
        for (int k = 0; k < PathSteps; k++) train.Path[k] = train.Route.At(-train.Speed * 0.5f * (k + 1)).Pos;
        _railFor = null;
    }

    // ---- bodies --------------------------------------------------------------------------

    /// <summary>
    /// One solid unit. Its box is the mesh's own bounds: the hand-typed ones stood 15 cm over a
    /// car, 20 cm over a van and 30 cm short of a carriage roof.
    /// </summary>
    private Node3D Unit(ArrayMesh body, ArrayMesh lamps, float drawn = 0f, Aabb? solid = null)
    {
        if (!Drawn) return new Node3D();
        var node = new AnimatableBody3D { SyncToPhysics = false };
        node.AddChild(Styles.ZoomRanges.Track(new MeshInstance3D { Mesh = body, MaterialOverride = _bodyMaterial, VisibilityRangeEnd = drawn }));
        node.AddChild(Styles.ZoomRanges.Track(new MeshInstance3D { Mesh = lamps, MaterialOverride = _lampMaterial, VisibilityRangeEnd = drawn }));
        var box = solid ?? body.GetAabb().Merge(lamps.GetAabb());
        node.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = box.Size }, Position = box.GetCenter() });
        return node;
    }

    private void AddVehicle(Vehicle v)
    {
        v.Id = ++_nextId;
        foreach (var u in v.Units) { AddChild(u); _byBody[u.GetInstanceId()] = v; }
        v.Place(_ => v.Offset);
    }

    /// <summary>Clears all traffic — after a teleport, where everything is suddenly far away.</summary>
    public void Clear()
    {
        foreach (var v in _cars.Concat(_trains)) v.Free();
        _byBody.Clear();
        _cars.Clear();
        _generatedLive = 0;
        _trains.Clear();
        ClearMovers();
        ClearBuses();
        _builtAround = null;
        _builtLeaf = null;
    }

    /// <summary>Removes the cars within <paramref name="radius"/> m of a point: a race grid is not lined up in the middle of the traffic.</summary>
    public void ClearAround(Vector3 at, float radius)
    {
        for (int i = _cars.Count - 1; i >= 0; i--)
        {
            if (MathX.Flat(_cars[i].Head - at).Length() >= radius) continue;
            foreach (var u in _cars[i].Units) _byBody.Remove(u.GetInstanceId());
            if (_cars[i].FromEndpoint) _generatedLive--;
            _cars[i].Free();
            _cars.RemoveAt(i);
        }
    }

    public LaneGraph? Roads => _roads;
    /// <summary>The rail graph the trains run on (#2063: <c>--trafficcheck --tracks</c> measures them against it).</summary>
    public LaneGraph? Rails => _rails;

    /// <summary>Head position and heading of a car on the biggest road there is, or of a train.</summary>
    public (Vector3 Pos, Vector3 Dir)? Watch(bool train)
    {
        var list = train ? _trains : _cars;
        var v = list.OrderBy(c => (int)c.Route.Edge.Class).FirstOrDefault();
        if (v == null) return null;
        var (_, dir) = v.Route.At(0);
        return (v.Head, dir);
    }
    public float AverageCarSpeed => _cars.Count == 0 ? 0f : _cars.Average(c => c.Speed);
    public float AverageTrainSpeed => _trains.Count == 0 ? 0f : _trains.Average(c => c.Speed);
    public int CarCount => _cars.Count;

    // ---- #2062 P3: what TrafficNet sends of the cars ----

    /// <summary>How far before its line a car indicates its turn (m).</summary>
    private const float IndicatesFrom = 45f;

    /// <summary>Where a car indicates (#2746): -1 left, 1 right, 0 neither. Its turn from before its line and through the junction, and a lane change.</summary>
    private static int Indicates(Vehicle car)
    {
        var move = car.Route.Edge.Path is { } path ? path.Move : car.ToLine < IndicatesFrom ? car.Turn : SignalMoves.None;
        if (move == SignalMoves.Left) return -1;
        if (move == SignalMoves.Right) return 1;
        float over = car.LaneWanted - car.Lane;
        return Mathf.Abs(over) > 0.6f ? Math.Sign(over) : 0;
    }

    private uint _nextId;

    /// <summary>A car as the server sends it: its id and look, where its head is and how it moves, how far it has driven along its route, its lateral offset from the route's line, its flags.</summary>
    public readonly record struct NetCar(uint Id, ushort Look, Vector3 Head, Vector3 Forward, float Speed, float Odo, float Lateral, bool Holding, bool Yielding, int Indicating = 0);

    /// <summary>Car <paramref name="i"/> of <see cref="CarCount"/>, as the server sends it.</summary>
    public NetCar CarAt(int i) => NetOf(_cars[i]);

    private static NetCar NetOf(Vehicle c) => NetOf(c, CarLine);

    /// <summary>
    /// What a peer is sent of <paramref name="c"/> (#2062): its head is its first unit's middle, <see cref="Vehicle.Offsets"/>[0] behind
    /// the route's head (a car's and a bus's 0, a tram's half its head section), and its odometer counts there; its offset is from the
    /// line its path follows (<see cref="PathOf"/>, each leg's line pushed aside by <paramref name="line"/>).
    /// </summary>
    private static NetCar NetOf(Vehicle c, LineOffset line)
    {
        float shift = c.HeadShift;
        var (_, dir) = c.Route.At(shift);
        var right = new Vector3(-dir.Z, 0f, dir.X);
        // from the line PathOf sends (the lane line under the body), not its leg's: a road's line is its centre, a junction path's
        // the lane, and across a join the body is on both
        float lateral = right.LengthSquared() > 1e-6f
            ? (c.Head - BodyLine(c.Route, shift, c.HalfOf(0), c, line)).Dot(right.Normalized()) : 0f;
        return new NetCar(c.Id, c.Look, c.Head, dir, c.Speed, c.Odo - shift, lateral, c.Holding, c.Yield, c.Bus is null ? Indicates(c) : 0);
    }

    /// <summary>How far right of a leg's own line vehicle <paramref name="v"/> keeps on it (m).</summary>
    private delegate float LineOffset(Vehicle v, LaneEdge edge, bool forward);

    /// <summary>A car's (and a bus's) line: its usual place right of a road's centre (a bus's on its bus lane), a junction path's lane itself.</summary>
    private static readonly LineOffset CarLine = Keep;

    /// <summary>A tram's line: its track's offset from the edge (<see cref="TramLateralOf"/>).</summary>
    private static readonly LineOffset TramLine = (_, e, _) => TramLateralOf(e);

    /// <summary>
    /// The line of car <paramref name="i"/>'s route from <paramref name="behind"/> m behind its head to as far ahead as its legs are
    /// chosen (at most <paramref name="ahead"/> m), a point every <paramref name="step"/> m, into <paramref name="into"/>; returns the
    /// metres it covers ahead of the head.
    /// </summary>
    public float CarPath(int i, float behind, float ahead, float step, List<Vector3> into, out int head) => PathOf(_cars[i], behind, ahead, step, into, out head, CarLine);

    private static float PathOf(Vehicle v, float behind, float ahead, float step, List<Vector3> into, out int head, LineOffset line)
    {
        into.Clear();
        var r = v.Route;
        // from the first unit's middle (NetOf's head), as far ahead as is chosen: the rest of this leg and the legs after it
        float shift = v.HeadShift;
        float known = r.Legs[r.Leg].Edge.Length - r.Arc + shift;
        for (int k = r.Leg + 1; k < r.Legs.Count; k++) known += r.Legs[k].Edge.Length;
        float to = Mathf.Min(ahead, known);
        // the head is a point of its own (into[head]): the line behind it is cut to its length by its geometry, not by the route's
        // metres (TrafficPath.TrimBehind: the lane line steps sideways at a join, so it is longer than the route there)
        // each point midway between the lane line half a body ahead and half behind, as Place puts the body: the line runs on through
        // a join as the car does instead of stepping sideways (a sent offset from a step's turned line put a swerving car 2.6 m off)
        float half = v.HalfOf(0);
        int back = Mathf.CeilToInt(behind / step);
        for (int k = back; k > 0; k--) into.Add(BodyLine(r, shift + k * step, half, v, line));
        head = into.Count;
        for (float d = 0f; d < to; d += step) into.Add(BodyLine(r, shift - d, half, v, line));
        into.Add(BodyLine(r, shift - to, half, v, line));
        return to;
    }

    private static Vector3 BodyLine(Route r, float back, float half, Vehicle v, LineOffset line) =>
        (LaneLine(r, back - half, v, line) + LaneLine(r, back + half, v, line)) * 0.5f;

    /// <summary>
    /// The line vehicle <paramref name="v"/> keeps on its route <paramref name="back"/> m behind its head: each leg's line pushed
    /// right by its usual offset on that leg (<paramref name="line"/>: a car's on a road from its centre, on a junction path 0; a
    /// tram's its track's), so it runs on through the joins and a vehicle on it has no offset but a lane change's or a pull's (#2062 P3).
    /// </summary>
    private static Vector3 LaneLine(Route r, float back, Vehicle v, LineOffset line)
    {
        var (p, dir, leg) = r.AtLeg(back);
        var (edge, forward) = r.Legs[leg];
        var side = new Vector3(-dir.Z, 0f, dir.X);
        return side.LengthSquared() > 1e-6f ? p + side.Normalized() * line(v, edge, forward) : p;
    }

    /// <summary>Cars driving an edge against its stored or inferred one-way direction (must stay 0).</summary>
    public int WrongWayCars => _cars.Count(c => c.Route.Edge.OneWay != 0 && c.Route.Forward != c.Route.Edge.OneWay > 0);
    public int OneWayEdges => _roads?.Edges.Count(e => e.OneWay != 0) ?? 0;
    public int TrainCount => _trains.Count;

    /// <summary>One car, or one train of several units, riding one route.</summary>
    private sealed class Vehicle
    {
        /// <summary>What draws it, a car of the drawn traffic (#2746).</summary>
        public TrafficCar? Drawn;
        /// <summary>(#2381, the stall log) the rule that set its target last step, the car it followed then, how long it stands, logged.</summary>
        public string LimitBy = "";
        /// <summary>(#2381) Off its usual line to pass a rider (m right; 0 not passing).</summary>
        public float Passing;
        public Vehicle? LimitOther;
        /// <summary>The rule and the car that set its target the tick before (#2717, the overlap probe).</summary>
        public string LimitPrev = "";
        public Vehicle? LimitOtherPrev;
        public float StandFor;
        public bool WhyLogged;
        public Route Route;
        public readonly float Cruise;
        /// <summary>Distance behind the head of each unit's centre.</summary>
        public readonly float[] Offsets;
        public readonly Node3D[] Units;
        public float Speed;
        public float Stuck;
        /// <summary>When it was placed (the traffic's clock): a town thins no young car (#2717).</summary>
        public double SpawnedAt;
        public bool GivingWay;
        /// <summary>Stopping for a red light (#353), clearing a yellow, has stopped for this red; waited to turn left across oncoming traffic, waited for room past the junction.</summary>
        public bool AtRed, ClearingAmber, WasAtRed, WaitedPermissive, WaitedRoom;
        /// <summary>
        /// Turning right (or left, one-way into one-way) on its red (#2228, HTA s. 144(19)): stopped at the line and let go into a gap;
        /// since when it has stood at its red line (game seconds, -1 not standing).
        /// </summary>
        public bool TurningOnRed;
        /// <summary>
        /// The unlit junction it takes its turn at (#2228), its id in the turn order, whether it has stopped at its stop line there, and
        /// whether it has arrived (registered); null when none is ahead.
        /// </summary>
        public JunctionTurnSite? TurnAt;
        public int TurnId;
        public bool TurnStopped, TurnArrived, TurnHeld;
        public float TurnHeldFor;
        /// <summary>Turning left on its advance arrow gone dark (#2228, protected-permissive): permissive, it gives way as one turning on red.</summary>
        public bool DarkArrow;
        /// <summary>The group it went by before its last change and when it changed (the signal clock, s): a red run's log line.</summary>
        public int GroupWas = -1;
        public double GroupChangedAt = -1;
        public double RedStoodSince = -1;
        /// <summary>Waiting at its line on green for room past the junction (#1134, the box rule): not stuck, and the cars behind it queue.</summary>
        public bool RoomHeld;
        /// <summary>Waiting before a one-carriageway stretch while one comes the other way (#1134): not stuck, the cars behind queue.</summary>
        public bool NarrowHeld;
        /// <summary>Passing one coming the other way on a narrow carriageway, moved over at a crawl (#1180).</summary>
        public bool Squeezing;
        /// <summary>Passing a lane walker (#2620), and how long it has stood waiting behind one (s).</summary>
        public bool LanePassing;
        public float LaneWait;
        /// <summary>How long it has stood body on body with another standing car (s, #1134).</summary>
        public float Overlap;
        public Vehicle? OverlapWith;
        /// <summary>The lane change under way (m right of its line; NaN none) and the metres driven since the last began (#1134).</summary>
        public float StepTarget = float.NaN, SinceStep = 1000f;
        /// <summary>(#2299) the nearest skipped car ahead this tick, and last tick's (<see cref="SkipNote"/>).</summary>
        public SkipNote SkipNow = SkipNote.None, SkipPrev = SkipNote.None;
        /// <summary>(#2299) last tick: how much further its body was put down than it drove (m), and the edge it started that tick on.</summary>
        public float LastJump;
        public int LastFrom;
        /// <summary>How long it has stood at its line on green, and whether that was logged (#1134, the J1 diagnosis).</summary>
        public float GreenStand;
        public bool GreenStandLogged, ContactLogged;
        /// <summary>
        /// Held for a gap on a junction path (#1046): past its line, short of a point in the junction; at its line behind the cars
        /// waiting there; the path, and how long it has stood in the junction (s). How long it has been let go standing (s).
        /// </summary>
        public bool GapWaiting, GapHeld;
        public JunctionPathInfo? GapPath;
        public float GapFor, Starting;
        /// <summary>
        /// The approach its route leads into (#353), metres to its stop line (+∞ none), the turn it makes
        /// there, its lane and signal group (-1 none); and where it drives: metres right of its usual line, and the target.
        /// </summary>
        public LaneApproach? Approach;
        public float ToLine = float.MaxValue;
        public SignalMoves Turn;
        public int LaneIndex = -1, Group = -1;
        public JunctionPathInfo? PathAhead;
        /// <summary>The transition lane it follows (#818 phase 5: the strip's id, stable along the arm), -1 none.</summary>
        public int Strip = -1;
        public float Lane, LaneWanted;
        /// <summary>The lane it is heading for at the line, from its usual line (#854): <see cref="LaneWanted"/> before it eases over.</summary>
        public float LaneAim;
        /// <summary>A generated car's way to its destination (#971): the legs it takes, in order; null picks at random.</summary>
        public List<(LaneEdge, bool)>? Planned;
        /// <summary>Made by a traffic endpoint (#971): counted against <see cref="Traffic.MaxGenerated"/>.</summary>
        public bool FromEndpoint;
        /// <summary>Standing right behind a car that waits (at a red, for a gap, queued itself): not stuck (#1134).</summary>
        public bool Queued;
        public int FromId;
        /// <summary>The destination a generated car is on its way to (#971), 0 none.</summary>
        public int ToId;
        /// <summary>Its way ahead as the debug drawing last sampled it (#2436), while Vehicle paths are on.</summary>
        public WayDrawing? Way;
        /// <summary>A fed car's move at one approach (#854, <c>--feed-turns</c>): the path it takes there; none, as the traffic picks.</summary>
        public (LaneApproach At, SignalMoves Move)? Wants;
        /// <summary>Placed on its lane at its first step.</summary>
        public bool Placed;
        /// <summary>A car inside a bus lane at its last sample (#1107, <see cref="RecordBusLanes"/>).</summary>
        public bool InBusLane;
        public float Lift;
        /// <summary>Half the distance between a unit's front and rear bogies (m); 0: a car's 1.4, a carriage's 8 (#1060: a tram section's own).</summary>
        public float UnitHalf;
        /// <summary>
        /// How much longer than a car's its body is at its front and at its rear (m; a bus's, #2064; an articulated bus's rear section
        /// trails its head further, #2071): the cars keep that much further off it.
        /// </summary>
        public float Extra, ExtraBack;
        /// <summary>A timetabled vehicle's detailed model (#2071: its doors, signs and poles; its sections are the units), null drawn the old way or undrawn.</summary>
        public Avatar.Transit.TransitVehicle? Model;
        /// <summary>A timetabled bus's line and trip (#2064); null for every other vehicle.</summary>
        public BusRide? Bus;
        /// <summary>A train's own half pivot span per unit (#71: a loco and its coaches differ); null uses <see cref="UnitHalf"/>.</summary>
        public float[]? Halves;
        /// <summary>A train's rail vehicles (#71), whose bogies are turned to the track under them; null for a car or a tram.</summary>
        public TrainCarRig[]? Rigs;
        public float Offset;
        public Vector3 Head;
        /// <summary>How a train came on the rail (#2191 diagnosis): "spot", "signal", "unsignalled", "probe".</summary>
        public string Came = "spot";
        /// <summary>#2062 P3: the server's id for it, what it looks like (a car: <see cref="TrafficCars.Look"/>), metres driven along its route.</summary>
        public uint Id;
        public ushort Look;
        /// <summary>How it speeds up or slows (m/s², smoothed) and its speed a tick before: its brake lamps (#2746).</summary>
        public float Accel, SpeedBefore;
        /// <summary>A tram's build, livery and end sections' half lengths, as the server sends it (#2062 P4).</summary>
        public TramConsist Consist;
        public uint Livery;
        public float HeadHalf, TailHalf;
        public float Odo;
        /// <summary>World velocity of the head (from where it was last step), for a racer's sensing.</summary>
        public Vector3 Vel;
        /// <summary>How far it has pulled over past its usual keep-right, m.</summary>
        public float Pull;
        /// <summary>Seconds standing behind something standing in its lane.</summary>
        public float Stale;
        /// <summary>Waiting short of a junction for someone to pass; making way for someone (see <see cref="Traffic.Yielding"/>).</summary>
        public bool Holding, Yield;
        public readonly Vector3[] Path = new Vector3[PathSteps];
        /// <summary>The driver: reaction time (s), how long it has had someone in view, when it last saw
        /// them, when it looks again, and a fright (s left, and whether it brakes in it).</summary>
        public float Reaction = 0.75f, Alert, SawAgo = 99f, LookIn, Startle;
        /// <summary>When it was spawned (ms): a car met just after it appeared (#159 logs).</summary>
        public readonly ulong Born = Time.GetTicksMsec();
        /// <summary>The car's own roll: which lane it takes on a road with several in its direction (#700).</summary>
        public uint Habit;
        /// <summary>(#2717) Time it has not been stepped yet: a car far from every focus is stepped every few ticks, its step their time.</summary>
        public float Unstepped;
        public bool StartleBrake;
        /// <summary>A guest (#2248): a driver the traffic does not move, on its <see cref="Planned"/> legs only.</summary>
        public bool Guest;

        /// <summary>A search key for <see cref="Traffic._byX"/>: a vehicle that is only a position east-west.</summary>
        public Vehicle(float x)
        {
            Route = null!;
            Offsets = Array.Empty<float>();
            Units = Array.Empty<Node3D>();
            Head = new Vector3(x, 0, 0);
        }

        public Vehicle(Route route, float cruise, float[] offsets, Node3D[] units)
        {
            Route = route;
            Cruise = cruise;
            Speed = cruise;
            Offsets = offsets;
            Units = units;
        }

        /// <summary>
        /// Puts every unit on the route, square to its own stretch of it (front and rear
        /// bogies, so a carriage in a curve is a chord, not a tangent) and pushed right of the
        /// centreline by <paramref name="right"/>.
        /// </summary>
        public void Place(Func<LaneEdge, float> right)
        {
            float lateral = right(Route.Edge);
            for (int i = 0; i < Units.Length; i++)
            {
                float half = HalfOf(i);
                // each end on its own leg's line, at the offset that line has there: a junction path's line starts and ends on a
                // lane, the road's is its centre, so across the join the offset changes by that lane's (#854: a car leaving a
                // path turned across the exit while its front was on the road and its rear still on the path)
                var (front, frontDir, frontLeg) = Route.AtLeg(Offsets[i] - half);
                var (rear, rearDir, rearLeg) = Route.AtLeg(Offsets[i] + half);
                front += Side(frontDir) * OffsetOn(frontLeg, lateral);
                rear += Side(rearDir) * OffsetOn(rearLeg, lateral);
                // a car's rear follows where its front went, as its rear wheels do: a lane change or a road widening turns it
                // instead of sliding it sideways (#854, the user)
                if (Trail is not null && i == 0 && FollowTrail(front, 2f * half) is { } behind) rear = behind;
                var dir = front - rear;
                if (dir.LengthSquared() < 1e-4f) (_, dir) = Route.At(Offsets[i]);
                dir = dir.Normalized();
                var at = (front + rear) * 0.5f + Vector3.Up * Lift;
                // MeshScratch turns the meshes to face -Z, the node's forward: point -Z along travel
                var basis = Player.Flyer.Orient(dir, Vector3.Up, Vector3.Forward);
                Units[i].GlobalTransform = new Transform3D(basis, at);
                if (i == 0) Head = at;
                // the bogies follow the track under their pivots (#71): their yaw against the body, + to the left
                if (Rigs is { } rigs) rigs[i].PoseBogies(YawFrom(dir, frontDir), YawFrom(dir, rearDir));
            }
        }

        private static Vector3 Side(Vector3 dir) => new Vector3(-dir.Z, 0, dir.X).Normalized();

        /// <summary>Its first unit's middle behind the route's head (m): a car's and a bus's 0, a tram's half its head section.</summary>
        public float HeadShift => Offsets.Length > 0 ? Offsets[0] : 0f;

        /// <summary>Unit <paramref name="i"/>'s half span between the ends <see cref="Place"/> puts on the route (m).</summary>
        public float HalfOf(int i) => Halves is { } halves ? halves[i] : UnitHalf > 0f ? UnitHalf : i == 0 && Units.Length == 1 ? 1.4f : 8f;

        /// <summary>The yaw from <paramref name="body"/>'s heading to <paramref name="track"/>'s about the vertical, + to the left.</summary>
        private static float YawFrom(Vector3 body, Vector3 track) => Mathf.Atan2(body.Cross(track).Y, body.Dot(track));

        /// <summary>A car's front, every <see cref="TrailStep"/> m of travel, newest last (a ring); null for a train.</summary>
        public Vector3[]? Trail;
        private int _trailCount, _trailNext;
        private const float TrailStep = 0.25f;

        /// <summary>Forgets the trail: the car was put somewhere new (turned round, spawned).</summary>
        public void ClearTrail() => _trailCount = 0;

        /// <summary>Moves the trail with the world origin.</summary>
        public void ShiftTrail(Core.OriginShift shift)
        {
            if (Trail is null) return;
            for (int k = 0; k < Trail.Length; k++) Trail[k] = shift.Point(Trail[k]);
        }

        /// <summary>
        /// Notes <paramref name="front"/> on the trail and returns the point <paramref name="length"/> m back along it, where the
        /// rear goes; null while the trail is shorter (just spawned or turned round: the rear goes by the route).
        /// </summary>
        private Vector3? FollowTrail(Vector3 front, float length)
        {
            var trail = Trail!;
            int last = (_trailNext - 1 + trail.Length) % trail.Length;
            // a jump (put somewhere new, a step across a join) starts it again
            if (_trailCount > 0 && (front - trail[last]).LengthSquared() > 3f * 3f) _trailCount = 0;
            if (_trailCount == 0 || (front - trail[last]).LengthSquared() >= TrailStep * TrailStep)
            {
                trail[_trailNext] = front;
                _trailNext = (_trailNext + 1) % trail.Length;
                _trailCount = Math.Min(_trailCount + 1, trail.Length);
            }
            var at = front;
            float left = length;
            for (int k = 1; k <= _trailCount; k++)
            {
                var p = trail[(_trailNext - k + 2 * trail.Length) % trail.Length];
                float d = (p - at).Length();
                if (d >= left && d > 1e-4f) return at + (p - at) * (left / d);
                left -= d;
                at = p;
            }
            return null;
        }

        /// <summary>
        /// The car's offset (<paramref name="lateral"/>, from the current leg's line) on leg <paramref name="leg"/>, next to it: a path
        /// starts <see cref="JunctionPathInfo.FromOffset"/> right of the road's line arriving, and ends on the exit at
        /// -<see cref="JunctionPathInfo.ToOffset"/> right of a driver leaving.
        /// </summary>
        private float OffsetOn(int leg, float lateral)
        {
            if (leg == Route.Leg) return lateral;
            var here = Route.Legs[Route.Leg].Edge;
            var there = Route.Legs[leg].Edge;
            if (leg < Route.Leg)
            {
                // behind: the road before a path, or the path before a road
                if (here.Path is { } onto && there.Path is null) return lateral + onto.FromOffset;
                if (there.Path is { } off && here.Path is null) return lateral + off.ToOffset;
            }
            else
            {
                // ahead: the path after a road, or the road after a path
                if (there.Path is { } onto && here.Path is null) return lateral - onto.FromOffset;
                if (here.Path is { } off && there.Path is null) return lateral - off.ToOffset;
            }
            return lateral;
        }

        public void Free()
        {
            foreach (var u in Units) u.QueueFree();
            TurnAt?.Turns.Leave(TurnId);
            TurnAt = null;
        }
    }
}
