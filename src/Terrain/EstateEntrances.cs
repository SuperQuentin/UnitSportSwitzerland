using Godot;
using UnitSport.Core;
using UnitSport.Interiors;

namespace UnitSport.Terrain;

/// <summary>
/// Client only: the dressing at the doors of estate blocks (#3145, <see cref="EstateEntrance"/>): bells, letterboxes and the metal
/// round the glass, one instance a door on the shape's shared mesh, on every tile or leaf as it is furnished. Drawn near the player
/// only, faded in over the last metres; the door, its glass, the panel and the canopy are the building's own mesh and always there.
/// No collision and no part in the door: what a player, a bot or the server opens is the same door as anywhere.
/// </summary>
public partial class EstateEntrances : Node
{
    private const string NodeName = "EstateEntrances";

    /// <summary>How far the dressing is drawn, and the stretch before that it fades over, m.</summary>
    public const float RangeM = 90f, FadeM = 20f;

    /// <summary><c>--no-entrance-dress</c>: the doors without it, for the frame cost and before/after shots.</summary>
    public static bool Off { get; set; } = System.Environment.GetCommandLineArgs().Contains("--no-entrance-dress");

    private readonly IWorldGround _ground;

    public EstateEntrances(IWorldGround ground)
    {
        Name = NodeName;
        _ground = ground;
    }

    public EstateEntrances() : this(null!) { }

    public override void _Ready()
    {
        if (_ground == null || Off) return;
        _ground.TileFurnished += OnFurnished;
        _ground.TileUnfurnished += OnUnfurnished;
    }

    public override void _ExitTree()
    {
        if (_ground == null || Off) return;
        _ground.TileFurnished -= OnFurnished;
        _ground.TileUnfurnished -= OnUnfurnished;
    }

    private void OnUnfurnished(GroundTile tile, ChunkNode node) => Clear(node);

    private void OnFurnished(GroundTile tile, ChunkNode node, DoorSpot[] doors)
    {
        Clear(node);
        if (Build(doors) is { } root) node.AddChild(root);
    }

    // out of the tree at once: a second furnishing in the same frame must find the name free
    private static void Clear(ChunkNode node)
    {
        if (node.GetNodeOrNull(NodeName) is not { } old) return;
        node.RemoveChild(old);
        old.QueueFree();
    }

    /// <summary>Whether a door wears the dressing: an estate stairwell's, not one a shop or a venue has its front on.</summary>
    public static bool Has(DoorSpot d) => d.Entrance != null && d.Width > 0 && !d.Unit && d.Span <= 0 && d.Venue <= 0;

    /// <summary>The dressing of a tile's doors in the tile's frame, or null when none has any.</summary>
    public static Node3D? Build(DoorSpot[] doors)
    {
        Node3D? root = null;
        foreach (var d in doors)
        {
            if (!Has(d)) continue;
            root ??= new Node3D { Name = NodeName };
            var z = new Vector3(d.Outward.X, 0f, d.Outward.Z).Normalized();
            var node = EstateEntrance.Node(d.Entrance!.Value);
            node.Name = $"Entrance_{d.Index}_{d.Slot}";
            node.Transform = new Transform3D(new Basis(Vector3.Up.Cross(z), Vector3.Up, z), d.Position);
            node.VisibilityRangeEnd = RangeM;
            node.VisibilityRangeEndMargin = FadeM;
            node.VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Self;
            node.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            root.AddChild(node);
        }
        return root == null ? null : Styles.ZoomRanges.TrackTree(root);
    }
}
