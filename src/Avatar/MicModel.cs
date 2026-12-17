using Godot;

namespace UnitSport.Avatar;

/// <summary>
/// The handheld microphone of the Sing emote (#2501, docs/notes/concert/sing-along.md): a dark grip, a red collar
/// and a round silver grille, 20 cm long. The node's frame: the origin at the middle of the grip, +Y along the
/// microphone to its head (<see cref="HeadAt"/> up the axis). One mesh per style family, built once and shared
/// (vertex colours under the figure material: Cartoon rounds the grille and the grip, PS1 stays boxes); it is
/// carried by the figure's hand as its own node, so nothing is rebuilt as it moves.
/// </summary>
public partial class MicModel : Node3D
{
    /// <summary>How far up the axis the grille's centre is from the grip's middle, m.</summary>
    public const float HeadAt = 0.105f;
    /// <summary>The grille's radius, m.</summary>
    public const float HeadRadius = 0.027f;

    private static readonly Color Grip = new(0.13f, 0.13f, 0.16f), Collar = new(0.85f, 0.16f, 0.18f),
        Silver = new(0.80f, 0.82f, 0.86f), Band = new(0.34f, 0.36f, 0.42f);
    private static readonly ArrayMesh?[] _mesh = new ArrayMesh?[2];

    public override void _Ready()
    {
        Name = "Mic";
        AddChild(new MeshInstance3D { Name = "Body", Mesh = MeshFor(HumanMeshBuilder.SmoothFigures), MaterialOverride = HumanMeshBuilder.Material() });
    }

    private static ArrayMesh MeshFor(bool smooth)
    {
        int k = smooth ? 1 : 0;
        if (_mesh[k] != null) return _mesh[k]!;
        var s = new MeshScratch();
        using (s.Smoothing(smooth))
        {
            s.Tube(new Vector3(0f, -0.075f, 0f), new Vector3(0f, 0.045f, 0f), 0.0125f, 0.0165f, Grip, 10);   // the grip, a little fatter toward the head
            s.Tube(new Vector3(0f, 0.045f, 0f), new Vector3(0f, 0.060f, 0f), 0.0215f, Collar, 12);            // the collar
            s.RoundedBox(new Vector3(0f, HeadAt, 0f), new Vector3(1f, 1f, 1f) * (2f * HeadRadius), Silver, null, 6, 12);   // the grille
            s.Tube(new Vector3(0f, HeadAt - 0.006f, 0f), new Vector3(0f, HeadAt + 0.006f, 0f), HeadRadius + 0.0015f, Band, 12);   // a darker band round its middle
        }
        return _mesh[k] = s.Build();
    }

    [Core.Showcase("Items", "Microphone")]
    private static Node3D Showcase() => new MicModel();
}
