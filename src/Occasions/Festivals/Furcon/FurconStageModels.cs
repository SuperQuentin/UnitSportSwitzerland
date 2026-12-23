using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Items;
using static UnitSport.Occasions.PropColors;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// The main stage's props (#2342, phase 4), shown in the model viewer under "Furcon": the puppet booth with its curtain and the two hand puppets
/// (the plush marmot Murmel and Zottel the goat), the contest's sign-up stand, the four rosettes, a party light head and the mirror ball. Meshes are built
/// once, authored in the node's own frame (front +Z, +X the audience's right): <see cref="MeshScratch"/> bakes them turned half a turn about Y, so every
/// mesh instance here is mounted with that half turn back (<see cref="Mount"/>), and nothing mirrors. Everything that moves (curtain, puppets, light
/// heads, the ball) is its own rigid node, never a rebuilt mesh.
/// </summary>
public static class FurconStageModels
{
    private static readonly Color Teal = Matte(FurconBrand.Teal.R, FurconBrand.Teal.G, FurconBrand.Teal.B);
    private static readonly Color DeepTeal = Matte(FurconBrand.DeepTeal.R, FurconBrand.DeepTeal.G, FurconBrand.DeepTeal.B);
    private static readonly Color Rose = Matte(FurconBrand.Rose.R, FurconBrand.Rose.G, FurconBrand.Rose.B);
    private static readonly Color RoseDeep = Matte(0.74f, 0.30f, 0.45f);
    private static readonly Color Cream = Matte(FurconBrand.Cream.R, FurconBrand.Cream.G, FurconBrand.Cream.B);
    private static readonly Color Tan = Matte(0.72f, 0.54f, 0.34f);
    private static readonly Color TanDark = Matte(0.46f, 0.31f, 0.18f);
    private static readonly Color Wool = Matte(0.93f, 0.90f, 0.82f);
    private static readonly Color Horn = Matte(0.78f, 0.68f, 0.50f);
    private static readonly Color Ink = Matte(0.08f, 0.07f, 0.09f);
    private static readonly Color Metal = Matte(0.26f, 0.27f, 0.30f);
    private static readonly Color Brass = Matte(0.86f, 0.66f, 0.20f);

    /// <summary>A mesh built by <see cref="MeshScratch"/> mounted so it reads as authored: front +Z, +X to the right.</summary>
    public static MeshInstance3D Mount(string name, ArrayMesh mesh, Material material, Vector3 at = default) =>
        new() { Name = name, Mesh = mesh, MaterialOverride = material, Position = at, Basis = new Basis(Vector3.Up, Mathf.Pi) };

    // ---- the puppet booth --------------------------------------------------------------------------

    /// <summary>The booth's width, depth, height and the window's sill and head height above its floor, m.</summary>
    public const float BoothWidth = 2.4f, BoothDepth = 0.9f, BoothHeight = 2.35f, WindowSill = 1.0f, WindowHead = 1.85f, WindowHalf = 0.9f;

    /// <summary>The curtain's half panel: its hang point and height, m.</summary>
    public const float CurtainHeight = 0.85f, CurtainZ = 0.24f;

    /// <summary>The slots of the two puppets in the window, m from its middle (Murmel on the audience's left).</summary>
    public const float SlotX = 0.42f;

    /// <summary>The puppet's body height above its cuff, m.</summary>
    public const float PuppetHeight = 0.62f;

