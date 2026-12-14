using Godot;
using UnitSport.Bots;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Vehicles;

namespace UnitSport.World.Steamers;

/// <summary>
/// The timetabled CGN steamers (#379), run by the server (offline: by the game, its own server). Each boat line of
/// <c>transit_lines.json</c> (<see cref="TransitMode.Boat"/>) gets the steamers its timetable needs
/// (<see cref="SteamerRoster"/>; <c>--steamers-per-line N</c> for more).
///
/// <para>
/// <b>On paper while nobody is near</b>: a dedicated server only loads the ground (and the lake's water) round players and
/// bots, so a steamer nobody is within <see cref="Materialise"/> m of is only its timetable. When a player comes that near and
/// the water there has loaded, the real ship is put on the lake where the timetable has it (along its route, or at its
/// landing), a bot captain at the helm (#837: a server-run player, <see cref="CaptainBrain"/>), and it sails: the captain's
/// <see cref="FootPlayer.RideControls"/> are a <see cref="SteamerPilot"/> stepping the telegraph and turning the wheel. It
/// replicates as any driven steamer. Once nobody has been within <see cref="Release"/> m for <see cref="ReleaseAfter"/> s
/// and nobody is aboard, the ship and its captain go and it is on paper again.
/// </para>
/// <para>
/// <b>Timing</b> (as the buses): it waits at a landing until the timetable's departure, at least <see cref="SteamerRoster.MinDwell"/>
/// s when late; out of its service day (the sky's hour) it stays at its terminus. Its lateness at each landing is logged
/// (<c>[steamers] ... late</c>).
/// </para>
/// </summary>
public partial class SteamerService : Node
{
    public const string NodeName = "Steamers";
    /// <summary>A player this near puts a steamer on the water; it goes when nobody has been within <see cref="Release"/> for <see cref="ReleaseAfter"/> s.</summary>
    public const float Materialise = 1500f, Release = 2200f;
    public const double ReleaseAfter = 60;
    /// <summary>The keel under the still level (<see cref="SteamerBerth.FloatDraught"/>).</summary>
    private const float Draught = SteamerBerth.FloatDraught;

    public static SteamerService? Instance { get; private set; }

    private readonly IWorldGround _ground;
    private readonly List<Vessel> _vessels = new();
    private double _nextReview;

    public IReadOnlyList<Vessel> Vessels => _vessels;

    /// <summary>A steamer came alongside a landing: which, the landing's name, seconds late (checks).</summary>
    public event Action<Vessel, string, double>? Arrived;

    /// <summary>A check watching every steamer: each counts as having a player near it (it stays on the water).</summary>
    public static bool WatchAll { get; set; }

    public SteamerService(IWorldGround ground)
    {
        Name = NodeName;
        _ground = ground;
    }

    private bool Decides => Net.NetworkManager.DedicatedServer || Multiplayer.MultiplayerPeer is null or OfflineMultiplayerPeer;

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    public override void _Ready()
    {
        if (!Decides) { SetPhysicsProcess(false); return; }
        List<TransitLine> lines;
        // --steamer-lines FILE: a transit file of its own (a check's, beside read-only tiles)
        try { lines = (CmdArgs.Value("--steamer-lines") is { } file
                ? TransitLineFile.FromJson(File.ReadAllText(file)).Lines
                : TransitLineFile.Load(TerrainPaths.FindChunkDir())).Where(l => l.Mode == TransitMode.Boat && l.Trips.Count > 0).ToList(); }
        catch (Exception e) when (e is IOException or InvalidDataException or System.Text.Json.JsonException)
        {
            GD.Print($"[steamers] no boat lines: {e.Message}");
            lines = [];
        }
        int extra = PerLineArg();
        foreach (var line in lines)
        {
            int needed = SteamerRoster.VesselsNeeded(line);
            int count = Math.Max(needed, extra);
            bool perTrip = needed > 1;
            for (int k = 0; k < count; k++) _vessels.Add(new Vessel(this, line, k, count, perTrip));
            GD.Print($"[steamers] {line.Id} ({line.Name}): {count} steamer{(count == 1 ? "" : "s")} (the timetable needs {needed}), every {line.PeriodS / 60} min, "
                + $"service {Clock(line.ServiceFromS)}-{Clock(line.ServiceToS)}");
        }
    }

