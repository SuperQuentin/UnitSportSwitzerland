using Godot;
using UnitSport.Avatar.Real;
using FaceGenome = UnitSport.Avatar.Face.FaceGenome;

namespace UnitSport.Avatar;

/// <summary>
/// The figure in the realistic styles (#309, docs/notes/avatar/realistic-people.md): the same look, bones and clothes, its body, head and
/// cloth from <see cref="RealBody"/> instead of tubes. What a garment lays over the body (a collar, a belt, a badge, a skirt, a hat) is drawn by
/// the same code as ever, on the real surface (<see cref="RealForm"/>, asked through <see cref="Physique"/>, <c>Torso</c> and <c>Head</c>).
/// </summary>
public static partial class HumanMeshBuilder
{
    /// <summary>How a figure is built for the realistic styles: <see cref="FigureLook.Real"/>.</summary>
    public const int RealNone = 0, RealFull = 1, RealLight = 2, RealFar = 3;

    [ThreadStatic] private static int? _realOverride;
    [ThreadStatic] private static RealMesh? _real;
    /// <summary>For the grip check: where the last realistic figure's vertices begin in its mesh, and the hand's part each is on.</summary>
    [ThreadStatic] private static (int From, Dictionary<int, int>? Parts) RealHands;

    /// <summary>The realistic figure of the style in use: none, the full one (Realistic+) or the light one (Realistic−).</summary>
    public static int RealFigures => _realOverride ?? RealPeople.Tier;

    /// <summary>
    /// Until it is disposed, this thread builds figures as Cartoon does, whatever the style: for a throwaway body whose boxes must be the same
    /// on every client (<see cref="Player.Rideable.HitBoxes"/>, #2983). Other threads build on as before.
    /// </summary>
    internal static CartoonScope Cartoon() => new();

    internal readonly struct CartoonScope : IDisposable
    {
        private readonly bool? _smooth;
        private readonly int? _tier;
        public CartoonScope()
        {
            (_smooth, _tier) = (_smoothOverride, _realOverride);
            (_smoothOverride, _realOverride) = (true, RealNone);
        }
        public void Dispose() => (_smoothOverride, _realOverride) = (_smooth, _tier);
    }

    /// <summary>One number for how a figure is built in the style in use (smooth, realistic): a figure kept by its look is a new one when it changes.</summary>
    public static int FigureDetail => DetailOf(SmoothFigures, RealFigures);

    /// <summary>The same for one figure: some are drawn as ever in the realistic styles too (<see cref="RealTier"/>).</summary>
    public static int DetailFor(HumanPalette palette) => DetailOf(SmoothFigures, RealTier(palette, RealFigures));

    internal static int DetailOf(bool smooth, int real) => (smooth ? 1 : 0) + 2 * real;

    // the bones RealBody weighs by are this figure's: a mismatch does not compile (a division by zero)
    private const int BonesMatch = 1 / (BoneTrunk == RealBody.Trunk0 && BoneArmL == RealBody.ArmL && BoneArmR == RealBody.ArmR
        && BoneLegL == RealBody.LegL && BoneLegR == RealBody.LegR && BoneHead == RealBody.HeadBone && BoneNeck == RealBody.NeckBone ? 1 : 0);

    /// <summary>Who is drawn as ever in every style: the visitors from far away and the fursuits (a costume's plush body, not a person's).</summary>
    private static int RealTier(HumanPalette p, int real) => real == RealNone || p.Fursuit != null || p.Appearance.Build == BodyBuild.Alien || !RealPeople.Ready ? RealNone : real;

    /// <summary>The realistic figure a look gets in the style in use.</summary>
    internal static int RealOf(in FigureLook look)
    {
        int real = RealTier(look.Palette, RealFigures);
        return real == RealNone || look.Finest == RealNone ? RealNone : Math.Max(real, look.Finest);
    }

    /// <summary>A pointing finger's reach from the wrist (<see cref="ApplyPoint"/>): the realistic hand is a real one's length.</summary>
    private static float PointReach(int real) => real != RealNone ? RealBody.PointReach : FingerReach;

