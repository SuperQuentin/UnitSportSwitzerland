using Godot;
using UnitSport.Core;
using UnitSport.Styles;

namespace UnitSport.World.Coasters;

/// <summary>
/// A coaster standing in the world (#2585, docs/notes/world/coasters.md): its track, supports and station, its trains, and the
/// questions a rider asks of it. The trains follow <see cref="CoasterTimetable"/> on the shared sim clock, so every peer has them
/// at the same place and nothing is sent. The node's own frame is the layout's (x east, y up, z south); everything under it moves
/// with it when the origin does. A server makes one too, without the drawing, for its bots.
/// </summary>
public partial class CoasterRide : Node3D
{
    public static CoasterRide? Instance { get; private set; }

    /// <summary>The shared clock the trains run on; <c>--coastercheck</c>, alone offline, sets it on to the moment it wants to see.</summary>
    public static double Now => Net.ClockSync.SimNow + Shift;
    internal static double Shift;

    /// <summary>Seconds of the stop with the lap bars shut at its end: nobody gets in or out any more.</summary>
    public const double ShutBefore = 4;
    /// <summary>Seconds after the stop before the bars open.</summary>
    private const double OpenAfter = 0.6, BarSeconds = 0.9;

    /// <summary>How far off the struts and the seats are drawn, m.</summary>
    private const float DetailRange = 420f;

    private readonly bool _draw;
    private Node3D[][] _cars = [];
    private MeshInstance3D[][] _bars = [];
    private readonly float[] _barAt = new float[8];
    private Transform3D _station;
    private float _top;
    private ulong _placedAt = ulong.MaxValue;
    private double _now;
    private readonly Label3D[] _boards = new Label3D[2];
    private int _boardShown = int.MinValue;

    /// <summary>False on a server: the trains run, nothing is drawn.</summary>
    public bool Drawn => _draw;

    public string Title { get; }
    public CoasterTrack Track { get; }
    public CoasterTimetable Timetable { get; }
    public int Seats => Timetable.Run.Train.Seats;
    public int CarsPerTrain => Timetable.Run.Train.Cars;

    /// <summary>Blue Fire, its launch's start at <paramref name="at"/> in the world, the layout's east along <paramref name="east"/>.</summary>
    public CoasterRide(Vector3 at, Vector3 east, bool draw)
    {
        Name = "BlueFire";
        Title = "Blue Fire";
        Track = BlueFire.Track;
        Timetable = BlueFire.Timetable;
        _draw = draw;
        var x = (east with { Y = 0 }).Normalized();
        Transform = new Transform3D(new Basis(x, Vector3.Up, x.Cross(Vector3.Up)), at);
    }

    public CoasterRide() : this(Vector3.Zero, Vector3.Right, false) { }

    /// <summary>Where the fun world's stands (#2585): west of the avenue, north of the boulevard.</summary>
    public static CoasterRide InFunWorld(WorldOrigin origin, bool draw)
    {
        const double x = -58, y = 292;
        var at = origin.ToWorld(Fun.FunWorld.At(x, y, 0));
        return new CoasterRide(at, origin.ToWorld(Fun.FunWorld.At(x + 100, y, 0)) - at, draw);
    }

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    public override void _Ready()
    {
        double stop = Timetable.Run.Station;
        _station = CoasterStation.Frame(Track, stop);
        _top = CoasterStation.Top(Track, stop);
        float rail = Track.At(stop).At.Y - Track.Heart;
        var body = new StaticBody3D { Name = "Solid", CollisionMask = 0 };
        body.AddChild(new CollisionShape3D { Shape = new ConcavePolygonShape3D { Data = CoasterMeshBuilder.Solid(Track, BlueFire.Supports, _station, _top, rail), BackfaceCollision = true } });
        AddChild(body);
        var train = Timetable.Run.Train;
        _cars = new Node3D[Timetable.Trains][];
        _bars = new MeshInstance3D[Timetable.Trains][];
        for (int t = 0; t < _cars.Length; t++)
        {
            _cars[t] = new Node3D[train.Cars];
            _bars[t] = new MeshInstance3D[train.Cars * 2];
            for (int c = 0; c < train.Cars; c++) AddChild(_cars[t][c] = new Node3D { Name = $"Train{t}Car{c}" });
        }
        if (_draw) Draw(rail);
        Place();
    }

