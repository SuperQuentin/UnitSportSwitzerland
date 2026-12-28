using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Airports.Airfield;
using UnitSport.Airports.Bridges;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Terminal;
using UnitSport.Airports.Traffic;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Terrain;
using UnitSport.Terrain.Format.Airports;
using UnitSport.Ui.Bubbles;

namespace UnitSport.Airports.Ramp;

/// <summary>
/// Driving on an airport's field without right (#3264), at <c>World/ApronSecurity</c> on the server and every client: the server sees who does it, players and bots, and
/// drives the airport's security car to them and out before them (<see cref="SecurityCar"/>); those near see it and hear what is said. Offline this copy does both.
/// The rules are <see cref="SecurityRules"/>. See <c>docs/notes/world/airport-guards.md</c>.
/// </summary>
public partial class ApronSecurity : Node3D
{
    public const string NodeName = "ApronSecurity";
    /// <summary>Told and drawn so near, m; a car standing in its place is told so often, s.</summary>
    private const double ToldM = 4500, SeenM = 1400;
    private const double LookSeconds = 0.5, SendSeconds = 0.1, StandsSeconds = 2;

    public static ApronSecurity? Instance { get; private set; }

    private AirTraffic _air = null!;
    private IWorldGround _ground = null!;
    private Func<IEnumerable<FootPlayer>> _players = () => [];
    private bool _server;
    private static readonly bool Headless = DisplayServer.GetName() == "headless";

    public static ApronSecurity Create(Node world, AirTraffic air, IWorldGround ground, Func<IEnumerable<FootPlayer>> players, bool server)
    {
        var node = new ApronSecurity { Name = NodeName, _air = air, _ground = ground, _players = players, _server = server };
        world.AddChild(node);
        return node;
    }

    private bool Decides => _server || Multiplayer.MultiplayerPeer is null or OfflineMultiplayerPeer;

    public override void _EnterTree() => Instance = this;
    public override void _ExitTree() { if (Instance == this) Instance = null; }

    // ---- who decides -----------------------------------------------------------------------------------

    /// <summary>An airport with its car.</summary>
    private sealed class Post
    {
        public required AirTraffic.Field Field;
        public required AirportSite Site;
        public required AirfieldPlan Plan;
        public required SecurityCar Car;
        /// <summary>Its roads with the day's rows on them, made when somebody is first seen, and let go again.</summary>
        public Task<ServiceRoads>? Roads;
        public double RoadsUsed;
        /// <summary>The ways are found one after the other.</summary>
        public Task Work = Task.CompletedTask;
        public readonly Queue<Action> Found = new();
        public Watch? For;
        public double Sent;
    }

    /// <summary>Somebody who drives at an airport.</summary>
    private sealed class Watch
    {
        public required FootPlayer Player;
        public Post? Post;
        public RampPose At;
        public float Speed;
        public DriveReason Reason;
        public bool Belongs;
        /// <summary>Where they were when they last were not on its field.</summary>
        public Vector2? CameIn;
        public double Noticed, Paved = double.NegativeInfinity, QuietUntil, Radioed = double.NaN;
    }

    private readonly Dictionary<string, Post> _posts = new(StringComparer.Ordinal);
    private readonly Dictionary<FootPlayer, Watch> _watched = [];
    private readonly List<FootPlayer> _left = [];
    /// <summary>Who has been told off where, how often, and when last: by name, for they may come back in another car.</summary>
    private readonly Dictionary<(string Name, string Code), (int Times, double Last)> _had = [];
    private double _look, _step;

    private static readonly Dictionary<RideKind, bool> s_drives = [];
    /// <summary>Whether it is driven or ridden on the ground: pilots belong on an airfield.</summary>
    private static bool Drives(RideKind kind) => kind != RideKind.OnFoot && (s_drives.TryGetValue(kind, out bool d) ? d : s_drives[kind] = Rideable.Create(kind) is { } r and not Flyer);
    private static bool Belongs(RideKind kind) => kind == HeavyCatalog.FireEngine || kind == HeavyCatalog.PloughLorry || kind == HeavyCatalog.FollowMeCar || kind == HeavyCatalog.BaggageTractor;

