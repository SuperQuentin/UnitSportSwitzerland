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
/// The people of the lifts near the camera (#3383, R8): who <see cref="LiftPeopleCrowd"/> says waits there, rides and gets off, and an attendant at each end. Every
/// peer works them out alone, nothing is sent. The nearest few are skinned figures, the others still meshes in batches. Skiers where the game has a
/// snowed slope at the station, walkers elsewhere, nobody at a drag lift without snow. They step aside for a player and stop nobody.
/// Nobody appears or goes where the camera would see it (<see cref="Hidden"/>).
/// </summary>
public partial class LiftPeople : Node3D, IOriginShiftAware
{
    /// <summary>Nobody further from the camera than this, m; and within these a figure with bones, and until when it stays one.</summary>
    private const float SeenM = 110f, FigureM = 22f, FigureDropM = 26f;
    /// <summary>As near as this nobody appears or goes in view, m.</summary>
    private const float PopM = 55f;
    /// <summary>From one height of the ground under a queue to the next, m, and how far out from its middle the outer ones are.</summary>
    private const float HeightStep = 0.75f;
    private const float AsideM = 0.75f;
    /// <summary>Whose bones move is posed each frame as near as the first, m, every other one to the second, and every third beyond: a queue moves up all at once.</summary>
    private const float EachFrameM = 10f, OtherFrameM = 20f;
    /// <summary>Riders are seen from further, m: their chairs are.</summary>
    private const float RideM = 260f;
    /// <summary>Behind a cabin's windows nobody is made out from further, m.</summary>
    private const float CabinM = 120f;
    /// <summary>Nobody of a station stands further from its middle, m.</summary>
    private const float StationM = 90f;

    /// <summary>One lift: its people, whether they ski, and the height at which each carrier's riders are (NaN: none are drawn on it).</summary>
    private sealed class Lift
    {
        public required RopewayLine Line;
        public required LiftPeopleCrowd Crowd;
        /// <summary>Whether a snowed slope comes to it; null until the slopes round it are loaded. Kept while it is near: nobody changes clothes.</summary>
        public bool? Snow;
        public float[] Rider = [];
    }

    private sealed class Station
    {
        public required LiftStationPlan Plan;
        public required Lift Of;
        public Transform3D Frame;
        public IReadOnlyList<LiftWalk> Walks = [];
        public Func<float, float, float> Terrain = (_, _) => 0;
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
        /// <summary>In a cabin: carried along by it, and with no room to step aside.</summary>
        public bool Aboard;
        public Vector3 At, Aside;
        public float Yaw, Gone, Speed, Scale, Far;
        public Seat Seat;
        /// <summary>How far down a chair's bar is, or a stem in the hand; the stem's place to the right, m, and the slope under a drag lift's rider.</summary>
        public float Hold, Stem, Slope;
        /// <summary>From where they are to where they were when picked up or let off, and since when: they settle, nobody is snatched.</summary>
        public Vector3 Gap;
        public double GapAt = double.NegativeInfinity;
        public SkinnedFigure? Figure;
        public int Fist;
        /// <summary>What its bones were set for last, where, and what that gave for the skis: one that stands or sits still is not posed again.</summary>
        public (Seat Seat, float Hold, float Stem, float Slope, float Pace, float Phase) Posed;
        public Transform3D Put;
        public SkierGear Gear;
    }

    private enum Seat : byte { Foot, Chair, Drag, Bench }

