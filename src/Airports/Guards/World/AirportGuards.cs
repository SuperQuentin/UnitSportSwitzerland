using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Passenger;
using UnitSport.Airports.People;
using UnitSport.Airports.Terminal;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Ui.Bubbles;

namespace UnitSport.Airports.Guards;

/// <summary>
/// The airports' guards (#2935), at <c>World/AirportGuards</c> on the server and on every client: the server decides when one comes
/// and walks it (<see cref="Guard"/>), those at that terminal see it; offline this copy does both. A guard is a figure without a
/// body: it is in nobody's way. The rules are <see cref="GuardRules"/>. See <c>docs/notes/world/airport-guards.md</c>.
/// </summary>
public partial class AirportGuards : Node
{
    public const string NodeName = "AirportGuards";
    private const double LookSeconds = 0.5, StepSeconds = 0.1;
    private const int Most = 6;

    public static AirportGuards? Instance { get; private set; }

    private sealed class Watch
    {
        public required FootPlayer Player;
        public PassengerPlaces.Spot Spot;
        public GuardReason Reason;
        /// <summary>Came in an aircraft of their own: theirs until they are out of the airport again.</summary>
        public bool Crew;
        public double Noticed, QuietUntil;
        public Task<TerminalWalk>? Walk;
        public Task<List<Vector3>>? Way;
        public Guard? Guard;
        public int Id;
        public TerminalPlace? Terminal;
        public TerminalPlan? Plan;
    }

    private bool _server, _alone;
    private Func<IEnumerable<FootPlayer>> _players = () => [];
    private readonly Dictionary<FootPlayer, Watch> _watched = [];
    private readonly List<FootPlayer> _left = [];
    private double _look, _step;
    private int _ids;

    public static AirportGuards Create(Node world, bool server, bool alone, Func<IEnumerable<FootPlayer>> players)
    {
        var node = new AirportGuards { Name = NodeName, _server = server, _alone = alone, _players = players };
        world.AddChild(node);
        return node;
    }

    public override void _EnterTree() => Instance = this;
    public override void _ExitTree() { if (Instance == this) Instance = null; }

    public override void _Process(double delta)
    {
        if (_server || _alone)
        {
            if ((_look -= delta) <= 0) { _look = LookSeconds; Look(); }
            if ((_step += delta) >= StepSeconds) { Walk(_step); _step = 0; }
        }
        if (!_server) Draw(delta);
    }

    // ---- the server ------------------------------------------------------------------------------------------------------------

    private static readonly HashSet<ItemId> s_drawn = [.. Weapons.All.Select(w => w.Id), ItemId.Sword, ItemId.FlareGun];

    private void Look()
    {
        double now = GameClock.Now;
        _left.Clear();
        foreach (var p in _watched.Keys) if (!IsInstanceValid(p)) _left.Add(p);
        foreach (var p in _left) _watched.Remove(p);
        foreach (var p in _players())
        {
            // (bots walk about an airport to make it live: nobody minds them)
            if (!IsInstanceValid(p) || p.Bot || p.Npc) continue;
            if (!_watched.TryGetValue(p, out var w)) _watched[p] = w = new Watch { Player = p };
            var at = w.Spot = PassengerPlaces.Of(p);
            // (what is replicated: a server's copy of a player has no vehicle and is never knocked out, #3226)
            if (Flies(p.Ride)) w.Crew = true;
            else if (at.Place is PassengerPlace.Landside or PassengerPlace.Away) w.Crew = false;
            w.Reason = ReasonOf(p, at, w.Crew);
            if (w.Guard != null) continue;
            if (w.Reason == GuardReason.None || now < w.QuietUntil || p.Ride != RideKind.OnFoot || at is not { Terminal: { } t, Plan: { } plan }) { w.Noticed = 0; w.Way = null; continue; }
            w.Walk = w.Plan == plan && w.Walk != null ? w.Walk : Task.Run(() => AirportTerminals.WalkOf(plan));
            (w.Terminal, w.Plan) = (t, plan);
            if (!w.Walk.IsCompletedSuccessfully) continue;
            var walk = w.Walk.Result;
            bool outside = at.Place == PassengerPlace.Apron;
            if (w.Way == null)
            {
                if (!GuardRules.Seen(plan, walk, EyesOf(t, plan), at.Level, at.At, outside)) { w.Noticed = 0; continue; }
                if ((w.Noticed += LookSeconds) < GuardRules.NoticeSeconds || _watched.Values.Count(o => o.Guard != null) >= Most) continue;
                var to = PassengerPlaces.Local(t, plan, p.Global);
                w.Way = Task.Run(() => GuardRules.Coming(plan, walk, at.Level, to, outside));
                continue;
            }
            if (!w.Way.IsCompleted) continue;
            var way = w.Way.IsCompletedSuccessfully ? w.Way.Result : [];
            w.Way = null;
            if (way.Count < 2) { w.QuietUntil = now + GuardRules.QuietGivenUp; continue; }
            w.Id = ++_ids;
            GD.Print($"[guards] one comes to {p.Name}: {w.Reason}, {GuardRules.Length(way):F0} m of way");
            w.Guard = new Guard(w.Reason, way) { Ask = o => AskWay(w, o), Says = l => Say(w, l) };
        }
    }