    /// <summary>What a look's realistic figure is built from: the same <see cref="BodyLook"/> the classic one is, and how its cloth hangs.</summary>
    private static RealSpec SpecOf(in FigureLook look)
    {
        var p = look.Palette;
        var o = p.Outfit;
        var top = o[WearSlot.Top];
        var bottom = top is { CoversBottom: true } ? null : o[WearSlot.Bottom];
        var b = Patterned(Dress(p, o, top, bottom));
        var cover = CoverOf(o, look.Helmet, look.FullFace, look.Hat, p);
        var genome = b.Genome ?? FaceGenome.Preset(b.Face).WithSeed(FaceSeed(b));
        var (low, high) = genome.Code;
        bool racing = look.Pedalling && o.IsEmpty;
        var grip = look.Grip != GripId.None ? look.Grip : CarriedBag(look.Bag.Kind) ? GripId.Case : GripId.None;
        var trim = top is { } worn ? Cols.Of(worn) : default;
        var (collar, collarColour) = top?.Shape switch
        {
            GarmentShape.Polo => (RealBody.FoldedCollar, TintOf(top) != null ? trim.B : trim.C),
            GarmentShape.Dress => (RealBody.FoldedCollar, trim.B),
            GarmentShape.FieldJacket or GarmentShape.SpaceSuit => (RealBody.StandCollar, trim.B),
            GarmentShape.Hoodie => (RealBody.HoodDown, Shade(trim.A, 0.9f)),
            _ => (RealBody.NoCollar, Colors.White),
        };
        return new RealSpec
        {
            Collar = collar, CollarColour = collarColour,
            Build = (int)b.Build, Skin = b.Skin, Top = b.Top, Bottom = b.Bottom, Shoes = b.Shoes, Sole = b.Sole, Hair = NaturalHair(b.Hair), Eyes = b.Eyes,
            Legwear = b.Legwear, LegwearOver = b.LegwearOver, LegwearFrom = b.LegwearFrom,
            Gloves = b.PawGarment && grip != GripId.None ? null : b.Gloves, Fingerless = b.Fingerless, GloveFrom = b.GloveFrom,
            TopFrom = b.TopFrom, TopTo = b.TopTo, Waistband = b.Waistband, SleeveTo = b.SleeveTo, LegTo = racing ? 0.55f : p.SkiBoots ? Mathf.Min(b.LegTo, 1.72f) : b.LegTo, BootFrom = b.BootFrom,
            TopLoose = racing ? 0.15f : top?.Shape switch
            {
                null or GarmentShape.TShirt or GarmentShape.PrintTee or GarmentShape.HiVisVest => 1f,
                GarmentShape.Polo or GarmentShape.CroppedJacket or GarmentShape.Longsleeve => 0.85f,
                GarmentShape.Marcel or GarmentShape.CropTop or GarmentShape.Dress => 0.4f,
                GarmentShape.Corset => 0f,
                GarmentShape.Hoodie or GarmentShape.FieldJacket or GarmentShape.SpaceSuit => 1.8f,
                GarmentShape.Sweatshirt => 3f,
                GarmentShape.Robe => 1.2f,
                _ => 1f,
            },
            BottomLoose = racing ? 0.1f : top is { CoversBottom: true } ? (top.Shape == GarmentShape.SpaceSuit ? 1.6f : 0f) : bottom?.Shape switch
            {
                null or GarmentShape.Pants => 1f,
                GarmentShape.Shorts => 1.3f,
                GarmentShape.Cargo => 1.6f,
                _ => 0f,
            },
            // under a long skirt the thighs are never seen, and in a run they would come through it
            HideTo = top?.Shape == GarmentShape.Robe ? 0.80f : bottom?.Shape == GarmentShape.LongPleated ? 0.55f : 0f,
            Cuffed = top?.Shape is GarmentShape.Hoodie or GarmentShape.Sweatshirt or GarmentShape.FieldJacket or GarmentShape.SpaceSuit,
            HairName = cover == HairCover.Head ? null : HairOf(b.HairStyle, b.Build), UnderHat = cover == HairCover.Hat, Covered = cover == HairCover.Head,
            Helmet = look.FullFace ? RealBody.FullFaceHelmet : look.Helmet ? RealBody.CyclingHelmet : RealBody.NoHelmet, HelmetColour = p.Helmet,
            Shoe = o[WearSlot.Feet]?.Shape switch
            {
                GarmentShape.Sneakers => "sneaker",
                GarmentShape.MaryJanes => "maryjane",
                GarmentShape.CombatBoots => "combat",
                GarmentShape.PlatformBoots => "platform",
                _ => top?.Shape == GarmentShape.SpaceSuit ? "combat" : racing || b.Shoes.Luminance > 0.35f ? "sneaker" : "leather",
            },
            Age = look.Age > 0f ? look.Age : GreyHair(b.Hair) ? 0.8f : 0.1f, Body = look.Body, Head = look.Head, Legs = look.Legs, GenomeLow = low, GenomeHigh = high, Level = Mathf.Max(look.Real - 1, 0),
            GripL = HandGrip.Closes(grip, true) ? grip : GripId.None, GripR = HandGrip.Closes(grip, false) ? grip : GripId.None, Point = look.Point,
        };
    }

