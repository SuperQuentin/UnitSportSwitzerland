using Godot;
using UnitSport.Interiors;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// An airport terminal in place (#2579): the outside of the whole building always there, and its inside in sections
/// (<see cref="TerminalTile"/>) built on worker threads as an eye comes near and dropped behind it, so a terminal of any
/// size costs what is round the player. Only plain arrays are made off the main thread, every Godot object on it (#2519).
/// The node's frame is the plan's: x and z, y over the ground floor.
/// </summary>
public partial class TerminalBuilding : Node3D
{
    /// <summary>A section is drawn within <see cref="DrawM"/> of an eye and solid within <see cref="SolidM"/>; it goes past the second numbers.</summary>
    public const float DrawM = 170, DrawDropM = 210, SolidM = 45, SolidDropM = 65;
    /// <summary>How near a moving stair is seen to move.</summary>
    private const float StepsM = 90;

    /// <summary>Faster than this, metres a second, an eye only opens what is within <see cref="FastM"/>: an aircraft landing past.</summary>
    private const float FastMs = 30, FastM = 60;
    /// <summary>A section is uploaded in pieces of this many corners at most, and made solid in bodies of this many: each well under a millisecond or two.</summary>
    private const int DrawPiece = 30000, SolidPiece = 6000;

    private sealed class Section
    {
        /// <summary>What is left to make of its look and of its body, in order; a piece at a time within the frame's budget.</summary>
        public readonly Queue<Action> ToDraw = [], ToSolidify = [];
        public bool Drawn => Node != null && ToDraw.Count == 0;
        public bool IsSolid => Solid != null && ToSolidify.Count == 0;
        public Task<(InteriorMeshBuilder.TerminalMesh Mesh, float[] Lights)>? Job;
        public (InteriorMeshBuilder.TerminalMesh Mesh, float[] Lights) Data;
        /// <summary>Its work threw: it stays as it is from outside, a blind window.</summary>
        public bool Failed;
        public Node3D? Node;
        public Node3D? Solid;
        public ShaderMaterial? Lit;
        public (Node3D Node, Vector3 Pitch, float Rate, float Turn, Vector3 Pivot)[] Steps = [];
    }

    private TerminalShape _shape = null!;
    private readonly Dictionary<TerminalTile, Section> _sections = [];
    private readonly Dictionary<TerminalTile, MeshInstance3D> _blinds = [];
    private readonly List<Vector3> _eyes = [];
    private readonly List<(StaticBody3D Body, Vector3 Velocity)> _stairs = [];
    private readonly List<TerminalLift> _lifts = [];
    private readonly List<TerminalShuttle> _shuttles = [];
    private readonly List<BusGate> _busGates = [];
    private ShaderMaterial? _liftLook;
    private int _next;

    /// <summary>Where the bodies that need the building are, world; the camera when null.</summary>
    public Action<List<Vector3>>? Eyes { get; set; }
    /// <summary>Nothing drawn: a server's, only its collision.</summary>
    public bool SolidOnly { get; init; }

    /// <summary>What its halls' floors are made of in the realistic styles; read as each section is drawn.</summary>
    public HallFloor Floor { get; set; } = HallFloor.Plain;

    public TerminalShape Shape => _shape;
    public IReadOnlyList<TerminalLift> Lifts => _lifts;
    /// <summary>The cabins to the airport's other buildings, as the plan's <see cref="TerminalPlan.Stations"/>.</summary>
    public IReadOnlyList<TerminalShuttle> Shuttles => _shuttles;
    public JetBridges Bridges { get; } = new();
    /// <summary>The doors to the apron buses (#3010).</summary>
    public IReadOnlyList<BusGate> BusGates => _busGates;
    public int Drawn { get; private set; }
    public int Working { get; private set; }