    private MeshInstance3D Part(Node parent, string name, Mesh mesh, float range = 0, Material? material = null)
    {
        var node = new MeshInstance3D { Name = name, Mesh = mesh, MaterialOverride = material ?? StyleKit.Material(MaterialRole.Prop), VisibilityRangeEnd = range };
        parent.AddChild(node);
        return ZoomRanges.Track(node);
    }

    private void Draw(float rail)
    {
        // in lengths, so that what is out of view is not drawn
        const int lengths = 8;
        for (int i = 0; i < lengths; i++)
        {
            double from = Track.Length * i / lengths, to = Track.Length * (i + 1) / lengths;
            Part(this, $"Track{i}", CoasterMeshBuilder.Track(Track, from, to, struts: false));
            Part(this, $"Struts{i}", CoasterMeshBuilder.Track(Track, from, to, struts: true), DetailRange);
        }
        Part(this, "Supports", CoasterMeshBuilder.Supports(BlueFire.Supports).Build());
        Part(this, "Drives", CoasterMeshBuilder.Drives(Track, BlueFire.Zones), DetailRange);
        Part(this, "Station", CoasterMeshBuilder.Station(_top, rail)).Transform = _station;
        Part(this, "Lamps", CoasterMeshBuilder.Lamps(Track, BlueFire.Zones[0], _station, _top), material: CoasterMeshBuilder.GlowMaterial()).CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        // its name and the next departure over the ramp
        float x = CoasterStation.RampOuter + 0.7f;
        var turn = new Basis(Vector3.Up, Mathf.Pi / 2);
        for (int side = 0; side < 2; side++)
        {
            // one for those who come up, one for those on the platform: a label's back reads mirrored
            var board = new Label3D { Name = $"Board{side}", FontSize = 72, PixelSize = 0.006f, OutlineSize = 10, DoubleSided = false, VisibilityRangeEnd = 120 };
            board.Transform = _station * new Transform3D(new Basis(Vector3.Up, side == 0 ? Mathf.Pi / 2 : -Mathf.Pi / 2), new Vector3(x, CoasterStation.RoofHigh - 0.35f, 0));
            AddChild(_boards[side] = ZoomRanges.Track(board));
        }
        AddChild(new Label3D { Name = "Sign", Text = "BLUE FIRE", FontSize = 220, PixelSize = 0.007f, OutlineSize = 24, DoubleSided = false, Modulate = new Color(0.35f, 0.85f, 1f), Transform = _station * new Transform3D(turn, new Vector3(x, CoasterStation.RoofHigh + 1.15f, 0)) });

        var spec = Timetable.Run.Train;
        var bars = CoasterCar.Bars();
        var middle = CoasterCar.Body(spec.CarPitch, Track.Heart, false, false);
        for (int t = 0; t < _cars.Length; t++)
        {
            for (int c = 0; c < spec.Cars; c++)
            {
                bool first = c == 0, last = c == spec.Cars - 1;
                Part(_cars[t][c], "Body", first || last ? CoasterCar.Body(spec.CarPitch, Track.Heart, first, last) : middle);
                for (int row = 0; row < 2; row++)
                {
                    var bar = Part(_cars[t][c], $"Bars{row}", bars, DetailRange);
                    bar.Position = CoasterCar.BarPivot(row);
                    _bars[t][c * 2 + row] = bar;
                }
            }
            _cars[t][spec.Cars / 2].AddChild(new CoasterSounds(this, t));
        }
    }

    public override void _Process(double delta) => Place();

