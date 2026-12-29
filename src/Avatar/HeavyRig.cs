using Godot;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Avatar;

/// <summary>One wheel of a heavy rig: its mesh, where its hub is (node space), the share of the steer it takes.</summary>
public sealed record HeavyWheel(ArrayMesh Mesh, Vector3 Hub, float Steer);

/// <summary>One leaf of a bus door: its mesh around its hinge, the hinge (node space), which door it belongs to, and how far it swings.</summary>
public sealed record HeavyDoorLeaf(int Door, ArrayMesh Mesh, Vector3 Hinge, float OpenYaw)
{
    /// <summary>The leaf's middle shut, node space: where a hand works a car door (#463).</summary>
    public Vector3 Centre { get; init; }
}

/// <summary>What a <see cref="HeavyRig"/> is assembled from.</summary>
public sealed record HeavyParts(ArrayMesh Body, ArrayMesh Head, ArrayMesh Tail, ArrayMesh Reverse,
    HeavyWheel[] Wheels, HeavyDoorLeaf[] Doors)
{
    /// <summary>The destination display's middle and width, node space (buses), or null.</summary>
    public (Vector3 At, float Width)? Display { get; init; }
    /// <summary>The driver's cockpit (the first section of a truck or bus), or null.</summary>
    public HeavyCockpit? Cockpit { get; init; }
    /// <summary>Every seat in this section, the driver's first where there is one (#158 sits passengers in the rest).</summary>
    public SeatAnchor[] Seats { get; init; } = System.Array.Empty<SeatAnchor>();
    /// <summary>A bus's saloon lights, unshaded: lit with the headlights. Null where there are none.</summary>
    public ArrayMesh? Glow { get; init; }
    /// <summary>What a walking player collides with inside and how far aboard reaches (#162), or null: not walkable.</summary>
    public VehicleDeck? Deck { get; init; }
    /// <summary>
    /// The leaves are car doors (the pickup, #463): one leaf a door, worked one by one from outside
    /// (<see cref="IHingedDoors"/>); a bus's leaves open together from its buttons.
    /// </summary>
    public bool CarDoors { get; init; }
    /// <summary>A realistic body (#2967): its lamps and panes are drawn by the realistic cars' shaders.</summary>
    public bool Real { get; init; }
    /// <summary>Meshes carried on the body, each at its place, node space: a boat on its trailer (#463).</summary>
    public (ArrayMesh Mesh, Vector3 At)[] Cargo { get; init; } = System.Array.Empty<(ArrayMesh, Vector3)>();

    // ---- farm machines (#494) ----
    /// <summary>What the linkage lifts (a mounted implement, a combine's header): drawn lowered, raised <see cref="LiftRaise"/> m.</summary>
    public ArrayMesh? Lift { get; init; }
    public float LiftRaise { get; init; }
    /// <summary>A header's reel, on the lifted part: its axle's middle (node space, lowered), turning while it works.</summary>
    public (ArrayMesh Mesh, Vector3 At)? Reel { get; init; }
    /// <summary>A tank's heap of grain, its base on the tank's floor (node space): drawn grown to the fill.</summary>
    public (ArrayMesh Mesh, Vector3 At)? Heap { get; init; }
    /// <summary>The fill the heap is built at (the load the section was built with).</summary>
    public float Fill { get; init; }
    /// <summary>A combine's unloading auger, on its hinge (node space), swung out by <c>OpenYaw</c>.</summary>
    public (ArrayMesh Mesh, Vector3 Hinge, float OpenYaw)? Auger { get; init; }
    /// <summary>A tipping body (built about its hinge), the hinge at its back (node space), tipped up by <c>Angle</c> rad (#494, #613).</summary>
    public (ArrayMesh Mesh, Vector3 Hinge, float Angle)? Tip { get; init; }
    /// <summary>
    /// The tipping body's tailgate (#613), built about its top hinge, which is at <c>Pivot</c> in the
    /// body's own frame: it hangs plumb as the body rises, so it swings open and lets the load out.
    /// </summary>
    public (ArrayMesh Mesh, Vector3 Pivot)? Tailgate { get; init; }
    /// <summary>Where the tipping body carries a pallet (#615), or null: a body that carries none.</summary>
    public BedShape? Bed { get; init; }
    /// <summary>
    /// A mixer's drum (#613), built along its own −Z about its axis: at <c>Pivot</c> (node space),
    /// its axis pitched up toward the back by <c>Tilt</c> rad, turned at <see cref="HeavyRig.DrumSpeed"/>.
    /// </summary>
    public (ArrayMesh Mesh, Vector3 Pivot, float Tilt)? Drum { get; init; }
    /// <summary>A mixer's discharge chute (#613), built about its top pivot (node space): swung out to the side while it discharges.</summary>
    public (ArrayMesh Mesh, Vector3 Pivot)? Chute { get; init; }
    /// <summary>What it works with, a node of its own on the body (#3163): a fire engine's monitor, a plough's blade. Made new for every rig.</summary>
    public System.Func<HeavyFitting>? Fitting { get; init; }
}

/// <summary>A part a heavy vehicle works with (#3163), driven by its work bit (<see cref="HeavyRig.Tipped"/>) and its aim, on the driver's screen and on every copy.</summary>
public abstract partial class HeavyFitting : Node3D
{
    /// <param name="snap">Where it is to be at once: as it was parked.</param>
    public abstract void Work(bool on, int aim, float dt, bool snap);
}

