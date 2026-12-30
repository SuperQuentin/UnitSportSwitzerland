using System.Diagnostics;
using Godot;
using UnitSport.Airports.Bridges;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Ramp;
using UnitSport.Airports.Terminal;
using UnitSport.Airports.Traffic;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Interiors;

namespace UnitSport.Airports.People;

/// <summary>
/// A terminal's people as they are seen (#2609), a child of its <see cref="TerminalBuilding"/> in the plan's frame. Who they are
/// and where comes from <see cref="CrowdPlan"/> and the flights' clock, worked out on a worker two hours at a time; this node
/// shows the nearest of them: skinned figures by the camera, still meshes in batches beyond, nobody in a section that is not drawn.
/// How they step round a player and round each other is this copy's own and moves nobody's day.
/// See <c>docs/notes/world/airport-people.md</c>.
/// </summary>
public partial class TerminalPeople : Node3D
{
    /// <summary>Nobody further from the camera than this, and none at all while it is this far from the building, metres.</summary>
    public const float SeenM = 110, AwakeM = 160;
    /// <summary>A person is a figure with bones within the first and stays one to the second.</summary>
    private const float FigureM = 15, FigureDropM = 19;
    private const double SelectSeconds = 0.25;
    private const int Figures = 24, MostProps = 240;
    /// <summary>Joints set a frame: more than this wait their turn, the nearest first.</summary>
    private const int PosesPerFrame = 5;

    private sealed class Actor
    {
        public CrowdPerson Person = null!;
        public int Hint, Look, Who;
        public CrowdPose Pose;
        public bool Seen, Wanted;
        public float Dist, Yaw, Phase, Sit;
        public Vector2 Aside;
        /// <summary>The seat they took when a player had theirs, and how far from their own place they are shown for it (#3255).</summary>
        public TerminalSeat? Else;
        public Vector2 Shift;
        /// <summary>An officer who looks at a passport, until when and at whom (#3296).</summary>
        public double StampsTo;
        public Vector2 LooksAt;
        public SkinnedFigure? Figure;
        public double PosedAt;
        public Transform3D At, Luggage;
        public float Due;
    }

    /// <summary>People drawn at most, by the quality chosen.</summary>
    public static int Cap => GameSettings.Current.EffectiveDetail switch { DetailPreset.VeryLow => 30, DetailPreset.Low => 70, DetailPreset.Medium => 140, _ => 220 };

    private TerminalBuilding _building = null!;
    private TerminalPlan _plan = null!;
    private string _code = "";
    private double _longitude;
    private Task<CrowdPlaces>? _placing;
    private CrowdPlaces? _places;
    private (DateTime Day, int Part, FlightPlanBook Book) _key, _making;
    private CrowdPlan? _crowd;
    private Task<CrowdPlan>? _job;
    private ((DateTime Day, int Part, FlightPlanBook Book) Key, CrowdPlan Plan)? _next;
    private double _select;
    private bool _fresh = true;
    private Vector3 _lastEye;

    private readonly Dictionary<ulong, Actor> _actors = [];
    private readonly List<Actor> _shown = [];
    private readonly Stack<Actor> _spare = new();
    private readonly Stack<SkinnedFigure> _figures = new();
    // those between a gate's door and the aircraft's (#3049): each way as its bridge stands, their tracks, and who goes on as whom
    private readonly Dictionary<int, (BridgePose Pose, BridgeCrowd Way)> _ways = [];
    // those of the gates one walks from over the apron (#3102): the way, or the one that is looked for, to the stairs as they stood then
    private sealed class OnFoot
    {
        public required TerminalGate Gate;
        public required int No;
        public BusGate? Leaves;
        public Vector3 Foot, Top;
        public Task<List<Vector2>>? Round;
        public BridgeCrowd? Way;
        public Aabb Room;
        /// <summary>A place on the apron that is not laid yet is asked for again.</summary>
        public double Again;
    }
    private List<OnFoot>? _onFoot;
    private readonly List<CrowdPerson> _inBridge = [];
    private readonly Dictionary<ulong, CrowdPerson> _bridged = [], _inHall = [];
    private float[] _score = new float[256];
    private int[] _who = new int[256];
    private readonly List<CrowdProp> _props = [];
    private int[] _propHints = [];
    private readonly List<int> _propAt = [];
    private readonly CrowdBatch?[] _stills = new CrowdBatch?[CrowdLooks.Count * CrowdLooks.Poses];
    private readonly List<CrowdBatch> _batches = [];
    private int _detail = -1;
    private CrowdBatch[] _luggage = [];
    private Material? _figureLook;
    /// <summary>The building's, and with what its people's way to the aircraft takes.</summary>
    private Aabb _bounds, _reach;
    private readonly Vector3[] _joints = new Vector3[TerminalPoser.Joints];
    private readonly Actor?[] _pose = new Actor?[PosesPerFrame];