    private static readonly Dictionary<RideKind, bool> s_flies = [];
    private static bool Flies(RideKind kind) =>
        s_flies.TryGetValue(kind, out bool flies) ? flies : s_flies[kind] = kind != RideKind.OnFoot && Rideable.Create(kind) is Flyer;

    private readonly Dictionary<TerminalPlan, (double Until, TerminalAnchor[] Eyes)> _eyes = [];
    /// <summary>Who is at their place is asked this often, seconds; and so long before and after now a flight can have staff there, hours.</summary>
    private const double EyesSeconds = 30, HoursBack = 3, HoursOn = 5;

    /// <summary>The staff at their places in a terminal now.</summary>
    private TerminalAnchor[] EyesOf(TerminalPlace t, TerminalPlan plan)
    {
        double now = GameClock.Now;
        if (_eyes.TryGetValue(plan, out var had) && now < had.Until) return had.Eyes;
        List<CrowdFlight>? flights = null;
        var at = AirportFlights.Now;
        if (AirportFlights.Book(t.Site.Code) is { } book)
            flights = [.. book.Between(at.AddHours(-HoursBack), at.AddHours(HoursOn)).Select(f => CrowdFlight.Of(f, plan, at)).OfType<CrowdFlight>()];
        TerminalAnchor[] eyes = [.. GuardRules.Eyes(plan, flights)];
        if (_eyes.Count > 8) _eyes.Clear();
        _eyes[plan] = (now + EyesSeconds, eyes);
        return eyes;
    }

    private static GuardReason ReasonOf(FootPlayer p, in PassengerPlaces.Spot at, bool crew)
    {
        if (at.Plan is not { } plan || p.KnockedOut || p.Down != 0) return GuardReason.None;
        if (FootPlayer.NetId(p.Name) is { } peer ? Adventure.AdventureService.Instance?.InMatch?.Invoke(peer) == true : Permissions.InMatch) return GuardReason.None;
        var r = AirPassengers.Instance?.RecordOf(p);
        return GuardRules.Reason(new GuardSubject(at.Place, at.Place == PassengerPlace.Apron || plan.Outline.Contains(at.At), s_drawn.Contains((ItemId)p.HeldItemId),
            Pass: r is { HasPass: true } or { Step: >= PassengerStep.Flying }, Boarded: r is { Step: >= PassengerStep.Boarded }, crew));
    }

    private void AskWay(Watch w, bool toTheStreet)
    {
        if (w.Walk is not { IsCompletedSuccessfully: true } walk || w.Plan is not { } plan || w.Terminal is not { } t || w.Guard is not { } g) return;
        var to = PassengerPlaces.Local(t, plan, w.Player.Global);
        bool apron = w.Spot.Place == PassengerPlace.Apron;
        var from = g.At;
        w.Way = Task.Run(() =>
        {
            int level = AirportTerminals.LevelAt(plan, from.Y);
            bool outside = !plan.Outline.Contains(new Vector2(from.X, from.Z));
            if (toTheStreet) return GuardRules.Out(plan, walk.Result, level, from, outside);
            // on the same side of the walls: from here; else round again by the way a guard comes
            if (outside && apron) return [from, to];
            if (outside || apron) return [];
            var way = walk.Result.From(level, new Vector2(from.X, from.Z), staff: true).Path(AirportTerminals.LevelAt(plan, to.Y), new Vector2(to.X, to.Z));
            return way.Select(q => AirportTerminals.At3(plan, q.Level, q.At)).ToList();
        });
    }

    private void Walk(double dt)
    {
        foreach (var w in _watched.Values)
        {
            if (w.Guard is not { } g || w.Terminal is not { } t || w.Plan is not { } plan || !IsInstanceValid(w.Player)) continue;
            if (w.Way is { IsCompleted: true } way)
            {
                w.Way = null; 
                var found = way.IsCompletedSuccessfully ? way.Result : [];
                GD.Print($"[guards] {(g.Act == GuardAct.Comes ? "the way to" : "the way out for")} {w.Player.Name}: {GuardRules.Length(found):F0} m, from {g.At}, them at {PassengerPlaces.Local(t, plan, w.Player.Global)}");
                g.Take(found);
            }
            // (who has gone to another terminal is gone)
            g.Step(dt, w.Spot.Terminal == t ? w.Reason : GuardReason.None, PassengerPlaces.Local(t, plan, w.Player.Global));
            if (g.Act == GuardAct.Gone)
            {
                GD.Print($"[guards] the one with {w.Player.Name} is gone{(g.GaveUp ? ", giving up" : "")}");
                (w.Guard, w.Way, w.Noticed) = (null, null, 0);
                w.QuietUntil = GameClock.Now + (g.GaveUp ? GuardRules.QuietGivenUp : g.Spoke ? GuardRules.Quiet : GuardRules.QuietUnsaid);
                continue;
            }
            if (!_server) { Moved(w.Id, t.Key, g.At, g.Yaw, g.Speed); continue; }
            foreach (var o in _watched.Values)
                if (o.Spot.Terminal == t && Peer(o.Player) is > 1 and var peer) RpcId(peer, MethodName.Moved, w.Id, t.Key, g.At, g.Yaw, g.Speed);
        }
    }