    private static bool InMatch(FootPlayer p) => FootPlayer.NetId(p.Name) is { } peer ? Adventure.AdventureService.Instance?.InMatch?.Invoke(peer) == true : Permissions.InMatch;

    private static (double X, double Y) On(AirTraffic.Field f, GlobalPos at) { var (x, _, z) = f.Frame.ToLocal(at.Ecef); return (x, -z); }

    private void Look(WorldOrigin origin)
    {
        double now = GameClock.Now;
        _left.Clear();
        foreach (var p in _watched.Keys) if (!IsInstanceValid(p)) _left.Add(p);
        foreach (var p in _left) _watched.Remove(p);
        foreach (var f in _air.Fields)
        {
            if (f.Host is not { Awake: true } h || _posts.TryGetValue(f.Code, out var had) && had.Field == f || AirRamp.Instance?.SecurityPost(f.Code) is not { } at) continue;
            var site = h.Site.Map.Site;
            Post post = null!;
            var car = new SecurityCar(at) { Ask = (what, from) => Find(post, what, from), Says = l => Say(post, post.For, l) };
            _posts[f.Code] = post = new Post { Field = f, Site = site, Plan = AirfieldPlan.Of(site), Car = car };
        }
        foreach (var p in _players())
        {
            if (!IsInstanceValid(p) || !p.IsInsideTree() || p.Npc) continue;
            var w = _watched.GetValueOrDefault(p);
            if (!Drives(p.Ride) || p.Aboard || p.Global.Body != BodyId.Earth || InMatch(p))
            {
                if (w != null) (w.Reason, w.Noticed, w.Radioed, w.Post) = (DriveReason.None, 0, double.NaN, null);
                continue;
            }
            Post? here = null;
            foreach (var post in _posts.Values) if (post.Field.Host is { Awake: true } && p.Global.HorizontalDistanceTo(post.Field.At) < 5000) { here = post; break; }
            if (here == null) { if (w != null) _watched.Remove(p); continue; }
            if (w == null) _watched[p] = w = new Watch { Player = p };
            var (x, y) = On(here.Field, p.Global);
            var at = new Vector2((float)x, (float)y);
            var ahead = Plane(here.Field, origin).Basis.Inverse() * -p.GlobalBasis.Z;
            w.Speed = w.Post == here ? w.At.At.DistanceTo(at) / (float)LookSeconds : 0;
            w.At = new RampPose(at, PlanMath.Atan2(ahead.X, -ahead.Z));
            w.Post = here;
            w.Belongs = Belongs(p.Ride);
            if (!AirCall.OnField(here.Site, new SitePoint(x, y))) (w.CameIn, w.Reason, w.Noticed) = (at, DriveReason.None, 0);
            else See(here, w, now);
            if (w.Reason == DriveReason.None)
            {
                if (!double.IsNaN(w.Radioed) && here.For != w) Say(here, w, SecurityLine.TowerOff);
                (w.Noticed, w.Radioed) = (0, double.NaN);
                continue;
            }
            if (here.For == w || now < w.QuietUntil) continue;
            bool known = Times(w) > 0;
            bool night = !AirfieldSky.Daylight(here.Field);
            if (!SecurityRules.Seen(here.Site, here.Plan, at, night)) { w.Noticed = 0; continue; }
            if ((w.Noticed += LookSeconds) < (known ? SecurityRules.NoticeAgain : SecurityRules.NoticeSeconds)) continue;
            // who drives for the airport has its radio on
            if (w.Belongs && double.IsNaN(w.Radioed)) { w.Radioed = now; Say(here, w, SecurityLine.Tower); }
            if (w.Belongs && now - w.Radioed < 25) continue;
            if (here.For != null || here.Car.Out && here.Car.Act != SecurityAct.Leaves) continue;
            here.For = w;
            GD.Print(FormattableString.Invariant($"[security] {here.Field.Code}: to {p.Name}, {w.Reason}, at {at.X:0},{at.Y:0}, {Times(w)} times before"));
            here.Car.Send(known);
        }
        foreach (var post in _posts.Values)
            if (post.Roads != null && !post.Car.Out && now - post.RoadsUsed > 900) post.Roads = null;
    }