    /// <summary><c>--steamers-per-line N</c>: at least N steamers a line (checks: two on one line), 1-4.</summary>
    private static int PerLineArg() => Math.Clamp(CmdArgs.Int("--steamers-per-line") ?? 0, 0, 4);

    /// <summary>A boat line's name on the boarding contract's records (#2105), how every peer finds its line: number and name.</summary>
    public static string ServiceName(TransitLine line) => $"{line.Number} {line.Name}";

    /// <summary>The timetable's clock: the simulation clock, as the buses (#2064).</summary>
    public static double Now => Net.ClockSync.SimNow;

    /// <summary>The sky's time of day (s past midnight): opens and closes service.</summary>
    public static double SkySeconds => WorldClock.CurrentHour * 3600.0;

    public override void _PhysicsProcess(double delta)
    {
        double now = Now;
        if (now < _nextReview) return;
        _nextReview = now + 1.0;
        foreach (var v in _vessels) v.Review(now);
    }

    internal WorldOrigin? Origin => _ground.Origin;

    internal bool Wet(Vector3 world) => _ground.TryGetWater(world, out _, out _);

    internal static IEnumerable<FootPlayer> Humans() => BotDirector.Instance?.Humans() ?? [];

    private static string Clock(int s)
    {
        s = (s % 86400 + 86400) % 86400;
        return $"{s / 3600:00}:{s / 60 % 60:00}";
    }

    /// <summary>
    /// One steamer of a line: on paper (<see cref="Captain"/> null) or sailing with its captain. Its run, its next landing and
    /// whether it is alongside are kept either way.
    /// </summary>
    public sealed class Vessel
    {
        public readonly TransitLine Line;
        public readonly int Index;
        private readonly SteamerService _service;
        private readonly int _count;
        private readonly bool _perTrip;
        private readonly List<TransitTrip> _round;
        private readonly GlobalPos[][] _routes;
        private SteamerPilot? _pilot;
        private int _pilotPattern = -1;
        private double _lastNear, _nextLog, _onWaterAt;
        /// <summary>The ship as it was put on the water (a second take, <see cref="Review"/>), and whether that was tried.</summary>
        private VehicleState? _boarding;
        private bool _retried, _backPulse;
        private double _backUntil;
        /// <summary>Since when its telegraph has stood ahead (NaN: not ahead): the paddles take <see cref="SteamerPilot.Lag"/> to bite.</summary>
        private double _aheadSince = double.NaN;
        /// <summary>Its record with the boarding contract (#2105) while it sails: doors, dwell, riders, seats.</summary>
        private TransitService.Vehicle? _transit;
        /// <summary>The contract's line: every pattern's landings in order, one after another (a shuttle's out and back).</summary>
        private readonly ServiceLine _service2105;
        private readonly int[] _stopBase;

        public Bot? Captain { get; private set; }
        public SteamerRoster.Run Run { get; private set; }
        /// <summary>The landing it is sailing to or lies at (index in the run's pattern).</summary>
        public int Stop { get; private set; }
        public bool Alongside { get; private set; }
        public double AlongsideSince { get; private set; }
        /// <summary>Seconds late at its last landing (negative: early).</summary>
        public double Late { get; private set; }
        /// <summary>The farthest it has been off its route (m), and the physics steps it spent aground (checks).</summary>
        public float MaxOff { get; private set; }
        public int AgroundSteps { get; private set; }
        /// <summary>Stopped short under way (pushing ahead, not moving) since, on the timetable's clock; NaN when moving. The check shoots it.</summary>
        public double StuckSince { get; private set; } = double.NaN;
        public int Stucks { get; private set; }
        /// <summary>Times it backed off astern, held fast away from a landing (the check shoots the first).</summary>
        public int HeldFast { get; private set; }