    /// <summary>For the checks: people and figures drawn, bags and trays, the main thread's step, ms.</summary>
    public int People { get; private set; }
    public int Skinned { get; private set; }
    public int Things { get; private set; }
    /// <summary>Of the people drawn, those between a gate and an aircraft.</summary>
    public int InBridge => _shown.Count(a => a.Seen && Bridged(a.Person));
    /// <summary>Those of them who go to their aircraft.</summary>
    public int Boarding => _shown.Count(a => a.Seen && Bridged(a.Person) && a.Person.Role == CrowdRole.Departs);
    public double StepMs { get; private set; }
    /// <summary>The same step in this thread's own CPU time, ms (#3196): without what it waited for a core.</summary>
    public double OwnMs { get; private set; }
    /// <summary>Of <see cref="OwnMs"/>: the day's plan taken over, the look at who is near, and placing them.</summary>
    public (double Plan, double Select, double Draw) Parts { get; private set; }
    /// <summary>Of its Draw: where everybody is, the joints of a few, and filling the batches.</summary>
    public (double Place, double Pose, double Fill) Drawing { get; private set; }
    public double WorstMs { get; set; }
    public CrowdPlan? Crowd => _crowd;
    public CrowdPlaces? Places => _places;
    public string Code => _code;
    public double Longitude => _longitude;
    /// <summary>The moment shown, when not the flights' own: for pictures and measurements.</summary>
    public DateTime? At { get; set; }
    public bool Ready => _crowd != null && CrowdLooks.Ready;

    /// <param name="code">The airport's, whose flights they take.</param>
    /// <param name="longitude">Degrees east: when its night is.</param>
    public static TerminalPeople Create(TerminalBuilding building, string code, double longitude)
    {
        var plan = building.Shape.Plan;
        var node = new TerminalPeople { Name = "People", _building = building, _plan = plan, _code = code, _longitude = longitude };
        var (lo, hi) = (plan.Outline.Min, plan.Outline.Max);
        node._bounds = new Aabb(new Vector3(lo.X - 5, -6, lo.Y - 5), new Vector3(hi.X - lo.X + 10, plan.Levels[^1].Y + 14, hi.Y - lo.Y + 10));
        node._reach = building.Shape.Bridges.Count > 0 || building.Shape.Ways.Values.Any(w => w.Way == ApronWay.Foot) ? new Aabb(node._bounds.Position - new Vector3(150, 5, 150), node._bounds.Size + new Vector3(300, 10, 300)) : node._bounds;
        return node;
    }

    public override void _Process(double delta)
    {
        long from = Stopwatch.GetTimestamp(), own = CpuClock.Now();
        Parts = default;
        Step((float)Math.Min(delta, 0.1));
        OwnMs = CpuClock.Us(CpuClock.Now() - own) / 1000;
        StepMs = Stopwatch.GetElapsedTime(from).TotalMilliseconds;
        WorstMs = Math.Max(WorstMs, StepMs);
    }

    private void Step(float delta)
    {
        if (GetViewport()?.GetCamera3D() is not { } camera) return;
        var eye = ToLocal(camera.GlobalPosition);
        if (!_bounds.Grow(AwakeM).HasPoint(eye)) { if (_shown.Count > 0) Clear(); return; }
        if (CrowdLooks.Restyled(ref _detail))
            for (int i = 0; i < _stills.Length; i++)
                if (_stills[i] is { } old) { _batches.Remove(old); old.Free(); _stills[i] = null; }
        if (!CrowdLooks.Ready) CrowdLooks.Bake(1.5);
        var now = At ?? AirportFlights.Now;
        var (day, part) = CrowdPlan.When(now, _longitude);
        int t = (int)(now - day).TotalMilliseconds;
        long planned = CpuClock.Now();
        Plan(day, part, t);
        long selects = CpuClock.Now();
        Parts = (CpuClock.Us(selects - planned) / 1000, 0, 0);
        if (_crowd == null || _key.Day != day) { if (_shown.Count > 0) Clear(); return; }
        if (_luggage.Length == 0) Prepare();
        if (GameClock.Now >= _select || eye.DistanceSquaredTo(_lastEye) > 25)
        {
            // looked at afresh from somewhere else: whoever is there is there at once
            if (eye.DistanceSquaredTo(_lastEye) > 400) _fresh = true;
            _select = GameClock.Now + SelectSeconds;
            _lastEye = eye;
            Select(t, eye, camera);
            _fresh = false;
        }
        long draws = CpuClock.Now();
        Draw(t, delta, eye);
        Parts = (Parts.Plan, CpuClock.Us(draws - selects) / 1000, CpuClock.Us(CpuClock.Now() - draws) / 1000);
    }

    // ---- the day, worked out aside -----------------------------------------------------------------------------------------------