    /// <summary>Whether they do anything wrong there now.</summary>
    private void See(Post post, Watch w, double now)
    {
        // under it in a tunnel, or over it
        if (_ground.TryGetHeight(w.Player.GlobalPosition, out float g) && w.Player.GlobalPosition.Y - g is < -2.5f or > 6) { w.Reason = DriveReason.None; return; }
        if (RoadsOf(post, now) is not { } roads) return;
        // (what is paved is never written again: no waiting for a way that is being looked for)
        bool paved = roads.Paved(w.At.At, ServiceReach.Runway);
        bool runway = SecurityRules.RunwayAt(post.Site, w.At.At) != null;
        bool called = AirCalls.Instance?.Of(post.Field.Code).Calls.Exists(c => c.Open && c.Kind is AirCallKind.Crash or AirCallKind.Trouble) == true;
        var reason = SecurityRules.Reason(paved || runway, runway, w.Belongs, called);
        if (reason != DriveReason.None) (w.Paved, w.Reason) = (now, reason);
        // over a strip of grass between two taxiways they are still there; in an airport vehicle a runway's edge is enough
        else if (w.Belongs || now - w.Paved > SecurityRules.OffFor) w.Reason = DriveReason.None;
    }

    private int Times(Watch w) => w.Post is { } p && _had.TryGetValue((w.Player.Name, p.Field.Code), out var had) && GameClock.Now - had.Last < SecurityRules.Remembers ? had.Times : 0;

    private ServiceRoads? RoadsOf(Post post, double now)
    {
        post.RoadsUsed = now;
        if (post.Roads == null)
        {
            var (site, home, make, at) = (post.Site, post.Car.Post, AirportFlights.Maker(post.Field.Code), AirTraffic.Clock);
            string code = post.Field.Code;
            post.Roads = Task.Run(() =>
            {
                var from = System.Diagnostics.Stopwatch.StartNew();
                var bridges = SiteBridges.Of(site);
                List<Flight> flights = make == null ? [] : make().Between(AirTraffic.At(at).AddHours(-30), AirTraffic.At(at).AddHours(30));
                var pool = RampPool.Of(new ServiceRoads(site), flights, RampPool.DayOf(at), s => AirRamp.Gives(bridges, s), bridges.Standing(), new ApronBuses(new ServiceRoads(site), bridges.BusDoors));
                var own = RampSlot.BoxAt(RampVehicle.SecurityCar, home);
                var roads = new ServiceRoads(site);
                roads.Block([.. pool.Boxes.Where(b => !b.Touches(own, 0))]);
                GD.Print(FormattableString.Invariant($"[security] {code}: its roads in {from.Elapsed.TotalSeconds:0.0} s"));
                return roads;
            });
            post.Roads.ContinueWith(t => GD.PushError($"[security] {code}: {t.Exception?.GetBaseException()}"), TaskContinuationOptions.OnlyOnFaulted);
        }
        return post.Roads.IsCompletedSuccessfully ? post.Roads.Result : null;
    }

    /// <summary>A way for the car, on a worker.</summary>
    private void Find(Post post, SecurityWay what, RampPose from)
    {
        var (them, came, home) = (post.For?.At ?? from, post.For?.CameIn, post.Car.Post);
        // where they will be when it gets there, a little
        if (what == SecurityWay.ToThem && post.For is { Speed: > 2 } w) them = them.Move(MathF.Min(60, w.Speed * 3));
        RoadsOf(post, GameClock.Now);
        var roads = post.Roads!;
        post.Work = post.Work.ContinueWith(_ =>
        {
            RampWay? way = null;
            try
            {
                var r = roads.Result;
                lock (r) way = what switch { SecurityWay.ToThem => SecurityRules.Beside(r, from, them), SecurityWay.Out => SecurityRules.Out(r, from, came, home), _ => SecurityRules.Home(r, from, home) };
            }
            catch (Exception e) { GD.PushError($"[security] {post.Field.Code}, a way: {e.GetBaseException()}"); }
            lock (post.Found) post.Found.Enqueue(() => post.Car.Take(what, way));
        }, TaskScheduler.Default);
    }