    /// <summary>The frame: a front panel and two posts, the pelmet over the window, a sign board, side walls, a back cloth and a roof. Open to the audience through the window.</summary>
    public static ArrayMesh BoothFrame()
    {
        var s = new MeshScratch();
        s.Box(new Vector3(0, 0.525f, 0.40f), new Vector3(2.3f, 0.95f, 0.12f), Teal);   // the front panel, z 0.34..0.46: its ends and foot inside the posts and above the floor
        foreach (float x in new[] { -1.05f, 1.05f })
            s.Box(new Vector3(x, 1.1f, 0.40f), new Vector3(0.3f, 2.2f, 0.14f), Cream);   // posts, z 0.33..0.47: 1 cm proud of the panel
        s.Box(new Vector3(0, 2.02f, 0.40f), new Vector3(1.8f, 0.34f, 0.14f), Rose);   // the pelmet over the window
        s.Box(new Vector3(0, 2.28f, 0.38f), new Vector3(2.4f, 0.14f, 0.10f), Teal);   // the sign board on top
        s.Box(new Vector3(0, WindowSill + 0.02f, 0.40f), new Vector3(1.8f, 0.04f, 0.22f), Cream);   // the sill
        foreach (float x in new[] { -1.165f, 1.165f })
            s.Box(new Vector3(x, 1.105f, -0.03f), new Vector3(0.05f, 2.19f, 0.74f), DeepTeal);   // side walls, a hair off the floor so no two foot faces share a plane
        s.Box(new Vector3(0, 1.1f, -0.42f), new Vector3(2.38f, 2.2f, 0.03f), DeepTeal);   // the back cloth
        s.Box(new Vector3(0, 2.2f, 0.0f), new Vector3(2.44f, 0.03f, 0.9f), DeepTeal);   // the roof, a little wider than the posts
        s.Box(new Vector3(0, 0.035f, 0.0f), new Vector3(2.28f, 0.04f, 0.8f), Metal);   // the floor of the booth, under the puppets' hands
        // a row of rose scallops on the pelmet's lower edge
        for (int k = 0; k < 7; k++)
            s.Box(new Vector3(-0.78f + k * 0.26f, 1.83f, 0.48f), new Vector3(0.16f, 0.06f, 0.02f), k % 2 == 0 ? RoseDeep : Cream);
        return s.Build();
    }

    /// <summary>One half of the curtain: its pivot at the outer edge, top; the cloth spreads over <c>0.9 m</c> towards the middle (<paramref name="towards"/> +1 or -1 in X), rose and deep rose in folds.</summary>
    public static ArrayMesh CurtainHalf(float towards)
    {
        var s = new MeshScratch();
        const int strips = 9;
        float w = WindowHalf / strips;
        for (int k = 0; k < strips; k++)
            s.Box(new Vector3(towards * (k + 0.5f) * w, -CurtainHeight / 2, k % 2 == 0 ? 0f : 0.02f), new Vector3(w, CurtainHeight, 0.03f), k % 2 == 0 ? Rose : RoseDeep);
        s.Box(new Vector3(towards * WindowHalf / 2, 0.02f, 0.01f), new Vector3(WindowHalf, 0.05f, 0.06f), Brass);   // the rail
        return s.Build();
    }

    /// <summary>Murmel, the plush marmot: a hand puppet from the cuff up: tan body, cream belly and snout, round ears, two buck teeth, a rose bow.</summary>
    public static ArrayMesh Murmel()
    {
        var s = new MeshScratch();
        s.Tube(new Vector3(0, -0.02f, 0), new Vector3(0, 0.07f, 0), 0.105f, 0.105f, Rose, 8);   // the cuff
        s.Tube(new Vector3(0, 0.07f, 0), new Vector3(0, 0.32f, 0), 0.10f, 0.125f, Tan, 8);
        s.Box(new Vector3(0, 0.19f, 0.115f), new Vector3(0.12f, 0.16f, 0.02f), Cream);   // the belly
        s.Tube(new Vector3(0, 0.32f, 0), new Vector3(0, 0.46f, 0), 0.14f, 0.15f, Tan, 8);   // the head
        s.Tube(new Vector3(0, 0.46f, 0), new Vector3(0, 0.53f, 0), 0.15f, 0.08f, Tan, 8);
        foreach (float x in new[] { -1f, 1f })
        {
            s.Tube(new Vector3(x * 0.10f, 0.52f, -0.01f), new Vector3(x * 0.105f, 0.58f, -0.01f), 0.045f, 0.035f, TanDark, 6);   // ears
            s.Box(new Vector3(x * 0.058f, 0.44f, 0.145f), new Vector3(0.03f, 0.04f, 0.02f), Ink);   // eyes
            s.Box(new Vector3(x * 0.14f, 0.24f, 0.05f), new Vector3(0.06f, 0.09f, 0.06f), Tan, new Basis(Vector3.Forward, x * 0.5f));   // paws
        }
        s.Box(new Vector3(0, 0.385f, 0.15f), new Vector3(0.11f, 0.075f, 0.07f), Cream);   // the snout
        s.Box(new Vector3(0, 0.43f, 0.2f), new Vector3(0.04f, 0.028f, 0.02f), Ink);   // the nose
        s.Box(new Vector3(0, 0.345f, 0.19f), new Vector3(0.04f, 0.032f, 0.012f), Matte(1f, 1f, 1f));   // the buck teeth
        s.Box(new Vector3(0, 0.30f, 0.125f), new Vector3(0.10f, 0.04f, 0.02f), Rose);   // the bow
        return s.Build();
    }