        public TransitTrip Trip => _round[Run.Trip];
        public TransitPattern Pattern => Line.Patterns[Trip.Pattern];
        public string Label => $"{Line.Id} #{Index + 1}";

        public Vessel(SteamerService service, TransitLine line, int index, int count, bool perTrip)
        {
            _service = service;
            Line = line;
            Index = index;
            _count = count;
            _perTrip = perTrip;
            _round = SteamerRoster.Round(line);
            _routes = line.Patterns.Select(p => p.Route.Select(r => GlobalPos.FromEcef(r.Pos)).ToArray()).ToArray();
            Run = SteamerRoster.At(line, _round, index, count, perTrip, Now);
            _stopBase = new int[line.Patterns.Count];
            var stops = new List<ServiceStop>();
            for (int p = 0; p < line.Patterns.Count; p++)
            {
                _stopBase[p] = stops.Count;
                foreach (var st in line.Patterns[p].Stops) stops.Add(new ServiceStop(st.Name, GlobalPos.FromEcef(st.Pos)));
            }
            _service2105 = new ServiceLine(TransitKind.Steamer, ServiceName(line), stops.ToArray());
            Stop = 0;
            Alongside = true;
        }

        /// <summary>The ship, or null on paper.</summary>
        public Steamer? Ship => Captain?.Body.Vehicle as Steamer;

        /// <summary>Where the timetable has it now (keel), and its heading along the route.</summary>
        public (GlobalPos Keel, GlobalPos Ahead) Scheduled(double now)
        {
            double since = now - Run.Start;
            double d = since < 0 ? Pattern.Stops[0].DistanceM : TransitSchedule.ScheduledDistance(Pattern, Trip, since);
            var (pos, fwd) = Pattern.PointAt(d);
            var ahead = new EcefPos(pos.X + fwd.X * 30, pos.Y + fwd.Y * 30, pos.Z + fwd.Z * 30);
            return (GlobalPos.FromEcef(Down(pos, Draught)), GlobalPos.FromEcef(ahead));
        }

        private static EcefPos Down(EcefPos p, double m)
        {
            double len = Math.Sqrt(p.X * p.X + p.Y * p.Y + p.Z * p.Z);
            return new EcefPos(p.X - p.X / len * m, p.Y - p.Y / len * m, p.Z - p.Z / len * m);
        }

        /// <summary>Once a second: on paper, the timetable moves it on and a player near puts it on the water; sailing, nobody near takes it off.</summary>
        public void Review(double now)
        {
            if (_service.Origin is not { } origin) return;
            if (Captain == null)
            {
                // on paper: the timetable's run and landing
                Run = SteamerRoster.At(Line, _round, Index, _count, _perTrip, now);
                double since = now - Run.Start;
                Stop = Math.Min(TransitSchedule.NextStop(Trip, since), Pattern.Stops.Count - 1);
                Alongside = since < 0 || since >= Trip.ArriveS[Stop] && since <= Trip.DepartS[Stop];
                var (keel, _) = Scheduled(now);
                var world = origin.ToWorld(keel);
                if (Near(world, Materialise) && _service.Wet(world)) PutOnWater(now, origin);
                return;
            }
            var ship = Ship;
            // the captain takes the helm over a few frames: give it 10 s before calling it gone
            if (ship == null || !IsInstanceValid(Captain.Body))
            {
                // a body spawned under a name just freed (the last captain's) can miss its first take: once more
                if (IsInstanceValid(Captain.Body) && Captain.Body.Vehicle == null && _boarding is { } st && now - _onWaterAt > 1 && !_retried)
                {
                    _retried = true;
                    Captain.Body.TakeVehicle(st, 0);
                    GD.Print($"[steamers] {Label}: its captain took nothing, taking the ship again");
                    return;
                }
                if (now - _onWaterAt < 10) return;
                TakeOff(IsInstanceValid(Captain.Body)
                    ? $"its captain holds {Captain.Body.Vehicle?.GetType().Name ?? "nothing"}, not a steamer"
                    : "its captain is gone");
                return;
            }
            var at = ship.State.Position;
            if (Near(at, Release)) _lastNear = now;
            else if (now - _lastNear > ReleaseAfter && !Boarded()) TakeOff("nobody near");
        }

