using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using UnitSport.Core;
using UnitSport.Net.Regions;
using UnitSport.Player;
using UnitSport.Terrain.Format;

namespace UnitSport.World;

/// <summary>
/// The server's traffic (#2062 P2, <c>docs/plans/server-traffic.md</c>): one <see cref="Host"/> per server region with
/// bodies in it (<c>net/server-regions</c>), its foci the region's players and bots. Each host keeps its region's lane graphs
/// (<see cref="ServerTrafficGraphs"/>, built off-thread round its foci, again once a focus is <see cref="RebuildAfter"/> from
/// every focus it was built round) and its budget: per kind, the per-focus density times the union of its foci's live
/// discs (<see cref="TrafficRings"/>), every region scaled down together to the server's cap. The drivers plug in once P1
/// has split <c>Traffic</c>'s simulation from its drawing: until then a host holds the graphs and the budget, nothing drives.
/// Opt-in (<c>--servertraffic</c>, <c>--servertrafficcheck</c>), on leaves only (<c>--frame earth</c>, the default), so a
/// deployed server is unchanged until the traffic is sent (P3).
/// <para><c>--servertrafficcheck [seconds]</c>: every 5 s a line per host (foci, graph, budget), at the end
/// <c>RESULT: ok</c> when every host with foci on real leaves has a road graph with edges; the server then quits.</para>
/// </summary>
public partial class ServerTraffic : Node
{
    public const string NodeName = "ServerTraffic";
    public static bool Requested => CmdArgs.Has("--servertraffic") || CmdArgs.Has("--servertrafficcheck");

    /// <summary>A focus this far from every focus a host's graphs were built round asks for a new build (m): a client's 800 m.</summary>
    public const double RebuildAfter = 800;

    /// <summary>Above this a body is no focus (m): from a plane or in orbit the traffic is not seen (and the server would build graphs under it).</summary>
    public const double FocusMaxAlt = 5000;

    /// <summary>A host whose region has had no focus this long is dropped with its graphs (s).</summary>
    public const double EmptyGrace = 10;

    /// <summary>The most cars the server runs in all its regions (<c>--servertrafficcap N</c>): plan section 4's 6 ms at ~10 us a car, halved for the other modes.</summary>
    public static readonly int CarCap = CmdArgs.Int("--servertrafficcap") ?? 300;

    private readonly ServerTrafficGraphs _graphs;
    private readonly Func<IEnumerable<FootPlayer>> _bodies;
    private readonly Dictionary<int, Host> _hosts = new();
    private readonly bool _check = CmdArgs.Has("--servertrafficcheck");

    /// <summary>
    /// Without <see cref="Requested"/> (#2248): hosts only round the bots at the wheel, each sim <see cref="Traffic.RulesOnly"/>, so
    /// the bots obey the junctions (<c>Bots/BotJunctions</c>) on a server that runs no traffic of its own.
    /// </summary>
    public readonly bool RulesOnly = !Requested;

    /// <summary>Whether <paramref name="body"/> is a server-run bot at the wheel of a vehicle (a host's focus in <see cref="RulesOnly"/>).</summary>
    public static bool BotDriving(FootPlayer body) => body.Bot && body.Vehicle is { IsVehicle: true };
    private readonly double _checkFor = CmdArgs.Double("--servertrafficcheck") ?? 60;
    private double _clock, _reviewAt, _logAt = 5;
    private double _checkStart = -1;

    /// <summary>One region's traffic.</summary>
    public sealed class Host
    {
        public required ServerRegion Region { get; init; }
        public readonly List<GlobalPos> Foci = new();
        /// <summary>The foci in the region's frame, flat (x, z).</summary>
        public readonly List<Vector2> Flat = new();
        public ServerTrafficGraphs.Built? Graphs;
        /// <summary>The foci in the region's frame (world), and the bodies there (the cars mind them).</summary>
        public readonly List<Vector3> World = new();
        public readonly List<FootPlayer> Bodies = new();
        /// <summary>The parked and driverless vehicles near its players (#2062 P5): its cars stop short of them too.</summary>
        public readonly List<Vehicles.VehicleBody> Parked = new();
        /// <summary>Its simulation (#2062 P2): undrawn, on its graphs, round its foci, at 30 Hz; null until its first graphs.</summary>
        public Traffic? Sim;
        internal readonly List<(Vector3 Pos, Vector3 Vel)> Seen = new();
        public bool Building;
        /// <summary>Its graphs were built from roads that changed since.</summary>
        public bool Stale;
        public int Builds;
        public double EmptySince = double.NaN;
        /// <summary>This review's wants (cars, riders, trains) before the cap, and the cars after it.</summary>
        public int WantCars, WantRiders, WantTrains, Cars;