/// <summary>
/// One section of a truck, a bus or a trailer, drawn (#70): the body, every axle's wheels (steering
/// by their axle's share of the front angle, all spinning), brake, head and reversing lamps, a bus's
/// door leaves swinging out on their hinges, the kneel that lowers the door side, and the destination
/// display. The first section of a truck or bus has its cockpit (#157): a steering wheel turning at
/// <see cref="HeavyCockpit.SteerRatio"/>, working dials and gear display, warning lamps, pedals, the
/// driver at the wheel and, for the local driver in the seat, working mirrors. Origin on the ground
/// under the section's centre of mass — the same point its physics body turns about — facing −Z
/// like every node. The owner sets the properties; <c>_Process</c> applies them.
/// </summary>
public partial class HeavyRig : Node3D, IHingedDoors, Items.IBeatReactive
{
    public float SteerAngle { get; set; }
    public float WheelSpin { get; set; }
    public bool BrakeLights { get; set; }
    public bool Headlights { get; set; }
    public bool ReverseLights { get; set; }
    /// <summary>Doors open, one bit per door of the whole vehicle (a section draws only its own).</summary>
    public byte DoorsOpen { get; set; }
    public bool Kneeling { get; set; }
    /// <summary>What the destination display reads.</summary>
    public string Destination { get; set; } = "";
    /// <summary>Body roll on the springs, rad (+ right side up): the wheels stay on the road.</summary>
    public float BodyRoll { get; set; }
    /// <summary>The radius <see cref="WheelSpin"/> is reckoned on, m: smaller wheels turn faster (#494); 0 all as one.</summary>
    public float SpinRadius { get; set; }
    /// <summary>The implement or header down working (#494); raised it rises by <see cref="HeavyParts.LiftRaise"/>.</summary>
    public bool Lowered { get; set; }
    /// <summary>The tank's fill, 0..1: the heap grows with it (#494).</summary>
    public float Fill { get; set; }
    /// <summary>The combine's unloading auger out (#494).</summary>
    public bool AugerOut { get; set; }
    /// <summary>
    /// A tipping body tipped up (#494, #613). The first value a new rig is given is shown at once:
    /// a rig rebuilt for a new load keeps the body where it was.
    /// </summary>
    public bool Tipped
    {
        get => _tippedOn;
        set
        {
            if (!_tipDressed) { _tipDressed = true; _tipped = value ? 1f : 0f; }
            _tippedOn = value;
        }
    }
    private bool _tippedOn, _tipDressed;

    /// <summary>A mixer's drum speed, rad/s: + charging (the load mixed in), − discharging (#613).</summary>
    public float DrumSpeed { get; set; }
    /// <summary>A mixer discharging: its chute swung out (#613).</summary>
    public bool Discharging { get; set; }
    /// <summary>How far round the drum has turned, rad: what a check reads.</summary>
    public float DrumTurned { get; private set; }
    /// <summary>How far out the chute is, 0..1: what a check reads.</summary>
    public float ChuteOut => _chute;
    /// <summary>How far up the tipping body is, 0..1: what a check reads.</summary>
    public float TippedShown => _tipped;

    /// <summary>
    /// The pallet in the tipping body (#615): 0, else <c>Pallets.Carried</c>. Drawn on its floor, it
    /// slides toward the open end as the body rises (<see cref="BedShape.Slid"/>).
    /// </summary>
    public int BedLoad
    {
        get => _bedLoad;
        set
        {
            if (value == _bedLoad) return;
            _bedLoad = value;
            _bedNode?.QueueFree();
            _bedNode = null;
            if (_tip == null || _bedShape == null || Items.Pallets.LoadCarried(value) is not { } load) return;
            _bedNode = Items.PalletNode.Carried(load, Items.Pallets.CarriedAcross(value));
            _bedNode.Name = "BedPallet";
            _tip.AddChild(_bedNode);
            PlaceBed();
        }
    }

    /// <summary>How far the pallet in the body has slid toward its edge, 0..1 (0 with none): what a check reads.</summary>
    public float BedSlid => _bedNode == null ? 0f : BedShape.Slid(_tipped);

    private int _bedLoad;
    private BedShape? _bedShape;
    private Node3D? _bedNode;

    /// <summary>The pallet on the body's floor, as far along as the body's tip has slid it; standing on its underside.</summary>
    private void PlaceBed()
    {
        if (_bedNode == null || _bedShape is not { } bed) return;
        _bedNode.Position = bed.FloorOnTip + bed.Out * (bed.Travel * BedShape.Slid(_tipped)) + new Vector3(0, Items.Pallets.Seat, 0);
    }
    /// <summary>What it works with (<see cref="HeavyParts.Fitting"/>), or null, and where that is aimed.</summary>
    public HeavyFitting? Fitting { get; private set; }
    public int Aim { get; set; }
    private bool _fitted;
    private Node3D? _tailgate, _drum, _chuteNode;
    private float _chute;
    /// <summary>Seconds the chute takes to swing out or back, and how far it swings, rad.</summary>
    private const float ChuteTime = 2f, ChuteSwing = 1.3f;

    // ---- the cockpit (first section of a truck or bus) ----
    /// <summary>The steering wheel's turn, rad (+ anticlockwise as the driver sees it).</summary>
    public float WheelTurn { get; set; }
    public float Throttle { get; set; }
    public float Brake { get; set; }
    public float Clutch { get; set; }
    public float SpeedKmh { get; set; }
    public float Rpm { get; set; }
    /// <summary>What the gear display reads: N, R, A7, 4H, 12.</summary>
    public string Gear { get; set; } = "N";
    /// <summary>The air tank, bar.</summary>
    public float Air { get; set; } = HeavyDriveline.AirMax;
    public bool SpringBrakes { get; set; }
    public int Retarder { get; set; }
    public bool EngineRunning { get; set; } = true;
    /// <summary>What the local driver sees of their own figure from the seat; every remote copy is <see cref="CockpitView.Outside"/>.</summary>
    public CockpitView View { get; set; }
    /// <summary>The mirrors work (the setting); only ever for the local driver in the seat.</summary>
    public bool MirrorsOn { get; set; }
    /// <summary>Under this the low-air lamp lights (bar); the airstairs' small gauge reads the platform instead (#417).</summary>
    public float AirLowAt { get; set; } = HeavyDriveline.AirLow;
    /// <summary>The seats in this section, node space, the driver's first where there is one.</summary>
    public SeatAnchor[] Seats { get; private set; } = System.Array.Empty<SeatAnchor>();
    /// <summary>This section's deck, for walking about in it (#162); null when it has none.</summary>
    public VehicleDeck? Deck { get; private set; }
    /// <summary>Somebody at the wheel: off while it rolls on driverless with its passengers (#158).</summary>
    public bool DriverShown { get; set; } = true;
    /// <summary>The cockpit this section was built with (the first of a truck or bus), or null.</summary>
    public HeavyCockpit? Cockpit => _cockpit;