    private void Plan(DateTime day, int part, int t)
    {
        if (_places == null)
        {
            var plan = _plan;
            _placing ??= TerminalBuilding.Aside(() => new CrowdPlaces(plan));
            if (!_placing.IsCompleted) return;
            if (_placing.IsFaulted) { Fail(_placing.Exception!); return; }
            _places = _placing.Result;
        }
        if (AirportFlights.Book(_code) is not { } book) return;
        var want = (day, part, book);
        if (_job is { IsCompleted: true } job)
        {
            _job = null;
            if (job.IsFaulted) { Fail(job.Exception!); return; }
            _next = (_making, job.Result);
        }
        if (_next is { } ready && ready.Key == want)
        {
            _next = null;
            (_crowd, _key) = (ready.Plan, want);
            _propHints = new int[_crowd.Props.Length];
            _propAt.Clear();
            _bridged.Clear();
            _inHall.Clear();
            foreach (var p in _crowd.People) if (p.Role != CrowdRole.Staff) _inHall[p.Track.Id] = p;
            _select = 0;
            GD.Print($"[airport people] {_plan.Key} {day:yyyy-MM-dd} part {part}: {_crowd.People.Length} people, {_crowd.Props.Length} things, crowd {_crowd.Fingerprint():x16}");
        }
        if (_job != null) return;
        // this part first, then the one after it
        if (_crowd == null || _key != want) Make(want);
        else if (_next == null)
        {
            var (d, p) = CrowdPlan.When(day.AddMilliseconds((part + 1.0) * CrowdPlan.Length + 1), _longitude);
            if (t > (part + 1) * CrowdPlan.Length - 15 * CrowdFlight.Minute) Make((d, p, book));
        }
    }

    /// <summary>A part of the day, wholly aside (#3251): its flights too, from a book of the worker's own. A big airport's in one go was a frame of 9 to 33 ms.</summary>
    private void Make((DateTime Day, int Part, FlightPlanBook Book) key)
    {
        if (AirportFlights.Maker(key.Book.Airport.Icao) is not { } own) return;
        _making = key;
        var (places, plan, ways, day) = (_places!, _plan, _building.Shape.Ways, key.Day);
        int from = key.Part * CrowdPlan.Length, to = from + CrowdPlan.Length;
        _job = TerminalBuilding.Aside(() =>
        {
            var book = own();
            var flights = new List<CrowdFlight>();
            foreach (var f in book.Between(day.AddHours(-CrowdPlan.HoursBefore), day.AddMilliseconds(to).AddHours(CrowdPlan.HoursAfter)))
            {
                // (who goes by bus goes when the bus does)
                var came = !f.Arrives && f.Turn is { } turn && !(f.Stand is { } at && ways.TryGetValue(at, out var its) && its.Way == ApronWay.Bus) ? book.Find(turn, f.Blocks) : null;
                if (CrowdFlight.Of(f, plan, day, g => ways.TryGetValue(plan.Gates[g].Stand, out var way) ? way.Later : 0, came) is { } mine) flights.Add(mine);
            }
            var made = CrowdPlan.Of(places, flights, from, to);
            made.Fingerprint();   // summed up here, not where it is shown
            return made;
        });
    }

    private void Fail(Exception e)
    {
        GD.PushError($"[airport people] {_plan.Key}: {e.InnerException ?? e}");
        SetProcess(false);
    }

    // ---- who is shown --------------------------------------------------------------------------------------------------------------

    private void Prepare()
    {
        _figureLook = HumanMeshBuilder.FigureMaterial();
        var plain = HumanMeshBuilder.Material();
        var kinds = Enum.GetValues<LuggageKind>();
        _luggage = new CrowdBatch[kinds.Length];
        foreach (var k in kinds)
            _batches.Add(_luggage[(int)k] = new CrowdBatch(this, $"Luggage{k}", LuggageModel.Mesh(k), plain, _reach, tinted: k is not (LuggageKind.Cart or LuggageKind.Tray or >= LuggageKind.BoardA), 32));
    }

    private int LevelOf(float y)
    {
        int level = 0;
        for (int i = 0; i < _plan.Levels.Count; i++) if (_plan.Levels[i].Y <= y + 0.6f) level = i;
        return level;
    }

