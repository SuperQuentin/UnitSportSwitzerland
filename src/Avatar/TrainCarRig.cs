using Godot;
using UnitSport.Player;

namespace UnitSport.Avatar;

/// <summary>
/// One rail vehicle as nodes (#71): its body, cab ends, door leaves, pantographs, lamps and bogies, built once from
/// <see cref="TrainMeshBuilder.Parts"/>. Its origin is the rail head under the midpoint of its pivots and it faces -Z the way
/// the train runs (a vehicle turned round in its consist is turned inside, <see cref="Content"/>). Every setter moves nodes
/// or shows and hides them, only when the value changes: nothing here builds a mesh after <see cref="Create"/>
/// (<c>no-mesh-rebuild-per-frame</c>). Near it is the whole model; past <see cref="NearRange"/> one box (<c>Far</c>).
/// </summary>
public sealed partial class TrainCarRig : Node3D
{
    /// <summary>The detailed model is drawn to this far (m); past it the far box. Bogies are drawn to <see cref="BogieRange"/>.</summary>
    public const float NearRange = 350f, BogieRange = 160f;

    /// <summary>A saloon's furniture and its gangway doors are drawn to this far (m, #2135).</summary>
    public const float SaloonRange = 150f;

    private readonly MeshInstance3D?[] _gangways = new MeshInstance3D?[2];

    /// <summary>
    /// The gangway at each of the vehicle's own ends (#2135): open where a walkable car is coupled there, its door shut where not
    /// (a coach behind the loco). Set once per consist (<see cref="TrainVisual.Build"/>), never per frame.
    /// </summary>
    public void SetGangways(bool front, bool rear)
    {
        if (_gangways[0] is { } f) f.Visible = !front;
        if (_gangways[1] is { } r) r.Visible = !rear;
    }

    /// <summary>What an end's lamps show: off, the three white head lamps, the red tail lamps.</summary>
    public enum Lamp : byte { Off, Head, Tail }

    public int Vehicle { get; private set; }
    public bool Flipped { get; private set; }
    /// <summary>Half the distance between its pivots (m): the bogies stand at ∓ this along -Z.</summary>
    public float Half { get; private set; }
    /// <summary>The vehicle's own frame (turned half round when <see cref="Flipped"/>), holding everything but the bogies.</summary>
    public Node3D Content { get; private set; } = null!;
    public TrainMeshBuilder.Parts Parts { get; private set; } = null!;

    private MeshInstance3D? _bogieFront, _bogieRear;
    private readonly MeshInstance3D?[] _head = new MeshInstance3D?[2], _tail = new MeshInstance3D?[2];
    private readonly Node3D?[] _levers = new Node3D?[2];
    private readonly Dials?[] _dials = new Dials?[2];
    private (Node3D Node, Vector3 Closed, float Slide, float Side)[] _leaves = [];
    private (Node3D Lower, Node3D Upper, Node3D Head, float HingeY)[] _pantos = [];
    private int _pantoWhich = -2;
    private float _doors = -1f, _panto = -1f, _frontYaw = float.NaN, _rearYaw = float.NaN;
    private readonly float[] _lever = [float.NaN, float.NaN];
    private Lamp _lampFront = (Lamp)255, _lampRear = (Lamp)255;

    private static StandardMaterial3D? _glass, _lamp;

