using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Core;
using UnitSport.Interiors;

namespace UnitSport.Airports.Passenger;

/// <summary>What lights green at a passport booth or an e-gate as it has read a passport (#3296): the glass one lays it on, and a lamp higher up.</summary>
public static class BorderLamp
{
    public const double Seconds = 2.2;
    private const string NodeName = "BorderLamp";
    // (over the reader's blue glass, and on the booth's roof edge or the gate's post)
    private static readonly BoxMesh BoothGlass = new() { Size = new Vector3(0.10f, 0.02f, 0.19f) }, GateGlass = new() { Size = new Vector3(0.15f, 0.02f, 0.31f) },
        BoothTop = new() { Size = new Vector3(0.05f, 0.09f, 0.6f) }, GateTop = new() { Size = new Vector3(0.11f, 0.12f, 0.11f) };
    private static StandardMaterial3D? _green;

    /// <summary>Whether a lamp is green now: for the checks.</summary>
    public static bool Lit(TerminalBuilding building) => building.GetNodeOrNull(NodeName) != null;

    public static void Light(TerminalBuilding building, TerminalAnchor booth, Vector3 at)
    {
        var lamp = Make(booth.Kind, booth.W, booth.D);
        lamp.Name = NodeName;
        lamp.Transform = new Transform3D(new Basis(new Vector3(booth.Frame.AxisX.X, 0, booth.Frame.AxisX.Y), Vector3.Up, new Vector3(booth.Frame.AxisZ.X, 0, booth.Frame.AxisZ.Y)), at);
        building.AddChild(lamp, forceReadableName: true);
        building.GetTree().CreateTimer(Seconds).Timeout += () => { if (GodotObject.IsInstanceValid(lamp)) lamp.QueueFree(); };
    }

    /// <summary>In the frame of its booth or gate (<see cref="InteriorMeshBuilder"/> builds those).</summary>
    private static Node3D Make(AnchorKind kind, float w, float d)
    {
        _green ??= new StandardMaterial3D { AlbedoColor = new Color(0.15f, 0.92f, 0.32f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        var node = new Node3D();
        void Box(Mesh mesh, float x, float y, float z) => node.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = _green, Position = new Vector3(x, y, z), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        float side = w / 2, b = side - 2 * TerminalFootprint.ArchHalf;
        if (kind == AnchorKind.EGate)
        {
            Box(GateGlass, -side + 0.10f, 1.078f, -d / 2 + 0.30f);
            Box(GateTop, side - 0.10f, 2.0f, 0.59f);
        }
        else
        {
            Box(BoothGlass, b + 0.045f, 1.058f, -0.25f);
            Box(BoothTop, b + 0.04f, 2.325f, 0);
        }
        return node;
    }

    [Showcase("Airport")]
    private static IEnumerable<(string Name, Func<Node3D> Make)> Lamps()
    {
        yield return ("Passport booth's green light", () => Make(AnchorKind.PassportBooth, 2.4f, 1.8f));
        yield return ("E-gate's green light", () => Make(AnchorKind.EGate, 1.6f, 1.8f));
    }
}
