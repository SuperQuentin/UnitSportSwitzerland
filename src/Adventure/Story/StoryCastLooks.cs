using Godot;
using UnitSport.Avatar;
using UnitSport.Avatar.Face;
using UnitSport.Birds;
using UnitSport.Core;
using UnitSport.Items;

namespace UnitSport.Adventure.Story;

/// <summary>
/// The story cast's looks and models (#2483, docs/notes/adventure/story-cast.md): each person a <see cref="FigureLook"/> fixed in
/// code (a build, hair, skin, clothes from the garment catalogue with their own colours, and a face made from a fixed seed then
/// tuned), so every peer draws the same Anna; how tall each stands; the rigid parts a look adds (the police cap, Anna's bench
/// and her choughs); the props' models (the RUPPEN helicopter, the tin). Built once per look and kept: nothing here is rebuilt
/// while it moves (a figure is posed by its bones, a rotor or a bird is a node turned).
/// </summary>
public static class StoryCastLooks
{
    /// <summary>A person's look and how tall it stands (the node's scale: the rig's bones are everyone's).</summary>
    public readonly record struct CastLook(FigureLook Look, float Scale);

    private static readonly Dictionary<string, CastLook> Kept = new(StringComparer.Ordinal);
    private static readonly Dictionary<FigureLook, FigureSkin> Skins = new();

    /// <summary>The look of person <paramref name="cast"/> (a plain figure for an id not in the table).</summary>
    public static CastLook LookOf(string cast)
    {
        if (Kept.TryGetValue(cast, out var l)) return l;
        return Kept[cast] = Make(cast);
    }

    /// <summary>The skin of a cast member's look, built the first time and kept (never evicted, so a figure never rebuilds).</summary>
    public static FigureSkin SkinOf(string cast)
    {
        var look = LookOf(cast).Look;
        if (Skins.TryGetValue(look, out var s)) return s;
        return Skins[look] = HumanMeshBuilder.Skin(look);
    }

    private static FaceGenome Face(uint seed, Func<FaceGenome, FaceGenome> tune) => tune(FaceGenome.ForSeed(seed));

