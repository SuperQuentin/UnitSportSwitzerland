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
    internal sealed record GateRole(string Name, float Scale, HumanPalette Palette, FaceExpression[] Moods, int White = 0);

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

    private static readonly Dictionary<(FigureLook, string), FigureSkin> FilmSkins = new();

    /// <summary>
    /// The skin of <paramref name="look"/> for the film, built once: with <paramref name="role"/>'s white hair streaks, and the
    /// Collector's hide painted into its vertex colours (it is drawn by <see cref="CollectorMaterial"/>).
    /// </summary>
    internal static FigureSkin FilmSkin(FigureLook look, GateRole? role)
    {
        if (FilmSkins.TryGetValue((look, role?.Name ?? ""), out var done)) return done;
        var skin = Skin(look);
        if (role is { White: > 0 } || role?.Palette.Fursuit != null)
            skin = new FigureSkin
            {
                Look = skin.Look, Mesh = role.Palette.Fursuit != null ? CollectorHide(skin) : Streaked(role, skin.Mesh),
                BindInverse = skin.BindInverse, Body = skin.Body, Thin = skin.Thin, Flutters = skin.Flutters,
            };
        return FilmSkins[(look, role?.Name ?? "")] = skin;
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
    internal static Transform3D FilmPose(SkinnedFigure f, ReadOnlySpan<Vector3> j, float idle, Vector3 blade = default)
    {
        if (f.Skin is not { } skin) return Transform3D.Identity;
        var rig = new Rig(j[0], j[1], j[2], j[3], j[4], j[5], j[6], j[7], j[8], j[9], j[10], j[11],
            j[12], j[13], j[14], j[15], j[16], j[17], j[18], j[19], TorsoLean: 0f);
        var frames = (_frames ??= new Transform3D[MaxBones]).AsSpan(0, skin.BoneCount);
        Frames(rig, skin.Body, Vector3.Zero, frames, skin.Body.Tail != null ? new TailSway(0f, 0f, 0f, idle, 0f) : default);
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
