using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Avatar;
using UnitSport.Player;
using V2 = Godot.Vector2;
using V3 = Godot.Vector3;

namespace UnitSport.Airports.Ramp;

/// <summary>
/// The ramp's vehicles that one drives (#3163): the bodies of the planned ones (<see cref="RampModels"/>) with a cab one sits in, made by one function from a
/// few measures, and a game cockpit in it (<see cref="HeavyCabin"/>). Authored as those are, from the rear axle's middle; the rig's origin is the centre of mass.
/// </summary>
public static partial class RampModels
{
    /// <summary>
    /// A cab with room in it, authored from the rear axle: its back wall and the foot of its screen, its underside, floor, belt, the top of its glass and its
    /// roof, how far the screen leans back up there, half its breadth at the doors and at the glass.
    /// </summary>
    private readonly record struct CabShape(float Back, float Face, float Low, float Floor, float Belt, float Head, float Roof, float Lean, float Half, float GlassHalf, bool RearGlass, float Post = float.NaN)
    {
        public const float Wall = 0.07f, Pillar = 0.1f;
        public float FaceAt(float y) => y <= Belt ? Face : Face - Lean * (y - Belt) / (Roof - Belt);
    }

    private static readonly CabShape
        EngineCab = new(5.82f, 8.85f, 1.44f, 1.58f, 2.0f, 3.12f, 3.35f, 0.45f, 1.45f, 1.45f, false, 7.3f),
        PloughCab = new(3.9f, 5.92f, 0.86f, 1.16f, 1.86f, 2.7f, 2.85f, 0.24f, 1.22f, 1.22f, true),
        CarCab = new(0.78f, 2.85f, 0.44f, 0.5f, 1.1f, 1.7f, 1.78f, 0.7f, 0.9f, 0.83f, true);

    /// <summary>Which of the ramp's vehicles a driven one is.</summary>
    public static RampVehicle Driven(RideKind kind) => kind switch
    {
        HeavyCatalog.FireEngine => RampVehicle.FireEngine,
        HeavyCatalog.PloughLorry => RampVehicle.Plough,
        HeavyCatalog.BaggageTractor => RampVehicle.BagTrain,
        _ => RampVehicle.FollowMe,
    };

    /// <summary>A driven one's front bumper ahead of the rear axle, m: a plough lorry's without its blade.</summary>
    public static float Bumper(RideKind kind) => kind == HeavyCatalog.PloughLorry ? 6.0f : RampKit.Of(Driven(kind)).Front;

    /// <summary>Its driver's place, the origin <paramref name="cg"/> m behind the bumper.</summary>
    private static CabFrame Place(RideKind kind, float cg)
    {
        float o = Bumper(kind) - cg;
        CabFrame In(CabShape c, float driver, float rise, float recline, float tilt, float wheel, float nose) => new()
        {
            Front = c.Face - o, Floor = c.Floor, Ceiling = c.Head, WsBase = c.Belt, WsTop = c.Head, DashTop = c.Belt, InnerHalf = c.GlassHalf - CabShape.Wall, Nose = nose,
            DriverX = driver, HipRise = rise, Recline = recline, ColumnTilt = tilt, WheelRadius = wheel, DashToX = -(c.GlassHalf - CabShape.Wall), PassengerSeat = true,
        };
        return kind switch
        {
            HeavyCatalog.FireEngine => In(EngineCab, 0.62f, 0.5f, 0.2f, 0.75f, 0.23f, 0.35f),
            HeavyCatalog.PloughLorry => In(PloughCab, 0.62f, 0.5f, 0.2f, 0.8f, 0.23f, 0.3f),
            HeavyCatalog.BaggageTractor => new()
            {
                // open: a dash, two seats, a roof on four posts
                Front = 1.44f - o, Floor = 0.5f, Ceiling = 1.86f, WsBase = 1.12f, WsTop = 1.84f, DashTop = 1.1f, InnerHalf = 0.66f, Nose = 0.24f,
                DriverX = 0.36f, HipRise = 0.44f, Recline = 0.12f, ColumnTilt = 0.6f, WheelRadius = 0.18f, DashToX = -0.66f, PassengerSeat = true,
            },
            _ => In(CarCab, 0.4f, 0.27f, 0.4f, 0.42f, 0.18f, 0.28f),
        };
    }

