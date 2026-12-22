using System;
using Godot;
using UnitSport.Avatar;
using UnitSport.Core;

namespace UnitSport.PaintArena;

/// <summary>
/// The paint arena's small models (#2408), each built once and shared: the marker in the hands, the paint tank on the back and the
/// paint in it (scaled by its level, a node, never rebuilt), the marmot's goggles, team scarf and backpack, a swimmer's bump and ripple, a shot's blob and the practice
/// dummy. Authored facing +Z, feet on y = 0 (<see cref="MeshScratch"/> turns them to -Z). Vertex alpha 0 for the prop shader.
/// The team colours (<see cref="Orange"/> for A, <see cref="Blue"/> for B) are the arena shader's, so a shot and the paint it leaves agree.
/// </summary>
public static class PaintMeshes
{
    public static readonly Color Orange = new(1.0f, 0.45f, 0.06f), Blue = new(0.08f, 0.38f, 1.0f);

    public static Color TeamColour(PaintTeam team) => team == PaintTeam.B ? Blue : Orange;

    /// <summary>The light tint of a swimmer's ripples: the team's colour washed toward white.</summary>
    public static Color RippleColour(PaintTeam team) => team == PaintTeam.B ? new Color(0.62f, 0.78f, 1f) : new Color(1f, 0.82f, 0.62f);

    private static Color C(string hex) { var c = new Color(hex); c.A = 0; return c; }

    private static readonly Color Slate = C("3a4658"), SlateLight = C("5a6a82"), Yellow = C("f0c020"), White = C("f2efe6"), Dark = C("1c2028"),
        Glass = C("9fb6c8"), Wood = C("a9814f"), WoodDark = C("6e5230"), Strap = C("22262e");

    private static ArrayMesh? _marker, _tank, _liquid, _dummy;
    private static Mesh? _blob, _bump, _ripple, _badgeA, _badgeB, _shield;

    /// <summary>
    /// The marker: a chunky paint gun, muzzle toward -Z. Its origin is the grip hand's socket, the fist's centre; the fore-end hand's is 0.2 m ahead on the barrel
    /// (<c>PaintGrip</c>). Both handles are slim tubes slanted like the closed fist's own diagonal (<c>HandGrip</c>), the fingers' rings round them.
    /// </summary>
    [Showcase("Paint", "Marker")]
    public static ArrayMesh Marker() => _marker ??= Build(s =>
    {
        // the mesh builder takes the author's space (+Z ahead, -X the figure's right) and turns it to the game's: every point goes through F
        static Vector3 F(Vector3 v) => new(-v.X, v.Y, -v.Z);
        float a = PaintTuning.MarkerHandleSlantDeg * MathF.PI / 180f;
        var axis = new Vector3(0f, MathF.Sin(a), -MathF.Cos(a));   // up and forward along the handle
        var fore = new Vector3(0f, 0f, -PaintTuning.MarkerSocketGap);
        // the receiver the grip hangs from, and the barrel over the fore-end
        s.RoundedBox(F(new Vector3(0f, 0.055f, -0.06f)), new Vector3(0.075f, 0.085f, 0.27f), Slate, null, 4, 6);
        s.Tube(F(new Vector3(0f, 0.058f, -0.18f)), F(new Vector3(0f, 0.058f, -0.42f)), 0.027f, 0.023f, Dark, 8);
        s.Box(F(new Vector3(0f, 0.058f, -0.425f)), new Vector3(0.07f, 0.07f, 0.03f), Yellow);
        s.RoundedBox(F(fore + new Vector3(0f, 0.045f, -0.03f)), new Vector3(0.05f, 0.05f, 0.12f), Slate, null, 3, 5);
        s.Tube(F(new Vector3(0f, 0.16f, 0.0f)), F(new Vector3(0f, 0.06f, 0.0f)), 0.045f, 0.04f, Glass, 8);   // the paint hopper over the receiver
        // the two handles: the right fist's ring centre is the origin, the left's the fore socket
        s.Tube(F(-axis * 0.075f), F(axis * 0.05f), 0.0135f, 0.0135f, Dark, 6);
        s.Tube(F(fore - axis * 0.075f), F(fore + axis * 0.06f), 0.0135f, 0.0135f, Dark, 6);
        s.Box(F(-axis * 0.08f), new Vector3(0.03f, 0.02f, 0.03f), Yellow);   // the pommel of the grip
    });

