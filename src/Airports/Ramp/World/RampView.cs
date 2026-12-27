using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using Godot;
using UnitSport.Avatar;
using UnitSport.Core;

namespace UnitSport.Airports.Ramp;

/// <summary>
/// One aircraft's turnaround as it is seen (#2818): its vehicles, its crew and what they put down, where <see cref="RampTurn"/> and
/// <see cref="RampCrew"/> have them at a time. Origin on the ground between the main wheels, −Z along the nose. Nothing here decides
/// anything, nothing builds a mesh once it is made; what stands still costs nothing. See <c>docs/notes/world/airport-ramp.md</c>.
/// </summary>
public partial class RampView : Node3D
{
    /// <summary>Vehicles are drawn to the first, people to the second, metres from the camera; people are at most the third from the aircraft's middle.</summary>
    public const float SeenM = 900, PeopleM = 150;
    private const float CrewM = 130;
    /// <summary>Figures posed a frame and stand; the rest wait their turn.</summary>
    private const int PosesPerFrame = 4;

    private sealed class Car
    {
        public required RampCar It;
        /// <summary>Its number in the turn.</summary>
        public required int No;
        public required RampRig Rig;
        public RampLeg? Leg;
        public float Rolled, S, Bend;
        public bool Still;
        /// <summary>Where it is, and whether it was moved this frame.</summary>
        public RampPose At;
        public bool Moved;
        /// <summary>On the apron, not behind its gate; drawn with its parts, not as one plain mesh by somebody else.</summary>
        public bool There = true, Whole = true;
        public float Up;
    }

    private sealed class Man
    {
        public required RampMan It;
        public required int Look;
        /// <summary>Whose clock he goes by, a vehicle's number; -1: that of those on foot.</summary>
        public required int By;
        public Car? Car;
        public SkinnedFigure? Figure;
        public MeshInstance3D? Muffs, Item, Other;
        public double PosedAt = double.NaN, Next = double.NegativeInfinity;
        public RampAct Act;
        public float Turned;
        /// <summary>Where his node was last put for.</summary>
        public RampManPose Stood;
        public bool Placed;
    }

    private readonly List<Car> _cars = [];
    private readonly List<Man> _men = [];
    private readonly List<(RampProp Prop, MeshInstance3D Node, int By)> _props = [];
    private RampRigs? _pool;
    private readonly List<int> _toMake = [];
    // when each hold's belt or deck runs, and whether out of the aircraft
    private readonly List<(RampTask Hold, double From, double To, bool Out)> _runs = [];
    private RampTurn _turn = null!;
    private MeshInstance3D? _bar, _head;
    private Vector3[] _joints = null!;
    private Material _figures = null!, _plain = null!;
    private int _next;

    /// <summary>The ground's height over the origin at a place right and ahead of it, m; null: level.</summary>
    public Func<Vector2, float>? Ground { get; set; }
    public RampLive Live { get; private set; } = null!;
    /// <summary>
    /// The aircraft once it is pushed: its main wheels in this frame, its nose wheel's turn, radians to the right, its speed and how far it has gone; null: on
    /// its stand.
    /// </summary>
    public (RampPose At, float Wheel, float Speed, float Gone)? Pushed { get; set; }
    /// <summary>All its vehicles are made; until then nothing of it is shown.</summary>
    public bool Made => _toMake.Count == 0;
    /// <summary>For the checks: the last step on the main thread, ms; what was moved and posed in it.</summary>
    public double StepMs { get; private set; }
    public int Moved { get; private set; }
    public int Posed { get; private set; }

    public static RampView Create(RampTurn turn, RampCrew crew)
    {
        var v = Begin(new RampLive(turn, crew), null);
        while (!v.Made) v.Make();
        return v;
    }

