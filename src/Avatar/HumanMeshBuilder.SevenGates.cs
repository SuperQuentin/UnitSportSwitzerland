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
    internal sealed record GateRole(string Name, float Scale, HumanPalette Palette, FaceExpression[] Moods, int White = 0)
    {
        /// <summary>A film headgear of its own, over the hair (<see cref="GateGear"/>).</summary>
        public GateHat Hat { get; init; }
    }

    /// <summary>The film's headgear: rigid meshes on the head bone. A <see cref="TopHat"/> hides two small horns and can be lifted.</summary>
    internal enum GateHat { None, Beret, Helmet, TopHat }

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

    internal static IEnumerable<GateRole> GateCast()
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
            FaceGenome.ForSeed(0x204Au) with { Eyes = EyeShape.Round, Mouth = MouthShape.Smile, Brow = BrowShape.Arch, ThickBrow = false, Lashes = true, Freckles = false, Stubble = false, Blush = true },
            [ItemId.TazJacket, ItemId.TazTrousers, ItemId.CombatBoots]),
            [FaceExpression.Neutral, FaceExpression.Deadpan, FaceExpression.Angry, FaceExpression.Shocked, FaceExpression.Sad, FaceExpression.Proud]) { Hat = GateHat.Beret };
        yield return new("Creditor", 1.14f, GateLook(new(BodyBuild.Lean, 6, 4, 0, HairStyle.Quiff, 8),
            FaceGenome.ForSeed(0xDE71u) with { Eyes = EyeShape.Sharp, Mouth = MouthShape.Smirk, Brow = BrowShape.Angled, ThickBrow = false, Lashes = false, Blush = false, Freckles = false, Stubble = false },
            [ItemId.DevilHorns, ItemId.PastelHoodie, ItemId.Jeans, ItemId.CombatBoots], top: new("75101c"), bottom: new("5a0c16"), shoes: new("14100f")),
            [FaceExpression.Smug, FaceExpression.Happy, FaceExpression.Thinking, FaceExpression.Deadpan, FaceExpression.Surprised, FaceExpression.Furious]);
        // the same gentleman with a top hat to lift, his horns under it
        yield return new("CreditorHat", 1.14f, GateLook(new(BodyBuild.Lean, 6, 4, 0, HairStyle.Short, 8),
            FaceGenome.ForSeed(0xDE71u) with { Eyes = EyeShape.Sharp, Mouth = MouthShape.Smirk, Brow = BrowShape.Angled, ThickBrow = false, Lashes = false, Blush = false, Freckles = false, Stubble = false },
            [ItemId.PastelHoodie, ItemId.Jeans, ItemId.CombatBoots], top: new("75101c"), bottom: new("5a0c16"), shoes: new("14100f")),
            [FaceExpression.Smug, FaceExpression.Happy, FaceExpression.Calm]) { Hat = GateHat.TopHat };
        yield return Soldier(3);
        // a child of eight (#3150 part 3), in a bright yellow raincoat
        yield return new("Girl", 0.72f, GateLook(new(BodyBuild.Slim, 3, 1, 1, HairStyle.Twintails, 2),
            FaceGenome.ForSeed(0x8E1u) with { Eyes = EyeShape.Round, Mouth = MouthShape.Smile, Brow = BrowShape.Arch, ThickBrow = false, Freckles = true, Stubble = false, Lashes = false, Blush = true },
            [ItemId.PastelHoodie, ItemId.Jeans, ItemId.WhiteSneakers], top: new("ffd414"), bottom: new("2f3f6a"), shoes: new("d8242c")),
            [FaceExpression.Neutral, FaceExpression.Happy, FaceExpression.Terrified, FaceExpression.Crying, FaceExpression.Surprised, FaceExpression.Calm]);
        // Kai's mother, the baker (#3150): her apron and cap are GateApron's
        yield return new("Mother", 0.97f, GateLook(new(BodyBuild.Curvy, 1, 2, 1, HairStyle.Bun, 1),
            FaceGenome.ForSeed(0x5B1u) with { Eyes = EyeShape.Round, Mouth = MouthShape.Smile, Brow = BrowShape.Arch, ThickBrow = false, Lashes = true, Blush = true, Freckles = false, Stubble = false },
            [ItemId.WhiteTee, ItemId.Jeans, ItemId.MaryJanes], top: new("4f7396"), bottom: new("3c3440"), shoes: new("6b4226")),
            [FaceExpression.Happy, FaceExpression.Calm, FaceExpression.Terrified, FaceExpression.Shocked, FaceExpression.Sad, FaceExpression.Crying]);
        // the baker of two hundred years ago (part 7): grey, broad, the same apron and cap; his beard is the film figure's
        yield return new("OldBaker", 1.0f, GateLook(new(BodyBuild.Broad, 8, 0, 1, HairStyle.Short, 8),
            FaceGenome.ForSeed(0x1826u) with { Eyes = EyeShape.Round, Mouth = MouthShape.Smile, Brow = BrowShape.Arch, ThickBrow = true, Lashes = false, Blush = true, Freckles = false, Stubble = true },
            [ItemId.WhiteTee, ItemId.Jeans, ItemId.CombatBoots], top: new("ddd2b8"), bottom: new("5a3d24"), shoes: new("3a2a1c")),
            [FaceExpression.Happy, FaceExpression.Calm, FaceExpression.Thinking, FaceExpression.Determined]);
        yield return new("Collector", 1.35f, HumanPalette.Default.With(new(BodyBuild.Broad, 2, 4, 0, HairStyle.None, 0)) with { Fursuit = CollectorSuit },
            [FaceExpression.Neutral]);
    }

    /// <summary>A young soldier in camouflage: face, hair, skin and head cover from <paramref name="seed"/>.</summary>
    internal static GateRole Soldier(int seed)
    {
        uint h = unchecked((uint)seed * 2654435761u + 0x51Du);
        int Next(int n)
        {
            h = unchecked(h * 1664525u + 1013904223u);
            return (int)((h >> 16) % (uint)n);
        }
        int build = Next(3), face = Next(12), eyes = Next(4), skin = Next(6), colour = Next(7);
        bool woman = Next(4) == 0, helmet = (seed & 1) == 0;
        var hair = woman ? HairStyle.Ponytail : Next(3) == 0 ? HairStyle.Shaggy : HairStyle.Short;
        var genome = FaceGenome.ForSeed(h) with { Stubble = !woman && Next(4) == 0, Lashes = woman, ThickBrow = false };
        return new("Soldier", 1f, GateLook(new((BodyBuild)build, face, eyes, skin, hair, colour), genome,
            [ItemId.TazJacket, ItemId.TazTrousers, ItemId.CombatBoots]),
            [FaceExpression.Neutral, FaceExpression.Determined, FaceExpression.Terrified, FaceExpression.Shocked, FaceExpression.Happy])
            { Hat = helmet ? GateHat.Helmet : GateHat.Beret };
    }

    // ---- headgear (#3150): laid on the standing figure like the baker's cap, carried by the head bone

    private static readonly Dictionary<(FigureLook, GateHat), ArrayMesh[]> Hats = new();

    /// <summary>The headgear's meshes in the standing figure's mesh space (-Z ahead): the hat first, then what stays on the head under it.</summary>
    internal static ArrayMesh[] GateGear(FigureLook look, GateHat hat)
    {
        if (Hats.TryGetValue((look, hat), out var done)) return done;
        var cloth = new Cloth(Skin(look).Mesh);
        int source = cloth.Around(Mathf.Pi, 1.035f, 0.02f).Source;
        float top = cloth.HairAt(0f, 0f) ?? 1.76f;
        Color Paint(string c) => new Color(c).SrgbToLinear();

        // a solid of revolution through (height, radius) rings, each ring shifted sideways by 'lean' a metre of height
        void Lathe(Cloth into, Transform3D seat, (float Y, float R)[] rings, Color colour, float sx = 1f, float sz = 1f, float lean = 0f, bool flat = false)
        {
            for (int i = 0; i + 1 < rings.Length; i++)
                into.Sheet(20, 1, (u, v) =>
                {
                    var (y, r) = rings[i + Mathf.RoundToInt(v)];
                    float a = Mathf.Tau * u;
                    return (seat * new Vector3(Mathf.Sin(a) * r * sx + y * lean, y, -Mathf.Cos(a) * r * sz), source);
                }, flat ? Vector3.Up : Vector3.Zero, colour, 0.012f);
        }

        var list = new List<ArrayMesh>();
        if (hat == GateHat.Beret)
        {
            // dark green, pulled down to the right, its black band round the brow
            var seat = new Transform3D(new Basis(Vector3.Back, -0.20f) * new Basis(Vector3.Right, 0.10f), new Vector3(0.004f, top - 0.052f, -0.002f));
            var b = new Cloth(Skin(look).Mesh);
            Lathe(b, seat, [(0f, 0.110f), (0.022f, 0.113f)], Paint("14161a"));
            Lathe(b, seat, [(0.022f, 0.112f), (0.040f, 0.140f), (0.060f, 0.126f), (0.074f, 0.080f), (0.080f, 0.003f)], Paint("26382a"), lean: 0.35f);
            // the badge over the left eye
            b.Sheet(1, 1, (u, v) => (seat * new Vector3(-0.060f + 0.028f * u, 0.010f + 0.040f * v, -0.128f - 0.004f * v), source), Vector3.Forward, Paint("d02028"), 0.006f);
            list.Add(b.Built());
        }
        else if (hat == GateHat.Helmet)
        {
            var seat = new Transform3D(new Basis(Vector3.Right, 0.14f), new Vector3(0f, top - 0.072f, 0.004f));
            var b = new Cloth(Skin(look).Mesh);
            Lathe(b, seat, [(-0.012f, 0.148f), (0.006f, 0.136f)], Paint("3c4628"), sz: 1.08f);
            Lathe(b, seat, [(0.006f, 0.135f), (0.050f, 0.128f), (0.085f, 0.102f), (0.108f, 0.060f), (0.118f, 0.003f)], Paint("55623a"), sz: 1.08f);
            Lathe(b, seat, [(0.018f, 0.148f), (0.034f, 0.146f)], Paint("23281c"), sz: 1.08f);
            list.Add(b.Built());
        }
        else if (hat == GateHat.TopHat)
        {
            var seat = new Transform3D(new Basis(Vector3.Right, 0.06f), new Vector3(0f, top - 0.048f, -0.004f));
            var b = new Cloth(Skin(look).Mesh);
            Lathe(b, seat, [(0f, 0.108f), (0.001f, 0.178f)], Paint("101014"), flat: true);
            Lathe(b, seat, [(0f, 0.110f), (0.17f, 0.118f)], Paint("15141a"));
            Lathe(b, seat, [(0.171f, 0.118f), (0.180f, 0.003f)], Paint("1d1c24"), flat: true);
            Lathe(b, seat, [(0.012f, 0.124f), (0.052f, 0.126f)], Paint("8c0d18"));
            list.Add(b.Built());
            var horns = new Cloth(Skin(look).Mesh);
            foreach (float side in new[] { -1f, 1f })
            {
                var at = new Vector3(side * 0.052f, top - 0.045f, -0.050f);
                (float Y, float R, float X)[] rings = [(0f, 0.027f, 0f), (0.035f, 0.022f, 0.008f), (0.065f, 0.013f, 0.022f), (0.090f, 0.001f, 0.042f)];
                for (int i = 0; i + 1 < rings.Length; i++)
                    horns.Sheet(8, 1, (u, v) =>
                    {
                        var (y, r, x) = rings[i + Mathf.RoundToInt(v)];
                        float a = Mathf.Tau * u;
                        return (at + new Vector3(side * x + Mathf.Sin(a) * r, y, -Mathf.Cos(a) * r), source);
                    }, Vector3.Zero, Paint(i == 2 ? "f0e2c8" : "c0141e"), 0f);
            }
            list.Add(horns.Built());
        }
        return Hats[(look, hat)] = [.. list];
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

    /// <summary>The hair (vertices of colour <paramref name="hair"/>) with <paramref name="white"/> ninths of it turned white, by each triangle's side of the head.</summary>
    private static ArrayMesh Streaked(ArrayMesh mesh, Color hair, int white)
    {
        if (white <= 0) return mesh;
        var linear = hair.SrgbToLinear();
        static bool Same(Color a, Color b) => Mathf.Abs(a.R - b.R) + Mathf.Abs(a.G - b.G) + Mathf.Abs(a.B - b.B) < 0.035f;
        var outMesh = new ArrayMesh();
        for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
        {
            var arrays = mesh.SurfaceGetArrays(surface);
            var at = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var colours = arrays[(int)Mesh.ArrayType.Color].AsColorArray();
            var index = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            var hairs = Enumerable.Range(0, at.Length).Where(i => at[i].Y > 1.6f && (Same(colours[i], hair) || Same(colours[i], linear))).ToHashSet();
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
                    if (Array.IndexOf(StreakOrder, ninth) < white)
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
        var node = Figure(Streaked(mesh ?? GateTinted(r, () => Build(r.Palette)), r.Palette.Appearance.HairTint, r.White));
        if (r.Hat != GateHat.None && mesh == null)
            foreach (var part in GateGear(new FigureLook(r.Palette), r.Hat)) node.AddChild(new MeshInstance3D { Mesh = part, MaterialOverride = FigureMaterial() });
        if (r.Palette.Fursuit is { } suit)
        {
            node.MaterialOverride = FursuitPaint.MaterialFor(suit);
            if (mesh == null) node.AddChild(GateSkull());
        }
        if (r.Name is "Mother" or "OldBaker" && mesh == null) ApronOnStill(node, r);
        if (r.Name is "Creditor" or "CreditorHat" && mesh == null) SheetOnStill(node, WithSuit(Skin(new FigureLook(r.Palette))));
        return node;
    }

    /// <summary>The Collector's rigid groups, each moved by one bone: see <see cref="GateParts"/>.</summary>
    internal const int GateHead = 0, GateMantle = 1, GateBell = 2, GateClawRight = 3, GateClawLeft = 4, GatePartCount = 5;

    /// <summary>Where the bell hangs from, in the standing figure's mesh space: it swings about this point.</summary>
    internal static readonly Vector3 GateBellPivot = new(0f, 1.38f, -0.24f);

    /// <summary>
    /// The Collector's rigid parts over the standing suit (a goat's skull, ringed horns, a spiked mantle, claws, a cowbell),
    /// one mesh per group in the standing figure's mesh space (-Z ahead), drawn by <see cref="CollectorMaterial"/>:
    /// linear vertex colours, alpha 0 for what glows.
    /// </summary>
    internal static ArrayMesh[] GateParts()
    {
        var verts = new List<Vector3>[GatePartCount];
        var normals = new List<Vector3>[GatePartCount];
        var colours = new List<Color>[GatePartCount];
        var index = new List<int>[GatePartCount];
        for (int g = 0; g < GatePartCount; g++) { verts[g] = new(); normals[g] = new(); colours[g] = new(); index[g] = new(); }
        int group = GateHead;
        // written facing +Z, the built figure faces -Z
        var turned = new Transform3D(new Basis(Vector3.Up, Mathf.Pi), Vector3.Zero);
        Color Paint(string c, bool glow = false) => new Color(c).SrgbToLinear() with { A = glow ? 0f : 1f };
        var bone = Paint("d9ccb0"); var old = Paint("a08e70"); var dark = Paint("17090c"); var glow = Paint("ff2a22", true); var brass = Paint("c08a2e");
        void Add(PrimitiveMesh mesh, Transform3D at, Color colour)
        {
            var a = mesh.GetMeshArrays();
            var v = a[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var n = a[(int)Mesh.ArrayType.Normal].AsVector3Array();
            int first = verts[group].Count;
            at = turned * at;
            for (int i = 0; i < v.Length; i++)
            {
                verts[group].Add(at * v[i]);
                normals[group].Add((at.Basis * n[i]).Normalized());
                colours[group].Add(colour);
            }
            foreach (int i in a[(int)Mesh.ArrayType.Index].AsInt32Array()) index[group].Add(first + i);
        }
        // a six-sided taper from one point to another
        void Limb(Vector3 a, Vector3 b, float ra, float rb, Color c, int sides = 6)
        {
            var up = (b - a).Normalized();
            var side = up.Cross(Mathf.Abs(up.Z) > 0.9f ? Vector3.Up : Vector3.Back).Normalized();
            Add(new CylinderMesh { BottomRadius = ra, TopRadius = rb, Height = a.DistanceTo(b), RadialSegments = sides, Rings = 1 },
                new Transform3D(new Basis(side, up, side.Cross(up)), (a + b) / 2f), c);
        }
        void Ball(Vector3 at, float radius, Color c) =>
            Add(new SphereMesh { Radius = radius, Height = radius * 2f, RadialSegments = 8, Rings = 5 }, new Transform3D(Basis.Identity, at), c);

        Ball(new(0f, 1.74f, 0.02f), 0.175f, bone);
        Limb(new(0f, 1.74f, 0.08f), new(0f, 1.52f, 0.46f), 0.150f, 0.062f, bone);
        Limb(new(0f, 1.62f, 0.08f), new(0f, 1.42f, 0.36f), 0.095f, 0.035f, old);
        foreach (int x in new[] { -1, 1 })
        {
            group = GateHead;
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
            // written x −1 is the figure's right (mesh +X after the turn)
            group = x < 0 ? GateClawRight : GateClawLeft;
            for (int f = 0; f < 3; f++)
                Limb(new(x * 0.225f, 0.88f, 0.04f + (f - 1) * 0.040f), new(x * 0.25f, 0.62f, 0.11f + (f - 1) * 0.07f), 0.022f, 0.001f, bone, 5);
        }
        group = GateMantle;
        for (int i = 0; i < 14; i++)
        {
            float a = i / 14f * Mathf.Tau;
            var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            Limb(new Vector3(0f, 1.46f, -0.02f) + dir * 0.10f, new Vector3(0f, 1.42f + (i % 2) * 0.07f, -0.02f) + dir * new Vector3(0.40f, 0f, 0.30f), 0.075f, 0.002f, dark, 5);
        }
        group = GateBell;
        Limb(new(0f, 1.38f, 0.24f), new(0f, 1.34f, 0.25f), 0.018f, 0.018f, dark);
        Limb(new(0f, 1.36f, 0.25f), new(0f, 1.15f, 0.28f), 0.060f, 0.115f, brass, 10);
        Ball(new(0f, 1.14f, 0.28f), 0.035f, dark);

        var meshes = new ArrayMesh[GatePartCount];
        for (int g = 0; g < GatePartCount; g++)
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = verts[g].ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = normals[g].ToArray();
            arrays[(int)Mesh.ArrayType.Color] = colours[g].ToArray();
            arrays[(int)Mesh.ArrayType.Index] = index[g].ToArray();
            meshes[g] = new ArrayMesh();
            meshes[g].AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        }
        return meshes;
    }

    /// <summary>A material of the caller's own for the Collector: vertex colours, with the cut and burn of the film.</summary>
    internal static ShaderMaterial CollectorMaterial() => new() { Shader = GD.Load<Shader>("res://shaders/figure_burn.gdshader") };

    private static Node3D GateSkull()
    {
        var root = new Node3D();
        var material = CollectorMaterial();
        foreach (var mesh in GateParts()) root.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = material });
        return root;
    }

    // ---- the film's figures (src/Trailer/SevenGates): skins and poses by joints

    private static readonly Dictionary<(FigureLook, string, int), FigureSkin> FilmSkins = new();

    /// <summary>
    /// The skin of <paramref name="look"/> for the film, built once: with <paramref name="role"/>'s white hair streaks, and the
    /// Collector's hide painted into its vertex colours (it is drawn by <see cref="CollectorMaterial"/>).
    /// </summary>
    internal static FigureSkin FilmSkin(FigureLook look, GateRole? role, int white = -1)
    {
        if (white < 0) white = role?.White ?? 0;
        var key = (look, role?.Name ?? "", white);
        if (FilmSkins.TryGetValue(key, out var done)) return done;
        var skin = Skin(look);
        if (role?.Name is "Mother" or "OldBaker") skin = WithBib(skin);
        if (role?.Name is "Creditor" or "CreditorHat") skin = WithSuit(skin);
        bool suit = role?.Palette.Fursuit != null;
        if (white > 0 || suit)
            skin = new FigureSkin
            {
                Look = skin.Look, Mesh = suit ? CollectorHide(skin) : Streaked(skin.Mesh, look.Palette.Appearance.HairTint, white),
                BindInverse = skin.BindInverse, Body = skin.Body, Thin = skin.Thin, Flutters = skin.Flutters,
            };
        return FilmSkins[key] = skin;
    }

    // dark hide, red bars down the belly, red wrists, bone toes
    private static ArrayMesh CollectorHide(FigureSkin skin)
    {
        var mesh = skin.Mesh;
        var hide = new Color("221820").SrgbToLinear();
        var red = new Color("b0141c").SrgbToLinear();
        var wine = new Color("5a1016").SrgbToLinear();
        var horn = new Color("c4b69e").SrgbToLinear();
        var outMesh = new ArrayMesh();
        for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
        {
            var arrays = mesh.SurfaceGetArrays(surface);
            var at = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var colours = arrays[(int)Mesh.ArrayType.Color].AsColorArray();
            var index = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            var bones = arrays[(int)Mesh.ArrayType.Bones].AsInt32Array();
            var weights = arrays[(int)Mesh.ArrayType.Weights].AsFloat32Array();
            int per = bones.Length / Math.Max(1, at.Length);
            // on an arm's or a paw's bone, mostly
            bool OnArm(int v)
            {
                float arm = 0f;
                for (int k = v * per; k < (v + 1) * per; k++)
                    if (bones[k] >= BoneArmL && bones[k] < BoneArmR + 4 || skin.Body.Gloves && bones[k] >= skin.Body.GloveAt && bones[k] < skin.Body.GloveAt + 2)
                        arm += weights[k];
                return arm > 0.5f;
            }
            int corners = index.Length > 0 ? index.Length : at.Length;
            for (int t = 0; t + 2 < corners; t += 3)
            {
                int A(int k) => index.Length > 0 ? index[t + k] : t + k;
                var mid = (at[A(0)] + at[A(1)] + at[A(2)]) / 3f;
                var was = colours[A(0)];
                var c = hide;
                if (mid.Z < -0.07f && Mathf.Abs(mid.X) < 0.14f && mid.Y is > 0.95f and < 1.34f && Mathf.PosMod(mid.X + 0.025f, 0.10f) < 0.05f) c = red;
                else if (Mathf.Abs(mid.X) > 0.17f && mid.Y is > 0.88f and < 1.04f) c = wine;
                else if (mid.Y < 0.09f && mid.Z < -0.19f && was.R + was.G + was.B > 0.8f) c = horn;
                // alpha 0.75: an arm, which leaves with the upper half when it is cut in two
                float arm = OnArm(A(0)) || OnArm(A(1)) && OnArm(A(2)) ? 0.75f : 1f;
                for (int k = 0; k < 3; k++) colours[A(k)] = c with { A = arm };
            }
            arrays[(int)Mesh.ArrayType.Color] = colours;
            var format = mesh.SurfaceGetFormat(surface);
            outMesh.AddSurfaceFromArrays(mesh.SurfaceGetPrimitiveType(surface), arrays, null, null, format & ~(Mesh.ArrayFormat)((1 << (int)Mesh.ArrayType.Max) - 1));
        }
        return outMesh;
    }

    /// <summary>The joints of the walk or run at <paramref name="speed"/> (rig metres a second), author space, in <see cref="Joint"/> order.</summary>
    internal static void FilmGait(float speed, float phase, Span<Vector3> joints) => FilmJointsOf(GaitRig(speed, phase), joints);

    private static void FilmJointsOf(in Rig r, Span<Vector3> j)
    {
        (j[0], j[1], j[2], j[3], j[4], j[5]) = (r.HeadTop, r.HeadBase, r.Neck, r.Chest, r.Waist, r.Hip);
        (j[6], j[7], j[8], j[9], j[10], j[11]) = (r.ShoulderL, r.ElbowL, r.WristL, r.ShoulderR, r.ElbowR, r.WristR);
        (j[12], j[13], j[14], j[15]) = (r.HipL, r.KneeL, r.AnkleL, r.ToeL);
        (j[16], j[17], j[18], j[19]) = (r.HipR, r.KneeR, r.AnkleR, r.ToeR);
    }

    /// <summary>
    /// Poses a skinned figure from joints (as <see cref="PoseJoints"/>), with the tail's sway given by the caller: nothing is read
    /// from the figure's past, so the same joints always look the same. A <paramref name="blade"/> (author space) turns the
    /// sword's fist (the rig's R hand) about its forearm so the blade points as near to it as a wrist can, and returns where the
    /// sword then goes, in the figure's mesh space.
    /// </summary>
    internal static Transform3D FilmPose(SkinnedFigure f, ReadOnlySpan<Vector3> j, float idle, Vector3 blade = default,
        Vector3 palmL = default, Vector3 palmR = default, float roll01 = 1f, Vector3 aimL = default, Vector3 aimR = default)
    {
        if (f.Skin is not { } skin) return Transform3D.Identity;
        var rig = new Rig(j[0], j[1], j[2], j[3], j[4], j[5], j[6], j[7], j[8], j[9], j[10], j[11],
            j[12], j[13], j[14], j[15], j[16], j[17], j[18], j[19], TorsoLean: 0f);
        var frames = (_frames ??= new Transform3D[MaxBones]).AsSpan(0, skin.BoneCount);
        Frames(rig, skin.Body, Vector3.Zero, frames, skin.Body.Tail != null ? new TailSway(0f, 0f, 0f, idle, 0f) : default);
        if (palmL != Vector3.Zero || aimL != Vector3.Zero) RollHand(frames, skin, BoneHandL, rig.ElbowL, rig.WristL, -1f, palmL, roll01, aimL);
        if (palmR != Vector3.Zero || aimR != Vector3.Zero) RollHand(frames, skin, BoneHandR, rig.ElbowR, rig.WristR, 1f, palmR, roll01, aimR);
        var sword = Transform3D.Identity;
        if (blade != Vector3.Zero)
        {
            var hand = HandFrameOf(rig.ElbowR, rig.WristR, 1f, 1f);
            var axis = HandGrip.Sword.Axis;
            var held = hand.Thumb * axis.X + hand.Along * axis.Y;
            var about = (rig.WristR - rig.ElbowR).Normalized();
            var from = held - about * held.Dot(about);
            var to = blade - about * blade.Dot(about);
            float roll = to.LengthSquared() < 1e-4f || from.LengthSquared() < 1e-4f ? 0f : from.SignedAngleTo(to, about);
            var turn = new Basis(about, roll);
            var bone = frames[BoneHandR];
            frames[BoneHandR] = new Transform3D(turn * bone.Basis, bone.Origin);
            var mounts = MountsForRig(rig);
            var at = SwordBlade.NodeFor(mounts.GripOrigin, mounts.GripBasis);
            // author space (+Z ahead) to the mesh's (-Z)
            var meshTurn = new Basis(new Vector3(-about.X, about.Y, -about.Z), roll);
            var wrist = new Vector3(-rig.WristR.X, rig.WristR.Y, -rig.WristR.Z);
            sword = new Transform3D(meshTurn * at.Basis, wrist + meshTurn * (at.Origin - wrist));
        }
        f.Pose(frames);
        if (skin.Flutters) f.SetFloor(SkirtFloor(rig));
        return sword;
    }

    /// <summary>
    /// A hand's frame (author space) as posed from <paramref name="elbow"/> and <paramref name="wrist"/> (<paramref name="side"/> -1 the rig's left),
    /// turned about the forearm so the palm faces as near to <paramref name="palm"/> as it can, by <paramref name="weight"/> of the way.
    /// The one description both the posed hand (<see cref="FilmPose"/>) and what is put in it use.
    /// </summary>
    internal static (Vector3 Thumb, Vector3 Along, Vector3 Inward, Basis Turn) FilmHandFrame(Vector3 elbow, Vector3 wrist, float side, Vector3 palm, float weight = 1f)
    {
        var h = HandFrameOf(elbow, wrist, side, 1f);
        var to = palm - h.Along * palm.Dot(h.Along);
        var turn = to.LengthSquared() < 1e-4f ? Basis.Identity : new Basis(h.Along, h.Inward.SignedAngleTo(to, h.Along) * weight);
        return (turn * h.Thumb, h.Along, turn * h.Inward, turn);
    }

    // 'aim' bends the wrist so the fingers point that way (author space), then the palm is rolled about them
    private static void RollHand(Span<Transform3D> frames, FigureSkin skin, int bone, Vector3 elbow, Vector3 wrist, float side, Vector3 palm, float weight, Vector3 aim)
    {
        var bend = Basis.Identity;
        var along = (wrist - elbow).Normalized();
        if (aim != Vector3.Zero && along.Cross(aim).LengthSquared() > 1e-6f) bend = new Basis(new Quaternion(along, aim.Normalized()));
        var turn = palm == Vector3.Zero ? bend : bend * FilmHandFrame(elbow, wrist, side, bend.Inverse() * palm, weight).Turn;
        var about = new Transform3D(turn, wrist - turn * wrist);
        frames[bone] = about * frames[bone];
        if (!skin.Body.Fingers) return;
        int first = skin.Body.FingersAt + (bone == BoneHandL ? 0 : FingerBones);
        for (int i = first; i < first + FingerBones; i++) frames[i] = about * frames[i];
    }

    /// <summary>The open skin with the fist of <paramref name="fist"/> on the rig's right hand only (the figure's sword hand): one hand holds, the other stays open.</summary>
    internal static FigureSkin FilmOneFist(FigureSkin open, FigureSkin fist, bool figureRight = false)
    {
        int closed = figureRight ? BoneHandL : BoneHandR;   // the rig's left is the figure's right
        var mesh = new ArrayMesh();
        Keep(open.Mesh, false);
        Keep(fist.Mesh, true);
        return new FigureSkin { Look = open.Look, Mesh = mesh, BindInverse = open.BindInverse, Body = open.Body, Thin = null, Flutters = open.Flutters };

        void Keep(ArrayMesh from, bool hand)
        {
            for (int surface = 0; surface < from.GetSurfaceCount(); surface++)
            {
                var arrays = from.SurfaceGetArrays(surface);
                var bones = arrays[(int)Mesh.ArrayType.Bones].AsInt32Array();
                var weights = arrays[(int)Mesh.ArrayType.Weights].AsFloat32Array();
                var index = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
                int count = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array().Length;
                int per = bones.Length / Math.Max(1, count);
                var kept = new List<int>();
                int corners = index.Length > 0 ? index.Length : count;
                for (int t = 0; t + 2 < corners; t += 3)
                {
                    int v = index.Length > 0 ? index[t] : t;
                    if ((DominantBone(bones, weights, v, per) == closed) == hand)
                        for (int k = 0; k < 3; k++) kept.Add(index.Length > 0 ? index[t + k] : t + k);
                }
                if (kept.Count == 0) continue;
                arrays[(int)Mesh.ArrayType.Index] = kept.ToArray();
                var format = from.SurfaceGetFormat(surface);
                mesh.AddSurfaceFromArrays(from.SurfaceGetPrimitiveType(surface), arrays, null, null, format & ~(Mesh.ArrayFormat)((1 << (int)Mesh.ArrayType.Max) - 1));
            }
        }
    }

    private static int DominantBone(int[] bones, float[] weights, int v, int per)
    {
        int best = v * per;
        for (int k = best + 1; k < (v + 1) * per; k++)
            if (weights[k] > weights[best]) best = k;
        return bones[best];
    }

    /// <summary>The trunk's bone at spine <paramref name="s"/> (0 crotch, 4 neck).</summary>
    internal static int FilmSpineBone(float s) => BoneTrunk + Mathf.RoundToInt(s * 4f);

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
            if (r.Palette.Fursuit == null && r.Hat == GateHat.None) yield return ($"{r.Name} run", () => Turned(GateFigure(r, GateTinted(r, () => BuildStride(r.Palette, 5f, 0.25f))), 50));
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
        })))).Concat(Enumerable.Range(1, 7).Select(part => ($"Kai hair {part}", (Func<Node3D>)(() => Turned(GateFigure(GateCast().First() with { White = part }), 12)))))
        .Concat(new[] { "Nora", "Mother", "Noe", "Girl" }.Select(n => ($"{n} hair 1", (Func<Node3D>)(() => Turned(GateFigure(GateCast().First(r => r.Name == n) with { White = 1 }), 12)))));

    // ---- the baker's apron and cap (#3150): cloth fitted over the mother's standing mesh, each vertex copying a body vertex

    /// <summary>The apron's skirt panel, hung from <see cref="ApronHinge"/>, and the cap on the head: rigid parts in the standing figure's mesh space.</summary>
    internal sealed record ApronParts(ArrayMesh Skirt, Vector3 ApronHinge, ArrayMesh Cap);

    private static readonly Dictionary<FigureSkin, (FigureSkin Skin, ApronParts Parts)> Bibbed = new();

    /// <summary>The apron and cap fitted to <paramref name="role"/>'s own body.</summary>
    internal static ApronParts GateApron(GateRole role)
    {
        var bare = Skin(new FigureLook(role.Palette));
        WithBib(bare);
        return Bibbed[bare].Parts;
    }

    // the bib, straps, waistband and bow are one more surface of her skin, bending with the body
    private static FigureSkin WithBib(FigureSkin skin)
    {
        if (Bibbed.TryGetValue(skin, out var made)) return made.Skin;
        var cloth = new Cloth(skin.Mesh);
        var white = new Color(1f, 1f, 0.98f);
        var shade = new Color(0.82f, 0.81f, 0.78f);
        const float waist = 1.035f, top = 1.30f;

        // the bib, then a strap from each top corner to the shoulder
        cloth.Sheet(8, 8, (u, v) =>
        {
            float x = Mathf.Lerp(-1f, 1f, u) * Mathf.Lerp(0.125f, 0.082f, v);
            return cloth.Front(x, Mathf.Lerp(waist, top, v), 0.017f);
        }, Vector3.Forward, white);
        foreach (float side in new[] { -1f, 1f })
            cloth.Sheet(1, 6, (u, v) => cloth.Front(side * (Mathf.Lerp(0.082f, 0.062f, v) - 0.022f * u), Mathf.Lerp(top - 0.01f, 1.415f, v), 0.019f), Vector3.Forward, white);
        // the blouse's collar, two points turned down under the chin
        // (blue on her blouse, her own top; the shirt's own colour on another's)
        var collar = (skin.Look.Palette.TopTint == new Color("4f7396") ? new Color(0.55f, 0.68f, 0.80f) : Shade(skin.Look.Palette.TopTint ?? Colors.White, 0.93f)).SrgbToLinear();
        foreach (float side in new[] { -1f, 1f })
            cloth.Sheet(3, 2, (u, v) => cloth.Front(side * Mathf.Lerp(0.008f, 0.062f, u), 1.452f - v * (0.050f - 0.030f * u), 0.012f), Vector3.Forward, collar);
        // the waistband all round
        cloth.Sheet(32, 5, (u, v) => cloth.Around(Mathf.Tau * u, waist - 0.045f + 0.100f * v, 0.022f), Vector3.Zero, shade);
        // tied at the back: a knot, two loops and two ends
        var knot = cloth.Around(Mathf.Pi, waist, 0.026f);
        foreach (float side in new[] { -1f, 1f })
        {
            Vector3 At(float x, float y) => knot.At + new Vector3(side * x, y, 0f);
            cloth.Sheet(1, 1, (u, v) => (At(0.006f + 0.066f * u, (v - 0.5f) * (0.014f + 0.040f * u)), knot.Source), Vector3.Back, white);
            cloth.Sheet(1, 1, (u, v) => (At(0.006f + 0.030f * v + 0.022f * u, -0.012f - 0.125f * v), knot.Source), Vector3.Back, white);
        }

        // her blouse's sleeves reach the elbow: the upper arms once more, a hair proud, in the chest's own colour
        cloth.Sleeves(cloth.ColourAt(cloth.Front(0f, 1.22f, 0f).Source), 0.004f);

        var mesh = new ArrayMesh();
        for (int surface = 0; surface < skin.Mesh.GetSurfaceCount(); surface++)
        {
            var format = skin.Mesh.SurfaceGetFormat(surface);
            mesh.AddSurfaceFromArrays(skin.Mesh.SurfaceGetPrimitiveType(surface), skin.Mesh.SurfaceGetArrays(surface), null, null, format & ~(Mesh.ArrayFormat)((1 << (int)Mesh.ArrayType.Max) - 1));
        }
        cloth.AddTo(mesh, bones: true);

        // the panel over the thighs: hanging straight from whatever sticks out most above, curved round the body
        const float hem = 0.56f;
        var drape = new float[9];
        Array.Fill(drape, float.MaxValue);
        var panel = new (Vector3, int)[9, 11];
        for (int row = 0; row <= 10; row++)
        {
            float v = row / 10f, y = Mathf.Lerp(waist - 0.015f, hem, v), half = Mathf.Lerp(0.132f, 0.158f, v);
            for (int k = 0; k <= 8; k++)
            {
                float x = (k / 4f - 1f) * half;
                var hit = cloth.Front(x, y, 0.016f);
                // between or beside the legs the cloth keeps hanging where it was
                float z = drape[k] = Mathf.Min(drape[k], hit.At.Z);
                panel[k, row] = (new Vector3(x, y, z), hit.Source);
            }
            // never dented in the middle
            for (int k = 1; k < 8; k++)
                panel[k, row].Item1.Z = Mathf.Min(panel[k, row].Item1.Z, (panel[k - 1, row].Item1.Z + panel[k + 1, row].Item1.Z) * 0.5f);
        }
        var skirt = new Cloth(skin.Mesh);
        skirt.Sheet(8, 10, (u, v) =>
        {
            // its sides wrap back round the hips
            var (p, source) = panel[Mathf.RoundToInt(u * 8f), Mathf.RoundToInt(v * 10f)];
            float side = u * 2f - 1f;
            return (p with { Z = p.Z + 0.035f * side * side * side * side }, source);
        }, Vector3.Forward, white);
        var hinge = new Vector3(0f, waist, panel[4, 0].Item1.Z + 0.01f);

        // the cap: a band and a soft crown, set on top of the hair
        var cap = new Cloth(skin.Mesh);
        (float Y, float R)[] rings = [(0f, 0.108f), (0.034f, 0.110f), (0.042f, 0.122f), (0.070f, 0.118f), (0.090f, 0.081f), (0.098f, 0.004f)];
        // pushed down over the crown, a little back
        var seat = new Transform3D(new Basis(Vector3.Right, 0.07f), new Vector3(0f, (cloth.HairAt(0f, -0.01f) ?? 1.74f) - 0.078f, -0.004f));
        for (int i = 0; i + 1 < rings.Length; i++)
            cap.Sheet(24, 1, (u, v) =>
            {
                var (y, r) = rings[i + Mathf.RoundToInt(v)];
                float a = Mathf.Tau * u;
                return (seat * new Vector3(Mathf.Sin(a) * r, y, -Mathf.Cos(a) * r), knot.Source);
            }, Vector3.Zero, i == 0 ? shade : white, thick: 0f);

        var bibbed = new FigureSkin { Look = skin.Look, Mesh = mesh, BindInverse = skin.BindInverse, Body = skin.Body, Thin = null, Flutters = skin.Flutters };
        Bibbed[skin] = (bibbed, new ApronParts(skirt.Built(), hinge, cap.Built()));
        return bibbed;
    }

    // ---- the gentleman's suit: shirt front, tie, lapels and buttons over his red jacket, one more surface of his skin

    private static FigureSkin WithSuit(FigureSkin skin)
    {
        var cloth = new Cloth(skin.Mesh);
        Color Paint(string c) => new Color(c).SrgbToLinear();
        var shirt = Paint("f2ece0");
        var lapel = Paint("4a060e");
        var black = Paint("101012");
        const float top = 1.445f, point = 1.16f;
        float Half(float v) => Mathf.Lerp(0.004f, 0.058f, v);   // the shirt's V, 0 at its point
        cloth.Sheet(4, 8, (u, v) => cloth.Front((u * 2f - 1f) * Half(v), Mathf.Lerp(point, top, v), 0.012f), Vector3.Forward, shirt);
        cloth.Sheet(1, 7, (u, v) => cloth.Front((u - 0.5f) * Mathf.Lerp(0.030f, 0.018f, v), Mathf.Lerp(point + 0.035f, top - 0.045f, v), 0.019f), Vector3.Forward, black);
        cloth.Sheet(2, 1, (u, v) => cloth.Front((u - 0.5f) * 0.036f, top - 0.045f + 0.028f * v, 0.022f), Vector3.Forward, black);
        foreach (float side in new[] { -1f, 1f })
        {
            cloth.Sheet(2, 8, (u, v) =>
            {
                float wide = 0.040f * Mathf.Sin(Mathf.Pi * Mathf.Clamp(v * 0.85f, 0f, 1f)) + 0.006f;
                return cloth.Front(side * (Half(v) + wide * u), Mathf.Lerp(point - 0.005f, top + 0.005f, v), 0.018f);
            }, Vector3.Forward, lapel);
            // the collar's points
            cloth.Sheet(2, 1, (u, v) => cloth.Front(side * Mathf.Lerp(0.012f, 0.052f, u), top + 0.012f - v * (0.038f - 0.022f * u), 0.024f), Vector3.Forward, shirt);
        }
        foreach (float y in new[] { 1.125f, 1.065f })
            cloth.Sheet(1, 1, (u, v) => cloth.Front(0.012f + 0.018f * u, y + 0.018f * v, 0.014f), Vector3.Forward, Paint("d8b060"));
        cloth.Sheet(2, 1, (u, v) => cloth.Front(-0.105f + 0.038f * u, 1.30f + v * (0.022f + 0.010f * Mathf.Sin(u * Mathf.Pi)), 0.016f), Vector3.Forward, shirt);

        // the hoodie under it keeps its sleeves and pocket, not the hood lying behind the neck
        var hood = Shade(skin.Look.Palette.TopTint ?? Colors.Black, 0.9f);
        var linear = hood.SrgbToLinear();
        bool Hood(Color c) => Mathf.Abs(c.R - hood.R) + Mathf.Abs(c.G - hood.G) + Mathf.Abs(c.B - hood.B) < 0.02f
            || Mathf.Abs(c.R - linear.R) + Mathf.Abs(c.G - linear.G) + Mathf.Abs(c.B - linear.B) < 0.02f;
        var mesh = new ArrayMesh();
        for (int surface = 0; surface < skin.Mesh.GetSurfaceCount(); surface++)
        {
            var arrays = skin.Mesh.SurfaceGetArrays(surface);
            var at = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var colours = arrays[(int)Mesh.ArrayType.Color].AsColorArray();
            var index = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            var kept = new List<int>();
            int corners = index.Length > 0 ? index.Length : at.Length;
            for (int t = 0; t + 2 < corners; t += 3)
            {
                int v = index.Length > 0 ? index[t] : t;
                if (at[v].Y > 1.36f && at[v].Y < 1.62f && at[v].Z > 0.02f && Hood(colours[v])) continue;
                for (int k = 0; k < 3; k++) kept.Add(index.Length > 0 ? index[t + k] : t + k);
            }
            arrays[(int)Mesh.ArrayType.Index] = kept.ToArray();
            var format = skin.Mesh.SurfaceGetFormat(surface);
            mesh.AddSurfaceFromArrays(skin.Mesh.SurfaceGetPrimitiveType(surface), arrays, null, null, format & ~(Mesh.ArrayFormat)((1 << (int)Mesh.ArrayType.Max) - 1));
        }
        cloth.AddTo(mesh, bones: true);
        return new FigureSkin { Look = skin.Look, Mesh = mesh, BindInverse = skin.BindInverse, Body = skin.Body, Thin = null, Flutters = skin.Flutters };
    }

    // a cloth surface (the skin's last) on the reference sheet's unposed figure
    private static void SheetOnStill(MeshInstance3D node, FigureSkin skin)
    {
        int last = skin.Mesh.GetSurfaceCount() - 1;
        var arrays = skin.Mesh.SurfaceGetArrays(last);
        arrays[(int)Mesh.ArrayType.Bones] = default;
        arrays[(int)Mesh.ArrayType.Weights] = default;
        var format = skin.Mesh.SurfaceGetFormat(last) & ~(Mesh.ArrayFormat.FormatBones | Mesh.ArrayFormat.FormatWeights);
        var cloth = new ArrayMesh();
        cloth.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, null, format & ~(Mesh.ArrayFormat)((1 << (int)Mesh.ArrayType.Max) - 1));
        node.AddChild(new MeshInstance3D { Mesh = cloth, MaterialOverride = FigureMaterial() });
    }

    // on the reference sheet's unposed figure
    private static void ApronOnStill(MeshInstance3D node, GateRole r)
    {
        var skin = WithBib(Skin(new FigureLook(r.Palette)));
        var apron = GateApron(r);
        var bib = new ArrayMesh();
        var arrays = skin.Mesh.SurfaceGetArrays(skin.Mesh.GetSurfaceCount() - 1);
        arrays[(int)Mesh.ArrayType.Bones] = default;
        arrays[(int)Mesh.ArrayType.Weights] = default;
        var format = skin.Mesh.SurfaceGetFormat(skin.Mesh.GetSurfaceCount() - 1) & ~(Mesh.ArrayFormat.FormatBones | Mesh.ArrayFormat.FormatWeights);
        bib.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, null, format & ~(Mesh.ArrayFormat)((1 << (int)Mesh.ArrayType.Max) - 1));
        foreach (var mesh in new[] { bib, apron.Skirt, apron.Cap }) node.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = FigureMaterial() });
    }

    /// <summary>Thin sheets of cloth laid over a standing skinned mesh: every new vertex is a copy of a body vertex (its bones and the shader's data) moved and coloured.</summary>
    private sealed class Cloth
    {
        private readonly Godot.Collections.Array _body;
        private readonly Mesh.ArrayFormat _format;
        private readonly Vector3[] _at;
        private readonly List<(int A, int B, int C)> _trunk = new(), _head = new(), _arms = new();
        private readonly List<(Vector3 P, Vector3 Normal, Color C, int Source)> _verts = new();
        private readonly List<int> _index = new();

        /// <summary>The height of the head's or hair's top over (x, z); null beside it.</summary>
        public float? HairAt(float x, float z)
        {
            float? top = null;
            foreach (var (a, b, c) in _head)
            {
                var hit = Geometry3D.RayIntersectsTriangle(new Vector3(x, 3f, z), Vector3.Down, _at[a], _at[b], _at[c]);
                if (hit.VariantType != Variant.Type.Nil && (top == null || hit.AsVector3().Y > top)) top = hit.AsVector3().Y;
            }
            return top;
        }

        /// <summary>A copy of the upper arms' triangles <paramref name="off"/> outside them, in <paramref name="colour"/>.</summary>
        public void Sleeves(Color colour, float off)
        {
            var normals = _body[(int)Godot.Mesh.ArrayType.Normal].AsVector3Array();
            foreach (var (a, b, c) in _arms)
                foreach (int v in (ReadOnlySpan<int>)[a, b, c])
                {
                    _index.Add(_verts.Count);
                    _verts.Add((_at[v] + normals[v] * off, normals[v], colour, v));
                }
        }

        public Color ColourAt(int vertex) => _body[(int)Godot.Mesh.ArrayType.Color].AsColorArray()[vertex];

        public Cloth(ArrayMesh body)
        {
            _body = body.SurfaceGetArrays(0);
            _format = body.SurfaceGetFormat(0);
            _at = _body[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var bones = _body[(int)Mesh.ArrayType.Bones].AsInt32Array();
            var weights = _body[(int)Mesh.ArrayType.Weights].AsFloat32Array();
            var index = _body[(int)Mesh.ArrayType.Index].AsInt32Array();
            int per = bones.Length / _at.Length;
            int corners = index.Length > 0 ? index.Length : _at.Length;
            for (int t = 0; t + 2 < corners; t += 3)
            {
                int A(int k) => index.Length > 0 ? index[t + k] : t + k;
                int bone = DominantBone(bones, weights, A(0), per);
                if (bone == BoneHead) _head.Add((A(0), A(1), A(2)));
                for (int k = 0; k < 3; k++)
                    if (DominantBone(bones, weights, A(k), per) is BoneArmL or BoneArmR)
                    {
                        _arms.Add((A(0), A(1), A(2)));
                        break;
                    }
                if (bone < BoneArmL || bone >= BoneLegL && bone < BoneHead) _trunk.Add((A(0), A(1), A(2)));
            }
        }

        // the first of the body met going from 'from' along 'way', stood off by 'off'; nothing met (beside the body, between the legs):
        // at the depth of the body's vertex nearest the ray
        private (Vector3 At, int Source) Cast(Vector3 from, Vector3 way, float off)
        {
            float best = float.MaxValue;
            var found = (At: from, Source: _trunk[0].A);
            foreach (var (a, b, c) in _trunk)
            {
                var hit = Geometry3D.RayIntersectsTriangle(from, way, _at[a], _at[b], _at[c]);
                if (hit.VariantType == Variant.Type.Nil) continue;
                var p = hit.AsVector3();
                float d = from.DistanceSquaredTo(p);
                if (d >= best) continue;
                best = d;
                found = (p - way * off, a);
            }
            if (best < float.MaxValue) return found;
            foreach (var (a, _, _) in _trunk)
            {
                var to = _at[a] - from;
                float along = to.Dot(way), d = (to - way * along).LengthSquared() + along * along * 0.01f;
                if (d >= best) continue;
                best = d;
                found = (from + way * (along - off), a);
            }
            return found;
        }

        public (Vector3 At, int Source) Front(float x, float y, float off) => Cast(new Vector3(x, y, -1f), Vector3.Back, off);

        /// <summary>Round the trunk at height <paramref name="y"/>, 0 in front.</summary>
        public (Vector3 At, int Source) Around(float a, float y, float off)
        {
            var out_ = new Vector3(Mathf.Sin(a), 0f, -Mathf.Cos(a));
            return Cast(new Vector3(0f, y, 0f) + out_, -out_, off);
        }

        /// <summary>A grid of <paramref name="nu"/> by <paramref name="nv"/> quads with a back face <paramref name="thick"/> behind it;
        /// <paramref name="outward"/> zero: away from the body's upright axis.</summary>
        public void Sheet(int nu, int nv, Func<float, float, (Vector3 At, int Source)> at, Vector3 outward, Color colour, float thick = 0.004f)
        {
            var grid = new (Vector3 At, int Source)[nu + 1, nv + 1];
            for (int i = 0; i <= nu; i++)
                for (int k = 0; k <= nv; k++)
                    grid[i, k] = at((float)i / nu, (float)k / nv);
            Vector3 Out(Vector3 p) => outward != Vector3.Zero ? outward : (p with { Y = 0f }).LengthSquared() > 1e-6f ? (p with { Y = 0f }).Normalized() : Vector3.Up;
            int Add(Vector3 p, Vector3 n, int source)
            {
                _verts.Add((p, n, colour, source));
                return _verts.Count - 1;
            }
            // clockwise seen from 'n' is the front
            void Tri(int a, int b, int c, Vector3 n)
            {
                bool wrong = (_verts[b].P - _verts[a].P).Cross(_verts[c].P - _verts[a].P).Dot(n) > 0f;
                _index.Add(a); _index.Add(wrong ? c : b); _index.Add(wrong ? b : c);
            }
            for (int i = 0; i < nu; i++)
                for (int k = 0; k < nv; k++)
                    foreach (float side in thick > 0f ? new[] { 1f, -1f } : new[] { 1f })
                    {
                        Span<int> q = stackalloc int[4];
                        var n = Out((grid[i, k].At + grid[i + 1, k + 1].At) * 0.5f);
                        for (int c = 0; c < 4; c++)
                        {
                            var g = grid[i + (c & 1), k + (c >> 1)];
                            var on = Out(g.At);
                            q[c] = Add(g.At - on * (side < 0f ? thick : 0f), on * side, g.Source);
                        }
                        Tri(q[0], q[1], q[3], n * side);
                        Tri(q[0], q[3], q[2], n * side);
                    }
            if (thick <= 0f) return;
            // the four edges
            void Edge((Vector3 At, int Source) a, (Vector3 At, int Source) b, Vector3 n)
            {
                int p = Add(a.At, n, a.Source), q = Add(b.At, n, b.Source), r = Add(b.At - Out(b.At) * thick, n, b.Source), s = Add(a.At - Out(a.At) * thick, n, a.Source);
                Tri(p, q, r, n); Tri(p, r, s, n);
            }
            var mid = grid[nu / 2, nv / 2].At;
            Vector3 Away(Vector3 p) => (p - mid).Normalized();
            for (int i = 0; i < nu; i++)
            {
                Edge(grid[i, 0], grid[i + 1, 0], Away(grid[i, 0].At));
                Edge(grid[i, nv], grid[i + 1, nv], Away(grid[i, nv].At));
            }
            for (int k = 0; k < nv; k++)
            {
                Edge(grid[0, k], grid[0, k + 1], Away(grid[0, k].At));
                Edge(grid[nu, k], grid[nu, k + 1], Away(grid[nu, k].At));
            }
        }

        public ArrayMesh Built()
        {
            var mesh = new ArrayMesh();
            AddTo(mesh, bones: false);
            return mesh;
        }

        public void AddTo(ArrayMesh mesh, bool bones)
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Godot.Mesh.ArrayType.Max);
            for (int a = 0; a < (int)Godot.Mesh.ArrayType.Max; a++)
            {
                var from = _body[a];
                if (a == (int)Godot.Mesh.ArrayType.Index || from.VariantType == Variant.Type.Nil) continue;
                if (!bones && a is (int)Godot.Mesh.ArrayType.Bones or (int)Godot.Mesh.ArrayType.Weights) continue;
                arrays[a] = from.VariantType switch
                {
                    Variant.Type.PackedVector3Array => Copy(from.AsVector3Array()),
                    Variant.Type.PackedVector2Array => Copy(from.AsVector2Array()),
                    Variant.Type.PackedColorArray => Copy(from.AsColorArray()),
                    Variant.Type.PackedFloat32Array => Copy(from.AsFloat32Array()),
                    Variant.Type.PackedInt32Array => Copy(from.AsInt32Array()),
                    Variant.Type.PackedByteArray => Copy(from.AsByteArray()),
                    _ => throw new InvalidOperationException($"cloth: unknown vertex array {from.VariantType}"),
                };
            }
            arrays[(int)Godot.Mesh.ArrayType.Vertex] = _verts.Select(v => v.P).ToArray();
            arrays[(int)Godot.Mesh.ArrayType.Normal] = _verts.Select(v => v.Normal).ToArray();
            arrays[(int)Godot.Mesh.ArrayType.Color] = _verts.Select(v => v.C with { A = _body[(int)Godot.Mesh.ArrayType.Color].AsColorArray()[v.Source].A }).ToArray();
            arrays[(int)Godot.Mesh.ArrayType.Index] = _index.ToArray();
            var format = _format & ~(Godot.Mesh.ArrayFormat)((1 << (int)Godot.Mesh.ArrayType.Max) - 1);
            mesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, arrays, null, null, format);

            T[] Copy<T>(T[] from)
            {
                int stride = from.Length / _at.Length;
                var to = new T[_verts.Count * stride];
                for (int v = 0; v < _verts.Count; v++) Array.Copy(from, _verts[v].Source * stride, to, v * stride, stride);
                return to;
            }
        }
    }
}
