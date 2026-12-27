using Godot;
using UnitSport.Avatar.Face;
using UnitSport.Combat;
using UnitSport.Core;
using UnitSport.Items;

namespace UnitSport.Avatar;

// The cast of the "Seven Gates" film as reference sheets in the model viewer: a turnaround, action poses
// and expressions each. Looks only: nothing in the game uses them yet.
//   --models,<dir> --modelsonly "Seven Gates sheet" --modelsclear --modelsyaw 180
public static partial class HumanMeshBuilder
{
    private sealed record GateRole(string Name, float Scale, HumanPalette Palette, FaceExpression[] Moods, int White = 0);

    private static HumanPalette GateLook(Appearance a, FaceGenome face, ItemId[] wear, Color? top = null, Color? bottom = null, Color? shoes = null) =>
        (HumanPalette.Default with
        {
            Jersey = top ?? HumanPalette.Default.Jersey, Shorts = bottom ?? HumanPalette.Default.Shorts, Shoes = shoes ?? HumanPalette.Default.Shoes,
            Outfit = Outfit.Of(wear), TopTint = top, BottomTint = bottom,
        }).With(a) with { Genome = face };

    // the body under the skull (GateSkull): a dark hide with a red underside on goat's legs, from the suit builder's parts
    private static readonly Fursuit CollectorSuit = new Fursuit
    {
        Head = FursuitHead.SemiReal, Legs = FursuitLegs.Digitigrade, Build = FursuitBuild.Padded, Ears = FursuitEars.None,
        Muzzle = FursuitMuzzle.None, Tail = FursuitTail.Lizard, Tufts = FursuitTufts.None, Paws = FursuitPaws.Clawed,
        Main = new Rgb(34, 24, 28), Secondary = new Rgb(70, 18, 22), Accent = new Rgb(196, 182, 158), Pads = new Rgb(20, 14, 16), EyeColour = 4,
    }.WithLayers([
        new PaintLayer(FursuitRegion.Belly, FursuitPattern.Stripes, new Rgb(200, 26, 32), 5, 0, true),
        new PaintLayer(FursuitRegion.Arms, FursuitPattern.Tips, new Rgb(150, 20, 26), 3, 0, true),
        new PaintLayer(FursuitRegion.Muzzle, FursuitPattern.Solid, new Rgb(92, 16, 22), 6, 0, true)])
        .WithTune(Fursuit.Tune.HeadSize, 0)
        .WithTune(Fursuit.Tune.PawSize, 230).WithTune(Fursuit.Tune.CheekFluff, 0);