    /// <summary>
    /// A vehicle of <see cref="RollingStock.Vehicles"/>: <paramref name="flipped"/> turns it round in its consist;
    /// <paramref name="bogieFront"/> and <paramref name="bogieRear"/> say which of its pivots (as the train runs) draws a bogie
    /// (a shared Jakobs bogie is drawn by the car ahead).
    /// </summary>
    public static TrainCarRig Create(int vehicle, bool flipped, bool bogieFront, bool bogieRear)
    {
        var v = RollingStock.Vehicles[vehicle];
        var parts = TrainMeshBuilder.For(vehicle);
        var rig = new TrainCarRig
        {
            Name = "TrainCar", Vehicle = vehicle, Flipped = flipped, Half = v.PivotSpan * 0.5f, Parts = parts,
        };
        var body = HumanMeshBuilder.VehicleMaterial(plain: true);
        var glass = _glass ??= CarRig.GlassMaterial();
        var lamp = _lamp ??= TrafficMeshBuilder.LampMaterial();

        rig.Content = new Node3D { Name = "Content", Rotation = new Vector3(0, flipped ? Mathf.Pi : 0f, 0) };
        rig.AddChild(rig.Content);
        MeshInstance3D Near(string name, ArrayMesh mesh, Node3D parent, Vector3 at = default, float range = NearRange)
        {
            var mi = new MeshInstance3D { Name = name, Mesh = mesh, Position = at, VisibilityRangeEnd = range, VisibilityRangeEndMargin = 10f };
            MeshScratch.Paint(mi, body, glass);
            parent.AddChild(mi);
            return mi;
        }

        Near("Body", parts.Body, rig.Content);
        // a saloon's seats, poles and racks (#2135): seen through the windows from nearer than the body
        if (parts.Saloon is { } saloon) Near("Saloon", saloon, rig.Content, range: SaloonRange);
        for (int end = 0; end < 2; end++)
            if (parts.Gangways[end] is { } gangway) rig._gangways[end] = Near($"Gangway{end}", gangway, rig.Content, range: SaloonRange);
        var far = new MeshInstance3D { Name = "Far", Mesh = parts.Far, MaterialOverride = body, VisibilityRangeBegin = NearRange, VisibilityRangeBeginMargin = 10f };
        rig.Content.AddChild(far);
        for (int end = 0; end < 2; end++)
        {
            if (parts.Cabs[end] is { } cab)
            {
                Near($"Cab{end}", cab, rig.Content);
                var lever = new Node3D { Name = $"Lever{end}", Position = TrainMeshBuilder.Node(parts.LeverAt[end]) };
                // the rear cab faces the other way: its lever too
                if (end == 1) lever.Rotation = new Vector3(0, Mathf.Pi, 0);
                rig.Content.AddChild(lever);
                Near("Mesh", parts.Lever, lever, range: 60f);
                rig._levers[end] = lever;
                // the instruments' faces, backlit; their needles and lamps come with the first reading (SetCab)
                if (parts.Dials[end] is { } dials)
                    rig.Content.AddChild(Dials.Faces($"Instruments{end}", dials));
            }
            if (parts.HeadLamps[end].GetSurfaceCount() > 0)
                rig._head[end] = Lit($"Head{end}", parts.HeadLamps[end]);
            if (parts.TailLamps[end].GetSurfaceCount() > 0)
                rig._tail[end] = Lit($"Tail{end}", parts.TailLamps[end]);
        }
        MeshInstance3D Lit(string name, ArrayMesh mesh)
        {
            var mi = new MeshInstance3D { Name = name, Mesh = mesh, MaterialOverride = lamp, Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            rig.Content.AddChild(mi);
            return mi;
        }

        var leaves = new (Node3D, Vector3, float, float)[parts.Leaves.Length];
        for (int i = 0; i < leaves.Length; i++)
        {
            var (mesh, closed, slide, side) = parts.Leaves[i];
            leaves[i] = (Near($"Leaf{i}", mesh, rig.Content, TrainMeshBuilder.Node(closed), 120f), closed, slide, side);
        }
        rig._leaves = leaves;

        var pantos = new (Node3D, Node3D, Node3D, float)[parts.PantoAt.Length];
        for (int i = 0; i < pantos.Length; i++)
        {
            var at = parts.PantoAt[i];
            var root = new Node3D { Name = $"Panto{i}", Position = TrainMeshBuilder.Node(at) };
            rig.Content.AddChild(root);
            Near("Base", parts.PantoBase, root);
            var lower = Near("Lower", parts.PantoLower, root);
            var upper = Near("Upper", parts.PantoUpper, root);
            var head = Near("Head", parts.PantoHead, root);
            pantos[i] = (lower, upper, head, at.Y);
        }
        rig._pantos = pantos;

        if (bogieFront) rig._bogieFront = Bogie("BogieFront", -rig.Half);
        if (bogieRear) rig._bogieRear = Bogie("BogieRear", rig.Half);
        MeshInstance3D Bogie(string name, float z)
        {
            var mi = new MeshInstance3D { Name = name, Mesh = parts.Bogie, MaterialOverride = body, Position = new Vector3(0, 0, z),
                VisibilityRangeEnd = BogieRange, VisibilityRangeEndMargin = 10f };
            rig.AddChild(mi);
            return mi;
        }

        rig.SetDoors(0f);
        rig.SetPantographs(0f);
        rig.SetLever(0f);
        rig.SetLamps(Lamp.Off, Lamp.Off);
        // every node with a range (near, far, bogies); a caller tracking the tree again only refreshes the entries
        Styles.ZoomRanges.TrackTree(rig);
        return rig;
    }

    /// <summary>The body's box in the rig's own frame (as the train runs), for its collision.</summary>
    public Aabb NodeBox()
    {
        var a = Parts.Box;   // the meshes' own bounds, already in node space
        if (!Flipped) return a;
        return new Aabb(new Vector3(-(a.Position.X + a.Size.X), a.Position.Y, -(a.Position.Z + a.Size.Z)), a.Size);
    }

    /// <summary>The bogies' yaw against the body (radians, + to the left), each from the track's heading under its pivot.</summary>
    public void PoseBogies(float frontYaw, float rearYaw)
    {
        if (_bogieFront is not null && !(Mathf.Abs(frontYaw - _frontYaw) < 1e-3f))
        {
            _frontYaw = frontYaw;
            _bogieFront.Rotation = new Vector3(0, frontYaw, 0);
        }
        if (_bogieRear is not null && !(Mathf.Abs(rearYaw - _rearYaw) < 1e-3f))
        {
            _rearYaw = rearYaw;
            _bogieRear.Rotation = new Vector3(0, rearYaw, 0);
        }
    }

    /// <summary>Opens the doors on both sides: 0 shut, 1 fully open (plugged out first, then slid).</summary>
    public void SetDoors(float open)
    {
        open = Mathf.Clamp(open, 0f, 1f);
        if (Mathf.Abs(open - _doors) < 1e-3f) return;
        _doors = open;
        float plug = Mathf.Min(1f, open * 4f) * 0.05f;
        float slide = Mathf.Clamp((open - 0.15f) / 0.85f, 0f, 1f);
        foreach (var (node, closed, along, side) in _leaves)
            node.Position = TrainMeshBuilder.Node(closed + new Vector3(side * plug, 0, along * slide));
    }

    /// <summary>
    /// Raises the pantographs until their heads reach <paramref name="wireHeight"/> over the rail head (the contact wire);
    /// 0 lowers them onto the roof. <paramref name="which"/> raises only that one (its index on the vehicle), -1 all.
    /// </summary>
    public void SetPantographs(float wireHeight, int which = -1)
    {
        if (Mathf.Abs(wireHeight - _panto) < 1e-3f && which == _pantoWhich) return;
        _panto = wireHeight;
        _pantoWhich = which;
        for (int i = 0; i < _pantos.Length; i++)
        {
            var (lower, upper, head, hingeY) = _pantos[i];
            bool up = wireHeight > 0f && (which < 0 || which == i);
            // the head's top 0.07 m over its root; folded down it lies 0.1 m over the hinge
            float d = !up ? 0.1f : wireHeight - hingeY - 0.07f;
            var (tilt, knee) = TrainMeshBuilder.PantoJoints(d);
            float reach = Mathf.Clamp(d, 0.08f, 2f * TrainMeshBuilder.PantoArm - 0.01f);
            // node space: authored z is turned round, so the knee "back" (-z authored) is +z here
            lower.Rotation = new Vector3(tilt, 0, 0);
            upper.Position = new Vector3(0, knee.Y, -knee.X);
            upper.Rotation = new Vector3(-tilt, 0, 0);
            head.Position = new Vector3(0, reach, 0);
        }
    }

    /// <summary>The master controller's lever in the cabs: -1 full brake, 0 neutral, +1 full power.</summary>
    public void SetLever(float position)
    {
        for (int end = 0; end < 2; end++)
        {
            if (_levers[end] is not { } lever || Mathf.Abs(position - _lever[end]) < 1e-3f) continue;
            _lever[end] = position;
            // pushed toward the windscreen is power (its cab's forward is -Z in node space)
            lever.GetChild<Node3D>(0).Rotation = new Vector3(-position * 0.5f, 0, 0);
        }
    }

    /// <summary>
    /// The dials and lamps of the cab at the train's front end (#2135), each moved or shown only when its reading changes enough
    /// to see. The needles and lamps are made the first time (a driven train's leading car, the model viewer), so the traffic's
    /// trains never carry them. Nothing if that end has no cab.
    /// </summary>
    public void SetCab(in CabReading reading)
    {
        int end = Flipped ? 1 : 0;
        if (Parts.Dials[end] is not { } spec) return;
        (_dials[end] ??= new Dials(Content, spec, end)).Show(reading);
    }

    /// <summary>A cab's instruments alone, set to <paramref name="reading"/>: the model viewer's look at a desk (#2135).</summary>
    public static Node3D DialsAlone(int vehicle, in CabReading reading)
    {
        var root = new Node3D { Name = "CabDials" };
        if (TrainMeshBuilder.For(vehicle).Dials[0] is not { } spec) return root;
        root.AddChild(Dials.Faces("Instruments", spec));
        new Dials(root, spec, 0).Show(reading);
        return root;
    }

    /// <summary>A cab's moving instruments as nodes (node space, under the vehicle's content), drawn near the camera only.</summary>
    private sealed class Dials
    {
        /// <summary>The instruments are drawn this near (m): through the windscreen, past this, nobody reads them.</summary>
        public const float Range = 40f;

        private readonly TrainMeshBuilder.CabDials _spec;
        private readonly Node3D _speed, _limit, _cylinder, _pipe;
        private readonly MeshInstance3D[] _lamps;
        private float _speedShown = float.NaN, _limitShown = float.NaN, _cylinderShown = float.NaN, _pipeShown = float.NaN;
        private CabLamp _lampsShown = (CabLamp)255;

        public static MeshInstance3D Faces(string name, TrainMeshBuilder.CabDials spec) => new()
        {
            Name = name, Mesh = spec.Faces, MaterialOverride = Lit, VisibilityRangeEnd = Range,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };

        private static StandardMaterial3D? _lit;
        // backlit: unshaded, so they read in a tunnel and at night (the heavies' instruments, #221)
        private static StandardMaterial3D Lit => _lit ??= TrafficMeshBuilder.LampMaterial();

        public Dials(Node3D parent, TrainMeshBuilder.CabDials spec, int end)
        {
            _spec = spec;
            Node3D Pivot(string name, CarNeedle needle)
            {
                var node = new Node3D { Name = $"{name}{end}", Position = needle.Pivot };
                // made after the rig's tree was tracked (TrainVisual.Build): tracked here, so a zoomed view draws them with the faces
                node.AddChild(Styles.ZoomRanges.Track(new MeshInstance3D { Mesh = needle.Mesh, MaterialOverride = Lit,
                    VisibilityRangeEnd = Range, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off }));
                parent.AddChild(node);
                return node;
            }
            _speed = Pivot("Speedometer", spec.Speed);
            _limit = Pivot("LimitMark", spec.Limit);
            _cylinder = Pivot("CylinderGauge", spec.Cylinder);
            _pipe = Pivot("PipeGauge", spec.Pipe);
            _lamps = new MeshInstance3D[spec.Lamps.Length];
            for (int i = 0; i < _lamps.Length; i++)
            {
                _lamps[i] = Styles.ZoomRanges.Track(new MeshInstance3D { Name = $"CabLamp{end}_{i}", Mesh = spec.Lamps[i],
                    MaterialOverride = Lit, Visible = false, VisibilityRangeEnd = Range, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
                parent.AddChild(_lamps[i]);
            }
        }

        public void Show(in CabReading r)
        {
            // a step under what the eye tells apart on a dial this size: a quarter km/h, a fiftieth of a bar
            if (!(Mathf.Abs(r.SpeedKmh - _speedShown) < 0.25f))
            {
                _speedShown = r.SpeedKmh;
                Turn(_speed, _spec.Speed, r.SpeedKmh / _spec.SpeedoKmh);
            }
            if (!(Mathf.Abs(r.LimitKmh - _limitShown) < 0.25f))
            {
                _limitShown = r.LimitKmh;
                _limit.Visible = r.LimitKmh > 0.5f;
                Turn(_limit, _spec.Limit, r.LimitKmh / _spec.SpeedoKmh);
            }
            if (!(Mathf.Abs(r.CylinderBar - _cylinderShown) < 0.02f))
            {
                _cylinderShown = r.CylinderBar;
                Turn(_cylinder, _spec.Cylinder, r.CylinderBar / TrainMeshBuilder.CabDials.PressureBar);
            }
            if (!(Mathf.Abs(r.PipeBar - _pipeShown) < 0.02f))
            {
                _pipeShown = r.PipeBar;
                Turn(_pipe, _spec.Pipe, r.PipeBar / TrainMeshBuilder.CabDials.PressureBar);
            }
            if (r.Lamps != _lampsShown)
            {
                _lampsShown = r.Lamps;
                for (int i = 0; i < _lamps.Length; i++) _lamps[i].Visible = ((int)r.Lamps & (1 << i)) != 0;
            }
        }

        private static void Turn(Node3D node, CarNeedle needle, float t) => node.Basis = new Basis(needle.Axis, CarNeedle.Angle(t));
    }

    /// <summary>The lamps at the front and the rear as the train runs.</summary>
    public void SetLamps(Lamp front, Lamp rear)
    {
        if (front == _lampFront && rear == _lampRear) return;
        (_lampFront, _lampRear) = (front, rear);
        // the vehicle's own front end is the train's front unless it is turned round
        var ownFront = Flipped ? rear : front;
        var ownRear = Flipped ? front : rear;
        Show(0, ownFront);
        Show(1, ownRear);
        void Show(int end, Lamp lamp)
        {
            if (_head[end] is { } h) h.Visible = lamp == Lamp.Head;
            if (_tail[end] is { } t) t.Visible = lamp == Lamp.Tail;
        }
    }

    private readonly List<Label3D> _signs = new();
    private string _destination = "";

    /// <summary>The destination displays' amber (SBB's LED matrix) and their plates' black.</summary>
    private static readonly Color SignAmber = new(1f, 0.72f, 0.2f), SignPlate = new(0.03f, 0.03f, 0.03f);

    /// <summary>
    /// The line and destination on the vehicle's displays (#76 T2, <c>IR90  Brig</c>): over each cab's windscreen and high on both
    /// sides, amber on a black plate. Built the first time, the text changed only when it does (once a trip, never per frame);
    /// empty hides them (a random train shows none).
    /// </summary>
    public void SetDestination(string text)
    {
        if (text == _destination) return;
        _destination = text;
        if (_signs.Count == 0 && text.Length > 0) BuildSigns();
        foreach (var l in _signs)
        {
            l.Text = text;
            if (l.GetParent() is Node3D plate) plate.Visible = text.Length > 0;
        }
    }

    private void BuildSigns()
    {
        var box = Parts.Body.GetAabb();
        float top = box.End.Y, width = box.Size.X;
        var plateMaterial = new StandardMaterial3D { AlbedoColor = SignPlate, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        void Sign(string name, Vector3 at, float yaw, float plateWidth)
        {
            // the plate faces +Z before it is turned (a quad's front), the text 1 cm in front of it
            var plate = new MeshInstance3D
            {
                Name = name, Position = at, Rotation = new Vector3(0f, yaw, 0f), VisibilityRangeEnd = NearRange * 0.5f,
                Mesh = new QuadMesh { Size = new Vector2(plateWidth, 0.32f) }, MaterialOverride = plateMaterial,
            };
            const float pixel = 0.004f;
            var label = new Label3D
            {
                Name = "Text", Position = new Vector3(0f, 0f, 0.01f), PixelSize = pixel, FontSize = 56, OutlineSize = 0, Modulate = SignAmber,
                Width = plateWidth / pixel, AutowrapMode = TextServer.AutowrapMode.Off, Shaded = false, DoubleSided = false,
                VisibilityRangeEnd = NearRange * 0.5f,
            };
            plate.AddChild(label);
            Content.AddChild(plate);
            _signs.Add(label);
        }
        // over each cab's windscreen, facing out of that end (end 0 is the vehicle's own -Z end)
        for (int end = 0; end < 2; end++)
            if (Parts.Cabs[end] is not null)
                Sign($"FrontSign{end}", new Vector3(0f, top - 0.45f, end == 0 ? box.Position.Z - 0.02f : box.End.Z + 0.02f), end == 0 ? Mathf.Pi : 0f, width * 0.55f);
        // high on both sides, a third of the way along from the vehicle's own front
        float z = box.Position.Z + box.Size.Z / 3f;
        Sign("SideSignRight", new Vector3(box.End.X + 0.02f, top - 0.75f, z), Mathf.Pi * 0.5f, 1.6f);
        Sign("SideSignLeft", new Vector3(box.Position.X - 0.02f, top - 0.75f, z), -Mathf.Pi * 0.5f, 1.6f);
    }

    /// <summary>The driver's eye in the cab at the train's front end (rig space), or null if that end has none.</summary>
    public Vector3? FrontEye()
    {
        int end = Flipped ? 1 : 0;
        if (Parts.Cabs[end] is null) return null;
        var eye = TrainMeshBuilder.Node(Parts.EyeAt[end]);
        return Flipped ? new Vector3(-eye.X, eye.Y, -eye.Z) : eye;
    }
}