    private void Select(int t, Vector3 eye, Camera3D camera)
    {
        var all = _crowd!.People;
        int n = 0, eyeLevel = LevelOf(eye.Y - 0.8f);
        for (int i = 0; i < all.Length; i++)
        {
            var track = all[i].Track;
            if (t < track.From || t >= track.To) continue;
            int hint = 0;
            // (where they are now needs no exact hint: the ways are short)
            if (!track.At(t, ref hint, out var p) || p.Act == CrowdAct.Hidden) continue;
            float d2 = p.At.DistanceSquaredTo(eye);
            if (d2 > SeenM * SeenM) continue;
            int level = LevelOf(p.At.Y);
            if (!_building.Shows(level, new Vector2(p.At.X, p.At.Z))) continue;
            // another floor's and those behind come last
            if (level != eyeLevel) d2 = d2 * 6 + 200;
            if (d2 > 25 && !camera.IsPositionInFrustum(ToGlobal(p.At + Vector3.Up))) d2 = d2 * 4 + 100;
            if (n == _score.Length) { Array.Resize(ref _score, 2 * n); Array.Resize(ref _who, 2 * n); }
            (_score[n], _who[n++]) = (d2, i);
        }
        n = InBridges(t, eye, camera, n);
        Array.Sort(_score, _who, 0, n);
        foreach (var a in _shown) a.Wanted = false;
        int cap = Math.Min(n, Cap);
        for (int k = 0; k < cap; k++)
        {
            var person = One(_who[k]);
            ulong id = Key(person);
            if (_actors.TryGetValue(id, out var a)) { (a.Person, a.Wanted) = (person, true); continue; }
            // staff take their post while nobody looks
            if (person.Role == CrowdRole.Staff && !_fresh)
            {
                int hint = 0;
                if (person.Track.At(t, ref hint, out var p) && InView(p.At, eye, camera)) continue;
            }
            a = _spare.Count > 0 ? _spare.Pop() : new Actor();
            (a.Person, a.Wanted, a.Seen, a.Hint, a.Look, a.Who) = (person, true, false, 0, CrowdLooks.Of(person), (int)(person.Track.Id % 997));
            (a.Aside, a.Shift, a.Else, a.PosedAt) = (Vector2.Zero, Vector2.Zero, null, -1);
            _actors[id] = a;
            _shown.Add(a);
        }
        for (int i = _shown.Count - 1; i >= 0; i--)
        {
            var a = _shown[i];
            if (a.Wanted) continue;
            if (a.Person.Role == CrowdRole.Staff && !_fresh && t >= a.Person.Track.To && InView(a.Pose.At, eye, camera)) continue;
            Drop(a);
            _actors.Remove(Key(a.Person));
            _shown[i] = _shown[^1];
            _shown.RemoveAt(_shown.Count - 1);
        }
        // the figures: the nearest, those who have one keeping it a little longer
        int given = 0;
        foreach (var a in _shown) if (a.Figure != null) given++;
        foreach (var a in _shown)
        {
            float d = a.Seen ? a.Pose.At.DistanceTo(eye) : 0;
            if (a.Figure != null && d > FigureDropM) { Drop(a); given--; }
        }
        for (int k = 0; k < cap && given < Figures && _score[k] < FigureM * FigureM; k++)
            if (_actors.TryGetValue(Key(One(_who[k])), out var a) && a.Figure == null) { Give(a); given++; }
        SelectProps(t, eye);
    }

    /// <summary>One of those looked at: of the hall, then of the bridges.</summary>
    private CrowdPerson One(int i) => i < _crowd!.People.Length ? _crowd.People[i] : _inBridge[i - _crowd.People.Length];

    /// <summary>
    /// Those on their way through a bridge that is at its aircraft: only for who is in it or by it, never for the apron. They are the same
    /// persons as in the hall and keep their figure as they go through the door.
    /// </summary>
    private int InBridges(int t, Vector3 eye, Camera3D camera, int n)
    {
        _inBridge.Clear();
        double now = AirTraffic.Clock;
        foreach (var b in _building.Bridges.All)
        {
            int gate = b.Plan.Gate;
            if (b.Order is not { } order || !order.Docked(now, b.Seconds) || !Along(b, eye)) { _ways.Remove(gate); continue; }
            if (!_ways.TryGetValue(gate, out var way) || way.Pose != b.Pose)
            {
                var points = BridgeWay.Aboard(b.Plan, b.Pose);
                // from where the hall lets them go to a step past the sill
                points[0] = points[1];
                points[^1] = points[^2].Lerp(points[^1], 0.62f);
                _ways[gate] = way = (b.Pose, new BridgeCrowd(points));
                foreach (var w in _crowd!.Walkers) if (w.Gate == gate) _bridged.Remove(w.Id);
            }
            n = OnWay(gate, way.Way, null, b, t, eye, camera, n);
        }
        return Afoot(t, eye, camera, n);
    }

    private int OnWay(int gate, BridgeCrowd way, BusGate? leaves, JetBridge? bridge, int t, Vector3 eye, Camera3D camera, int n)
    {
        TerminalLanding? landing = null;
        if (bridge != null) foreach (var l in _building.Bridges.Landings) if (l.Door == _plan.Gates[gate].Door) landing = l;
        foreach (ref readonly var w in _crowd!.Walkers.AsSpan())
        {
            // the door to the stairs, until who came off the bridge is over the landing
            if (landing != null && w.Gate == gate && !w.Boards && t > w.At - 3000 && t < w.At + 20000) landing.Held = GameClock.Now + 2;
            // (a little before too: who comes to the door goes on in the frame they are there)
            if (w.Gate != gate || !way.Has(w, t) && !way.Has(w, t + (int)(SelectSeconds * 1000) + 100)) continue;
            // its leaves are aside for who is in the door, or soon
            if (Math.Abs(w.At + w.Lag - t) < 3000)
            {
                if (leaves != null) leaves.Held = GameClock.Now + 2;
                if (bridge != null) bridge.Held = GameClock.Now + 2;
            }
            if (!_bridged.TryGetValue(w.Id, out var person)) _bridged[w.Id] = person = way.Walk(w);
            int hint = 0;
            if (!person.Track.At(t, ref hint, out var p)) continue;
            float d2 = p.At.DistanceSquaredTo(eye);
            if (d2 > SeenM * SeenM) continue;
            if (d2 > 25 && !camera.IsPositionInFrustum(ToGlobal(p.At + Vector3.Up))) d2 = d2 * 4 + 100;
            if (n == _score.Length) { Array.Resize(ref _score, 2 * n); Array.Resize(ref _who, 2 * n); }
            (_score[n], _who[n++]) = (d2, _crowd.People.Length + _inBridge.Count);
            _inBridge.Add(person);
        }
        return n;
    }

