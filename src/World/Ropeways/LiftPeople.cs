using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Airports.People;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Terrain;
using UnitSport.World.Snow;

namespace UnitSport.World.Ropeways;

/// <summary>
/// The people of the lifts near the camera (#3383, R8): who <see cref="LiftPeopleCrowd"/> says waits there, and an attendant at each end. Every
/// peer works them out alone, nothing is sent. The nearest few are skinned figures, the others still meshes in batches. Skiers where the game has a
/// snowed slope at the station, walkers elsewhere, nobody at a drag lift without snow. They step aside for a player and stop nobody.
/// Nobody appears or goes where the camera would see it (<see cref="Hidden"/>).
/// </summary>
public partial class LiftPeople : Node3D
{
    /// <summary>Nobody further from the camera than this, m; and within these a figure with bones, and until when it stays one.</summary>
    private const float SeenM = 110f, FigureM = 22f, FigureDropM = 26f;
    /// <summary>As near as this nobody appears or goes in view, m.</summary>
    private const float PopM = 55f;
    /// <summary>From one height of the ground under a queue to the next, m, and how far out from its middle the outer ones are.</summary>
    private const float HeightStep = 0.75f;
    private const float AsideM = 0.75f;

    private sealed class Station
    {
        public required LiftStationPlan Plan;
        public required LiftPeopleCrowd Crowd;
        public Transform3D Frame;
        /// <summary>Whether a snowed slope comes to it; null until the slopes round it are loaded.</summary>
        public bool? Snow;
        /// <summary>The ground along the queue and the way in, three across, and the terrain it was read from.</summary>
        public float[] Heights = [];
        public float Ground = float.NaN;
        public LiftSpot? Post;
        public float PostY;
    }

    private sealed class Actor
    {
        public int Look;
        public bool Skis, Staff, Drawn, Here;
        public Vector3 At, Aside;
        public float Yaw, Gone, Speed, Scale, Far;
        public SkinnedFigure? Figure;
    }

    private readonly RopewayService _service;
    private readonly IWorldGround _ground;
    private readonly Dictionary<LiftStationPlan, Station> _stations = new();
    private readonly List<LiftStationPlan> _gone = new();
    private readonly HashSet<LiftStationPlan> _want = new();
    private readonly Dictionary<ulong, Actor> _actors = new();
    private readonly List<ulong> _left = new();
    private readonly List<LiftPerson> _people = new();
    private readonly List<Actor> _near = new();
    private readonly Stack<SkinnedFigure> _spare = new();
    private readonly CrowdBatch?[] _stills = new CrowdBatch?[LiftPeopleLooks.Count * LiftPeopleLooks.Poses];
    private readonly CrowdBatch?[] _skis = new CrowdBatch?[SkiGearMeshes.Colours], _poles = new CrowdBatch?[SkiGearMeshes.Colours];
    private readonly Vector3[] _joints = new Vector3[Interiors.Patrons.PatronPoser.Standing.Length];
    private Material? _look;
    private double _sincePoll = 1;
    private int _figures;
    private static readonly Comparison<Actor> ByDistance = (a, b) => a.Far.CompareTo(b.Far);

    /// <summary>For the checks: how many are drawn, how many of them with bones, and this node's last step, ms.</summary>
    public int People { get; private set; }
    public int Skinned => _figures;
    public double StepMs { get; private set; }

    /// <summary>For the pictures: how far behind the front of a queue its last person waits, m; 0 for an empty one.</summary>
    public float LastIn(LiftStationPlan plan)
    {
        float last = 0;
        if (plan.Queue is not { } q || !_stations.TryGetValue(plan, out var s)) return last;
        s.Crowd.Queue(new LiftHours(RopewayService.CourseOf(plan.Line), RopewayService.Sim, WorldClock.CurrentHour, WorldClock.DayFactor / 3600), _people);
        foreach (var p in _people)
            if (p.Act == LiftAct.Wait) last = MathF.Max(last, (q.Head.Right - p.Spot.Right) * q.Head.FaceRight + (q.Head.Up - p.Spot.Up) * q.Head.FaceUp);
        return last;
    }