    /// <summary>The driver's eye: across (+ the right, as a node), up, and m behind the bumper.</summary>
    public static (float X, float Y, float At) DriveEye(RideKind kind)
    {
        var seat = HeavyCabin.SeatFor(Place(kind, 0));
        var eye = HumanMeshBuilder.DriverEye(seat.Hip, seat.Recline);
        return (-eye.X, eye.Y, -eye.Z);
    }

    /// <summary>Where one gets in, m behind the bumper.</summary>
    public static float DriveDoor(RideKind kind) => Bumper(kind) - kind switch
    {
        HeavyCatalog.FireEngine => 7.9f, HeavyCatalog.PloughLorry => 4.9f, HeavyCatalog.BaggageTractor => 0.7f, _ => 1.6f,
    };

    /// <summary>What it collides as where a box over all of it would be a wall in the air: the low body and what stands on it, m behind the bumper; null for the others.</summary>
    public static (float Low, float From, float To, float High)? DriveStep(RideKind kind) => kind switch
    {
        HeavyCatalog.BaggageTractor => (1.06f, Bumper(kind) - 1.3f, Bumper(kind) + 0.08f, 1.93f),
        HeavyCatalog.FollowMeCar => (1.1f, Bumper(kind) - 2.6f, Bumper(kind) + 0.28f, 2.12f),
        _ => null,
    };

    /// <summary>The blade's middle, m behind the bumper, and the box it sweeps across the front: half its breadth and depth.</summary>
    public static (float At, float Half, float Deep) DriveBlade => (Bumper(HeavyCatalog.PloughLorry) - Blade.Z, 2.75f, 1.35f);

    /// <summary>One that is driven, with its cab, its seats and what it works with.</summary>
    public static HeavyParts Drive(HeavySpec spec, float load)
    {
        var (kind, v) = (spec.Kind, Driven(spec.Kind));
        var size = RampKit.Of(v);
        float cg = HeavyMesh.Cg(spec.Sections[0], load);
        // from the rear axle to the centre of mass
        var o = new V3(0, 0, Bumper(kind) - cg);
        var (body, s) = (new MeshScratch(), new MeshScratch());
        var (head, tail, back) = (new MeshScratch(), new MeshScratch(), new MeshScratch());
        var mirrors = new List<(string, V3, V2)>();
        void Mirrors(float x, float y, float z, float w, float h)
        {
            foreach (int sg in stackalloc[] { 1, -1 })
            {
                s.Tube(new V3(sg * (x - 0.03f), y, z + 0.12f) - o, new V3(sg * (x + 0.16f), y, z) - o, 0.018f, Dark, 5);
                mirrors.Add((sg > 0 ? "MirrorLeft" : "MirrorRight", new V3(sg * (x + 0.16f + w * 0.4f), y, z) - o, new V2(w, h)));
            }
        }
        void Lamps(float hx, float hy, float hz, float hw, float tx, float ty, float tz)
        {
            foreach (int sg in stackalloc[] { 1, -1 })
            {
                HeavyMesh.Lamp(head, sg * hx, hy, hz - o.Z, hw, 0.12f, 0.03f, HeavyMesh.HeadLamp);
                HeavyMesh.Lamp(tail, sg * tx, ty, tz - o.Z, 0.13f, 0.1f, 0.03f, HeavyMesh.TailLamp);
                HeavyMesh.Lamp(back, sg * (tx - 0.18f), ty, tz - o.Z, 0.08f, 0.08f, 0.03f, HeavyMesh.White);
            }
        }
        Func<HeavyFitting>? fitting = null;
        float r = -size.Rear, f = Bumper(kind);
        switch (kind)
        {
            case HeavyCatalog.FireEngine:
                Engine(body, size, false);
                Hollow(s, EngineCab, o, Fire);
                Mirrors(1.45f, 2.65f, f - 0.25f, 0.2f, 0.42f);
                Lamps(1.1f, 1.24f, f + 0.045f, 0.36f, 1.2f, 1.62f, r - 0.045f);
                fitting = () => new WaterMonitor(o.Z);
                break;
            case HeavyCatalog.PloughLorry:
                Plough(body, size, false);
                Hollow(s, PloughCab, o, Orange);
                CabFront(s, o, 5.92f, 1.22f, 0.86f);
                Mirrors(1.22f, 2.15f, 5.75f, 0.18f, 0.36f);
                Lamps(0.75f, 2.98f, 5.435f, 0.28f, 1.02f, 0.81f, r - 0.05f);
                fitting = () => new PloughFitting(o.Z);
                break;
            case HeavyCatalog.BaggageTractor:
                Tractor(body, size, false);
                HeavyMesh.FrontPane(s, 1.24f - o.Z, 0.68f, 1.16f, 1.84f);
                Mirrors(0.74f, 1.5f, 1.15f, 0.12f, 0.18f);
                Lamps(0.63f, 0.72f, f + 0.055f, 0.14f, 0.64f, 0.68f, r - 0.05f);
                break;
            default:
                Pickup(body, size, Yellow, Dark, true, false);
                Hollow(s, CarCab, o, Yellow);
                Mirrors(0.88f, 1.24f, 2.35f, 0.16f, 0.13f);
                Lamps(0.61f, 0.8f, f + 0.04f, 0.28f, 0.75f, 0.86f, r - 0.045f);
                break;
        }
        var frame = Place(kind, cg);
        var cockpit = HeavyCabin.Build(s, frame, HeavyCabin.GaugesFor(spec.LimiterKmh, spec.Redline), HeavyDriveline.AirLow, HeavyDriveline.AirMax, mirrors);
        var wheels = new List<HeavyWheel>();
        foreach (var w in Wheels(v))
            foreach (int sg in stackalloc[] { 1, -1 }) wheels.Add(new HeavyWheel(Wheel(w.Radius, w.Width), Node(new V3(sg * w.Out, w.Radius, w.Z) - o), w.Steers ? 1 : 0));
        SeatAnchor Sits(V3 hip) => new(0, Node(hip), cockpit.Seat.Recline, frame.Floor);
        return new HeavyParts(s.Build(), head.Build(), tail.Build(), back.Build(), [.. wheels], [])
        {
            Cockpit = cockpit,
            Seats = [Sits(cockpit.Seat.Hip), Sits(cockpit.Seat.Hip with { X = -cockpit.Seat.Hip.X })],
            Cargo = [(body.Build(o), V3.Zero)],
            Fitting = fitting,
        };
    }