    /// <summary>Zottel, the goat who rings the bell: a wool-white hand puppet with two horns, side ears, a beard and a bell on a rose collar.</summary>
    public static ArrayMesh Zottel()
    {
        var s = new MeshScratch();
        s.Tube(new Vector3(0, -0.02f, 0), new Vector3(0, 0.07f, 0), 0.105f, 0.105f, Teal, 8);   // the cuff
        s.Tube(new Vector3(0, 0.07f, 0), new Vector3(0, 0.32f, 0), 0.10f, 0.125f, Wool, 8);
        s.Tube(new Vector3(0, 0.32f, 0), new Vector3(0, 0.50f, 0), 0.115f, 0.12f, Wool, 8);   // the head, longer than Murmel's
        s.Tube(new Vector3(0, 0.50f, 0), new Vector3(0, 0.56f, 0), 0.12f, 0.07f, Wool, 8);
        foreach (float x in new[] { -1f, 1f })
        {
            s.Tube(new Vector3(x * 0.06f, 0.56f, 0), new Vector3(x * 0.115f, 0.67f, -0.04f), 0.028f, 0.012f, Horn, 5);   // horns
            s.Box(new Vector3(x * 0.16f, 0.48f, 0.0f), new Vector3(0.10f, 0.035f, 0.07f), Cream, new Basis(Vector3.Forward, x * -0.35f));   // ears
            s.Box(new Vector3(x * 0.055f, 0.49f, 0.115f), new Vector3(0.03f, 0.04f, 0.02f), Ink);   // eyes
            s.Box(new Vector3(x * 0.14f, 0.24f, 0.05f), new Vector3(0.06f, 0.09f, 0.06f), Wool, new Basis(Vector3.Forward, x * 0.5f));   // paws
        }
        s.Box(new Vector3(0, 0.40f, 0.12f), new Vector3(0.10f, 0.10f, 0.08f), Cream);   // the muzzle
        s.Box(new Vector3(0, 0.425f, 0.165f), new Vector3(0.04f, 0.025f, 0.02f), Ink);   // the nose
        s.Box(new Vector3(0, 0.325f, 0.115f), new Vector3(0.04f, 0.08f, 0.04f), Matte(1f, 1f, 1f));   // the beard
        s.Tube(new Vector3(0, 0.28f, 0.0f), new Vector3(0, 0.30f, 0.0f), 0.145f, 0.145f, Rose, 8);   // the collar
        s.Tube(new Vector3(0, 0.235f, 0.125f), new Vector3(0, 0.275f, 0.125f), 0.03f, 0.04f, Brass, 6);   // the bell
        return s.Build();
    }

    /// <summary>The puppet booth as the stage builds it: the frame, the two curtain halves, the logo on its front, and the puppets in their slots (rest pose).</summary>
    public sealed class Booth
    {
        public Node3D Root = null!;
        public Node3D CurtainLeft = null!, CurtainRight = null!;
        public Node3D MurmelSlot = null!, ZottelSlot = null!;
    }

    private static ArrayMesh? _frame, _curtainL, _curtainR, _murmel, _zottel;