    /// <summary>
    /// The paint tank, its origin at its foot, 0.5 m tall, with its straps: an open cage like the marmot's pack (plates, rails, a
    /// back plate against the body), so the paint in it shows its level.
    /// </summary>
    [Showcase("Paint", "Paint tank")]
    public static ArrayMesh Tank() => _tank ??= Build(s =>
    {
        s.Tube(new Vector3(0, 0.44f, 0), new Vector3(0, 0.475f, 0), 0.155f, 0.155f, Slate, 12);   // the top plate, 1 cm over the full paint
        s.Tube(new Vector3(0, 0.02f, 0), new Vector3(0, 0.45f, 0), 0.028f, 0.028f, Glass, 6);   // what an empty tank shows
        s.Box(new Vector3(0, 0.24f, 0.145f), new Vector3(0.09f, 0.42f, 0.02f), Slate);   // the back plate the straps hang from
        foreach (float a in new[] { 40f, 140f, 220f, 320f })
        {
            var at = new Vector3(MathF.Cos(Mathf.DegToRad(a)), 0f, MathF.Sin(Mathf.DegToRad(a))) * 0.142f;
            s.Tube(at + new Vector3(0, 0.02f, 0), at + new Vector3(0, 0.455f, 0), 0.011f, 0.011f, SlateLight, 6);
        }
        s.Tube(new Vector3(0, 0.46f, 0), new Vector3(0, 0.52f, 0), 0.07f, 0.05f, Slate, 8);
        s.Box(new Vector3(0, 0.02f, 0), new Vector3(0.32f, 0.04f, 0.32f), Slate);
        // the straps: two shoulder straps and a belt reaching from the tank's front (Godot -Z, against the back; the builder's +Z) to the body, which they touch
        foreach (float x in new[] { -0.075f, 0.075f })
            s.Box(new Vector3(x, 0.34f, 0.185f), new Vector3(0.04f, 0.3f, 0.07f), Strap);
        s.Box(new Vector3(0, 0.1f, 0.175f), new Vector3(0.34f, 0.035f, 0.05f), Strap);
    });

    /// <summary>The paint in the tank: its origin at its foot, drawn with the team's colour and scaled up its Y by the tank's level.</summary>
    [Showcase("Paint", "Paint in the tank")]
    public static ArrayMesh Liquid() => _liquid ??= Build(s => s.Tube(new Vector3(0, 0.03f, 0), new Vector3(0, 0.43f, 0), 0.125f, 0.125f, White, 12));

    private static readonly ArrayMesh?[] _goggles = new ArrayMesh?[2];

    /// <summary>
    /// The marmot's goggles in its head's frame (the head's origin is its neck): a dark band across the eyes with two lenses in
    /// a lighter tint of the team's colour, each with a white glint so they stand out against the scarf. One mesh per team.
    /// </summary>
    public static ArrayMesh Goggles(PaintTeam team = PaintTeam.A) => _goggles[team == PaintTeam.B ? 1 : 0] ??= Build(s =>
    {
        var lens = TeamColour(team).Lightened(0.35f) with { A = 0 };
        s.Box(new Vector3(0, 0.065f, 0.058f), new Vector3(0.158f, 0.03f, 0.16f), Strap);
        foreach (float x in new[] { -0.04f, 0.04f })
        {
            s.RoundedBox(new Vector3(x, 0.066f, 0.14f), new Vector3(0.05f, 0.05f, 0.02f), lens, null, 3, 5);
            s.Box(new Vector3(x - 0.008f, 0.076f, 0.155f), new Vector3(0.012f, 0.012f, 0.014f), White);
        }
    });

    [Showcase("Paint", "Marmot goggles")]
    private static System.Collections.Generic.IEnumerable<(string Name, System.Func<Node3D> Make)> GogglesSet()
    {
        foreach (var team in new[] { PaintTeam.A, PaintTeam.B })
            yield return ($"team {team}", () => new MeshInstance3D { Mesh = Goggles(team), MaterialOverride = Adventure.Rewards.RewardMeshes.Material() });
    }