    private long Peer(FootPlayer p) => IsInstanceValid(p) && FootPlayer.NetId(p.Name) is { } id && id <= int.MaxValue && Multiplayer.GetPeers().Contains((int)id) ? id : 0;

    private void Say(Watch w, GuardLine line)
    {
        GD.Print($"[guards] to {w.Player.Name}: {line}");
        if (!_server) { Spoke(w.Id, (byte)line, true); return; }
        foreach (var o in _watched.Values)
            if (o.Spot.Terminal == w.Terminal && Peer(o.Player) is > 1 and var peer) RpcId(peer, MethodName.Spoke, w.Id, (byte)line, o == w);
    }

    // ---- everybody there --------------------------------------------------------------------------------------------------------

    /// <summary>A guard not heard of for so long is gone, seconds.</summary>
    private const double Forgotten = 1.5;

    private sealed class Seen
    {
        public required SkinnedFigure Figure;
        public required TerminalBuilding Building;
        public Vector3 At, To;
        public float Yaw, ToYaw, Speed, Phase;
        public double Heard;
    }

    private readonly Dictionary<int, Seen> _seen = [];
    private readonly List<int> _over = [];
    private readonly Vector3[] _joints = new Vector3[TerminalPoser.Joints];
    /// <summary>The security uniform, and the two who wear it (<c>CrowdLooks</c>).</summary>
    private const int Look0 = CrowdLooks.Travellers + CrowdLooks.UniformBuilds;

    /// <summary>For the checks: where the guards one sees stand in the world, and the last line said to this player.</summary>
    public IEnumerable<Vector3> Standing => _seen.Values.Where(s => IsInstanceValid(s.Figure)).Select(s => s.Figure.GlobalPosition);
    public GuardLine? LastTold { get; private set; }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered)]
    private void Moved(int id, string terminal, Vector3 at, float yaw, float speed)
    {
        if (!_seen.TryGetValue(id, out var s))
        {
            if (AirportTerminals.Instance?.Standing.GetValueOrDefault(terminal) is not { } building) return;
            var figure = new SkinnedFigure { Name = $"Guard{id}", MaterialOverride = HumanMeshBuilder.FigureMaterial() };
            building.AddChild(figure);
            _seen[id] = s = new Seen { Figure = figure, Building = building, At = at, Yaw = yaw };
        }
        (s.To, s.ToYaw, s.Speed, s.Heard) = (at, yaw, speed, GameClock.Now);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Spoke(int id, byte line, bool you)
    {
        string text = GuardRules.Say((GuardLine)line);
        if (_seen.TryGetValue(id, out var s) && IsInstanceValid(s.Figure)) ChatBubbles.Instance?.SaidByNpc($"guard{id}", s.Figure, 1.95f, text);
        if (!you) return;
        LastTold = (GuardLine)line;
        ItemController.Instance?.Toast($"Security: {text}");
    }

    private void Draw(double delta)
    {
        if (_seen.Count == 0) return;
        double now = GameClock.Now;
        _over.Clear();
        foreach (var (id, s) in _seen)
        {
            if (!IsInstanceValid(s.Figure) || !IsInstanceValid(s.Building) || now - s.Heard > Forgotten) { _over.Add(id); continue; }
            // a word behind the last one told: smooth between two
            float near = 1 - MathF.Exp(-10 * (float)delta);
            s.At = s.At.DistanceTo(s.To) > 6 ? s.To : s.At.Lerp(s.To, near);
            s.Yaw += Mathf.Wrap(s.ToYaw - s.Yaw, -MathF.PI, MathF.PI) * near;
            var pose = new CrowdPose { At = s.At, Yaw = s.Yaw, Speed = s.Speed, Act = s.Speed > 0.05f ? CrowdAct.Walk : CrowdAct.Queue };
            if (s.Speed > 0.05f) { s.Phase += (float)delta * HumanMeshBuilder.Cadence(s.Speed) / 2; s.Phase -= MathF.Floor(s.Phase); }
            int look = Look0 + id % CrowdLooks.UniformBuilds;
            s.Figure.Show(CrowdLooks.Skin(look, GripId.None));
            TerminalPoser.Pose(s.Figure, pose, s.Phase, id * 37, now, 0, _joints);
            s.Figure.Transform = new Transform3D(new Basis(Vector3.Up, s.Yaw + MathF.PI).Scaled(Vector3.One * CrowdLooks.Person(look).Scale), s.At);
        }
        foreach (int id in _over)
        {
            if (IsInstanceValid(_seen[id].Figure)) _seen[id].Figure.QueueFree();
            _seen.Remove(id);
        }
    }
}
