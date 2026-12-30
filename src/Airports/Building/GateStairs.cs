using Godot;
using UnitSport.Airports.Bridges;
using UnitSport.Interiors;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// The covered stairs from a gate over the apron down to it (#3177), where no jet bridge reaches the aircraft: the fixed corridor of a bridge
/// with its steps, open at its foot. A child of its terminal in the plan's frame; it never moves. Where it goes: <see cref="BridgeRule.Stairs"/>.
/// </summary>
public partial class GateStairs : Node3D
{
    private const float InsideM = 160;

    public static GateStairs Create(BridgePlan plan, Material? look, bool solidOnly)
    {
        var s = new GateStairs { Name = $"GateStairs{plan.Stand}" };
        var body = new StaticBody3D { Name = "Body" };
        foreach (var b in BridgeSolids.Link(plan)) body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = b.Size }, Transform = b.At });
        s.AddChild(body);
        if (solidOnly) return s;
        var mesh = InteriorMeshBuilder.BridgeLink(plan);
        s.AddChild(OutsideLook.Wear(new MeshInstance3D { Name = "Outside", Mesh = InteriorNode.BuildMesh(mesh.Outside, Avatar.HumanMeshBuilder.Material()), VisibilityRangeEnd = JetBridge.SeenM }));
        s.AddChild(new MeshInstance3D { Name = "Inside", Mesh = InteriorNode.BuildMesh(mesh.Inside, look!), MaterialOverride = look, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = InsideM });
        if (mesh.Glass.Vertices.Length > 0)
            s.AddChild(new MeshInstance3D { Name = "Glass", Mesh = InteriorNode.BuildMesh(mesh.Glass, InteriorMeshBuilder.TerminalGlass()), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = InsideM * 2 });
        Styles.ZoomRanges.TrackTree(s);
        return s;
    }

    internal static Node3D Shown()
    {
        var plan = new BridgePlan
        {
            Stand = "1", Gate = 0, Door = 0, DoorAt = default, DoorOut = new Vector2(0, 1), DoorY = 4.4f, Turn = 1, Off = BridgeSize.Walk + 0.5f, Run = 4.4f / BridgeSize.Steps, Level = 0,
            Rotunda = default, RotundaY = 0, Ground = 0, Tunnels = 0, Tunnel = 0, Parked = default, Usual = default,
        };
        return Create(plan, TerminalBuilding.EvenLook(), solidOnly: false);
    }
}