    /// <summary>This world's, for the chairs' bars and the drag lifts' ropes; null without any people.</summary>
    public static LiftPeople? Instance { get; private set; }

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    private readonly RopewayService _service;
    private readonly IWorldGround _ground;
    private readonly Dictionary<LiftStationPlan, Station> _stations = new();
    private readonly Dictionary<int, Lift> _lifts = new();
    private readonly HashSet<int> _wantLifts = new();
    private readonly List<int> _goneLifts = new();
    private readonly List<LiftRider> _riders = new();
    private readonly List<LiftInside> _inside = new();
    private readonly List<(int Line, int Carrier, int Place)> _seated = new();
    private bool _shifted;
    private uint _frame;
    /// <summary>Nobody further than this is placed, m: more than may be drawn are nearer. Without end while fewer are there than may be.</summary>
    private float _reach = float.PositiveInfinity;
    private readonly List<LiftStationPlan> _gone = new();
    private readonly HashSet<LiftStationPlan> _want = new();
    private readonly Dictionary<ulong, Actor> _actors = new();
    private readonly List<ulong> _left = new();
    private readonly List<LiftPerson> _people = new();
    private readonly List<Actor> _near = new();
    private readonly Stack<SkinnedFigure> _spare = new();
    private readonly CrowdBatch?[] _stills = new CrowdBatch?[LiftPeopleLooks.Count * LiftPeopleLooks.Poses];
    private readonly CrowdBatch?[] _skis = new CrowdBatch?[SkiGearMeshes.Colours], _poles = new CrowdBatch?[SkiGearMeshes.Colours], _cuffs = new CrowdBatch?[SkiGearMeshes.Colours], _boots = new CrowdBatch?[SkiGearMeshes.Colours];
    private readonly Vector3[] _joints = new Vector3[Interiors.Patrons.PatronPoser.Standing.Length];
    private Material? _look;
    private double _sincePoll = 1;
    private int _figures;
    private static readonly Comparison<Actor> ByDistance = (a, b) => a.Far.CompareTo(b.Far);

    /// <summary>For the checks: how many are drawn, how many of them with bones, and this node's last step, ms.</summary>
    public int People { get; private set; }
    public int Skinned => _figures;
    public double StepMs { get; private set; }
    /// <summary>The same in the thread's own time, without what it waited for a core.</summary>
    public double OwnMs { get; private set; }
    /// <summary>What of it went into placing everybody, ms; the rest poses and draws them.</summary>
    public double PlaceMs { get; private set; }

    /// <summary>For the checks: who there is and why they may not be seen.</summary>
    public string Status() =>
        $"{_lifts.Count} lifts ({_lifts.Values.Count(l => l.Snow != null)} with their snow known), {_stations.Count} stations, {_actors.Count} people, {_actors.Values.Count(a => a.Drawn)} to be drawn, "
        + $"{_near.Count} near, the nearest {(_near.Count > 0 ? _near[0].Far : -1):F0} m, at most {Most()}, placed to {_reach:F0} m, placing {PlaceMs:F2} of {OwnMs:F2} ms, {_posedNow} of {_figures} posed; {LiftPeopleLooks.Status()}";

    /// <summary>For the pictures: how far behind the front of a queue its last person waits, m; 0 for an empty one.</summary>
    public float LastIn(LiftStationPlan plan)
    {
        float last = 0;
        if (plan.Queue is not { } q || !_stations.TryGetValue(plan, out var s)) return last;
        s.Of.Crowd.Queue(RopewayService.HoursOf(plan.Line), _people);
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
        DetailPreset.VeryLow => (16, 4), DetailPreset.Low => (30, 6), DetailPreset.Medium => (45, 9), _ => (80, 10),
    };

    public override void _Process(double delta)
    {
        if (_ground.Origin is not { } origin || GetViewport()?.GetCamera3D() is not { } camera) return;
        long from = System.Diagnostics.Stopwatch.GetTimestamp();
        long own = CpuClock.Now();
        if (LiftPeopleLooks.Restyled()) Forget();
        Position = Vector3.Zero;   // everybody is placed in world space
        var eye = camera.GlobalPosition;
        _sincePoll += delta;
        if (_sincePoll >= 1)
        {
            _sincePoll = 0;
            Poll(origin, eye);
        }
        if (_lifts.Count == 0 && _actors.Count == 0) return;
        long placing = CpuClock.Now();
        Place(origin, camera, eye, (float)delta);
        PlaceMs = CpuClock.Us(CpuClock.Now() - placing) / 1000;
        Draw();
        StepMs = System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds;
        OwnMs = CpuClock.Us(CpuClock.Now() - own) / 1000;
    }

