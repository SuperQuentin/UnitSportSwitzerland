using System.Text.Json;
using Godot;
using UnitSport.Airports.Bridges;
using UnitSport.Airports.Fleet;
using UnitSport.Airports.Flights;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using UnitSport.Vehicles;

namespace UnitSport.Airports.Traffic;

/// <summary>
/// The airports' aircraft in the world (#2606), at <c>World/AirTraffic</c> on the server and every client.
/// <list type="bullet">
/// <item><b>Whoever decides</b> (the server; offline the game) reads the airports' networks, tells everybody each airport's stands and
/// gates (<see cref="AirportFlights.SetSite"/>), and runs an <see cref="AirportTraffic"/> for each airport with a player within
/// <see cref="Wake"/>, on a worker, a moment ahead of the flights' clock (<c>AirTrafficHost.cs</c>).</item>
/// <item><b>Every peer</b> gets the samples it makes and draws the same <see cref="AircraftTrack"/> at the same shared moment
/// (<c>AirTrafficView.cs</c>): a plain model far away, the whole one nearer.</item>
/// <item><b>Near a player</b>, on the ground, the server puts a real aircraft there that one can walk into
/// (<c>VehicleBody.Rail.cs</c>); each peer moves it along that track too.</item>
/// </list>
/// See <c>docs/notes/world/airport-traffic.md</c>.
/// </summary>
public partial class AirTraffic : Node
{
    public const string NodeName = "AirTraffic", StairsPrefix = "veh_airstep_";
    /// <summary>An airport runs while a player is within this of it, and rests once nobody is within a little more, m.</summary>
    public const double Wake = 30_000, Rest = 34_000;

    public static AirTraffic? Instance { get; private set; }

    /// <summary>Off with <c>--airtraffic 0</c>, and, unless asked for, in a run with no cars either (<c>--traffic 0</c>).</summary>
    public static bool Requested => Systems.On(Systems.Airports) && (CmdArgs.Int("--airtraffic") is { } on ? on != 0 : CmdArgs.Int("--traffic") != 0);

    private readonly IWorldGround _ground;
    private readonly Func<IEnumerable<FootPlayer>> _players;
    private readonly bool _server;
    private readonly List<Field> _fields = [];
    /// <summary>Whether what stands at each airport is known: until then nothing else is parked there.</summary>
    private bool _ready;

    /// <summary>What a decision was, as it happens (the deciding peer only): the airport's code and the event. For the radio, the ramp, the bridges.</summary>
    public event Action<string, TrafficEvent>? Said;
    /// <summary>The way of an arrival that is to be led to its stand or saluted (#3006), minutes before it lands and again whenever it is another (the deciding peer only).</summary>
    public event Action<string, Ramp.TaxiCall>? Leads;
    /// <summary>The deciding peer: a runway is lent to the ploughs or the bird control (#3006).</summary>
    public event Action<string, RunwayWork>? Lends;

    /// <summary>Someone else to run the airports for, besides the players: the camera of a game that is its own server.</summary>
    public Func<GlobalPos?>? Eye { get; set; }

    public static AirTraffic Create(Node world, IWorldGround ground, Func<IEnumerable<FootPlayer>> players, bool server)
    {
        var a = new AirTraffic(ground, players, server) { Name = NodeName };
        world.AddChild(a);
        return a;
    }

    private AirTraffic(IWorldGround ground, Func<IEnumerable<FootPlayer>> players, bool server) => (_ground, _players, _server) = (ground, players, server);

