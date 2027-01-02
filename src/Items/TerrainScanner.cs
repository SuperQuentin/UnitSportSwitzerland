using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Godot;
using UnitSport.Adventure.Together;
using UnitSport.Audio;
using UnitSport.Core;
using UnitSport.Terrain;

namespace UnitSport.Items;

/// <summary>
/// One terrain scan as this client draws it (#3292): a ring running over the drawn ground (a shader on the depth buffer)
/// and one MultiMesh of marks, each a shape of its class, built once from this client's own terrain, nearest first, at
/// most <see cref="BudgetMs"/> of the main thread a frame, well ahead of the ring. A child of <see cref="ItemEvents"/>
/// (a plain Node, so the origin shifter carries it). On a bridge the deck is marked too (a ray on the ground bodies' collision,
/// so only where this client has it), over the ground's own mark, which the deck hides from above. Freed after <see cref="TerrainScan.MarkSeconds"/>. Made only by
/// <see cref="OnPulse"/> on a client: the server builds nothing. Docs: <c>docs/notes/items/terrain-scan.md</c>.
/// </summary>
public partial class TerrainScanner : Node3D
{
    private const double BudgetMs = 1.0;
    private const int MaxLive = 4;
    private const float Lift = 0.07f;
    /// <summary>A deck counts from this high over the ground or the water (m), and is looked for this far over the higher of ground and scanner.</summary>
    private const float DeckMin = 0.6f, DeckReach = 30f;
    /// <summary>Flatter than a wall or a pole's cap, and as wide as this each way, or it is no deck.</summary>
    private const float DeckNormalY = 0.8f, DeckProbe = 0.6f;
    private static readonly StringName AgeParam = "age";

    /// <summary>The scans on screen (checks).</summary>
    public static readonly List<TerrainScanner> Live = new();

    public long Peer { get; private set; }
    /// <summary>Marks placed so far, and of each <see cref="ScanClass"/> (checks).</summary>
    public int Marks { get; private set; }
    public readonly int[] Counts = new int[5];
    public bool Built { get; private set; }
    /// <summary>Of <see cref="Marks"/>, those on a bridge deck (checks).</summary>
    public int Decks { get; private set; }
    /// <summary>The build's main-thread cost: all of it, its worst frame (ms), and how many frames it took.</summary>
    public double BuildMs { get; private set; }
    public double WorstMs { get; private set; }
    public int Frames { get; private set; }
    public double FirstMs { get; private set; }
    public double Age => GameClock.Now - _born;

    private IWorldGround _ground = null!;
    // worked out on a worker: null until the first build frame takes them
    private List<ScanPoint>? _points;
    private Task<List<ScanPoint>> _listed = null!;
    private int _next;
    private double _born, _e, _n;
    private Vector3 _east, _north;
    // the deck rays of the frame's build
    private PhysicsDirectSpaceState3D? _space;
    private PhysicsRayQueryParameters3D? _ray;
    private MultiMesh _multi = null!;
    // what was placed, in the node's frame: the check reads it (a headless MultiMesh keeps no instance data)
    private (Vector3 At, ScanClass Kind)[] _placed = null!;
    private ShaderMaterial? _marks, _ring;

    private static Shader? _markShader, _ringShader;
    private static SfxBank? _bank;