        private static bool Near(Vector3 world, float range)
        {
            foreach (var h in Humans())
                if (h.GlobalPosition.DistanceSquaredTo(world) < range * range) return true;
            return WatchAll;
        }

        /// <summary>Anybody walking its decks (they are aboard the captain's ride: <see cref="FootPlayer.DeckOn"/> names the captain's body).</summary>
        public bool Boarded()
        {
            if (Captain == null) return false;
            if (_transit is { Boarded: true }) return true;
            // a driven steamer's riders name its host's body (the contract's DeckKey, #2105)
            string key = Captain.Body.Name;
            foreach (var h in Humans()) if (h.DeckOn == key || h.RidingWith == Captain.Id) return true;
            return false;
        }

        private void PutOnWater(double now, WorldOrigin origin)
        {
            if (BotDirector.Instance is not { } bots || VehicleManager.Instance == null) return;
            var (keel, ahead) = Scheduled(now);
            var world = origin.ToWorld(keel);
            var dir = origin.ToWorld(ahead) - world;
            float yaw = Mathf.Atan2(-dir.X, -dir.Z);   // Godot: yaw 0 faces -Z
            var state = new VehicleState(RideKind.Steamer, keel, yaw, Vector3.Zero, Rideable.Create(RideKind.Steamer)!.MaxHealth,
                EngineOn: true, Wrecked: false, Throttle: 0f, SpawnedAt: VehicleState.Now, DoorsOpen: Alongside ? (byte)3 : (byte)0) with { Name = $"steamer_{Line.Id}_{Index}" };
            var profile = BotProfile.For(Index + 379, Index, BotDifficulty.Normal) with { Name = "Captain" };
            if (bots.Add(keel, yaw, profile) is not { } bot) return;
            bot.Brain = new CaptainBrain(this);
            bot.Body.TakeVehicle(state, 0);
            _boarding = state;
            _retried = false;
            bot.Body.RideControls = () => Helm(bot, (float)bot.Body.GetPhysicsProcessDeltaTime());
            Captain = bot;
            _onWaterAt = now;
            _pilot = null;
            _pilotPattern = -1;
            _located = false;
            // the boarding contract (#2105): the service has its gangways, dwell, riders and seats from here
            _transit = TransitService.Instance?.Register(TransitService.Hosted(bot.Body), _service2105);
            if (_transit != null && Alongside) _transit.Arrived(GlobalStop, Departure(now));
            _lastNear = now;
            if (!Alongside) AlongsideSince = double.NaN;
            else AlongsideSince = now;
            GD.Print($"[steamers] {Label} on the water at {Pattern.Stops[Math.Min(Stop, Pattern.Stops.Count - 1)].Name}'s leg, run of {Clock((int)(Run.Start % 86400))}, "
                + $"{(Alongside ? "alongside" : "under way")}, captain {bot.Body.Name}");
        }

        private void TakeOff(string why)
        {
            if (Captain is { } c)
            {
                TransitService.Instance?.Unregister(c.Body.Name);
                BotDirector.Instance?.Remove(c.Id);
            }
            _transit = null;
            Captain = null;
            _pilot = null;
            GD.Print($"[steamers] {Label} off the water ({why}): on paper again");
        }

        private SteamerPilot Pilot()
        {
            if (_pilot != null && _pilotPattern == Trip.Pattern) return _pilot;
            var anchor = _routes[Trip.Pattern][0];
            _anchor = anchor;
            _pilot = new SteamerPilot(_routes[Trip.Pattern].Select(p => Flat(anchor, p)).ToList());
            _pilotPattern = Trip.Pattern;
            return _pilot;
        }

        private GlobalPos _anchor;
        private bool _located;

        /// <summary>The landing's index in the contract's line.</summary>
        private int GlobalStop => _stopBase[Trip.Pattern] + Math.Min(Stop, Pattern.Stops.Count - 1);

