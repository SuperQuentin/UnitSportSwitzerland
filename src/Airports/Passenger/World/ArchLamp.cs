using Godot;
using UnitSport.Airports.Terminal;

namespace UnitSport.Airports.Passenger;

/// <summary>The light on security's arch while it beeps (#2935): red over the green the furniture has there, on both its sides.</summary>
public static class ArchLamp
{
    /// <summary>As long as the alarm sounds, and a moment more to look up, seconds.</summary>
    public const double Seconds = 2.5;
    private const string NodeName = "ArchLamp";

    private static readonly BoxMesh Lamp = new() { Size = new Vector3(0.26f, 0.14f, 0.668f) };
    private static StandardMaterial3D? _red;

    /// <summary>Whether a lamp is red now: for the checks.</summary>
    public static bool Lit(TerminalBuilding building) => building.GetNodeOrNull(NodeName) != null;

    public static void Light(TerminalBuilding building, TerminalAnchor lane, Vector3 at)
    {
        _red ??= new StandardMaterial3D { AlbedoColor = new Color(0.95f, 0.12f, 0.08f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        var across = new Vector3(lane.Frame.AxisX.X, 0, lane.Frame.AxisX.Y);
        var ahead = new Vector3(lane.Frame.AxisZ.X, 0, lane.Frame.AxisZ.Y);
        var lamp = new MeshInstance3D
        {
            Name = NodeName, Mesh = Lamp, MaterialOverride = _red, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Transform = new Transform3D(new Basis(across, Vector3.Up, ahead), at + across * TerminalFootprint.ArchX(lane) + Vector3.Up * 2.26f),
        };
        building.AddChild(lamp, forceReadableName: true);
        building.GetTree().CreateTimer(Seconds).Timeout += () => { if (GodotObject.IsInstanceValid(lamp)) lamp.QueueFree(); };
    }
}