    private void Step(double dt, WorldOrigin origin)
    {
        double now = GameClock.Now;
        foreach (var post in _posts.Values)
        {
            while (true)
            {
                Action? next;
                lock (post.Found) if (!post.Found.TryDequeue(out next)) break;
                next();
            }
            var (car, was) = (post.Car, post.Car.Act);
            if (car.Out)
            {
                SecurityTarget? them = post.For is { } w && IsInstanceValid(w.Player) && w.Post == post ? new SecurityTarget(w.At, w.Speed, w.Reason) : null;
                car.Step(dt, them, Held(post));
            }
            if (car.Act != was) GD.Print(FormattableString.Invariant($"[security] {post.Field.Code}: {was} -> {car.Act} at {car.Pose.At.X:0},{car.Pose.At.Y:0}{(car.GaveUp ? ", unheeded" : "")}"));
            // it goes home: they are quiet of it for a while
            if (post.For is { } done && car.Act is SecurityAct.Leaves or SecurityAct.Home)
            {
                if (IsInstanceValid(done.Player))
                {
                    int times = Times(done);
                    if (car.Spoke) _had[(done.Player.Name, post.Field.Code)] = (times + 1, now);
                    done.QuietUntil = now + (car.GaveUp ? times > 0 ? SecurityRules.QuietAgain : SecurityRules.QuietGivenUp : SecurityRules.Quiet);
                    (done.Noticed, done.Radioed) = (0, double.NaN);
                }
                post.For = null;
            }
            if (now - post.Sent < (car.Out ? SendSeconds * 0.9 : StandsSeconds) && car.Act == was) continue;
            post.Sent = now;
            if (!_server) { Moved(post.Field.Code, car.Pose.At, car.Pose.Heading, car.V, car.Bend, (byte)car.Act); continue; }
            foreach (long peer in Near(post)) RpcId(peer, MethodName.Moved, post.Field.Code, car.Pose.At, car.Pose.Heading, car.V, car.Bend, (byte)car.Act);
        }
    }

    /// <summary>What the car waits for: somebody right before it, an aircraft that taxies by, and before a runway one that lands or starts.</summary>
    private bool Held(Post post)
    {
        var car = post.Car;
        var (nose, far) = (car.Pose.Move(6).At, car.Pose.Move(10 + car.V * 1.6f).At);
        foreach (var w in _watched.Values)
            if (w.Post == post && w.At.At is var q && (q.DistanceTo(nose) < 4.5f || car.V > 3 && q.DistanceTo(far) < 4.5f)) return true;
        foreach (var p in _players())
            if (IsInstanceValid(p) && p.Ride == RideKind.OnFoot && !p.Aboard && p.Global.Body == BodyId.Earth && p.Global.HorizontalDistanceTo(post.Field.At) < 5000 && On(post.Field, p.Global) is var (x, y)
                && (new Vector2((float)x, (float)y) is var at) && (at.DistanceTo(nose) < 3.5f || car.V > 3 && at.DistanceTo(far) < 3.5f)) return true;
        bool enters = SecurityRules.RunwayAt(post.Site, car.Pose.At) == null && (SecurityRules.RunwayAt(post.Site, car.Pose.Move(22).At) ?? SecurityRules.RunwayAt(post.Site, far)) is { } r;
        double now = AirTraffic.Clock;
        foreach (var c in post.Field.Craft.Values)
        {
            if (!c.Track.Any) continue;
            var s = c.Track.At(now);
            var at = new Vector2(s.X, s.Y);
            if (s.H < 1 && s.Speed is > 0.4f and < 20)
            {
                float reach = (float)c.Frame.Span / 2 + 6;
                if (at.DistanceTo(nose) < reach || at.DistanceTo(far) < reach) return true;
            }
            if (!enters || s.H > 300 || s.Speed < 20) continue;
            // over or on the runway, or coming in to one
            foreach (var run in post.Site.Runways)
            {
                var (a, b) = (new Vector2((float)run.A.At.X, (float)run.A.At.Y), new Vector2((float)run.B.At.X, (float)run.B.At.Y));
                var u = (b - a).Normalized();
                if (MathF.Abs((at - a).Cross(u)) < 150 && (at - a).Dot(u) is var along && along > -4500 && along < a.DistanceTo(b) + 4500) return true;
            }
        }
        return false;
    }

