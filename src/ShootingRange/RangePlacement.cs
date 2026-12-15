using System.Diagnostics;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;

namespace UnitSport.ShootingRange;

/// <summary>What one built end of a range was (<see cref="RangePlacement.Placed"/>): for the logs and <c>--rangecheck</c>.</summary>
public sealed record RangePlaced(string Row, bool TargetEnd, GroundTile Tile, double Ms, int Triangles, double MaxHeightDiffM, int LanesOnTable);

/// <summary>
/// Hangs the real shooting ranges (<see cref="ShootingRanges"/>) on their tiles (#2407, stage 2). Client only, as <see cref="Interiors.VenueTerraces"/>: on
/// <see cref="IWorldGround.TileFurnished"/> it finds the rows near the tile and builds the end of each whose middle lies on this tile
/// (<see cref="IWorldGround.TileAt"/>: the target end on the tile of the targets' middle, the firing end on the tile of the firing line's middle), so a range
/// across two tiles (up to 420 m) is built once, each end by its own tile, never twice. The ends are parented to the tile's node and go with it
/// (<see cref="IWorldGround.TileUnfurnished"/>). Works through the world's ground only (flat tiles and earth leaves alike): positions come from the rows' Earth
/// positions (<see cref="RangeLayout.ToEcef"/>), heights from <see cref="IWorldGround.TryGetHeight"/> with the table's as the fallback where a tile is not
/// loaded yet. Solid parts have collision on the clients; the server has none (stage 3).
/// </summary>
public partial class RangePlacement : Node
{
    private const string NodeName = "RangeScenery";

    /// <summary>Where rows come from: the real list, or a check's own.</summary>
    public static Func<EcefPos, double, IReadOnlyList<ShootingRangeRecord>> Source { get; set; } = (p, r) => ShootingRanges.Near(p, r);

    /// <summary><c>--rangelog</c>: every end built, how long it took and how far the world's ground lay from the table's.</summary>
    private static readonly bool Log = CmdArgs.Has("--rangelog");

    /// <summary>Every end built since the start (the checks read it).</summary>
    public static List<RangePlaced> Placed { get; } = new();

    private readonly IWorldGround _ground;
    private ShaderMaterial _material = null!;
    private readonly Dictionary<string, RangeLayout> _layouts = new();

    public RangePlacement(IWorldGround ground)
    {
        Name = NodeName + "s";
        _ground = ground;
    }

    public RangePlacement() : this(null!) { }

    public override void _Ready()
    {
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

    private static void OnUnfurnished(GroundTile tile, ChunkNode node) => node.GetNodeOrNull(NodeName)?.QueueFree();

    private void OnFurnished(GroundTile tile, ChunkNode node, Interiors.DoorSpot[] doors)
    {
        node.GetNodeOrNull(NodeName)?.QueueFree();
        var origin = _ground.Origin;
        if (origin == null || _ground.GroundAt(tile) is not { } mesh) return;
        var rows = Candidates(origin, mesh);
        if (rows.Count == 0) return;
        Node3D? holder = null;
        foreach (var row in rows)
        {
            if (!_layouts.TryGetValue(row.Id, out var layout)) _layouts[row.Id] = layout = RangeLayout.Of(row);
            var t = Transform(origin, layout);
            if (Owns(origin, tile, layout.ToEcef(new RangePoint(0, 0, 0))))
                Place(ref holder, node, tile, layout, t, targetEnd: true);
            if (layout.FiringLine is { } f && Owns(origin, tile, layout.ToEcef(new RangePoint(0, 0, (f.A.Z + f.B.Z) / 2))))
                Place(ref holder, node, tile, layout, t, targetEnd: false);
        }
        if (holder != null) node.AddChild(holder);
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

    private void Place(ref Node3D? holder, ChunkNode node, GroundTile tile, RangeLayout l, Transform3D world, bool targetEnd)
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
        holder ??= new Node3D { Name = NodeName };
        holder.AddChild(built.Root);
        double ms = sw.Elapsed.TotalMilliseconds;
        Placed.Add(new RangePlaced(l.Row.Id, targetEnd, tile, ms, built.Triangles, worst, onTable));
        if (Log)
            GD.Print($"[range] {l.Row.Id} {l.Row.DistanceM} m {(targetEnd ? "targets" : "firing")} on {tile}: {l.Lanes.Count} lanes, {built.Triangles} triangles, {ms:F2} ms, "
                + $"ground off the table by up to {worst:F1} m, {onTable} queries on the table, {(l.BothSides ? "both sides" : l.Inferred ? "facing inferred" : "facing from the firing line")}");
    }
}
