using Godot;
using UnitSport.Avatar;
using UnitSport.Core;

namespace UnitSport.PaintArena;

/// <summary>
/// The paint arena's small models (#2408), each built once and shared: the marker in the hands, the paint tank on the back and the
/// paint in it (scaled by its level, a node, never rebuilt), the marmot's goggles, a swimmer's bump and ripple, a shot's blob and the practice
/// dummy. Authored facing +Z, feet on y = 0 (<see cref="MeshScratch"/> turns them to -Z). Vertex alpha 0 for the prop shader.
/// The team colours (<see cref="Orange"/> for A, <see cref="Blue"/> for B) are the arena shader's, so a shot and the paint it leaves agree.
/// </summary>
public static class PaintMeshes
{
    public static readonly Color Orange = new(1.0f, 0.45f, 0.06f), Blue = new(0.08f, 0.38f, 1.0f);

    public static Color TeamColour(PaintTeam team) => team == PaintTeam.B ? Blue : Orange;

    private static Color C(string hex) { var c = new Color(hex); c.A = 0; return c; }

    private static readonly Color Slate = C("3a4658"), SlateLight = C("5a6a82"), Yellow = C("f0c020"), White = C("f2efe6"), Dark = C("1c2028"),
        Glass = C("9fb6c8"), Wood = C("a9814f"), WoodDark = C("6e5230"), Strap = C("22262e");

    private static ArrayMesh? _marker, _tank, _liquid, _goggles, _dummy;
    private static Mesh? _blob, _bump, _ripple;

    /// <summary>The marker: a chunky paint gun, muzzle toward -Z, origin at the grip's top. 0.5 m long.</summary>
    [Showcase("Paint", "Marker")]
    public static ArrayMesh Marker() => _marker ??= Build(s =>
    {
        s.RoundedBox(new Vector3(0, 0, 0.06f), new Vector3(0.075f, 0.125f, 0.30f), Slate, null, 4, 6);
        s.RoundedBox(new Vector3(0, 0.075f, 0.02f), new Vector3(0.05f, 0.04f, 0.16f), SlateLight, null, 3, 5);
        s.Tube(new Vector3(0, 0.02f, 0.2f), new Vector3(0, 0.02f, 0.4f), 0.026f, 0.022f, Dark, 8);
        s.Box(new Vector3(0, 0.02f, 0.405f), new Vector3(0.07f, 0.07f, 0.03f), Yellow);
        s.Tube(new Vector3(0, 0.09f, -0.04f), new Vector3(0, 0.17f, -0.04f), 0.045f, 0.04f, Glass, 8);
        s.RoundedBox(new Vector3(0.0f, -0.1f, 0.0f), new Vector3(0.05f, 0.13f, 0.055f), Dark, new Basis(Vector3.Right, 0.25f), 3, 5);
    });

    /// <summary>The paint tank, its origin at its foot, 0.5 m tall, with its straps: the shell the paint is seen through.</summary>
    [Showcase("Paint", "Paint tank")]
    public static ArrayMesh Tank() => _tank ??= Build(s =>
    {
        s.Tube(new Vector3(0, 0, 0), new Vector3(0, 0.46f, 0), 0.15f, 0.15f, Glass, 12);
        s.Tube(new Vector3(0, 0.44f, 0), new Vector3(0, 0.52f, 0), 0.07f, 0.05f, Slate, 8);
        s.Box(new Vector3(0, 0.02f, 0), new Vector3(0.32f, 0.04f, 0.32f), Slate);
        s.Box(new Vector3(0, 0.22f, 0.152f), new Vector3(0.34f, 0.03f, 0.02f), Strap);
    });

    /// <summary>The paint in the tank: its origin at its foot, drawn with the team's colour and scaled up its Y by the tank's level.</summary>
    [Showcase("Paint", "Paint in the tank")]
    public static ArrayMesh Liquid() => _liquid ??= Build(s => s.Tube(new Vector3(0, 0.03f, 0), new Vector3(0, 0.43f, 0), 0.125f, 0.125f, White, 12));