        public override string ToString() => string.Create(CultureInfo.InvariantCulture,
            $"region {Region.Id}: {Foci.Count} foci, {(Sim is { } sim ? $"{sim.CarCount} cars, {sim.TrainCount} trains, {sim.TramCount} trams" : "no sim")}, graph {(Graphs is { } g ? $"{g.Roads.Edges.Count} road / {g.Rails.Edges.Count} rail / {g.Trams.Edges.Count} tram edges from {g.NearLeaves}/{g.Leaves} leaves, read {g.ReadMs:F0} ms, built {g.BuildMs:F0} ms" : Building ? "building" : "none")}"
                + $" ({Builds} builds), budget cars {Cars} (wanted {WantCars}), riders {WantRiders}, trains {WantTrains}");
    }

    public IReadOnlyDictionary<int, Host> Hosts => _hosts;

    public static ServerTraffic? Instance { get; private set; }
    public override void _EnterTree() => Instance = this;
    public override void _ExitTree() { if (Instance == this) Instance = null; }

    public ServerTraffic(Func<CubeKey, RoadTile?> roadsOf, Func<IEnumerable<FootPlayer>> bodies)
    {
        Name = NodeName;
        _graphs = new ServerTrafficGraphs(roadsOf);
        _bodies = bodies;
    }

    public override void _Process(double delta)
    {
        _clock += delta;
        if (_clock >= _reviewAt)
        {
            _reviewAt = _clock + 1.0;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            Review();
            Net.ServerStats.Ran("server traffic", t0);
        }
        if (_check) CheckTick();
    }

    /// <summary>How far from a region's players a parked vehicle is an obstacle to its cars (m): within their traffic's reach.</summary>
    private const float ParkedRange = 400f;

    /// <summary>A parked vehicle's ends from its middle (m), as obstacles: a car's, a bus's a little longer.</summary>
    private const float ParkedHalf = 2.2f, ParkedSide = 0.9f;

    /// <summary>
    /// Every vehicle body on the server stands or rolls with nobody at its wheel (a driven one is its driver's body, already an
    /// obstacle): each joins the obstacles of the region whose players it is near, so the server's cars stop short of a car left on
    /// the road as a client's own traffic does (#2062 P5).
    /// </summary>
    private void ParkedNear()
    {
        if (Vehicles.VehicleManager.Instance is not { } manager) return;
        float r2 = ParkedRange * ParkedRange;
        foreach (var child in manager.GetChildren())
        {
            if (child is not Vehicles.VehicleBody vb || !vb.IsInsideTree()) continue;
            var at = vb.Global;
            foreach (var h in _hosts.Values)
            {
                if (h.World.Count == 0) continue;
                var w = h.Region.Origin.ToWorld(at);
                bool near = false;
                foreach (var f in h.World)
                    if (f.DistanceSquaredTo(w) < r2) { near = true; break; }
                if (near) { h.Parked.Add(vb); break; }
            }
        }
    }