    /// <summary>The trains where the clock has them, once a frame, whoever asks first (a rider's camera, or the node's own turn).</summary>
    public void Place()
    {
        ulong frame = Engine.GetProcessFrames();
        if (_placedAt == frame) return;
        _placedAt = frame;
        _now = Now;
        for (int t = 0; t < _cars.Length; t++)
        {
            var (s, _) = Timetable.At(t, _now);
            for (int c = 0; c < _cars[t].Length; c++) _cars[t][c].Transform = CarAt(s, c);
            if (!_draw) continue;
            float open = BarsOpen(t);
            if (open == _barAt[t]) continue;
            _barAt[t] = open;
            var turn = new Basis(Vector3.Right, CoasterCar.BarOpen * Mathf.SmoothStep(0f, 1f, open));
            foreach (var bar in _bars[t]) bar.Basis = turn;
        }
        if (_boards[0] != null) ShowBoard();
    }

    private void ShowBoard()
    {
        var (train, left) = Timetable.Next(_now);
        bool boarding = Timetable.InStation(train, _now) && left > ShutBefore;
        int shown = (int)Math.Ceiling(left) * (boarding ? 1 : -1);
        if (shown == _boardShown) return;
        _boardShown = shown;
        string text = boarding ? $"Boarding: leaves in {(int)Math.Ceiling(left - ShutBefore)} s" : $"Next departure in {(int)Math.Ceiling(left)} s";
        foreach (var board in _boards)
        {
            board.Text = text;
            board.Modulate = boarding ? new Color(0.45f, 1f, 0.6f) : new Color(1f, 0.85f, 0.5f);
        }
    }

    private Transform3D CarAt(double s, int car)
    {
        var f = Track.At(s + Timetable.Run.Train.CarOffset(car));
        return new Transform3D(f.Basis, f.At);
    }

    /// <summary>A train's lap bars: 0 shut, 1 open.</summary>
    private float BarsOpen(int train)
    {
        double phase = Timetable.Phase(train, _now), left = Timetable.Dwell - phase;
        if (left < 0) return 0;
        return (float)Math.Clamp(Math.Min((phase - OpenAfter) / BarSeconds, (left - ShutBefore) / BarSeconds + 1), 0, 1);
    }

    // ---- for riders (and the server's bots) ------------------------------------------------------------

    public static int TrainOf(int seat) => (seat - 1) / 64;
    public static int SeatOf(int seat) => (seat - 1) % 64;
    /// <summary>A train and a seat of it as the one number a rider replicates (0: none).</summary>
    public static int Code(int train, int seat) => 1 + train * 64 + seat;

    public bool Has(int code) => code > 0 && TrainOf(code) < Timetable.Trains && SeatOf(code) < Seats;

    /// <summary>The train a body could get into or out of now, its bars open; -1 for none.</summary>
    public int Boarding()
    {
        double now = Now;
        for (int t = 0; t < Timetable.Trains; t++)
            if (Timetable.Phase(t, now) is var p && p > OpenAfter + BarSeconds && p < Timetable.Dwell - ShutBefore) return t;
        return -1;
    }

    /// <summary>Seconds until a train next stands in the station with its bars open.</summary>
    public double UntilBoarding()
    {
        if (Boarding() >= 0) return 0;
        double now = Now, best = double.MaxValue;
        for (int t = 0; t < Timetable.Trains; t++)
        {
            double wait = OpenAfter + BarSeconds - Timetable.Phase(t, now);
            best = Math.Min(best, wait > 0 ? wait : wait + Timetable.Cycle);
        }
        return best;
    }

    public bool OnPlatform(Vector3 world) => CoasterStation.OnPlatform(_station.AffineInverse() * (GlobalTransform.AffineInverse() * world), _top);

    /// <summary>The nearest seat of <paramref name="train"/> to <paramref name="world"/> that <paramref name="taken"/> does not say is another's; -1 when full.</summary>
    public int NearestSeat(int train, Vector3 world, Func<int, bool> taken)
    {
        int best = -1;
        float nearest = float.MaxValue;
        for (int seat = 0; seat < Seats; seat++)
        {
            if (taken(Code(train, seat))) continue;
            float d = SeatFrame(Code(train, seat)).Origin.DistanceSquaredTo(world);
            if (d < nearest) (nearest, best) = (d, seat);
        }
        return best;
    }

