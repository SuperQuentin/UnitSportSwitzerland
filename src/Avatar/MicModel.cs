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

    /// <summary>
    /// The microphone's stacked tubes, bottom up (#2546): y from, y to, radius at each end, colour, sides. One table for the mesh and for <c>--gripcheck</c>,
    /// which measures against this silhouette (a body of revolution) rather than the facets.
    /// </summary>
    internal static readonly (float Y0, float Y1, float R0, float R1, Color Colour, int Sides)[] Profile =
    [
        (-0.075f, 0.045f, 0.0138f, 0.0152f, Grip, 10),   // the grip, a little fatter toward the head: 29 mm across where the fingers close (HandGrip.Microphone)
        (0.045f, 0.060f, 0.0215f, 0.0215f, Collar, 12),   // the collar
        (0.060f, 0.076f, 0.0165f, 0.0165f, Grip, 10),     // the neck
        (HeadAt - 0.029f, HeadAt - 0.021f, 0.014f, HeadRadius * 0.72f, Silver, 12),   // the ball, from its foot up:
        (HeadAt - 0.021f, HeadAt - 0.011f, HeadRadius * 0.72f, HeadRadius * 0.96f, Silver, 12),
        (HeadAt - 0.011f, HeadAt - 0.005f, HeadRadius * 0.96f, HeadRadius, Grille, 12),
        (HeadAt - 0.005f, HeadAt + 0.005f, HeadRadius, HeadRadius, Band, 12),   // a darker band round its middle
        (HeadAt + 0.005f, HeadAt + 0.011f, HeadRadius, HeadRadius * 0.96f, Grille, 12),
        (HeadAt + 0.011f, HeadAt + 0.021f, HeadRadius * 0.96f, HeadRadius * 0.72f, Silver, 12),
        (HeadAt + 0.021f, HeadAt + 0.027f, HeadRadius * 0.72f, 0.006f, Silver, 12),
    ];

    /// <summary>Where the grille starts up the axis: nothing of a hand may be on or above it (rule 6, the working part stays free).</summary>
    internal const float GrilleFrom = HeadAt - 0.032f;

    internal static ArrayMesh MeshFor(bool smooth)
    {
        int k = smooth ? 1 : 0;
        if (_mesh[k] != null) return _mesh[k]!;
        var s = new MeshScratch();
        using (s.Smoothing(smooth))
            // stacked tubes: each part has its own surface, none overlapping another (a band across a box made shards)
            foreach (var (y0, y1, r0, r1, colour, sides) in Profile)
                s.Tube(new Vector3(0f, y0, 0f), new Vector3(0f, y1, 0f), r0, r1, colour, sides);
        return _mesh[k] = s.Build();
    }

    [Core.Showcase("Items", "Microphone")]
    private static Node3D Showcase() => new MicModel();
}