    private const float DoorTime = 1.2f, KneelTime = 1.5f, KneelDrop = 0.08f;
    /// <summary>Seconds a linkage takes to lower or raise, and an auger to swing (#494).</summary>
    private const float LiftTime = 1.6f, AugerTime = 3f;
    private Node3D? _lift, _reel, _heap, _auger;
    private float _liftRaise, _lowered, _augerOpen, _augerYaw, _reelTurn;
    private float[] _wheelRadius = System.Array.Empty<float>();
    /// <summary>Seconds a tipping body takes to rise or come down.</summary>
    private const float TipTime = 3f;
    private Node3D? _tip;
    private float _tipAngle, _tipped, _tipShown;

    private Node3D _body = null!;
    private readonly List<(Node3D Pivot, Node3D Spin, float Steer)> _wheels = new();
    private readonly List<(Node3D Pivot, int Door, float OpenYaw)> _doors = new();
    private float[] _doorOpen = System.Array.Empty<float>();
    /// <summary>Car doors (#463): each one's index, middle (node space) and hinge; empty on a bus.</summary>
    private readonly List<(int Door, Vector3 Centre, Node3D Pivot)> _carDoors = new();

    // ---- car doors worked one by one (IHingedDoors): the pickup's ----

    public int DoorCount => _carDoors.Count;

    public Vector3 DoorCentre(byte bit)
    {
        foreach (var d in _carDoors)
            if (1 << d.Door == bit) return _body.ToGlobal(d.Centre);
        return GlobalPosition;
    }

    public Node3D? DoorPivot(byte bit)
    {
        foreach (var d in _carDoors)
            if (1 << d.Door == bit) return d.Pivot;
        return null;
    }

    public (byte Bit, float Distance) NearestDoor(Vector3 point)
    {
        (byte Bit, float Distance) best = (0, float.MaxValue);
        foreach (var d in _carDoors)
        {
            float dist = _body.ToGlobal(d.Centre).DistanceTo(point);
            if (dist < best.Distance) best = ((byte)(1 << d.Door), dist);
        }
        return best;
    }
    private float _kneel;
    private StandardMaterial3D _head = null!, _tail = null!, _reverse = null!, _glow = null!, _glass = null!;
    private Label3D? _display;
    /// <summary>A realistic body's lamps and panes; null in the other styles.</summary>
    private CarRig.RealLook? _real;

    private HeavyCockpit? _cockpit;
    private Node3D _wheel = null!, _tach = null!, _speedo = null!, _air = null!;
    private MeshInstance3D[] _gearChars = System.Array.Empty<MeshInstance3D>();
    private MeshInstance3D[] _lamps = System.Array.Empty<MeshInstance3D>();
    private Node3D[] _pedals = System.Array.Empty<Node3D>();
    private HumanPalette? _driverPalette;
    /// <summary>The driver's body and head, skinned on one set of bones (#1202).</summary>
    private DriverFigure? _driver;
    /// <summary>Their shadows while the seat's eye leaves them out (<see cref="OwnBody"/>, #833).</summary>
    private MeshInstance3D? _driverHeadShadow, _driverBodyShadow;
    private float _rpmShown, _speedShown, _airShown = HeavyDriveline.AirMax;
    private string _gearShown = "";
    private CabMirrors? _mirrors;
    /// <summary>The glass's tint from the driver's seat, as a car's: a windscreen is all but clear from inside.</summary>
    private const float GlassFromSeat = 0.35f;

    /// <param name="driver">The figure at the wheel, in its colours; null for an empty vehicle (parked, previewed).</param>
    /// <param name="plain">
    /// The Cartoon body whatever the style: what a collision or hit box is measured from, the same on every client (#2967). The builders
    /// take it as an argument, never as a state of theirs, which another thread could see.
    /// </param>
    public static HeavyRig Create(HeavySpec spec, int section, float load, HumanPalette? driver = null, bool plain = false) =>
        Assemble(spec.Class switch
        {
            HeavyClass.Tractor or HeavyClass.Rigid => TruckMeshBuilder.Build(spec, section, load, plain),
            HeavyClass.Pickup => PickupMeshBuilder.Build(spec, section, load, plain),
            HeavyClass.Offroader => ArmyMeshBuilder.GClass(spec, section, load, plain),
            HeavyClass.Transporter => ArmyMeshBuilder.Duro(spec, section, load),
            HeavyClass.FarmTractor => FarmMeshBuilder.Tractor(spec, section, load),
            HeavyClass.Combine => FarmMeshBuilder.Combine(spec, section, load),
            HeavyClass.Airfield => Airports.Ramp.RampModels.Drive(spec, load),
            _ => BusMeshBuilder.Build(spec, section, load, plain),
        }, driver);

    /// <summary>A rig from parts another builder made (the airstairs truck, #417).</summary>
    public static HeavyRig Create(HeavyParts parts, HumanPalette? driver) => Assemble(parts, driver);

