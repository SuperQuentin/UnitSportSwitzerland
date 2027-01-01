using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using UnitSport.Airports.Bridges;
using UnitSport.Airports.Flights;
using UnitSport.Airports.People;
using UnitSport.Airports.Traffic;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using UnitSport.World;

namespace UnitSport.Airports.Ramp;

/// <summary>
/// The ramp of the airports in the world (#2818): every aircraft that <see cref="AirTraffic"/> has on a stand gets its turnaround, is pushed back by its
/// tug, and stands without a bridge have their buses. Nothing is sent: each peer plans the same from the network, the flights and since when an aircraft
/// stands, on workers, for what is near it. What gives way to whom each peer sees to by itself; a vehicle held up is in its place again soon.
/// See <c>docs/notes/world/airport-ramp.md</c>.
/// </summary>
public partial class AirRamp : Node3D
{
    public static AirRamp? Instance { get; private set; }

    /// <summary>An airport's ramp is planned within the first of it, a stand's turnaround within the second, m.</summary>
    private const double Wake = 4500, PlanM = 1100;
    /// <summary>Vehicles are drawn to the first; one by one with their people within the second of a stand's middle, until the third.</summary>
    private const float SeenM = 900, WholeM = 130, WholeOut = 155;
    /// <summary>Of those the vehicles so near are whole, out to the second; plain ones cast shadows this near; m.</summary>
    private const float PartsM = 40, PartsOut = 50, ShadowsM = 170;
    /// <summary>Vehicles look who is in their way so near to a player; they are solid so near to one; m.</summary>
    private const float LooksM = 250, TouchM = 30, BusTouchM = 45;