    /// <summary>The marmot's goggles in its head's frame (the head's origin is its neck): a band across the eyes with two lenses.</summary>
    [Showcase("Paint", "Marmot goggles")]
    public static ArrayMesh Goggles() => _goggles ??= Build(s =>
    {
        s.Box(new Vector3(0, 0.065f, 0.062f), new Vector3(0.158f, 0.03f, 0.152f), Strap);
        foreach (float x in new[] { -0.04f, 0.04f })
            s.RoundedBox(new Vector3(x, 0.066f, 0.14f), new Vector3(0.05f, 0.05f, 0.02f), Orange with { A = 0 }, null, 3, 5);
    });

    /// <summary>A shot in flight, or a droplet: a low-poly ball, 1 m across (scaled by its user), tinted by the team's material.</summary>
    [Showcase("Paint", "Paint blob")]
    public static Mesh Blob() => _blob ??= new SphereMesh { Radius = 0.5f, Height = 1f, RadialSegments = 8, Rings = 4 };

    /// <summary>The swimmer's bump: a half ball 1 m across, flat underneath (its origin on the surface).</summary>
    [Showcase("Paint", "Swimmer bump")]
    public static Mesh Bump() => _bump ??= new SphereMesh { Radius = 0.5f, Height = 1f, RadialSegments = 32, Rings = 12, IsHemisphere = true };

    /// <summary>A ripple: a thin ring lying flat, 1 m across, grown and faded by its user.</summary>
    [Showcase("Paint", "Ripple")]
    public static Mesh Ripple() => _ripple ??= new TorusMesh { InnerRadius = 0.44f, OuterRadius = 0.5f, Rings = 20, RingSegments = 4 };

    /// <summary>The practice dummy: a round foot, a post, a padded body with a target on its chest and a round head. 1.75 m, in team B's blue.</summary>
    [Showcase("Paint", "Practice dummy")]
    public static ArrayMesh Dummy() => _dummy ??= Build(s =>
    {
        var blue = Blue with { A = 0 };
        var blueDark = new Color(0.04f, 0.2f, 0.62f, 0f);
        s.Tube(new Vector3(0, 0, 0), new Vector3(0, 0.08f, 0), 0.36f, 0.3f, WoodDark, 14);
        s.Tube(new Vector3(0, 0.08f, 0), new Vector3(0, 0.75f, 0), 0.07f, 0.07f, Wood, 8);
        s.RoundedBox(new Vector3(0, 1.08f, 0), new Vector3(0.62f, 0.78f, 0.34f), blue, null, 5, 8);
        s.RoundedBox(new Vector3(0, 1.08f, 0.0f), new Vector3(0.66f, 0.18f, 0.37f), blueDark, null, 4, 6);
        s.RoundedBox(new Vector3(0, 1.6f, 0), new Vector3(0.38f, 0.36f, 0.36f), blue, null, 5, 8);
        // the target on its chest and two big eyes: a friendly dummy
        s.Tube(new Vector3(0, 1.1f, 0.168f), new Vector3(0, 1.1f, 0.19f), 0.19f, 0.19f, White, 16);
        s.Tube(new Vector3(0, 1.1f, 0.19f), new Vector3(0, 1.1f, 0.205f), 0.12f, 0.12f, Orange with { A = 0 }, 16);
        s.Tube(new Vector3(0, 1.1f, 0.205f), new Vector3(0, 1.1f, 0.22f), 0.05f, 0.05f, White, 12);
        foreach (float x in new[] { -0.09f, 0.09f })
        {
            s.RoundedBox(new Vector3(x, 1.63f, 0.17f), new Vector3(0.11f, 0.13f, 0.04f), White, null, 3, 5);
            s.Box(new Vector3(x, 1.63f, 0.195f), new Vector3(0.05f, 0.07f, 0.02f), Dark);
        }
        s.Box(new Vector3(0, 1.5f, 0.18f), new Vector3(0.13f, 0.03f, 0.02f), Dark);
    });

    private static ArrayMesh Build(System.Action<MeshScratch> parts)
    {
        var s = new MeshScratch();
        using (s.Smoothing(true)) parts(s);
        return s.Build();
    }
}