    /// <summary>One vehicle more, or at last everything else.</summary>
    public void Make()
    {
        if (_ready is { IsCompleted: false }) return;
        if (_ready is { IsCompletedSuccessfully: false }) _ready = null;
        int i = _toMake[^1];
        if (i >= 0)
        {
            var c = _turn.Cars[i];
            var rig = _pool?.Take(c.Vehicle) ?? (_ready != null && _ready.Result.Rigs.Remove(i, out var made) ? made : RampRig.Create(c.Vehicle));
            AddChild(rig);
            _cars.Add(new Car { It = c, No = i, Rig = rig });
        }
        else if (i == -1) Rest();
        else Prop(-2 - i);
        _toMake.RemoveAt(_toMake.Count - 1);
    }

    /// <summary>The vehicles back to where they were taken from, and it away.</summary>
    public void Leave()
    {
        foreach (var c in _cars)
        {
            RemoveChild(c.Rig);
            if (_pool == null) c.Rig.Free(); else _pool.Give(c.Rig);
        }
        _cars.Clear();
        // what was made for it and not taken
        _ready?.ContinueWith(r => { if (r.IsCompletedSuccessfully) foreach (var rig in r.Result.Rigs.Values) rig.Free(); });
        QueueFree();
    }

    /// <summary>The ground under it is another: everything is put down anew.</summary>
    public void Settle()
    {
        foreach (var c in _cars) c.Still = false;
        foreach (var m in _men) m.Placed = false;
    }

    /// <summary>A vehicle's place in this node; null: it is not to be seen.</summary>
    public RampRig? RigOf(int car)
    {
        foreach (var c in _cars) if (c.No == car) return c.There ? c.Rig : null;
        return null;
    }

    /// <summary>A turnaround of which nothing is made yet: <see cref="Make"/>, piece by piece.</summary>
    public static RampView Begin(RampLive live, RampRigs? pool, Func<Func<(Dictionary<int, RampRig>, Mesh[])>, Task<(Dictionary<int, RampRig>, Mesh[])>>? aside = null)
    {
        var turn = live.Turn;
        var v = new RampView { Name = "Ramp", _turn = turn, Live = live, _pool = pool, _joints = new Vector3[RampPoser.Joints], _figures = HumanMeshBuilder.FigureMaterial(), _plain = HumanMeshBuilder.Material() };
        v.SetProcess(false);
        v.Visible = false;
        v._draws = new bool[turn.Cars.Count];
        Array.Fill(v._draws, true);
        v._toMake.Add(-1);
        for (int i = 0; i < live.Crew.Props.Count; i++) v._toMake.Add(-2 - i);
        for (int i = turn.Cars.Count - 1; i >= 0; i--)
        {
            var c = turn.Cars[i];
            if (c.Legs.Count == 0 && c.Gate != null) continue;   // it never comes out
            v._toMake.Add(i);
            foreach (var leg in c.Legs)
            {
                if (leg.Job is not { } j) continue;
                if (j.Task is RampTask.TrainForward or RampTask.TrainAft) v._runs.Add((j.Task == RampTask.TrainForward ? RampTask.HoldForward : RampTask.HoldAft, Math.Max(j.Work, leg.To + 20), j.Done, j.Full.Goes));
            }
        }
        if (aside != null) v.Prepare(aside);
        return v;
    }

    private void Rest()
    {
        var (v, turn, crew) = (this, _turn, Live.Crew);
        foreach (var m in crew.Men)
        {
            Car? car = null;
            foreach (var c in v._cars) if (c.It == m.Car) car = c;
            if (m.Car == null || car != null) v._men.Add(new Man { It = m, Look = RampLooks.Of(m.Who), Car = car, By = m.By == null ? -1 : turn.Cars.IndexOf(m.By) });
        }
        if (Live.Push != null && turn.Layout.Towbar > RampLayout.NoBar)
        {
            v._bar = v.Part(RampModels.Towbar());
            v._head = v.Part(RampModels.TowHead());
            v._bar.Visible = v._head.Visible = false;
        }
    }