    /// <summary>Every second: the foci per region, the hosts made and dropped, builds started, the budget.</summary>
    private void Review()
    {
        if (ServerRegions.Instance is not { } regions) return;
        foreach (var h in _hosts.Values) { h.Foci.Clear(); h.Flat.Clear(); h.World.Clear(); h.Bodies.Clear(); h.Parked.Clear(); }
        foreach (var body in _bodies())
        {
            if (!IsInstanceValid(body) || !body.IsInsideTree()) continue;
            if (RulesOnly && !BotDriving(body)) continue;
            var region = body.Region ?? regions.Main;
            if (region.Body != BodyId.Earth) continue;
            var at = body.Global;
            if (at.Alt > FocusMaxAlt) continue;
            if (!_hosts.TryGetValue(region.Id, out var host)) _hosts[region.Id] = host = new Host { Region = region };
            host.Foci.Add(at);
            var w = region.Origin.ToWorld(at);
            host.Flat.Add(new Vector2(w.X, w.Z));
            host.World.Add(w);
            host.Bodies.Add(body);
        }
        ParkedNear();
        var live = regions.All.Select(r => r.Id).ToHashSet();
        foreach (var id in _hosts.Keys.ToList())
        {
            var h = _hosts[id];
            if (h.Foci.Count > 0) { h.EmptySince = double.NaN; continue; }
            if (double.IsNaN(h.EmptySince)) h.EmptySince = _clock;
            if (!live.Contains(id) || _clock - h.EmptySince > EmptyGrace)
            {
                h.Sim?.QueueFree();
                _hosts.Remove(id);
            }
        }
        var s = GameSettings.Current;
        var hosts = _hosts.Values.ToArray();
        var want = new int[hosts.Length];
        if (_graphs.Reread()) foreach (var h in hosts) h.Stale = true;
        for (int i = 0; i < hosts.Length; i++)
        {
            var h = hosts[i];
            var flat = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(h.Flat);
            // #2717: as many as the region's roads round its players carry (its sim measures them)
            h.WantCars = Mathf.RoundToInt(TrafficRings.Wanted(s.TrafficCars, flat, TrafficRings.CarLive) * (h.Sim?.PlaceFactor ?? 1f));
            h.WantRiders = TrafficRings.Wanted(s.TrafficRiders, flat, TrafficRings.RiderLive);
            h.WantTrains = TrafficRings.Wanted(s.Trains ? 3 : 0, flat, TrafficRings.TrainLive);
            want[i] = h.WantCars;
            if (!h.Building && h.Foci.Count > 0 && NeedsBuild(h)) StartBuild(h);
        }
        var got = TrafficRings.Split(CarCap, want);
        for (int i = 0; i < hosts.Length; i++) hosts[i].Cars = RulesOnly ? 0 : got[i];
    }

    private static bool NeedsBuild(Host h)
    {
        if (h.Graphs is not { } g || h.Stale) return true;
        foreach (var f in h.Foci)
        {
            bool covered = false;
            foreach (var a in g.Around)
                if (a.HorizontalDistanceTo(f) < RebuildAfter) { covered = true; break; }
            if (!covered) return true;
        }
        return false;
    }

    private void StartBuild(Host h)
    {
        h.Building = true;
        h.Stale = false;
        h.Builds++;
        var frame = h.Region.Origin.Frame;
        var foci = h.Foci.ToArray();
        _graphs.BuildAsync(frame, foci).ContinueWith(t =>
        {
            var built = t.IsCompletedSuccessfully ? t.Result : null;
            if (t.Exception is { } x) GD.PushError($"[servertraffic] building region {h.Region.Id}'s graphs failed: {x.GetBaseException()}");
            // back on the main thread (RPCs and nodes are there; a host may have been dropped meanwhile)
            Callable.From(() =>
            {
                h.Building = false;
                if (built != null)
                {
                    h.Graphs = built;
                    RunSim(h).UseGraphs(built.Roads, built.Rails, built.Trams);
                }
                if (_check && built != null) GD.Print($"[servertraffic] {h}");
            }).CallDeferred();
        });
    }

    /// <summary>The host's simulation, made with its first graphs: undrawn, in its region's world, stepping every 2nd tick.</summary>
    private Traffic RunSim(Host h)
    {
        if (h.Sim is { } sim && IsInstanceValid(sim)) return sim;
        if (!RulesOnly) LoadBusLines();
        var traffic = new Traffic(null!, h.Region.Origin)
        {
            Name = $"Traffic{h.Region.Id}",
            Drawn = false,
            RulesOnly = RulesOnly,
            TickEvery = 2,
            ClockSteps = true,
            Focus = () => h.World.Count > 0 ? h.World[0] : null,
            Foci = () => h.World,
            CarBudget = () => h.Cars,
            // the region's players and bots, where they are now (the cars make way and wait for them)
            Obstacles = () =>
            {
                h.Seen.Clear();
                foreach (var b in h.Bodies)
                    // a rider aboard a traffic bus (#2105 B1b) is in it, not in its way
                    if (IsInstanceValid(b) && !b.DeckOn.StartsWith(DeckHosts.Prefix)) h.Seen.Add((h.Region.Origin.ToWorld(b.Global), b.WorldVelocity));
                // a vehicle as its middle and its four corners: the sims' obstacles are points (made for people), which a car
                // stands short of or pulls round; for the middle alone it closed to it and pulled past through its body
                foreach (var v in h.Parked)
                {
                    if (!IsInstanceValid(v)) continue;
                    var at = h.Region.Origin.ToWorld(v.Global);
                    var along = v.GlobalBasis.Z with { Y = 0 };
                    along = along.LengthSquared() > 1e-6f ? along.Normalized() : Vector3.Forward;
                    var across = new Vector3(-along.Z, 0f, along.X);
                    h.Seen.Add((at, Vector3.Zero));
                    foreach (float a in (ReadOnlySpan<float>)[-ParkedHalf, ParkedHalf])
                        foreach (float b in (ReadOnlySpan<float>)[-ParkedSide, ParkedSide])
                            h.Seen.Add((at + along * a + across * b, Vector3.Zero));
                }
                return h.Seen;
            },
        };
        // its buses boarded by the transit contract (#2105 B1b)
        TrafficTransit.Attach(traffic, h.Region.Id, h.Region.Origin);
        // in its region's world (its own frame and space), or the server's main one
        (h.Region.Root as Node ?? this).AddChild(traffic);
        h.Sim = traffic;
        return traffic;
    }