    public LiftPeople(RopewayService service, IWorldGround ground)
    {
        Name = "LiftPeople";
        (_service, _ground) = (service, ground);
    }

    public LiftPeople() : this(null!, null!) { }

    /// <summary><c>--liftpeople</c>: a check without the traffic, which switches the street's people off, has the lifts' all the same.</summary>
    private static readonly bool Asked = CmdArgs.Has("--liftpeople");

    /// <summary>The most drawn and the most with bones, by the quality chosen; none with the street's people switched off.</summary>
    private static (int People, int Figures) Most() => GameSettings.Current.TrafficWalkers == 0 && !Asked ? (0, 0) : GameSettings.Current.EffectiveDetail switch
    {
        DetailPreset.VeryLow => (16, 4), DetailPreset.Low => (30, 6), DetailPreset.Medium => (45, 9), _ => (80, 12),
    };

    public override void _Process(double delta)
    {
        if (_ground.Origin is not { } origin || GetViewport()?.GetCamera3D() is not { } camera) return;
        long from = System.Diagnostics.Stopwatch.GetTimestamp();
        if (LiftPeopleLooks.Restyled()) Forget();
        var eye = camera.GlobalPosition;
        _sincePoll += delta;
        if (_sincePoll >= 1)
        {
            _sincePoll = 0;
            Poll(origin, eye);
        }
        if (_stations.Count == 0 && _actors.Count == 0) return;
        Place(camera, eye, (float)delta);
        Draw();
        StepMs = System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds;
    }

    private void Poll(WorldOrigin origin, Vector3 eye)
    {
        var (e, n) = origin.ToLv95(eye);
        _want.Clear();
        if (Most().People > 0)
            foreach (var line in _service.Near(e, n))
                foreach (bool top in (ReadOnlySpan<bool>)[false, true])
                {
                    if (RopewayService.ToStation(line, top, e, n) > SeenM + 20) continue;
                    var plan = LiftStationPlan.Of(line, top);
                    _want.Add(plan);
                    if (!_stations.TryGetValue(plan, out var s)) _stations[plan] = s = new Station { Plan = plan, Crowd = new LiftPeopleCrowd(line, top) };
                    s.Frame = plan.Frame(origin, _ground);
                    s.Snow ??= SnowAt(s);
                    Level(s);
                }
        _gone.Clear();
        foreach (var (plan, _) in _stations)
            if (!_want.Contains(plan)) _gone.Add(plan);
        foreach (var plan in _gone) _stations.Remove(plan);
    }

