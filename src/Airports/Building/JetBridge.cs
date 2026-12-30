using Godot;
using UnitSport.Airports.Bridges;
using UnitSport.Airports.Traffic;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Player;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// A gate's jet bridge in place (#424), a child of its terminal in the plan's frame. Where it is follows from what the airport's traffic
/// told it (<see cref="AirTraffic.At"/>) and the flights' clock alone, so every peer has the same one and nothing is sent. Each part is a
/// node put where <see cref="BridgeParts"/> says; nobody is pushed by them, whoever stands in one is carried
/// (<see cref="FootPlayer.CarriedBy"/>) by the peer that moves that body. Stepped by <see cref="JetBridges"/>.
/// </summary>
public partial class JetBridge : Node3D
{
    /// <summary>Solid within this of an eye and soft past the second, drawn within the third, metres.</summary>
    public const float SolidM = 60, SolidDropM = 80, SeenM = 1800;
    private const float InsideM = 160;
    /// <summary>How near the gate's door somebody opens it, and how fast.</summary>
    private const float GateNear = 2.6f, GateSpeed = 1.6f;

    private BridgePlan _plan = null!;
    private SiteBridges.Built? _built;
    private string _airport = "";
    private bool _solidOnly;
    private BridgePose _pose;
    private BridgeDock _dock;
    private AirTraffic.Served? _served;
    private double _look;
    private bool _placed;
    private float _gate;
    private float _heading;
    /// <summary>Nothing of it changes until it is told something else: a step then only asks whether it was (#2937).</summary>
    private bool _rests;
    private (BridgeOrder? Order, BridgeDock Dock) _restsAs;
    private double _doorLook;
    private bool _lit;
    private bool _doorNear;
    /// <summary>The gate's door stands open until then (<see cref="GameClock.Now"/>): for the crowd that goes through it.</summary>
    public double Held { get; set; }
    private Vector2 _middle;

    // the parts that move, each a node; the bodies ride on them
    private Node3D _drum = null!, _cab = null!, _cabDrum = null!, _bogie = null!, _legs = null!, _sleeves = null!;
    private Node3D[] _tunnels = [];
    private Node3D? _shutter, _flap, _hood, _beacon;
    private readonly Node3D[] _leaves = new Node3D[2];
    private MultiMesh? _rotundaOut, _rotundaIn, _cabOut, _cabIn;
    private ulong _rotundaStrips = ulong.MaxValue, _cabStrips = ulong.MaxValue;

    public BridgePlan Plan => _plan;
    public BridgePose Pose => _pose;
    /// <summary>What it was told last; null while it waits.</summary>
    public BridgeOrder? Order { get; private set; }
    public AirTraffic.Served? Served => _served;
    public SiteBridges.Built? Built => _built;
    public bool IsSolid => _bodies != null;
    public float Seconds { get; private set; }
    public bool Moving { get; private set; }

    public static JetBridge Create(SiteBridges.Built built, InteriorMeshBuilder.BridgeMesh? link, Material? look, bool solidOnly)
    {
        var b = new JetBridge { Name = $"JetBridge{built.Stand.Id}", _built = built, _airport = built.Place.Site.Code };
        b.Make(built.Bridge, link, look, solidOnly);
        return b;
    }

    private static readonly Dictionary<string, InteriorMeshBuilder.BridgeMesh> Meshes = [];
    private static readonly Dictionary<string, (ArrayMesh? Outside, ArrayMesh? Inside, ArrayMesh? Glass)> Shared = [];

    private static InteriorMeshBuilder.BridgeMesh MeshOf(string key, Func<InteriorMeshBuilder.BridgeMesh> make) => Meshes.TryGetValue(key, out var m) ? m : Meshes[key] = make();