    private readonly IWorldGround _ground;
    private readonly Action<List<Vector3>> _eyes;
    private readonly Func<IEnumerable<FootPlayer>> _players;
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Place> _places = [];
    private readonly RampRigs _rigs = new();
    private Task<IReadOnlyList<AirportSite>>? _sites;
    private volatile bool _more;
    private static readonly bool Headless = DisplayServer.GetName() == "headless";
    /// <summary>Whether the airport's own vehicles are planned here: where somebody sees them, and on the clients that <c>tools/airtrafficcheck.sh</c> compares.</summary>
    private static readonly bool Serves = !Headless || CmdArgs.Value("--airtrafficcheck") is "a" or "b";
    private static readonly Lazy<BuildScheduler> Threads = new(() => new BuildScheduler(2));
    /// <summary>What somebody stands before is made here, not behind twenty stands' plans.</summary>
    private static readonly Lazy<BuildScheduler> First = new(() => new BuildScheduler(1));
    internal static Task<T> AtOnce<T>(Func<T> work) => Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.DenyChildAttach, First.Value);

    /// <param name="eyes">Whom this copy of the game plans it for: its camera, its player, the bots it runs.</param>
    public AirRamp(IWorldGround ground, Action<List<Vector3>> eyes, Func<IEnumerable<FootPlayer>> players)
    {
        Name = "AirRamp";
        (_ground, _eyes, _players) = (ground, eyes, players);
        // after the aircraft are drawn where they are in this frame
        ProcessPriority = 5;
        ProcessPhysicsPriority = -9;
    }

    private Task<T> Aside<T>(Func<T> work) => Task.Factory.StartNew(work, _stop.Token, TaskCreationOptions.DenyChildAttach, Threads.Value);

    public override void _EnterTree()
    {
        Instance = this;
        AirportSites.Came += OnCame;
    }

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
        AirportSites.Came -= OnCame;
        _stop.Cancel();
        _rigs.Clear();
    }

    private void OnCame(IReadOnlyList<AirportSite> _) => _more = true;

    public override void _Ready() =>
        _ = Aside(() => JitWarmup.Compile(typeof(AirRamp), typeof(RampFleet), typeof(RampView), typeof(RampRig), typeof(RampLive), typeof(RampPace), typeof(RampCrew), typeof(RampPoser), typeof(ServiceView)));

    // ---- an airport -----------------------------------------------------------------------------------

    /// <summary>A vehicle of the airport: where it is on this peer.</summary>
    private sealed class Vehicle
    {
        public required RampVehicle Kind;
        /// <summary>Its place in the airport's rows, or it comes out of a door when a stand asks for it and is not to be seen before.</summary>
        public RampPose Slot;
        public bool Hidden;
        /// <summary>The stand it is on its way for; null: it is parked.</summary>
        public Stand? User;
        /// <summary>How far off the nearest eye is: 0 near, 1 seen, 2 not seen (<see cref="AirRamp.Range"/>).</summary>
        public int Range = 2;
        public int Far = -1;
        /// <summary>In the airport's plane, and as it is drawn.</summary>
        public RampPose Pose;
        public Transform3D At;
        public bool There, Still, Blocked;
        /// <summary>The plain ones it is one of now, and whether it is drawn whole.</summary>
        public RampFleet? In;
        public bool Whole;
        public RampLeg? Leg;
        public float S;
        public double Drawn;
        /// <summary>Counts its moves: what is solid of it follows them.</summary>
        public int Moves;
        public AnimatableBody3D[]? Solid;
        public int SolidAt;
    }

    private sealed class Stand
    {
        public required int No;
        public required RampYard Yard;
        /// <summary>Its stop as a pose of the airport's plane.</summary>
        public required RampPose Stop;
        /// <summary>One for each of its turnaround's cars. One of the rows may be in two stands' at a time, and is out for one of them (<see cref="Vehicle.User"/>).</summary>
        public Vehicle[] Vehicles = [];
        public bool[] Stops = [];
        /// <summary>The nearest eye to its aircraft's middle or to a vehicle on its way for it, m.</summary>
        public float Nearest = float.PositiveInfinity;
        public RampStand Gives;
        /// <summary>The nearest eye to the middle of its aircraft, m.</summary>
        public float Off = float.PositiveInfinity;

        public AirTraffic.Craft? Who;
        public RampVisit Visit;
        public RampLive? Live;
        public RampView? View;
        /// <summary>Its main wheels while it stands.</summary>
        public RampPose Wheels;
        public Func<int, bool> Blocked = null!;
        /// <summary>It has stood here; and when it left.</summary>
        public bool Stood;
        public double Left = double.NaN;
        public double Coming = double.NaN, Last = double.NaN;
        public (RampPose At, float Wheel, float Speed, float Gone)? Pushed;
        public bool Rested;
        public Task<RampWay?>? Home;

        /// <summary>What was over here last, or could not be planned: not again.</summary>
        public (AirTraffic.Craft Who, RampStay Stay)? Done;

        public AirTraffic.Craft? For;
        public RampVisit Due;
        public Task<(RampLive Live, List<int> Places)>? Plan;
    }

    private sealed class Place
    {
        public required AirTraffic.Field Field;
        public required AirportSite Site;
        public required Node3D Root;
        /// <summary>The plain vehicles far off, and those near enough to cast shadows; a vehicle has the same number in both.</summary>
        public required RampFleet? Fleet, Near;
        public Task<SiteBridges>? Making;
        public SiteBridges? Bridges;
        public List<Stand> Stands = [];
        /// <summary>The vehicles its turnarounds share, planned with the day's flights: none before those are known.</summary>
        public RampPool? Pool;
        public Task<(RampPool Pool, List<RampYard>? Yards)?>? Pooling;
        public (double Day, List<string> Calls) Pooled = (double.NaN, []);
        /// <summary>The buses, made once, before the first rows: those are tried on their roads, and then their day is planned round them.</summary>
        public ApronBuses? Drivers;
        /// <summary>Those of the pool in its order; those and all that came out of a door; of these who is behind one again.</summary>
        public Vehicle[] Parked = [];
        public readonly List<Vehicle> All = [];
        public readonly List<Vehicle> Spares = [];
        public (int Ground, int Origin) Laid = (-1, -1);
        public Transform3D At, Back;
        /// <summary>When its spare vehicles are looked after next, and since when each place is empty (NaN: not empty).</summary>
        /// <summary>The vehicle, and after all of them the stand, to be put on its new ground next.</summary>
        public int Settle;
        public Func<Vector2, float> High = null!;

        public Task<List<Flight>>? Asking;
        public List<Flight> Flights = [];
        public int Version = -1;
        public double Asked = double.NegativeInfinity;
        public readonly Dictionary<ushort, (AirTraffic.Craft C, List<Flight> From, Flight? In, Flight? Out)> Known = [];

        public Task<(ServiceView View, List<BusTrip> Trips)?>? Driving;
        /// <summary>A day planned anew that waits until nobody of this copy's rides in a bus of the one there is.</summary>
        public (ServiceView View, List<BusTrip> Trips)? Next;
        /// <summary>Their doors, decks and people.</summary>
        public BusRides? Rides;
        public BusCrowd? Crowd;
        public List<BusVisit> Visits = [];
        public ServiceView? Buses;
        /// <summary>Of each bus its number among the plain ones, which of those it is one of now, and its last move.</summary>
        public (int Far, RampFleet? In, int Moves)[] Plain = [];
        public AnimatableBody3D?[] BusSolid = [];
        /// <summary>What the airport's own vehicles leave free: the buses in their park and their ways; the fire engines and the follow-me cars (<c>AirRamp.Services.cs</c>).</summary>
        public List<RampBox> BusKept = [];
        public Airside? Airside;

        public readonly List<RampHurdle> Hurdles = [], Mine = [];
        public readonly List<Vector2> Eyes = [];
        public readonly List<Vector2> Here = [];
    }

    private Place? Make(AirTraffic.Field f, IReadOnlyList<AirportSite> sites)
    {
        AirportSite? site = null;
        foreach (var s in sites) if (s.Code == f.Code) { site = s; break; }
        if (site == null) return null;
        var root = new Node3D { Name = f.Code };
        AddChild(root);
        RampFleet? fleet = null, close = null;
        if (!Headless) { root.AddChild(fleet = new RampFleet()); root.AddChild(close = new RampFleet(shadows: true)); }
        var p = new Place { Field = f, Site = site, Root = root, Fleet = fleet, Near = close };
        p.High = at => High(p, at) ?? 0;
        // their shaders are read here, not when the first of them comes out
        if (!Headless) { Avatar.HumanMeshBuilder.Material(); Avatar.HumanMeshBuilder.FigureMaterial(); }
        p.Making = Aside(() =>
        {
            if (!Headless) RampModels.Warm();
            return SiteBridges.Of(site);
        });
        return p;
    }

    /// <summary>What a stand has in its ground and at its door: fuel under the apron where there is a bridge, by rule.</summary>
    internal static RampStand Gives(SiteBridges bridges, SiteStand s) => bridges.ByStand.ContainsKey(s.Id) ? new RampStand(true, true) : new RampStand(false, false);

    /// <summary>The vehicles of the flights' day, on a worker; it does nothing where they are the ones there are.</summary>
    private void PlanPool(Place p, double now)
    {
        if (p.Pooling != null || p.Bridges is not { } bridges) return;
        var (site, flights, day, had, pool) = (p.Site, p.Flights, RampPool.DayOf(now), p.Pooled, p.Pool);
        p.Pooling = Aside<(RampPool, List<RampYard>?)?>(() =>
        {
            RampStand Of(SiteStand s) => Gives(bridges, s);
            var calls = RampPool.CallsOf(site, flights, day, Of).Select(c => FormattableString.Invariant($"{c.Key} {c.Stand.Id} {c.From:0} {c.To:0}")).ToList();
            if (had.Day == day && calls.SequenceEqual(had.Calls)) return null;
            p.Pooled = (day, calls);
            var from = System.Diagnostics.Stopwatch.StartNew();
            // (a server too, though it plans no buses: its rows are everybody's)
            var ground = p.Drivers ??= new ApronBuses(new ServiceRoads(site), bridges.BusDoors);
            var next = RampPool.Of(new ServiceRoads(site), flights, day, Of, bridges.Standing(), ground);
            double took = from.Elapsed.TotalSeconds;
            if (Serves && p.BusKept.Count == 0) { var (parked, kept) = ground.Ground(); p.BusKept = [.. parked, .. kept]; }
            var yards = pool?.Same(next) == true ? null : RampYard.Of(site, Of, bridges.Standing(), [.. next.Boxes]);
            GD.Print(FormattableString.Invariant($"[airramp] {site.Code}: {next.Places.Count} vehicles in rows of {next.Wanted.Values.Sum()} for {next.Calls} stays, in {took:0.0} s; {yards?.Count ?? 0} stands' yards, in {from.Elapsed.TotalSeconds - took:0.0} s"));
            return (next, yards);
        });
    }

    /// <summary>The airport with its vehicles in their rows; what went on begins anew where another day's stand elsewhere.</summary>
    private static void Park(Place p, RampPool pool, List<RampYard>? yards)
    {
        p.Pool = pool;
        if (yards == null) return;
        foreach (var s in p.Stands) { Unview(p, s); Release(p, s); }
        foreach (var v in p.Parked) { (v.There, v.Hidden) = (false, true); Show(p, v); p.Spares.Add(v); }
        p.Parked = [.. pool.Places.Select(q =>
        {
            var v = Spare(p, q.Vehicle);
            (v.Slot, v.Pose, v.Hidden, v.There, v.Still) = (q.Pose, q.Pose, false, true, true);
            return v;
        })];
        p.Stands = [.. yards.Select((y, i) =>
        {
            var s = new Stand { No = i, Yard = y, Stop = ServiceRoads.Pose(y.Stand.At, y.Stand.Heading), Gives = Gives(p.Bridges!, y.Stand) };
            s.Blocked = k => s.Stops[k];
            return s;
        })];
        p.Settle = 0;
        // the buses go round the rows
        p.Visits = [];
    }

    /// <summary>One that is behind a door.</summary>
    private static Vehicle Spare(Place p, RampVehicle kind)
    {
        int i = p.Spares.FindIndex(v => v.Kind == kind);
        if (i >= 0) { var had = p.Spares[i]; p.Spares.RemoveAt(i); return had; }
        var v = new Vehicle { Kind = kind, Hidden = true, Still = true, Far = Math.Max(p.Near?.Add(kind) ?? -1, p.Fleet?.Add(kind) ?? -1) };
        p.All.Add(v);
        return v;
    }

    /// <summary>A pose of a stand's frame in the airport's plane.</summary>
    private static RampPose On(in RampPose frame, in RampPose p) => new(frame.Move(p.At.Y, p.At.X).At, RampPose.Wrap(frame.Heading + p.Heading));
    private static RampPose Into(in RampPose frame, in RampPose p)
    {
        var d = p.At - frame.At;
        return new RampPose(new Vector2(d.Dot(frame.Right), d.Dot(frame.Ahead)), RampPose.Wrap(p.Heading - frame.Heading));
    }

    /// <summary>The ground at a place of the plane, over the plane; null where none is loaded.</summary>
    private float? High(Place p, Vector2 at)
    {
        var there = p.At * new Vector3(at.X, 0, -at.Y);
        if (!_ground.TryGetHeight(there, out float h)) return null;
        there.Y = h;
        return (p.Back * there).Y;
    }

    // ---- each frame -----------------------------------------------------------------------------------

    private double _lookIn, _drawMs, _physicsMs;
    private long _hurdlesAt = long.MinValue;
    private int _frame;
    private bool _away;
    private readonly List<Vector3> _at = [];
    /// <summary>For the checks: turnarounds going on, drawn with their people, vehicles on the move, held up, solid.</summary>
    public (int Live, int Whole, int Driving, int Held, int Solid) Counts
    {
        get
        {
            (int Live, int Whole, int Driving, int Held, int Solid) n = default;
            foreach (var p in _places)
                foreach (var s in p.Stands)
                {
                    if (s.Live != null) n.Live++;
                    if (s.View != null) n.Whole++;
                }
            foreach (var p in _places)
                foreach (var v in p.All) { if (v is { There: true, Still: false }) n.Driving++; if (v.Blocked) n.Held++; if (v.Solid != null) n.Solid++; }
            return n;
        }
    }
    /// <summary>For the checks: every vehicle of every turnaround, <c>stand craft vehicle drawn-at x y held-up seen</c>, one line each.</summary>
    internal IEnumerable<string> Lines()
    {
        foreach (var p in _places)
            foreach (var s in p.Stands)
                if (s.Live is { } l)
                    for (int i = 0; i < s.Vehicles.Length; i++)
                        if (s.Vehicles[i] is var v)
                            yield return FormattableString.Invariant($"{s.Yard.Stand.Id.Replace(' ', '_')} {s.Who?.Card.Number} {i}{v.Kind} {(v.Still ? 0 : v.Drawn):0.000} {v.Pose.At.X:0.00} {v.Pose.At.Y:0.00} {l.Lag(i):0.00} {(v.There ? 1 : 0)}");
    }

    /// <summary>What <see cref="AirRampShots"/> looks for.</summary>
    internal enum Sight { Rows, Coming, Bridge, Remote, Push, TugHome, Driving, Bus, Station, Engine, Escort, Guard, Wreck, Salute, Standby, Ice, Plough, Birds, Spare }

    internal bool Buses => _places.Exists(p => p.Buses is { Count: > 0 });

    /// <summary>The nearest of them now: its place in the world, the way it looks, how far it reaches, and what it is.</summary>
    internal (Vector3 At, Vector3 Ahead, float Reach, string What)? Find(Sight what)
    {
        (Vector3, Vector3, float, string)? best = null;
        float near = float.PositiveInfinity;
        foreach (var p in _places)
        {
            (Vector3, Vector3) World(in RampPose at) => (p.At * new Vector3(at.At.X, p.High(at.At), -at.At.Y), (p.At.Basis * new Vector3(at.Ahead.X, 0, -at.Ahead.Y)).Normalized());
            void Is(float off, in RampPose at, float reach, string name) { if (off < near) { near = off; var (w, a) = World(at); best = (w, a, reach, name); } }
            foreach (var s in p.Stands)
            {
                if (s.Live is not { } l || s.Who is not { } c) continue;
                string name = FormattableString.Invariant($"{s.Yard.Stand.Id}, {c.Card.Callsign} {c.Dress.Type.Code}, {l.Crewed:0} s of {l.Turn.OffAt ?? -1:0}, left out: {string.Join("; ", l.Turn.Left)}");
                float reach = c.Dress.Type.Length;
                int busy = 0;
                for (int i = 0; i < s.Vehicles.Length; i++) if (s.Vehicles[i].There && s.Vehicles[i].User == s && l.Turn.Cars[i].LegAt(l.At(i)) is { } leg && leg.Way.Length > 0 && s.Vehicles[i].Pose.At.DistanceTo(s.Vehicles[i].Slot.At) > 3) busy++;
                bool stands = s.Stood && !l.Gone && busy >= 4;
                switch (what)
                {
                    case Sight.Coming when !s.Stood && s.Coming is > -14 and < -3: Is(s.Off, s.Wheels, reach, name); break;
                    case Sight.Bridge when stands && s.Gives.Bridge: Is(s.Off, s.Wheels, reach, name); break;
                    case Sight.Remote when stands && !s.Gives.Bridge: Is(s.Off, s.Wheels, reach, name); break;
                    case Sight.Ice when Array.FindLastIndex(s.Vehicles, v => v is { There: true, Kind: RampVehicle.Deicer } && v.User == s) is >= 0 and var k && RampDoing.Of(l.Turn.Cars[k], l.At(k), []).Works: Is(s.Off, s.Vehicles[k].Pose, 16, name); break;
                    case Sight.Push when l.Tug >= 0 && s.Pushed is { Gone: > 12, Speed: < -0.3f } push: Is(s.Off, On(s.Wheels, push.At), reach, name); break;
                    case Sight.TugHome when l.Tug >= 0 && !double.IsNaN(l.Pushed) && s.Vehicles[l.Tug] is { There: true, Still: false } tug && tug.User == s: Is(s.Off, tug.Pose, 9, name); break;
                    case Sight.Driving when s.Off < WholeM:
                        for (int i = 0; i < s.Vehicles.Length; i++)
                            // on its way, ten metres before its front (or its back)
                            if (i != l.Tug && s.Vehicles[i] is { There: true, Still: false, Blocked: false } v && v.User == s && l.Turn.Cars[i].LegAt(l.At(i)) is { } on
                                && on.Way.After((float)(l.At(i) - on.From)) is { V: > 2.5f } drives && drives.S + RampKit.Of(v.Kind).Front + 10 is var to && on.Way.Length > to + 6)
                                Is(s.Off, On(s.Wheels, on.Way.At(to)), 6, $"{v.Kind} at {name}");
                        break;
                }
            }
            // one with others beside it, all in their places
            if (what == Sight.Rows)
                foreach (var v in p.Parked)
                    if (v is { There: true, User: null } && Array.FindAll(p.Parked, o => o.User == null && o.Slot.At.DistanceTo(v.Slot.At) < 14).Length is >= 4 and var row)
                        Is(_at.Count > 0 ? World(v.Pose).Item1.DistanceTo(_at[0]) : 0, v.Pose, 16, $"{v.Kind} and {row - 1} more");
            // the first of those anybody may drive, once it is there
            if (what == Sight.Spare && p.Pool is { Spare: { Count: > 0 } spare } && Vehicles.VehicleManager.Instance?.GetNodeOrNull(SpareName(p.Site.Code, 0)) != null) Is(0, spare[0].Pose, 14, $"{spare.Count} to drive");
            if (what is >= Sight.Station and < Sight.Spare && Service(p, what) is { } own && own.Off < near) { near = own.Off; var (w, a) = World(own.At); best = (w, a, own.Reach, own.What); }
            if (what == Sight.Bus && p.Buses is { } buses)
                for (int i = 0; i < buses.Count; i++)
                    if (buses[i] is { Drives: true } b)
                    {
                        var (w, a) = (p.At * b.At.Origin, (p.At.Basis * -b.At.Basis.Z).Normalized());
                        if (w.DistanceTo(_at.Count > 0 ? _at[0] : w) is var off && off < near) { near = off; best = (w, a, 14, "a bus"); }
                    }
        }
        return best;
    }

    /// <summary>For the measuring: a part of it away, and back.</summary>
    internal void Without(string part, bool away)
    {
        if (part == "people") RampView.Nobody = away;
        foreach (var p in _places)
        {
            if (part == "plain ones") { if (p.Fleet != null) p.Fleet.Visible = !away; if (p.Near != null) p.Near.Visible = !away; }
            if (part == "plain ones' shadows" && p.Near != null) p.Near.Visible = !away;
            if (part == "stands") foreach (var s in p.Stands) if (s.View != null) s.View.Position += new Vector3(0, away ? -4000 : 4000, 0);
        }
    }

    /// <summary>For the measuring: all of it away, and back.</summary>
    internal void Away(bool away)
    {
        _away = away;
        Visible = !away;
        foreach (var p in _places)
        {
            foreach (var v in p.All) if (away) Soft(v);
            if (p.Airside is { } airside && away) for (int i = 0; i < airside.Solid.Length; i++) { airside.Solid[i]?.QueueFree(); airside.Solid[i] = null; }
            for (int i = 0; i < p.BusSolid.Length; i++) if (away) { p.BusSolid[i]?.QueueFree(); p.BusSolid[i] = null; }
        }
    }

    public override void _Process(double delta)
    {
        if (_away || AirTraffic.Instance is not { } air || _ground.Origin is not { } origin) return;
        long t0 = air.Begin();
        double now = AirTraffic.Clock;
        _frame++;
        Spares(air, origin);
        _at.Clear();
        _eyes(_at);
        if (_at.Count > 0)
        {
            _lookIn -= delta;
            bool look = _lookIn <= 0;
            if (look) { _lookIn = 0.25; Airports(air, origin); }
            bool hurdles = RampPace.Due(now, ref _hurdlesAt);
            if (hurdles) Riders();
            _made = false;
            foreach (var p in _places)
            {
                long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
                Lay(p, origin);
                p.Eyes.Clear();
                foreach (var e in _at) { var q = p.Back * e; p.Eyes.Add(new Vector2(q.X, -q.Z)); }
                if (look) Look(p, now);
                if (p.Bridges != null && hurdles) Hurdles(p, now);
                air.Took("the ramp's look round", t1);
                if (p.Bridges == null) continue;
                t1 = System.Diagnostics.Stopwatch.GetTimestamp();
                // each time from another one on: there are so many poses a frame for all
                for (int i = 0; i < p.Stands.Count; i++)
                    if (p.Stands[(i + _frame) % p.Stands.Count] is { Live: not null } s) Go(p, s, now);
                if (p.Buses is { } buses)
                {
                    if (hurdles) buses.Look(p.Mine);
                    long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
                    if (!_made && buses.Make()) _made = true;
                    air.Took("a bus", t2);
                    var eye = p.Back * _at[0];
                    buses.Show(now, eye);
                    p.Rides?.Show(_riders, _persons, (float)delta);
                    for (int i = 0; i < buses.Count && !Headless; i++)
                    {
                        var (plain, moves) = buses.Drawn(i);
                        ref var b = ref p.Plain[i];
                        if (moves == b.Moves && plain == (b.In != null)) continue;
                        var (kind, at, _) = buses[i];
                        if (b.Far < 0) b.Far = Math.Max(p.Near!.Add(kind), p.Fleet!.Add(kind));
                        var to = !plain ? null : at.Origin.DistanceTo(eye) < ShadowsM ? p.Near : p.Fleet;
                        if (b.In != to) b.In?.Hide(b.Far);
                        (b.In = to)?.Put(b.Far, at);
                        b.Moves = moves;
                    }
                }
                air.Took("the ramp", t1);
                if (!Serves) continue;
                t1 = System.Diagnostics.Stopwatch.GetTimestamp();
                Services(p, now, delta, look, hurdles);
                air.Took("the airside vehicles", t1);
                double ms = System.Diagnostics.Stopwatch.GetElapsedTime(t1).TotalMilliseconds;
                (_serviceSum, _serviceFrames, _serviceMost) = (_serviceSum + ms, _serviceFrames + 1, Math.Max(_serviceMost, ms));
            }
        }
        air.Cost(ref _drawMs, t0);
    }

    /// <summary>Whether a piece of a model was made in this frame: one at a time.</summary>
    private bool _made;

    /// <summary>The airports of the ground there is; null while they are read.</summary>
    private IReadOnlyList<AirportSite>? Sites()
    {
        if (_more) { _more = false; _sites = null; }
        _sites ??= AirportSites.LoadAsync(_ground.Content, _stop.Token);
        return _sites.IsCompletedSuccessfully ? _sites.Result : null;
    }

    /// <summary>Which airports have a ramp on this peer now.</summary>
    private void Airports(AirTraffic air, WorldOrigin origin)
    {
        if (Sites() is not { } sites) return;
        for (int i = _places.Count - 1; i >= 0; i--)
        {
            var p = _places[i];
            if (air.Fields.Contains(p.Field) && Near(p.Field, origin) < Wake * 1.3) continue;
            foreach (var s in p.Stands) Unview(p, s);
            p.Root.QueueFree();
            p.Next?.View.Free();   // (never came into the tree)
            _places.RemoveAt(i);
        }
        foreach (var f in air.Fields)
        {
            if (f.Craft.Count == 0 || Near(f, origin) > Wake || _places.Exists(p => p.Field == f)) continue;
            if (Make(f, sites) is { } p) _places.Add(p);
        }
    }

    private double Near(AirTraffic.Field f, WorldOrigin origin)
    {
        var at = origin.ToWorld(f.At);
        double near = double.PositiveInfinity;
        foreach (var e in _at) near = Math.Min(near, new Vector2(e.X - at.X, e.Z - at.Z).Length());
        return near;
    }

    /// <summary>The plane where this world has it; on new ground everything is put down anew, some stands a frame.</summary>
    private void Lay(Place p, WorldOrigin origin)
    {
        var here = (_ground.Version, origin.Epoch);
        if (p.Laid != here)
        {
            if (p.Laid.Origin != origin.Epoch)
            {
                var at = origin.ToWorld(p.Field.At);
                p.At = new Transform3D(new Basis(origin.WorldTurn(at, Quaternion.Identity)), at);
                p.Back = p.At.AffineInverse();
                p.Root.GlobalTransform = p.At;
                foreach (var v in p.All) v.Moves++;
            }
            p.Laid = here;
            p.Settle = 0;
            p.Buses?.Settle();
            p.Airside?.View?.Settle();
        }
        // the kinds first, one a frame
        if (p.Bridges != null && ((p.Near?.Make() ?? false) || (p.Fleet?.Make() ?? false))) return;
        for (int i = 0; i < 24 && p.Settle < p.All.Count; i++)
            if (p.All[p.Settle++] is { There: true } v) Put(p, v, v.Pose);
        for (int i = 0; i < 4 && p.Settle >= p.All.Count && p.Settle < p.All.Count + p.Stands.Count; i++)
        {
            var s = p.Stands[p.Settle++ - p.All.Count];
            if (s.View is { } view) { Under(p, s, view); view.Settle(); }
        }
    }

    // ---- which aircraft ---------------------------------------------------------------------------------

    private int _planning;
    private static int _begun;

    private int _idle;
    /// <summary>For the measuring: nothing has been left to plan for two seconds.</summary>
    internal bool Settled => _idle >= 8;

    private void Look(Place p, double now)
    {
        _idle = p.Airside is { Settled: false } || p.Making != null || p.Asking != null || p.Pooling != null || p.Driving != null || p.Flights.Count == 0 || p.Stands.Exists(s => s.Plan != null) ? 0 : _idle + 1;
        if (p.Making is { IsCompleted: true } made)
        {
            p.Making = null;
            if (made.IsCompletedSuccessfully) p.Bridges = made.Result;
            else if (made.Exception is { } e) GD.PushError($"[airramp] {p.Site.Code}: {e.GetBaseException()}");
        }
        if (p.Bridges is not { } bridges) return;
        p.Near?.Around(p.Back * _at[0], ShadowsM + 180);
        Ask(p, now);
        _planning = 0;
        foreach (var s in p.Stands)
        {
            var middle = s.Stop.Move(-15).At;
            float off = float.PositiveInfinity;
            foreach (var e in p.Eyes) off = MathF.Min(off, e.DistanceTo(middle));
            s.Off = s.Nearest = off;
            Planned(p, s);
            if (s.Plan != null) _planning++;
        }
        foreach (var v in p.All)
        {
            if (!v.There) continue;
            float off = Off(p, v.Pose.At);
            if (v.User is { } its) its.Nearest = MathF.Min(its.Nearest, off);
            if (Range(off) is var r && r != v.Range) { v.Range = r; Show(p, v); }
        }
        if (p.Flights.Count == 0 || p.Pool is not { } pool) return;
        Stand? next = null;
        AirTraffic.Craft? who = null;
        RampVisit due = default;
        (string? In, string? Out) ids = default;
        foreach (var c in p.Field.Craft.Values)
        {
            if (!c.Track.Any || c.Gone) continue;
            double? since = c.Track.StoodSince(now);
            // one pushed back a moment ago, for who has just come near
            if (since == null && c.Track.Rest is { } rest && now < c.Track.Left + 200 && now >= rest.T) since = rest.T;
            var (arrives, leaves) = FlightsOf(p, c, since ?? now);
            Stand? s;
            if (since != null)
            {
                var r = c.Track.Rest!.Value;
                s = At(p, new Vector2(r.X, r.Y) + new Vector2(MathF.Sin(r.Heading), MathF.Cos(r.Heading)) * (float)c.Frame.Wheelbase);
            }
            else
            {
                // on its way in: its stand's people come out for it
                if (arrives?.Stand is not { } id || Math.Abs(RampVisit.Seconds(arrives.Blocks) - now) > 600) continue;
                s = p.Stands.Find(x => x.Yard.Stand.Id == id);
                if (s?.Who is { } other && other != c && s.Live != null) continue;
            }
            if (s == null || s.Off > PlanM) continue;
            if (RampVisit.Of(arrives, leaves, c.Dress.Type, since) is not { } visit) continue;
            if (visit.Stay.Off is { } off) visit = visit with { Stay = AirfieldSky.At(p.Field, visit.Zero + (visit.Stay.In ? off : 0)).On(visit.Stay) };
            if (s.Done is { } done && done.Who == c && done.Stay == visit.Stay) continue;
            if (s.Who == c && s.Visit.Stay == visit.Stay && s.Live != null)
            {
                s.Visit = visit;
                s.Stood |= since != null;
                continue;
            }
            // it leaves already: what was planned holds
            if (s.Who == c && s.Live is { Gone: true }) continue;
            if (s.Plan != null) { if (s.For == c && s.Due.Stay == visit.Stay) s.Due = visit; continue; }
            if (next == null || s.Off < next.Off) (next, who, due, ids) = (s, c, visit, (arrives?.Id, leaves?.Id));
        }
        if (next == null || who == null || _planning >= 2) return;
        (next.For, next.Due) = (who, due);
        var type = who.Dress.Type;
        bool bridge = bridges.Seconds(next.Yard.Stand.Id, who.Frame) != null;
        var (yard, gives) = (next.Yard, next.Gives with { Bridge = bridge });
        next.Plan = Aside(() =>
        {
            var (slots, places) = pool.SlotsFor(yard, type, gives, ids.In, ids.Out);
            var turn = RampTurn.Of(yard, yard.Layout(type, gives), due.Stay, slots);
            var live = new RampLive(turn, RampCrew.Of(turn));
            // the first view costs 9 ms more than the next: that one is begun here, and nobody sees it
            if (!Headless && Interlocked.Exchange(ref _begun, 1) == 0) RampView.Begin(live, new RampRigs(), AtOnce).Leave();
            return (live, places);
        });
    }

    private void Planned(Place p, Stand s)
    {
        if (s.Plan is not { IsCompleted: true } plan) return;
        s.Plan = null;
        if (!plan.IsCompletedSuccessfully) { if (s.For is { } its) s.Done = (its, s.Due.Stay); if (plan.Exception is { } e) GD.PushError($"[airramp] {p.Site.Code} {s.Yard.Stand.Id}: {e.GetBaseException()}"); return; }
        if (s.For is not { Gone: false } c) return;
        Unview(p, s);
        Release(p, s);
        (s.Live, s.Who, s.Visit) = (plan.Result.Live, c, s.Due);
        s.Wheels = s.Stop.Move(-c.Dress.Type.Wheelbase);
        (s.Stood, s.Left, s.Coming, s.Last, s.Pushed, s.Rested, s.Home) = (false, double.NaN, double.NaN, double.NaN, null, false, null);
        s.Vehicles = new Vehicle[s.Live.Turn.Cars.Count];
        s.Stops = new bool[s.Vehicles.Length];
        for (int i = 0; i < s.Vehicles.Length; i++)
            if (i < plan.Result.Places.Count && plan.Result.Places[i] is >= 0 and var of) s.Vehicles[i] = p.Parked[of];
            else s.Vehicles[i] = Borrow(p, s, s.Live.Turn.Cars[i].Vehicle);
    }

    private (Flight? In, Flight? Out) FlightsOf(Place p, AirTraffic.Craft c, double near)
    {
        if (p.Known.TryGetValue(c.Card.Number, out var k) && k.C == c && k.From == p.Flights) return (k.In, k.Out);
        var (arrives, leaves) = c.Card.Callsign.Length == 0 ? default : RampVisit.Of(p.Flights, c.Card.Callsign, near);
        p.Known[c.Card.Number] = (c, p.Flights, arrives, leaves);
        return (arrives, leaves);
    }

    private static Stand? At(Place p, Vector2 nose)
    {
        foreach (var s in p.Stands) if (s.Stop.At.DistanceSquaredTo(nose) < 1) return s;
        return null;
    }

    /// <summary>The flights of the days round now, from a worker, whenever they may be others.</summary>
    private void Ask(Place p, double now)
    {
        // (one at a time: the rows and the buses' day are found on the same roads)
        if (p.Asking is { IsCompleted: true } asked && p.Pooling == null && p.Driving == null)
        {
            p.Asking = null;
            if (asked.IsCompletedSuccessfully) { p.Flights = asked.Result; PlanPool(p, now); }
        }
        if (p.Pooling is { IsCompleted: true } pooled)
        {
            p.Pooling = null;
            if (!pooled.IsCompletedSuccessfully) { if (pooled.Exception is { } e) GD.PushError($"[airramp] {p.Site.Code}, the rows: {e.GetBaseException()}"); }
            else if (pooled.Result is { } rows) Park(p, rows.Pool, rows.Yards);
            PlanBuses(p, now);
        }
        if (p.Driving is { IsCompleted: true } driven)
        {
            p.Driving = null;
            if (driven.IsCompletedSuccessfully) { if (driven.Result is { } buses) { p.Next?.View.Free(); p.Next = buses; } }
            else if (driven.Exception is { } e) GD.PushError($"[airramp] {p.Site.Code}, buses: {e.GetBaseException()}");
        }
        if (p.Next is { } next && !Rides(p)) { p.Next = null; Drive(p, next.View, next.Trips); }
        // a server plans them once somebody it runs means to go by one
        if (Headless && _wanted.Contains(p.Site.Code) && p.Visits.Count == 0 && p.Pool != null) PlanBuses(p, now);
        if (p.Asking != null || p.Version == AirportFlights.Version && Math.Abs(now - p.Asked) < 3600) return;
        int version = AirportFlights.Version;
        if (AirportFlights.Maker(p.Site.Code) is not { } make) return;
        (p.Version, p.Asked) = (version, now);
        var at = AirTraffic.At(now);
        p.Asking = Aside(() => make().Between(at.AddHours(-30), at.AddHours(30)));
    }

    // ---- buses ------------------------------------------------------------------------------------------

    /// <summary>The day's buses, by the flights alone: the day begins at three, when hardly anybody flies, so all plan the same one.</summary>
    private void PlanBuses(Place p, double now)
    {
        if (p.Pooling != null || p.Driving != null || !Serves && !_wanted.Contains(p.Site.Code)) return;
        double day = Math.Floor((now - 3 * 3600) / 86400) * 86400 + 3 * 3600;
        var (site, flights, had) = (p.Site, p.Flights, p.Visits);
        p.Driving = Aside(() => BusesOf(p, site, flights, had, day));
    }

    /// <summary>On a worker: null where they are the ones there are already.</summary>
    private static (ServiceView, List<BusTrip>)? BusesOf(Place p, AirportSite site, IReadOnlyList<Flight> flights, List<BusVisit> had, double day)
    {
        var visits = new List<BusVisit>();
        foreach (var f in flights)
        {
            double at = RampVisit.Seconds(f.Blocks);
            if (f.Cancelled || f.Cargo || f.Stand is not { } stand || at < day || at >= day + 86400) continue;
            var type = Fleet.AircraftTypes.For(f.Aircraft);
            visits.Add(new BusVisit(f.Id, stand, type, (int)(RampStay.Of(type, null).Seats * 0.82), at, f.Arrives));
        }
        visits.Sort((a, b) => a.At != b.At ? a.At.CompareTo(b.At) : string.CompareOrdinal(a.Flight, b.Flight));
        if (visits.Count == 0 || visits.SequenceEqual(had)) return null;
        p.Visits = visits;
        var gates = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var f in flights) gates[f.Id] = f.Gate;
        var from = System.Diagnostics.Stopwatch.StartNew();
        // they stand where the rows were tried; without a pool there are no flights either
        if (p.Drivers == null) return null;
        var need = site.Stands.Where(p.Drivers.NeedsBus).Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var plan = p.Drivers.Plan(visits.Where(v => need.Contains(v.Stand)), id => gates.GetValueOrDefault(id));
        GD.Print(FormattableString.Invariant($"[airramp] {site.Code}: {plan.Runs.Count} buses to {need.Count} stands, {p.Drivers.Left.Count} flights without, {p.Drivers.Kerbs.Count} kerbs, {p.Drivers.Park.Count} in the park, in {from.Elapsed.TotalSeconds:0.0} s{(plan.Runs.Count == 0 && p.Drivers.Left.Count > 0 ? ": " + p.Drivers.Left[0] : "")}"));
        return (ServiceView.Begin(plan.Runs, bare: Headless), [.. p.Drivers.Trips]);
    }

    /// <summary>The airports whose buses a server plans, for the bots that ride them.</summary>
    private readonly HashSet<string> _wanted = new(StringComparer.Ordinal);

    /// <summary>A flight's buses at an airport near by, once they are planned; asking makes a server plan them.</summary>
    public FlightBuses? BusesOf(string airport, string flight)
    {
        if (Headless) _wanted.Add(airport);
        foreach (var p in _places) if (p.Site.Code == airport) return p.Rides?.Of(flight);
        return null;
    }

    /// <summary>Whether an airport's buses are planned; asking makes a server plan them.</summary>
    public bool Planned(string airport)
    {
        if (Headless) _wanted.Add(airport);
        return _places.Exists(p => p.Site.Code == airport && p.Rides != null);
    }

    /// <summary>How far from its flight's door a bus stops, and the door it stops at (<see cref="BusWords.StopOf"/>).</summary>
    public (float Off, string By) StopOf(string airport, BusTrip trip)
    {
        foreach (var p in _places) if (p.Site.Code == airport && p.Bridges is { } bridges) return BusWords.StopOf(trip, bridges.BusDoors);
        return (0, "");
    }

    /// <summary>A bus as it is on this peer, and the time it keeps.</summary>
    public (ApronBusHost Host, double Clock)? Find(string airport, BusTrip trip)
    {
        foreach (var p in _places) if (p.Site.Code == airport) return p.Rides?.Find(trip);
        return null;
    }

    /// <summary>How far somebody is from the middle of an airport's stand, m; null where its ramp is not here.</summary>
    public float? Far(string airport, string stand, Vector3 world)
    {
        foreach (var p in _places)
            if (p.Site.Code == airport && p.Stands.Find(s => s.Yard.Stand.Id == stand) is { } s && p.Back * world is var q) return new Vector2(q.X, -q.Z).DistanceTo(s.Stop.Move(-15).At);
        return null;
    }

    /// <summary>Whether a bus for a landed flight's people stands open so near.</summary>
    public bool WaitsNear(Vector3 world, float within)
    {
        double now = AirTraffic.Clock;
        foreach (var p in _places) if (p.Rides?.WaitsNear(now, new Vector2((p.Back * world).X, -(p.Back * world).Z), within) == true) return true;
        return false;
    }

    /// <summary>Whether a flight's people go through a gate's door to or from their bus now.</summary>
    public bool Through(string airport, string gate) => _places.Exists(p => p.Site.Code == airport && p.Rides?.Through(gate) == true);

    /// <summary>Up the stairs at a stand's aircraft into its door, the front ones where there are two: in the frame <paramref name="into"/> leads to. Null: none stand at its door.</summary>
    private static StairsWay? Stairs(Place p, string stand, Transform3D into)
    {
        if (At(p, stand) is not { } c) return null;
        // (one that is not walked into: its stairs are drawn with it, or its own door is them, #3154)
        if (c.Body == null) return AirTraffic.StairsOf(c) is { } its ? new StairsWay(Array.ConvertAll(its, q => into * q)) : null;
        if (StairsBody(c) is not { Ride: Airstairs { AtDoor: true } up } stairs) return null;
        return new StairsWay(Up(into * stairs.GlobalTransform, up.Height));
    }

    /// <summary>The way up the airport's stairs with their platform so high, in the frame <paramref name="to"/> leads to from theirs.</summary>
    internal static Vector3[] Up(Transform3D to, float high)
    {
        const float foot = -Avatar.AirstairsLayout.FootZ;
        return [to * new Vector3(0, 0, foot + 0.4f), to * new Vector3(0, 0, foot), to * new Vector3(0, high, -Avatar.AirstairsLayout.PlatformRear),
            to * new Vector3(0, high, -Avatar.AirstairsLayout.PlatformFront), to * new Vector3(0, high - Avatar.AirstairsLayout.DockAbove, -Avatar.AirstairsLayout.LipZ - 0.8f)];
    }

    /// <summary>The same in the world, for who comes to it on foot (#3102).</summary>
    public StairsWay? StairsFrom(string airport, string stand)
    {
        foreach (var p in _places) if (p.Site.Code == airport) return Stairs(p, stand, Transform3D.Identity);
        return null;
    }

    /// <summary>
    /// The way over the apron from a gate's door to the foot of the stairs, round the aircraft and what stands at it now: its corners in the airport's
    /// plane (<see cref="OnGround"/>), the start not among them. Looked for on a worker; null where nothing is known of the stand.
    /// </summary>
    public Task<List<Vector2>>? Round(string airport, string stand, Vector3 from, Vector3 to)
    {
        foreach (var p in _places)
        {
            if (p.Site.Code != airport || p.Stands.Find(s => s.Yard.Stand.Id == stand) is not { Live: { } live } s) continue;
            var (turn, wheels, t) = (live.Turn, s.Wheels, AirTraffic.Clock - s.Visit.Zero);
            Vector2 In(Vector3 world) { var q = p.Back * world; return Into(wheels, new RampPose(new Vector2(q.X, -q.Z), 0)).At; }
            var (a, b) = (In(from), In(to));
            return Aside(() => new RampWalker(turn).From(a, b, t).ConvertAll(q => On(wheels, new RampPose(q, 0)).At));
        }
        return null;
    }

    /// <summary>The stairs at the aircraft on a stand, the front ones where there are two; null: none stand there now.</summary>
    public Vehicles.VehicleBody? StairsAt(string airport, string stand)
    {
        foreach (var p in _places) if (p.Site.Code == airport) return At(p, stand) is { } c ? StairsBody(c) : null;
        return null;
    }

    /// <summary>For the checks: how many of the buses' people are on stairs at an airport, and what its buses' doors and people take a frame, ms.</summary>
    public (int On, double Ms) Climbing(string airport)
    {
        foreach (var p in _places) if (p.Site.Code == airport && p.Rides is { } rides) return rides.Climbing;
        return default;
    }

    /// <summary>A place of the world in an airport's plane; null while its ramp is not here.</summary>
    public Vector2? InPlane(string airport, Vector3 world)
    {
        foreach (var p in _places) if (p.Site.Code == airport) return p.Back * world is var q ? new Vector2(q.X, -q.Z) : null;
        return null;
    }

    /// <summary>A place of an airport's plane on its ground here; null while its ramp is not.</summary>
    public Vector3? OnGround(string airport, Vector2 at)
    {
        foreach (var p in _places) if (p.Site.Code == airport) return p.At * new Vector3(at.X, p.High(at), -at.Y);
        return null;
    }

    /// <summary>The aircraft on a stand: the nearest to it, for the next stand may be 35 m away.</summary>
    private static AirTraffic.Craft? At(Place p, string stand)
    {
        if (p.Stands.Find(s => s.Yard.Stand.Id == stand) is not { } at) return null;
        AirTraffic.Craft? best = null;
        float nearest = 15;
        foreach (var c in p.Field.Craft.Values)
        {
            if (!c.Track.Any) continue;
            // (its main wheels' place; the stop is the nose wheel's)
            var s = c.Track.Last;
            float wheels = (float)c.Frame.Wheelbase, d = new Vector2(s.X + MathF.Sin(s.Heading) * wheels, s.Y + MathF.Cos(s.Heading) * wheels).DistanceTo(at.Stop.At);
            if (d < nearest && (s.Look & TrafficLook.Airborne) == 0) (best, nearest) = (c, d);
        }
        return best;
    }

    private static Vehicles.VehicleBody? StairsBody(AirTraffic.Craft c)
    {
        if (Vehicles.VehicleManager.Instance is not { } vehicles || c.Body is not { } body || !IsInstanceValid(body)) return null;
        string name = body.Name.ToString();
        if (!name.StartsWith(Vehicles.VehicleBody.RailPrefix, StringComparison.Ordinal)) return null;
        foreach (int door in Vehicles.AirstairsDock.A320Doors)
            if (vehicles.GetNodeOrNull<Vehicles.VehicleBody>($"{AirTraffic.StairsPrefix}{name[Vehicles.VehicleBody.RailPrefix.Length..]}_{door}") is { } stairs) return stairs;
        return null;
    }

    /// <summary>The decks that somebody is aboard of.</summary>
    private readonly HashSet<string> _riders = new(StringComparer.Ordinal);
    private readonly List<FootPlayer> _persons = [];

    private void Riders()
    {
        _riders.Clear();
        _persons.Clear();
        foreach (var f in _players())
        {
            if (!IsInstanceValid(f) || !f.IsInsideTree()) continue;
            _persons.Add(f);
            if (ApronBusHost.Aboard(f.DeckOn)) _riders.Add(f.DeckOn);
        }
    }

    /// <summary>Somebody this copy moves is in one of its buses.</summary>
    private bool Rides(Place p)
    {
        if (p.Buses == null) return false;
        string its = ApronBusHost.KeyPrefix + p.Site.Code;
        foreach (var f in _players())
            if (IsInstanceValid(f) && f.IsInsideTree() && f.IsMultiplayerAuthority() && f.DeckOn.StartsWith(its, StringComparison.Ordinal)) return true;
        return false;
    }

    private void Drive(Place p, ServiceView plan, List<BusTrip> trips)
    {
        p.Crowd ??= Headless ? null : new BusCrowd(p.Root, p.High);
        p.Rides = new BusRides(p.Site.Code, plan, trips, p.Bridges!.BusDoors, p.Crowd, stand => Stairs(p, stand, p.Back));
        p.Buses?.QueueFree();
        foreach (var b in p.Plain) b.In?.Hide(b.Far);
        p.Plain = new (int, RampFleet?, int)[plan.Planned];
        Array.Fill(p.Plain, (-1, null, -1));
        plan.WholeM = Headless ? (0, 0) : (PartsM + 20, PartsOut + 25);
        foreach (var b in p.BusSolid) b?.QueueFree();
        p.Buses = plan;
        p.Buses.Ground = p.High;
        p.BusSolid = new AnimatableBody3D?[p.Buses.Planned];
        p.Root.AddChild(p.Buses);
    }

    // ---- a stand at work --------------------------------------------------------------------------------

    private void Go(Place p, Stand s, double now)
    {
        // far off a step may be longer
        if ((s.No + _frame) % (s.View != null || s.Nearest < WholeM ? s.Nearest < 45 ? 1 : s.Nearest < 80 ? 2 : s.Nearest < 120 ? 3 : 4 : s.Nearest < LooksM ? 4 : 8) != 0) return;
        var (live, c) = (s.Live!, s.Who!);
        double dt = double.IsNaN(s.Last) ? 0 : now - s.Last;
        s.Last = now;
        if (live.Over || c.Gone && (!live.Gone || double.IsNaN(live.Pushed)) || live.Gone && now - s.Left > 900) { Finished(p, s); return; }
        double t = now - s.Visit.Zero;
        double? left = null;
        if (!s.Stood) t = Come(p, s, c, now, dt, t);
        else if (!c.Gone)
        {
            if (double.IsNaN(s.Left) && c.Track.StoodSince(now) == null) s.Left = c.Track.Left <= now ? c.Track.Left : now;
            if (!double.IsNaN(s.Left)) Push(s, live, c, now, dt);
        }
        if (!double.IsNaN(s.Left)) left = now - s.Left;
        live.Step(t, left, s.Blocked);
        if (s.Home is { IsCompleted: true } home)
        {
            s.Home = null;
            if (home.Exception is { } e) GD.PushError($"[airramp] {p.Site.Code} {s.Yard.Stand.Id}, the tug: {e.GetBaseException()}");
            live.Finish(home.IsCompletedSuccessfully ? home.Result : null);
        }
        for (int i = 0; i < s.Vehicles.Length; i++) Follow(p, s, live, i, now);
        View(p, s, (float)dt);
    }

    /// <summary>The seconds before on blocks, by where it is on its way to the stand.</summary>
    private static double Come(Place p, Stand s, AirTraffic.Craft c, double now, double dt, double t)
    {
        var a = c.Track.At(now);
        var nose = new Vector2(a.X, a.Y) + new Vector2(MathF.Sin(a.Heading), MathF.Cos(a.Heading)) * c.Dress.Type.Wheelbase;
        bool there = (a.Look & TrafficLook.Airborne) == 0 && a.H < 1;
        float far = there ? nose.DistanceTo(s.Stop.At) : 5000;
        // it came to stand a moment ago, and is not known to yet
        if (far < 0.6f && a.Speed < 0.05f) return s.Coming = Math.Min(0, s.Coming + dt);
        return s.Coming = RampLive.Coming(s.Coming, dt, far, a.Speed);
    }

    /// <summary>The aircraft on its way back from the stand, and its tug home once it lets it go.</summary>
    private void Push(Stand s, RampLive live, AirTraffic.Craft c, double now, double dt)
    {
        if (s.Rested) return;
        var a = c.Track.At(now);
        var at = Into(s.Wheels, new RampPose(new Vector2(a.X, a.Y), a.Heading));
        var (was, wheel, speed, gone) = s.Pushed ?? (new RampPose(Vector2.Zero, 0), 0f, 0f, 0f);
        float step = at.At.DistanceTo(was.At);
        if (dt > 0 && step > 0.002f)
        {
            bool back = (at.At - was.At).Dot(was.Ahead) < 0;
            float bend = RampPose.Wrap(at.Heading - was.Heading) / step * (back ? -1 : 1);
            float turned = Mathf.Clamp(RampPush.Wheel(c.Dress.Type, bend), -1.1f, 1.1f);
            wheel = Mathf.Lerp(wheel, turned, 1 - MathF.Exp(-(float)dt * 3));
            speed = Mathf.Lerp(speed, (back ? -1 : 1) * step / (float)dt, 1 - MathF.Exp(-(float)dt * 5));
            gone += step;
        }
        else if (dt > 0) speed = 0;
        s.Pushed = (at, wheel, speed, gone);
        bool rests = c.Track.StoodSince(now) != null && gone > 5;
        if (!rests && now - s.Left < 400) return;
        s.Rested = true;
        if (live.Tug < 0 || !rests) { live.Finish(null); return; }
        var (turn, tug) = (live.Turn, RampPush.Tug(c.Dress.Type, live.Turn.Layout.Towbar, at, wheel));
        s.Home = Aside(() => turn.Home(turn.Cars[live.Tug], tug, at));
    }

    private void Finished(Place p, Stand s)
    {
        Unview(p, s);
        if (s.Who is { } its) s.Done = (its, s.Visit.Stay);
        Release(p, s);
        (s.Live, s.Who) = (null, null);
    }

    /// <summary>One out of a door for a stand: until its turnaround is over.</summary>
    private static Vehicle Borrow(Place p, Stand s, RampVehicle kind)
    {
        var v = Spare(p, kind);
        (v.User, v.There, v.Still, v.Leg, v.Blocked) = (s, false, false, null, false);
        return v;
    }

    /// <summary>All that is out for a stand where it waits.</summary>
    private static void Release(Place p, Stand s)
    {
        foreach (var v in s.Vehicles)
        {
            if (v.User != s) continue;
            Home(p, v);
            if (v.Hidden) p.Spares.Add(v);
            v.User = null;
        }
        s.Vehicles = [];
        s.Stops = [];
    }

    private static void Home(Place p, Vehicle v)
    {
        (v.Still, v.Leg, v.S, v.Blocked, v.Whole) = (true, null, 0, false, false);
        v.There = !v.Hidden;
        if (v.There) Put(p, v, v.Slot); else Show(p, v);
    }

    private void Follow(Place p, Stand s, RampLive live, int i, double now)
    {
        var (v, car) = (s.Vehicles[i], live.Turn.Cars[i]);
        double t = live.At(i);
        var leg = car.LegAt(t);
        if (car.Gate == null)
        {
            bool parked = leg == null || leg.Job == null && t > leg.To;
            if (parked)
            {
                if (v.User == s && !v.Still) Home(p, v);
                if (v.User == s && !v.Hidden) v.User = null;
                return;
            }
            // still out for another stand that is late: one like it goes from its place
            if (v.User != null && v.User != s) v = s.Vehicles[i] = Borrow(p, s, v.Kind);
            if (v.User == null) (v.User, v.Still, v.Leg) = (s, false, null);
        }
        bool stands = leg == null || t >= leg.To, pushes = i == live.Tug && ReferenceEquals(leg, live.Push) && stands && s.Pushed != null && live.Gone;
        if (v.Still && stands && ReferenceEquals(leg, v.Leg) && !pushes) return;
        // further off a step may be as long as its angle is small
        if (!stands && s.View == null && now >= v.Drawn && now - v.Drawn < (s.Nearest < 60 ? 0 : Math.Min(0.25, s.Nearest / 2400))) return;
        bool away = car.Away(t);
        (v.Leg, v.Still, v.Drawn) = (leg, stands && !pushes, now);
        if (v.There == away) { v.There = !away; if (away) { Show(p, v); return; } }
        if (away) return;
        var (pose, _, along, _) = car.At(t);
        if (pushes) pose = RampPush.Tug(live.Turn.Layout.Type, live.Turn.Layout.Towbar, s.Pushed!.Value.At, s.Pushed.Value.Wheel);
        v.S = along;
        Put(p, v, On(s.Wheels, pose));
    }

    private static void Put(Place p, Vehicle v, in RampPose at)
    {
        v.Pose = at;
        v.Range = Range(Off(p, at.At));
        v.At = RampView.Lay(at, RampKit.Of(v.Kind).Front, p.High);
        v.Moves++;
        Show(p, v);
    }

    /// <summary>The plain one, where no whole one stands for it.</summary>
    private static void Show(Place p, Vehicle v)
    {
        if (p.Fleet is not { } fleet) return;
        var to = !v.There || v.Whole ? null : v.Range switch { 0 => p.Near, 1 => fleet, _ => null };
        if (v.In != to) v.In?.Hide(v.Far);
        (v.In = to)?.Put(v.Far, v.At);
    }

    /// <summary>The nearest eye to a place, m.</summary>
    private static float Off(Place p, Vector2 at)
    {
        float off = float.PositiveInfinity;
        foreach (var e in p.Eyes) off = MathF.Min(off, e.DistanceTo(at));
        return off;
    }

    private static int Range(float off) => off < ShadowsM ? 0 : off < SeenM ? 1 : 2;

    // ---- near by ------------------------------------------------------------------------------------------

    private void View(Place p, Stand s, float delta)
    {
        if (Headless) return;
        if (s.View == null)
        {
            if (s.Off > WholeM || _made) return;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            s.View = RampView.Begin(s.Live!, _rigs, AtOnce);
            AirTraffic.Instance?.Took("a ramp begun", t0);
            s.View.WholeM = (PartsM, PartsOut);
            s.View.Mine = i => s.Vehicles[i].User == s;
            Under(p, s, s.View);
            p.Root.AddChild(s.View);
        }
        else if (s.Off > WholeOut) { Unview(p, s); return; }
        var view = s.View;
        if (!view.Made)
        {
            if (_made) return;
            _made = true;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            view.Make();
            AirTraffic.Instance?.Took("a piece of a ramp", t0);
            if (!view.Made) return;
        }
        view.Pushed = s.Live!.Gone ? s.Pushed : null;
        view.Show(view.Transform.AffineInverse() * (p.Back * _at[0]), delta);
        for (int i = 0; i < s.Vehicles.Length; i++)
            if (s.Vehicles[i] is var v && v.User == s && view.Draws(i) != v.Whole) { v.Whole = !v.Whole; Show(p, v); }
    }

    /// <summary>A view on its aircraft's main wheels, turned as the stand is.</summary>
    private static void Under(Place p, Stand s, RampView view)
    {
        var (wheels, high) = (s.Wheels, p.High);
        float y = high(wheels.At);
        view.Transform = new Transform3D(new Basis(Vector3.Up, -wheels.Heading), new Vector3(wheels.At.X, y, -wheels.At.Y));
        view.Ground = at => high(wheels.Move(at.Y, at.X).At) - y;
    }

    private static void Unview(Place p, Stand s)
    {
        s.View?.Leave();
        s.View = null;
        foreach (var v in s.Vehicles) if (v.Whole && v.User == s) { v.Whole = false; Show(p, v); }
    }

    // ---- who is in the way --------------------------------------------------------------------------------

    private readonly List<Vehicles.VehicleBody> _others = [];
    private int _othersIn;

    /// <summary>Ten times a second: who and what vehicles stop for, and which of them have to.</summary>
    private void Hurdles(Place p, double now)
    {
        p.Hurdles.Clear();
        Vector2 In(Vector3 world, out float up) { var q = p.Back * world; up = q.Y; return new Vector2(q.X, -q.Z); }
        bool Near(Vector2 at, float within) { foreach (var e in p.Eyes) if (e.DistanceSquaredTo(at) < within * within) return true; return false; }
        void Add(Vector3 world, float radius)
        {
            var at = In(world, out float up);
            // whoever is over the apron, in a terminal or a jet bridge, is in nobody's way
            if (Near(at, LooksM + 100) && High(p, at) is { } h && up - h is > -2 and < 2.6f) p.Hurdles.Add(new RampHurdle(at, radius));
        }
        // one driven or parked: along its length, as wide as it is; what is as wide as long, about its middle
        void Whole(in Transform3D at, Vector3 size)
        {
            if (size.X > 6 || size.Z < size.X * 1.3f) { Add(at.Origin, Mathf.Clamp((size.X + size.Z) / 4, 0.5f, 6)); return; }
            int n = Mathf.CeilToInt(size.Z / size.X);
            for (int i = 0; i < n; i++) Add(at * new Vector3(0, 0, ((i + 0.5f) / n - 0.5f) * size.Z), size.X / 2);
        }
        foreach (var f in _players())
            if (IsInstanceValid(f) && f.IsInsideTree() && !f.Aboard && f.Global.Body == BodyId.Earth)
            {
                if (FootPlayer.RideOfHost(f) is { IsVehicle: true } ride) Whole(f.GlobalTransform, ride.ParkedBox.Size); else Add(f.GlobalPosition, 0.4f);
            }
        if (_othersIn-- <= 0)
        {
            _othersIn = 10;
            _others.Clear();
            if (Vehicles.VehicleManager.Instance is { } manager)
                foreach (var n in manager.GetChildren())
                    if (n is Vehicles.VehicleBody { OnRails: false, InHold: false } v && !v.Name.ToString().StartsWith(AirTraffic.StairsPrefix, StringComparison.Ordinal) && Near(In(v.GlobalPosition, out _), LooksM + 100)) _others.Add(v);
        }
        foreach (var v in _others)
            if (IsInstanceValid(v) && !v.IsQueuedForDeletion()) Whole(v.GlobalTransform, v.Ride.ParkedBox.Size);
        foreach (var c in p.Field.Craft.Values)
        {
            if (!c.Track.Any || c.Track.StoodSince(now) != null) continue;
            var a = c.Track.At(now);
            if (a.H > 1 || a.Speed < 0.2f || !Near(new Vector2(a.X, a.Y), LooksM + 150)) continue;
            // the way it goes in the next seconds, as wide as its wings
            var type = c.Dress.Type;
            for (int k = 0; k <= 8; k += 2) p.Hurdles.Add(new RampHurdle(new Vector2(a.X + a.Vx * k, a.Y + a.Vy * k), type.Span / 2 + 2, Wide: true));
        }
        // buses go before the ramp's, and of those the first
        p.Mine.Clear();
        p.Mine.AddRange(p.Hurdles);
        if (p.Buses is { } buses)
            for (int i = 0; i < buses.Count; i++)
                if (buses[i] is { Drives: true } b && new Vector2(b.At.Origin.X, -b.At.Origin.Z) is var at && Near(at, LooksM)) Behind(p.Hurdles, new RampPose(at, 0), b.At.Basis, RampKit.Of(b.Kind));
        if (p.Airside?.View is { } services)
            for (int i = 0; i < services.Count; i++)
                if (services[i] is { Drives: true } b && new Vector2(b.At.Origin.X, -b.At.Origin.Z) is var at && Near(at, LooksM)) Behind(p.Hurdles, new RampPose(at, 0), b.At.Basis, RampKit.Of(b.Kind));
        foreach (var s in p.Stands)
        {
            if (s.Live is not { } live) continue;
            int mine = p.Hurdles.Count;
            for (int i = 0; i < s.Vehicles.Length; i++)
            {
                var v = s.Vehicles[i];
                s.Stops[i] = false;
                if (v.User == s) v.Blocked = false;
                if (i == live.Tug || s.Nearest > LooksM && !Near(v.Pose.At, LooksM)) continue;
                var car = live.Turn.Cars[i];
                double t = live.At(i);
                // about to set out it looks as well
                var leg = car.LegAt(t + 0.6);
                if (leg == null || t >= leg.To || t < leg.From - 0.6) continue;
                var (along, speed) = leg.Way.After((float)Math.Max(0, t - leg.From));
                _local.Clear();
                for (int k = 0; k < mine; k++) { var h = p.Hurdles[k]; if (h.At.DistanceSquaredTo(v.Pose.At) < 60 * 60) _local.Add(h with { At = Into(s.Wheels, new RampPose(h.At, 0)).At }); }
                s.Stops[i] = RampPace.Blocked(leg.Way, along, speed, RampKit.Of(v.Kind), _local);
                if (v.User == s) v.Blocked = s.Stops[i];
            }
            for (int i = 0; i < s.Vehicles.Length; i++)
                if (s.Vehicles[i] is { There: true, Still: false } v && v.User == s && Near(v.Pose.At, LooksM)) Behind(p.Hurdles, v.Pose, new Basis(Vector3.Up, -v.Pose.Heading), RampKit.Of(v.Kind));
        }
    }

    private readonly List<RampHurdle> _local = [];

    /// <summary>A vehicle on the move as others see it: round places along it.</summary>
    private static void Behind(List<RampHurdle> to, in RampPose at, in Basis basis, RampSize z)
    {
        var ahead = new Vector2(-basis.Z.X, basis.Z.Z);
        for (float d = -z.Tail + z.Width / 2; d <= z.Front; d += 2.5f) to.Add(new RampHurdle(at.At + ahead * d, z.Width / 2));
    }

    // ---- to bump into ---------------------------------------------------------------------------------------

    public override void _PhysicsProcess(double delta)
    {
        if (_away || _places.Count == 0 || AirTraffic.Instance is not { } air) return;
        long t0 = air.Begin();
        foreach (var p in _places)
        {
            if (p.Bridges == null || p.Laid.Origin < 0) continue;
            p.Here.Clear();
            // whoever this copy moves: its own player, the bots it runs
            foreach (var f in _players())
                if (IsInstanceValid(f) && f.IsInsideTree() && f.IsMultiplayerAuthority() && f.Global.Body == BodyId.Earth) { var q = p.Back * f.GlobalPosition; p.Here.Add(new Vector2(q.X, -q.Z)); }
            foreach (var v in p.All)
            {
                // (not before it is put down: it has no place yet)
                bool touch = v.There && v.At.Basis.X != Vector3.Zero && Touches(p, v.Pose.At, TouchM);
                if (!touch) { if (v.Solid != null) Soft(v); continue; }
                if (v.Solid == null) (v.Solid, v.SolidAt) = (Solid(p, v.Kind), -1);
                if (v.SolidAt == v.Moves) continue;
                v.SolidAt = v.Moves;
                v.Solid[0].GlobalTransform = p.At * v.At;
                var size = RampKit.Of(v.Kind);
                for (int i = 0; i < size.Carts; i++)
                {
                    var cart = v.Leg != null && v.User is { Live: not null } s ? On(s.Wheels, RampCar.Cart(size, v.Leg, Into(s.Wheels, v.Pose), v.S, i)) : v.Pose.Move(-size.CartAt(i));
                    v.Solid[i + 1].GlobalTransform = p.At * RampView.Lay(cart, size.CartLength / 2, p.High);
                }
            }
            if (p.Airside is { View: not null } airside) Touch(p, airside);
            for (int i = 0; i < (p.Buses?.Count ?? 0); i++)
            {
                var (kind, at, _) = p.Buses![i];
                var host = p.Rides?.Bus(i);
                // (solid before one may walk into it, and until long after: its deck stands in for this body)
                if (!Touches(p, new Vector2(at.Origin.X, -at.Origin.Z), p.BusSolid[i] == null ? BusTouchM : BusTouchM + 12))
                {
                    p.BusSolid[i]?.QueueFree();
                    p.BusSolid[i] = null;
                    if (host != null) host.Hull = null;
                    continue;
                }
                var body = p.BusSolid[i] ??= Solid(p, kind)[0];
                body.GlobalTransform = p.At * at;
                if (host != null) host.Hull = body;
            }
        }
        air.Took("the ramp's bodies", t0);
        air.Cost(ref _physicsMs, t0);
    }

    private static bool Touches(Place p, Vector2 at, float within)
    {
        foreach (var h in p.Here) if (h.DistanceSquaredTo(at) < within * within) return true;
        return false;
    }

    private static void Soft(Vehicle v)
    {
        if (v.Solid == null) return;
        foreach (var b in v.Solid) b.QueueFree();
        v.Solid = null;
    }

    /// <summary>A vehicle's body and one for each of its carts.</summary>
    private static AnimatableBody3D[] Solid(Place p, RampVehicle kind)
    {
        var z = RampKit.Of(kind);
        AnimatableBody3D Box(Vector3 size, float back)
        {
            var b = new AnimatableBody3D { Name = kind.ToString(), SyncToPhysics = false };
            b.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size }, Position = new Vector3(0, size.Y / 2 + 0.15f, back) });
            p.Root.AddChild(b);
            return b;
        }
        var all = new AnimatableBody3D[1 + z.Carts];
        all[0] = Box(new Vector3(z.Width, z.Height - 0.15f, z.Length), (z.Rear - z.Front) / 2);
        for (int i = 0; i < z.Carts; i++) all[i + 1] = Box(new Vector3(z.CartWidth, 1.2f, z.CartLength - 0.2f), 0);
        return all;
    }
}
