using Godot;
using UnitSport.Interiors;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// One lift of a terminal (#2579): its cabin and the doors of both landings, where <see cref="TerminalMotion.Lift"/> has
/// them now. Bodies moved as nodes: the cabin's floor carries who stands on it, shut doors stop people.
/// </summary>
public partial class TerminalLift : Node3D
{
    private sealed record Door(AnimatableBody3D Left, AnimatableBody3D Right, CollisionShape3D LeftShape, CollisionShape3D RightShape);

    private float _rise;
    private int _index;
    private AnimatableBody3D _cabin = null!;
    private readonly Door[] _doors = new Door[3];   // the cabin's, the lower landing's, the upper one's
    private bool _placed;
    private TerminalMachineVoice? _voice;

    /// <summary>Its floor over the lower landing, and how far its doors are open.</summary>
    public float Y { get; private set; }
    public float Open { get; private set; }

    public static TerminalLift Create(TerminalShape shape, TerminalLink link, int index, bool solidOnly, Material? look)
    {
        var node = new TerminalLift { Name = $"Lift{index}", _rise = link.Rise, _index = index };
        node.Transform = new Transform3D(new Basis(Vector3.Up, link.Frame.Yaw), new Vector3(link.Frame.Origin.X, shape.Y(link.LowerLevel), link.Frame.Origin.Y));
        var (cabin, glass, leaf) = InteriorMeshBuilder.TerminalLift(link.Width, link.Run);
        AnimatableBody3D Body(string name, InteriorMeshBuilder.MeshData data, bool mirror, out CollisionShape3D shape3)
        {
            var body = new AnimatableBody3D { Name = name, SyncToPhysics = false };
            var faces = mirror ? data.Collision.Select(v => v * new Vector3(-1, 1, 1)).ToArray() : data.Collision;
            shape3 = new CollisionShape3D { Shape = new ConcavePolygonShape3D { Data = faces, BackfaceCollision = true } };
            body.AddChild(shape3);
            if (!solidOnly) body.AddChild(new MeshInstance3D { Mesh = InteriorNode.BuildMesh(data, look!), MaterialOverride = look, Scale = new Vector3(mirror ? -1 : 1, 1, 1) });
            return body;
        }
        node._cabin = Body("Cabin", cabin, false, out _);
        if (!solidOnly) node._cabin.AddChild(new MeshInstance3D { Name = "Glass", Mesh = InteriorNode.BuildMesh(glass, InteriorMeshBuilder.TerminalGlass()) });
        node.AddChild(node._cabin);
        for (int i = 0; i < 3; i++)
        {
            var right = Body($"Door{i}R", leaf, false, out var rs);
            var left = Body($"Door{i}L", leaf, true, out var ls);
            node.AddChild(right);
            node.AddChild(left);
            node._doors[i] = new Door(left, right, ls, rs);
        }
        if (!solidOnly) node._cabin.AddChild(node._voice = TerminalMachineVoice.Create(false, new Vector3(0, 2, 0)));
        return node;
    }

    public override void _PhysicsProcess(double delta)
    {
        (float y, float open) = TerminalMotion.Lift(Net.ClockSync.SimNow, _rise, _index);
        // (it goes up along a smooth curve: fastest half way)
        float way = _rise > 0 ? y / _rise : 0;
        _voice?.Now(open, open > 0 ? 0 : 2 * MathF.Sqrt(Math.Max(0, way * (1 - way))), false);
        if (_placed && y == Y && open == Open) return;
        _placed = true;
        (Y, Open) = (y, open);
        _cabin.Position = new Vector3(0, y, 0);
        bool above = y > _rise / 2;
        Slide(_doors[0], open, y, 0.24f);
        Slide(_doors[1], above ? 0 : open, 0, 0.04f);
        Slide(_doors[2], above ? open : 0, _rise, 0.04f);
    }

    private static void Slide(Door d, float open, float y, float z)
    {
        float x = open * (InteriorMeshBuilder.LiftDoor - 0.04f);
        d.Right.Position = new Vector3(x, y, z);
        d.Left.Position = new Vector3(-x, y, z);
        // a leaf still moving pushes nobody: it stops people once shut
        bool off = open > 0.02f;
        if (d.LeftShape.Disabled == off) return;
        d.LeftShape.SetDeferred(CollisionShape3D.PropertyName.Disabled, off);
        d.RightShape.SetDeferred(CollisionShape3D.PropertyName.Disabled, off);
    }
}