    /// <summary>One of the menu's two grey heads.</summary>
    private static bool GreyHair(Color c) => c == Appearance.HairColours[7] || c == Appearance.HairColours[8];

    /// <summary>The menu's natural hair colours as hair has them: a fair head is far greyer and darker than the drawn styles' yellow. Dyed ones stay.</summary>
    private static Color NaturalHair(Color c)
    {
        var all = Appearance.HairColours;
        return c == all[6] ? new Color("a58b61") : c == all[7] ? new Color("bdb097") : c == all[5] ? new Color("a45c30") : c == all[8] ? new Color("7f7e7c") : c;
    }

    /// <summary>The scanned-topology hair nearest a style; null: bald, or one of the two that stay as they were drawn (a mohawk, the punk beehive).</summary>
    private static string? HairOf(HairStyle style, BodyBuild build) => style switch
    {
        HairStyle.Spiky => "messy",
        HairStyle.Bob => build >= BodyBuild.Broad ? "short04" : "blunt",
        HairStyle.Ponytail => "ponytail01",
        HairStyle.Long => "long01",
        HairStyle.Short => "short02",
        HairStyle.Quiff => "short01",
        HairStyle.Shaggy => "shaggy",
        HairStyle.BluntBangs => "bangs",
        HairStyle.SideSwept => "bob02",
        HairStyle.Twintails => "braid01",
        HairStyle.Bun => "bun",
        _ => null,
    };

    /// <summary>A build's flesh as its realistic, dressed figure has it: what is laid on it is drawn from these and from its <see cref="Physique.Form"/>.</summary>
    private static Physique OnForm(RealForm f) => new(
        Crotch: f.TrunkAt(0f, 0f), Hip: f.TrunkAt(1f, 0f), HipBack: f.TrunkAt(1f, -Mathf.Pi / 2f), Waist: f.TrunkAt(2f, 0f), UnderBust: f.TrunkAt(2.5f, 0f),
        Chest: f.TrunkAt(3f, 0f), ChestFront: f.TrunkAt(3f, Mathf.Pi / 2f), ChestBack: f.TrunkAt(3f, -Mathf.Pi / 2f), Shoulder: f.TrunkAt(3.5f, 0f), Neck: f.Neck,
        ThighTop: f.LimbRadius(false, 0f), ThighMid: f.LimbRadius(false, 0.4f), Knee: f.LimbRadius(false, 1f), Calf: f.LimbRadius(false, 1.3f), Ankle: f.LimbRadius(false, 1.9f),
        Deltoid: f.LimbRadius(true, 0.1f), UpperArm: f.LimbRadius(true, 0.3f), Elbow: f.LimbRadius(true, 1f), Forearm: f.LimbRadius(true, 1.3f), Wrist: f.LimbRadius(true, 1.95f),
        Hand: 1f, Head: 1f) { Form = f };

    /// <summary>How far out of the leg's axis a skirt hangs over it: a real leg is not round, so its widest there.</summary>
    private static float LegClear(Physique shape, float t)
    {
        if (shape.Form is not { } form) return LegRadius(shape, t) + 0.014f;
        float most = 0f;
        for (int k = 0; k < 8; k++) most = Mathf.Max(most, form.LimbAt(false, t, Mathf.Tau * k / 8f));
        return most + 0.030f;
    }