    private static readonly ArrayMesh?[] _scarves = new ArrayMesh?[2];

    /// <summary>
    /// The marmot's scarf in its team's colour, in the marmot's own frame (not the head's): a thick roll round the neck with a
    /// point on the chest, knotted at the nape, two tails on the back falling either side of the pack, and the team's shape on the knot in white (triangle A,
    /// disc B). One mesh per team, built once.
    /// </summary>
    public static ArrayMesh Scarf(PaintTeam team) => _scarves[team == PaintTeam.B ? 1 : 0] ??= BuildScarf(team);

    private static ArrayMesh BuildScarf(PaintTeam team)
    {
        var s = new MeshScratch();
        Color main = TeamColour(team) with { A = 0 }, shade = main.Darkened(0.18f) with { A = 0 };
        using (s.Smoothing(true))
        {
            // the roll: rings along a squarish loop round the shoulders, leaning back from under the chin to the nape
            const int Around = 20, Sides = 10;
            var rings = new Vector3[Around + 1][];
            var colours = new Color[Sides];
            System.Array.Fill(colours, main);
            static float Squarish(float v) => MathF.Sign(v) * MathF.Pow(MathF.Abs(v), 0.65f);
            static Vector3 Loop(float a) => new(0.117f * Squarish(MathF.Cos(a)), 0.166f + 0.094f * Squarish(MathF.Sin(a)), 0.172f - 0.022f * MathF.Sin(a));
            var middle = new Vector3(0f, 0.166f, 0.172f);
            for (int i = 0; i < Around; i++)
            {
                float a = Mathf.Tau * i / Around;
                Vector3 at = Loop(a), along = (Loop(a + 0.05f) - Loop(a - 0.05f)).Normalized();
                var outward = (at - middle).Slide(along).Normalized();
                var side = along.Cross(outward);
                rings[i] = new Vector3[Sides];
                for (int j = 0; j < Sides; j++)
                {
                    float b = Mathf.Tau * j / Sides;
                    rings[i][j] = at + outward * (0.026f * MathF.Cos(b)) + side * (0.033f * MathF.Sin(b));
                }
            }
            rings[Around] = rings[0];
            s.Loft(rings, colours, main, averaged: true);
            // the bandana's point on the chest, under the chin
            Vector3[] Bib(float z) => new[] { new Vector3(-0.092f, 0.15f, z), new Vector3(0.092f, 0.15f, z), new Vector3(0f, 0.058f, z) };
            using (s.Smoothing(false)) s.Loft(new[] { Bib(0.19f), Bib(0.224f) }, new[] { main, main, main }, main);
            // the two tails, splayed over the back, wider toward their ends
            foreach (float x in new[] { -1f, 1f })
            {
                var path = new[] { new Vector3(0.03f * x, 0.274f, 0.125f), new Vector3(0.09f * x, 0.274f, 0.075f), new Vector3(0.128f * x, 0.248f, 0.0f) };
                float[] half = { 0.018f, 0.03f, 0.042f };
                var flat = new Vector3[3][];
                for (int k = 0; k < 3; k++)
                {
                    var across = new Vector3(0.85f, -0.3f * x, 0.5f * x).Normalized() * half[k];
                    var thick = Vector3.Up * 0.009f;
                    flat[k] = new[] { path[k] - across - thick, path[k] + across - thick, path[k] + across + thick, path[k] - across + thick };
                }
                s.Loft(flat, new[] { shade, shade, shade, shade }, shade);
            }
            s.RoundedBox(new Vector3(0f, 0.273f, 0.136f), new Vector3(0.082f, 0.056f, 0.066f), main, null, 4, 6);
        }
        // the team's shape on the knot, its point forward: flat facets, so outside the smoothing (a triangle stays a triangle)
        var white = White;
        if (team == PaintTeam.B) s.Tube(new Vector3(0f, 0.294f, 0.136f), new Vector3(0f, 0.314f, 0.136f), 0.023f, white, 12);
        else
        {
            Vector3[] Triangle(float y) => new[] { new Vector3(0f, y, 0.166f), new Vector3(-0.028f, y, 0.118f), new Vector3(0.028f, y, 0.118f) };
            s.Loft(new[] { Triangle(0.294f), Triangle(0.314f) }, new[] { white, white, white }, white);
        }
        return s.Build();
    }