    private static Mesh MeshOf(RampProp p, Fleet.AircraftType type)
    {
            return p.Thing switch
            {
                RampThing.NoseChocks => RampModels.Chocks(type.WheelRadius * 0.7f, 0.55f),
                RampThing.MainChocks => RampModels.Chocks(type.WheelRadius, 0.9f),
                RampThing.Cone => RampModels.Cone(),
                RampThing.Cable => RampModels.Hose(Authored(p.From), Authored(p.To), 0.032f, RampModels.Rubber),
                _ => RampModels.Hose(Authored(p.From), Authored(p.To), 0.05f, new Color(0.24f, 0.25f, 0.27f)),
            };

        // right, up, ahead as a mesh has it: +X left, +Z ahead
        static Vector3 Authored(Vector3 p) => p with { X = -p.X };
    }

    private void Prop(int i)
    {
        var p = Live.Crew.Props[i];
        {
            var mesh = _ready?.Result.Props[i] ?? MeshOf(p, _turn.Layout.Type);
            // a hose is drawn where it lies, everything else about its own middle
            var node = Part(mesh, p.Thing is RampThing.Hose or RampThing.Cable ? default : new Vector3(p.From.X, p.From.Y, -p.From.Z));
            node.Visible = false;
            _props.Add((p, node, p.By == null ? -1 : _turn.Cars.IndexOf(p.By)));
        }
    }

    private Task<(Dictionary<int, RampRig> Rigs, Mesh[] Props)>? _ready;

    /// <summary>What it needs beyond what lies ready in the pool, made on a worker; <see cref="Make"/> waits for it.</summary>
    private void Prepare(Func<Func<(Dictionary<int, RampRig>, Mesh[])>, Task<(Dictionary<int, RampRig>, Mesh[])>> aside)
    {
        var need = new List<(int, RampVehicle)>();
        var had = new Dictionary<RampVehicle, int>();
        foreach (int i in _toMake)
        {
            if (i < 0) continue;
            var v = _turn.Cars[i].Vehicle;
            had[v] = had.GetValueOrDefault(v) + 1;
            if (had[v] > _pool!.Has(v)) need.Add((i, v));
        }
        var (props, type) = (Live.Crew.Props, _turn.Layout.Type);
        _ready = aside(() =>
        {
            var rigs = new Dictionary<int, RampRig>();
            foreach (var (i, v) in need) rigs[i] = RampRig.Create(v);
            var meshes = new Mesh[props.Count];
            for (int i = 0; i < meshes.Length; i++) meshes[i] = MeshOf(props[i], type);
            return (rigs, meshes);
        });
    }

    private MeshInstance3D Part(Mesh mesh, Vector3 at = default)
    {
        var n = new MeshInstance3D { Mesh = mesh, MaterialOverride = _plain, Position = at };
        AddChild(n);
        return n;
    }

    private float High(Vector2 at) => Ground?.Invoke(at) ?? 0;

    /// <summary>A place on the apron as a node's, lying on the ground between its axles.</summary>
    private Transform3D Place(in RampPose p, float length) => Lay(p, length, Ground);

    /// <summary>A pose on the ground of its plane, X right and −Z ahead.</summary>
    internal static Transform3D Lay(in RampPose p, float length, Func<Vector2, float>? ground)
    {
        if (ground == null) return new Transform3D(new Basis(Vector3.Up, -p.Heading), new Vector3(p.At.X, 0, -p.At.Y));
        var at = new Vector3(p.At.X, ground(p.At), -p.At.Y);
        var (front, right) = (p.At + p.Ahead * length, p.At + p.Right);
        var ahead = (new Vector3(front.X, ground(front), -front.Y) - at).Normalized();
        var side = new Vector3(right.X, ground(right), -right.Y) - at;
        var up = side.Cross(ahead).Normalized();
        return new Transform3D(new Basis(ahead.Cross(up).Normalized(), up, -ahead), at);
    }

    /// <summary>For <c>--rampcheck</c>: where the time goes, over all stands.</summary>
    internal static bool Measures;
    internal static double DriveMs, PoseMs;
    internal static long PoseBytes;

    /// <param name="t">Seconds as the turn counts them: after on blocks, or before off blocks.</param>
    public void Show(double t, Vector3 eye, float delta)
    {
        Live.Step(t, null);
        Show(eye, delta);
    }

    private double ClockOf(int by) => by < 0 ? Live.Crewed : Live.At(by);