    /// <summary>The scan's own sound: a rising sweep with a short echo of itself.</summary>
    public static SfxBank PulseBank => _bank ??= SfxBank.Build("scan pulse", 1, 0.9f, 3292, static (_, n) =>
    {
        var s = new float[n];
        float phase = 0;
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / Dsp.Rate, k = Mathf.Min(t / 0.45f, 1f);
            phase += Mathf.Tau * Mathf.Lerp(220f, 1150f, k * k) / Dsp.Rate;
            float env = Mathf.Min(t / 0.03f, 1f) * Mathf.Exp(-t * 4.5f);
            s[i] = (Mathf.Sin(phase) + 0.3f * Mathf.Sin(phase * 2.01f)) * env;
            int echo = (int)(0.17f * Dsp.Rate);
            if (i >= echo) s[i] += 0.35f * s[i - echo];
        }
        return s;
    });

    private const string MarkPath = "res://shaders/scan_marks.gdshader", RingPath = "res://shaders/scan_ring.gdshader";

    /// <summary>
    /// The one-off costs of a client's first pulse, paid while the world is made: the sound; the node class, shaders,
    /// materials and meshes, which Godot sets up on first use (measured: 3 to 13 ms for the class, 6 for the materials);
    /// and the JIT of the pulse's own code, off the main thread.
    /// </summary>
    public static void Warm()
    {
        _ = PulseBank;
        var scan = new TerrainScanner();
        scan.Assemble(1);
        scan.Free();
        Task.Run(static () =>
        {
            const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            foreach (var type in new[] { typeof(TerrainScanner), typeof(TerrainScan), typeof(Crevasses) })
                foreach (var method in type.GetMethods(all))
                    if (!method.IsAbstract && !method.ContainsGenericParameters) RuntimeHelpers.PrepareMethod(method.MethodHandle);
            TerrainScan.Points(2_600_000, 1_200_000);
        });
    }

    /// <summary>The <see cref="ItemEventKind.ScanPulse"/> handler, on the scanner's own machine and on every peer it reaches.</summary>
    public static void OnPulse(ItemEvents node, ItemEvent e)
    {
        if (node.Ground is not { Origin: { } origin } ground || !e.Position.IsFinite()) return;
        for (int i = Live.Count - 1; i >= 0; i--)
        {
            var old = Live[i];
            if (old.Peer != e.Peer) continue;
            // a peer sending faster than the recharge is not obeyed (its own machine never does)
            if (!e.Local && old.Age < TerrainScan.Recharge * 0.5) return;
            old.Drop();
        }
        while (Live.Count >= MaxLive) Live[0].Drop();

        var (lvE, lvN) = origin.ToLv95(e.Position);
        var scan = new TerrainScanner { Name = "TerrainScan", Peer = e.Peer, _ground = ground, _e = lvE, _n = lvN, _born = GameClock.Now };
        node.AddChild(scan);
        scan.GlobalPosition = e.Position;
        scan.Start(origin);
        var (stream, pitch, db) = PulseBank.Pick(new Random(3292));
        node.Sound3D(e.Position, stream, pitch, db - 6f, unitSize: 12f, maxDistance: 200f);
    }

    private void Start(WorldOrigin origin)
    {
        var clock = Stopwatch.StartNew();
        Live.Add(this);
        // the ground's two directions here, kept as the node's own: a turning re-anchor turns them with it
        var centre = origin.ToWorld(_e, _n, 0);
        var east = (origin.ToWorld(_e + 100, _n, 0) - centre) with { Y = 0 };
        var north = (origin.ToWorld(_e, _n + 100, 0) - centre) with { Y = 0 };
        _east = east / 100f;
        _north = north / 100f;

        double lvE = _e, lvN = _n;
        _listed = Task.Run(() => TerrainScan.Points(lvE, lvN));
        Spent(clock);
        FirstMs = BuildMs;
    }

    private void Assemble(int count)
    {
        _placed = new (Vector3, ScanClass)[count];
        _marks = MarkMaterial();
        _multi = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseCustomData = true,
            Mesh = new PlaneMesh { Size = Vector2.One, Material = _marks },
            InstanceCount = count,
            VisibleInstanceCount = 0,
        };
        const float r = (float)TerrainScan.Radius + 5f;
        AddChild(new MultiMeshInstance3D
        {
            Multimesh = _multi,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            CustomAabb = new Aabb(new Vector3(-r, -600, -r), new Vector3(2 * r, 1200, 2 * r)),
        });
        _ringShader ??= GD.Load<Shader>(RingPath);
        _ring = new ShaderMaterial { Shader = _ringShader, RenderPriority = 19 };
        AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(2 * r, 300, 2 * r), Material = _ring },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
    }

    private static ShaderMaterial MarkMaterial() => new()
    {
        Shader = _markShader ??= GD.Load<Shader>(MarkPath),
        RenderPriority = 20,
    };

    public override void _Process(double delta)
    {
        double age = Age;
        if (age >= TerrainScan.MarkSeconds)
        {
            Drop();
            return;
        }
        if (!Built) Build();
        _marks?.SetShaderParameter(AgeParam, (float)age);
        _ring?.SetShaderParameter(AgeParam, (float)age);
    }

    private void Drop()
    {
        Live.Remove(this);
        QueueFree();
    }

    public override void _ExitTree() => Live.Remove(this);

    private void Spent(Stopwatch clock)
    {
        double ms = clock.Elapsed.TotalMilliseconds;
        BuildMs += ms;
        WorstMs = Math.Max(WorstMs, ms);
        Frames++;
    }

    private void Build()
    {
        if (!_listed.IsCompleted) return;
        var clock = Stopwatch.StartNew();
        if (_points == null)
        {
            _points = _listed.Result;
            // each point may get a second mark, on a deck over it
            Assemble(_points.Count * 2);
        }
        var frame = GlobalTransform;
        var back = frame.AffineInverse();
        _space = GetWorld3D().DirectSpaceState;
        _ray ??= new PhysicsRayQueryParameters3D { CollisionMask = 1, HitBackFaces = true };
        while (_next < _points.Count && clock.Elapsed.TotalMilliseconds < BudgetMs) Place(_points[_next++], frame, back);
        _multi.VisibleInstanceCount = Marks;
        Built = _next >= _points.Count;
        Spent(clock);
        if (Built)
            GD.Print(FormattableString.Invariant(
                $"[scan] peer {Peer}: {Marks} marks (easy {Counts[0]}, steep {Counts[1]}, too steep {Counts[2]}, water {Counts[3]}, crevasse {Counts[4]}) in {BuildMs:F1} ms over {Frames} frames, worst {WorstMs:F2} ms (first frame {FirstMs:F2})"));
    }

    private void Place(in ScanPoint point, in Transform3D frame, in Transform3D back)
    {
        var at = frame.Origin + frame.Basis * (_east * point.East + _north * point.North);
        if (!_ground.TryGetHeight(at, out float h)) return;

        // a crevasse only where one can open for this client: its setting, the glacier, a bridge not yet broken
        double e = _e + point.East, n = _n + point.North;
        bool crevasse = TogetherService.Instance is { } together && (point.Strip || Crevasses.At(e, n))
            && together.CrevasseCanOpen(GlobalPos.FromLv95(e, n, 0));
        if (point.Strip != crevasse) return;   // no strip here, or a lattice point the strip's own marks cover

        // the facet underfoot, and the slope over the walk's reach, as PlayerWalk.TooSteep reads it
        const float step = 0.25f;
        const float reach = Player.WalkRules.SteepReachM;
        if (!Height(at, step, 0, out float fx) || !Height(at, 0, step, out float fz)) return;
        if (!Height(at, reach, 0, out float east) || !Height(at, -reach, 0, out float west)
            || !Height(at, 0, reach, out float south) || !Height(at, 0, -reach, out float north)) return;
        var normal = new Vector3((h - fx) / step, 1f, (h - fz) / step).Normalized();
        double average = TerrainScan.NormalY(west, east, north, south, reach);
        float depth = _ground.TryGetWater(at, out float still, out _) ? still - h : 0f;

        // the deck first: a bridge's, which a player stands on or sees. The ground under it keeps its own mark below.
        if (!crevasse && Deck(at, depth > 0f ? still : h, out float deck, out var flat))
        {
            Add(point, new Vector3(at.X, deck, at.Z), flat, default, TerrainScan.Classify(flat.Y, flat.Y, 0f), back);
            Decks++;
        }

        var kind = crevasse ? ScanClass.Crevasse : TerrainScan.Classify(normal.Y, average, depth);
        float y = h;
        // in water the mark floats on the surface, which would hide one on the bed
        if (depth > 0f) { y = still; normal = Vector3.Up; }

        var strip = crevasse ? _east * Mathf.Cos(point.Angle) + _north * Mathf.Sin(point.Angle) : default;
        Add(point, new Vector3(at.X, y, at.Z), normal, strip, kind, back);
    }

    /// <summary>One mark on a surface: the shape's up (the triangle's tip) points uphill; a strip's lies along <paramref name="strip"/>.</summary>
    private void Add(in ScanPoint point, Vector3 surface, Vector3 up, Vector3 strip, ScanClass kind, in Transform3D back)
    {
        bool crevasse = kind == ScanClass.Crevasse;
        var along = strip;
        if (!crevasse)
        {
            var downhill = new Vector3(up.X, 0, up.Z);
            var into = downhill.LengthSquared() > 0.01f ? downhill.Normalized() : Vector3.Back;
            along = into.Cross(Vector3.Down);
        }
        along = (along - up * along.Dot(up)).Normalized();
        var side = along.Cross(up);
        float size = Mathf.Lerp(0.85f, 1.9f, point.Distance / (float)TerrainScan.Radius);
        var scale = crevasse ? new Vector3((float)TerrainScan.StripStep * 1.15f, 1, (float)Crevasses.Width)
            : new Vector3(size, 1, size);
        var basis = new Basis(along * scale.X, up, side * scale.Z);
        var position = surface + up * Lift;
        var local = back * new Transform3D(basis, position);
        _multi.SetInstanceTransform(Marks, local);
        _placed[Marks] = (local.Origin, kind);
        _multi.SetInstanceCustomData(Marks, new Color((float)kind, point.Distance, 0, 0));
        Marks++;
        Counts[(int)kind]++;
    }

    /// <summary>The top of a deck over <paramref name="floor"/>: a ground or road body's face, not a wall's or a pole's cap.</summary>
    private bool Deck(Vector3 at, float floor, out float y, out Vector3 normal)
    {
        if (!Ray(at, floor, out y, out normal)) return false;
        return normal.Y >= DeckNormalY && Ray(at + new Vector3(DeckProbe, 0, 0), floor, out float east, out _) && Mathf.Abs(east - y) < 0.4f
            && Ray(at + new Vector3(0, 0, DeckProbe), floor, out float south, out _) && Mathf.Abs(south - y) < 0.4f;
    }

    private static readonly StringName ColliderKey = "collider", PositionKey = "position", NormalKey = "normal", RidKey = "rid";

    private bool Ray(Vector3 at, float floor, out float y, out Vector3 normal)
    {
        y = 0f;
        normal = Vector3.Up;
        _ray!.From = at with { Y = Mathf.Max(floor, GlobalPosition.Y) + DeckReach };
        _ray.To = at with { Y = floor + DeckMin };
        _ray.Exclude = [];
        // through what is not ground: a building's roof, a car or a player standing on the deck
        for (int tries = 0; tries < 3; tries++)
        {
            using var hit = _space!.IntersectRay(_ray);
            if (hit.Count == 0) return false;
            if (hit[ColliderKey].AsGodotObject() is StaticBody3D body && body.Name != ChunkNodeBuildings && body.Name != LeafBuildings)
            {
                y = hit[PositionKey].AsVector3().Y;
                normal = hit[NormalKey].AsVector3();
                if (normal.Y < 0f) normal = -normal;
                return true;
            }
            var excluded = _ray.Exclude;
            excluded.Add(hit[RidKey].AsRid());
            _ray.Exclude = excluded;
        }
        return false;
    }

    private static readonly StringName ChunkNodeBuildings = "BuildingBody", LeafBuildings = "Buildings";

    /// <summary>Mark <paramref name="i"/>'s place in the world and its class (checks).</summary>
    public (Vector3 At, ScanClass Kind) Mark(int i) => (GlobalTransform * _placed[i].At, _placed[i].Kind);

    private bool Height(Vector3 at, float dx, float dz, out float height) =>
        _ground.TryGetHeight(at + new Vector3(dx, 0, dz), out height);

    /// <summary>The five marks side by side, for the model viewer.</summary>
    [Showcase("Items", "Terrain scan marks")]
    private static Node3D ShowcaseMarks()
    {
        var multi = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseCustomData = true,
            InstanceCount = 5,
        };
        var material = MarkMaterial();
        material.SetShaderParameter(AgeParam, 2f);
        multi.Mesh = new PlaneMesh { Size = Vector2.One, Material = material };
        for (int i = 0; i < 5; i++)
        {
            multi.SetInstanceTransform(i, new Transform3D(Basis.Identity, new Vector3((i - 2) * 1.2f, 0.05f, 0)));
            multi.SetInstanceCustomData(i, new Color(i, 0, 0, 0));
        }
        return new MultiMeshInstance3D { Multimesh = multi };
    }
}