    /// <param name="plain">As for <see cref="Create(HeavySpec, int, float, HumanPalette?, bool)"/>.</param>
    public static HeavyRig CreateTrailer(TrailerSpec spec, int section, float load, bool boatShown = false, bool plain = false) =>
        Assemble(FarmMeshBuilder.Draws(spec) ? FarmMeshBuilder.Implement(spec, section, load, plain) : TrailerMeshBuilder.Build(spec, section, load, boatShown, plain), null);

    private static HeavyRig Assemble(HeavyParts p, HumanPalette? driver)
    {
        var rig = new HeavyRig { Name = "Heavy", _driverPalette = driver, Seats = p.Seats, Deck = p.Deck };
        var body = HumanMeshBuilder.VehicleMaterial();
        rig._glass = CarRig.GlassMaterial();
        if (p.Real) rig._real = new CarRig.RealLook();
        Material glass = rig._real?.Glass ?? (Material)rig._glass;
        rig._head = TrafficMeshBuilder.LampMaterial();
        rig._tail = TrafficMeshBuilder.LampMaterial();
        rig._reverse = TrafficMeshBuilder.LampMaterial();
        rig._glow = TrafficMeshBuilder.LampMaterial();

        rig._body = new Node3D { Name = "Body" };
        rig.AddChild(rig._body);
        var shell = new MeshInstance3D { Name = "Shell", Mesh = p.Body };
        MeshScratch.Paint(shell, body, glass);
        rig._body.AddChild(shell);
        if (p.Glow is { } glow && glow.GetSurfaceCount() > 0)
            rig._body.AddChild(new MeshInstance3D { Name = "SaloonLights", Mesh = glow, MaterialOverride = rig._glow });
        rig._body.AddChild(new MeshInstance3D { Name = "Headlamps", Mesh = p.Head, MaterialOverride = rig._real?.Head ?? (Material)rig._head });
        rig._body.AddChild(new MeshInstance3D { Name = "Taillamps", Mesh = p.Tail, MaterialOverride = rig._real?.Tail ?? (Material)rig._tail });
        rig._body.AddChild(new MeshInstance3D { Name = "Reversing", Mesh = p.Reverse, MaterialOverride = rig._real?.Reverse ?? (Material)rig._reverse });
        if (p.Fitting?.Invoke() is { } fitting) rig._body.AddChild(rig.Fitting = fitting);
        for (int i = 0; i < p.Cargo.Length; i++)
        {
            var cargo = new MeshInstance3D { Name = $"Cargo{i}", Mesh = p.Cargo[i].Mesh, Position = p.Cargo[i].At };
            MeshScratch.Paint(cargo, body, glass);
            rig._body.AddChild(cargo);
        }

        for (int i = 0; i < p.Doors.Length; i++)
        {
            var leaf = p.Doors[i];
            var pivot = new Node3D { Name = $"Door{leaf.Door}_{i}", Position = leaf.Hinge };
            var panel = new MeshInstance3D { Mesh = leaf.Mesh };
            MeshScratch.Paint(panel, body, glass);
            pivot.AddChild(panel);
            rig._body.AddChild(pivot);
            rig._doors.Add((pivot, leaf.Door, leaf.OpenYaw));
            if (p.CarDoors) rig._carDoors.Add((leaf.Door, leaf.Centre, pivot));
        }
        rig._doorOpen = new float[rig._doors.Count];

        for (int i = 0; i < p.Wheels.Length; i++)
        {
            var w = p.Wheels[i];
            var pivot = new Node3D { Name = $"Wheel{i}", Position = w.Hub };
            var spin = new Node3D { Name = "Spin" };
            spin.AddChild(new MeshInstance3D { Mesh = w.Mesh, MaterialOverride = body });
            pivot.AddChild(spin);
            rig.AddChild(pivot);
            rig._wheels.Add((pivot, spin, w.Steer));
        }
        rig._wheelRadius = p.Wheels.Select(w => w.Hub.Y).ToArray();

        if (p.Display is { } display && DisplayServer.GetName() != "headless")
        {
            // the LED matrix: amber on black, readable from in front; the text is the owner's to set
            rig._display = new Label3D
            {
                Name = "Destination",
                Position = display.At,
                Rotation = new Vector3(0, Mathf.Pi, 0),
                PixelSize = 0.0045f,
                FontSize = 48,
                OutlineSize = 0,
                Modulate = new Color(1f, 0.62f, 0.1f),
                Width = display.Width / 0.0045f,
                AutowrapMode = TextServer.AutowrapMode.Off,
                Shaded = false,
                DoubleSided = false,
            };
            rig._body.AddChild(rig._display);
        }
        if (p.Tip is { } tip)
        {
            // the body's mesh has its origin on the hinge (MeshScratch.Build(pivot)): turned about it
            rig._tipAngle = tip.Angle;
            rig._tip = new Node3D { Name = "Tip", Position = tip.Hinge };
            rig._bedShape = p.Bed;
            var bin = new MeshInstance3D { Name = "Bin", Mesh = tip.Mesh };
            MeshScratch.Paint(bin, body, glass);
            rig._tip.AddChild(bin);
            if (p.Tailgate is { } gate)
            {
                rig._tailgate = new Node3D { Name = "Tailgate", Position = gate.Pivot };
                var leaf = new MeshInstance3D { Name = "Leaf", Mesh = gate.Mesh };
                MeshScratch.Paint(leaf, body, glass);
                rig._tailgate.AddChild(leaf);
                rig._tip.AddChild(rig._tailgate);
            }
            rig._body.AddChild(rig._tip);
        }
        if (p.Drum is { } drum)
        {
            // the axis pitched up toward the back; the drum turns about it
            var axis = new Node3D { Name = "DrumAxis", Position = drum.Pivot, Rotation = new Vector3(-drum.Tilt, 0, 0) };
            rig._drum = new Node3D { Name = "Drum" };
            var drumShell = new MeshInstance3D { Name = "Shell", Mesh = drum.Mesh };
            MeshScratch.Paint(drumShell, body, glass);
            rig._drum.AddChild(drumShell);
            axis.AddChild(rig._drum);
            rig._body.AddChild(axis);
        }
        if (p.Chute is { } chute)
        {
            rig._chuteNode = new Node3D { Name = "Chute", Position = chute.Pivot };
            var trough = new MeshInstance3D { Name = "Trough", Mesh = chute.Mesh };
            MeshScratch.Paint(trough, body, glass);
            rig._chuteNode.AddChild(trough);
            rig._body.AddChild(rig._chuteNode);
        }
        rig.AssembleFarm(p, body, glass);
        if (p.Cockpit is { } cockpit) rig.AssembleCockpit(cockpit, body);
        rig.ApplyLamps();
        return rig;
    }