    /// <summary>Vehicles within the first of the eye are whole, beyond the second a plain one stands for them (<see cref="RampFleet"/>), unless they are raised, m; 0: all are.</summary>
    public (float In, float Out) WholeM { get; set; }
    /// <summary>Whether a vehicle is out for this turnaround; else it is parked, or out for another one. Null: all are.</summary>
    public Func<int, bool>? Mine { get; set; }
    /// <summary>Whether a vehicle is drawn here.</summary>
    public bool Draws(int car) => Made && _draws[car];
    private bool[] _draws = [];

    /// <summary>Everything where its clock has it (<see cref="Live"/>).</summary>
    /// <param name="eye">The camera in this node's frame.</param>
    public void Show(Vector3 eye, float delta)
    {
        long from = Stopwatch.GetTimestamp();
        (Moved, Posed) = (0, 0);
        bool seen = Made && new Vector2(eye.X, eye.Z).Length() < SeenM && !Live.Over;
        if (Visible != seen) { Visible = seen; foreach (var c in _cars) c.Still = false; }
        if (seen)
        {
            foreach (var c in _cars)
            {
                if (WholeM.Out > 0) Near(c, eye);
                Drive(c, Live.At(c.No), delta);
            }
            if (Measures) DriveMs += Stopwatch.GetElapsedTime(from).TotalMilliseconds;
            Bar(Live.Crewed);
            foreach (var (p, node, by) in _props)
            {
                double t = ClockOf(by);
                bool there = t >= p.Since && t < p.Until;
                if (node.Visible != there) node.Visible = there;
            }
            Crew(eye);
        }
        StepMs = Stopwatch.GetElapsedTime(from).TotalMilliseconds;
    }

    // ---- vehicles -------------------------------------------------------------------------------------

    private void Near(Car c, Vector3 eye)
    {
        float off = new Vector2(c.At.At.X - eye.X, -c.At.At.Y - eye.Z).Length();
        bool whole = (c.Up > 0 || off < (c.Whole ? WholeM.Out : WholeM.In)) && Mine?.Invoke(c.No) != false;
        if (whole != c.Whole) (c.Whole, c.Still) = (whole, false);
        _draws[c.No] = whole;
    }

    private void Drive(Car c, double t, float delta)
    {
        var leg = c.It.LegAt(t);
        c.Moved = false;
        bool same = ReferenceEquals(leg, c.Leg);
        // it stands, and did already when it was last looked at: only what it does is left
        bool stands = leg == null || t >= leg.To;
        if (c.Still && same && stands && leg?.Job == null) return;
        bool away = c.It.Away(t);
        c.There = !away;
        if (c.Rig.Visible != (c.There && c.Whole)) c.Rig.Visible = c.There && c.Whole;
        if (away) { (c.Leg, c.Still, c.S) = (leg, stands, 0); return; }
        var size = RampKit.Of(c.It.Vehicle);
        var pushed = ReferenceEquals(leg, Live.Push) && stands && leg != null ? Pushed : null;
        if (!(c.Still && same && stands) || pushed != null)
        {
            Moved++;
            var (pose, v, s, _) = c.It.At(t);
            if (pushed is { } p) pose = RampPush.Tug(_turn.Layout.Type, _turn.Layout.Towbar, p.At, p.Wheel);
            var at = Place(pose, size.Front);
            c.Rig.Transform = at;
            (c.At, c.Moved) = (pose, true);
            if (c.Rig.Carts.Count > 0 && c.Whole)
            {
                var back = at.AffineInverse();
                for (int i = 0; i < c.Rig.Carts.Count; i++) c.Rig.Carts[i].Transform = back * Place(RampCar.Cart(size, leg, pose, s, i), size.CartLength / 2);
            }
            // the wheels go round by the way made; looked at afresh they are as they are
            float made = s - (same ? c.S : 0);
            if (made is > 0 and < 5) c.Rolled += v < 0 ? -made : made;
            c.S = s;
            float bend = leg == null || stands ? c.Bend : leg.Way.BendAt(s);
            c.Bend = Mathf.MoveToward(c.Bend, bend, delta * 0.12f);
        }
        (c.Leg, c.Still) = (leg, stands);

        float up = 0, lift = 0;
        bool works = false, outward = false;
        int full = 0;
        if (leg?.Job is { } job)
        {
            if (stands && leg.Stop is { } stop && stop.Vehicle is RampVehicle.BeltLoader or RampVehicle.ContainerLoader or RampVehicle.Catering)
            {
                (up, lift) = (c.It.Raised(t), leg.Stop!.Point.Y);
                foreach (var r in _runs) if (r.Hold == job.Task && up >= 1 && t >= r.From && t < r.To) (works, outward) = (true, r.Out);
            }
            // cart after cart is loaded, or emptied
            float done = (float)Math.Clamp((t - job.Work) / Math.Max(1, job.Done - job.Work), 0, 1);
            full = job.Full.Goes ? (int)(done * size.Carts + 0.01f) : job.Full.Comes ? size.Carts - (int)(done * size.Carts + 0.01f) : 0;
        }
        else if (leg != null && size.Carts > 0)
        {
            int k = c.It.Legs.IndexOf(leg);
            if (k > 0 && c.It.Legs[k - 1].Job is { Full.Goes: true }) full = size.Carts;
        }
        c.Up = up;
        if (!c.Whole) return;
        c.Rig.Show(new RampShow(c.Rolled, c.Bend, lift, up, works, outward, full), t);
    }