    /// <summary>Where the pack's canister lies in the marmot's frame: its front end, on top of the back behind the scarf; it runs
    /// toward the tail (the node's +Y), at this scale of the tank's paint.</summary>
    private static readonly Vector3 PackFront = new(0f, 0.298f, -0.075f);
    private const float PackScale = 0.3f;

    private static ArrayMesh? _pack;

    /// <summary>
    /// The marmot's backpack in the marmot's own frame: a saddle on the back, the two end caps and lower rails of an open canister
    /// (the paint in it is a node of its own, so its level shows) and two straps round the belly.
    /// </summary>
    [Showcase("Paint", "Marmot pack")]
    public static ArrayMesh MarmotPack() => _pack ??= Build(s =>
    {
        // authored +Z forward: the canister runs from z 0.075 (front) to -0.075
        float y = PackFront.Y;
        s.RoundedBox(new Vector3(0, 0.256f, 0.0075f), new Vector3(0.076f, 0.014f, 0.05f), Slate, null, 3, 5);
        s.Tube(new Vector3(0, y, 0.075f), new Vector3(0, y, 0.056f), 0.046f, 0.046f, Slate, 12);
        s.Tube(new Vector3(0, y, -0.05f), new Vector3(0, y, -0.072f), 0.046f, 0.046f, Slate, 12);
        s.Tube(new Vector3(0, y, -0.07f), new Vector3(0, y, -0.086f), 0.018f, 0.013f, Yellow, 8);   // the filler cap, toward the tail
        s.Tube(new Vector3(0, y, 0.062f), new Vector3(0, y, -0.062f), 0.011f, 0.011f, Glass, 6);   // what an empty canister shows
        foreach (float x in new[] { -0.032f, 0.032f })
            s.Tube(new Vector3(x, y - 0.026f, 0.062f), new Vector3(x, y - 0.026f, -0.062f), 0.008f, 0.008f, SlateLight, 6);
        // the straps: flat bands round back and belly, ahead of the hind legs and behind the fore legs
        static float Squarish(float v) => MathF.Sign(v) * MathF.Pow(MathF.Abs(v), 0.7f);
        foreach (var (z, half) in new[] { (0.05f, 0.158f), (-0.035f, 0.158f) })
        {
            const int Around = 24;
            var rings = new Vector3[Around + 1][];
            for (int i = 0; i < Around; i++)
            {
                float a = Mathf.Tau * i / Around;
                var at = new Vector3(half * Squarish(MathF.Cos(a)), 0.146f + 0.116f * Squarish(MathF.Sin(a)), z);
                var outward = new Vector3(MathF.Cos(a) / half, MathF.Sin(a) / 0.116f, 0f).Normalized() * 0.006f;
                var wide = new Vector3(0f, 0f, 0.011f);
                rings[i] = new[] { at - outward - wide, at - outward + wide, at + outward + wide, at + outward - wide };
            }
            rings[Around] = rings[0];
            s.Loft(rings, new[] { Strap, Strap, Strap, Strap }, Strap);
        }
    });

    /// <summary>
    /// Dresses an assembled marmot as <paramref name="team"/>'s player: goggles, scarf and pack. Returns what changes with the
    /// team or the tank: the scarf, the goggles and the paint in the pack (scale its Y by the level).
    /// </summary>
    public static (MeshInstance3D Scarf, MeshInstance3D Goggles, MeshInstance3D Paint) Dress(Node3D marmot, PaintTeam team)
    {
        var material = Adventure.Rewards.RewardMeshes.Material();
        var goggles = new MeshInstance3D { Name = "Goggles", Mesh = Goggles(team), MaterialOverride = material };
        marmot.GetNode<Node3D>("Head").AddChild(goggles);
        var scarf = new MeshInstance3D { Name = "Scarf", Mesh = Scarf(team), MaterialOverride = material };
        marmot.AddChild(scarf);
        marmot.AddChild(new MeshInstance3D { Name = "Pack", Mesh = MarmotPack(), MaterialOverride = material });
        var lying = new Node3D { Name = "PackPaint", Position = PackFront, Rotation = new Vector3(Mathf.Pi / 2f, 0f, 0f), Scale = Vector3.One * PackScale };
        var paint = new MeshInstance3D { Mesh = Liquid(), MaterialOverride = PaintShots.Material(team) };
        lying.AddChild(paint);
        marmot.AddChild(lying);
        return (scarf, goggles, paint);
    }