    /// <summary>The farm parts (#494): the lifted implement or header with its reel, the tank's heap, the auger.</summary>
    private void AssembleFarm(HeavyParts p, Material body, Material glass)
    {
        Fill = p.Fill;
        if (p.Lift is { } lift)
        {
            _liftRaise = p.LiftRaise;
            _lift = new Node3D { Name = "Lift", Position = new Vector3(0, _liftRaise, 0) };
            var mesh = new MeshInstance3D { Mesh = lift };
            MeshScratch.Paint(mesh, body, glass);
            _lift.AddChild(mesh);
            _body.AddChild(_lift);
            if (p.Reel is { } reel)
            {
                _reel = new Node3D { Name = "Reel", Position = reel.At };
                _reel.AddChild(new MeshInstance3D { Mesh = reel.Mesh, MaterialOverride = body });
                _lift.AddChild(_reel);
            }
        }
        // a tipping trailer's bin is the tipping body, built before (#613): the heap rides in it
        if (p.Heap is { } heap)
        {
            _heap = new Node3D { Name = "Heap", Position = heap.At - (_tip?.Position ?? Vector3.Zero) };
            _heap.AddChild(new MeshInstance3D { Mesh = heap.Mesh, MaterialOverride = body });
            (_tip ?? _body).AddChild(_heap);
        }
        if (p.Auger is { } auger)
        {
            _augerYaw = auger.OpenYaw;
            _auger = new Node3D { Name = "Auger", Position = auger.Hinge };
            _auger.AddChild(new MeshInstance3D { Mesh = auger.Mesh, MaterialOverride = body });
            _body.AddChild(_auger);
        }
        ApplyFarm(0f, snap: true);
    }

    /// <summary>The lift up or down over its time, the reel turning while it works, the heap to the fill, the auger swinging.</summary>
    private void ApplyFarm(float dt, bool snap = false)
    {
        if (_lift != null)
        {
            float target = Lowered ? 1f : 0f;
            _lowered = snap ? target : Mathf.MoveToward(_lowered, target, dt / LiftTime);
            _lift.Position = new Vector3(0, _liftRaise * (1f - Mathf.SmoothStep(0f, 1f, _lowered)), 0);
            if (_reel != null && Lowered)
            {
                _reelTurn = Mathf.PosMod(_reelTurn + dt * 3f, Mathf.Tau);
                _reel.Rotation = new Vector3(_reelTurn, 0, 0);
            }
        }
        if (_heap != null)
        {
            float f = Mathf.Clamp(Fill, 0f, 1f);
            _heap.Visible = f > 0.005f;
            if (_heap.Visible) _heap.Scale = new Vector3(1f, f, 1f);
        }
        if (_auger != null)
        {
            float target = AugerOut ? 1f : 0f;
            _augerOpen = snap ? target : Mathf.MoveToward(_augerOpen, target, dt / AugerTime);
            _auger.Rotation = new Vector3(0, _augerYaw * Mathf.SmoothStep(0f, 1f, _augerOpen), 0);
        }
    }

    /// <summary>The cockpit's moving parts and instruments, and the driver if there is one.</summary>
    private void AssembleCockpit(HeavyCockpit c, Material body)
    {
        _cockpit = c;
        // the instruments are backlit: unshaded, so they read at night and in a tunnel
        var lit = TrafficMeshBuilder.LampMaterial();
        _body.AddChild(new MeshInstance3D { Name = "Instruments", Mesh = c.Instruments, MaterialOverride = lit });
        _wheel = new Node3D { Name = "SteeringWheel", Position = c.SteeringWheel.Pivot };
        _wheel.AddChild(new MeshInstance3D { Mesh = c.SteeringWheel.Mesh, MaterialOverride = body });
        _body.AddChild(_wheel);
        Node3D NeedleNode(string name, CarNeedle needle)
        {
            var node = new Node3D { Name = name, Position = needle.Pivot };
            node.AddChild(new MeshInstance3D { Mesh = needle.Mesh, MaterialOverride = lit });
            _body.AddChild(node);
            return node;
        }
        _tach = NeedleNode("Tach", c.Tach);
        _speedo = NeedleNode("Speedo", c.Speedo);
        _air = NeedleNode("AirGauge", c.Air);
        _gearChars = c.GearChars.Select((_, i) => new MeshInstance3D { Name = $"Gear{i}", MaterialOverride = lit }).ToArray();
        foreach (var ch in _gearChars) _body.AddChild(ch);
        _lamps = c.Lamps.Select((mesh, i) => new MeshInstance3D { Name = $"Lamp{i}", Mesh = mesh, MaterialOverride = lit, Visible = false }).ToArray();
        foreach (var lamp in _lamps) _body.AddChild(lamp);
        _pedals = c.Pedals.Select((pedal, i) =>
        {
            var node = new Node3D { Name = $"Pedal{i}", Position = pedal.Pivot };
            node.AddChild(new MeshInstance3D { Mesh = pedal.Mesh, MaterialOverride = body });
            _body.AddChild(node);
            return node;
        }).ToArray();
        _mirrors = new CabMirrors(this, _body, c.Mirrors, Vector3.Zero);

        if (_driverPalette is { } palette)
        {
            _driver = new DriverFigure(palette, c.Seat, HumanMeshBuilder.FigureMaterial());
            _body.AddChild(_driver.Body);
            _body.AddChild(_driver.Head);
        }
    }