    /// <summary>The bar lies at the nose wheel from when the tug sets out for it, and goes with the aircraft.</summary>
    private void Bar(double t)
    {
        if (_bar == null || _head == null) return;
        bool there = t >= Live.Push!.From && !Live.Over;
        if (_bar.Visible != there) _bar.Visible = _head.Visible = there;
        if (!there) return;
        var type = _turn.Layout.Type;
        float length = _turn.Layout.Towbar;
        // from the tug, which looks back at the aircraft, to the wheel; once let go it goes home before the tug
        Transform3D tug;
        if (_turn.Cars[Live.Tug] is var car && !double.IsNaN(Live.Pushed) && car.LegAt(t) != Live.Push)
            tug = Place(car.At(t).Pose.Move(RampKit.Of(car.Vehicle).Front), 1);
        else
        {
            var (at, wheel, _, _) = Pushed ?? (new RampPose(Vector2.Zero, 0), 0f, 0f, 0f);
            var nose = new RampPose(at.Move(type.Wheelbase).At, RampPose.Wrap(at.Heading + wheel));
            tug = Place(nose.Move(length).Flipped(), 1);
        }
        _bar.Transform = tug * new Transform3D(Basis.FromScale(new Vector3(1, 1, length - 0.36f)), Vector3.Zero);
        _head.Transform = tug * new Transform3D(Basis.Identity, new Vector3(0, 0, -(length - 0.02f)));
    }

    // ---- people ---------------------------------------------------------------------------------------

    private bool _crewOut = true;