        /// <summary>When it leaves its landing: the timetable's departure, at least the shortest stay from now (the run's end: the next run's).</summary>
        private double Departure(double now) => Math.Max(Stop < Pattern.Stops.Count - 1 ? Run.DepartAt(Trip, Stop) : now + SteamerRoster.MinDwell, now + SteamerRoster.MinDwell);

        /// <summary>A place in the plan view of the route's anchor: (east, north) metres.</summary>
        private static Vector2 Flat(GlobalPos anchor, GlobalPos p)
        {
            var (e, n, _) = anchor.OffsetTo(p);
            return new Vector2((float)e, (float)n);
        }

        /// <summary>The route's point <paramref name="d"/> m along the run's pattern and its direction there, in this peer's world (at the still level).</summary>
        private (Vector3 At, Vector3 Dir) OnRoute(WorldOrigin origin, double d)
        {
            var (p, _) = Pattern.PointAt(d);
            var (q, _) = Pattern.PointAt(Math.Min(d + 10, Pattern.LengthM));
            var (r, _) = Pattern.PointAt(Math.Max(0, d - 10));
            var at = origin.ToWorld(GlobalPos.FromEcef(p));
            var dir = origin.ToWorld(GlobalPos.FromEcef(q)) - origin.ToWorld(GlobalPos.FromEcef(r));
            dir.Y = 0;
            return (at, dir.LengthSquared() > 1e-6f ? dir.Normalized() : Vector3.Forward);
        }

        /// <summary>The thrusters' push at most (m/s²) and their turn at most (rad/s²): far less than the mooring's.</summary>
        private const float ThrustPull = 0.3f, ThrustTwist = 0.1f;

        /// <summary>
        /// The docking assist (#379): in the last <see cref="AssistFrom"/> m to a landing, under 3 m/s, where the rudder has
        /// little water past it, bow and stern thrusters (CGN's restored steamers have them) push the hull back onto the route's
        /// line and turn it along the route; once alongside, it is moored at its berth (<see cref="BoatDynamics.Moor"/>). On the
        /// ship's own state, before the model steps it: the authority's, every peer sees the result.
        /// </summary>
        private void Assist(Steamer ship, WorldOrigin origin, float progress, float toGo, float speed, float dt)
        {
            const float rate = 0.3f;
            ref var b = ref ship.State;
            if (Alongside)
            {
                var stop = Pattern.Stops[Math.Min(Stop, Pattern.Stops.Count - 1)];
                var (_, dir) = OnRoute(origin, stop.DistanceM);
                float yaw = Mathf.Atan2(-dir.X, -dir.Z);
                // bow along the berth, as the route brings it in (#377's landings are planned so); the route ends off a pier, clear of
                // its head (BoatRoute.Berth.Lane), and the lines pull it in sideways onto the berth itself (the stop's place)
                var berth = origin.ToWorld(GlobalPos.FromEcef(stop.Pos));
                BoatDynamics.Moor(ref b, berth with { Y = b.Position.Y }, yaw, dt);
                return;
            }
            if (toGo > AssistFrom || Mathf.Abs(speed) > ApproachSpeed + 0.5f) return;
            var (at, along) = OnRoute(origin, progress);
            var off = new Vector3(b.Position.X - at.X, 0, b.Position.Z - at.Z);
            off -= along * off.Dot(along);                       // across the route only
            var flat = new Vector3(b.Velocity.X, 0, b.Velocity.Z);
            var across = flat - along * flat.Dot(along);
            b.Velocity += (-rate * rate * off - 2f * rate * across).LimitLength(ThrustPull) * dt;
            float want = Mathf.Atan2(-along.X, -along.Z);
            float turn = Mathf.AngleDifference(b.Yaw(want), want);
            b.Spin += new Vector3(0f, Mathf.Clamp(rate * rate * turn - 2f * rate * b.Spin.Y, -ThrustTwist, ThrustTwist) * dt, 0f);
        }

        /// <summary>The docking assist works over this last stretch to a landing (m).</summary>
        public const float AssistFrom = 600f;

        /// <summary>The speed it comes in at over <see cref="AssistFrom"/> (m/s): SLOW AHEAD's.</summary>
        public const float ApproachSpeed = 3.0f;