    /// <summary>Whether a snowed slope comes to the station; null while its slopes load.</summary>
    private static bool? SnowAt(Station s)
    {
        if (SnowService.Instance is not { } snow) return false;
        if (s.Plan.Line.Kind is RopewayKind.TBar or RopewayKind.RopeTow) return true;
        bool known = snow.Index != null;
        for (int i = 0; i < 24; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.Tau / 8);
            var at = s.Frame * (new Vector3(cos, 0, sin) * (15 + i / 8 * 20));
            if (snow.TryAt(at, out _, out _, out _)) return true;
            known = known && snow.Index!.Known(at);
        }
        return known ? false : null;
    }

    /// <summary>
    /// Reads how high the queue, the way in and the attendant's place are, once the ground under them changed: hundreds of heights, so never per person.
    /// </summary>
    private void Level(Station s)
    {
        var ground = s.Frame.Terrain(_ground);
        int rows = Rows(s);
        float sum = 0;
        if (s.Plan.Queue is { } q)
            for (int i = 0; i < rows; i += 12) { var at = q.Back(i * HeightStep); sum += ground(at.Right, at.Up); }
        else sum = ground(s.Plan.Booth.Door.Right, s.Plan.Booth.Door.Up);
        if (Mathf.Abs(sum - s.Ground) < 0.01f) return;
        s.Ground = sum;
        var walks = s.Plan.Walks(ground);
        s.Heights = new float[rows * 3];
        if (s.Plan.Queue is { } queue)
            for (int i = 0; i < s.Heights.Length; i++)
                s.Heights[i] = s.Plan.Height(walks, queue.Back(i / 3 * HeightStep, (i % 3 - 1) * queue.Width / 2), ground);
        // the attendant by the cabin, clear of its door, looking at where people get on or off
        var door = s.Plan.Booth.Door;
        var berths = s.Plan.Loading.Count > 0 ? s.Plan.Loading : s.Plan.Unloading;
        s.Post = null;
        if (berths.Count == 0) return;
        var stand = berths[0].Stand;
        LiftSpot a = door.Moved(-door.FaceUp * 1.1f, door.FaceRight * 1.1f), b = door.Moved(door.FaceUp * 1.1f, -door.FaceRight * 1.1f);
        var post = Apart(a, stand) < Apart(b, stand) ? a : b;
        float far = MathF.Max(0.1f, Apart(post, stand));
        s.Post = post with { FaceRight = (stand.Right - post.Right) / far, FaceUp = (stand.Up - post.Up) / far };
        s.PostY = s.Plan.Height(walks, post, ground);
    }

    private static float Apart(in LiftSpot a, in LiftSpot b) => MathF.Sqrt((a.Right - b.Right) * (a.Right - b.Right) + (a.Up - b.Up) * (a.Up - b.Up));

    private static int Rows(Station s) => s.Plan.Queue is { } q ? (int)MathF.Ceiling((q.Length + LiftPeopleCrowd.Off) / HeightStep) + 2 : 0;

    /// <summary>How high somebody in the queue or on the way to it stands.</summary>
    private static float HeightAt(Station s, in LiftSpot at)
    {
        var q = s.Plan.Queue!;
        float right = at.Right - q.Head.Right, up = at.Up - q.Head.Up;
        float back = Mathf.Clamp(-(right * q.Head.FaceRight + up * q.Head.FaceUp) / HeightStep, 0, s.Heights.Length / 3 - 1.001f);
        float across = Mathf.Clamp((right * q.Head.FaceUp - up * q.Head.FaceRight) / (q.Width / 2) + 1, 0, 1.999f);
        int i = (int)back, k = (int)across;
        float x = back - i, y = across - k;
        float Row(int r) => Mathf.Lerp(s.Heights[r * 3 + k], s.Heights[r * 3 + k + 1], y);
        return Mathf.Lerp(Row(i), Row(i + 1), x);
    }

    private void Place(Camera3D camera, Vector3 eye, float delta)
    {
        foreach (var (_, a) in _actors) a.Here = false;
        double sim = RopewayService.Sim, hour = WorldClock.CurrentHour, perSecond = WorldClock.DayFactor / 3600;
        foreach (var (_, s) in _stations)
        {
            var line = s.Plan.Line;
            if (s.Snow is not { } skis) continue;
            if (s.Post is { } post && RopewayService.WhyClosed(line) != LiftWhy.Hours)
                Set(StaffId(s.Plan), s, post, s.PostY, 0, 0, false, true, camera, eye);
            if (s.Heights.Length == 0 || !skis && line.Kind is RopewayKind.TBar or RopewayKind.RopeTow) continue;
            var course = RopewayService.CourseOf(line);
            s.Crowd.Queue(new LiftHours(course, sim, hour, perSecond), _people);
            // in step with the lift: a stopped one's people stand
            float rate = course.RateAt(sim);
            foreach (var p in _people)
                Set(p.Id, s, p.Spot, HeightAt(s, p.Spot), p.Gone, p.Act == LiftAct.Walk ? p.Speed * rate : 0, skis, false, camera, eye);
        }
        _left.Clear();
        foreach (var (id, a) in _actors)
        {
            if (!a.Here)
            {
                // whose way ends in view goes on until nobody sees them go
                if (!a.Drawn || Hidden(camera, eye, a.At)) { _left.Add(id); continue; }
                if (!a.Staff)
                {
                    a.Speed = LiftPeopleCrowd.Pace;
                    a.Gone += a.Speed * delta;
                    a.At += new Basis(Vector3.Up, a.Yaw) * Vector3.Forward * a.Speed * delta;
                    if (_ground.TryGetHeight(a.At, out float h)) a.At.Y = Mathf.Lerp(a.At.Y, h, 0.2f);
                }
                a.Far = a.At.DistanceTo(eye);
            }
        }
        foreach (ulong id in _left)
        {
            Drop(_actors[id]);
            _actors.Remove(id);
        }
        Aside(delta);
    }

    private static ulong StaffId(LiftStationPlan plan) => (ulong)(uint)plan.Line.Id << 1 | (plan.Top ? 1UL : 0);

    private void Set(ulong id, Station s, in LiftSpot spot, float y, float gone, float speed, bool skis, bool staff, Camera3D camera, Vector3 eye)
    {
        var at = s.Frame.World(spot with { Y = y });
        bool fresh = !_actors.TryGetValue(id, out var a);
        if (fresh)
        {
            int look = staff ? LiftPeopleLooks.FirstStaff + (s.Snow == true ? 0 : 2) + (int)(id >> 1 & 1)
                : skis ? LiftPeopleCrowd.LookOf(id, LiftPeopleLooks.Skiers) : LiftPeopleLooks.FirstWalker + LiftPeopleCrowd.LookOf(id, LiftPeopleLooks.Walkers);
            _actors[id] = a = new Actor { Look = look, Skis = skis, Staff = staff, Scale = LiftPeopleLooks.Person(look).Scale, Yaw = at.Basis.GetEuler().Y };
        }
        a!.Here = true;
        a.At = at.Origin;
        a.Far = at.Origin.DistanceTo(eye);
        (a.Gone, a.Speed) = (gone, speed);
        a.Yaw = Mathf.LerpAngle(a.Yaw, at.Basis.GetEuler().Y, 0.15f);
        // who sets out before the camera's eyes stays unseen until it looks away; who was there already as the camera came is there
        if (!a.Drawn) a.Drawn = fresh && (staff || speed == 0 || gone > 1f) || Hidden(camera, eye, a.At);
    }

    /// <summary>Whether somebody there may appear or go: far off, or out of the camera's sight.</summary>
    private static bool Hidden(Camera3D camera, Vector3 eye, Vector3 at) => at.DistanceTo(eye) > PopM || !camera.IsPositionInFrustum(at + Vector3.Up) && !camera.IsPositionInFrustum(at + Vector3.Up * 2);

    private void Aside(float delta)
    {
        float ease = 1 - MathF.Exp(-delta * 6);
        foreach (var (_, a) in _actors)
        {
            if (a.Far > SeenM) continue;
            var to = Vector3.Zero;
            foreach (var p in FootPlayer.InTree)
            {
                if (!IsInstanceValid(p) || !p.IsInsideTree()) continue;
                var off = a.At - p.GlobalPosition;
                if (Mathf.Abs(off.Y) > 2) continue;
                off.Y = 0;
                float d = off.Length();
                if (d < AsideM) to += (d > 0.05f ? off / d : Vector3.Right) * (AsideM - d);
            }
            a.Aside = a.Aside.Lerp(to, ease);
        }
    }

    private void Draw()
    {
        var (most, figures) = Most();
        _look ??= HumanMeshBuilder.FigureMaterial();
        _near.Clear();
        foreach (var (_, a) in _actors)
            if (a.Drawn && a.Far < SeenM) _near.Add(a);
            else Drop(a);
        _near.Sort(ByDistance);
        foreach (var b in _stills) b?.Begin();
        foreach (var b in _skis) b?.Begin();
        foreach (var b in _poles) b?.Begin();
        // one still pose made a frame
        bool mayMake = true;
        int people = 0;
        for (int i = 0; i < _near.Count; i++)
        {
            var a = _near[i];
            if (people >= most) { Drop(a); continue; }
            var at = new Transform3D(new Basis(Vector3.Up, a.Yaw).Scaled(Vector3.One * a.Scale), a.At + a.Aside);
            bool moves = a.Speed > 0.05f;
            float phase = a.Gone / (a.Skis ? HumanMeshBuilder.SkierStride : CrowdLooks.StrideM);
            bool bones = i < figures && a.Far < (a.Figure == null ? FigureM : FigureDropM);
            if (!bones) Drop(a);
            else if (a.Figure == null && LiftPeopleLooks.Skin(a.Look) is { } skin) Take(a, skin);
            SkierGear gear;
            if (a.Figure is { } f)
            {
                f.GlobalTransform = at;
                gear = Pose(f, a, moves, phase);
            }
            else
            {
                int pose = LiftPeopleLooks.PoseAt(moves, phase);
                if (Batch(a.Look, pose, ref mayMake) is not { } batch) continue;
                batch.Add(at);
                gear = LiftPeopleLooks.GearOf(pose);
            }
            people++;
            if (!a.Skis) continue;
            int colour = a.Look % SkiGearMeshes.Colours;
            var skis = _skis[colour] ??= Gear("Skis", SkiGearMeshes.Ski(colour));
            var poles = _poles[colour] ??= Gear("Poles", SkiGearMeshes.Pole(colour));
            skis.Add(at * gear.SkiL);
            skis.Add(at * gear.SkiR);
            poles.Add(at * gear.PoleL);
            poles.Add(at * gear.PoleR);
        }
        foreach (var b in _stills) b?.End();
        foreach (var b in _skis) b?.End();
        foreach (var b in _poles) b?.End();
        People = people;
    }

    private SkierGear Pose(SkinnedFigure f, Actor a, bool moves, float phase)
    {
        if (a.Skis) return HumanMeshBuilder.PoseSkier(f, moves ? Mathf.Clamp(a.Speed / 0.6f, 0, 1) : 0, phase);
        double t = RopewayService.Sim;
        if (a.Staff)
        {
            // shows somebody their place every quarter of a minute
            float beat = (float)((t + a.Look * 5) % 15);
            LiftPeopleLooks.PoseAttendant(f, _joints, Mathf.SmoothStep(0, 1, Mathf.Clamp(Mathf.Min(beat, 3 - beat), 0, 1)), t, a.Look);
        }
        else HumanMeshBuilder.PoseStride(f, moves ? a.Speed : 0, moves ? phase : 0);
        return default;
    }

    private CrowdBatch? Batch(int look, int pose, ref bool mayMake)
    {
        int key = look * LiftPeopleLooks.Poses + pose;
        if (_stills[key] is { } had) return had;
        if (LiftPeopleLooks.Still(look, pose, ref mayMake) is not { } mesh) return null;
        return _stills[key] = Fresh($"Look{look}Pose{pose}", mesh);
    }

    private CrowdBatch Gear(string name, Mesh mesh) => Fresh(name, mesh);

    private CrowdBatch Fresh(string name, Mesh mesh)
    {
        // everywhere round the origin: what is seen of them is chosen above
        var batch = new CrowdBatch(this, name, mesh, _look!, new Aabb(new Vector3(-20000, -5000, -20000), new Vector3(40000, 10000, 40000)), tinted: false, 16);
        batch.Begin();
        return batch;
    }

    private void Take(Actor a, FigureSkin skin)
    {
        if (!_spare.TryPop(out var f))
            AddChild(f = new SkinnedFigure { Name = "Skier", MaterialOverride = _look, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        f.Show(skin);
        f.Visible = true;
        a.Figure = f;
        _figures++;
    }

    private void Drop(Actor a)
    {
        if (a.Figure is not { } f) return;
        f.Visible = false;
        _spare.Push(f);
        a.Figure = null;
        _figures--;
    }

    /// <summary>The style draws figures differently now.</summary>
    private void Forget()
    {
        foreach (var (_, a) in _actors) Drop(a);
        for (int i = 0; i < _stills.Length; i++) { _stills[i]?.Free(); _stills[i] = null; }
        for (int i = 0; i < _skis.Length; i++) { _skis[i]?.Free(); _poles[i]?.Free(); (_skis[i], _poles[i]) = (null, null); }
        _look = null;
        while (_spare.TryPop(out var f)) f.QueueFree();
    }
}