    private void Crew(Vector3 eye)
    {
        // too far for anybody to be seen: they are put away once
        bool near = new Vector2(eye.X, eye.Z).Length() < PeopleM + CrewM && !Nobody;
        if (!near && !_crewOut) return;
        _crewOut = near;
        // in the world so many a frame over all stands
        ulong frame = Engine.GetProcessFrames();
        if (_posedAt != frame) (_posedAt, _posesLeft) = (frame, PosesPerFrame + 1);
        int left = _pool == null ? PosesPerFrame : Math.Min(PosesPerFrame, _posesLeft);
        int had = left;
        for (int k = 0; k < _men.Count; k++)
        {
            var m = _men[(k + _next) % _men.Count];
            double t = ClockOf(m.By);
            // who is not there, or only stands farther off, is looked at now and then
            if (near && t < m.Next && t > m.Next - 0.5) continue;
            m.Next = double.NegativeInfinity;
            var at = !near ? null : m.It.Speaks && Live.Gone ? Pushed is { } gone ? Live.Escort(gone.At, gone.Speed, gone.Gone) : null
                : m.It.At(t, m.Car is { There: true } its ? its.At : null);
            bool there = at is { } q && new Vector3(q.At.X, 0, -q.At.Y).DistanceSquaredTo(eye) < PeopleM * PeopleM && (m.Car == null || m.Car.There);
            if (!there || at is not { } p)
            {
                if (m.Figure is { Visible: true }) m.Figure.Visible = false;
                (m.PosedAt, m.Placed) = (double.NaN, false);
                if (near && !(m.It.Speaks && Live.Gone)) m.Next = t + 0.2;
                continue;
            }
            bool plate = p.Up > 0, aboard = plate || p.Act is RampAct.Seat or RampAct.Operate;
            float far = new Vector3(p.At.X, 1, -p.At.Y).DistanceTo(eye);
            bool new_ = double.IsNaN(m.PosedAt) || m.Act != p.Act;
            double every = p.Act switch { RampAct.Walk or RampAct.Beckon or RampAct.Load => far < 15 ? 0 : far < 35 ? 1 / 30.0 : far < 70 ? 1 / 12.0 : 1 / 6.0, _ => far < 15 ? 1 / 20.0 : far < 35 ? 1 / 8.0 : far < 70 ? 1 / 2.0 : 2 };
            float turned = m.Turned;
            // in the world one new figure a frame over all stands, and his look from a worker
            if (_pool != null && !RampLooks.Ready(m.Look, RampPoser.GripOf(p.Act, plate))) continue;
            if (_pool != null && m.Figure == null)
            {
                if (_figureAt == Engine.GetProcessFrames()) continue;
                _figureAt = Engine.GetProcessFrames();
            }
            if (left > 0 && (new_ || Math.Abs(t - m.PosedAt) >= every))
            {
                left--;
                if (left == 0) _next = (k + _next + 1) % _men.Count;
                Pose(m, p, t, plate);
            }
            if (m.Figure is not { } f) continue;
            if (_pool != null && m.Muffs is { } muffs && muffs.Visible != far < MuffsM) muffs.Visible = !muffs.Visible;
            // who stands where he stood is left there
            if (m.Placed && m.Stood == p && turned == m.Turned && !(aboard && m.Car is { Moved: true }))
            {
                if (!aboard && far > 30 && p.Act is not (RampAct.Walk or RampAct.Beckon or RampAct.Load)) m.Next = t + 0.15;
                continue;
            }
            (m.Stood, m.Placed) = (p, true);
            // on a vehicle he goes with it, on foot he stands on the ground
            Transform3D node;
            if (aboard && m.Car is { } car)
            {
                var on = car.Rig.Transform;
                var off = p.At - car.At.At;
                node = new Transform3D(on.Basis, new Vector3(p.At.X, on.Origin.Y, -p.At.Y));
                if (off != Vector2.Zero) node.Origin.Y += on.Basis.Column2.Y * off.Dot(new Vector2(on.Basis.Column2.X, -on.Basis.Column2.Z));
                if (p.Act != RampAct.Seat) node = new Transform3D(new Basis(Vector3.Up, -p.Facing), node.Origin + Vector3.Up * car.Rig.Stand);
            }
            else node = new Transform3D(new Basis(Vector3.Up, -p.Facing + m.Turned), new Vector3(p.At.X, High(p.At), -p.At.Y));
            f.Transform = node.ScaledLocal(Vector3.One * (p.Act is RampAct.Seat ? 1 : RampLooks.Scale(m.Look)));
            if (f.Visible == double.IsNaN(m.PosedAt)) f.Visible = !f.Visible;
        }
        _posesLeft -= had - left;
    }

    private static ulong _figureAt = ulong.MaxValue, _posedAt = ulong.MaxValue;
    private static int _posesLeft;
    /// <summary>His ear muffs are not to be seen from further, m.</summary>
    private const float MuffsM = 35;
    /// <summary>For the measuring: nobody is drawn or posed.</summary>
    internal static bool Nobody;