    /// <summary>Marks the carriers on which somebody of the crowd is drawn: their bars come down.</summary>
    public void Mark(RopewayLine line, bool[] taken)
    {
        if (!_lifts.TryGetValue(line.Id, out var l)) return;
        for (int i = Math.Min(taken.Length, l.Rider.Length) - 1; i >= 0; i--) taken[i] |= !float.IsNaN(l.Rider[i]);
    }

    /// <summary>The height at which somebody of the crowd is drawn on each carrier of a drag lift, where no player is.</summary>
    public void Mark(RopewayLine line, float[] rider)
    {
        if (!_lifts.TryGetValue(line.Id, out var l)) return;
        for (int i = Math.Min(rider.Length, l.Rider.Length) - 1; i >= 0; i--)
            if (float.IsNaN(rider[i])) rider[i] = l.Rider[i];
    }

    public void OnOriginShifted(OriginShift shift)
    {
        // rare: everything is placed again in the new world space, now
        _sincePoll = 1;
        _shifted = true;
    }

    private void Poll(WorldOrigin origin, Vector3 eye)
    {
        var (e, n) = origin.ToLv95(eye);
        _want.Clear();
        _wantLifts.Clear();
        if (Most().People > 0)
            foreach (var line in _service.Near(e, n))
            {
                var (near, far) = Nearest(line, e, n);
                if (far > RideM + 20) continue;
                if (RopewayService.CrowdSoon(line) is not { } crowd) continue;   // at the next look
                _wantLifts.Add(line.Id);
                if (!_lifts.TryGetValue(line.Id, out var l) || l.Line != line)
                    _lifts[line.Id] = l = new Lift { Line = line, Crowd = crowd, Snow = l?.Snow };
                l.Crowd = crowd;
                if (l.Rider.Length != RopewayMotion.Count(line)) Array.Fill(l.Rider = new float[RopewayMotion.Count(line)], float.NaN);
                foreach (bool top in (ReadOnlySpan<bool>)[false, true])
                {
                    if (RopewayService.ToStation(line, top, e, n) > SeenM + 20) continue;
                    var plan = LiftStationPlan.Of(line, top);
                    _want.Add(plan);
                    if (!_stations.TryGetValue(plan, out var s)) _stations[plan] = s = new Station { Plan = plan, Of = l };
                    s.Of = l;
                    s.Frame = plan.Frame(origin, _ground);
                    s.Terrain = s.Frame.Terrain(_ground);
                    l.Snow ??= SnowAt(line, s.Frame.Origin);
                    Level(s);
                }
                if (l.Snow == null)
                {
                    var (le, ln, alt, _, _) = line.At(near);
                    l.Snow = SnowAt(line, origin.ToWorld(le, ln, alt));
                }
            }
        _gone.Clear();
        foreach (var (plan, _) in _stations)
            if (!_want.Contains(plan)) _gone.Add(plan);
        foreach (var plan in _gone) _stations.Remove(plan);
        _goneLifts.Clear();
        foreach (var (id, _) in _lifts)
            if (!_wantLifts.Contains(id)) _goneLifts.Add(id);
        foreach (int id in _goneLifts) _lifts.Remove(id);
    }

    /// <summary>The place on a line nearest to an LV95 point, to within some metres, and how far it is.</summary>
    private static (float S, double Far) Nearest(RopewayLine line, double e, double n)
    {
        const float step = 25f;
        (float S, double Far) best = (0, double.MaxValue);
        for (float s = 0; s < line.Length + step; s += step)
        {
            var (le, ln, _, _, _) = line.At(Math.Min(s, line.Length));
            double far = GlobalPos.HorizontalDistance(le, ln, e, n);
            if (far < best.Far) best = (Math.Min(s, line.Length), far);
        }
        return best;
    }