    private bool Decides => _server || Multiplayer.MultiplayerPeer is null or OfflineMultiplayerPeer;

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
        _stop.Cancel();
        _docked = null;
        Avatar.Fleet.FleetModels.Clear();
        if (VehicleManager.Instance is { } v) v.ChildEnteredTree -= OnVehicle;
        if (_server && Multiplayer != null) Multiplayer.PeerDisconnected -= OnPeerGone;
    }

    // ---- an airport --------------------------------------------------------------------------------

    /// <summary>One airport on this peer.</summary>
    public sealed class Field
    {
        public required byte Index { get; init; }
        public required AirportWire Wire { get; init; }
        public string Code => Wire.Info.Icao;
        public required EnuFrame Frame { get; init; }
        public required GlobalPos At { get; init; }
        /// <summary>Counts the times it started anew.</summary>
        public byte Epoch { get; internal set; }
        public Dictionary<ushort, Craft> Craft { get; } = [];
        internal Host? Host;
        /// <summary>The frame it woke up in: it is drawn from the next one on, and moved from the one after that (#2645).</summary>
        internal ulong Woke;
    }

    /// <summary>An aircraft on this peer.</summary>
    public sealed class Craft : ICarded
    {
        public required AircraftCard Card { get; init; }
        /// <summary>What it is drawn as, and in whose colours.</summary>
        public required AircraftDress Dress { get; init; }
        /// <summary>Its size: the same the controller moves it by.</summary>
        public AirFrame Frame => _frame ??= AirFrame.For(Dress.Type);
        private AirFrame? _frame;
        public AircraftTrack Track { get; } = new();
        /// <summary>What the bridge at its door was told last (#424); null while it has none.</summary>
        public BridgeOrder? Bridge { get; set; }
        /// <summary>The one to walk into, while there is one here.</summary>
        public VehicleBody? Body { get; internal set; }
        internal Drawn? Drawn;
        // the ground's slope under its wheels, eased
        internal float Slope;
        internal bool Sloped;
        internal AnimatableBody3D? Solid;
        internal Transform3D? SolidAt;
        /// <summary>The airport's stairs stand at it, one that is not walked into (#3154); what of them is solid; what is drawn, once made.</summary>
        internal bool StairsUp;
        internal List<CollisionShape3D>? SolidStairs;
        internal Node3D? StairsDrawn;
        /// <summary>Taken off this peer's list.</summary>
        internal bool Gone;
        internal string? BodyName;
        // where it stood, kept while nothing changes
        internal AircraftSample Stood;
        internal (int Ground, int Origin) StoodAt = (-1, -1);
        internal (Vector3 Position, Basis Attitude) Standing;
        // drawn at rest: nothing of it changes while its track says nothing new and the world stays put
        internal int RestsOn = -1;
        internal (int Ground, int Origin) RestsAt;
        internal TrafficLook RestLook;
        internal Avatar.AirlinerLook RestRig;
        /// <summary>Where it was drawn last on this peer, for the checks.</summary>
        public Vector3 Position { get; internal set; }
    }

    /// <summary>What every peer is told of an airport. <paramref name="Levels"/>: x, y and ellipsoidal height of places on its runways.</summary>
    public sealed record AirportWire(AirportInfo Info, string Zone, AirportFacilities Facilities, double Lat, double Lon, double H, double[] Levels);

    public IReadOnlyList<Field> Fields => _fields;

    private Field Add(AirportWire w)
    {
        var f = new Field
        {
            Index = (byte)_fields.Count, Wire = w, Frame = new EnuFrame(new Geodetic(w.Lat, w.Lon, w.H)), At = GlobalPos.FromEcef(Ellipsoid.Wgs84.ToEcef(new Geodetic(w.Lat, w.Lon, w.H))),
        };
        _fields.Add(f);
        AirportFlights.SetSite(w.Info, w.Zone, w.Facilities);
        return f;
    }

    /// <summary>The clock aircraft move by: the flights', in seconds.</summary>
    public static double Clock => (AirportFlights.Now - DateTime.UnixEpoch).TotalSeconds;
    public static DateTime At(double t) => DateTime.UnixEpoch.AddSeconds(t);

    // ---- where an aircraft is in this world ----------------------------------------------------------

    private static float Smooth(float a, float b, float v)
    {
        v = Mathf.Clamp((v - a) / (b - a), 0f, 1f);
        return v * v * (3f - 2f * v);
    }

    /// <summary>The runways' height at a place, ellipsoidal: nearer ends count for more, so that it changes smoothly between them.</summary>
    private static double Level(AirportWire w, double x, double y)
    {
        double sum = 0, weights = 0;
        for (int i = 0; i + 2 < w.Levels.Length; i += 3)
        {
            double dx = w.Levels[i] - x, dy = w.Levels[i + 1] - y, d = dx * dx + dy * dy + 1, k = 1 / (d * d);
            sum += w.Levels[i + 2] * k;
            weights += k;
        }
        return weights > 0 ? sum / weights : w.H;
    }

    /// <summary>A place of the site's plane in the world, at an ellipsoidal height.</summary>
    private static Vector3 World(Field f, WorldOrigin origin, double x, double y, double h)
    {
        var g = Ellipsoid.Wgs84.ToGeodetic(f.Frame.ToEcef(x, 0, -y));
        return origin.ToWorld(GlobalPos.FromEcef(Ellipsoid.Wgs84.ToEcef(new Geodetic(g.LatDeg, g.LonDeg, h))));
    }

    /// <summary>
    /// The steepest an aircraft stands or taxies, rad: no real apron is. Where the ground is led down to a terminal's floor (Geneva: 5 m
    /// over the last 14) it stayed on it with its nose in the ground and its tail in the air.
    /// </summary>
    private const float SteepestApron = 0.03f;

    /// <summary>
    /// Where this peer has it: on its own ground while the wheels are on it, over the runways' height once it is well up, and in
    /// between between the two. Pitched with the ground from the nose wheel to the main ones.
    /// </summary>
    private (Vector3 Position, Basis Attitude) Place(Field f, Craft c, in AircraftSample s, WorldOrigin origin, float dt)
    {
        bool still = s is { Vx: 0, Vy: 0, Vz: 0 };
        var here = (_ground.Version, origin.Epoch);
        if (still && c.StoodAt == here && c.Stood.X == s.X && c.Stood.Y == s.Y && c.Stood.Heading == s.Heading) return c.Standing;
        var up = World(f, origin, s.X, s.Y, Level(f.Wire, s.X, s.Y) + s.H);
        var at = up;
        float slope = 0f;
        bool grounded = false;
        if (s.H < 60f && _ground.TryGetHeight(up, out float ground))
        {
            float air = Smooth(3f, 60f, s.H);
            at.Y = Mathf.Lerp(ground + s.H, up.Y, air);
            grounded = true;
            float yaw = origin.WorldYaw(at, -s.Heading), wheelbase = (float)c.Frame.Wheelbase;
            var nose = at + new Vector3(-Mathf.Sin(yaw), 0, -Mathf.Cos(yaw)) * wheelbase;
            if (s.H < 3f && _ground.TryGetHeight(nose, out float ahead)) slope = Mathf.Clamp(Mathf.Atan((ahead - ground) / wheelbase), -SteepestApron, SteepestApron) * (1f - Smooth(0f, 3f, s.H));
        }
        // the wheels have springs: a step in the ground is not a step of the nose
        c.Slope = c.Sloped && !still ? Mathf.Lerp(c.Slope, slope, 1f - Mathf.Exp(-dt * 4f)) : slope;
        c.Sloped = true;
        var enu = new Basis(Vector3.Up, -s.Heading) * new Basis(Vector3.Right, s.Pitch + c.Slope) * new Basis(Vector3.Forward, s.Bank);
        var attitude = new Basis(origin.WorldTurn(at, enu.GetRotationQuaternion()));
        if (still && grounded) (c.Stood, c.StoodAt, c.Standing) = (s, here, (at, attitude));
        return (at, attitude);
    }

    /// <summary>For the checks: where this peer has an aircraft at a moment, and the ground under a place.</summary>
    public Vector3 PlaceNow(Field f, Craft c, double now) => _ground.Origin is { } o ? Place(f, c, c.Track.At(now), o, 0f).Position : default;
    public WorldOrigin? OriginNow => _ground.Origin;
    /// <summary>A place of the site's plane in the world, at the airport's level.</summary>
    public Vector3? OnField(Field f, double x, double y) => _ground.Origin is { } o ? World(f, o, x, y, Level(f.Wire, x, y)) : null;
    public float? GroundUnder(Vector3 at) => _ground.TryGetHeight(at, out float h) ? h : null;

    // ---- the bodies, on every peer ---------------------------------------------------------------------

    private bool _listening;

    private void OnVehicle(Node node)
    {
        if (node is VehicleBody { OnRails: true } v) Find(v);
    }

    /// <summary>Whose body it is: by its name, which says the airport and the number.</summary>
    private void Find(VehicleBody v)
    {
        string name = v.Name;
        foreach (var e in _enRoute.Values) if (e.Body == name) e.Plane = v;
        foreach (var f in _fields)
            foreach (var c in f.Craft.Values)
                if (c.BodyName == name) { c.Body = v; return; }
        if (name[VehicleBody.RailPrefix.Length..].Split('_') is not { Length: 3 } p || !ushort.TryParse(p[1], out ushort number)) return;
        foreach (var f in _fields)
            if (f.Code == p[0] && f.Craft.TryGetValue(number, out var c)) c.Body = v;
    }

    private static string BodyName(Field f, Craft c) =>
        c.BodyName ??= $"{VehicleBody.RailPrefix}{f.Code}_{c.Card.Number}_{c.Dress.Scheme.Code}";

    private static VehicleBody.RailParts Parts(in AircraftSample s) => new((s.Look & TrafficLook.GearDown) != 0 ? 1f : 0f, s.Flaps, (s.Look & TrafficLook.Spoilers) != 0 ? 1f : 0f, s.Spool,
        (s.Look & TrafficLook.Engines) != 0, (s.Look & TrafficLook.Reverse) != 0, (s.Look & TrafficLook.Airborne) != 0, Lights(s.Look));

    private static Avatar.AirlinerLights Lights(TrafficLook l) => ((l & TrafficLook.Nav) != 0 ? Avatar.AirlinerLights.Nav : 0) | ((l & TrafficLook.Beacon) != 0 ? Avatar.AirlinerLights.Beacon : 0)
        | ((l & TrafficLook.Strobe) != 0 ? Avatar.AirlinerLights.Strobe : 0) | ((l & TrafficLook.Landing) != 0 ? Avatar.AirlinerLights.Landing : 0);

    /// <summary>Doors as every type one can board numbers them, L1 and L2.</summary>
    private static byte Doors(TrafficLook l) => (byte)(((l & TrafficLook.FrontDoor) != 0 ? 1 : 0) | ((l & TrafficLook.DoorsOpen) != 0 ? 4 : 0));

    /// <summary>The door that is its own stairs, on any stand: a small aircraft gets no bridge.</summary>
    private static byte OwnDoor(TrafficLook l) => (byte)((l & TrafficLook.DoorsOpen) != 0 ? 1 : 0);

    public override void _PhysicsProcess(double delta)
    {
        if (!_listening && VehicleManager.Instance is { } manager)
        {
            _listening = true;
            manager.ChildEnteredTree += OnVehicle;
            foreach (var n in manager.GetChildren()) OnVehicle(n);
        }
        long t0 = Begin();
        double now = Clock;
        if (Decides) Decide(now, delta);
        Took("deciding", t0);
        long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
        // the aircraft one can walk into, before whoever walks in them
        if (_ground.Origin is { } origin)
            foreach (var f in _fields)
            {
                if (f.Craft.Count == 0 || Engine.GetProcessFrames() <= f.Woke + 1) continue;
                _here.Clear();
                foreach (var p in _players())
                    if (IsInstanceValid(p) && p.Global.Body == BodyId.Earth)
                    {
                        var (x, _, z) = f.Frame.ToLocal(p.Global.Ecef);
                        if (Math.Abs(x) < 8000 && Math.Abs(z) < 8000) _here.Add(((float)x, (float)-z));
                    }
                Took("who is near", t1);
                long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
                Solids(f, origin, now, (float)delta);
                Took("what is solid", t2);
                foreach (var c in f.Craft.Values)
                {
                    if (c.Body == null) continue;
                    if (!IsInstanceValid(c.Body) || c.Body.IsQueuedForDeletion()) { c.Body = null; continue; }
                    if (_enRoute.Count > 0 && Flown(c.Body, now)) continue;
                    if (!c.Track.Any || !c.Body.IsNodeReady()) continue;
                    var s = c.Track.At(now);
                    var (at, attitude) = Place(f, c, s, origin, (float)delta);
                    c.Position = at;
                    c.Body.RailMove(at, attitude, origin.WorldOfEnu(at, new Vector3(s.Vx, s.Vz, -s.Vy)), Parts(s));
                }
            }
        if (_enRoute.Count > 0 && _ground.Origin is { } here) MoveEnRoute(here, now);
        Took("moving them", t1);
        t1 = System.Diagnostics.Stopwatch.GetTimestamp();
        Hear(now, delta);
        Took("their sound", t1);
        if (_server) ServerStats.Ran("air traffic", t0);
        Cost(ref _physicsMs, t0);
        Ticks++;
    }

    public override void _Ready()
    {
        // before the players: whoever walks aboard moves on where the deck is now
        ProcessPhysicsPriority = -10;
        // an airport wakes up in one frame: what that runs for the first time is compiled by then
        _compiled = Terminal.TerminalBuilding.Aside(() => JitWarmup.Compile(typeof(AirTraffic), typeof(AircraftTrack), typeof(AircraftSample), typeof(AircraftWire), typeof(AircraftDress), typeof(Avatar.Fleet.FleetModels),
            typeof(Radio.RadioDesk), typeof(Radio.RadioStation), typeof(Radio.RadioWords),
            // and what an aircraft to walk into runs
            typeof(VehicleManager), typeof(VehicleBody), typeof(VehicleState), typeof(Airliner), typeof(Avatar.AirlinerRig), typeof(Net.NetPlace), typeof(Net.EntityNet), typeof(Hurtbox)));
        if (_server) Multiplayer.PeerDisconnected += OnPeerGone;
        if (Decides) Load();
    }

    /// <summary>A peer has left: nothing more goes to it, from this moment on (#3050).</summary>
    private void OnPeerGone(long peer)
    {
        _told.Remove(peer);
        foreach (var f in _fields) f.Host?.Peers.Remove(peer);
    }

    // ---- what it costs ----------------------------------------------------------------------------------

    private double _physicsMs, _drawMs;
    /// <summary>Main thread, ms a frame, averaged over the last second or so: the moving and the drawing.</summary>
    public (double Physics, double Draw) Ms => (_physicsMs, _drawMs);
    /// <summary>All of it so far, ms, and what took longer than a millisecond at once since somebody last emptied it: for the measuring.</summary>
    internal double SpentMs { get; private set; }
    /// <summary>The main thread's own work in it, ms, where a check gives its clock (<see cref="CpuNow"/>): without what the machine gave to others.</summary>
    internal double WorkedMs { get; private set; }
    internal static Func<double>? CpuNow { get; set; }
    /// <summary>
    /// The same for the pieces a collection of the whole game's garbage fell into: some of that is done by whoever is at work, and is no
    /// measure of this feature. Kept apart, not left out: the work and the longest piece, ms. And what it allocated itself, bytes.
    /// </summary>
    internal (double Ms, int Times, double Longest) Collected { get; set; }
    internal long Allocated { get; private set; }
    private double _cpu0;
    private long _bytes0;
    private (int, TimeSpan) _gc0;
    private static (int, TimeSpan) Collections => (GC.CollectionCount(0), GC.GetTotalPauseDuration());
    internal long Begin()
    {
        if (CpuNow != null) (_gc0, _bytes0) = (Collections, GC.GetAllocatedBytesForCurrentThread());
        _cpu0 = CpuNow?.Invoke() ?? 0;
        return System.Diagnostics.Stopwatch.GetTimestamp();
    }
    internal string Longest { get; set; } = "";
    /// <summary>Physics ticks so far: a frame after a long one has several, and their work adds up.</summary>
    internal int Ticks { get; private set; }
    internal void Cost(ref double ms, long t0)
    {
        double took = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        SpentMs += took;
        if (CpuNow is { } cpu)
        {
            double worked = cpu() - _cpu0;
            Allocated += GC.GetAllocatedBytesForCurrentThread() - _bytes0;
            if (_gc0 == Collections) WorkedMs += worked;
            else Collected = (Collected.Ms + worked, Collected.Times + 1, Math.Max(Collected.Longest, worked));
        }
        ms += (took - ms) * 0.02;
    }
    internal void Took(string what, long t0)
    {
        if (System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds is > 1 and var took && Longest.Length < 200) Longest += FormattableString.Invariant($"{what} {took:0.0} ms; ");
    }

    /// <summary>
    /// What the first aircraft to walk into, and its stairs, need measured and meshed once: done while the world loads, not in the
    /// frame somebody walks up to them (#2645).
    /// </summary>
    private void Warm()
    {
        if (_fields.Count > 0 && AircraftTypes.For(AircraftKind.Of("A320")) is { } any)
        {
            // the first aircraft somebody comes near was made solid in a frame of 11 ms (#2937)
            var solid = Boxes(0, any);
            RemoveChild(solid);
            solid.Free();
            if (!Headless)
            {
                // and the first one in sight waited for their letters, their glass and their paint: 9 ms, 102 by the wall
                Avatar.Fleet.FleetMeshBuilder.Prepare();
                Avatar.HumanMeshBuilder.VehicleMaterial();
                Avatar.AircraftLamps.Make(Avatar.AircraftLamps.Kind.Landing, "Warm").Free();
            }
        }
        if (Headless || _fields.Count == 0 || _ground.Origin is not { } origin) return;
        foreach (var kind in new[] { RideKind.AirlineA320, RideKind.B737, RideKind.E175 })
        {
            if (Airliner.For(kind) is not { } jet) continue;
            _ = jet.ParkedBox;
            var plane = new VehicleState(kind, _fields[0].At, 0f, Vector3.Zero, jet.MaxHealth, EngineOn: false, Wrecked: false, Throttle: 0f, SpawnedAt: 0);
            foreach (int door in AirstairsDock.A320Doors)
            {
                if (AirstairsDock.DockedTo(plane, door) is not { } docked) continue;
                var stairs = VehicleBody.Create(docked, null, origin);
                _ = stairs.Ride.ParkedBox;
                var visual = stairs.Ride.BuildParkedVisual(1);
                Hurtbox.Fit(visual, VehicleBody.AlikeOf(stairs.Ride));
                visual.Free();
                stairs.Free();
            }
        }
        WarmBody();
    }

    /// <summary>
    /// The first aircraft one can walk into took 25 ms of a frame, the next ones 2 (#2937): one is made and thrown away while
    /// nobody looks, once its model is there from the worker.
    /// </summary>
    private async void WarmBody()
    {
        if (_warmed || Airliner.For(RideKind.AirlineA320) is not { } jet || Airliner.TypeOf(RideKind.AirlineA320) is not { } type) return;
        _warmed = _warming = true;
        long asked = System.Diagnostics.Stopwatch.GetTimestamp();
        while (_compiled is { IsCompleted: false } || !Avatar.Fleet.FleetModels.Ready(type, AirlineSchemes.Plain))
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (!IsInstanceValid(this) || !IsInsideTree()) return;
        }
        _warming = false;
        if (_fields.Count == 0 || _ground.Origin is not { } origin) return;
        long t0 = Begin();
        var body = VehicleBody.Create(new VehicleState(RideKind.AirlineA320, _fields[0].At, 0f, Vector3.Zero, jet.MaxHealth, EngineOn: false, Wrecked: false, Throttle: 0f, SpawnedAt: 0,
            Name: $"{VehicleBody.RailPrefix}warm_{AirlineSchemes.Plain.Code}"), null, origin);
        AddChild(body);
        RemoveChild(body);
        body.Free();
        Took("the one made ahead", t0);
        double none = 0;
        Cost(ref none, t0);
        GD.Print(FormattableString.Invariant($"[airtraffic] an aircraft to walk into made ahead: {System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0.0} ms, {System.Diagnostics.Stopwatch.GetElapsedTime(asked, t0).TotalSeconds:0.0} s after the airports"));
        if (!_fields.Any(f => f.Craft.Values.Any(c => c.Dress.Type == type && c.Dress.Scheme == AirlineSchemes.Plain))) Avatar.Fleet.FleetModels.Forget(type, AirlineSchemes.Plain);
    }

    /// <summary>Until that one was made no other is: the first real one came before it and paid for it.</summary>
    private bool _warmed, _warming;
    private System.Threading.Tasks.Task? _compiled;

    // ---- the wire ---------------------------------------------------------------------------------------

    private bool Online => NetLink.Online(this);

    /// <summary>The server: a peer has joined; what airports there are. Their aircraft follow once it is near one.</summary>
    public void SendTo(long peer)
    {
        _told.Add(peer);
        if (_ready) RpcId(peer, MethodName.AirportsAre, Airports());
        foreach (var e in _enRoute.Values) Tell(e, peer);
    }

    private byte[] Airports() => FlightPack.Zip(JsonSerializer.SerializeToUtf8Bytes(_fields.Select(f => f.Wire).ToArray()));

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable, TransferChannel = 6)]
    private void AirportsAre(byte[] zip)
    {
        AirportWire[]? all = null;
        try { if (FlightPack.Unzip(zip) is { } json) all = JsonSerializer.Deserialize<AirportWire[]>(json); }
        catch (JsonException) { }
        if (all == null || all.Length > 255) { GD.PushWarning("[airtraffic] the server's airports could not be read"); return; }
        foreach (var f in _fields) Clear(f);
        _fields.Clear();
        foreach (var w in all) Add(w);
        _ready = true;
        Warm();
        GD.Print($"[airtraffic] the server's airports: {string.Join(' ', _fields.Select(f => $"{f.Code} {f.Wire.Facilities.Stands.Length}"))}");
    }

    /// <summary>The aircraft of an airport: all of them (<paramref name="fresh"/>), or some more.</summary>
    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable, TransferChannel = 6)]
    private void Here(int airport, int epoch, bool fresh, string cards)
    {
        if (airport < 0 || airport >= _fields.Count) return;
        var f = _fields[airport];
        if (fresh)
        {
            Clear(f);
            f.Woke = Engine.GetProcessFrames();
        }
        else if (f.Epoch != (byte)epoch) return;
        f.Epoch = (byte)epoch;
        CraftCards.Take(f.Craft, AircraftWire.ReadCards(cards), Of);
        if (VehicleManager.Instance is { } v)
            foreach (var n in v.GetChildren()) OnVehicle(n);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable, TransferChannel = 6)]
    private void Gone(int airport, int epoch, int[] numbers)
    {
        if (airport < 0 || airport >= _fields.Count || _fields[airport].Epoch != (byte)epoch) return;
        foreach (int n in numbers) Drop(_fields[airport], (ushort)n);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Unreliable, TransferChannel = 6)]
    private void Move(byte[] packet) => Receive(packet);

    /// <summary>The same, surely: where everything stands, for one who has just come near.</summary>
    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable, TransferChannel = 6)]
    private void Stand(byte[] packet) => Receive(packet);

    private readonly List<(ushort Number, AircraftSample S)> _got = [];
    /// <summary>What came in so far, bytes without the RPC's own.</summary>
    public long BytesIn { get; private set; }

    private void Receive(byte[] packet)
    {
        BytesIn += packet.Length;
        if (!AircraftWire.Read(packet, out byte airport, out byte epoch, _got) || airport >= _fields.Count || _fields[airport].Epoch != epoch) return;
        foreach (var (n, s) in _got)
            if (_fields[airport].Craft.TryGetValue(n, out var c)) c.Track.Add(s);
    }

    private static Craft Of(AircraftCard card) => new() { Card = card, Dress = AircraftDress.Of(card.Type, card.Airline), Bridge = card.Bridge, BodyName = card.Body.Length > 0 ? card.Body : null };

    private void Drop(Field f, ushort number)
    {
        if (!f.Craft.Remove(number, out var c)) return;
        c.Gone = true;
        c.Drawn?.Free();
        c.Drawn = null;
        if (c.Solid != null && IsInstanceValid(c.Solid)) c.Solid.QueueFree();
        c.Solid = null;
        if (Headless) return;
        foreach (var e in _enRoute.Values) if (e.Dress == c.Dress) return;
        foreach (var other in _fields)
            foreach (var o in other.Craft.Values)
                if (o.Dress.Type.Code == c.Dress.Type.Code && o.Dress.Scheme.Code == c.Dress.Scheme.Code) return;
        Avatar.Fleet.FleetModels.Forget(c.Dress.Type, c.Dress.Scheme);
    }

    private void Clear(Field f)
    {
        foreach (var n in f.Craft.Keys.ToList()) Drop(f, n);
    }
}