    /// <param name="shell">Made with the shape off the main thread (<see cref="Prepare"/>).</param>
    /// <param name="ground">What the ground beside it is drawn with; null: the style's own.</param>
    public static TerminalBuilding Create(TerminalShape shape, InteriorMeshBuilder.TerminalShellMesh shell, bool solidOnly = false, Material? ground = null)
    {
        var node = new TerminalBuilding { Name = "Terminal", _shape = shape, SolidOnly = solidOnly };
        foreach (var t in shape.Tiles) node._sections[t] = new Section();
        if (!solidOnly)
        {
            node.AddChild(new MeshInstance3D { Name = "Shell", Mesh = InteriorNode.BuildMesh(shell.Outside, Avatar.HumanMeshBuilder.Material()) });
            if (shell.Shade.Vertices.Length > 0)
                node.AddChild(node._shade = new MeshInstance3D
                {
                    Name = "Shade", Mesh = InteriorNode.BuildMesh(shell.Shade, new StandardMaterial3D { CullMode = BaseMaterial3D.CullModeEnum.Disabled }),
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.ShadowsOnly, Visible = Styles.StyleKit.Realistic,
                });
            if (shell.Slab.Vertices.Length > 0) node.AddChild(Slab(shell, ground ?? Terrain.Earth.EarthWorld.NewGroundMaterial()));
            foreach (var (t, b) in shell.Blinds)
            {
                var pane = new MeshInstance3D { CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Name = $"Blind{t.Level}_{t.I}_{t.J}", Mesh = InteriorNode.BuildMesh(b, Avatar.HumanMeshBuilder.Material()) };
                node.AddChild(pane);
                node._blinds[t] = pane;
            }
        }
        node.AddChild(Body("ShellBody", [.. shell.Outside.Collision, .. shell.Slab.Collision]));
        // the lifts are always there: a few nodes, and a cabin that is somewhere whether anybody looks or not
        if (!solidOnly && shape.Plan.Links.Any(l => l.Kind == LinkKind.Lift)) node._liftLook = Lit(TerminalLights.Even, -1000);
        foreach (var l in shape.Plan.Links)
            if (l.Kind == LinkKind.Lift)
            {
                var lift = TerminalLift.Create(shape, l, node._lifts.Count, solidOnly, node._liftLook);
                node._lifts.Add(lift);
                node.AddChild(lift);
            }
        foreach (var s in shape.Plan.Stations)
        {
            if (!solidOnly) node._liftLook ??= Lit(TerminalLights.Even, -1000);
            var shuttle = TerminalShuttle.Create(shape, s, solidOnly, node._liftLook);
            node._shuttles.Add(shuttle);
            node.AddChild(shuttle);
        }
        for (int i = 0; i < shape.Plan.Doors.Count; i++)
            if (shape.Opens(i))
            {
                var d = shape.Plan.Doors[i];
                if (!solidOnly) node._liftLook ??= Lit(TerminalLights.Even, -1000);
                var gate = BusGate.Create(d, shape.Y(d.Level), solidOnly, node._liftLook);
                if (d.Kind == DoorKind.Gate) gate.Its = [.. shape.Plan.Gates.Where(g => g.Door == i).Select(g => g.Stand)];
                node._busGates.Add(gate);
                node.AddChild(gate);
            }
        if (!solidOnly && shape.Bridges.Count + shape.Stairs.Count > 0) node._liftLook ??= Lit(TerminalLights.Even, -1000);
        for (int i = 0; i < shape.Plan.Doors.Count; i++)
        {
            if (shape.Plan.Doors[i] is not { Kind: DoorKind.Gate } d || shape.Plan.LandingAt(i) == null) continue;
            if (!solidOnly) node._liftLook ??= Lit(TerminalLights.Even, -1000);
            node.Bridges.Add(TerminalLanding.Create(shape.Plan, i, shape.Y(d.Level), solidOnly, node._liftLook));
        }
        node.AddChild(node.Bridges);
        node._toStairs = new Queue<UnitSport.Airports.Bridges.BridgePlan>(shape.Stairs);
        node._toBridge = new Queue<UnitSport.Airports.Bridges.SiteBridges.Built>(shape.Bridges);
        node.SetNotifyTransform(true);
        return node;
    }