    /// <summary>Whether a snowed slope comes to a place of the lift; null while the slopes there load.</summary>
    private static bool? SnowAt(RopewayLine line, Vector3 at)
    {
        if (SnowService.Instance is not { } snow) return false;
        if (LiftBoarding.IsDrag(line)) return true;
        bool known = snow.Index != null;
        for (int i = 0; i < 24; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.Tau / 8);
            var spot = at + new Vector3(cos, 0, sin) * (15 + i / 8 * 20);
            if (snow.TryAt(spot, out _, out _, out _)) return true;
            known = known && snow.Index!.Known(spot);
        }
        return known ? false : null;
    }

    /// <summary>
    /// Reads how high the queue, the way in and the attendant's place are, once the ground under them changed: hundreds of heights, so never per person.
    /// </summary>
    private void Level(Station s)
    {
        var ground = s.Terrain;
        int rows = Rows(s);
        float sum = 0;
        if (s.Plan.Queue is { } q)
            for (int i = 0; i < rows; i += 12) { var at = q.Back(i * HeightStep); sum += ground(at.Right, at.Up); }
        else sum = ground(s.Plan.Booth.Door.Right, s.Plan.Booth.Door.Up);
        if (Mathf.Abs(sum - s.Ground) < 0.01f) return;
        s.Ground = sum;
        var walks = s.Walks = s.Plan.Walks(ground);
        s.Heights = new float[rows * 3];
        if (s.Plan.Queue is { } queue)
            for (int i = 0; i < s.Heights.Length; i++)
                s.Heights[i] = s.Plan.Height(walks, queue.Back(i / 3 * HeightStep, (i % 3 - 1) * queue.Width / 2), ground);
        s.Post = LiftPeopleCrowd.Attendant(s.Plan);
        if (s.Post is { } post) s.PostY = s.Plan.Height(walks, post, ground);
    }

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

    private void Place(WorldOrigin origin, Camera3D camera, Vector3 eye, float delta)
    {
        foreach (var (_, a) in _actors) a.Here = false;
        double sim = RopewayService.Sim;
        foreach (var (_, s) in _stations)
        {
            var line = s.Plan.Line;
            if (s.Of.Snow is not { } skis || s.Frame.Origin.DistanceTo(eye) > _reach + StationM) continue;
            if (s.Post is { } post && RopewayService.WhyClosed(line) != LiftWhy.Hours)
                Set(StaffId(s.Plan), s, post, s.PostY, 0, 0, false, true, camera, eye);
            if (!skis && LiftBoarding.IsDrag(line)) continue;
            var hours = RopewayService.HoursOf(line);
            // in step with the lift: a stopped one's people stand
            float rate = hours.Course.RateAt(sim);
            if (s.Plan.Top)
            {
                s.Of.Crowd.Leaving(hours, skis, _people);
                rate = 1;
            }
            else if (s.Heights.Length == 0) continue;
            else s.Of.Crowd.Queue(hours, _people);
            foreach (var p in _people)
                Set(p.Id, s, p.Spot, p.Act >= LiftAct.Load || s.Plan.Hall != null ? s.Plan.Height(s.Walks, p.Spot, s.Terrain) : HeightAt(s, p.Spot), p.Gone, p.Act == LiftAct.Wait ? 0 : p.Speed * rate, skis, false, camera, eye);
        }
        _seated.Clear();
        foreach (var p in FootPlayer.InTree)
            if (IsInstanceValid(p) && p.LiftLine != 0) _seated.Add((p.LiftLine, p.LiftCarrier, p.LiftSeat));
        foreach (var (_, l) in _lifts) Ride(l, origin, camera, eye);
        _left.Clear();
        foreach (var (id, a) in _actors)
        {
            if (!a.Here)
            {
                // whose way ends in view goes on until nobody sees them go (one out of reach was not drawn any more)
                if (a.At.DistanceTo(eye) > _reach - 2 || !a.Drawn || _shifted || a.Seat != Seat.Foot || Hidden(camera, eye, a.At)) { _left.Add(id); continue; }
                if (!a.Staff)
                {
                    a.Speed = Math.Max(a.Speed, LiftPeopleCrowd.Pace);
                    a.Gone += a.Speed * delta;
                    a.At += new Basis(Vector3.Up, a.Yaw) * Vector3.Forward * a.Speed * delta;
                    if (_ground.TryGetHeight(a.At, out float h)) a.At.Y = Mathf.Lerp(a.At.Y, h, 0.2f);
                }
                a.Far = a.At.DistanceTo(eye);
            }
        }
        _shifted = false;
        foreach (ulong id in _left)
        {
            Drop(_actors[id]);
            _actors.Remove(id);
        }
        Aside(delta);
    }

    /// <summary>Whoever is on a lift's carriers near enough to be seen, where <c>FootPlayer.LiftPose</c> has a player in the same place.</summary>
    private void Ride(Lift l, WorldOrigin origin, Camera3D camera, Vector3 eye)
    {
        Array.Fill(l.Rider, float.NaN);
        var line = l.Line;
        if (l.Snow is not { } skis) return;
        var hours = RopewayService.HoursOf(line);
        if (line.Cabin) { Inside(l, skis, hours, origin, camera, eye); return; }
        if (!LiftBoarding.Loads(line)) return;
        l.Crowd.Aboard(hours, _riders);
        if (_riders.Count == 0) return;
        double time = hours.Lift;
        var at = LiftLoading.Of(line);
        bool drag = LiftBoarding.IsDrag(line);
        if (drag && !skis) return;   // no snow at all: nobody is pulled over grass
        float rate = hours.Course.RateAt(hours.Sim);
        int last = -1;
        float s = 0, hold = 0, speed = 0, yaw = 0;
        double e = 0, n = 0;
        float de = 0, dn = 0;
        Vector3 middle = default;
        bool near = false;
        foreach (var r in _riders)
        {
            if (r.Carrier != last)
            {
                last = r.Carrier;
                s = Mathf.Min(RopewayMotion.Loop(line, r.Carrier, time) + LiftBoarding.Ahead(line) - LiftBoarding.Behind(line, at, r.Carrier, time), line.Length);
                (e, n, _, de, dn) = line.At(s);
                middle = origin.ToWorld(e, n, line.Rail(s));
                near = middle.DistanceTo(eye) < Math.Min(RideM, _reach);
                if (!near) continue;
                yaw = Mathf.Atan2(-de, dn);
                speed = RopewayMotion.Speed(line, r.Carrier, time) * rate;
                hold = drag ? LiftBoarding.Lean(line, at, r.Carrier, time) : LiftBoarding.Bar(line, at, r.Carrier, time);
            }
            if (!near || Seated(line.Id, r.Carrier, r.Place)) continue;
            float across = LiftBoarding.Across(line, r.Place);
            var on = middle + new Vector3(dn, 0, de) * across;
            float slope = 0;
            if (drag)
            {
                on.Y = _ground.TryGetHeight(on, out float g) ? g : on.Y - 6f;
                if (middle.DistanceTo(eye) < 60 && _ground.TryGetHeight(on + new Vector3(de, 0, -dn) * 0.6f, out float over) && _ground.TryGetHeight(on - new Vector3(de, 0, -dn) * 0.6f, out float under))
                    slope = Mathf.Clamp((over - under) / 1.2f, -0.7f, 0.7f);
                else slope = (line.Rail(Mathf.Min(s + 5, line.Length)) - line.Rail(Mathf.Max(s - 5, 0))) / 10;
            }
            else on.Y -= line.Hang + 0.5f;
            var a = Put(r.Id, on, yaw, drag ? Seat.Drag : Seat.Chair, skis, null, true, camera, eye);
            (a.Gone, a.Speed, a.Hold, a.Stem, a.Slope) = ((float)r.Since, speed, hold, -across, slope);
            if (a.Drawn) l.Rider[r.Carrier] = on.Y;
        }
    }

    /// <summary>Whoever is in a cabin near enough, where <see cref="CabinHost"/> has it.</summary>
    private void Inside(Lift l, bool skis, in LiftHours hours, WorldOrigin origin, Camera3D camera, Vector3 eye)
    {
        l.Crowd.Inside(hours, _inside);
        double time = hours.Lift;
        float rate = hours.Course.RateAt(hours.Sim), yaw = 0;
        int last = -1;
        bool near = false;
        Vector3 floor = default;
        Basis turn = Basis.Identity;
        foreach (var r in _inside)
        {
            if (r.Carrier != last)
            {
                last = r.Carrier;
                var (e, n, alt, de, dn, _) = RopewayMotion.Place(l.Line, r.Carrier, time);
                floor = origin.ToWorld(e, n, alt - l.Line.Hang);
                near = floor.DistanceTo(eye) < Math.Min(CabinM, _reach);
                yaw = Mathf.Atan2(-de, dn);
                turn = new Basis(Vector3.Up, yaw);
            }
            if (!near) continue;
            var a = Put(r.Id, floor + turn * new Vector3(r.X, 0, r.Z), yaw + Mathf.Atan2(-r.FaceX, -r.FaceZ), r.Sits ? Seat.Bench : Seat.Foot, skis, null, true, camera, eye, afoot: true);
            (a.Gone, a.Speed, a.Aboard) = (r.Gone, r.Speed * rate, true);
        }
    }

    /// <summary>Whether a player has that place after all (its peer and the server not of one mind about the hour): two are never drawn in one.</summary>
    private bool Seated(int line, int carrier, int place)
    {
        foreach (var p in _seated)
            if (p.Line == line && p.Carrier == carrier && p.Place == place) return true;
        return false;
    }

    private static ulong StaffId(LiftStationPlan plan) => (ulong)(uint)plan.Line.Id << 1 | (plan.Top ? 1UL : 0);

    private void Set(ulong id, Station s, in LiftSpot spot, float y, float gone, float speed, bool skis, bool staff, Camera3D camera, Vector3 eye)
    {
        var at = s.Frame.World(spot with { Y = y });
        if (at.Origin.DistanceTo(eye) > _reach) return;
        var a = Put(id, at.Origin, at.Basis.GetEuler().Y, Seat.Foot, skis,
            staff ? LiftPeopleLooks.FirstStaff + (s.Of.Snow == true ? 0 : 2) + (int)(id >> 1 & 1) : null, staff || speed == 0 || gone > 1f, camera, eye, afoot: s.Plan.Line.Cabin);
        (a.Gone, a.Speed, a.Aboard) = (gone, speed, false);
    }

    /// <summary>Somebody is there now. <paramref name="staff"/>: an attendant's look; <paramref name="there"/>: not setting out just now, but there before the camera came;
    /// <paramref name="afoot"/>: a skier with the skis off.</summary>
    private Actor Put(ulong id, Vector3 at, float yaw, Seat seat, bool skis, int? staff, bool there, Camera3D camera, Vector3 eye, bool afoot = false)
    {
        bool fresh = !_actors.TryGetValue(id, out var a);
        if (fresh)
        {
            int look = staff ?? (skis ? LiftPeopleCrowd.LookOf(id, LiftPeopleLooks.Skiers) : LiftPeopleLooks.FirstWalker + LiftPeopleCrowd.LookOf(id, LiftPeopleLooks.Walkers));
            _actors[id] = a = new Actor { Look = look, Skis = skis && !afoot, Staff = staff != null, Scale = LiftPeopleLooks.Person(look).Scale, Yaw = yaw, Seat = seat };
        }
        double sim = RopewayService.Sim;
        if (a!.Seat != seat)
        {
            a.Seat = seat;
            a.Gap = a.At - at;
            a.GapAt = !_shifted && a.Gap.LengthSquared() < 9 ? sim : double.NegativeInfinity;
        }
        a.Here = true;
        float left = LiftBoarding.Settling(sim - a.GapAt);
        a.At = left < 0.001f ? at : at + a.Gap * left;
        a.Far = a.At.DistanceTo(eye);
        a.Yaw = seat == Seat.Foot || left > 0.001f ? Mathf.LerpAngle(a.Yaw, yaw, 0.15f) : yaw;
        // who sets out before the camera's eyes stays unseen until it looks away; who was there already as the camera came is there
        if (!a.Drawn) a.Drawn = fresh && there || Hidden(camera, eye, a.At);
        return a;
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
            if (a.Seat != Seat.Foot || a.Aboard) { a.Aside = a.Aside.Lerp(to, ease); continue; }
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
            if (a.Drawn && a.Far < (a.Seat == Seat.Foot ? SeenM : RideM)) _near.Add(a);
            else Drop(a);
        _near.Sort(ByDistance);
        foreach (var b in _stills) b?.Begin();
        foreach (var b in _skis) b?.Begin();
        foreach (var b in _cuffs) b?.Begin();
        foreach (var b in _boots) b?.Begin();
        foreach (var b in _poles) b?.Begin();
        _frame++;
        _posedNow = 0;
        // one still pose made a frame
        bool mayMake = true;
        int people = 0;
        for (int i = 0; i < _near.Count; i++)
        {
            var a = _near[i];
            if (people >= most) { Drop(a); continue; }
            var turn = new Basis(Vector3.Up, a.Yaw);
            var at = new Transform3D(turn.Scaled(Vector3.One * a.Scale), a.At + a.Aside);
            // a chair's rider is posed round the hip
            if (a.Seat == Seat.Chair) at.Origin += turn * LiftBoardingMeshes.HipInBody;
            else if (a.Seat == Seat.Bench) at.Origin.Y += LiftPeopleLooks.BenchHip;
            bool boots = !a.Skis && a.Look < LiftPeopleLooks.FirstWalker;
            int fist = a.Seat switch
            {
                Seat.Chair => a.Hold > 0.98f ? LiftPeopleLooks.OnBar : LiftPeopleLooks.Open,
                Seat.Drag when a.Hold > 0.98f => a.Stem > 0 ? LiftPeopleLooks.OnStemRight : LiftPeopleLooks.OnStemLeft,
                Seat.Drag => LiftPeopleLooks.Open, _ => boots ? LiftPeopleLooks.Open : LiftPeopleLooks.Own,
            };
            bool moves = a.Speed > 0.05f;
            float phase = a.Gone / (a.Skis ? HumanMeshBuilder.SkierStride : CrowdLooks.StrideM);
            bool bones = i < figures && a.Far < (a.Figure == null ? FigureM : FigureDropM);
            if (!bones) Drop(a);
            else if ((a.Figure == null || a.Fist != fist) && LiftPeopleLooks.Skin(a.Look, fist: fist) is { } skin)
            {
                // (closing the hand is another skin, there a moment later)
                if (a.Figure is { } same) same.Show(skin);
                else Take(a, skin);
                a.Fist = fist;
                a.Posed.Hold = float.NaN;
            }
            SkierGear gear;
            if (a.Figure is { } f)
            {
                if (at != a.Put || float.IsNaN(a.Posed.Hold)) f.GlobalTransform = a.Put = at;
                var posed = a.Seat switch
                {
                    // (what cannot be seen of a slope or a bar is no other pose)
                    Seat.Chair => (a.Seat, Rounded(a.Hold), 0, 0, 0, 0),
                    Seat.Drag => (a.Seat, Rounded(a.Hold), a.Stem, Rounded(a.Slope), 0, 0),
                    Seat.Bench => (a.Seat, 0f, 0f, 0f, 0f, (float)(RopewayService.Sim % 3600)),
                    _ => (a.Seat, 0f, 0f, 0f, moves ? a.Speed : 0f, a.Staff ? (float)(RopewayService.Sim % 3600) : moves ? phase : 0f),
                };
                bool never = float.IsNaN(a.Posed.Hold);
                if (never || posed != a.Posed && (_frame + i) % (a.Far < EachFrameM ? 1 : a.Far < OtherFrameM ? 2 : 3) == 0)
                {
                    a.Gear = Pose(f, a, moves, phase);
                    a.Posed = posed;
                    _posedNow++;
                }
                gear = a.Gear;
            }
            else
            {
                int pose = a.Seat switch
                {
                    Seat.Chair => a.Hold > 0.5f ? LiftPeopleLooks.SitBar : LiftPeopleLooks.Sit, Seat.Drag => LiftPeopleLooks.DragPose(a.Stem), Seat.Bench => LiftPeopleLooks.Bench,
                    _ => boots ? LiftPeopleLooks.BootsAt(moves, phase) : LiftPeopleLooks.PoseAt(moves, phase),
                };
                if (Batch(a.Look, pose, ref mayMake) is not { } batch) continue;
                batch.Add(at);
                gear = LiftPeopleLooks.GearOf(pose);
                if (a.Seat == Seat.Drag)
                {
                    // the skis on the slope
                    var tilt = new Basis(Vector3.Right, Mathf.Atan(a.Slope));
                    gear = gear with { SkiL = gear.SkiL with { Basis = tilt }, SkiR = gear.SkiR with { Basis = tilt } };
                }
            }
            people++;
            if (!a.Skis && !boots) continue;
            int colour = a.Look % SkiGearMeshes.Colours;
            var skis = boots ? _boots[colour] ??= Gear("Boots", SkiGearMeshes.Boot(colour)) : _skis[colour] ??= Gear("Skis", SkiGearMeshes.Ski(colour));
            skis.Add(at * gear.SkiL);
            skis.Add(at * gear.SkiR);
            var cuffs = _cuffs[colour] ??= Gear("Cuffs", SkiGearMeshes.Cuff(colour));
            cuffs.Add(at * gear.CuffL);
            cuffs.Add(at * gear.CuffR);
            if (boots) continue;
            var poles = _poles[colour] ??= Gear("Poles", SkiGearMeshes.Pole(colour));
            poles.Add(at * gear.PoleL);
            poles.Add(at * gear.PoleR);
        }
        foreach (var b in _stills) b?.End();
        foreach (var b in _skis) b?.End();
        foreach (var b in _cuffs) b?.End();
        foreach (var b in _boots) b?.End();
        foreach (var b in _poles) b?.End();
        People = people;
        // with some to spare, so that whoever comes nearer is there before their turn
        _reach = _near.Count > most && most > 0 ? _near[most - 1].Far * 1.25f + 10 : float.PositiveInfinity;
    }

    private static float Rounded(float x) => MathF.Round(x * 200) / 200;

    private int _posedNow;

    private SkierGear Pose(SkinnedFigure f, Actor a, bool moves, float phase)
    {
        // the hands go to the bar as it comes down (FootPlayer.DrawLiftSeat)
        if (a.Seat == Seat.Chair) return LiftPeopleLooks.PoseSeated(f, a.Skis, Mathf.Clamp((a.Hold - 0.55f) / 0.45f, 0f, 1f));
        if (a.Seat == Seat.Drag) return HumanMeshBuilder.PoseDragSkier(f, a.Stem, a.Hold, a.Slope);
        if (a.Skis) return HumanMeshBuilder.PoseSkier(f, moves ? Mathf.Clamp(a.Speed / 0.6f, 0, 1) : 0, phase);
        double t = RopewayService.Sim;
        if (a.Seat == Seat.Bench) return LiftPeopleLooks.PoseBench(f, a.Look, t);
        if (a.Staff)
        {
            // shows somebody their place every quarter of a minute
            float beat = (float)((t + a.Look * 5) % 15);
            LiftPeopleLooks.PoseAttendant(f, _joints, Mathf.SmoothStep(0, 1, Mathf.Clamp(Mathf.Min(beat, 3 - beat), 0, 1)), t, a.Look);
        }
        else if (a.Look < LiftPeopleLooks.FirstWalker) return HumanMeshBuilder.PoseBootStride(f, moves ? a.Speed : 0, moves ? phase : 0);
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
        for (int i = 0; i < _skis.Length; i++) { _skis[i]?.Free(); _poles[i]?.Free(); _cuffs[i]?.Free(); _boots[i]?.Free(); (_skis[i], _poles[i], _cuffs[i], _boots[i]) = (null, null, null, null); }
        _look = null;
        while (_spare.TryPop(out var f)) f.QueueFree();
    }
}