    private static CastLook Make(string cast)
    {
        // (build, the unused preset face, eyes, skin, hair, hair colour): Appearance's tables
        switch (cast)
        {
            case "anna":
                return Person(new Appearance(BodyBuild.Slim, 9, 6, 1, HairStyle.Bun, 7), 0.93f,
                    [ItemId.StripedLongsleeve, ItemId.PostalSkirt, ItemId.MaryJanes, ItemId.RoundGlasses],
                    top: new("3c4a44"), bottom: new("2e2a30"), shoes: new("3a2a1e"),
                    face: Face(0xA4A92u, f => f with { Eyes = EyeShape.Droopy, Mouth = MouthShape.Line, Brow = BrowShape.Straight, ThickBrow = false,
                        Lashes = false, Blush = false, Freckles = true, Stubble = false, EyeSize = 1 }));
            case "edith":
                return Person(new Appearance(BodyBuild.Curvy, 1, 0, 2, HairStyle.Bob, 3), 0.98f,
                    [ItemId.EdelweissShirt, ItemId.PostalSkirt],
                    top: null, bottom: new("2a2f3a"), shoes: new("1a1a1a"),
                    face: Face(0xED17Au, f => f with { Eyes = EyeShape.Almond, Mouth = MouthShape.Smile, Blush = true, Stubble = false, Lashes = true }));
            case "sepp":
                return Person(new Appearance(BodyBuild.Stocky, 5, 0, 3, HairStyle.Short, 8), 1.0f,
                    [ItemId.GuideHat, ItemId.GreenPolo, ItemId.GuideBreeches, ItemId.AlpineSocks, ItemId.CombatBoots],
                    top: new("8a3a2a"), bottom: new("4a3a2a"), shoes: new("4a3020"), hat: new("3a3a30"),
                    face: Face(0x5E99u, f => f with { Eyes = EyeShape.Sharp, Mouth = MouthShape.Line, Brow = BrowShape.Straight, ThickBrow = true,
                        Stubble = true, Lashes = false, Blush = false, Freckles = false }));
            case "corinne":
                return Person(new Appearance(BodyBuild.Slim, 2, 0, 3, HairStyle.Ponytail, 1), 0.99f,
                    [ItemId.NavyPolo, ItemId.CargoPants, ItemId.CombatBoots],
                    top: new("1d2a44"), bottom: new("1a2236"), shoes: new("141414"),
                    face: Face(0xC0217u, f => f with { Eyes = EyeShape.Almond, Mouth = MouthShape.Line, Brow = BrowShape.Angled, Blush = false, Stubble = false }));
            case "mirjam":
                return Person(new Appearance(BodyBuild.Slim, 8, 1, 0, HairStyle.Ponytail, 6), 1.0f,
                    [ItemId.PastelHoodie, ItemId.CargoPants, ItemId.WhiteSneakers, ItemId.RoundGlasses],
                    top: new("c8302a"), bottom: new("4a4f44"), shoes: null,
                    face: Face(0x313A4u, f => f with { Eyes = EyeShape.Round, Mouth = MouthShape.Smirk, Stubble = false, Freckles = true }));
            case "gisler":
                return Person(new Appearance(BodyBuild.Lean, 5, 6, 1, HairStyle.Short, 8), 0.97f,
                    [ItemId.StammgastHat, ItemId.TazJacket, ItemId.Jeans, ItemId.CombatBoots],
                    top: new("5b6340"), bottom: new("33343a"), shoes: new("2a2018"), hat: new("4a3e30"),
                    face: Face(0x6151Eu, f => f with { Eyes = EyeShape.Sleepy, Mouth = MouthShape.Frown, Brow = BrowShape.Straight, ThickBrow = true,
                        Stubble = false, Lashes = false, Blush = false }));
            case "remo":
                return Person(new Appearance(BodyBuild.Broad, 6, 0, 4, HairStyle.Quiff, 1), 1.03f,
                    [ItemId.NavyPolo, ItemId.CargoPants, ItemId.WhiteSneakers, ItemId.BlackShades],
                    top: new("b02a2a"), bottom: new("3a3b3f"), shoes: null,
                    face: Face(0x8E30u, f => f with { Eyes = EyeShape.Sharp, Mouth = MouthShape.Grin, Stubble = true, Lashes = false, Blush = false }));
            case "lina":
                return Person(new Appearance(BodyBuild.Slim, 3, 0, 2, HairStyle.Bob, 0), 0.99f,
                    [ItemId.NavyPolo, ItemId.Jeans, ItemId.WhiteSneakers],
                    top: new("2a5aa8"), bottom: new("23314d"), shoes: null,
                    face: Face(0x11AAu, f => f with { Eyes = EyeShape.Round, Mouth = MouthShape.Beam, Stubble = false, Lashes = true }));
            case "filmlab":
                return Person(new Appearance(BodyBuild.Lean, 7, 6, 1, HairStyle.Shaggy, 8), 0.98f,
                    [ItemId.StripedLongsleeve, ItemId.Jeans, ItemId.RoundGlasses],
                    top: new("7a7c80"), bottom: new("33343a"), shoes: new("3a2a1e"),
                    face: Face(0xF11Bu, f => f with { Eyes = EyeShape.Button, Mouth = MouthShape.Smile, Stubble = true, Blush = false }));
            default:
                return new CastLook(new FigureLook(HumanPalette.ForRider(7)), 1f);
        }
    }

    private static CastLook Person(Appearance a, float scale, ItemId[] wear, Color? top, Color? bottom, Color? shoes, FaceGenome face, Color? hat = null)
    {
        var palette = (HumanPalette.Default with
        {
            Jersey = top ?? HumanPalette.Default.Jersey,
            Shorts = bottom ?? HumanPalette.Default.Shorts,
            Shoes = shoes ?? HumanPalette.Default.Shoes,
            Outfit = Outfit.Of(wear),
            TopTint = top,
            BottomTint = bottom,
            HatTint = hat,
        }).With(a) with { Genome = face };
        return new CastLook(new FigureLook(palette), scale);
    }