    /// <summary>The car a seat is on: a rider's figure is its child, so it moves with it exactly.</summary>
    public Node3D CarOf(int code) => _cars[TrainOf(code)][SeatOf(code) / CoasterCar.SeatsPerCar];

    /// <summary>The seat in the world by the clock now: the origin at the rider's hip, -Z ahead, up the rider's own.</summary>
    public Transform3D SeatFrame(int code) => GlobalTransform * SeatIn(code, Now);

    private Transform3D SeatIn(int code, double now)
    {
        int seat = SeatOf(code);
        return CarAt(Timetable.At(TrainOf(code), now).S, seat / CoasterCar.SeatsPerCar).TranslatedLocal(CoasterCar.Hip(seat % CoasterCar.SeatsPerCar));
    }

    /// <summary>The rider's eye as drawn this frame.</summary>
    public Transform3D EyeFrame(int code, float lift = 0f)
    {
        Place();
        return CarOf(code).GlobalTransform.TranslatedLocal(CoasterCar.Eye(SeatOf(code) % CoasterCar.SeatsPerCar, lift));
    }

    /// <summary>A camera's place behind the train, on the track's own frame a little way back, turned round the train by <paramref name="yaw"/> and <paramref name="pitch"/>.</summary>
    public Transform3D ChaseFrame(int code, float yaw, float pitch)
    {
        Place();
        var car = CarOf(code).Transform;
        double s = Timetable.At(TrainOf(code), _now).S + Timetable.Run.Train.CarOffset(SeatOf(code) / CoasterCar.SeatsPerCar);
        // the frame it follows trails the car, so a roll is seen coming
        var behind = Track.At(s - 5).Basis.GetRotationQuaternion();
        var turn = new Basis(behind) * new Basis(Vector3.Up, yaw) * new Basis(Vector3.Right, pitch - 0.16f);
        return GlobalTransform * new Transform3D(turn, car.Origin + turn * new Vector3(0, 1.0f, 8.5f));
    }

    public Vector3 Velocity(int code)
    {
        var (s, v) = Timetable.At(TrainOf(code), Now);
        return GlobalBasis * (Track.At(s + Timetable.Run.Train.CarOffset(SeatOf(code) / CoasterCar.SeatsPerCar)).Forward * (float)v);
    }

    /// <summary>What a rider feels in its seat now.</summary>
    public FeltG Felt(int code)
    {
        double ride = Timetable.Phase(TrainOf(code), Now) - Timetable.Dwell;
        return ride > 0 ? Timetable.Run.Felt(ride, SeatOf(code) / 2) : new FeltG(1, 0, 0);
    }

    /// <summary>Where a rider who gets out of a seat stands on the platform, and the way it faces there.</summary>
    public (Vector3 At, float Yaw) GetOut(int code)
    {
        var seat = _station.AffineInverse() * (GlobalTransform.AffineInverse() * SeatFrame(code).Origin);
        var to = GlobalBasis * _station.Basis.X;
        return (GlobalTransform * (_station * CoasterStation.Beside(seat.Z, _top)), Mathf.Atan2(-to.X, -to.Z));
    }

    /// <summary>A place on the platform to stand and wait, for the checks.</summary>
    public Vector3 PlatformSpot(float along) => GlobalTransform * (_station * CoasterStation.Beside(along, _top));

    /// <summary>The ramp's landing, level with the platform.</summary>
    public Vector3 Landing => GlobalTransform * (_station * new Vector3((CoasterStation.Outer + CoasterStation.RampOuter) / 2, _top, CoasterStation.RampTop + 1.4f));

    /// <summary>The foot of the ramp, facing up it, for the checks and shots.</summary>
    public Vector3 RampFoot => GlobalTransform * (_station * new Vector3((CoasterStation.Outer + CoasterStation.RampOuter) / 2, 0.1f, CoasterStation.RampFoot - 1f));
}