    /// <summary>Those on foot between a gate and the stairs of its aircraft (#3102), while stairs stand at it: for who is near their way.</summary>
    private int Afoot(int t, Vector3 eye, Camera3D camera, int n)
    {
        _onFoot ??= [.. _plan.Gates.Select((g, i) => (g, i)).Where(g => _building.Shape.Ways.TryGetValue(g.g.Stand, out var way) && way.Way == ApronWay.Foot)
            .Select(g => new OnFoot { Gate = g.g, No = g.i, Leaves = _building.BusGates.FirstOrDefault(b => b.Gate == _plan.Doors[g.g.Door].Ref) })];
        if (_onFoot.Count == 0 || AirRamp.Instance is not { } ramp) return n;
        foreach (var f in _onFoot)
        {
            var door = _plan.Doors[f.Gate.Door];
            var from = new Vector3(door.At.X, _plan.Levels[door.Level].Y, door.At.Y);
            if (eye.DistanceTo(from) > 150 + SeenM || ramp.StairsFrom(_code, f.Gate.Stand) is not { } up) { Forget(f); continue; }
            Vector3 foot = ToLocal(up.Foot), top = ToLocal(up.Points[^1]);
            if (foot.DistanceTo(f.Foot) > 0.3f || top.DistanceTo(f.Top) > 0.15f) { Forget(f); (f.Foot, f.Top) = (foot, top); }
            if (f.Way == null)
            {
                if (GameClock.Now < f.Again) continue;
                // out of the door, or down the stairs of a gate over the apron and a stride on
                var stairs = _building.Shape.Stairs.FirstOrDefault(s => s.Door == f.Gate.Door);
                var out_ = stairs == null ? from + new Vector3(door.Out.X, 0, door.Out.Y) * 1.5f : UnitSport.Airports.Bridges.BridgeParts.At(stairs.Rotunda + stairs.LinkOut * 1.5f, stairs.RotundaY);
                f.Round ??= ramp.Round(_code, f.Gate.Stand, ToGlobal(out_), up.Foot);
                if (f.Round is not { IsCompletedSuccessfully: true } round) { if (f.Round is null or { IsCompleted: true }) { f.Round = null; f.Again = GameClock.Now + 3; } continue; }
                List<Vector3> points = stairs == null ? [from, out_] : [.. UnitSport.Airports.Bridges.BridgeRule.Down(stairs), out_];
                bool laid = true;
                // (the ground comes up to a door that is a little over it: its height every few steps)
                var was = ramp.InPlane(_code, ToGlobal(out_)) ?? round.Result[0];
                foreach (var next in round.Result)
                {
                    int steps = Math.Max(1, (int)MathF.Ceiling(was.DistanceTo(next) / 3));
                    for (int k = 1; k <= steps; k++) if (ramp.OnGround(_code, was.Lerp(next, (float)k / steps)) is { } at) points.Add(ToLocal(at)); else laid = false;
                    was = next;
                }
                points.RemoveAt(points.Count - 1);   // the foot of the stairs is there
                f.Round = null;
                if (!laid) { f.Again = GameClock.Now + 3; continue; }
                foreach (var p in up.Points) points.Add(ToLocal(p));
                f.Way = new BridgeCrowd(points);
                f.Room = new Aabb(points[0], Vector3.Zero);
                foreach (var p in points) f.Room = f.Room.Expand(p);
                foreach (var w in _crowd!.Walkers) if (w.Gate == f.No) _bridged.Remove(w.Id);
            }
            if (f.Room.Grow(SeenM).HasPoint(eye)) n = OnWay(f.No, f.Way, f.Leaves, null, t, eye, camera, n);
        }
        return n;
    }

    private static void Forget(OnFoot f) => (f.Way, f.Round, f.Foot, f.Top, f.Again) = (null, null, default, default, 0);