    // ---- the models -----------------------------------------------------------------------------------

    /// <summary>
    /// A cast member or prop as a node, at rest, authored with its feet (or its base) at the origin, facing −Z as Godot nodes
    /// do. A person: a <see cref="SkinnedFigure"/> named "Figure" (posed standing, or sitting on its bench), with its rigid
    /// parts; a prop: its model (a helicopter's rotor is a node named "Rotor"). Who draws it turns and moves the root.
    /// </summary>
    public static Node3D Build(string cast, CastIdle idle, ShaderMaterial figureMaterial)
    {
        var root = new Node3D { Name = cast };
        if (StoryCast.Get(cast) is { IsProp: true })
        {
            root.AddChild(Prop(cast));
            return root;
        }
        var look = LookOf(cast);
        var figure = new SkinnedFigure { Name = "Figure", MaterialOverride = figureMaterial, Scale = Vector3.One * look.Scale };
        figure.Show(SkinOf(cast));
        // posed standing first: a rigid part on the head is put on the standing head, then rides the head bone
        HumanMeshBuilder.PosePosed(figure, HumanPose.Standing);
        if (cast == "corinne") figure.AddChild(new StoryHeadRider(figure, PoliceCap()));
        if (idle == CastIdle.Sit)
        {
            root.AddChild(Bench());
            PoseSeated(figure, cast);
        }
        root.AddChild(figure);
        if (cast == "anna") root.AddChild(new StoryChoughs { Name = "Choughs" });
        return root;
    }

    /// <summary>A cast member's figure sitting on its bench (or a chair as high): its bones, and its place over the ground.</summary>
    public static void PoseSeated(SkinnedFigure figure, string cast) => PoseSeated(figure, LookOf(cast).Scale);

    /// <summary>The same for any figure of a height (a player's is 1).</summary>
    public static void PoseSeated(SkinnedFigure figure, float scale)
    {
        SeatedFigure.Pose(figure, Seat);
        figure.Position = new Vector3(0, Seat.Hip.Y * scale + BenchSeatY - Seat.Hip.Y, 0);
    }

    // a bench's seat, and the hip over it
    private const float BenchSeatY = 0.46f;
    private static readonly SeatAnchor Seat = new(0, new Vector3(0, BenchSeatY + 0.06f, 0), 0.12f, 0f);

    private static ArrayMesh? _bench, _cap, _tin, _stake;

    private static MeshInstance3D Bench()
    {
        _bench ??= BuildBench();
        return new MeshInstance3D { Name = "Bench", Mesh = _bench, MaterialOverride = HumanMeshBuilder.Material() };
    }

    private static ArrayMesh BuildBench()
    {
        ShowcaseTrace.Mark();
        var s = new MeshScratch();
        var wood = new Color("8a6a44");
        var dark = new Color("5a4430");
        // authored facing +Z like every avatar mesh (MeshScratch.Build turns it to face −Z): the back is behind her, at −Z
        s.Box(new Vector3(0, BenchSeatY - 0.03f, 0.02f), new Vector3(1.5f, 0.05f, 0.42f), wood);
        s.Box(new Vector3(0, BenchSeatY + 0.28f, -0.2f), new Vector3(1.5f, 0.3f, 0.04f), wood);
        foreach (float x in new[] { -0.65f, 0.65f })
        {
            s.Box(new Vector3(x, (BenchSeatY - 0.05f) / 2, 0.15f), new Vector3(0.06f, BenchSeatY - 0.05f, 0.06f), dark);
            // the back posts stand 1 cm proud of the backrest's rear face: flush with it, their two faces z-fought (#2548)
            s.Box(new Vector3(x, (BenchSeatY + 0.4f) / 2, -0.2f), new Vector3(0.06f, BenchSeatY + 0.4f, 0.06f), dark);
        }
        return s.Build();
    }