    private static IEnumerable<GateRole> GateCast()
    {
        yield return new("Kai", 1f, GateLook(new(BodyBuild.Lean, 2, 5, 0, HairStyle.Spiky, 0),
            FaceGenome.ForSeed(0x7A1u) with { Eyes = EyeShape.Sharp, Mouth = MouthShape.Line, Brow = BrowShape.Angled, ThickBrow = false, Lashes = false, Blush = false, Freckles = false, Stubble = false },
            [ItemId.PastelHoodie, ItemId.CargoPants, ItemId.CombatBoots, ItemId.FingerlessGloves, ItemId.CrossBandana], top: new("3a3846")),
            [FaceExpression.Neutral, FaceExpression.Determined, FaceExpression.Furious, FaceExpression.Pain, FaceExpression.Crying, FaceExpression.Calm], White: 1);
        yield return new("Mila", 0.84f, GateLook(new(BodyBuild.Slim, 12, 0, 0, HairStyle.Twintails, 1),
            FaceGenome.ForSeed(0x317Au) with { Eyes = EyeShape.Round, Mouth = MouthShape.Beam, Brow = BrowShape.Arch, Freckles = true, Stubble = false, Lashes = false },
            [ItemId.PastelHoodie, ItemId.Jeans, ItemId.WhiteSneakers], top: new("7fd3e2")),
            [FaceExpression.Happy, FaceExpression.Laughing, FaceExpression.Mischievous, FaceExpression.Thinking, FaceExpression.Terrified, FaceExpression.Calm]);
        yield return new("Noe", 0.76f, GateLook(new(BodyBuild.Lean, 4, 2, 1, HairStyle.Shaggy, 5),
            FaceGenome.ForSeed(0x40Eu) with { Eyes = EyeShape.Round, Mouth = MouthShape.Smile, Brow = BrowShape.Arch, Freckles = true, Stubble = false, Lashes = false },
            [ItemId.StripedLongsleeve, ItemId.JoggingShorts, ItemId.WhiteSneakers, ItemId.RoundGlasses], top: new("e8b030"), bottom: new("3a5a40")),
            [FaceExpression.Neutral, FaceExpression.Starstruck, FaceExpression.Shocked, FaceExpression.Terrified, FaceExpression.Thinking, FaceExpression.Proud]);
        yield return new("Nora", 0.98f, GateLook(new(BodyBuild.Slim, 5, 6, 3, HairStyle.Ponytail, 1),
            FaceGenome.ForSeed(0x204Au) with { Eyes = EyeShape.Almond, Mouth = MouthShape.Line, Brow = BrowShape.Straight, Freckles = false, Stubble = false, Blush = false },
            [ItemId.TazJacket, ItemId.TazTrousers, ItemId.CombatBoots]),
            [FaceExpression.Neutral, FaceExpression.Deadpan, FaceExpression.Angry, FaceExpression.Shocked, FaceExpression.Sad, FaceExpression.Proud]);
        yield return new("Creditor", 1.14f, GateLook(new(BodyBuild.Lean, 6, 4, 0, HairStyle.Quiff, 8),
            FaceGenome.ForSeed(0xDE71u) with { Eyes = EyeShape.Sharp, Mouth = MouthShape.Smirk, Brow = BrowShape.Angled, ThickBrow = false, Lashes = false, Blush = false, Freckles = false, Stubble = false },
            [ItemId.DevilHorns, ItemId.GothicRobe, ItemId.CombatBoots]),
            [FaceExpression.Smug, FaceExpression.Happy, FaceExpression.Thinking, FaceExpression.Deadpan, FaceExpression.Surprised, FaceExpression.Furious]);
        yield return new("Collector", 1.35f, HumanPalette.Default.With(new(BodyBuild.Broad, 2, 4, 0, HairStyle.None, 0)) with { Fursuit = CollectorSuit },
            [FaceExpression.Neutral]);
    }

    // the clothes in the role's own colours (the tints a skin's build sets for the crowd)
    private static ArrayMesh GateTinted(GateRole r, Func<ArrayMesh> build)
    {
        _tinting = r.Palette;
        try { return build(); }
        finally { _tinting = null; }
    }

    // which ninth of the crown turns white next, the brow first: one more in each part
    private static readonly int[] StreakOrder = [6, 0, 4, 8, 1, 5, 3, 2, 7];

    /// <summary>The hair with <see cref="GateRole.White"/> ninths of it turned white, by each triangle's side of the head (dark hair only).</summary>
    private static ArrayMesh Streaked(GateRole r, ArrayMesh mesh)
    {
        if (r.White == 0) return mesh;
        var outMesh = new ArrayMesh();
        for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
        {
            var arrays = mesh.SurfaceGetArrays(surface);
            var at = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var colours = arrays[(int)Mesh.ArrayType.Color].AsColorArray();
            var index = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            var hairs = Enumerable.Range(0, at.Length).Where(i => at[i].Y > 1.6f && colours[i].R + colours[i].G + colours[i].B < 0.4f).ToHashSet();
            if (hairs.Count > 0)
            {
                var centre = hairs.Aggregate(Vector3.Zero, (sum, i) => sum + at[i]) / hairs.Count;
                int corners = index.Length > 0 ? index.Length : at.Length;
                for (int t = 0; t + 2 < corners; t += 3)
                {
                    int A(int k) => index.Length > 0 ? index[t + k] : t + k;
                    if (!hairs.Contains(A(0))) continue;
                    var mid = (at[A(0)] + at[A(1)] + at[A(2)]) / 3f - centre;
                    int ninth = Mathf.PosMod((int)Mathf.Floor(Mathf.RadToDeg(Mathf.Atan2(mid.Z, mid.X)) / 40f), 9);
                    if (Array.IndexOf(StreakOrder, ninth) < r.White)
                        for (int k = 0; k < 3; k++) colours[A(k)] = new Color(0.96f, 0.95f, 0.97f, colours[A(k)].A);
                }
                arrays[(int)Mesh.ArrayType.Color] = colours;
            }
            var format = mesh.SurfaceGetFormat(surface);
            outMesh.AddSurfaceFromArrays(mesh.SurfaceGetPrimitiveType(surface), arrays, null, null, format & ~(Mesh.ArrayFormat)((1 << (int)Mesh.ArrayType.Max) - 1));
        }
        return outMesh;
    }