    /// <summary>In a bridge, at its gate, or in the doorway of the aircraft: who can look along it.</summary>
    private static bool Along(JetBridge b, Vector3 eye)
    {
        var plan = b.Plan;
        var door = eye - BridgeParts.At(plan.DoorAt, plan.DoorY + 1.6f);
        if (MathF.Abs(door.Y) < 2.5f && new Vector2(door.X, door.Z).Length() < 25 && new Vector2(door.X, door.Z).Dot(plan.DoorOut) < 1) return true;
        var cab = BridgeParts.Cab(plan, b.Pose).AffineInverse() * eye;
        if (cab.Y is > 0 and < 3 && MathF.Abs(cab.X) < 6 && cab.Z is > 0 and < BridgeSize.Front + 5) return true;
        return BridgeParts.Where(plan, b.Pose, eye - new Vector3(0, 1, 0)) != BridgePart.None;
    }

    /// <summary>Who has come to the end of a track goes on in the other: out of the hall into the bridge, or the other way round.</summary>
    private bool GoesOn(Actor a, int t, out CrowdPose pose)
    {
        pose = default;
        var on = a.Person.Role == CrowdRole.Departs ? _bridged : _inHall;
        if (!on.TryGetValue(a.Person.Track.Id, out var next) || next == a.Person || !next.Track.At(t, ref a.Hint, out pose)) return false;
        a.Person = next;
        return true;
    }

    private bool Bridged(CrowdPerson p) => _bridged.TryGetValue(p.Track.Id, out var b) && b == p;

    /// <summary>A person's number; staff have their post's, which passengers' never are.</summary>
    private static ulong Key(CrowdPerson p) => p.Role == CrowdRole.Staff ? ~p.Track.Id : p.Track.Id;

    private bool InView(Vector3 at, Vector3 eye, Camera3D camera) => at.DistanceSquaredTo(eye) < 40 * 40 && camera.IsPositionInFrustum(ToGlobal(at + Vector3.Up));