    /// <summary>The Kantonspolizei's dark blue peaked cap with its badge, a rigid part at the standing head's crown (it rides the head: <see cref="StoryHeadRider"/>).</summary>
    private static MeshInstance3D PoliceCap()
    {
        _cap ??= BuildCap();
        var head = HumanMeshBuilder.MountsForPose(HumanPose.Standing).Head;
        return new MeshInstance3D { Name = "Cap", Mesh = _cap, MaterialOverride = HumanMeshBuilder.Material(), Position = new Vector3(0, head.Y + 0.1f, 0) };
    }

    private static ArrayMesh BuildCap()
    {
        ShowcaseTrace.Mark();
        var s = new MeshScratch();
        var navy = new Color("1a2440");
        s.Tube(new Vector3(0, -0.03f, 0), new Vector3(0, 0.07f, 0), 0.115f, 0.125f, navy, 10);
        // authored facing +Z (MeshScratch.Build turns it): the peak and the badge forward
        s.Box(new Vector3(0, -0.035f, 0.13f), new Vector3(0.2f, 0.015f, 0.09f), new Color("101420"));
        s.Box(new Vector3(0, 0.02f, 0.118f), new Vector3(0.05f, 0.05f, 0.012f), new Color("e0b848"));
        return s.Build();
    }

    private static Node3D Prop(string cast) => cast switch
    {
        "ruppen-heli" => Helicopter(),
        "tin" => Tin(),
        "train" => Train(),
        "stake" => Stake(),
        "bench" => EmptyBench(),
        "board" => Board(),
        "cabin" => Cabin(),
        "pigeon" => new StoryPigeon { Name = "Pigeon" },
        _ => new Node3D { Name = "Prop" },
    };

    /// <summary>The RUPPEN tour helicopter: the game's light helicopter in red, white lettering on both sides of the boom, its rotor a node.</summary>
    private static Node3D Helicopter()
    {
        var root = new Node3D { Name = "Heli" };
        var material = HumanMeshBuilder.Material();
        // the builder's mesh already faces −Z (MeshScratch.Build's half turn), its rotor hub flipped to match
        var body = new Node3D { Name = "Body" };
        body.AddChild(new MeshInstance3D { Mesh = AircraftMeshBuilder.Helicopter(new Color("c8202a")), MaterialOverride = material });
        body.AddChild(new MeshInstance3D { Name = "Rotor", Mesh = AircraftMeshBuilder.Rotor(), MaterialOverride = material, Position = AircraftMeshBuilder.Flip(AircraftMeshBuilder.RotorHub) });
        foreach (float side in new[] { -1f, 1f })
            body.AddChild(new Label3D
            {
                Name = side < 0 ? "NameL" : "NameR", Text = "RUPPEN", FontSize = 64, PixelSize = 0.006f, Modulate = Colors.White,
                OutlineSize = 0, Position = new Vector3(side * 0.24f, 1.8f, 3.6f),
                Rotation = new Vector3(0, side * Mathf.Pi / 2, 0), DoubleSided = false, Shaded = true,
            });
        root.AddChild(body);
        return root;
    }

    /// <summary>The metre-gauge train at Betten Talstation: the game's own, its two end cars, standing along −Z with its middle here.</summary>
    private static Node3D Train()
    {
        var whole = Player.RollingStock.Consists[2];
        var root = TrainMeshBuilder.Straight(whole with { Name = "Regional", Slots = [whole.Slots[0], whole.Slots[^1]] });
        root.Name = "Train";
        return root;
    }

    /// <summary>A cable car's cabin as the lifts draw it (<c>RopewayLayer</c>), its grip at the origin.</summary>
    private static Node3D Cabin()
    {
        var material = Styles.StyleKit.Material(Styles.MaterialRole.Prop);
        material.SetShaderParameter("flicker", 0f);
        var root = new Node3D { Name = "Cabin" };
        root.AddChild(new MeshInstance3D { Mesh = World.Ropeways.RopewayMeshBuilder.Mesh(World.Ropeways.RopewayMeshBuilder.Part.Cabin), MaterialOverride = material, Scale = World.Ropeways.RopewayLayer.CableCarScale });
        return root;
    }