    private static bool _busLinesLoaded;

    /// <summary>
    /// The timetabled bus (#2062 P6) and tram (P4) lines the sims run: <c>transit_lines.json</c> beside the tiles, as every client
    /// reads it (so a line's index means the same line on every peer), or the fixture's bus line (<c>--busline fixture|trolley</c>).
    /// </summary>
    private static void LoadBusLines()
    {
        if (_busLinesLoaded) return;
        _busLinesLoaded = true;
        var lines = BusLinesFromTransit.Load(TerrainPaths.FindTransitDirs(TerrainPaths.FindChunkDir()));
        Traffic.BusLines = lines.Where(l => l.Mode == TransitMode.Bus).ToList();
        Traffic.TramLines = lines.Where(l => l.Mode == TransitMode.Tram).ToList();
        BusProbe.UseFixtureLineIfAsked();
        GD.Print($"[servertraffic] {Traffic.BusLines.Count} timetabled bus lines, {Traffic.TramLines.Count} tram lines");
    }

    // ---- --servertrafficcheck ----

    private void CheckTick()
    {
        if (_clock >= _logAt)
        {
            _logAt = _clock + 5;
            GD.Print($"[servertraffic] t={_clock:F0}s {_hosts.Count} hosts, {_graphs.Held} leaves' roads held");
            foreach (var h in _hosts.Values)
            {
                GD.Print($"[servertraffic] {h}");
                if (h.Sim is { } sim)
                {
                    var whole = sim.ModeCost(MoverKind.Car);
                    var steps = sim.ModeCost(MoverKind.Train);
                    GD.Print(string.Create(CultureInfo.InvariantCulture,
                        $"[servertraffic] region {h.Region.Id} sim: a step {whole.Us:F0} us of CPU (car and train steps {steps.Us:F0} us) for {whole.Count:F0} cars, {(whole.Count > 0 ? steps.Us / whole.Count : 0):F1} us a car, at 30 Hz; avg {sim.AverageCarSpeed * 3.6f:F0} km/h"));
                    sim.ResetTickCost();
                }
            }
        }
        // the end by the wall clock: a loaded server's frames run slow, and its own clock with them
        if (_checkStart < 0) _checkStart = RealClock.Now;
        if (RealClock.Now - _checkStart < _checkFor) return;
        var withFoci = _hosts.Values.Where(h => h.Foci.Count > 0).ToList();
        var bad = withFoci.Where(h => h.Graphs is not { Roads.Edges.Count: > 0 } || h.Sim is not { CarCount: > 0 } || h.Sim.AverageCarSpeed < 1f).ToList();
        string why = withFoci.Count == 0 ? "no region had a focus"
            : bad.Count > 0 ? $"{bad.Count} of {withFoci.Count} regions with foci have no road graph or no moving cars ({string.Join("; ", bad)})"
            : $"{withFoci.Count} regions with foci, every one with its road graph and its cars moving";
        bool ok = withFoci.Count > 0 && bad.Count == 0;
        GD.Print($"[servertraffic] RESULT: {(ok ? "ok" : "FAILED")} ({why})");
        GetTree().Quit(ok ? 0 : 1);
        SetProcess(false);
    }
}