    /// <summary>Where a driven fire engine's monitor turns, node space, its centre of mass <paramref name="cg"/> m behind the bumper.</summary>
    public static V3 MonitorAt(float cg) => new(0, Monitor.Y, -(Monitor.Z - Bumper(HeavyCatalog.FireEngine) + cg));

    private static V3 Node(V3 p) => new(-p.X, p.Y, -p.Z);

    /// <summary>A cab's walls, pillars, roof and glass round an empty middle.</summary>
    private static void Hollow(MeshScratch s, in CabShape c, V3 o, Color paint)
    {
        const float wall = CabShape.Wall, post = CabShape.Pillar;
        float z(float at) => at - o.Z;
        float door = wall + c.Half - c.GlassHalf, inner = c.Half - door;
        // the floor, and what is under it
        Block(s, -c.Half, c.Half, c.Low, c.Floor, z(c.Back), z(c.Face), paint);
        Block(s, -inner, inner, c.Floor, c.Floor + 0.012f, z(c.Back + wall), z(c.Face - wall), HeavyCabin.FloorColour);
        // to the belt: the front, the doors, the back
        Block(s, -c.Half, c.Half, c.Floor, c.Belt, z(c.Face - wall), z(c.Face), paint);
        Block(s, -c.Half, c.Half, c.Floor, c.Belt, z(c.Back), z(c.Back + wall), paint);
        foreach (int sg in stackalloc[] { -1, 1 })
        {
            Block(s, sg * inner, sg * c.Half, c.Floor, c.Belt, z(c.Back + wall), z(c.Face - wall), paint);
            // the front pillar leans with the screen
            float x = sg * (c.GlassHalf - wall / 2), top = c.FaceAt(c.Head);
            Slab(s, [new(z(c.Face - post), c.Belt), new(z(c.Face), c.Belt), new(z(top), c.Head), new(z(top - post), c.Head)], wall / 2, paint, x);
            Block(s, sg * (c.GlassHalf - wall), sg * c.GlassHalf, c.Belt, c.Head, z(c.Back), z(c.Back + 0.2f), paint);
            float from = c.Back + 0.2f, glass = sg * (c.GlassHalf - 0.02f);
            if (!float.IsNaN(c.Post))
            {
                Block(s, sg * (c.GlassHalf - wall), sg * c.GlassHalf, c.Belt, c.Head, z(c.Post - 0.05f), z(c.Post + 0.05f), paint);
                HeavyMesh.SidePane(s, glass, z(from), z(c.Post - 0.05f), c.Belt, c.Head);
                from = c.Post + 0.05f;
            }
            s.Pane([new V3(glass, c.Belt, z(from)), new V3(glass, c.Belt, z(c.Face - post)), new V3(glass, c.Head, z(top - post)), new V3(glass, c.Head, z(from))], HeavyMesh.PaneTint);
            // the door's shut lines and its handle
            foreach (float at in stackalloc[] { from - 0.06f, c.Face - post - 0.06f }) s.Box(new V3(sg * (c.Half + 0.009f), (c.Floor + c.Belt) / 2, z(at)), new V3(0.018f, c.Belt - c.Floor - 0.06f, 0.02f), Dark);
            s.Box(new V3(sg * (c.Half + 0.02f), c.Belt - 0.12f, z(from + 0.12f)), new V3(0.04f, 0.035f, 0.16f), Dark);
        }
        // the screen a little in from its pillars
        float w = c.GlassHalf - wall;
        s.Pane([new V3(-w, c.Belt, z(c.Face) - 0.02f), new V3(w, c.Belt, z(c.Face) - 0.02f), new V3(w, c.Head, z(c.FaceAt(c.Head)) - 0.02f), new V3(-w, c.Head, z(c.FaceAt(c.Head)) - 0.02f)], HeavyMesh.PaneTint);
        // the back: a window, or a wall before a tank
        if (c.RearGlass) s.Pane([new V3(-w, c.Belt, z(c.Back) + 0.03f), new V3(w, c.Belt, z(c.Back) + 0.03f), new V3(w, c.Head, z(c.Back) + 0.03f), new V3(-w, c.Head, z(c.Back) + 0.03f)], HeavyMesh.PaneTint);
        else Block(s, -w, w, c.Belt, c.Head, z(c.Back), z(c.Back + wall), paint);
        // the roof, its lining under it
        Slab(s, [new(z(c.Back), c.Head), new(z(c.FaceAt(c.Head)), c.Head), new(z(c.FaceAt(c.Roof)), c.Roof), new(z(c.Back), c.Roof)], c.GlassHalf, paint);
        Block(s, -w + 0.02f, w - 0.02f, c.Head - 0.014f, c.Head, z(c.Back + 0.1f), z(c.FaceAt(c.Head) - 0.12f), HeavyCabin.Lining);
    }