    /// <summary>The empty bench of the walk-away ending: Anna's, with her choughs and without her.</summary>
    private static Node3D EmptyBench()
    {
        var root = new Node3D { Name = "EmptyBench" };
        root.AddChild(Bench());
        root.AddChild(new StoryChoughs { Name = "Choughs" });
        return root;
    }

    /// <summary>Edith's folding chalkboard, 1.1 m high, written on both sides.</summary>
    private static Node3D Board()
    {
        _board ??= BuildBoard();
        var root = new Node3D { Name = "Board" };
        root.AddChild(new MeshInstance3D { Mesh = _board, MaterialOverride = HumanMeshBuilder.Material() });
        foreach (float side in new[] { -1f, 1f })
            root.AddChild(new Label3D
            {
                Name = side < 0 ? "Front" : "Back", Text = "Beiz\nAletschblick\n\nBarley soup", FontSize = 48, PixelSize = 0.0017f, Modulate = new Color("f2efe4"),
                OutlineSize = 0, Position = new Vector3(0, 0.6f, side * (BoardLean(0.6f) + 0.020f)),
                Rotation = side < 0 ? new Vector3(-BoardTilt, Mathf.Pi, 0) : new Vector3(-BoardTilt, 0, 0), DoubleSided = false, Shaded = true,
            });
        return root;
    }

    private static ArrayMesh? _board;
    private const float BoardTilt = 0.2f;
    /// <summary>How far each leaf stands from the middle at a height, m.</summary>
    private static float BoardLean(float height) => (1.1f - height) * Mathf.Tan(BoardTilt) + 0.012f;

    private static ArrayMesh BuildBoard()
    {
        ShowcaseTrace.Mark();
        var s = new MeshScratch();
        foreach (float side in new[] { -1f, 1f })
        {
            var turn = Basis.FromEuler(new Vector3(-side * BoardTilt, 0, 0));
            s.Box(new Vector3(0, 0.55f, side * (BoardLean(0.55f) - 0.004f)), new Vector3(0.66f, 1.1f, 0.018f), new Color("8a5a34"), turn);
            // the slate 11 mm proud of its frame: at 8 mm the two faces z-fought (#3127)
            s.Box(new Vector3(0, 0.6f, side * (BoardLean(0.6f) + 0.0075f)), new Vector3(0.56f, 0.86f, 0.018f), new Color("23282a"), turn);
        }
        return s.Build();
    }

    /// <summary>A glaciologists' stake, 2.2 m out of the ice: the red ring where the ice stood when it was read last.</summary>
    private static Node3D Stake()
    {
        _stake ??= BuildStake();
        var root = new Node3D { Name = "Stake" };
        root.AddChild(new MeshInstance3D { Mesh = _stake, MaterialOverride = HumanMeshBuilder.Material(), Rotation = new Vector3(0.05f, 0, 0.04f) });
        return root;
    }

    private static ArrayMesh BuildStake()
    {
        ShowcaseTrace.Mark();
        var s = new MeshScratch();
        // the pole stops at the ring's two ends: run through it, 5 mm under its face, the two z-fought (#3127)
        s.Tube(new Vector3(0, -0.4f, 0), new Vector3(0, 1.3f, 0), 0.022f, 0.022f, new Color("e6dcc0"), 8);
        s.Tube(new Vector3(0, 1.42f, 0), new Vector3(0, 2.2f, 0), 0.022f, 0.022f, new Color("e6dcc0"), 8);
        s.Tube(new Vector3(0, 1.3f, 0), new Vector3(0, 1.42f, 0), 0.027f, 0.027f, new Color("c8202a"), 8);
        var stone = new Color("77787a");
        s.Box(new Vector3(0.12f, 0.0425f, 0.05f), new Vector3(0.22f, 0.145f, 0.18f), stone, Basis.FromEuler(new Vector3(0.1f, 0.5f, 0.1f)));
        s.Box(new Vector3(-0.1f, 0.03f, 0.08f), new Vector3(0.18f, 0.12f, 0.2f), stone.Darkened(0.12f), Basis.FromEuler(new Vector3(0, 1.1f, 0.15f)));
        s.Box(new Vector3(0.01f, 0.04f, -0.13f), new Vector3(0.24f, 0.13f, 0.16f), stone.Lightened(0.08f), Basis.FromEuler(new Vector3(0.12f, -0.3f, 0)));
        return s.Build();
    }