    /// <summary>The marmot as a team's player wears it.</summary>
    [Showcase("Paint", "Marmot")]
    private static System.Collections.Generic.IEnumerable<(string Name, System.Func<Node3D> Make)> Marmots()
    {
        foreach (var team in new[] { PaintTeam.A, PaintTeam.B })
            yield return ($"team {team}", () =>
            {
                var marmot = Adventure.Rewards.MarmotMeshBuilder.Assemble();
                Dress(marmot, team);
                return marmot;
            });
    }

    /// <summary>A shot in flight, or a droplet: a low-poly ball, 1 m across (scaled by its user), tinted by the team's material.</summary>
    [Showcase("Paint", "Paint blob")]
    public static Mesh Blob() => _blob ??= new SphereMesh { Radius = 0.5f, Height = 1f, RadialSegments = 8, Rings = 4 };

    /// <summary>The swimmer's bump: a half ball 1 m across, flat underneath (its origin on the surface).</summary>
    [Showcase("Paint", "Swimmer bump")]
    public static Mesh Bump() => _bump ??= new SphereMesh { Radius = 0.5f, Height = 1f, RadialSegments = 32, Rings = 12, IsHemisphere = true };

    /// <summary>A ripple: a thin ring lying flat, 1 m across, grown and faded by its user.</summary>
    [Showcase("Paint", "Ripple")]
    public static Mesh Ripple() => _ripple ??= new TorusMesh { InnerRadius = 0.44f, OuterRadius = 0.5f, Rings = 20, RingSegments = 4 };

    /// <summary>
    /// A team's shape (#2408), the one the lobby tab already draws: a triangle for team A, a disc for team B, a flat badge 0.5 m across facing +Z (the author's front), wearing the team's colour.
    /// Worn on the chest and over the tank so a body reads as its team by shape as well as colour from the front and the back.
    /// </summary>
    [Showcase("Paint", "Team badge A")]
    public static Mesh BadgeA() => _badgeA ??= new PrismMesh { Size = new Vector3(0.5f, 0.46f, 0.04f), LeftToRight = 0.5f };

    [Showcase("Paint", "Team badge B")]
    public static Mesh BadgeB()
    {
        if (_badgeB != null) return _badgeB;
        // a cylinder lies along Y; the badge faces +Z, so it is built turned (the mesh holds the turned vertices)
        var cyl = new CylinderMesh { TopRadius = 0.25f, BottomRadius = 0.25f, Height = 0.04f, RadialSegments = 24, Rings = 1 };
        var st = new SurfaceTool();
        st.AppendFrom(cyl, 0, new Transform3D(new Basis(Vector3.Right, Mathf.Pi / 2f), Vector3.Zero));
        return _badgeB = st.Commit();
    }

    public static Mesh Badge(PaintTeam team) => team == PaintTeam.B ? BadgeB() : BadgeA();

    /// <summary>The bubble round a body that is protected: a capsule 1.9 m tall, drawn by <c>paint_shield.gdshader</c>.</summary>
    [Showcase("Paint", "Spawn shield")]
    public static Mesh Shield() => _shield ??= new CapsuleMesh { Radius = 0.62f, Height = 1.95f, RadialSegments = 16, Rings = 6 };

    private static ShaderMaterial? _shieldA, _shieldB;
    private static Shader? _shieldShader;

    /// <summary>The shield's material in a team's colour, made once (it pulses on the clock in its own shader).</summary>
    public static ShaderMaterial ShieldMaterial(PaintTeam team)
    {
        _shieldShader ??= GD.Load<Shader>("res://shaders/paint_shield.gdshader");
        ShaderMaterial Make(Color c) { var m = new ShaderMaterial { Shader = _shieldShader }; m.SetShaderParameter("tint", c); return m; }
        return team == PaintTeam.B ? _shieldB ??= Make(Blue) : _shieldA ??= Make(Orange);
    }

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