    /// <summary>A lorry cab's bumper, lamps and grille.</summary>
    private static void CabFront(MeshScratch s, V3 o, float face, float half, float low)
    {
        float z = face - o.Z;
        Block(s, -half - 0.032f, half + 0.032f, low - 0.28f, low + 0.1f, z - 0.3f, z + 0.08f, Dark);
        foreach (int sg in stackalloc[] { -1, 1 }) s.Box(new V3(sg * (half - 0.24f), low + 0.24f, z + 0.01f), new V3(0.3f, 0.14f, 0.05f), Lamp);
        s.Box(new V3(0, low + 0.3f, z + 0.004f), new V3(half * 0.9f, 0.16f, 0.036f), Dark);
        Beacon(s, half * 0.5f, 2.85f, 4.2f - o.Z);
    }
}

/// <summary>What a fire engine throws its water with: the monitor on its roof, turned to where its driver looks, and the jet.</summary>
public partial class WaterMonitor : HeavyFitting
{
    /// <summary>Seconds it takes to come round to a new aim.</summary>
    private const float Swing = 0.35f;
    private readonly Node3D _turn, _jet;
    private readonly MeshInstance3D _nozzle;
    private float _yaw, _far = WaterAim.Nearest;
    private bool _sprays;
    private AudioStreamPlayer3D? _hiss;

    public WaterMonitor() : this(0) { }

