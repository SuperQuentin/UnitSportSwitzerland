using System.Diagnostics;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;

namespace UnitSport.ShootingRange;

/// <summary>What one built end of a range was (<see cref="RangePlacement.Placed"/>): for the logs and <c>--rangecheck</c>.</summary>
public sealed record RangePlaced(string Row, bool TargetEnd, GroundTile Tile, double Ms, int Triangles, double MaxHeightDiffM, int LanesOnTable, ulong Frame);

/// <summary>
/// Hangs the real shooting ranges (<see cref="ShootingRanges"/>) on their tiles (#2407, stage 2). Client only, as <see cref="Interiors.VenueTerraces"/>: on
/// <see cref="IWorldGround.TileFurnished"/> it finds the rows near the tile and builds the end of each whose middle lies on this tile
/// (<see cref="IWorldGround.TileAt"/>: the target end on the tile of the targets' middle, the firing end on the tile of the firing line's middle), so a range
/// across two tiles (up to 420 m) is built once, each end by its own tile, never twice. The ends are parented to the tile's node and go with it
/// (<see cref="IWorldGround.TileUnfurnished"/>). Works through the world's ground only (flat tiles and earth leaves alike): positions come from the rows' Earth
/// positions (<see cref="RangeLayout.ToEcef"/>), heights from <see cref="IWorldGround.TryGetHeight"/> with the table's as the fallback where a tile is not
/// loaded yet. Solid parts have collision on the clients; the server has none (stage 3).
/// A furnished tile only queues its ends: <see cref="_Process"/> builds <b>one end a frame</b> (0.6-3 ms an end, the first of a session 4-13 ms), so a tile with
/// a facility of three ranges never takes a frame whole.
/// </summary>
public partial class RangePlacement : Node
{
    private const string NodeName = "RangeScenery";

    /// <summary>Where rows come from: the real list, or a check's own.</summary>
    public static Func<EcefPos, double, IReadOnlyList<ShootingRangeRecord>> Source { get; set; } = (p, r) => ShootingRanges.Near(p, r);

    /// <summary><c>--rangelog</c>: every end built, how long it took and how far the world's ground lay from the table's.</summary>
    private static readonly bool Log = CmdArgs.Has("--rangelog");

    /// <summary>A lane's face as it stands: the built target end's node (the range frame) and the face's middle in it, one ring's width and the black's radius, m.</summary>
    public readonly record struct Face(Node3D Root, Vector3 Local, double RingM, double BlackM, TargetType Type)
    {
        public Transform3D Frame => Root.GlobalTransform;
        public Vector3 Centre => Root.GlobalTransform * Local;
    }

    private static readonly Dictionary<string, (Node3D Root, RangeLayout Layout, float[] FaceY)> Standing = new();

    /// <summary>The face of a lane of a row, where its target end stands; null while its tile is not here.</summary>
    public static Face? FaceOf(string row, int lane)
    {
        if (!Standing.TryGetValue(row, out var s)) return null;
        if (!IsInstanceValid(s.Root) || !s.Root.IsInsideTree())
        {
            Standing.Remove(row);
            return null;
        }
        return lane < 1 || lane > s.FaceY.Length || !s.Layout.Lanes[lane - 1].HasTarget ? null
            : new Face(s.Root, new Vector3((float)s.Layout.Lanes[lane - 1].Target.X, s.FaceY[lane - 1], 0), RangeAim.Ring(s.Layout.Face), s.Layout.Face.BlackRadius, s.Layout.Type);
    }

    /// <summary>Every end built since the start (the checks read it).</summary>
    public static List<RangePlaced> Placed { get; } = new();

    private readonly IWorldGround _ground;
    private ShaderMaterial _material = null!;
    private readonly Dictionary<string, RangeLayout> _layouts = new();

    /// <summary>One end to build on a later frame: the tile's node and the layout (its world transform is taken then: the floating origin may have moved).</summary>
    private sealed record Job(GroundTile Tile, ChunkNode Node, RangeLayout Layout, bool TargetEnd);

    private readonly Queue<Job> _jobs = new();

    /// <summary>How many ends wait to be built (the checks wait for it to empty).</summary>
    public int Pending => _jobs.Count;

    public RangePlacement(IWorldGround ground)
    {
        Name = NodeName + "s";
        _ground = ground;
    }

    public RangePlacement() : this(null!) { }

    public override void _Ready()
    {
        RangeFixture.Use();
        _material = RangeScenery.NewMaterial();
        GameSettings.Changed += ApplyFog;
        if (_ground == null) return;
        _ground.TileFurnished += OnFurnished;
        _ground.TileUnfurnished += OnUnfurnished;
    }

    public override void _ExitTree()
    {
        GameSettings.Changed -= ApplyFog;
        if (_ground == null) return;
        _ground.TileFurnished -= OnFurnished;
        _ground.TileUnfurnished -= OnUnfurnished;
    }

    private void ApplyFog() => FogUniforms.Apply(_material);

    private void OnUnfurnished(GroundTile tile, ChunkNode node)
    {
        node.GetNodeOrNull(NodeName)?.QueueFree();
        DropJobs(node);
    }

    private void DropJobs(ChunkNode node)
    {
        if (_jobs.Count == 0) return;
        var keep = _jobs.Where(j => j.Node != node).ToList();
        _jobs.Clear();
        foreach (var j in keep) _jobs.Enqueue(j);
    }