    private IEnumerable<long> Near(Post post)
    {
        foreach (var p in _players())
            if (IsInstanceValid(p) && !p.Bot && !p.Npc && p.Global.Body == BodyId.Earth && p.Global.HorizontalDistanceTo(post.Field.At) < ToldM && Peer(p) is > 1 and var peer) yield return peer;
    }

    private long Peer(FootPlayer p) => FootPlayer.NetId(p.Name) is { } id && id <= int.MaxValue && Multiplayer.GetPeers().Contains((int)id) ? id : 0;

    private void Say(Post post, Watch? to, SecurityLine line)
    {
        if (to == null || !IsInstanceValid(to.Player)) return;
        GD.Print($"[security] {post.Field.Code} to {to.Player.Name}: {line}");
        if (!_server) { Spoke(post.Field.Code, (byte)line, true); return; }
        long them = Peer(to.Player);
        foreach (long peer in Near(post)) if (peer == them || !SecurityRules.ByRadio(line)) RpcId(peer, MethodName.Spoke, post.Field.Code, (byte)line, peer == them);
    }

    /// <summary>For whoever drives a bot, on the server: where the car is that leads it out now; null: nobody does.</summary>
    public Vector3? Leads(FootPlayer who)
    {
        foreach (var post in _posts.Values)
            if (post.For?.Player == who && post.Car.Act is SecurityAct.Tells or SecurityAct.Leads) return _air.OnField(post.Field, post.Car.Pose.At.X, post.Car.Pose.At.Y);
        return null;
    }

    // ---- everybody there -------------------------------------------------------------------------------

    private sealed class Seen
    {
        public required AirTraffic.Field Field;
        public RampRig? Rig;
        public AnimatableBody3D? Solid;
        public RampPose At, To;
        public float V, Bend, Rolled;
        public SecurityAct Act;
        public double Heard;
        public int Epoch = -1;
        public bool Still;
    }