    private void Make(BridgePlan plan, InteriorMeshBuilder.BridgeMesh? link, Material? look, bool solidOnly)
    {
        (_plan, _solidOnly, Seconds, _pose, _dock) = (plan, solidOnly, BridgeMotion.Seconds(plan), plan.Parked, plan.Usual);
        List<(InteriorMeshBuilder.MeshData Data, MeshInstance3D Node)> skins = [];
        Node3D Part(string name, Node3D? under = null)
        {
            var n = new Node3D { Name = name };
            (under ?? this).AddChild(n);
            return n;
        }
        _drum = Part("Rotunda");
        _cab = Part("Cab");
        _cabDrum = Part("CabOpening");
        _tunnels = new Node3D[plan.Tunnels];
        for (int i = 0; i < _tunnels.Length; i++) _tunnels[i] = Part($"Tunnel{i}");
        _sleeves = Part("Sleeves");
        _bogie = Part("Bogie");
        _legs = Part("Legs");
        if (solidOnly) return;

        // one mesh for all bridges of a size; the link is this gate's own
        void Show(Node3D under, string? key, Func<InteriorMeshBuilder.BridgeMesh> make)
        {
            (ArrayMesh? Outside, ArrayMesh? Inside, ArrayMesh? Glass) m = default;
            var data = key == null ? make() : MeshOf(key, make);
            if (key == null || !Shared.TryGetValue(key, out m))
            {
                static ArrayMesh? Of(InteriorMeshBuilder.MeshData d, Material with) => d.Vertices.Length > 0 ? InteriorNode.BuildMesh(d, with) : null;
                m = (Of(data.Outside, Avatar.HumanMeshBuilder.Material()), Of(data.Inside, look!), Of(data.Glass, InteriorMeshBuilder.TerminalGlass()));
                if (key != null) Shared[key] = m;
            }
            if (m.Outside != null)
            {
                var skin = new MeshInstance3D { Name = "Outside", Mesh = m.Outside, VisibilityRangeEnd = SeenM };
                under.AddChild(skin);
                skins.Add((data.Outside, skin));
            }
            if (m.Inside != null) under.AddChild(new MeshInstance3D { Name = "Inside", Mesh = m.Inside, MaterialOverride = look, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = InsideM });
            if (m.Glass != null) under.AddChild(new MeshInstance3D { Name = "Glass", Mesh = m.Glass, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = InsideM * 2 });
        }
        Show(this, null, () => link ?? InteriorMeshBuilder.BridgeLink(plan));
        int last = plan.Tunnels - 1;
        for (int i = 0; i < _tunnels.Length; i++)
        {
            int k = i;
            Show(_tunnels[i], FormattableString.Invariant($"tunnel{i}/{plan.Tunnels} {plan.Tunnel:F3}"), () => InteriorMeshBuilder.BridgeTunnel(k, plan.Tunnels, plan.Tunnel));
        }
        var rotunda = Part("Room");
        rotunda.Transform = BridgeParts.Level(plan.Rotunda, plan.RotundaY, plan.LinkOut);
        Show(rotunda, "room", InteriorMeshBuilder.BridgeRoom);
        var back = Part("LinkOpening");
        back.Transform = BridgeParts.Level(plan.Rotunda, plan.RotundaY, -plan.LinkOut);
        Show(back, "opening0", () => InteriorMeshBuilder.BridgeOpening(InteriorMeshBuilder.TunnelIn(0), InteriorMeshBuilder.TunnelOut(0), BridgeSize.Room + 0.05f));
        Show(_drum, "opening0", null!);
        Show(_cabDrum, $"opening{last}", () => InteriorMeshBuilder.BridgeOpening(InteriorMeshBuilder.TunnelIn(last), InteriorMeshBuilder.TunnelOut(last), BridgeSize.Room + 0.05f + 0.1f * last));
        Show(_cab, "room", InteriorMeshBuilder.BridgeRoom);
        Show(_cab, "cab", InteriorMeshBuilder.BridgeCab);
        (_rotundaOut, _rotundaIn) = Curtain(rotunda, look!);
        (_cabOut, _cabIn) = Curtain(_cab, look!);
        _shutter = Part("Shutter", _cab);
        _shutter.Position = new Vector3(0, BridgeSize.Room, BridgeSize.Front - 0.05f);
        Show(_shutter, "shutter", InteriorMeshBuilder.BridgeShutter);
        _flap = Part("Flap", _cab);
        _flap.Position = new Vector3(0, 0, BridgeSize.Front);
        Show(_flap, "flap", InteriorMeshBuilder.BridgeFlap);
        _hood = Part("Hood", _cab);
        _hood.Position = new Vector3(0, 0, BridgeSize.Front + 0.012f);
        Show(_hood, "hood", InteriorMeshBuilder.BridgeHoodMesh);
        Show(_sleeves, "sleeves", InteriorMeshBuilder.BridgeSleeves);
        Show(_legs, "legs", InteriorMeshBuilder.BridgeLegs);
        Show(_bogie, "bogie", InteriorMeshBuilder.BridgeBogie);
        _skins = [.. skins];
        for (int i = 0; i < 2; i++)
        {
            _leaves[i] = Part($"Leaf{i}");
            Show(_leaves[i], "leaf", () => InteriorMeshBuilder.BridgeGateLeaf());
        }
        _beacon = new MeshInstance3D
        {
            Name = "Beacon", Visible = false, VisibilityRangeEnd = 600, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Position = new Vector3(0, BridgeSize.Room + 0.56f, 0),
            Mesh = _lamp ??= new BoxMesh { Size = new Vector3(0.2f, 0.16f, 0.2f), Material = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(1f, 0.62f, 0.1f) } },
        };
        _cab.AddChild(_beacon);
        Styles.ZoomRanges.TrackTree(this);
        Put(_pose);
        Gate(0);
    }

    private static BoxMesh? _lamp;
    private static ArrayMesh? _stripOut, _stripIn;
    private static InteriorMeshBuilder.MeshData? _stripData;

    private (MultiMesh Outside, MultiMesh Inside) Curtain(Node3D under, Material look)
    {
        if (_stripOut == null)
        {
            var (o, i) = InteriorMeshBuilder.BridgeStrip();
            _stripData = o;
            (_stripOut, _stripIn) = (InteriorNode.BuildMesh(o, Avatar.HumanMeshBuilder.Material()), InteriorNode.BuildMesh(i, look));
        }
        MultiMesh Of(Mesh mesh) => new() { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh, InstanceCount = BridgeSolids.Strips };
        var (a, b) = (Of(_stripOut), Of(_stripIn!));
        // (its size does not follow from strips drawn at nothing)
        var box = new Aabb(new Vector3(-2.2f, -0.1f, -2.2f), new Vector3(4.4f, 2.7f, 4.4f));
        var curtain = new MultiMeshInstance3D { Name = "Curtain", Multimesh = a, VisibilityRangeEnd = SeenM, CustomAabb = box };
        under.AddChild(curtain);
        _curtains.Add(curtain);
        under.AddChild(new MultiMeshInstance3D { Name = "CurtainInside", Multimesh = b, MaterialOverride = look, VisibilityRangeEnd = InsideM, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, CustomAabb = box });
        return (a, b);
    }

    // ---- at rest, drawn as one ---------------------------------------------------------------------------------------------------

    /// <summary>How long it has to stand still before its outside is put together, s.</summary>
    private const double StillFor = 3;
    private (InteriorMeshBuilder.MeshData Data, MeshInstance3D Node)[] _skins = [];
    private readonly List<MultiMeshInstance3D> _curtains = [];
    private MeshInstance3D? _whole;
    private Task<ArrayMesh>? _joining;
    private double _still;

    /// <summary>
    /// A bridge stands for an hour between two trips: its outside is then one mesh instead of sixteen, each drawn again for every shadow
    /// (#2937). Put together on a worker, once for each time it comes to rest; the parts are shown again the moment it is told to move.
    /// </summary>
    private void Join(float dt)
    {
        if (_whole != null || _skins.Length == 0 || (_still += dt) < StillFor) return;
        if (_joining == null)
        {
            Transform3D In(Node3D n)
            {
                var t = n.Transform;
                for (var p = n.GetParent(); p != this; p = p.GetParent()) t = ((Node3D)p).Transform * t;
                return t;
            }
            var parts = new List<(InteriorMeshBuilder.MeshData, Transform3D)>();
            foreach (var (data, node) in _skins) parts.Add((data, In(node)));
            ulong[] on = [_rotundaStrips, _cabStrips];
            for (int c = 0; c < 2; c++)
            {
                var room = In(_curtains[c]);
                for (int i = 0; i < BridgeSolids.Strips; i++)
                    if ((on[c] >> i & 1) != 0) parts.Add((_stripData!, room * new Transform3D(new Basis(Vector3.Up, i * MathF.Tau / BridgeSolids.Strips), Vector3.Zero)));
            }
            var paint = Avatar.HumanMeshBuilder.Material();
            _joining = TerminalBuilding.Aside(() =>
            {
                int count = 0;
                foreach (var (d, _) in parts) count += d.Vertices.Length;
                var (v, colours) = (new Vector3[count], new Color[count]);
                int at = 0;
                foreach (var (d, t) in parts)
                {
                    for (int i = 0; i < d.Vertices.Length; i++) v[at + i] = t * d.Vertices[i];
                    d.Colors.CopyTo(colours, at);
                    at += d.Vertices.Length;
                }
                using var gate = Core.RenderGate.Hold();
                return InteriorNode.BuildMesh(new InteriorMeshBuilder.MeshData(v, colours, []), paint);
            });
            return;
        }
        if (!_joining.IsCompleted) return;
        if (_joining.IsCompletedSuccessfully)
        {
            _whole = new MeshInstance3D { Name = "Whole", Mesh = _joining.Result, VisibilityRangeEnd = SeenM };
            AddChild(_whole);
            Styles.ZoomRanges.TrackTree(_whole);
            Apart(false);
        }
        else
        {
            GD.PushWarning($"[jetbridge] {Name}: {_joining.Exception?.GetBaseException().Message}");
            _skins = [];
        }
        _joining = null;
    }

    /// <summary>It moves, or is about to: its parts again. One still being put together is let go.</summary>
    private void Part()
    {
        (_rests, _still, _joining) = (false, 0, null);
        if (_whole == null) return;
        _whole.QueueFree();
        _whole = null;
        Apart(true);
    }

    private void Apart(bool shown)
    {
        foreach (var (_, node) in _skins) node.Visible = shown;
        foreach (var c in _curtains) c.Visible = shown;
    }

    // ---- each step -----------------------------------------------------------------------------------------------------------

    /// <summary>A physics step: where it is now, whoever stands in it taken along. <paramref name="riders"/>: the bodies this peer moves, near the terminal.</summary>
    public void Step(double now, float dt, List<FootPlayer> riders)
    {
        if ((_look -= dt) <= 0)
        {
            _look = 0.5;
            if (_built != null && AirTraffic.Instance is { } traffic)
            {
                if (_served is not { Holds: true }) _served = traffic.At(_airport, _built);
                // where the door is on this peer: its ground is its own
                if (_served is { } s && traffic.DoorOf(s, _built) is { } sill && BridgeMotion.Dock(_plan, sill, 1) is { } dock) _dock = dock;
            }
            else _served = null;
        }
        Order = _served is { Holds: true } held ? held.Craft.Bridge : null;
        bool over = Order is not { } last || now > last.At + Seconds;
        if (_rests)
        {
            if (over && _restsAs == (Order, _dock))
            {
                Doors(dt);
                Join(dt);
                return;
            }
            Part();
        }
        var to = BridgeMotion.At(_plan, _dock, Order, now);
        Moving = Order is { } o && now > o.At && now < o.At + Seconds;
        if (to != _pose || !_placed)
        {
            if (_placed) Carry(to, riders);
            Put(to);
        }
        // the door comes down where somebody stands between bridge and aircraft: back into the cab with them, gently
        if (Order is { Out: false } back && now - back.At < BridgeMotion.Door + BridgeMotion.Flap && _bodies != null) Clear(dt, riders);
        if (_bodies != null) Solidity(riders);
        bool lit = Moving && now % 1.0 < 0.5;
        if (_beacon != null && _lit != lit) _beacon.Visible = _lit = lit;
        Doors(dt);
        // (the wheels stay soft until nobody stands in them)
        if (over && !Moving && (_bodies == null || _wheels!.CollisionLayer != 0)) (_rests, _restsAs) = (true, (Order, _dock));
    }

    /// <summary>
    /// Docked, and for <paramref name="seconds"/> more as far as this peer can tell: by the flight its aircraft leaves as. On the server
    /// the same book says it.
    /// </summary>
    public bool StaysOpen(double seconds)
    {
        double now = AirTraffic.Clock;
        if (Order is not { } o || !o.Docked(now, Seconds)) return false;
        return Leaves() is not { } at || (at - AirTraffic.At(now)).TotalSeconds > seconds + AirportTraffic.BridgeBefore + Seconds;
    }

    /// <summary>When the aircraft it is at leaves, by the airport's book; null when the book does not know it.</summary>
    public DateTime? Leaves()
    {
        if (_served is not { } s || Flights.AirportFlights.Book(_airport) is not { } book) return null;
        var now = AirTraffic.At(AirTraffic.Clock);
        var its = book.Between(now.AddHours(-12), now.AddHours(3)).Where(x => x.Callsign == s.Craft.Card.Callsign).MinBy(x => Math.Abs((x.Blocks - now).TotalMinutes));
        return (its is { Direction: Flights.FlightDirection.Arrival, Turn: { } turn } ? book.Find(turn, now) : its)?.Blocks;
    }

    /// <summary>Whether a body stands in it.</summary>
    public bool Holds(FootPlayer p) => BridgeParts.Where(_plan, _pose, GlobalTransform.AffineInverse() * p.GlobalPosition) != BridgePart.None;

    /// <summary>Where it is at another moment, for the checks.</summary>
    public BridgePose At(double now) => BridgeMotion.At(_plan, _dock, Order, now);

    private void Carry(in BridgePose to, List<FootPlayer> riders)
    {
        var (into, frame) = (GlobalTransform.AffineInverse(), GlobalTransform);
        foreach (var p in riders)
        {
            if (p.Aboard) continue;
            var q = into * p.GlobalPosition;
            if (new Vector2(q.X, q.Z).DistanceTo(_plan.Rotunda) > _plan.Longest + 4) continue;
            var by = BridgeParts.Carry(_plan, _pose, to, q);
            if (by != Transform3D.Identity) p.CarriedBy(frame * by * into);
        }
    }

    private void Clear(float dt, List<FootPlayer> riders)
    {
        var cab = GlobalTransform * BridgeParts.Cab(_plan, _pose);
        var into = GlobalTransform.AffineInverse();
        foreach (var p in riders)
            if (!p.Aboard && BridgeParts.Where(_plan, _pose, into * p.GlobalPosition) == BridgePart.Doorway && (cab.AffineInverse() * p.GlobalPosition).Z > BridgeSize.Front - 0.45f)
                p.CarriedBy(new Transform3D(Basis.Identity, -cab.Basis.Z * 0.8f * dt));
    }

    /// <summary>Every part where a pose has it.</summary>
    private void Put(in BridgePose at)
    {
        var was = _pose;
        _pose = at;
        _placed = true;
        _middle = (_plan.Rotunda + BridgeParts.CabAt(_plan, at)) / 2;
        _drum.Transform = BridgeParts.Rotunda(_plan, at);
        _cab.Transform = BridgeParts.Cab(_plan, at);
        _cabDrum.Transform = BridgeParts.TunnelEnd(_plan, at) * new Transform3D(new Basis(Vector3.Up, MathF.PI), Vector3.Zero);
        for (int i = 0; i < _tunnels.Length; i++) _tunnels[i].Transform = BridgeParts.Tunnel(_plan, at, i);
        // the posts stand upright under the last tunnel, on wheels that turn the way they go
        var last = _tunnels[^1].Transform;
        var under = last * new Vector3(0, -0.32f, _plan.Tunnel - 2.4f);
        var foot = new Vector2(under.X, under.Z);
        var level = BridgeParts.Level(foot, under.Y, at.Along);
        _sleeves.Transform = level;
        float bogie = _plan.Ground + 0.6f;
        _legs.Transform = BridgeParts.Level(foot, bogie, at.Along) with { Basis = BridgeParts.Level(foot, 0, at.Along).Basis.Scaled(new Vector3(1, Math.Max(0.2f, under.Y - 0.3f - bogie), 1)) };
        var before = was.Along * (was.Length - at.Length);
        var step = (at.Along - was.Along) * at.Length - before;
        if (step.Length() > 1e-4f)
        {
            float way = Turn.Facing(step) - at.Yaw;
            // forward or backward is the same to a wheel
            way -= MathF.Round(way / MathF.PI) * MathF.PI;
            _heading = way;
        }
        _bogie.Transform = BridgeParts.Level(foot, _plan.Ground, at.Along) * new Transform3D(new Basis(Vector3.Up, _heading), Vector3.Zero);
        if (_shutter != null)
        {
            _shutter.Scale = new Vector3(1, Mathf.Lerp(1, 0.05f, at.Door), 1);
            _flap!.Rotation = new Vector3(Mathf.Lerp(-1.25f, MathF.Atan2(BridgeSize.FlapDrop, BridgeSize.Flap), at.Flap), 0, 0);
            _hood!.Scale = new Vector3(1, 1, Mathf.Lerp(0.25f, 1, at.Hood));
        }
        Strips();
        foreach (var (body, on) in _bodies ?? []) body.Transform = on.Transform;
    }

    /// <summary>The round rooms' curtains: a strip gives way to an opening and closes behind it.</summary>
    private void Strips()
    {
        float tunnel = BridgeMotion.Wrap(_pose.Yaw - Turn.Facing(_plan.LinkOut)), cab = BridgeMotion.Wrap(_pose.Yaw + MathF.PI - _pose.CabYaw);
        ulong a = 0, b = 0;
        for (int i = 0; i < BridgeSolids.Strips; i++)
        {
            if (BridgeSolids.Stands(i, tunnel) && BridgeSolids.Stands(i, MathF.PI)) a |= 1ul << i;
            if (BridgeSolids.Stands(i, cab) && BridgeSolids.Stands(i, 0)) b |= 1ul << i;
        }
        if (a != _rotundaStrips) { Set(a, _rotundaOut, _rotundaIn, _rotundaWall); _rotundaStrips = a; }
        if (b != _cabStrips) { Set(b, _cabOut, _cabIn, _cabWall); _cabStrips = b; }

        static void Set(ulong on, MultiMesh? outside, MultiMesh? inside, CollisionShape3D[]? wall)
        {
            for (int i = 0; i < BridgeSolids.Strips; i++)
            {
                bool stands = (on >> i & 1) != 0;
                if (outside != null)
                {
                    var at = new Transform3D(stands ? new Basis(Vector3.Up, i * MathF.Tau / BridgeSolids.Strips) : Basis.FromScale(Vector3.One * 1e-4f), Vector3.Zero);
                    outside.SetInstanceTransform(i, at);
                    inside!.SetInstanceTransform(i, at);
                }
                if (wall != null && wall[i].Disabled == stands) wall[i].Disabled = !stands;
            }
        }
    }

    // ---- what is solid ---------------------------------------------------------------------------------------------------------

    private List<(StaticBody3D Body, Node3D On)>? _bodies;
    private CollisionShape3D[]? _rotundaWall, _cabWall;
    private CollisionShape3D? _shut;
    private StaticBody3D? _step, _wheels, _gateBody;

    /// <summary>How far the nearest eye is (this frame's places): solid near one, nothing far off.</summary>
    public void Reach(float distance)
    {
        if (_bodies == null && distance < SolidM) Solidify();
        else if (_bodies != null && distance > SolidDropM) Soften();
    }

    /// <summary>How far a place of the building's frame is from it.</summary>
    public float Distance(Vector3 at) =>
        Math.Max(0, new Vector2(at.X, at.Z).DistanceTo(_middle) - _pose.Length / 2);

    private void Solidify()
    {
        _bodies = [];
        // (made where it stands: put there later, the engine sweeps it from the origin through whoever is between)
        StaticBody3D Body(string name, Node3D? on, IEnumerable<BridgeBox> boxes)
        {
            var body = new StaticBody3D { Name = name, Transform = on?.Transform ?? Transform3D.Identity };
            foreach (var b in boxes) body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = b.Size }, Transform = b.At });
            AddChild(body);
            if (on != null) _bodies!.Add((body, on));
            return body;
        }
        var front = BridgeParts.Level(_plan.Rotunda, _plan.RotundaY, _plan.LinkOut);
        var turned = new Transform3D(new Basis(Vector3.Up, MathF.PI), Vector3.Zero);
        Body("LinkBody", null, BridgeSolids.Link(_plan));
        Body("RotundaBody", null, BridgeSolids.Room().Concat(BridgeSolids.Doorway().Select(b => b with { At = turned * b.At })).Select(b => b with { At = front * b.At }));
        Body("RotundaOpening", _drum, BridgeSolids.Doorway());
        Body("CabOpening", _cabDrum, BridgeSolids.Doorway());
        for (int i = 0; i < _tunnels.Length; i++) Body($"TunnelBody{i}", _tunnels[i], BridgeSolids.Tunnel(_plan));
        Body("CabBody", _cab, BridgeSolids.Room().Concat(BridgeSolids.Front()));
        _shut = Body("ShutterBody", _cab, [BridgeSolids.Shutter()]).GetChild<CollisionShape3D>(0);
        _step = Body("StepBody", _cab, BridgeSolids.Step());
        CollisionShape3D[] Walls(string name, Node3D? on)
        {
            var body = Body(name, on, Enumerable.Range(0, BridgeSolids.Strips).Select(BridgeSolids.Wall));
            if (on == null) body.Transform = front;
            return body.GetChildren().Cast<CollisionShape3D>().ToArray();
        }
        _rotundaWall = Walls("RotundaWall", null);
        _cabWall = Walls("CabWall", _cab);
        // on the apron: the posts' wheels, soft while they roll, and the pillar
        _wheels = Body("WheelsBody", _bogie, [BridgeBox.Between(-1.15f, 0, -0.42f, 1.15f, 0.84f, 0.42f), BridgeBox.Between(-1.05f, 0.8f, -0.2f, 1.05f, 2.6f, 0.2f)]);
        Body("PillarBody", null, [BridgeBox.Between(-0.38f, _plan.Ground - 0.3f, -0.38f, 0.38f, _plan.RotundaY - 0.42f, 0.38f) is var b0 ? b0 with { At = BridgeParts.Level(_plan.Rotunda, 0, _plan.LinkOut) * b0.At } : default]);
        var gate = BridgeParts.Level(_plan.DoorAt, _plan.DoorY, _plan.DoorOut);
        var leaf = BridgeBox.Between(-InteriorMeshBuilder.GateLeaf, 0, 0.1f, InteriorMeshBuilder.GateLeaf, BridgeSize.Room, 0.16f);
        _gateBody = Body("GateBody", null, [leaf with { At = gate * leaf.At }]);
        (_rotundaStrips, _cabStrips) = (ulong.MaxValue, ulong.MaxValue);
        Strips();
        Solidity([]);
    }

    private void Soften()
    {
        foreach (var c in GetChildren()) if (c is StaticBody3D body) { RemoveChild(body); body.QueueFree(); }
        (_bodies, _rotundaWall, _cabWall, _shut, _step, _wheels, _gateBody) = (null, null, null, null, null, null, null);
    }

    private static void On(CollisionShape3D s, bool on) { if (s.Disabled == on) s.Disabled = !on; }
    private static void On(StaticBody3D b, bool on) { uint layer = on ? 1u : 0u; if (b.CollisionLayer != layer) b.CollisionLayer = layer; }

    private void Solidity(List<FootPlayer> riders)
    {
        On(_step!, _pose.Flap > 0);
        // (it stops people once it is down: on its way it pushes nobody)
        On(_shut!, _pose.Door <= 0);
        bool roll = !Moving;
        if (roll && _wheels!.CollisionLayer == 0)
            foreach (var p in riders) roll &= ToLocal(p.GlobalPosition).DistanceTo(_bogie.Position) > 2.2f;
        On(_wheels!, roll);
        On(_gateBody!, _gate < 0.05f);
    }

    /// <summary>The gate's door: aside for whoever comes near it, on every peer by itself.</summary>
    private void Doors(float dt)
    {
        if (_bodies == null && _gate == 0 && GameClock.Now >= Held) return;
        if ((_doorLook -= dt) <= 0)
        {
            _doorLook = 0.1;
            _doorNear = GameClock.Now < Held;
            var at = GlobalTransform * BridgeParts.At(_plan.DoorAt, _plan.DoorY);
            foreach (var s in PlayerSnapshot.Of(GetTree()))
                if (MathF.Abs(s.Pos.Y - at.Y) < 1.5f && new Vector2(s.Pos.X - at.X, s.Pos.Z - at.Z).LengthSquared() < GateNear * GateNear) { _doorNear = true; break; }
        }
        float to = _doorNear ? 1 : 0;
        if (_gate == to) return;
        Gate(Mathf.MoveToward(_gate, to, dt * GateSpeed));
        if (_gateBody != null) On(_gateBody, _gate < 0.05f);
    }

    private void Gate(float open)
    {
        if (open == _gate && _leaves[0]?.Position != Vector3.Zero) return;
        _gate = open;
        if (_leaves[0] == null) return;
        var door = BridgeParts.Level(_plan.DoorAt, _plan.DoorY, _plan.DoorOut);
        for (int i = 0; i < 2; i++)
            _leaves[i].Transform = door * new Transform3D(new Basis(Vector3.Up, i * MathF.PI), new Vector3((i == 0 ? 1 : -1) * open * (InteriorMeshBuilder.GateLeaf - 0.03f), 0, 0.13f));
    }

    /// <summary>Told by a check or the viewer, not by the traffic: a pose as it is.</summary>
    internal void Hold(BridgePose at)
    {
        Part();
        Put(at);
    }

    // ---- the viewer --------------------------------------------------------------------------------------------------------------

    /// <summary>A bridge by itself, for the viewer: level and straight out, or from an upper floor by steps along the wall.</summary>
    internal static BridgePlan Example(bool upper)
    {
        var door = new BridgePlan
        {
            Stand = "1", Gate = 0, Door = 0, DoorAt = default, DoorOut = new Vector2(0, 1), DoorY = upper ? 5.04f : 3.3f, Turn = upper ? 1 : 0, Off = upper ? 1.9f : 0, Run = upper ? 3.4f : 0.4f, Level = upper ? 1 : 2,
            Rotunda = default, RotundaY = 3.34f, Ground = 0, Tunnels = 2, Tunnel = 6.5f, Parked = default, Usual = default,
        };
        var p = door with { Rotunda = door.FlightAt + door.LinkOut * (door.Run + door.Level + BridgeSize.Hinge) };
        var sill = new BridgeSill(p.Rotunda + (upper ? new Vector2(5, 13.5f) : new Vector2(12.5f, 9.5f)), new Vector2(-1, 0), 3.3f);
        return p with { Usual = BridgeMotion.Dock(p, sill, 1)!.Value, Parked = new BridgePose(upper ? -0.35f : 0.2f, 10.5f, 3.34f, upper ? 0.7f : 1.2f) };
    }

    internal static Node3D Shown(BridgePlan plan, bool docked)
    {
        var look = TerminalBuilding.EvenLook();
        var b = new JetBridge { Name = "JetBridge" };
        b.Make(plan, null, look, solidOnly: false);
        b.SetPhysicsProcess(false);
        if (docked) b.Hold(BridgeMotion.At(plan, plan.Usual, true, 1000));
        return b;
    }
}