    /// <summary>How far off the trunk a skirt hangs: a real hip swells over the thigh as it comes forward.</summary>
    private static float TrunkClear(Physique shape) => shape.Form == null ? 0.010f : 0.022f;

    /// <summary>
    /// How much a point of radius <paramref name="w"/> asks of a skirt's ring it lies <paramref name="past"/> beyond the reach of (negative: within);
    /// below 0 nothing. A real knee is round over the rings above and under it too, or it comes through between them.
    /// </summary>
    private static float Clearance(Physique shape, float w, float past) =>
        past <= 0f ? w : shape.Form == null || past >= w ? -1f : Mathf.Sqrt(w * w - past * past);

    /// <summary>The realistic figure in place of <see cref="AppendBody"/>'s tubes, and what of the look is still drawn over it.</summary>
    private static Fit AppendReal(MeshScratch s, BodyLook look, Rig r, RealMesh real, bool body, bool head, HairCover cover)
    {
        var fit = new Fit(r, OnForm(real.Form));
        if (HandPartLog != null) RealHands = (s.VertexCount, real.HandPart);
        s.Take(real);
        // a shirt that hangs over the waistband hides the belt
        if (body && look.Belt is { } belt && look.TopFrom >= look.Waistband - 0.13f)
            using (s.Resting(TrunkRest(r))) fit.Torso.Band(s, look.Waistband - 0.13f, look.Waistband, belt, inflate: 0.007f);
        if (head && cover != HairCover.Head && look.HairStyle is HairStyle.Mohawk or HairStyle.PunkBeehive)
            using (s.Resting(HeadRest(r))) fit.Head.Hair(s, look.HairStyle, look.Hair, look.Skin, cover);
        return fit;
    }

    /// <summary>A realistic figure baked into another mesh (a still, a bus's passengers): its lightest build, moved to <paramref name="rig"/> on the CPU.</summary>
    private static void AppendRealStill(MeshScratch s, in FigureLook look, in Rig rig, Vector3 wind)
    {
        var (figure, body, inverse) = Compose(look);
        var frames = new Transform3D[inverse.Length];
        Frames(rig, body, wind, frames);
        for (int i = 0; i < frames.Length; i++) frames[i] *= inverse[i];
        s.Bake(figure, frames, SkirtFloor(rig));
    }

    /// <summary>A band round a realistic limb: rings of its own section, bending with the cloth under them.</summary>
    private static void RealLimbBand(MeshScratch s, RealForm form, Vector3 root, Vector3 joint, Vector3 end, float t0, float t1, bool arm, float proud, Color colour)
    {
        t0 = Mathf.Clamp(t0, 0f, 2f);
        t1 = Mathf.Clamp(t1, 0f, 2f);
        if (t1 - t0 < 1e-3f) return;
        const int round = 16;
        var outward = root.X < 0f ? Vector3.Left : Vector3.Right;
        var pool = Rings;
        pool.Begin();
        int steps = Mathf.Max(1, Mathf.CeilToInt((t1 - t0) / 0.12f));
        for (int i = 0; i <= steps; i++)
        {
            float t = Mathf.Lerp(t0, t1, (float)i / steps);
            var axis = (t < 1f ? joint - root : end - joint).Normalized();
            var side = (outward - axis * outward.Dot(axis)).Normalized();
            var front = (Vector3.Back - axis * axis.Z).Normalized();
            var c = Along(root, joint, end, t);
            var ring = pool.Ring(round);
            for (int k = 0; k < round; k++)
            {
                float a = Mathf.Tau * k / round;
                ring[k] = c + (side * Mathf.Cos(a) + front * Mathf.Sin(a)) * (form.LimbAt(arm, t, a) + proud);
            }
            pool.Sections.Add(ring);
        }
        s.Soft = s.Weigher != null ? p => RealBody.LimbBones(p, arm) : null;
        s.Loft(pool.Sections, pool.Fill(colour), colour, averaged: true);
        s.Soft = null;
    }
}
