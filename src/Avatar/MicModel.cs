using Godot;

namespace UnitSport.Avatar;

/// <summary>
/// The handheld microphone of the Sing emote (#2501, docs/notes/concert/sing-along.md): a dark grip, a red collar
/// and a round grey and silver grille (stacked tubes, no overlapping surfaces), 20 cm long. The node's frame: the origin at the middle of the grip, +Y along the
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
        Silver = new(0.78f, 0.80f, 0.84f), Grille = new(0.52f, 0.54f, 0.60f), Band = new(0.30f, 0.32f, 0.38f);
    private static readonly ArrayMesh?[] _mesh = new ArrayMesh?[2];

    public override void _Ready()
    {
        Name = "Mic";
        AddChild(new MeshInstance3D { Name = "Body", Mesh = MeshFor(HumanMeshBuilder.SmoothFigures), MaterialOverride = HumanMeshBuilder.Material() });
    }

    internal static ArrayMesh MeshFor(bool smooth)
    {
        int k = smooth ? 1 : 0;
        if (_mesh[k] != null) return _mesh[k]!;
        var s = new MeshScratch();
        using (s.Smoothing(smooth))
        {
            // stacked tubes: each part has its own surface, none overlapping another (a band across a box made shards)
            s.Tube(new Vector3(0f, -0.075f, 0f), new Vector3(0f, 0.045f, 0f), 0.0138f, 0.0152f, Grip, 10);   // the grip, a little fatter toward the head: 29 mm across where the fingers close (HandGrip.Microphone)
            s.Tube(new Vector3(0f, 0.045f, 0f), new Vector3(0f, 0.060f, 0f), 0.0215f, Collar, 12);            // the collar
            s.Tube(new Vector3(0f, 0.060f, 0f), new Vector3(0f, 0.076f, 0f), 0.0165f, Grip, 10);              // the neck
            float h = HeadAt, r = HeadRadius;
            s.Tube(new Vector3(0f, h - 0.029f, 0f), new Vector3(0f, h - 0.021f, 0f), 0.014f, r * 0.72f, Silver, 12);   // the ball, from its foot up:
            s.Tube(new Vector3(0f, h - 0.021f, 0f), new Vector3(0f, h - 0.011f, 0f), r * 0.72f, r * 0.96f, Silver, 12);
            s.Tube(new Vector3(0f, h - 0.011f, 0f), new Vector3(0f, h - 0.005f, 0f), r * 0.96f, r, Grille, 12);
            s.Tube(new Vector3(0f, h - 0.005f, 0f), new Vector3(0f, h + 0.005f, 0f), r, Band, 12);                     // a darker band round its middle
            s.Tube(new Vector3(0f, h + 0.005f, 0f), new Vector3(0f, h + 0.011f, 0f), r, r * 0.96f, Grille, 12);
            s.Tube(new Vector3(0f, h + 0.011f, 0f), new Vector3(0f, h + 0.021f, 0f), r * 0.96f, r * 0.72f, Silver, 12);
            s.Tube(new Vector3(0f, h + 0.021f, 0f), new Vector3(0f, h + 0.027f, 0f), r * 0.72f, 0.006f, Silver, 12);
        }
        return _mesh[k] = s.Build();
    }

    [Core.Showcase("Items", "Microphone")]
    private static Node3D Showcase() => new MicModel();
}