    public WaterMonitor(float origin)
    {
        Name = "Monitor";
        var foot = RampModels.Monitor;
        Position = new V3(0, foot.Y, -(foot.Z - origin));
        AddChild(_turn = new Node3D());
        _turn.AddChild(_nozzle = new MeshInstance3D { Mesh = RampModels.Nozzle(), MaterialOverride = HumanMeshBuilder.VehicleMaterial() });
        _turn.AddChild(_jet = new MeshInstance3D { Mesh = RampModels.Jet(), MaterialOverride = HumanMeshBuilder.VehicleMaterial(), Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
    }

    public bool Sprays => _sprays;
    /// <summary>For the checks: how far out its water comes down, and how far round it points.</summary>
    public (float Yaw, float Far) Shown => (_yaw, _far);

    public override void Work(bool on, int aim, float dt, bool snap)
    {
        var (yaw, far) = on ? WaterAim.Of(aim) : (0, _far);
        float k = snap ? 1 : 1 - MathF.Exp(-dt / Swing * 3);
        _yaw += (yaw - _yaw) * k;
        _far += (far - _far) * k;
        if (_sprays != on)
        {
            _jet.Visible = _sprays = on;
            if (_hiss == null && on && DisplayServer.GetName() != "headless")
                AddChild(_hiss = new AudioStreamPlayer3D { Stream = ServiceSounds.Water, MaxDistance = 220, UnitSize = 9, VolumeDb = -4, Bus = Audio.SfxBus.Name });
            if (_hiss != null) _hiss.Playing = on;
        }
        _turn.Rotation = new V3(0, _yaw, 0);
        // as steep as the water leaves it: it goes up by a tenth of its way
        float high = MathF.Max(0.8f, _far * 0.11f), down = MathF.Atan2(RampModels.Monitor.Y - 0.3f, _far), lift = on ? MathF.Atan2(4 * high, _far) - down : 0;
        _nozzle.Rotation = new V3(lift, 0, 0);
        _jet.Position = new V3(0, MathF.Sin(lift), -MathF.Cos(lift)) * 0.78f;
        _jet.Rotation = new V3(-down, 0, 0);
        _jet.Scale = new V3(1.6f, high, _far / MathF.Cos(down));
    }
}

/// <summary>The driven ones at work, for the model viewer; as they stand they are among its trucks.</summary>
internal static class DriveShowcase
{
    [Core.Showcase("Airport")]
    private static IEnumerable<(string, Func<Node3D>)> Show()
    {
        Node3D At(RideKind kind, int aim)
        {
            var rig = HeavyRig.Create(HeavyCatalog.For(kind)!, 0, 0.5f);
            (rig.Tipped, rig.Aim) = (true, aim);
            rig.Fitting?.Work(true, aim, 1, true);
            return rig;
        }
        yield return ("Driven: crash tender's water", () => At(HeavyCatalog.FireEngine, WaterAim.Pack(0.4f, 14)));
        yield return ("Driven: plough's blade down", () => At(HeavyCatalog.PloughLorry, 0));
    }
}

/// <summary>A plough lorry's blade, up or down.</summary>
public partial class PloughFitting : HeavyFitting
{
    /// <summary>How high it is carried, m, and how long it takes to get there, s.</summary>
    public const float Carried = 0.35f, Takes = 1.5f;
    private readonly MeshInstance3D _blade, _brush;
    private float _down, _turned;

    public PloughFitting() : this(0) { }

    public PloughFitting(float origin)
    {
        Name = "Plough";
        var m = HumanMeshBuilder.VehicleMaterial();
        AddChild(_blade = new MeshInstance3D { Mesh = RampModels.PloughBlade(), MaterialOverride = m, Rotation = new V3(0, RampModels.Askew, 0) });
        AddChild(_brush = new MeshInstance3D { Mesh = RampModels.PloughBrush(), MaterialOverride = m });
        Position = new V3(0, 0, origin);
    }

    /// <summary>0 carried, 1 on the ground.</summary>
    public float Down => _down;

    public override void Work(bool on, int aim, float dt, bool snap)
    {
        _down = snap ? on ? 1 : 0 : Mathf.MoveToward(_down, on ? 1 : 0, dt / Takes);
        if (on) _turned = (_turned + dt) % 1;
        var (blade, brush) = (RampModels.Blade, RampModels.Brush);
        _blade.Position = new V3(0, blade.Y + Carried * (1 - Mathf.SmoothStep(0, 1, _down)), -blade.Z);
        _brush.Position = new V3(0, brush.Y + 0.12f * (1 - _down), -brush.Z);
        _brush.Basis = new Basis(V3.Up, RampModels.Askew * 0.6f) * new Basis(V3.Right, _turned * MathF.Tau);
    }
}