        /// <summary>The captain's controls (the body calls them every physics step).</summary>
        private RideInput Helm(Bot bot, float dt)
        {
            double now = Now;
            if (bot.Body.Vehicle is not Steamer ship || _service.Origin is not { } origin) return default;
            if (_pilotPattern != Trip.Pattern) _located = false;
            var pilot = Pilot();
            var pos = ship.State.Position;
            var fwd = ship.State.Attitude * Vector3.Forward;
            var here = Flat(_anchor, origin.ToGlobal(pos));
            var ahead = Flat(_anchor, origin.ToGlobal(pos + new Vector3(fwd.X, 0, fwd.Z).Normalized() * 10f));
            float heading = Mathf.Atan2(ahead.X - here.X, ahead.Y - here.Y);
            float speed = new Vector2(ship.State.Velocity.X, ship.State.Velocity.Z).Length();
            if (ship.State.Velocity.Dot(fwd) < 0) speed = -speed;
            if (!_located)
            {
                // put on the water mid-route: where along it the timetable had it
                double since = now - Run.Start;
                double d = since < 0 ? Pattern.Stops[0].DistanceM : TransitSchedule.ScheduledDistance(Pattern, Trip, since);
                pilot.Locate(here, (float)d);
                _located = true;
            }
            if (now >= _nextLog)
            {
                _nextLog = now + 20;
                GD.Print($"[steamers] {Label}: {pilot.Progress:F0} of {pilot.Length:F0} m to {Pattern.Stops[Math.Min(Stop, Pattern.Stops.Count - 1)].Name} "
                    + $"({Pattern.Stops[Math.Min(Stop, Pattern.Stops.Count - 1)].DistanceM:F0}), {pilot.Offset:F1} m off, {speed:F1} m/s, {Telegraph.Name(ship.Order)}, "
                    + $"{(Alongside ? "alongside" : "under way")}{(_transit is { } tv ? $", doors {tv.Dwell.State}" : "")}");
            }

            var stops = Pattern.Stops;
            int last = stops.Count - 1;
            if (Alongside)
            {
                // wait for the departure (late: the shortest stay); out of service it stays at its first landing
                double depart = Stop < last ? Run.DepartAt(Trip, Stop) : double.PositiveInfinity;
                bool may = now >= depart && now - AlongsideSince >= SteamerRoster.MinDwell
                    && (Stop > 0 || SteamerRoster.InService(Line, SkySeconds))
                    && (_transit == null || _transit.MayLeave);
                if (Stop == last)
                {
                    // the run is over: the next run from here
                    var next = SteamerRoster.At(Line, _round, Index, _count, _perTrip, now + 1);
                    if (next != Run)
                    {
                        Run = next;
                        Stop = 0;
                        _pilot = null;
                        // the next run's first landing is this one: a new dwell to its departure
                        _transit?.Arrived(GlobalStop, Departure(now));
                    }
                }
                else if (may)
                {
                    Alongside = false;
                    Stop++;
                    if (_transit != null) _transit.Departing(GlobalStop);
                    else ship.DoorsOpen = 0;
                }
                var hold = pilot.Step(here, heading, speed, ship.Order, (float)stops[Math.Min(Stop, last)].DistanceM, dt);
                Assist(ship, origin, pilot.Progress, 0f, speed, dt);
                return Alongside ? new RideInput(hold.Ahead, hold.Astern, hold.Steer * 0.3f, false) : new RideInput(hold.Ahead, hold.Astern, hold.Steer, false);
            }
            // late at its last landing: flat out to catch up (the buses' pace to the limit, #2064)
            // the last stretch to a landing slow, on the thrusters (the run in turns tighter than the ship can at speed)
            float approach = (float)stops[Stop].DistanceM - pilot.Progress;
            float cruise = approach < AssistFrom ? ApproachSpeed : Late > 60 ? SteamerPilot.FullSpeed : SteamerPilot.Cruise;
            var h = pilot.Step(here, heading, speed, ship.Order, (float)stops[Stop].DistanceM, dt, cruise);
            // held fast away from its landing (its bow on a pier, the bed): back off astern a while, then on again
            if (now < _backUntil)
            {
                _backPulse = !_backPulse;
                h = h with { Ahead = 0f, Astern = ship.Order > -2 && _backPulse ? 1f : 0f, Steer = 0f, Alongside = false };
            }
            else if (!double.IsNaN(StuckSince) && now - StuckSince > 15 && (float)stops[Stop].DistanceM - pilot.Progress >= 60)
            {
                _backUntil = now + 20;
                StuckSince = double.NaN;
                HeldFast++;
                GD.Print($"[steamers] {Label} held fast {(float)stops[Stop].DistanceM - pilot.Progress:F0} m short of {stops[Stop].Name}, "
                    + $"{Mathf.Abs(pilot.Offset):F1} m off its route: backing off astern");
            }
            float off = Mathf.Abs(pilot.Offset);
            if (off > MaxOff + 5f) GD.Print($"[steamers] {Label} {off:F0} m off its route at {pilot.Progress:F0} m ({speed:F1} m/s, toward {stops[Stop].Name})");
            MaxOff = Mathf.Max(MaxOff, off);
            if (ship.State.Grounded) AgroundSteps++;
            float toGo = (float)stops[Stop].DistanceM - pilot.Progress;
            Assist(ship, origin, pilot.Progress, toGo, speed, dt);
            // stopped dead short of the landing with the paddles turning ahead: held by something (the bed, a pier); not while the
            // paddles are still taking up an order from rest (put on the water stopped, it counted as held fast before they bit)
            if (ship.Order <= 0) _aheadSince = double.NaN;
            else if (double.IsNaN(_aheadSince)) _aheadSince = now;
            if (Mathf.Abs(speed) < 0.15f && ship.Order > 0 && now - _aheadSince > SteamerPilot.Lag + 5 && toGo > SteamerPilot.Berthed)
            {
                if (double.IsNaN(StuckSince)) StuckSince = now;
                else if (now - StuckSince > 20 && Stucks == 0 || now - StuckSince > 20 && (int)((now - StuckSince) / 60) > Stucks - 1)
                {
                    Stucks++;
                    var t0 = pilot.PointAt(pilot.Progress);
                    var t1 = pilot.PointAt(pilot.Progress + 10f);
                    float routeHeading = Mathf.RadToDeg(Mathf.Atan2(t1.X - t0.X, t1.Y - t0.Y));
                    GD.Print($"[steamers] {Label} stuck {toGo:F0} m short of {stops[Stop].Name}: heading {Mathf.RadToDeg(heading):F0} vs the route's {routeHeading:F0}, "
                        + $"aground {ship.State.Grounded}, {off:F1} m off its route, "
                        + $"{Telegraph.Name(ship.Order)} for {now - StuckSince:F0} s{(toGo < 60 ? ": taken as alongside" : "")}");
                    if (toGo < 60) h = h with { Alongside = true };
                }
            }
            else StuckSince = double.NaN;
            if (h.Alongside)
            {
                Alongside = true;
                AlongsideSince = now;
                Late = now - Run.ArriveAt(Trip, Stop);
                StuckSince = double.NaN;
                if (_transit != null)
                {
                    _transit.Arrived(GlobalStop, Departure(now));
                    _transit.SetDelay(Late);
                }
                else ship.DoorsOpen = 3;
                GD.Print($"[steamers] {Label} alongside {stops[Stop].Name}: {Late:F0} s {(Late >= 0 ? "late" : "early")}");
                _service.Arrived?.Invoke(this, stops[Stop].Name, Late);
            }
            return new RideInput(h.Ahead, h.Astern, h.Steer, false);
        }
    }
}

/// <summary>
/// A steamer's captain (#379): a server-run player (#837) who stays at the helm. Its sailing is in its ride controls
/// (<see cref="SteamerPilot"/>); the brain itself has nothing to decide.
/// </summary>
public sealed class CaptainBrain(SteamerService.Vessel vessel) : IBotBrain
{
    public double Think(Bot bot, double now) => 2.0;

    public string Status => $"captain of {vessel.Label}";
}
