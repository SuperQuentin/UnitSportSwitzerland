using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.World.Energy;

namespace UnitSport.Trailer;

/// <summary>
/// What moves on the table of episode 1 (#3123, docs/trailer/workshop.md): the sun cubes (one is a tenth of a day's solar), a
/// coin, the red cross of a power cut, the drum of the washing machine and a small sun. Built once, moved by their nodes.
/// </summary>
public static class SolarProps
{
    /// <summary>A sun cube's edge, m.</summary>
    public const float CubeSize = 0.085f;

    private static readonly Color Gold = new("e8b422"), GoldDeep = new("b9860f"), Alarm = new("e0301e"), White = new("f4f1ea");
    private static StandardMaterial3D? _flat;

    /// <summary>Vertex colours, unlit: the cubes and coins glow in a night or a blackout.</summary>
    private static StandardMaterial3D Flat => _flat ??= new() { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true };

    private static MeshInstance3D Part(MeshScratch s) => new() { Mesh = s.BuildMeshSpace(), MaterialOverride = Flat };

    private static ArrayMesh? _amber, _green, _gone;

    /// <summary>The three looks of a sun cube: still solar, stored in the battery, gone to the grid.</summary>
    public static ArrayMesh Amber => _amber ??= CubeMesh(EnergyFlow.Amber);
    public static ArrayMesh Green => _green ??= CubeMesh(EnergyFlow.Green);
    public static ArrayMesh Gone => _gone ??= CubeMesh(new Color("46545e"));

    private static ArrayMesh CubeMesh(Color colour)
    {
        var s = new MeshScratch();
        const float e = CubeSize, face = 0.056f, proud = 0.009f;
        s.Box(Vector3.Zero, new Vector3(e, e, e), colour.Darkened(0.16f));
        s.Box(new Vector3(0, 0, e * 0.5f), new Vector3(face, face, 2 * proud), colour.Lightened(0.35f));
        s.Box(new Vector3(0, e * 0.5f, 0), new Vector3(face, 2 * proud, face), colour.Lightened(0.55f));
        return s.BuildMeshSpace();
    }

    public static MeshInstance3D Cube() => new() { Mesh = Amber, MaterialOverride = Flat };

    [Showcase("Energy", "Sun cube")]
    private static Node3D CubeShowcase() => Cube();

    [Showcase("Energy", "Coin")]
    public static Node3D Coin()
    {
        var s = new MeshScratch();
        s.Tube(new Vector3(0, 0, -0.009f), new Vector3(0, 0, 0.009f), 0.045f, Gold, 20);
        s.Tube(new Vector3(0, 0, -0.018f), new Vector3(0, 0, 0.018f), 0.025f, GoldDeep, 20);
        return Part(s);
    }

    [Showcase("Energy", "Power cut cross")]
    public static Node3D Cross()
    {
        var s = new MeshScratch();
        s.Box(Vector3.Zero, new Vector3(0.26f, 0.055f, 0.03f), Alarm, new Basis(Vector3.Back, Mathf.Pi / 4));
        s.Box(Vector3.Zero, new Vector3(0.26f, 0.055f, 0.05f), Alarm, new Basis(Vector3.Back, -Mathf.Pi / 4));
        return Part(s);
    }

    /// <summary>The window of a washing machine with its laundry, to turn about Z in front of the porthole.</summary>
    [Showcase("Energy", "Washing drum")]
    public static Node3D Drum()
    {
        var s = new MeshScratch();
        s.Tube(new Vector3(0, 0, -0.009f), new Vector3(0, 0, 0), 0.125f, new Color("3f6f96"), 28);
        // apart from each other, and well in front of the glass
        (Vector3 At, Color Colour)[] laundry = [(new(0.062f, 0.035f, 0), Alarm), (new(-0.062f, 0.035f, 0), White), (new(0, -0.07f, 0), Gold)];
        for (int i = 0; i < laundry.Length; i++)
            s.Box(laundry[i].At + new Vector3(0, 0, 0.02f), new Vector3(0.06f, 0.045f, 0.018f), laundry[i].Colour, new Basis(Vector3.Back, i * 0.9f));
        return Part(s);
    }

    [Showcase("Energy", "Little sun")]
    public static Node3D Sun()
    {
        var root = new Node3D { Name = "Sun" };
        root.AddChild(new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = 0.08f, Height = 0.16f, RadialSegments = 20, Rings = 10 },
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color("ffd23a") },
        });
        var s = new MeshScratch();
        for (int i = 0; i < 8; i++)
        {
            var basis = new Basis(Vector3.Back, i * Mathf.Tau / 8);
            s.Box(basis * new Vector3(0.135f, 0, 0), new Vector3(0.065f, 0.024f, 0.018f), EnergyFlow.Amber, basis);
        }
        root.AddChild(Part(s));
        return root;
    }
}