    private static MeshInstance3D GateFigure(GateRole r, ArrayMesh? mesh = null)
    {
        var node = Figure(Streaked(r, mesh ?? GateTinted(r, () => Build(r.Palette))));
        if (r.Palette.Fursuit is { } suit)
        {
            node.MaterialOverride = FursuitPaint.MaterialFor(suit);
            if (mesh == null) node.AddChild(GateSkull());
        }
        return node;
    }

    /// <summary>The Collector's rigid parts over the standing suit: a goat's skull, ringed horns, a spiked mantle, claws and a cowbell.</summary>
    private static Node3D GateSkull()
    {
        var root = new Node3D();
        StandardMaterial3D Paint(string c, bool glow = false) => new()
        {
            AlbedoColor = new Color(c), Roughness = 1f, DiffuseMode = BaseMaterial3D.DiffuseModeEnum.Toon,
            ShadingMode = glow ? BaseMaterial3D.ShadingModeEnum.Unshaded : BaseMaterial3D.ShadingModeEnum.PerPixel,
        };
        var bone = Paint("d9ccb0"); var old = Paint("a08e70"); var dark = Paint("17090c"); var glow = Paint("ff2a22", true); var brass = Paint("c08a2e");
        // a six-sided taper from one point to another
        void Limb(Vector3 a, Vector3 b, float ra, float rb, Material m, int sides = 6)
        {
            var up = (b - a).Normalized();
            var side = up.Cross(Mathf.Abs(up.Z) > 0.9f ? Vector3.Up : Vector3.Back).Normalized();
            root.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { BottomRadius = ra, TopRadius = rb, Height = a.DistanceTo(b), RadialSegments = sides, Rings = 1 },
                MaterialOverride = m, Transform = new Transform3D(new Basis(side, up, side.Cross(up)), (a + b) / 2f),
            });
        }
        void Ball(Vector3 at, float radius, Material m) => root.AddChild(new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = radius, Height = radius * 2f, RadialSegments = 8, Rings = 5 }, MaterialOverride = m, Position = at,
        });

        Ball(new(0f, 1.74f, 0.02f), 0.175f, bone);
        Limb(new(0f, 1.74f, 0.08f), new(0f, 1.52f, 0.46f), 0.150f, 0.062f, bone);
        Limb(new(0f, 1.62f, 0.08f), new(0f, 1.42f, 0.36f), 0.095f, 0.035f, old);
        foreach (int x in new[] { -1, 1 })
        {
            Ball(new(x * 0.105f, 1.755f, 0.150f), 0.062f, dark);
            Ball(new(x * 0.118f, 1.750f, 0.196f), 0.024f, glow);
            Ball(new(x * 0.030f, 1.565f, 0.445f), 0.022f, dark);
            // horns: up, out and swept back, thinner to the tip, every other ring darker
            var p = new Vector3(x * 0.085f, 1.86f, 0.00f);
            for (int i = 0; i < 11; i++)
            {
                float t = i / 11f, turn = 0.35f + t * 2.3f;
                var q = p + new Vector3(x * (0.030f + 0.050f * t), Mathf.Cos(turn) * 0.095f, -Mathf.Sin(turn) * 0.095f);
                Limb(p, q, 0.064f * (1f - t * 0.85f), 0.060f * (1f - (t + 0.09f) * 0.85f), i % 2 == 0 ? old : bone);
                p = q;
            }
            for (int f = 0; f < 3; f++)
                Limb(new(x * 0.285f, 0.83f, 0.03f + (f - 1) * 0.045f), new(x * 0.29f, 0.60f, 0.10f + (f - 1) * 0.07f), 0.020f, 0.001f, bone, 5);
        }
        for (int i = 0; i < 14; i++)
        {
            float a = i / 14f * Mathf.Tau;
            var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            Limb(new Vector3(0f, 1.46f, -0.02f) + dir * 0.10f, new Vector3(0f, 1.42f + (i % 2) * 0.07f, -0.02f) + dir * new Vector3(0.40f, 0f, 0.30f), 0.075f, 0.002f, dark, 5);
        }
        Limb(new(0f, 1.36f, 0.24f), new(0f, 1.15f, 0.27f), 0.060f, 0.115f, brass, 10);
        Ball(new(0f, 1.14f, 0.27f), 0.035f, dark);
        root.RotationDegrees = new Vector3(0f, 180f, 0f);   // written facing +Z, the built figure faces -Z
        return root;
    }

    private static MeshInstance3D GateSword(GateRole r, SwordMove move, float progress)
    {
        var dance = SwordDance(move, 0, progress);
        ForceFist = true;
        MeshInstance3D node;
        try { node = GateFigure(r, GateTinted(r, () => BuildStride(r.Palette, 0f, 0f, dance: dance))); }
        finally { ForceFist = false; }
        var mounts = MountsFor(0f, 0f, ItemArmPose.None, 0f, dance, null, null);
        node.AddChild(new MeshInstance3D
        {
            Mesh = ItemDefs.HandMesh(ItemId.Sword), Transform = SwordBlade.NodeFor(mounts.GripOrigin, mounts.GripBasis),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color("e0141c"), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
        });
        return node;
    }

    private static Node3D GateRow(float gap, params Node3D[] figures)
    {
        var row = new Node3D();
        for (int i = 0; i < figures.Length; i++)
        {
            figures[i].Position = new Vector3((i - (figures.Length - 1) * 0.5f) * gap, 0f, 0f);
            row.AddChild(figures[i]);
        }
        return row;
    }

    private static Node3D Turned(Node3D figure, float degrees, float scale = 1f)
    {
        figure.RotationDegrees = new Vector3(0f, degrees, 0f);
        figure.Scale = Vector3.One * scale;
        return figure;
    }

    [Showcase("Seven Gates sheet")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseSevenGates()
    {
        foreach (var r in GateCast())
        {
            yield return ($"{r.Name} turn", () => GateRow(1.05f, Turned(GateFigure(r), 180), Turned(GateFigure(r), 90), Turned(GateFigure(r), 45), Turned(GateFigure(r), 0)));
            if (r.Palette.Fursuit == null) yield return ($"{r.Name} run", () => Turned(GateFigure(r, GateTinted(r, () => BuildStride(r.Palette, 5f, 0.25f))), 50));
        }
        var kai = GateCast().First();
        yield return ("Kai stance", () => Turned(GateSword(kai, SwordMove.Slash1, 0f), 30));
        yield return ("Kai slash", () => Turned(GateSword(kai, SwordMove.Slash3, 0.55f), 30));
        yield return ("Kai charged", () => Turned(GateSword(kai, SwordMove.Charged, 0.4f), 30));
        yield return ("Kai plunge", () => Turned(GateSword(kai, SwordMove.Plunge, 0.9f), 30));
        yield return ("Lineup", () => GateRow(1.15f, GateCast().Reverse().Select(r => Turned(GateFigure(r), 0, r.Scale)).ToArray()));
    }

    // close on the head: --modelslook 0,1.62,0,1.3
    [Showcase("Seven Gates faces")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseSevenGatesFaces() =>
        GateCast().SelectMany(r => r.Moods.Select(e => ($"{r.Name} {e}", (Func<Node3D>)(() =>
        {
            var node = GateFigure(r);
            FaceAnimator.Apply(node, FaceExpressions.Of(e));
            return Turned(node, 12);
        })))).Concat(Enumerable.Range(1, 6).Select(part => ($"Kai hair {part}", (Func<Node3D>)(() => Turned(GateFigure(GateCast().First() with { White = part }), 12)))));
}