    private readonly Dictionary<string, Seen> _seen = new(StringComparer.Ordinal);
    /// <summary>For the checks: the last thing said to this player, and where the cars one sees are.</summary>
    public SecurityLine? LastTold { get; private set; }
    public int Told { get; private set; }
    public IEnumerable<(string Code, Vector2 At, SecurityAct Act, Node3D? Rig)> Cars => _seen.Select(s => (s.Key, s.Value.At.At, s.Value.Act, (Node3D?)s.Value.Rig));

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.UnreliableOrdered)]
    private void Moved(string code, Vector2 at, float heading, float v, float bend, byte act)
    {
        if (!at.IsFinite() || !float.IsFinite(heading) || !float.IsFinite(v) || !float.IsFinite(bend) || act > (byte)SecurityAct.Leaves) return;
        if (!_seen.TryGetValue(code, out var s))
        {
            AirTraffic.Field? field = null;
            foreach (var f in _air.Fields) if (f.Code == code) field = f;
            if (field == null) return;
            _seen[code] = s = new Seen { Field = field, At = new RampPose(at, heading) };
        }
        (s.To, s.V, s.Bend, s.Act, s.Heard) = (new RampPose(at, heading), v, bend, (SecurityAct)act, GameClock.Now);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Spoke(string code, byte line, bool you)
    {
        var l = (SecurityLine)line;
        string text = SecurityRules.Say(l);
        bool radio = SecurityRules.ByRadio(l);
        if (!radio && _seen.TryGetValue(code, out var s) && IsInstanceValid(s.Rig)) ChatBubbles.Instance?.SaidByNpc($"security{code}", s.Rig!, 2.4f, text);
        if (!you) return;
        (LastTold, Told) = (l, Told + 1);
        ItemController.Instance?.Toast(radio ? $"Tower: {text}" : $"Security: {text}");
    }

    private static Transform3D Plane(AirTraffic.Field f, WorldOrigin origin) { var at = origin.ToWorld(f.At); return new Transform3D(new Basis(origin.WorldTurn(at, Quaternion.Identity)), at); }

    public override void _PhysicsProcess(double delta)
    {
        if (!Decides || _ground.Origin is not { } origin) return;
        if ((_look -= delta) <= 0) { _look = LookSeconds; Look(origin); }
        if (_posts.Count > 0 && (_step += delta) >= 0.05) { Step(_step, origin); _step = 0; }
    }

    public override void _Process(double delta)
    {
        if (_server || _seen.Count == 0 || _ground.Origin is not { } origin) return;
        double now = GameClock.Now;
        var eye = GetViewport()?.GetCamera3D() is { } camera ? camera.GlobalPosition : (Vector3?)null;
        string? gone = null;
        foreach (var (code, s) in _seen)
        {
            if (now - s.Heard > 8) { gone = code; continue; }
            // a tenth of a second behind what was told last: smooth between two
            float near = 1 - MathF.Exp(-9 * (float)delta);
            var to = new RampPose(s.To.At + s.To.Ahead * MathF.Min(3, s.V * (float)Math.Min(0.15, now - s.Heard)), s.To.Heading);
            float off = s.At.At.DistanceTo(to.At);
            bool still = s.V == 0 && off < 0.01f && MathF.Abs(RampPose.Wrap(to.Heading - s.At.Heading)) < 0.002f;
            var had = s.At.At;
            s.At = off > 15 ? to : new RampPose(s.At.At.Lerp(to.At, near), RampPose.Wrap(s.At.Heading + RampPose.Wrap(to.Heading - s.At.Heading) * near));
            if (off <= 15) s.Rolled += (s.At.At - had).Dot(s.At.Ahead);
            Draw(s, origin, eye, now, still);
        }
        if (gone != null) { _seen[gone].Rig?.QueueFree(); _seen[gone].Solid?.QueueFree(); _seen.Remove(gone); }
    }

    private void Draw(Seen s, WorldOrigin origin, Vector3? eye, double now, bool still)
    {
        if (s.Rig == null)
        {
            // (its meshes are shared with nobody and small: made once, at its first sight)
            s.Rig = Headless ? RampRig.Bare(RampVehicle.SecurityCar) : RampRig.Create(RampVehicle.SecurityCar);
            AddChild(s.Rig);
            s.Rig.TopLevel = true;
        }
        s.Rig.Flash(s.Act is not SecurityAct.Home, now);
        if (still && s.Still && s.Epoch == origin.Epoch && Engine.GetProcessFrames() % 30 != 0) return;
        (s.Still, s.Epoch) = (still, origin.Epoch);
        var plane = Plane(s.Field, origin);
        var there = plane * new Vector3(s.At.At.X, 0, -s.At.At.Y);
        bool seen = _ground.TryGetHeight(there, out float y) && (eye == null || eye.Value.DistanceTo(there) < SeenM);
        if (s.Rig.Visible != seen) s.Rig.Visible = seen;
        if (!seen) { s.Solid?.QueueFree(); s.Solid = null; return; }
        there.Y = y;
        var front = plane * new Vector3(s.At.Move(3).At.X, 0, -s.At.Move(3).At.Y);
        float pitch = _ground.TryGetHeight(front, out float fy) ? MathF.Atan2(fy - y, 3) : 0;
        s.Rig.GlobalTransform = new Transform3D(plane.Basis * new Basis(Vector3.Up, -s.At.Heading) * new Basis(Vector3.Right, pitch), there);
        if (!Headless) s.Rig.Show(new RampShow(s.Rolled, s.Bend, 0, 0, false, false, 0), now);
        // solid only near one: it stops for whoever is before it
        if (eye == null || eye.Value.DistanceTo(there) > 45) { s.Solid?.QueueFree(); s.Solid = null; return; }
        if (s.Solid == null)
        {
            var z = RampKit.Of(RampVehicle.SecurityCar);
            s.Solid = new AnimatableBody3D { Name = "SecuritySolid", SyncToPhysics = false, TopLevel = true };
            s.Solid.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(z.Width, 1.6f, z.Length) }, Position = new Vector3(0, 0.95f, (z.Rear - z.Front) / 2) });
            AddChild(s.Solid);
        }
        s.Solid.GlobalTransform = s.Rig.GlobalTransform;
    }
}