    /// <summary>Builds a booth (the meshes shared between booths); its root stands on the deck's floor, front +Z.</summary>
    public static Booth BuildBooth()
    {
        var m = FurconModels.FrameMaterial();
        var b = new Booth { Root = new Node3D { Name = "PuppetBooth" } };
        b.Root.AddChild(Mount("Frame", _frame ??= BoothFrame(), m));
        b.Root.AddChild(new MeshInstance3D
        {
            Name = "Logo", Mesh = FurconModels.Cloth(new Vector3(0, 0.88f, 0.475f), 0.6f), MaterialOverride = FurconLogo.Material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        // the curtain halves hang from their outer edges and gather towards them: scaled in X, never rebuilt
        b.CurtainLeft = new Node3D { Name = "CurtainLeft", Position = new Vector3(-WindowHalf, WindowHead, CurtainZ) };
        b.CurtainLeft.AddChild(Mount("Cloth", _curtainL ??= CurtainHalf(1f), m));
        b.CurtainRight = new Node3D { Name = "CurtainRight", Position = new Vector3(WindowHalf, WindowHead, CurtainZ) };
        b.CurtainRight.AddChild(Mount("Cloth", _curtainR ??= CurtainHalf(-1f), m));
        b.Root.AddChild(b.CurtainLeft);
        b.Root.AddChild(b.CurtainRight);
        // the puppets' slots, at the window's sill, behind the curtain's plane
        b.MurmelSlot = new Node3D { Name = "MurmelSlot", Position = new Vector3(-SlotX, WindowSill, 0.12f) };
        b.MurmelSlot.AddChild(Mount("Murmel", _murmel ??= Murmel(), m));
        b.ZottelSlot = new Node3D { Name = "ZottelSlot", Position = new Vector3(SlotX, WindowSill, 0.12f) };
        b.ZottelSlot.AddChild(Mount("Zottel", _zottel ??= Zottel(), m));
        b.Root.AddChild(b.MurmelSlot);
        b.Root.AddChild(b.ZottelSlot);
        return b;
    }

    [Showcase("Furcon", "Puppet booth")]
    public static Node3D PuppetBooth()
    {
        var b = BuildBooth();
        b.CurtainLeft.Scale = new Vector3(0.14f, 1, 1);
        b.CurtainRight.Scale = new Vector3(0.14f, 1, 1);
        return b.Root;
    }

    [Showcase("Furcon", "Murmel the marmot (hand puppet)")]
    public static Node3D MurmelPuppet() => FurconModels_One("FurconMurmel", Murmel());

    [Showcase("Furcon", "Zottel the goat (hand puppet)")]
    public static Node3D ZottelPuppet() => FurconModels_One("FurconZottel", Zottel());

    private static Node3D FurconModels_One(string name, ArrayMesh mesh)
    {
        var n = new Node3D { Name = name };
        n.AddChild(Mount("Mesh", mesh, FurconModels.FrameMaterial()));
        return n;
    }

    // ---- the contest ---------------------------------------------------------------------------------

    /// <summary>The sign-up stand: a teal lectern with a cream sloping top, a pole and a rose sign board with the logo on it.</summary>
    public static ArrayMesh StandMesh()
    {
        var s = new MeshScratch();
        s.Box(new Vector3(0, 0.45f, 0), new Vector3(0.7f, 0.9f, 0.42f), Teal);
        s.Box(new Vector3(0, 0.95f, 0), new Vector3(0.78f, 0.05f, 0.5f), Cream, new Basis(Vector3.Right, 0.25f));
        s.Tube(new Vector3(0, 0.9f, -0.15f), new Vector3(0, 2.0f, -0.15f), 0.03f, 0.03f, Metal, 6);
        s.Box(new Vector3(0, 1.85f, -0.15f), new Vector3(0.9f, 0.55f, 0.04f), Rose);
        s.Box(new Vector3(0, 1.85f, -0.125f), new Vector3(0.82f, 0.47f, 0.01f), Cream);
        return s.Build();
    }

    private static ArrayMesh? _stand;

    [Showcase("Furcon", "Contest sign-up stand")]
    public static Node3D SignUpStand()
    {
        var n = new Node3D { Name = "FurconStand" };
        n.AddChild(Mount("Stand", _stand ??= StandMesh(), FurconModels.FrameMaterial()));
        n.AddChild(new MeshInstance3D
        {
            Name = "Logo", Mesh = FurconModels.Cloth(new Vector3(0, 2.08f, -0.105f), 0.42f), MaterialOverride = FurconLogo.Material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        return n;
    }

    // ---- the rosettes --------------------------------------------------------------------------------

    /// <summary>The look of each rosette: the body, the centre button and the ribbon.</summary>
    public static (Color Body, Color Centre, Color Ribbon) RosetteLook(ItemId id) => id switch
    {
        ItemId.RosetteSilver => (Matte(0.78f, 0.82f, 0.86f), Matte(0.50f, 0.55f, 0.60f), Rose),
        ItemId.RosetteBronze => (Matte(0.76f, 0.47f, 0.25f), Matte(0.50f, 0.28f, 0.14f), Teal),
        ItemId.RosettePumpkin => (Orange, Matte(0.30f, 0.46f, 0.16f), Matte(0.18f, 0.12f, 0.22f)),
        _ => (Matte(0.93f, 0.72f, 0.19f), Matte(0.72f, 0.50f, 0.08f), Rose),
    };

    private static readonly Color Orange = Matte(0.93f, 0.48f, 0.10f);

    /// <summary>A rosette in the XY plane facing +Z, 0.14 m across and two ribbon tails hanging 0.14 m below: a pleated ring, a button, the ribbon.</summary>
    public static void AppendRosette(MeshScratch s, ItemId id)
    {
        var (body, centre, ribbon) = RosetteLook(id);
        // twelve pleats round a thin disc, alternate ones in front of it and behind it so no two faces share a plane, then the button
        s.Tube(new Vector3(0, 0, -0.006f), new Vector3(0, 0, 0.006f), 0.05f, 0.05f, body, 12);
        for (int k = 0; k < 12; k++)
        {
            float a = k * Mathf.Tau / 12;
            var at = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0) * 0.05f;
            s.Box(at + new Vector3(0, 0, k % 2 == 0 ? 0.012f : -0.012f), new Vector3(0.034f, 0.05f, 0.012f), k % 2 == 0 ? body : centre, new Basis(Vector3.Back, a - Mathf.Pi / 2));
        }
        s.Tube(new Vector3(0, 0, 0.008f), new Vector3(0, 0, 0.034f), 0.028f, 0.028f, centre, 10);
        foreach (float x in new[] { -1f, 1f })
            s.Box(new Vector3(x * 0.03f, -0.12f, -0.026f), new Vector3(0.045f, 0.12f, 0.006f), ribbon, new Basis(Vector3.Forward, x * 0.16f));
    }

    // the rosettes show in the viewer's Items category, held, from the same AppendRosette

    // ---- the party rig -------------------------------------------------------------------------------

    /// <summary>A light head, hung from a truss: a base plate, a yoke and a lamp body pointing down (-Y); its beam is a node the stage adds.</summary>
    public static ArrayMesh LightHeadMesh()
    {
        var s = new MeshScratch();
        s.Box(new Vector3(0, 0.04f, 0), new Vector3(0.26f, 0.05f, 0.2f), Metal);
        foreach (float x in new[] { -1f, 1f })
            s.Box(new Vector3(x * 0.115f, -0.07f, 0), new Vector3(0.025f, 0.2f, 0.06f), Metal);
        s.Tube(new Vector3(0, -0.04f, 0), new Vector3(0, -0.24f, 0), 0.085f, 0.105f, Ink, 8);
        s.Tube(new Vector3(0, -0.24f, 0), new Vector3(0, -0.255f, 0), 0.095f, 0.095f, Matte(1f, 0.96f, 0.80f), 8);
        return s.Build();
    }

    private static ArrayMesh? _head;

    /// <summary>A rod straight up from <paramref name="from"/> to <paramref name="to"/> metres over its node's origin: what a lamp or a ball hangs from.</summary>
    public static ArrayMesh Hanger(float from, float to)
    {
        var s = new MeshScratch();
        s.Tube(new Vector3(0, from, 0), new Vector3(0, to, 0), 0.012f, Metal, 4);
        return s.Build();
    }

    /// <summary>
    /// The bar the stage's light heads stand on: a tube along X over the heads at <paramref name="xs"/>, at <paramref name="hy"/> over the deck (the heads' own origin), and a rod from
    /// each head up to <paramref name="ceiling"/> metres over the deck. Authored in the frame the heads are in, its z at the heads'.
    /// </summary>
    public static ArrayMesh LightBar(float[] xs, float hy, float ceiling)
    {
        var s = new MeshScratch();
        float bar = hy + 0.09f;
        s.Tube(new Vector3(xs.Min() - 0.3f, bar, 0), new Vector3(xs.Max() + 0.3f, bar, 0), 0.025f, Metal, 6);
        foreach (float x in xs.Concat([xs.Min() - 0.3f, xs.Max() + 0.3f]).Distinct())
            s.Tube(new Vector3(x, bar, 0), new Vector3(x, ceiling + 0.01f, 0), 0.012f, Metal, 4);
        return s.Build();
    }

    /// <summary>One light head as a node: the body mesh (the beam and the real light are added by the stage, coloured over time).</summary>
    public static Node3D LightHead()
    {
        var n = new Node3D { Name = "FurconLightHead" };
        n.AddChild(Mount("Body", _head ??= LightHeadMesh(), FurconModels.FrameMaterial()));
        return n;
    }

    /// <summary>The same head tilted a turn towards the viewer, so the viewer's raised camera sees the lamp and not only the plate.</summary>
    [Showcase("Furcon", "Party light head (tilted)")]
    public static Node3D LightHeadTilted()
    {
        var n = new Node3D { Name = "FurconLightHeadTilted" };
        var head = LightHead();
        head.Basis = new Basis(Vector3.Right, -1.2f);
        head.Position = new Vector3(0, 0.3f, 0);
        n.AddChild(head);
        return n;
    }

    /// <summary>The mirror ball: a faceted sphere, 0.6 m across, on a short chain; the node turns it.</summary>
    public static Node3D MirrorBall()
    {
        var n = new Node3D { Name = "FurconMirrorBall" };
        var chain = new MeshScratch();
        chain.Tube(new Vector3(0, 0.3f, 0), new Vector3(0, 0.75f, 0), 0.012f, 0.012f, Metal, 4);
        n.AddChild(Mount("Chain", chain.Build(), FurconModels.FrameMaterial()));
        var ball = new MeshInstance3D
        {
            Name = "Ball",
            Mesh = new SphereMesh { Radius = 0.3f, Height = 0.6f, RadialSegments = 10, Rings = 5 },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.82f, 0.86f, 0.92f), Metallic = 0.85f, Roughness = 0.22f, ShadingMode = BaseMaterial3D.ShadingModeEnum.PerPixel },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        n.AddChild(ball);
        return n;
    }

    [Showcase("Furcon", "Mirror ball")]
    public static Node3D MirrorBallProp() => MirrorBall();

    /// <summary>How far under its plate a light head's lens is, m: where its beam starts.</summary>
    public const float Lens = 0.26f;

    /// <summary>
    /// The beam of a light head, additive and unlit: an open cone one unit high and one in radius at its foot, about its middle. The stage scales and shears the node
    /// so that the foot is the pool of light on the floor, and sets the colour.
    /// </summary>
    public static MeshInstance3D BeamCone() => new()
    {
        Name = "Beam",
        Mesh = _beam ??= new CylinderMesh { TopRadius = 0.07f, BottomRadius = 1, Height = 1, RadialSegments = 16, Rings = 1, CapTop = false, CapBottom = false },
        MaterialOverride = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, BlendMode = BaseMaterial3D.BlendModeEnum.Add, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(1, 1, 1, 0.13f), CullMode = BaseMaterial3D.CullModeEnum.Disabled, RenderPriority = 2,
        },
        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
    };

    private static CylinderMesh? _beam;

    // ---- the ballroom's dressing ---------------------------------------------------------------------

    // the dressing is drawn with the interior's material: its colours are linear, alpha 1 lit, 0.35 a light (the interior shader's unlit band)
    private static Color Room(Color c, float alpha = 1f) => new Color(c.R, c.G, c.B).SrgbToLinear() with { A = alpha };
    private static readonly Color BuntTeal = Room(FurconBrand.Teal), BuntRose = Room(FurconBrand.Rose), BuntCream = Room(FurconBrand.Cream);
    private static readonly Color TrussGrey = Room(new Color(0.30f, 0.31f, 0.34f)), CanBlack = Room(new Color(0.10f, 0.10f, 0.12f)), BulbWarm = Room(new Color(1f, 0.86f, 0.52f), 0.35f);

    /// <summary>
    /// The ballroom's ceiling dressing, authored with its middle at the origin and the ceiling at y = 0: bunting of teal, rose and cream pennants along the four
    /// walls and across the room twice, and a lighting truss through the middle along the longer side with a lamp can every metre (the mirror ball hangs from its
    /// middle). One mesh built when the room is built, never again.
    /// </summary>
    public static ArrayMesh BallroomDressing(float width, float depth)
    {
        var s = new MeshScratch();
        float hx = width / 2 - 0.15f, hz = depth / 2 - 0.15f, top = -0.12f;
        Bunting(s, new Vector3(-hx, top, -hz), new Vector3(hx, top, -hz));
        Bunting(s, new Vector3(-hx, top, hz), new Vector3(hx, top, hz));
        Bunting(s, new Vector3(-hx, top, -hz + 0.62f), new Vector3(-hx, top, hz - 0.55f));   // the side strings stop short of the corners: where two strings met their pennants sat 3.5 mm apart (zfight)
        Bunting(s, new Vector3(hx, top, -hz + 0.62f), new Vector3(hx, top, hz - 0.55f));
        bool alongX = width >= depth;
        for (int k = 0; k < 2; k++)
        {
            float f = k == 0 ? -0.33f : 0.33f;
            // the ends stop 0.5 m short of the walls: a string that met the wall's string put its pennants 3.5 mm from the wall string's (zfight)
            if (alongX) Bunting(s, new Vector3(-hx + 0.5f, top, f * depth), new Vector3(hx - 0.5f, top, f * depth));
            else Bunting(s, new Vector3(f * width, top, -hz + 0.5f), new Vector3(f * width, top, hz - 0.5f));
        }
        // the truss: two chords, zig-zag struts every half metre, a lamp can under it every metre
        float len = Math.Max(2f, (alongX ? width : depth) - 1.6f), h = len / 2;
        Vector3 Along(float t, float y) => alongX ? new Vector3(t, y, 0) : new Vector3(0, y, t);
        s.Tube(Along(-h, -0.14f), Along(h, -0.14f), 0.025f, TrussGrey, 6);
        s.Tube(Along(-h, -0.42f), Along(h, -0.42f), 0.025f, TrussGrey, 6);
        int cells = Math.Max(2, (int)(len / 0.5f));
        for (int c = 0; c < cells; c++)
        {
            float a = -h + len * c / cells, b = -h + len * (c + 1) / cells;
            s.Tube(Along(a, c % 2 == 0 ? -0.42f : -0.14f), Along(b, c % 2 == 0 ? -0.14f : -0.42f), 0.012f, TrussGrey, 4);
        }
        // hangers from the ceiling to the truss's top chord: it is hung, not floating
        for (float t = -h + 0.25f; t <= h - 0.2f; t += 2f)
            s.Tube(Along(t, -0.14f), Along(t, 0.01f), 0.012f, TrussGrey, 4);
        for (float t = -h + 0.5f; t < h - 0.4f; t += 1f)
        {
            if (Math.Abs(t) < 0.7f) continue;   // the mirror ball's place
            s.Box(Along(t, -0.58f), new Vector3(0.16f, 0.2f, 0.16f), CanBlack);
            s.Box(Along(t, -0.7f), new Vector3(0.1f, 0.03f, 0.1f), BulbWarm);
        }
        return s.Build();
    }

    /// <summary>A string of pennants from <paramref name="a"/> to <paramref name="b"/> (same height), sagging a little, a pennant every 0.3 m.</summary>
    private static void Bunting(MeshScratch s, Vector3 a, Vector3 b)
    {
        float length = a.DistanceTo(b);
        int n = Math.Max(2, (int)(length / 0.3f));
        var dir = (b - a) / length;
        float sag = Math.Min(0.3f, length * 0.04f);
        Vector3 At(float u) => a + dir * (u * length) + Vector3.Down * (sag * 4f * u * (1f - u));
        var colours = new[] { BuntTeal, BuntRose, BuntCream };
        // a pennant is wide along the string and thin across it
        var flat = Mathf.Abs(dir.X) > 0.5f ? Vector3.One : new Vector3(0.1f, 1f, 10f);
        for (int k = 0; k < 8; k++) s.Tube(At(k / 8f), At((k + 1) / 8f), 0.008f, BuntCream, 3);
        for (int k = 0; k < n; k++)
        {
            var at = At((k + 0.5f) / n);
            var c = colours[k % 3];
            // three blocks stepping down and in: a pennant (they touch, never overlap, and the first hangs 1 cm clear of the cord: overlapping blocks shared faces and z-fought)
            s.Box(at + Vector3.Down * 0.074f, new Vector3(0.15f, 0.1f, 0.02f) * flat, c);
            s.Box(at + Vector3.Down * 0.1565f, new Vector3(0.1f, 0.065f, 0.02f) * flat, c);
            s.Box(at + Vector3.Down * 0.214f, new Vector3(0.05f, 0.05f, 0.02f) * flat, c);
        }
    }

    [Showcase("Furcon", "Ballroom bunting and truss")]
    public static Node3D BallroomDressingProp()
    {
        var n = new Node3D { Name = "FurconBallroomDressing" };
        n.AddChild(Mount("Dressing", BallroomDressing(10f, 7f), Styles.StyleKit.Material(Styles.MaterialRole.Interior)));
        return n;
    }

    /// <summary>How far before the walls as drawn (<see cref="InteriorGenerator.WallInset"/> inside the room's lines) the party film hangs: over the 8 mm at which two faces flicker, and behind an exit sign or a door leaf.</summary>
    private const float VeilOff = 0.012f;

    /// <summary>
    /// The party veil: a dark blue unlit film just inside the room's walls, floor and ceiling, seen from the inside only, open at every doorway and window (what is through
    /// them keeps its own light), so the room dims and the lights read. Drawn before every other see-through thing, the beams and the labels: it dims what is behind it, never them.
    /// </summary>
    public static MeshInstance3D PartyVeil(RoomPlan room, float floorY, float ceilingY)
    {
        const float inset = InteriorGenerator.WallInset + VeilOff;
        float y0 = floorY + 0.03f, y1 = ceilingY - 0.03f;
        var corners = room.Corners();
        var inner = RoomShapes.Inset(corners, inset);
        var v = new List<Vector3>();
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) => v.AddRange([a, b, c, a, c, d]);
        var tris = RoomShapes.Triangulate(inner);
        for (int i = 0; i + 2 < tris.Count; i += 3)
        {
            Vector2 a = inner[tris[i]], b = inner[tris[i + 1]], c = inner[tris[i + 2]];
            v.AddRange([new(a.X, y0, a.Y), new(b.X, y0, b.Y), new(c.X, y0, c.Y), new(a.X, y1, a.Y), new(c.X, y1, c.Y), new(b.X, y1, b.Y)]);
        }
        for (int k = 0; k < corners.Length; k++)
        {
            Vector2 p0 = corners[k], p1 = corners[(k + 1) % corners.Length];
            if (p0.DistanceTo(p1) < 1e-3f) continue;
            var dir = (p1 - p0).Normalized();
            var face = p0 + new Vector2(-dir.Y, dir.X) * inset;
            Vector3 P(float u, float y) => new(face.X + dir.X * u, y, face.Y + dir.Y * u);
            void Panel(float u0, float u1, float ya, float yb)
            {
                if (u1 - u0 > 1e-3f && yb - ya > 1e-3f) Quad(P(u0, ya), P(u0, yb), P(u1, yb), P(u1, ya));   // clockwise from inside: its front
            }
            float from = (inner[k] - p0).Dot(dir), to = (inner[(k + 1) % corners.Length] - p0).Dot(dir);
            var cuts = room.Openings.Select(o => (O: o, room.WallFrame(o).At)).Where(x => RoomShapes.SegmentDistance(p0, p1, x.At) < 0.03f)
                .Select(x => (x.O, U: (x.At - p0).Dot(dir))).OrderBy(x => x.U);
            foreach (var (o, u) in cuts)
            {
                float u0 = Math.Max(from, u - o.Width / 2), u1 = Math.Min(to, u + o.Width / 2);
                Panel(from, u0, y0, y1);
                Panel(u0, u1, y0, floorY + o.Bottom);
                Panel(u0, u1, floorY + o.Top, y1);
                from = Math.Max(from, u1);
            }
            Panel(from, to, y0, y1);
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = v.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return new MeshInstance3D
        {
            Name = "PartyVeil",
            Mesh = mesh,
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                AlbedoColor = new Color(0.02f, 0.01f, 0.07f, 0.68f), RenderPriority = -2,   // under a label's outline (-1)
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
    }
}