/// <summary>A terminal's jet bridges, stepped before the players are and after the aircraft were.</summary>
public partial class JetBridges : Node3D
{
    private readonly List<JetBridge> _all = [];
    private readonly List<FootPlayer> _riders = [];
    private readonly List<Vector3> _eyes = [];
    private double _scan;

    public IReadOnlyList<JetBridge> All => _all;
    private readonly List<TerminalLanding> _landings = [];
    /// <summary>The landings bridges end on (#3327), whose doors are stepped with them.</summary>
    public IReadOnlyList<TerminalLanding> Landings => _landings;
    /// <summary>The frame these bodies are in: a server's regions have their own.</summary>
    public Core.WorldOrigin? Frame { get; set; }

    public JetBridges() => (Name, ProcessPhysicsPriority) = ("JetBridges", -5);

    public void Add(JetBridge b)
    {
        _all.Add(b);
        AddChild(b);
    }

    public void Add(TerminalLanding l)
    {
        _landings.Add(l);
        AddChild(l);
    }

    /// <summary>The terminal's eyes, in its frame.</summary>
    public void Near(List<Vector3> eyes)
    {
        _eyes.Clear();
        _eyes.AddRange(eyes);
        foreach (var b in _all)
        {
            float d = float.MaxValue;
            foreach (var e in _eyes) d = Math.Min(d, b.Distance(e));
            b.Reach(d);
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        if ((_scan -= delta) <= 0)
        {
            _scan = 0.2;
            _riders.Clear();
            foreach (var p in FootPlayer.InTree)
                if (IsInstanceValid(p) && p.IsMultiplayerAuthority() && (Frame == null || p.Origin == Frame)) _riders.Add(p);
        }
        for (int i = _riders.Count - 1; i >= 0; i--) if (!IsInstanceValid(_riders[i]) || !_riders[i].IsInsideTree()) _riders.RemoveAt(i);
        double now = AirTraffic.Clock;
        foreach (var b in _all) b.Step(now, (float)delta, _riders);
        foreach (var l in _landings) l.Step(delta, _riders, _eyes);
    }
}