    /// <summary>
    /// The driver's eye, where the first-person camera goes, in the rig's own frame: on the body,
    /// so it kneels and rolls with it. Identity on a section with no cockpit.
    /// </summary>
    public Transform3D EyeFrame => _cockpit == null ? Transform3D.Identity
        : _body.Transform * new Transform3D(Basis.Identity, _cockpit.Eye);

    /// <summary>The driver's seat, author space, and the frame its figure is drawn in (as <see cref="CarRig.DriverSeat"/>); null on a section with no cockpit.</summary>
    public (DriverSeat Seat, Transform3D Frame)? Driver => _cockpit is { } c ? (c.Seat, _body.Transform) : null;

    /// <summary>The steering wheel for VR hands (#243), as <see cref="CarRig.SteeringGrip"/>. Null on a section with no cockpit.</summary>
    public (Node3D Wheel, Vector3 Axis, float Radius)? SteeringGrip =>
        _cockpit is { } c ? (_wheel, c.ColumnAxis, c.Seat.WheelRadius) : null;

    /// <summary>A seat's hip in the rig's own frame, on the kneeling, rolling body: where someone sitting in it goes.</summary>
    public Transform3D SeatFrame(SeatAnchor seat) => _body.Transform * new Transform3D(Basis.Identity, seat.Hip);

    private void ApplyLamps()
    {
        _real?.Lit(BrakeLights, Headlights, ReverseLights);
        _tail.AlbedoColor = BrakeLights ? Colors.White : new Color(0.42f, 0.42f, 0.42f);
        _head.AlbedoColor = Headlights ? Colors.White : new Color(0.55f, 0.55f, 0.55f);
        _reverse.AlbedoColor = ReverseLights ? Colors.White : new Color(0.5f, 0.5f, 0.5f);
        _glow.AlbedoColor = Headlights ? Colors.White : new Color(0.5f, 0.5f, 0.48f);
    }

    /// <summary>
    /// Wheel, needles, gear display, lamps and pedals from the properties, and the driver re-posed
    /// when what they hold or press has moved enough to see (the figure is one mesh, rebuilt).
    /// </summary>
    private void ApplyCockpit(float dt)
    {
        if (_cockpit is not { } c) return;
        _wheel.Basis = new Basis(c.ColumnAxis, WheelTurn);
        // needles swing to a reading rather than jump to it, like a real movement's damping
        float ease = MathX.Damp(10f, dt);
        _rpmShown = Mathf.Lerp(_rpmShown, EngineRunning ? Rpm : 0f, ease);
        _speedShown = Mathf.Lerp(_speedShown, Mathf.Abs(SpeedKmh), ease);
        _airShown = Mathf.Lerp(_airShown, Air, MathX.Damp(3f, dt));
        _tach.Basis = new Basis(c.Tach.Axis, CarNeedle.Angle(_rpmShown / c.Gauges.TachRpm));
        _speedo.Basis = new Basis(c.Speedo.Axis, CarNeedle.Angle(_speedShown / c.Gauges.SpeedoKmh));
        _air.Basis = new Basis(c.Air.Axis, CarNeedle.Angle(_airShown / HeavyDriveline.AirMax));
        if (Gear != _gearShown)
        {
            _gearShown = Gear;
            // right-aligned, N and R as seven segments can draw them
            var text = Gear.Replace('N', 'n').Replace('R', 'r');
            if (text.Length > _gearChars.Length) text = text[^_gearChars.Length..];
            text = text.PadLeft(_gearChars.Length);
            for (int i = 0; i < _gearChars.Length; i++)
                _gearChars[i].Mesh = c.GearChars[i].TryGetValue(text[i], out var mesh) ? mesh : null;
        }
        _lamps[HeavyCockpit.LampSpringBrake].Visible = SpringBrakes;
        _lamps[HeavyCockpit.LampLowAir].Visible = Air < AirLowAt;
        _lamps[HeavyCockpit.LampLights].Visible = Headlights;
        _lamps[HeavyCockpit.LampRetarder].Visible = Retarder > 0;
        _lamps[HeavyCockpit.LampDoors].Visible = DoorsOpen != 0;
        _lamps[HeavyCockpit.LampEngine].Visible = !EngineRunning;
        _pedals[HeavyCockpit.PedalThrottle].Basis = new Basis(Vector3.Right, DriverSeat.PedalTravel * Mathf.Clamp(Throttle, 0f, 1f));
        _pedals[HeavyCockpit.PedalBrake].Basis = new Basis(Vector3.Right, DriverSeat.PedalTravel * Mathf.Clamp(Brake, 0f, 1f));
        if (_pedals.Length > HeavyCockpit.PedalClutch)
            _pedals[HeavyCockpit.PedalClutch].Basis = new Basis(Vector3.Right, DriverSeat.PedalTravel * Mathf.Clamp(Clutch, 0f, 1f));

        if (_real != null) _real.Seen(View != CockpitView.Outside);
        else _glass.AlbedoColor = Colors.White with { A = View == CockpitView.Outside ? 1f : GlassFromSeat };
        _mirrors?.Update(View != CockpitView.Outside, MirrorsOn);

        if (_driver == null) return;
        // in the seat's eye the head, and a bare cockpit's body, are still drawn for the mirrors and
        // the shadow, only not for the eye (#833)
        _driver.Body.Visible = DriverShown;
        _driver.Head.Visible = DriverShown;
        if (!DriverShown) return;
        // the hands follow the wheel and the feet the pedals: bones only (#1202)
        _driver.Pose(WheelTurn, Throttle, Brake);
        OwnBody.See(_driver.Head, View != CockpitView.Outside, ref _driverHeadShadow);
        // in VR the hands are the controllers' (XR/XrHands): a driver body under them was a second pair (#1112)
        OwnBody.See(_driver.Body, View == CockpitView.Bare || View != CockpitView.Outside && XR.XrSession.Active, ref _driverBodyShadow);
    }