    private void Give(Actor a)
    {
        SkinnedFigure f;
        if (_figures.Count > 0) f = _figures.Pop();
        else
        {
            f = new SkinnedFigure { Name = "Traveller", MaterialOverride = _figureLook, Layers = 1u | HallLight.Layer, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            AddChild(f);
        }
        f.Visible = false;   // until it is posed
        a.Figure = f;
        a.PosedAt = -1;
        float turns = a.Pose.Gone / CrowdLooks.StrideM;
        a.Phase = turns - MathF.Floor(turns);
        a.Sit = 1;
    }

    private void Drop(Actor a)
    {
        if (a.Figure is { } f) { f.Visible = false; _figures.Push(f); }
        a.Figure = null;
        if (!a.Wanted) _spare.Push(a);
    }

    private void Clear()
    {
        foreach (var a in _shown) { a.Wanted = false; Drop(a); }
        _shown.Clear();
        _actors.Clear();
        _propAt.Clear();
        foreach (var b in _batches) { b.Begin(); b.End(); }
        (People, Skinned, Things, _fresh) = (0, 0, 0, true);
    }

    private void SelectProps(int t, Vector3 eye)
    {
        _propAt.Clear();
        var all = _crowd!.Props;
        // those that come before the next look too
        int soon = t + (int)(SelectSeconds * 1000) + 50;
        for (int i = 0; i < all.Length && _propAt.Count < MostProps; i++)
        {
            var track = all[i].Track;
            if (soon < track.From || t >= track.To || !track.At(Math.Max(t, track.From), ref _propHints[i], out var p)) continue;
            if (p.At.DistanceSquaredTo(eye) < 60 * 60 && _building.Shows(LevelOf(p.At.Y), new Vector2(p.At.X, p.At.Z))) _propAt.Add(i);
        }
    }

    /// <summary>For the checks: the last one <see cref="Astray"/> found, and why.</summary>
    public string AstrayWho { get; private set; } = "";

    /// <summary>For the checks: how many of those shown stand where nobody can, or in a section that is not drawn.</summary>
    public int Astray()
    {
        int n = 0;
        foreach (var a in _shown)
        {
            if (!a.Seen || Bridged(a.Person)) continue;
            var at = new Vector2(a.Pose.At.X + a.Aside.X, a.Pose.At.Z + a.Aside.Y);
            int level = LevelOf(a.Pose.At.Y);
            bool drawn = _building.Shows(level, at);
            // (who sits down or steps up to a desk leaves the free floor by their own way: only a step aside can lead astray)
            if (drawn && (a.Aside == Vector2.Zero || _places!.Walk.Free(level, at) || !_places.Walk.Free(level, new Vector2(a.Pose.At.X, a.Pose.At.Z)))) continue;
            if (n++ == 0) AstrayWho = $"{a.Person.Role} {a.Person.Track.Id}, {a.Pose.Act} at ({at.X:F1}, {at.Y:F1}) level {level}, {a.Aside.Length():F2} m aside, {(drawn ? "no floor there" : "its section not drawn")}, {a.Dist:F0} m off";
        }
        return n;
    }

    // ---- a frame -------------------------------------------------------------------------------------------------------------------

    private void Draw(int t, float delta, Vector3 eye)
    {
        double clock = GameClock.Now;
        long began = CpuClock.Now();
        foreach (var b in _batches) b.Begin();
        Sitting();
        foreach (var a in _shown)
        {
            var track = a.Person.Track;
            bool was = a.Seen;
            if (track.At(t, ref a.Hint, out var p)) a.Pose = p;
            else if (a.Person.Role != CrowdRole.Staff && GoesOn(a, t, out p)) a.Pose = p;
            else if (a.Person.Role != CrowdRole.Staff) { a.Seen = false; continue; }
            a.Seen = a.Pose.Act != CrowdAct.Hidden;
            if (!a.Seen) continue;
            Reseat(a, t, delta, was);
            Stamps(a);
            a.Dist = a.Pose.At.DistanceTo(eye);
            a.Yaw = was ? Turned(a.Yaw, a.Pose.Yaw, 7 * delta) : a.Pose.Yaw;
        }
        Aside(delta);
        int people = 0, skinned = 0;
        foreach (var a in _shown)
        {
            if (!a.Seen) { if (a.Figure != null) a.Figure.Visible = false; continue; }
            var look = CrowdLooks.Person(a.Look);
            var at = a.Pose.At + new Vector3(a.Aside.X + a.Shift.X, 0, a.Aside.Y + a.Shift.Y);
            a.At = new Transform3D(new Basis(Vector3.Up, a.Yaw + MathF.PI).Scaled(Vector3.One * look.Scale), at);
            if (a.Figure != null)
            {
                a.Phase += a.Pose.Speed > 0.05f ? delta * HumanMeshBuilder.Cadence(a.Pose.Speed) / 2 : 0;
                a.Phase -= MathF.Floor(a.Phase);
                a.Sit = a.Pose.Act == CrowdAct.Sit ? Math.Min(1, a.Sit + delta * 2.5f) : a.Pose.Act == CrowdAct.ClerkSits ? 1 : Math.Max(0, a.Sit - delta * 2.5f);
                Queue(a, clock);
                a.Figure.Transform = a.At;
            }
            people++;
        }
        long moved = CpuClock.Now();
        for (int i = 0; i < _pose.Length; i++)
        {
            if (_pose[i] is not { } a) continue;
            _pose[i] = null;
            var f = a.Figure!;
            f.Show(CrowdLooks.Skin(a.Look, TerminalPoser.GripOf(a.Pose)));
            a.Luggage = TerminalPoser.Pose(f, a.Pose, a.Phase, a.Who, clock, a.Sit, _joints);
            a.PosedAt = clock;
            f.Visible = true;
        }
        long posed = CpuClock.Now();
        foreach (var a in _shown)
        {
            if (!a.Seen) continue;
            if (a.Figure is { Visible: true }) { skinned++; Carry(a, a.Luggage); continue; }
            int pose = CrowdLooks.PoseOf(a.Pose), key = a.Look * CrowdLooks.Poses + pose;
            if (_stills[key] is not { } batch)
            {
                if (CrowdLooks.Still(a.Look, pose) is not { } mesh) continue;
                _batches.Add(batch = _stills[key] = new CrowdBatch(this, $"Look{a.Look}Pose{pose}", mesh, _figureLook!, _reach, tinted: false, 8));
            }
            batch.Add(a.At);
            Carry(a, CrowdLooks.Luggage(pose));
        }
        var props = _crowd!.Props;
        foreach (int i in _propAt)
        {
            var prop = props[i];
            if (!prop.Track.At(t, ref _propHints[i], out var p)) continue;
            var at = new Transform3D(new Basis(Vector3.Up, p.Yaw), p.At);
            if (prop.Kind == CrowdPropKind.Tray)
            {
                Thing(LuggageKind.Tray).Add(at);
                Thing(LuggageKind.Coat).Add(at, Tint(prop.Track.Id));
            }
            else Thing(prop.Small ? LuggageKind.CabinFlat : LuggageKind.CaseFlat).Add(at, Tint(prop.Track.Id));
        }
        foreach (var b in _batches) b.End();
        (People, Skinned, Things) = (people, skinned, _propAt.Count);
        Drawing = (CpuClock.Us(moved - began) / 1000, CpuClock.Us(posed - moved) / 1000, CpuClock.Us(CpuClock.Now() - posed) / 1000);
    }

    private CrowdBatch Thing(LuggageKind kind) => _luggage[(int)kind];

    // (a MultiMesh takes its colours as they are lit, not as they are written)
    private static readonly Color[] Tints = [.. LuggageModel.Colours.Select(c => c.SrgbToLinear())];
    private static Color Tint(ulong id) => Tints[(int)(id * 0x9E3779B97F4A7C15 >> 40) % Tints.Length];

    private static readonly Transform3D OnDeck = new(new Basis(Vector3.Up, MathF.PI / 2), new Vector3(0, LuggageModel.DeckY, -LuggageModel.DeckZ + 0.12f)),
        OnTop = new(new Basis(Vector3.Up, MathF.PI / 2), new Vector3(0, LuggageModel.DeckY + 0.275f, -LuggageModel.DeckZ + 0.1f));

    private void Carry(Actor a, in Transform3D local)
    {
        ulong id = a.Person.Track.Id;
        switch (a.Pose.Carry)
        {
            case CrowdCarry.Case: Thing(LuggageKind.Case).Add(a.At * local, Tint(id)); break;
            case CrowdCarry.Cabin: Thing(LuggageKind.Cabin).Add(a.At * local, Tint(id + 1)); break;
            case CrowdCarry.Cart: Thing(LuggageKind.Cart).Add(a.At * local); break;
            case CrowdCarry.Board: Thing(LuggageModel.BoardOf(a.Person.Board)).Add(a.At * local); break;
            case CrowdCarry.LoadedCart:
                Thing(LuggageKind.Cart).Add(a.At * local);
                Thing(LuggageKind.CaseFlat).Add(a.At * local * OnDeck, Tint(id));
                Thing(LuggageKind.CabinFlat).Add(a.At * local * OnTop, Tint(id + 1));
                break;
        }
    }

    /// <summary>Asks for one of the frame's poses: whoever is nearest for the time since their last comes first.</summary>
    private void Queue(Actor a, double clock)
    {
        bool grips = a.Figure!.Skin != null && a.Figure.Skin.Look.Grip != TerminalPoser.GripOf(a.Pose);
        float since = (float)(clock - a.PosedAt), every = a.Pose.Speed > 0.05f ? a.Dist < 7 ? 1 / 40f : 1 / 20f : a.Sit is > 0 and < 1 ? 1 / 30f : 1 / 6f;
        if (a.PosedAt < 0 || grips) since = 10;
        if (since < every) return;
        a.Due = since / (0.02f + every) / (2 + a.Dist);
        for (int i = 0; i < _pose.Length; i++)
        {
            if (_pose[i] is { } other && other.Due >= a.Due) continue;
            for (int k = _pose.Length - 1; k > i; k--) _pose[k] = _pose[k - 1];
            _pose[i] = a;
            return;
        }
    }

    private static float Turned(float from, float to, float most)
    {
        float d = Mathf.Wrap(to - from, -MathF.PI, MathF.PI);
        return from + Math.Clamp(d, -most, most);
    }

    /// <summary>
    /// Round the players and round each other: walkers keep to their own right of who comes towards them, anybody but who sits makes room for a body.
    /// Never into a wall or a seat.
    /// </summary>
    private void Aside(float delta)
    {
        foreach (var a in _shown)
        {
            if (!a.Seen) continue;
            if (a.Dist > 25) { a.Aside = Vector2.Zero; continue; }
            var at = new Vector2(a.Pose.At.X, a.Pose.At.Z) + a.Shift;
            var want = Vector2.Zero;
            bool walks = a.Pose.Act == CrowdAct.Walk && a.Pose.Speed > 0.05f;
            foreach (var body in InteriorNode.BeamBodies)
            {
                if (!IsInstanceValid(body) || !body.IsInsideTree()) continue;
                var b = ToLocal(body.GlobalPosition);
                if (Math.Abs(b.Y - a.Pose.At.Y) > 1.3f) continue;
                var off = at - new Vector2(b.X, b.Z);
                float d = off.Length();
                // a player is on this very seat, and there was no other
                if (a.Pose.Act == CrowdAct.Sit) { if (d < 0.45f) a.Seen = false; continue; }
                if (d < 0.8f && a.Pose.Act is not (CrowdAct.ClerkSits or CrowdAct.Ride)) want += (d > 0.05f ? off / d : new Vector2(MathF.Cos(a.Yaw), -MathF.Sin(a.Yaw))) * (0.8f - d);
            }
            if (walks)
            {
                var ahead = new Vector2(MathF.Sin(a.Yaw), MathF.Cos(a.Yaw));
                var right = new Vector2(-ahead.Y, ahead.X);
                foreach (var o in _shown)
                {
                    if (o == a || !o.Seen || Math.Abs(o.Pose.At.Y - a.Pose.At.Y) > 1) continue;
                    var to = new Vector2(o.Pose.At.X, o.Pose.At.Z) - at;
                    float z = to.Dot(ahead);
                    if (z is < -0.4f or > 1.6f || Math.Abs(to.Dot(right)) > 0.55f) continue;
                    want += right * 0.4f * (1 - Math.Max(0, z) / 1.6f);
                }
            }
            if (want != Vector2.Zero)
            {
                want = want.LimitLength(0.6f);
                // in a bridge there are walls at both hands
                if (Bridged(a.Person)) { var side = new Vector2(MathF.Cos(a.Yaw), -MathF.Sin(a.Yaw)); want = side * Math.Clamp(want.Dot(side), -BridgeCrowd.Aside, BridgeCrowd.Aside); }
                else if (!_places!.Walk.Aside(LevelOf(a.Pose.At.Y), at, at + want)) want = Vector2.Zero;
            }
            a.Aside = a.Aside.Lerp(want, Math.Min(1, delta * 5));
            if (a.Aside.LengthSquared() < 1e-5f) a.Aside = Vector2.Zero;
        }
    }
}