    private void Pose(Man m, in RampManPose p, double t, bool plate)
    {
        Posed++;
        long from = Measures ? Stopwatch.GetTimestamp() : 0, had = Measures ? GC.GetAllocatedBytesForCurrentThread() : 0;
        var grip = RampPoser.GripOf(p.Act, plate);
        if (m.Figure is not { } f)
        {
            m.Figure = f = new SkinnedFigure { Name = "Crew", MaterialOverride = _figures };
            AddChild(f);
            m.Muffs = Held(f, RampModels.Muffs());
            m.Muffs.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        }
        f.Show(RampLooks.Skin(m.Look, grip));
        bool drives = p.Act == RampAct.Seat && m.Car != null, belt = m.Car?.It.Vehicle == RampVehicle.BeltLoader;
        float cart = 1;
        bool outward = false;
        if (p.Act == RampAct.Load && m.Car is { } car)
        {
            var to = car.At.At - p.At;
            var facing = new RampPose(p.At, p.Facing);
            cart = to.Dot(facing.Right) > 0 ? -1 : 1;
            outward = car.Leg?.Job?.Full.Goes ?? false;
        }
        var hands = RampPoser.Pose(f, p, m.It.Who, t, _joints, drives ? belt ? RampModels.BeltSeat : RampModels.TractorSeat : null, drives && m.It.Seat.X < 0,
            drives ? -MathF.Atan(m.Car!.Bend * 1.7f) * 3 : 0, plate, cart, outward);
        m.Turned = hands.Turned;
        (m.PosedAt, m.Act) = (t, p.Act);
        // the cups on his ears: the head's own frame, whose Y is as long as the head
        if (f.HasHead)
        {
            var head = f.HeadPose;
            m.Muffs!.Transform = new Transform3D(head.Basis.Orthonormalized(), head.Origin);
        }
        Thing(ref m.Item, f, hands.Wands || hands.Trolley || hands.Bag, hands.Wands ? RampModels.Wand() : hands.Trolley ? RampModels.Trolley() : hands.Bag ? RampModels.Bag(m.It.Who % 3) : null, hands.Item);
        Thing(ref m.Other, f, hands.Wands, hands.Wands ? RampModels.Wand() : null, hands.Other);
        if (Measures) (PoseMs, PoseBytes) = (PoseMs + Stopwatch.GetElapsedTime(from).TotalMilliseconds, PoseBytes + GC.GetAllocatedBytesForCurrentThread() - had);
    }

    private MeshInstance3D Held(Node3D by, Mesh mesh)
    {
        var n = new MeshInstance3D { Mesh = mesh, MaterialOverride = _plain };
        by.AddChild(n);
        return n;
    }

    /// <summary>A shared mesh in somebody's hands, or nothing.</summary>
    private void Thing(ref MeshInstance3D? node, SkinnedFigure f, bool there, Mesh? mesh, in Transform3D at)
    {
        if (!there) { if (node is { Visible: true }) node.Visible = false; return; }
        node ??= Held(f, mesh!);
        if (node.Mesh != mesh) node.Mesh = mesh;
        node.Transform = at;
        if (!node.Visible) node.Visible = true;
    }

    // ---- to look at -----------------------------------------------------------------------------------

    /// <summary>A stand with its aircraft at a moment of a turnaround, standing still.</summary>
    public static Node3D Still(string code, bool bridge, double minutes, double at)
    {
        var type = Fleet.AircraftTypes.For(code)!;
        var gives = new RampStand(bridge, Hydrant: bridge);
        var yard = RampYard.Empty((Terrain.Format.Airports.AircraftCode)(int)type.Size, gives);
        var turn = RampTurn.Of(yard, yard.Layout(type, gives), RampStay.Of(type, minutes));
        var view = Create(turn, RampCrew.Of(turn));
        var rig = AirlinerRig.CreateFleet(type, Fleet.AirlineSchemes.Plain);
        rig.Snap(new AirlinerLook { Gear = 1f, Doors = 0 });
        view.AddChild(rig);
        // (who is posed waits his turn, and there are as many as they are)
        for (int i = 0; i < 12; i++) view.Show(at + i * 0.001, Vector3.Zero, 1);
        // (the viewer draws meshes as they are, without bones)
        foreach (var m in view._men)
        {
            if (m.Figure is not { } f) continue;
            var still = ModelViewer.Shaded(f.Baked(), figure: true);
            (still.Transform, still.Visible) = (f.Transform, f.Visible);
            foreach (var held in new[] { m.Muffs, m.Item, m.Other })
                if (held != null) { f.RemoveChild(held); still.AddChild(held); }
            view.AddChild(still);
            view.RemoveChild(f);
            f.Free();
            m.Figure = null;
        }
        return view;
    }