    /// <summary>The slab at the walls, a piece of the ground: its material, its colour and its patterns, which run on across the edge.</summary>
    private static MeshInstance3D Slab(InteriorMeshBuilder.TerminalShellMesh shell, Material ground)
    {
        var mesh = new ArrayMesh();
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = shell.Slab.Vertices;
        arrays[(int)Mesh.ArrayType.Color] = shell.Slab.Colors;
        // (up all over: its edge dips a little and is not to be seen)
        var up = new Vector3[shell.Slab.Vertices.Length];
        Array.Fill(up, Vector3.Up);
        arrays[(int)Mesh.ArrayType.Normal] = up;
        if (shell.SlabPattern is var (c1, c2))
        {
            arrays[(int)Mesh.ArrayType.Custom1] = c1;
            arrays[(int)Mesh.ArrayType.Custom2] = c2;
        }
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, flags: shell.SlabPattern != null ? Terrain.Earth.LeafPattern.Flags : 0);
        return new MeshInstance3D { Name = "Slab", Mesh = mesh, MaterialOverride = ground, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    }

    private static readonly Lazy<Terrain.BuildScheduler> Threads = new(() => new Terrain.BuildScheduler(2));

    /// <summary>
    /// A terminal's work off the main thread, on threads of its own below normal priority as the ground's builds are (#1381):
    /// the shared pool's, at normal priority, take the main thread's time on a busy machine.
    /// </summary>
    public static Task<T> Aside<T>(Func<T> work) => Core.Platform.IsMobile ? Task.Run(work)
        : Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.DenyChildAttach, Threads.Value);

    /// <summary>The plan made ready and its outside meshed: a second or so, for a worker thread.</summary>
    public static (TerminalShape Shape, InteriorMeshBuilder.TerminalShellMesh Shell) Prepare(TerminalPlan plan, TerminalPlace? place = null,
        IReadOnlyList<UnitSport.Airports.Bridges.SiteBridges.Built>? bridges = null)
    {
        var stairs = place == null ? [] : UnitSport.Airports.Bridges.BridgeRule.Stairs(place, plan, (bridges ?? []).Select(b => b.Bridge));
        var shape = new TerminalShape(plan) 
        {
            Bridges = bridges ?? [], Stairs = stairs,
            Ways = place == null ? new Dictionary<string, UnitSport.Airports.People.GateWay>() : UnitSport.Airports.People.ApronWays.Of(place, plan, (bridges ?? []).Select(b => b.Bridge.Door).ToHashSet(), stairs),
        };
        var shell = InteriorMeshBuilder.TerminalShell(shape);
        if (place != null && shell.Slab.Vertices.Length > 0)
        {
            // the pattern of the leaf under its middle, carried on over its neighbours: two leaves' differ by whole periods
            var leaf = Terrain.Format.CubeKey.FromEcef(place.Frame.Origin, Terrain.Leaves.LeafFrames.LeafLevel);
            var (anchor, stand) = (leaf.Anchor, TerminalPlace.Stand(plan));
            float shift = (float)Terrain.Leaves.LeafStandIn.Offset;
            shell = shell with
            {
                SlabPattern = Terrain.Earth.LeafPattern.For(leaf).Bake(Array.ConvertAll(shell.Slab.Vertices, v =>
                {
                    var p = stand * v;
                    var (x, y, z) = anchor.ToLocal(place.Frame.ToEcef(p.X, p.Y, p.Z));
                    return new Vector3((float)x + shift, (float)y, (float)z + shift);
                })),
            };
        }
        return (shape, shell);
    }

    private Queue<UnitSport.Airports.Bridges.BridgePlan> _toStairs = [];
    // its bridges still to stand, one a frame
    private Queue<UnitSport.Airports.Bridges.SiteBridges.Built> _toBridge = [];

    /// <summary>The look of what moves inside a terminal, lit evenly: a cabin's, a bridge's.</summary>
    internal static ShaderMaterial EvenLook() => Lit(TerminalLights.Even, -1000);

    private static ShaderMaterial Lit(float[] lights, float floor)
    {
        var lit = Styles.StyleKit.Material(Styles.MaterialRole.Terminal);
        lit.SetShaderParameter("room_lights", TerminalLights.Texture(lights));
        lit.SetShaderParameter("floor_base", floor);
        lit.SetShaderParameter("storey_height", 100000f);
        lit.SetShaderParameter("floor_count", 1);
        return lit;
    }

    private static StaticBody3D Body(string name, Vector3[] faces)
    {
        var body = new StaticBody3D { Name = name };
        body.AddChild(new CollisionShape3D { Shape = new ConcavePolygonShape3D { Data = faces, BackfaceCollision = true } });
        return body;
    }

    public override void _Notification(int what)
    {
        if (what != NotificationTransformChanged && what != NotificationEnterTree || !IsInsideTree()) return;
        var frame = new Projection(GlobalTransform.AffineInverse());
        foreach (var s in _sections.Values) s.Lit?.SetShaderParameter("interior_frame", frame);
        _liftLook?.SetShaderParameter("interior_frame", frame);
        foreach (var (body, v) in _stairs) body.ConstantLinearVelocity = GlobalBasis * v;
    }

    /// <summary>How far a section is from the nearest eye, metres.</summary>
    private float Distance(TerminalTile t)
    {
        float best = float.MaxValue, y = _shape.Y(t.Level);
        var q = t.Square;
        foreach (var e in _eyes)
        {
            float dx = Math.Max(0, Math.Max(q.X0 - e.X, e.X - q.X1)), dz = Math.Max(0, Math.Max(q.Z0 - e.Z, e.Z - q.Z1)), dy = Math.Max(0, Math.Max(y - 2 - e.Y, e.Y - y - 12));
            best = Math.Min(best, dx * dx + dy * dy + dz * dz);
        }
        return MathF.Sqrt(best);
    }

    /// <summary>The inner walls' and floors' shadow, which only the realistic styles' figures and halls have a use for (#3349).</summary>
    private MeshInstance3D? _shade;

    public override void _Process(double delta)
    {
        bool shade = Styles.StyleKit.Realistic && Styles.LookLab.HallShade;
        if (_shade != null && _shade.Visible != shade) _shade.Visible = shade;
        _eyes.Clear();
        if (Eyes != null) Eyes(_eyes);
        else if (GetViewport()?.GetCamera3D() is { } camera) _eyes.Add(camera.GlobalPosition);
        if (_eyes.Count == 0) return;
        var into = GlobalTransform.AffineInverse();
        for (int i = 0; i < _eyes.Count; i++) _eyes[i] = into * _eyes[i];
        float moved = _eyes[0].DistanceTo(_lastEye);
        bool fast = !SolidOnly && moved > FastMs * (float)delta;
        _lastEye = _eyes[0];
        if (_toStairs.TryDequeue(out var stairs)) AddChild(GateStairs.Create(stairs, _liftLook, SolidOnly));
        else if (_toBridge.TryDequeue(out var bridge)) Bridges.Add(JetBridge.Create(bridge, null, _liftLook, SolidOnly));
        Bridges.Near(_eyes);
        // what is ready is made in pieces while the frame's budget lasts, one at least; at most two sections on the workers,
        // the nearest first
        _clock.Restart();
        _worked = false;
        TerminalTile? want = null;
        float nearest = float.MaxValue;
        int working = 0, drawn = 0;
        double clock = Net.ClockSync.SimNow;
        float reach = SolidOnly ? SolidM : fast ? FastM : DrawM, drop = SolidOnly ? SolidDropM : DrawDropM;
        foreach (var (t, s) in _sections)
        {
            float d = Distance(t);
            if (s.Job is { IsCompleted: true } job)
            {
                s.Job = null;
                // said once, not asked for again: the same plan fails the same way
                if (job.IsFaulted) { s.Failed = true; GD.PushError($"[terminal] section {t} failed: {job.Exception!.InnerException}"); }
                else if (d < drop) s.Data = job.Result;
            }
            if (s.Job != null) { working++; continue; }
            if (s.Failed) continue;
            if (s.Data.Mesh == null)
            {
                if (d < reach && d < nearest) (nearest, want) = (d, t);
                continue;
            }
            if (d > drop) { Drop(t, s); continue; }
            if (s.Node == null) Make(t, s);
            Work(s.ToDraw);
            if (!s.Drawn) continue;
            drawn++;
            if (d < StepsM)
                foreach (var (treads, pitch, rate, turn, pivot) in s.Steps)
                {
                    // slid by less than a pitch, then back: the same picture again
                    float p = TerminalMotion.Phase(clock, 1, rate);
                    if (turn != 0)
                    {
                        var b = new Basis(Vector3.Up, turn * p);
                        treads.Transform = new Transform3D(b, pivot - b * pivot);
                    }
                    else treads.Position = pitch * p - (pitch.Y < 0 ? pitch : Vector3.Zero);
                }
            if (s.Solid == null && d < SolidM) Solidify(s);
            else if (s.Solid != null && d > SolidDropM) Soften(s);
            Work(s.ToSolidify);
        }
        if (want is { } w && working < 2)
        {
            var shape = _shape;
            _sections[w].Job = Aside(() => (InteriorMeshBuilder.TerminalSection(shape, w), TerminalLights.Table(shape, w)));
            working++;
        }
        (Working, Drawn) = (working, drawn);
        StepMs = _clock.Elapsed.TotalMilliseconds;
    }

    private Vector3 _lastEye;
    private readonly System.Diagnostics.Stopwatch _clock = new();
    private bool _worked;
    /// <summary>The longest one piece took, ms: for the measurements.</summary>
    public double WorstPiece { get; set; }
    /// <summary>What this node's last step took of the main thread, ms: for the measurements.</summary>
    public double StepMs { get; private set; }
    /// <summary>Pieces made so far.</summary>
    public int Pieces { get; private set; }

    /// <summary>Pieces while the frame's budget (<c>CommitBudgetMs</c>, the ground's) lasts, one a frame at least.</summary>
    private void Work(Queue<Action> pieces)
    {
        while (pieces.Count > 0 && (!_worked || _clock.Elapsed.TotalMilliseconds < Core.GameSettings.Current.CommitBudgetMs / 2))
        {
            double from = _clock.Elapsed.TotalMilliseconds;
            pieces.Dequeue()();
            WorstPiece = Math.Max(WorstPiece, _clock.Elapsed.TotalMilliseconds - from);
            _worked = true;
            Pieces++;
        }
    }

    /// <summary>Whether everything within a distance of a point (the node's frame) is there: drawn, and solid within <see cref="SolidM"/>.</summary>
    public bool Ready(Vector3 at, float within)
    {
        _eyes.Clear();
        _eyes.Add(at);
        foreach (var (t, s) in _sections)
        {
            float d = Distance(t);
            if (d < within && (!s.Drawn || d < SolidM - 1 && !s.IsSolid)) return false;
        }
        return true;
    }

    /// <summary>How many sections within a distance of a point (the node's frame) are not drawn yet; one that failed never is, and does not count.</summary>
    public int Undrawn(Vector3 at, float within)
    {
        _eyes.Clear();
        _eyes.Add(at);
        int n = 0;
        foreach (var (t, s) in _sections)
            if (!s.Drawn && !s.Failed && Distance(t) < within) n++;
        return n;
    }

    private void Make(TerminalTile t, Section s)
    {
        var node = new Node3D { Name = $"Section{t.Level}_{t.I}_{t.J}" };
        if (!SolidOnly)
        {
            var lit = Lit(s.Data.Lights, _shape.Y(t.Level));
            lit.SetShaderParameter("interior_frame", new Projection(GlobalTransform.AffineInverse()));
            // (as plain numbers: Godot turns a Color given to a shader from sRGB to linear, and these are linear already)
            static Vector4 Linear(Color c) => new(c.R, c.G, c.B, c.A);
            lit.SetShaderParameter("floor_land", Linear(Floor.Land));
            lit.SetShaderParameter("floor_air", Linear(Floor.Air));
            lit.SetShaderParameter("seat_colour", Linear(Floor.Seat));
            s.Lit = lit;
            // the shell casts the building's shadow: nothing inside adds to it but passes to draw
            MeshInstance3D Piece(string name, InteriorMeshBuilder.MeshData mesh, Material look, Material? over)
            {
                var piece = new MeshInstance3D { Name = name, Mesh = InteriorNode.BuildMesh(mesh, look), MaterialOverride = over, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                node.AddChild(piece);
                return piece;
            }
            var inside = s.Data.Mesh.Inside;
            for (int from = 0; from < inside.Vertices.Length; from += DrawPiece)
            {
                int first = from, n = Math.Min(DrawPiece, inside.Vertices.Length - from);
                s.ToDraw.Enqueue(() => Piece($"Inside{first / DrawPiece}", inside with { Vertices = inside.Vertices[first..(first + n)], Colors = inside.Colors[first..(first + n)], Collision = [] }, lit, lit));
            }
            var glass = s.Data.Mesh.Glass;
            if (glass.Vertices.Length > 0) s.ToDraw.Enqueue(() => Piece("Glass", glass, InteriorMeshBuilder.TerminalGlass(), null));
            s.Steps = new (Node3D, Vector3, float, float, Vector3)[s.Data.Mesh.Steps.Count];
            for (int i = 0; i < s.Steps.Length; i++)
            {
                var (k, step) = (i, s.Data.Mesh.Steps[i]);
                s.ToDraw.Enqueue(() => s.Steps[k] = (Piece($"Steps{k}", step.Mesh, lit, lit), step.Pitch, step.Speed / (step.Turn != 0 ? Math.Abs(step.Turn) : step.Pitch.Length()), step.Turn, step.Pivot));
            }
            if (_blinds.TryGetValue(t, out var blind)) s.ToDraw.Enqueue(() => blind.Visible = false);
        }
        s.Node = node;
        AddChild(node);
    }

    private void Solidify(Section s)
    {
        var solid = new Node3D { Name = "Solid" };
        var all = s.Data.Mesh.Inside.Collision;
        for (int from = 0; from < all.Length; from += SolidPiece)
        {
            int first = from;
            s.ToSolidify.Enqueue(() => solid.AddChild(Body($"Body{first / SolidPiece}", all[first..Math.Min(first + SolidPiece, all.Length)])));
        }
        foreach (var (faces, v) in s.Data.Mesh.Moving)
            s.ToSolidify.Enqueue(() =>
            {
                var body = Body($"Escalator{_next++}", faces);
                body.ConstantLinearVelocity = GlobalBasis * v;
                solid.AddChild(body);
                _stairs.Add((body, v));
            });
        s.Solid = solid;
        s.Node!.AddChild(solid);
    }

    private void Soften(Section s)
    {
        foreach (var c in s.Solid!.GetChildren()) _stairs.RemoveAll(m => m.Body == c);
        s.ToSolidify.Clear();
        s.Solid.QueueFree();
        s.Solid = null;
    }

    private void Drop(TerminalTile t, Section s)
    {
        if (s.Solid != null) Soften(s);
        s.ToDraw.Clear();
        s.Node?.QueueFree();
        (s.Node, s.Lit, s.Data, s.Steps) = (null, null, default, []);
        if (_blinds.TryGetValue(t, out var blind)) blind.Visible = true;
    }
}