    private float _beatDy, _beatRoll;

    /// <summary>Music reaching the parked machine (#734): its cab sinks on the kick and rocks, drawing only.</summary>
    public void OnBeat(float reach, in Items.RadioGroove groove)
    {
        _beatDy = -0.04f * reach * groove.Kick * groove.BounceScale;
        _beatRoll = 0.015f * reach * groove.Level * Mathf.Sin(Mathf.Pi * ((groove.Beat & 1) + groove.Phase));
    }

    public override void _Process(double delta)
    {
        if (_body == null) return;
        float dt = (float)delta;
        _kneel = Mathf.MoveToward(_kneel, Kneeling ? 1f : 0f, dt / KneelTime);
        // kneeling lowers the door side (the right, +X): down and rolled toward it
        float k = Mathf.SmoothStep(0f, 1f, _kneel);
        _body.Position = new Vector3(0, -KneelDrop * 0.5f * k + _beatDy, 0);
        _body.Rotation = new Vector3(0, 0, BodyRoll - k * KneelDrop / 1.25f + _beatRoll);

        for (int i = 0; i < _wheels.Count; i++)
        {
            var (pivot, spin, steer) = _wheels[i];
            pivot.Rotation = new Vector3(0, SteerAngle * steer, 0);
            // a tractor's small front wheels turn faster than its big rear ones (#494)
            float turn = SpinRadius > 0f && _wheelRadius[i] > 0.05f ? WheelSpin * SpinRadius / _wheelRadius[i] : WheelSpin;
            spin.Rotation = new Vector3(-turn, 0, 0);
        }
        ApplyFarm(dt);
        if (Fitting != null)
        {
            Fitting.Work(Tipped, Aim, dt, !_fitted);
            _fitted = true;
        }

        if (_tip != null)
        {
            float target = Tipped ? 1f : 0f;
            if (_tipped != target) _tipped = Mathf.MoveToward(_tipped, target, dt / TipTime);
            if (_tipped != _tipShown)
            {
                _tipShown = _tipped;
                float angle = _tipAngle * Mathf.SmoothStep(0f, 1f, _tipped);
                _tip.Rotation = new Vector3(angle, 0, 0);
                // the tailgate hangs plumb from its top hinge: open by as much as the body is up
                if (_tailgate != null) _tailgate.Rotation = new Vector3(-angle, 0, 0);
                PlaceBed();
            }
        }
        if (_drum != null && DrumSpeed != 0f)
        {
            DrumTurned = Mathf.PosMod(DrumTurned + DrumSpeed * dt, Mathf.Tau);
            _drum.Rotation = new Vector3(0, 0, DrumTurned);
        }
        if (_chuteNode != null)
        {
            float target = Discharging ? 1f : 0f;
            if (_chute != target)
            {
                _chute = Mathf.MoveToward(_chute, target, dt / ChuteTime);
                float c = Mathf.SmoothStep(0f, 1f, _chute);
                // swung out to the right and down a little, toward where the concrete goes
                _chuteNode.Rotation = new Vector3(0.25f * c, -ChuteSwing * c, 0);
            }
        }

        float step = dt / DoorTime;
        for (int i = 0; i < _doors.Count; i++)
        {
            var (pivot, door, yaw) = _doors[i];
            float target = (DoorsOpen >> door & 1) != 0 ? 1f : 0f;
            if (_doorOpen[i] == target) continue;
            _doorOpen[i] = Mathf.MoveToward(_doorOpen[i], target, step);
            pivot.Rotation = new Vector3(0, yaw * Mathf.SmoothStep(0f, 1f, _doorOpen[i]), 0);
        }

        if (_display != null && _display.Text != Destination) _display.Text = Destination;
        ApplyLamps();
        ApplyCockpit(dt);
    }
}

/// <summary>Pieces every heavy builder shares: wheels, lamps, the body cut round its wheel arches.</summary>
public static class HeavyMesh
{
    public static readonly Color Glass = new(0.26f, 0.33f, 0.4f);
    /// <summary>The glass of a pane: the same tint, translucent (<see cref="CarRig.GlassMaterial"/>).</summary>
    public static readonly Color PaneTint = Glass with { A = 0.55f };
    public static readonly Color Rubber = new(0.07f, 0.07f, 0.08f);
    public static readonly Color Trim = new(0.08f, 0.08f, 0.09f);
    public static readonly Color Steel = new(0.55f, 0.56f, 0.6f);
    public static readonly Color Rim = new(0.72f, 0.73f, 0.75f);
    public static readonly Color HeadLamp = new(1f, 0.96f, 0.8f);
    public static readonly Color TailLamp = new(1f, 0.12f, 0.09f);
    public static readonly Color White = new(0.97f, 0.97f, 0.95f);
    public static readonly Color Amber = new(1f, 0.6f, 0.12f);

    private static readonly Dictionary<(string, bool), ArrayMesh> _wheels = new();