    [Showcase("Airport")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseStand()
    {
        yield return ("Ramp: a stand, waiting for the aircraft", () => Still("A320", false, 50, -20));
        yield return ("Ramp: a stand, chocks on", () => Still("A320", false, 50, 33));
        yield return ("Ramp: a stand at work", () => Still("A320", false, 50, 9 * 60));
        yield return ("Ramp: a stand with a bridge at work", () => Still("A320", true, 50, 14 * 60));
        yield return ("Ramp: a wide aircraft's stand at work", () => Still("A333", true, 90, 14 * 60));
        yield return ("Ramp: a stand before pushback", () => Still("A320", false, 50, 50 * 60 - 20));
        foreach (var act in Enum.GetValues<RampAct>())
            if (act != RampAct.Trolley) yield return ($"Ramp crew: {act}", () => One(act));
        yield return ("Ramp crew: with a trolley", () => One(RampAct.Walk, plate: true));
    }

    /// <summary>One of a crew doing something, twice: at two moments of it, on what he sits at.</summary>
    private static Node3D One(RampAct act, bool plate = false)
    {
        var root = new Node3D();
        var joints = new Vector3[RampPoser.Joints];
        for (int i = 0; i < 2; i++)
        {
            var place = new Node3D { Position = new Vector3((i - 0.5f) * (act == RampAct.Seat ? 4.5f : 1.8f), 0, 0) };
            root.AddChild(place);
            bool belt = act == RampAct.Seat && i == 1;
            if (act == RampAct.Seat) place.AddChild(RampRig.Create(belt ? RampVehicle.BeltLoader : RampVehicle.BagTrain));
            foreach (int side in act == RampAct.Seat && !belt ? new[] { -1, 1 } : [-1])
            {
                int look = act is RampAct.Beckon or RampAct.Cross or RampAct.Headset or RampAct.Low ? i : 2 + i + side + 1;
                var f = new SkinnedFigure();
                f.Show(RampLooks.Skin(look, RampPoser.GripOf(act, plate)));
                double t = act == RampAct.Load ? 100.35 + i * 1.75 : 100 + i * 0.92;
                var pose = new RampManPose(default, 0, 0, act, act == RampAct.Walk ? 1.2f : 0, 0.3f + i * 0.35f);
                var h = RampPoser.Pose(f, pose, 0, t, joints, act == RampAct.Seat ? belt ? RampModels.BeltSeat : RampModels.TractorSeat : null, side < 0, 0.3f, plate);
                var body = new Node3D { Rotation = new Vector3(0, h.Turned, 0) };
                if (act == RampAct.Seat) body.Position = belt ? new Vector3(-0.79f, 0, -1.6f) : new Vector3(side * 0.36f, 0, -0.34f);
                body.AddChild(ModelViewer.Shaded(f.Baked(), figure: true));
                void Has(Mesh mesh, Transform3D at) { var n = ModelViewer.Shaded(mesh); n.Transform = at; body.AddChild(n); }
                Has(RampModels.Muffs(), new Transform3D(f.HeadPose.Basis.Orthonormalized(), f.HeadPose.Origin));
                if (h.Wands) { Has(RampModels.Wand(), h.Item); Has(RampModels.Wand(), h.Other); }
                if (h.Trolley) Has(RampModels.Trolley(), h.Item);
                if (h.Bag) Has(RampModels.Bag(i), h.Item);
                f.Free();
                place.AddChild(body);
            }
        }
        return root;
    }
}