    private void OnFurnished(GroundTile tile, ChunkNode node, Interiors.DoorSpot[] doors)
    {
        node.GetNodeOrNull(NodeName)?.QueueFree();
        DropJobs(node);
        var origin = _ground.Origin;
        if (origin == null || _ground.GroundAt(tile) is not { } mesh) return;
        var rows = Candidates(origin, mesh);
        foreach (var row in rows)
        {
            if (!_layouts.TryGetValue(row.Id, out var layout)) _layouts[row.Id] = layout = RangeLayout.Of(row);
            if (Owns(origin, tile, layout.ToEcef(new RangePoint(0, 0, 0))))
                _jobs.Enqueue(new Job(tile, node, layout, TargetEnd: true));
            if (layout.HasPads && layout.FiringLine is { } f && Owns(origin, tile, layout.ToEcef(new RangePoint(0, 0, (f.A.Z + f.B.Z) / 2))))
                _jobs.Enqueue(new Job(tile, node, layout, TargetEnd: false));
        }
    }

    /// <summary>One end a frame: the next job whose tile is still standing.</summary>
    public override void _Process(double delta)
    {
        while (_jobs.Count > 0)
        {
            var job = _jobs.Dequeue();
            if (!IsInstanceValid(job.Node) || !job.Node.IsInsideTree()) continue;
            if (_ground.Origin is not { } origin) continue;
            var holder = job.Node.GetNodeOrNull<Node3D>(NodeName);
            bool fresh = holder == null;
            holder ??= new Node3D { Name = NodeName };
            Place(holder, job.Node, job.Tile, job.Layout, Transform(origin, job.Layout), job.TargetEnd);
            if (fresh) job.Node.AddChild(holder);
            return;
        }
    }

    /// <summary>The rows within reach of the tile: its mesh's footprint probed every 400 m (a probe sees 500 m, so nothing falls between).</summary>
    private IReadOnlyList<ShootingRangeRecord> Candidates(WorldOrigin origin, MeshInstance3D mesh)
    {
        var box = mesh.GlobalTransform * mesh.GetAabb();
        int nx = Math.Max(1, (int)Math.Ceiling(box.Size.X / 400f)), nz = Math.Max(1, (int)Math.Ceiling(box.Size.Z / 400f));
        var found = new Dictionary<string, ShootingRangeRecord>();
        for (int i = 0; i <= nx; i++)
            for (int j = 0; j <= nz; j++)
            {
                var p = new Vector3(box.Position.X + box.Size.X * i / nx, box.Position.Y + box.Size.Y / 2, box.Position.Z + box.Size.Z * j / nz);
                foreach (var r in Source(origin.ToEcef(p), ShootingRanges.MaxRadius)) found[r.Id] = r;
            }
        return found.Values.OrderBy(r => r.Id, StringComparer.Ordinal).ToList();
    }

    private bool Owns(WorldOrigin origin, GroundTile tile, EcefPos at) => _ground.TileAt(origin.Frame.FromEcef(at)) == tile;

    /// <summary>The range frame in world space: X along the line to the shooters' right, Z toward them, Y up.</summary>
    private static Transform3D Transform(WorldOrigin origin, RangeLayout l)
    {
        var o = origin.Frame.FromEcef(l.ToEcef(new RangePoint(0, 0, 0)));
        var x = (origin.Frame.FromEcef(l.ToEcef(new RangePoint(1, 0, 0))) - o).Normalized();
        var up = origin.UpAt(o);
        var z = x.Cross(up).Normalized();
        return new Transform3D(new Basis(x, z.Cross(x), z), o);
    }

    private void Place(Node3D holder, ChunkNode node, GroundTile tile, RangeLayout l, Transform3D world, bool targetEnd)
    {
        var sw = Stopwatch.StartNew();
        var inverse = world.AffineInverse();
        double worst = 0;
        int onTable = 0;
        double Ground(double x, double z)
        {
            double table = l.TableGround(x, z);
            var w = world * new Vector3((float)x, 0, (float)z);
            if (!_ground.TryGetHeight(w, out float h))
            {
                onTable++;
                return table;
            }
            double y = (inverse * new Vector3(w.X, h, w.Z)).Y;
            worst = Math.Max(worst, Math.Abs(y - table));
            return y;
        }
        var built = targetEnd ? RangeScenery.Targets(l, Ground, _material) : RangeScenery.Firing(l, Ground, _material);
        built.Root.Name = $"{l.Row.Id}{(targetEnd ? "-targets" : "-firing")}";
        built.Root.Transform = node.GlobalTransform.AffineInverse() * world;
        holder.AddChild(built.Root);
        if (targetEnd) Standing[l.Row.Id] = (built.Root, l, l.Lanes.Select(x => (float)(Ground(x.Target.X, 0) + l.TargetLiftM + x.FaceHeight)).ToArray());
        double ms = sw.Elapsed.TotalMilliseconds;
        Placed.Add(new RangePlaced(l.Row.Id, targetEnd, tile, ms, built.Triangles, worst, onTable, Engine.GetProcessFrames()));
        if (Log)
            GD.Print($"[range] {l.Row.Id} {l.Row.DistanceM} m {(targetEnd ? "targets" : "firing")} on {tile}: {l.Lanes.Count} lanes ({l.Lanes.Count(x => x.Firing != null)} with a pad, {l.Rule}), {built.Triangles} triangles, {ms:F2} ms, "
                + $"ground off the table by up to {worst:F1} m, {onTable} queries on the table, {(l.BothSides ? "both sides" : l.Inferred ? "facing inferred" : "facing from the firing line")}");
    }
}