    /// <summary>The 1957 tin: dented aluminium, a hand long, "A.I. · 1957" scratched into the lid.</summary>
    private static Node3D Tin()
    {
        _tin ??= BuildTin();
        var root = new Node3D { Name = "Tin" };
        var lying = new Node3D { Rotation = new Vector3(0.12f, 0.5f, 0.05f) };
        root.AddChild(lying);
        lying.AddChild(new MeshInstance3D { Mesh = _tin, MaterialOverride = HumanMeshBuilder.Material() });
        lying.AddChild(new Label3D
        {
            Name = "Lid", Text = "A.I. · 1957", FontSize = 64, PixelSize = 0.00042f, Modulate = new Color("2e3034"), OutlineSize = 0,
            Position = new Vector3(0, 0.0615f, 0), Rotation = new Vector3(-Mathf.Pi / 2, 0, 0), Shaded = true,
        });
        return root;
    }

    private static ArrayMesh BuildTin()
    {
        ShowcaseTrace.Mark();
        var s = new MeshScratch();
        // the meltwater it lies in: without a dark ground it is grey on white. It reaches down for ice that slopes.
        // the dark water a centimetre over the wet rim: at 5 and 6 mm the two sheets z-fought, and so did their
        // undersides at one depth (#3127)
        var wet = new Color("9cc3dd");
        var water = new Color("2f5f86");
        s.Tube(new Vector3(0.02f, -0.12f, 0.01f), new Vector3(0.02f, 0.006f, 0.01f), 0.3f, 0.27f, wet, 9);
        s.Tube(new Vector3(0, -0.1f, 0), new Vector3(0, 0.016f, 0), 0.24f, 0.21f, water, 8);
        s.Tube(new Vector3(0.13f, -0.1f, 0.1f), new Vector3(0.13f, 0.015f, 0.1f), 0.14f, 0.12f, water, 7);
        var alu = new Color("a4a9ad");
        var lid = new Color("b4b9bd");
        // up to the lid and not into it: the lid's rim is only 3 mm wider
        s.Box(new Vector3(0, 0.024f, 0), new Vector3(0.19f, 0.048f, 0.12f), alu);
        s.Box(new Vector3(0, 0.054f, 0), new Vector3(0.196f, 0.012f, 0.126f), lid);
        // the dent: a corner pushed in
        s.Box(new Vector3(0.085f, 0.03f, 0.05f), new Vector3(0.03f, 0.04f, 0.03f), new Color("5e6266"), Basis.FromEuler(new Vector3(0.3f, 0.6f, 0)));
        return s.Build();
    }

    // ---- the model viewer ---------------------------------------------------------------------------------

    /// <summary>Every cast member and prop of the story (the table's order), as the game draws them at rest.</summary>
    [Showcase("Story cast")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseCast()
    {
        foreach (var c in StoryCast.All)
        {
            var id = c.Id;
            var idle = c.Idle;
            yield return ($"{c.Name}{(c.Age > 0 ? $" ({c.Age})" : "")}", () => Build(id, idle, HumanMeshBuilder.FigureMaterial()));
        }
        yield return ("Anna Imboden standing", () => Build("anna", CastIdle.Stand, HumanMeshBuilder.FigureMaterial()));
    }
}
