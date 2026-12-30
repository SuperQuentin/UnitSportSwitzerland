using Godot;

namespace UnitSport.Avatar;

/// <summary>
/// One ski with its boot, and one pole, for the skiers of a crowd (#3383): each built once a colour and placed by <see cref="SkierGear"/>.
/// The ski is <see cref="SnowRig"/>'s; its origin is on the snow under the boot, a pole's at the fingers' middle (<see cref="HandGrip.SkiPole"/>).
/// </summary>
public static class SkiGearMeshes
{
    public const int Colours = 4;
    /// <summary>From the fingers' middle down to the tip, and up to the grip's top, m: a pole of 1.13 m.</summary>
    /// <summary>A pole below and above the fingers' middle, m.</summary>
    internal const float Down = 1.07f, Up = 0.062f;

    /// <summary>The floor under a walking foot, over a ski's origin, m: a boot on its binding stands higher.</summary>
    private const float SoleY = 0.027f;

    private static readonly SkiPalette[] Palettes =
    [
        SkiPalette.Default,
        SkiPalette.Default with { Ski = new Color("2a5fa8"), Pole = new Color("d8dade") },
        SkiPalette.Default with { Ski = new Color("e8e6e0"), Pole = new Color("2c2e33") },
        SkiPalette.Default with { Ski = new Color("2b2d33"), Pole = new Color("d89a2a") },
    ];
    private static readonly Color[] Boots = [new("23252a"), new("d9dadc"), new("8a2626"), new("2b2d33")];

    private static readonly ArrayMesh?[] Skis = new ArrayMesh?[Colours], Poles = new ArrayMesh?[Colours], Cuffs = new ArrayMesh?[Colours], Shells = new ArrayMesh?[Colours];

    public static ArrayMesh Ski(int colour) => Skis[colour] ??= MakeSki(Palettes[colour], Boots[colour]);
    /// <summary>A boot without its ski, for who has them off: placed as the ski would be.</summary>
    public static ArrayMesh Boot(int colour) => Shells[colour] ??= MakeBoot(Palettes[colour], Boots[colour]);
    /// <summary>A boot's cuff: its origin the ankle, up along the shin (<see cref="SkierGear.CuffL"/>).</summary>
    public static ArrayMesh Cuff(int colour) => Cuffs[colour] ??= MakeCuff(Palettes[colour], Boots[colour]);
    public static ArrayMesh Pole(int colour) => Poles[colour] ??= MakePole(Palettes[colour]);

    private static ArrayMesh MakeSki(SkiPalette p, Color boot)
    {
        var s = new MeshScratch();
        SnowRig.AppendSki(s, p, new SnowPose.Ski(Vector3.Zero, 0f, 0f));
        AppendShell(s, boot);
        s.Box(new Vector3(0f, 0.036f, 0.05f), new Vector3(0.084f, 0.030f, 0.31f), p.Binding);
        return s.Build();
    }

    private static ArrayMesh MakeBoot(SkiPalette p, Color boot)
    {
        var s = new MeshScratch();
        AppendShell(s, boot);
        // its sole, down to where the foot stands
        s.Box(new Vector3(0f, SoleY + 0.014f, 0.05f), new Vector3(0.084f, 0.028f, 0.30f), p.Binding);
        return s.Build();
    }

    /// <summary>The boot: a hard shell round the shoe, up to the ankle; its cuff is a piece of its own.</summary>
    private static void AppendShell(MeshScratch s, Color boot)
    {
        s.Tube(new Vector3(0f, 0.078f, -0.095f), new Vector3(0f, 0.080f, 0.10f), 0.058f, 0.060f, boot, 8);
        s.Tube(new Vector3(0f, 0.080f, 0.10f), new Vector3(0f, 0.062f, 0.205f), 0.060f, 0.036f, boot, 8);
        s.Tube(new Vector3(0f, 0.075f, -0.02f), new Vector3(0f, 0.13f, -0.008f), 0.070f, 0.068f, boot, 10);
    }

    /// <summary>Wide enough for the widest hem to end in it.</summary>
    private static ArrayMesh MakeCuff(SkiPalette p, Color boot)
    {
        var s = new MeshScratch();
        s.Tube(new Vector3(0f, -0.015f, -0.004f), new Vector3(0f, 0.165f, 0.004f), 0.071f, 0.090f, boot, 10);
        for (int i = 0; i < 2; i++)
            s.Box(new Vector3(0f, 0.025f + i * 0.055f, 0.052f + i * 0.006f), new Vector3(0.126f, 0.014f, 0.062f), p.Binding);
        return s.Build();
    }

    private static ArrayMesh MakePole(SkiPalette p)
    {
        var s = new MeshScratch();
        s.Tube(new Vector3(0f, -0.055f, 0f), new Vector3(0f, -Down, 0f), 0.009f, 0.006f, p.Pole, 5);
        s.Tube(new Vector3(0f, -0.06f, 0f), new Vector3(0f, Up, 0f), HandGrip.SkiPole.HandleRadius, p.Grip, 8);
        s.Ring(new Vector3(0f, -Down + 0.07f, 0f), Vector3.Up, 0.007f, 0.040f, 0.006f, p.Grip, 8);
        return s.Build();
    }

    [Core.Showcase("Figures")]
    private static IEnumerable<(string, Func<Node3D>)> Showcase()
    {
        yield return ("Skis, boots and poles of a crowd", () =>
        {
            var root = new Node3D();
            for (int i = 0; i < Colours; i++)
            {
                float x = (i - (Colours - 1) / 2f) * 0.6f;
                for (int side = -1; side <= 1; side += 2)
                {
                    var ski = ModelViewer.Shaded(Ski(i));
                    ski.Position = new Vector3(x + side * 0.08f, 0f, 0f);
                    root.AddChild(ski);
                    var cuff = ModelViewer.Shaded(Cuff(i));
                    cuff.Position = ski.Position + new Vector3(0f, 0.112f, 0f);
                    root.AddChild(cuff);
                }
                var pole = ModelViewer.Shaded(Pole(i));
                pole.Position = new Vector3(x + 0.27f, Down, 0f);
                root.AddChild(pole);
            }
            return root;
        });
    }
}