    /// <summary>
    /// A wheel on its hub, facing ±X: a tyre, a rim, a twin pair side by side. Built once per size.
    /// </summary>
    public static ArrayMesh Wheel(string tyre, bool twin)
    {
        if (_wheels.TryGetValue((tyre, twin), out var known)) return known;
        float r = Tyre.Radius(tyre) * 0.97f, w = Tyre.Width(tyre), rim = Tyre.RimRadius(tyre);
        var s = new MeshScratch();
        int n = twin ? 2 : 1;
        float span = twin ? 2f * w + 0.03f : w;
        for (int i = 0; i < n; i++)
        {
            float cx = twin ? (i == 0 ? -1f : 1f) * (w * 0.5f + 0.015f) : 0f;
            s.Tube(new Vector3(cx - w * 0.5f, 0, 0), new Vector3(cx + w * 0.5f, 0, 0), r, Rubber, 12);
        }
        // the outer rim face and its hub, proud of the tyre so they read at a distance
        s.Tube(new Vector3(-span * 0.5f - 0.012f, 0, 0), new Vector3(span * 0.5f + 0.012f, 0, 0), rim * 0.95f, Rim, 10);
        s.Tube(new Vector3(-span * 0.5f - 0.05f, 0, 0), new Vector3(span * 0.5f + 0.05f, 0, 0), rim * 0.3f, Steel, 6);
        return _wheels[(tyre, twin)] = s.Build();
    }

    /// <summary>
    /// The wheels of a section: two per axle, their outer faces a few centimetres in from the body
    /// side, at the height of their own radius. <paramref name="cg"/> is the centre of mass, metres
    /// behind the section's front (the rig's origin).
    /// </summary>
    public static HeavyWheel[] Wheels(SectionSpec s, float cg)
    {
        var list = new List<HeavyWheel>();
        foreach (var a in s.Axles)
        {
            float r = Tyre.Radius(a.Tyre) * 0.97f, w = Tyre.Width(a.Tyre);
            float span = a.Twin ? 2f * w + 0.03f : w;
            float x = s.Width * 0.5f - 0.05f - span * 0.5f;
            var mesh = Wheel(a.Tyre, a.Twin);
            // node space: forward is −Z, left is −X
            list.Add(new HeavyWheel(mesh, new Vector3(-x, r, -(cg - a.At)), a.Steer));
            list.Add(new HeavyWheel(mesh, new Vector3(x, r, -(cg - a.At)), a.Steer));
        }
        return list.ToArray();
    }

    /// <summary>
    /// A box along the section (authored space: +Z forward, z = cg − at) with gaps where the wheels
    /// are, so they show through their arches: from <paramref name="fromAt"/> to <paramref name="toAt"/>
    /// metres behind the front, between heights <paramref name="y0"/> and <paramref name="y1"/>.
    /// </summary>
    public static void Skirt(MeshScratch m, SectionSpec s, float cg, float fromAt, float toAt, float y0, float y1, float width, Color colour)
    {
        var cuts = new List<(float, float)>();
        foreach (var a in s.Axles)
        {
            float r = Tyre.Radius(a.Tyre) + 0.1f;
            cuts.Add((a.At - r, a.At + r));
        }
        cuts.Sort();
        float at = fromAt;
        foreach (var (c0, c1) in cuts)
        {
            if (c1 <= at) continue;
            if (c0 > at) Along(m, cg, at, Mathf.Min(c0, toAt), y0, y1, width, colour);
            at = Mathf.Max(at, c1);
            if (at >= toAt) return;
        }
        if (at < toAt) Along(m, cg, at, toAt, y0, y1, width, colour);
    }

    /// <summary>A box between two stations (metres behind the front), centred across, authored space.</summary>
    public static void Along(MeshScratch m, float cg, float fromAt, float toAt, float y0, float y1, float width, Color colour, float x = 0f)
    {
        if (toAt - fromAt < 0.01f || y1 - y0 < 0.005f) return;
        m.Box(new Vector3(x, (y0 + y1) * 0.5f, cg - (fromAt + toAt) * 0.5f), new Vector3(width, y1 - y0, toAt - fromAt), colour);
    }

    /// <summary>A panel on both sides (or one: side +1 is authored +X, the left of the vehicle), proud of a body <paramref name="width"/> wide.</summary>
    public static void Sides(MeshScratch m, float cg, float fromAt, float toAt, float y0, float y1, float width, Color colour, int side = 0)
    {
        foreach (int sx in new[] { -1, 1 })
            if (side == 0 || side == sx)
                Along(m, cg, fromAt, toAt, y0, y1, 0.02f, colour, sx * (width * 0.5f + 0.01f));
    }

    /// <summary>Metres behind the vehicle's front where section <paramref name="k"/> of it starts (0 for the first).</summary>
    public static float SectionFront(IReadOnlyList<SectionSpec> sections, int k)
    {
        float front = 0f;
        for (int i = 1; i <= k && i < sections.Count; i++) front += sections[i - 1].HitchAt - sections[i].PivotAt;
        return front;
    }

    /// <summary>The centre of mass with this much of the payload aboard, metres behind the section's front: the rig's origin.</summary>
    public static float Cg(SectionSpec s, float load) => new HeavyTrain.Body(s, s.PayloadMax * load).CgAt;

    /// <summary>A window in the face, square to the road: from −<paramref name="halfWidth"/> to + across, at authored z <paramref name="z"/>.</summary>
    public static void FrontPane(MeshScratch m, float z, float halfWidth, float y0, float y1) =>
        m.Pane(new[] { new Vector3(-halfWidth, y0, z), new Vector3(halfWidth, y0, z), new Vector3(halfWidth, y1, z), new Vector3(-halfWidth, y1, z) }, PaneTint);

    /// <summary>A window in a side wall at authored x <paramref name="x"/>, between authored z <paramref name="z0"/> and <paramref name="z1"/>.</summary>
    public static void SidePane(MeshScratch m, float x, float z0, float z1, float y0, float y1) =>
        m.Pane(new[] { new Vector3(x, y0, z0), new Vector3(x, y0, z1), new Vector3(x, y1, z1), new Vector3(x, y1, z0) }, PaneTint);

    /// <summary>A lamp-sized box, authored space.</summary>
    public static void Lamp(MeshScratch m, float x, float y, float z, float w, float h, float d, Color colour) =>
        m.Box(new Vector3(x, y, z), new Vector3(w, h, d), colour);
}
