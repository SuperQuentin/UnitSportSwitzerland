using Godot;
using FaceGenome = UnitSport.Avatar.Face.FaceGenome;

namespace UnitSport.Avatar;

/// <summary>A figure's build (#394): one skeleton, different flesh on it. Replicated in <see cref="Appearance"/>: append only.</summary>
public enum BodyBuild
{
    Slim = 0,
    Curvy = 1,
    /// <summary>Masculine, athletic: wide shoulders and chest, narrow hips, square jaw.</summary>
    Broad = 2,
    /// <summary>Masculine and slim: flat chest, straight waist, square jaw.</summary>
    Lean = 3,
    /// <summary>Masculine and heavy: thick waist and neck, big arms.</summary>
    Stocky = 4,
    /// <summary>#880: a visitor from far away: thin limbs, narrow shoulders, a big domed head with a small pointed chin, no ears (<see cref="Aliens"/>).</summary>
    Alien = 5,
}

/// <summary>Hair drawn over the head's crown (#394). Replicated in <see cref="Appearance"/>: append only.</summary>
public enum HairStyle
{
    None = 0,
    Spiky = 1,
    Bob = 2,
    Ponytail = 3,
    Long = 4,
    /// <summary>A crew cut: the cap only, short at the front.</summary>
    Short = 5,
    /// <summary>A quiff: short sides, the front swept up and forward.</summary>
    Quiff = 6,
    /// <summary>Shaggy: short locks falling all round, over the ears and the brow.</summary>
    Shaggy = 7,
    /// <summary>A mohawk: a crest of spikes front to back, the sides shaved.</summary>
    Mohawk = 8,
    /// <summary>Long and straight with a blunt fringe cut straight across the brow.</summary>
    BluntBangs = 9,
    /// <summary>Chin length, a long fringe swept over one eye.</summary>
    SideSwept = 10,
    /// <summary>Two tails high on the sides, and a fringe.</summary>
    Twintails = 11,
    /// <summary>Hair tied in a bun at the back of the crown, a short fringe.</summary>
    Bun = 12,
    /// <summary>#2555: a blunt fringe straight across the brows, short sides, teased crown rising to a topknot at the back.</summary>
    PunkBeehive = 13,
}

/// <summary>
/// Who a figure is, as opposed to what it wears (#394): build, face, eye colour, skin tone, hair
/// style and hair colour. A player chooses it in the Character menu (<c>GameSettings.AppearanceBits</c>) and it replicates
/// packed in one int (<c>FootPlayer.AppearanceBits</c>); everyone else gets one from a seed.
/// Indices into <see cref="SkinTones"/>, <see cref="EyeColours"/> and <see cref="HairColours"/>:
/// append to those tables only, a packed value must mean the same figure on every peer.
/// </summary>
public readonly record struct Appearance(BodyBuild Build, int Face, int Eyes, int Skin, HairStyle Hair, int HairColour)
{
    public static readonly Color[] SkinTones =
    {
        new("f5dbc7"), new("edc7a8"), new("e6bd9e"), new("cc9970"), new("bd9466"), new("946647"), new("6b4730"), new("4d3324"),
        // #880: the aliens' (Aliens): green, grey, violet, teal
        new("8fd16a"), new("bcbab2"), new("ad8fe0"), new("5cc8bc"),
    };

    /// <summary>What the Character menu shows for each <see cref="SkinTones"/> entry (same order).</summary>
    public static readonly string[] SkinNames =
        { "Tone 1", "Tone 2", "Tone 3", "Tone 4", "Tone 5", "Tone 6", "Tone 7", "Tone 8", "Alien green", "Alien grey", "Alien violet", "Alien teal" };

    /// <summary>The human tones and builds, the first of each table: what a seed draws from (<see cref="ForSeed"/>), so an added alien one changes nobody's seeded figure.</summary>
    public const int HumanSkins = 8, HumanBuilds = 5;

    public static readonly Color[] EyeColours =
    {
        new("6b3e1f"), new("3a78d8"), new("3f8f4a"), new("8e4fd8"), new("d83a5c"), new("d8a83a"), new("8a9aa8"), new("1a1a1a"),
    };

    public static readonly Color[] HairColours =
    {
        new("15100e"), new("3a2416"), new("6b4428"), new("8a3a1c"), new("c81e14"), new("d8732a"),
        new("d8b860"), new("e8e2cf"), new("8a8a8a"), new("33b8bc"), new("1f6fbf"), new("e86aa8"),
    };

    /// <summary>What the Character menu shows for each <see cref="EyeColours"/> entry (same order).</summary>
    public static readonly string[] EyeNames = { "Brown", "Blue", "Green", "Violet", "Red", "Amber", "Grey", "Black" };

    /// <summary>What the Character menu shows for each <see cref="HairColours"/> entry (same order).</summary>
    public static readonly string[] HairColourNames =
        { "Black", "Dark brown", "Brown", "Auburn", "Red", "Ginger", "Blonde", "Platinum", "Grey", "Teal", "Blue", "Pink" };

    public static readonly int Builds = Enum.GetValues<BodyBuild>().Length;
    public static readonly int HairStyles = Enum.GetValues<HairStyle>().Length;

    public Color SkinColour => SkinTones[Mathf.PosMod(Skin, SkinTones.Length)];
    public Color EyeColour => EyeColours[Mathf.PosMod(Eyes, EyeColours.Length)];
    public Color HairTint => HairColours[Mathf.PosMod(HairColour, HairColours.Length)];

    /// <summary>The one int it is saved and replicated as (<see cref="AppearanceCode"/>: the bit layout, unit tested).</summary>
    public int Pack() => new AppearanceCode((int)Build, Face, Eyes, Skin, (int)Hair, HairColour).Pack();

    /// <summary>A packed value back, or null when it was never set.</summary>
    public static Appearance? Unpack(int bits) => AppearanceCode.Unpack(bits) is not { } c ? null : new(
        (BodyBuild)Mathf.Clamp(c.Build, 0, Builds - 1), c.Face, c.Eyes, c.Skin,
        (HairStyle)Mathf.Clamp(c.Hair, 0, HairStyles - 1), c.HairColour);

    /// <summary>An alien figure in one line (#880, <see cref="Aliens"/>): the alien build, bald, an alien skin and face.</summary>
    public static Appearance Alien(int skin = Aliens.Green, int face = Aliens.VisitorFace, int eyes = 3) => Aliens.Look(skin, face, eyes);

    /// <summary>An alien's skin (<see cref="SkinTones"/> past the human ones) or build.</summary>
    public bool IsAlien => Build == BodyBuild.Alien || Mathf.PosMod(Skin, SkinTones.Length) >= HumanSkins;

    /// <summary>
    /// A figure for someone who never chose one (an NPC, a ghost runner, a player with default
    /// settings), different for each <paramref name="seed"/> and the same on every peer.
    /// </summary>
    public static Appearance ForSeed(int seed)
    {
        uint h = (uint)seed * 2654435761u;
        int Next(int n) { h = h * 1103515245u + 12345u; return (int)(h >> 16) % n; }
        var build = (BodyBuild)Next(HumanBuilds);
        bool masc = build >= BodyBuild.Broad;
        // the preset faces (FaceGenome), the #657 ones too; the draw advances the same whatever the count
        ReadOnlySpan<int> faces = masc ? [5, 6, 7, 1, 2, 9, 11, 15] : [0, 1, 2, 3, 4, 8, 9, 10, 12, 13, 14];
        ReadOnlySpan<HairStyle> hairs = masc
            ? [HairStyle.Short, HairStyle.Quiff, HairStyle.Shaggy, HairStyle.Spiky, HairStyle.Mohawk, HairStyle.Long, HairStyle.Bun]
            : [HairStyle.Bob, HairStyle.Ponytail, HairStyle.Long, HairStyle.BluntBangs, HairStyle.SideSwept, HairStyle.Twintails, HairStyle.Bun, HairStyle.Spiky];
        int face = faces[Next(faces.Length)];
        var hair = hairs[Next(hairs.Length)];
        // natural colours mostly, a dyed one now and then
        int hairColour = Next(10) < 8 ? Next(9) : 9 + Next(3);
        return new Appearance(build, face, Next(EyeColours.Length), Next(HumanSkins), hair, hairColour);
    }

    public static readonly Appearance Default = new(BodyBuild.Slim, 1, 0, 2, HairStyle.Bob, 2);

    // what each rider chose, by the rider index palettes are made from (HumanPalette.ForRider): a
    // ride's visual is built from that index alone, so it finds its rider's figure here
    private static readonly Dictionary<int, Appearance> Chosen = new();

    /// <summary>
    /// Records what <paramref name="rider"/> chose (<c>FootPlayer.AppearanceBits</c>), or forgets
    /// it when <paramref name="bits"/> is unset; on every peer, before anything of theirs is drawn.
    /// </summary>
    public static void Register(int rider, int bits)
    {
        if (Unpack(bits) is { } a) Chosen[rider] = a;
        else Chosen.Remove(rider);
    }

    /// <summary>The figure of <paramref name="rider"/>: the one they chose, else the one from their seed.</summary>
    public static Appearance For(int rider) => Chosen.TryGetValue(rider, out var a) ? a : ForSeed(rider);
}

/// <summary>
/// The flesh of a build: half-widths and radii in metres at the body's landmarks (#394). The bone
/// lengths are the skeleton's and shared by every build, so the gait, the IK, the dances and every
/// seat are the same for all of them; only what is drawn round the bones changes.
/// </summary>
public readonly record struct Physique(
    float Crotch, float Hip, float HipBack, float Waist, float UnderBust,
    float Chest, float ChestFront, float ChestBack, float Shoulder, float Neck,
    float ThighTop, float ThighMid, float Knee, float Calf, float Ankle,
    float Deltoid, float UpperArm, float Elbow, float Forearm, float Wrist,
    float Hand, float Head, float Jaw = 0f, float Dome = 0f, float Fat = 1f, int Fur = 0)
{
    /// <summary>A realistic figure's own surface (#309), which the clothes' details are then laid on; null: the classic figure's tubes.</summary>
    public Real.RealForm? Form { get; init; }

    /// <summary>
    /// The flesh of a figure in a fursuit (#2178): the build under it inflated by the suit's own build
    /// (padded, chubby, slim) and its belly, the head of its type (<see cref="Fur"/> 1-3: a table of
    /// <c>Head</c>) at its size, the paws larger. <c>Fat</c> deepens the trunk front to back (the key
    /// depths are not in the table). A null suit is <see cref="Of(BodyBuild)"/>.
    /// </summary>
    public static Physique Of(BodyBuild build, Fursuit? suit)
    {
        if (suit == null) return Of(build);
        // a plush, neutral body for every appearance build: no waist pinch, no bust, thick round limbs (a costume, not a person)
        var p = new Physique(
            Crotch: 0.130f, Hip: 0.150f, HipBack: 0.112f, Waist: 0.146f, UnderBust: 0.150f,
            Chest: 0.150f, ChestFront: 0.112f, ChestBack: 0.102f, Shoulder: 0.152f, Neck: 0.078f,
            ThighTop: 0.100f, ThighMid: 0.092f, Knee: 0.072f, Calf: 0.074f, Ankle: 0.054f,
            Deltoid: 0.068f, UpperArm: 0.062f, Elbow: 0.052f, Forearm: 0.056f, Wrist: 0.046f,
            Hand: 1.35f, Head: 1f);
        // (trunk width, trunk depth, limb radius)
        var (wide, deep, limb) = suit.Build switch
        {
            FursuitBuild.Padded => (1.10f, 1.10f, 1.10f),
            FursuitBuild.Chubby => (1.24f, 1.30f, 1.18f),
            FursuitBuild.Slim => (0.90f, 0.88f, 0.90f),
            _ => (1f, 1f, 1f),
        };
        deep *= suit.Factor(Fursuit.Tune.Belly, 0.3f);
        float shoulder = 1f + (wide - 1f) * 0.5f;
        float head = suit.Head switch { FursuitHead.Toonie => 2.1f, FursuitHead.SemiReal => 1.65f, _ => 2.0f } * suit.Factor(Fursuit.Tune.HeadSize, 0.3f);
        return p with
        {
            Crotch = p.Crotch * wide, Hip = p.Hip * wide, HipBack = p.HipBack * deep, Waist = p.Waist * wide,
            UnderBust = p.UnderBust * wide, Chest = p.Chest * wide, ChestFront = p.ChestFront * deep, ChestBack = p.ChestBack * deep,
            Shoulder = p.Shoulder * shoulder, Neck = p.Neck * limb,
            ThighTop = p.ThighTop * limb, ThighMid = p.ThighMid * limb, Knee = p.Knee * limb, Calf = p.Calf * limb, Ankle = p.Ankle * limb,
            Deltoid = p.Deltoid * limb, UpperArm = p.UpperArm * limb, Elbow = p.Elbow * limb, Forearm = p.Forearm * limb, Wrist = p.Wrist * limb,
            Hand = p.Hand * suit.Factor(Fursuit.Tune.PawSize, 0.35f), Head = head, Jaw = 0f, Dome = 0f,
            // a round belly: the trunk's front-to-back depth, the keys' own values times this
            Fat = 1.7f * deep, Fur = 1 + (int)suit.Head,
        };
    }

    public static Physique Of(BodyLook look) => Of(look.Build, look.Suit);

    public static Physique Of(BodyBuild build) => build switch
    {
        // #880: slight and narrow, long hands, a big head (Dome: wide over the brow, a small pointed chin)
        BodyBuild.Alien => new(
            Crotch: 0.100f, Hip: 0.118f, HipBack: 0.082f, Waist: 0.094f, UnderBust: 0.102f,
            Chest: 0.112f, ChestFront: 0.072f, ChestBack: 0.066f, Shoulder: 0.128f, Neck: 0.034f,
            ThighTop: 0.068f, ThighMid: 0.058f, Knee: 0.041f, Calf: 0.043f, Ankle: 0.028f,
            Deltoid: 0.043f, UpperArm: 0.037f, Elbow: 0.029f, Forearm: 0.032f, Wrist: 0.023f,
            Hand: 1.06f, Head: 1.38f, Dome: 1f),
        BodyBuild.Lean => new(
            Crotch: 0.112f, Hip: 0.130f, HipBack: 0.084f, Waist: 0.118f, UnderBust: 0.132f,
            Chest: 0.146f, ChestFront: 0.084f, ChestBack: 0.080f, Shoulder: 0.172f, Neck: 0.052f,
            ThighTop: 0.082f, ThighMid: 0.074f, Knee: 0.053f, Calf: 0.056f, Ankle: 0.037f,
            Deltoid: 0.062f, UpperArm: 0.050f, Elbow: 0.039f, Forearm: 0.044f, Wrist: 0.031f,
            Hand: 1.04f, Head: 1.05f, Jaw: 1f),
        BodyBuild.Stocky => new(
            Crotch: 0.128f, Hip: 0.152f, HipBack: 0.100f, Waist: 0.158f, UnderBust: 0.166f,
            Chest: 0.168f, ChestFront: 0.108f, ChestBack: 0.096f, Shoulder: 0.180f, Neck: 0.066f,
            ThighTop: 0.100f, ThighMid: 0.090f, Knee: 0.062f, Calf: 0.066f, Ankle: 0.043f,
            Deltoid: 0.070f, UpperArm: 0.063f, Elbow: 0.048f, Forearm: 0.054f, Wrist: 0.036f,
            Hand: 1.12f, Head: 1.02f, Jaw: 1f),
        BodyBuild.Curvy => new(
            Crotch: 0.125f, Hip: 0.168f, HipBack: 0.112f, Waist: 0.100f, UnderBust: 0.112f,
            Chest: 0.132f, ChestFront: 0.112f, ChestBack: 0.074f, Shoulder: 0.140f, Neck: 0.044f,
            ThighTop: 0.096f, ThighMid: 0.084f, Knee: 0.052f, Calf: 0.057f, Ankle: 0.033f,
            Deltoid: 0.050f, UpperArm: 0.044f, Elbow: 0.033f, Forearm: 0.038f, Wrist: 0.026f,
            Hand: 0.92f, Head: 1.08f),
        BodyBuild.Broad => new(
            Crotch: 0.118f, Hip: 0.140f, HipBack: 0.090f, Waist: 0.132f, UnderBust: 0.150f,
            Chest: 0.170f, ChestFront: 0.096f, ChestBack: 0.090f, Shoulder: 0.182f, Neck: 0.058f,
            ThighTop: 0.090f, ThighMid: 0.081f, Knee: 0.058f, Calf: 0.063f, Ankle: 0.040f,
            Deltoid: 0.072f, UpperArm: 0.058f, Elbow: 0.044f, Forearm: 0.050f, Wrist: 0.034f,
            Hand: 1.08f, Head: 1.05f, Jaw: 1f),
        _ => new(
            Crotch: 0.110f, Hip: 0.138f, HipBack: 0.092f, Waist: 0.106f, UnderBust: 0.120f,
            Chest: 0.136f, ChestFront: 0.086f, ChestBack: 0.076f, Shoulder: 0.150f, Neck: 0.046f,
            ThighTop: 0.082f, ThighMid: 0.073f, Knee: 0.050f, Calf: 0.053f, Ankle: 0.034f,
            Deltoid: 0.054f, UpperArm: 0.047f, Elbow: 0.036f, Forearm: 0.040f, Wrist: 0.028f,
            Hand: 0.97f, Head: 1.08f),
    };
}

/// <summary>
/// What a figure looks like, resolved (#394): build, skin, face, hair, and where its clothes start
/// and end along the body. The clothes (<c>HumanMeshBuilder.Clothing.cs</c>) turn an outfit into
/// one of these, then add what does not follow the skin (collars, skirts, buckles…). Lengths run
/// along the body: <c>Spine</c> from the crotch (0) through hip (1), waist (2) and chest (3) to the
/// neck (4); <c>Arm</c> from the shoulder (0) through the elbow (1) to the wrist (2); <c>Leg</c>
/// from the hip (0) through the knee (1) to the ankle (2).
/// </summary>
public readonly record struct BodyLook(BodyBuild Build, Color Skin)
{
    public Color Top { get; init; } = new(0.85f, 0.24f, 0.20f);
    public Color Bottom { get; init; } = new(0.16f, 0.17f, 0.20f);
    public Color Shoes { get; init; } = new(0.92f, 0.92f, 0.90f);
    public Color Sole { get; init; } = new(0.16f, 0.16f, 0.17f);
    /// <summary>Tights or stockings from <see cref="LegwearFrom"/> to the shoes; null: bare legs.</summary>
    public Color? Legwear { get; init; }
    /// <summary>Leg: where the legwear starts (0: at the hip, 0.45: a thigh-high, 1.1: a knee sock).</summary>
    public float LegwearFrom { get; init; }
    /// <summary>The legwear is drawn over the bare leg rather than as it (a pattern with holes: fishnet, lace).</summary>
    public bool LegwearOver { get; init; }
    public Color? Gloves { get; init; }
    public bool Fingerless { get; init; } = true;
    public Color? Belt { get; init; }
    public Color Hair { get; init; } = new(0.20f, 0.13f, 0.08f);
    public HairStyle HairStyle { get; init; }
    public int Face { get; init; }
    /// <summary>A face of its own instead of preset <see cref="Face"/> (#657): a seeded one (<see cref="FaceGenome.ForSeed"/>).</summary>
    public FaceGenome? Genome { get; init; }
    /// <summary>The iris, whatever the face (the atlas keys it, the shader paints it).</summary>
    public Color Eyes { get; init; } = new(0.35f, 0.22f, 0.12f);
    /// <summary>Cloth patterns (<see cref="Finish"/>: Checker, Stripes, Studs, Tartan, Fishnet…) on the top, the bottom and the legwear.</summary>
    public Finish TopPattern { get; init; }
    public Finish BottomPattern { get; init; }
    public Finish LegPattern { get; init; }
    /// <summary>Spine: where the top's hem is (above the waist, 2.5: a crop top).</summary>
    public float TopFrom { get; init; } = 1.75f;
    /// <summary>Spine: where the top stops at the top (4: the neck, 3.1: strapless).</summary>
    public float TopTo { get; init; } = 4f;
    /// <summary>Spine: the bottom's waistband.</summary>
    public float Waistband { get; init; } = 2.0f;
    /// <summary>Arm: the sleeve's end (0: sleeveless, 2: to the wrist).</summary>
    public float SleeveTo { get; init; } = 0.45f;
    /// <summary>Arm: where gloves start (past 2: none).</summary>
    public float GloveFrom { get; init; } = 2.5f;
    /// <summary>Leg: the bottom's hem (0.3 shorts, 2 trousers to the ankle).</summary>
    public float LegTo { get; init; } = 0.35f;
    /// <summary>Leg: the top of the boots (2: shoes only).</summary>
    public float BootFrom { get; init; } = 1.9f;
    /// <summary>Sole thickness, 1 a trainer's.</summary>
    public float Platform { get; init; } = 1f;
    /// <summary>The fursuit worn over the figure (#2178), or null: <see cref="Skin"/> is its main colour then, the head its own, no hair or human ears.</summary>
    public Fursuit? Suit { get; init; }
    /// <summary>Mittens (no gloves worn) and feetpaws (no shoes worn) of the suit; the pads are its pads colour.</summary>
    public bool FurHands { get; init; }
    /// <summary>The pink paw gloves are worn: closed on a handle their fist is the hand, so the wearer's own is not drawn under it (#2546).</summary>
    public bool PawGarment { get; init; }
    /// <summary>The wearer's own skin under a suit's paws (#2178): the human hands drawn inside them, shown when a paw comes off.</summary>
    public Color? HandSkin { get; init; }
    public bool FurFeet { get; init; }

    /// <summary>A plain figure of <paramref name="a"/>: no clothes picked, the default jersey, shorts and shoes.</summary>
    public static BodyLook Of(Appearance a) => new(a.Build, a.SkinColour)
    {
        Face = a.Face, Eyes = a.EyeColour, HairStyle = a.Hair, Hair = a.HairTint,
    };
}

/// <summary>What sits on the head, so the hair goes under it (#394).</summary>
public enum HairCover
{
    /// <summary>Nothing on the head.</summary>
    None,
    /// <summary>Something that sits on the hair (cat ears, a party hat): the whole style, its cap a little thicker.</summary>
    Worn,
    /// <summary>A hat or helmet: no spikes, crest, quiff, bun or tails through it; fringe and long hair still show.</summary>
    Hat,
    /// <summary>Something over the whole head (a pumpkin): no hair, no face.</summary>
    Head,
}

public static partial class HumanMeshBuilder
{
    /// <summary>A figure drawn straight from a look, for the preview (#394).</summary>
    public static ArrayMesh BuildBody(BodyLook look, HumanPose pose = HumanPose.Standing, ArrayMesh? into = null)
    {
        var scratch = ScratchFor(into);
        using (scratch.Smoothing(SmoothFigures)) AppendBody(scratch, look, RigFor(pose));
        return into == null ? scratch.Build() : scratch.BuildInto(into);
    }

    /// <summary>A look mid-stride (<see cref="BuildStride"/>'s gait), for the preview.</summary>
    public static ArrayMesh BuildBodyStride(BodyLook look, float speed, float phase, ArrayMesh? into = null)
    {
        var scratch = ScratchFor(into);
        using (scratch.Smoothing(SmoothFigures)) AppendBody(scratch, look, GaitRig(speed, phase));
        return into == null ? scratch.Build() : scratch.BuildInto(into);
    }

    // a colour carrying the pixel face's finish id in its alpha (the clothes' Garments.Fx convention)
    private static Color FaceMark(Color eyes) => new(eyes.R, eyes.G, eyes.B, 1f - (int)Finish.Face / 255f);

    // where a face's blink and glances start (#657): from the look, so two figures side by side in
    // one mesh (a bus's passengers) blink apart, and a figure rebuilt every frame keeps its rhythm
    private static int FaceSeed(BodyLook look) =>
        (int)((uint)look.Eyes.ToRgba32() * 2654435761u >> 24 ^ (uint)look.Skin.ToRgba32() * 40503u >> 24
            ^ (uint)look.Hair.ToRgba32() * 2246822519u >> 24 ^ (uint)look.Top.ToRgba32() * 3266489917u >> 24) & 0xFF;

    /// <summary>
    /// Everything a dressed figure's clothes need to know about the body under them: the trunk's
    /// surface, the head's, the build. Built once per figure, no allocation.
    /// </summary>
    private readonly struct Fit
    {
        public readonly Rig Rig;
        public readonly Physique Shape;
        public readonly Torso Torso;
        public readonly Head Head;
        public readonly Vector3 Side;

        public Fit(Rig rig, Physique shape)
        {
            Rig = rig;
            Shape = shape;
            Torso = new Torso(rig, Shape);
            Side = (rig.ShoulderR - rig.ShoulderL).Normalized();
            Head = new Head(rig, Side, Shape.Head, Shape.Jaw, Shape.Dome, Shape.Fur, Shape.Form);
        }
    }

    // ---- rest maps (#724): where each bit of a posed figure is when it stands at rest, for the
    // clothes' patterns (MeshScratch.Rest), so they ride on the cloth instead of the body moving
    // through them

    // the standing figure every pose is taken back to; built on first use, not from another
    // partial's statics (#221)
    private static Rig? _restRig;
    private static Rig RestRig => _restRig ??= RigFor(HumanPose.Standing);

    /// <summary>
    /// A frame on the bone <paramref name="a"/>→<paramref name="b"/>: origin at <paramref name="a"/>,
    /// Y along the bone, X <paramref name="hint"/> made square to it, turning smoothly toward
    /// <paramref name="fallback"/> as the bone comes within 30° of the hint (an arm raised sideways).
    /// </summary>
    private static Transform3D BoneFrame(Vector3 a, Vector3 b, Vector3 hint, Vector3 fallback)
    {
        var y = b - a;
        y = y.LengthSquared() > 1e-10f ? y.Normalized() : Vector3.Up;
        var x = hint - y * hint.Dot(y);
        var f = fallback - y * fallback.Dot(y);
        x += f * (1f - Mathf.Min(x.Length() * 2f, 1f));
        if (x.LengthSquared() < 1e-8f) x = y.Cross(Mathf.Abs(y.Z) < 0.9f ? Vector3.Back : Vector3.Right);
        x = x.Normalized();
        return new Transform3D(new Basis(x, y, x.Cross(y)), a);
    }

    /// <summary>The rigid motion taking a posed bone back to the same bone at rest.</summary>
    private static Transform3D BoneRest(Vector3 a, Vector3 b, Vector3 hint, Vector3 fallback,
        Vector3 restA, Vector3 restB, Vector3 restHint, Vector3 restFallback) =>
        BoneFrame(restA, restB, restHint, restFallback) * BoneFrame(a, b, hint, fallback).AffineInverse();

    /// <summary>Two bones meeting at a joint (a limb), split at the joint's mitre and blended over <paramref name="blend"/> metres.</summary>
    private static MeshScratch.RestMap TwoBoneRest(Vector3 root, Vector3 joint, Vector3 end, Vector3 hint, Vector3 fallback,
        Vector3 restRoot, Vector3 restJoint, Vector3 restEnd, Vector3 restHint, Vector3 restFallback, float blend)
    {
        var mitre = (joint - root).Normalized() + (end - joint).Normalized();
        if (mitre.LengthSquared() < 1e-8f) mitre = end - joint;
        return new MeshScratch.RestMap(
            BoneRest(root, joint, hint, fallback, restRoot, restJoint, restHint, restFallback),
            BoneRest(joint, end, hint, fallback, restJoint, restEnd, restHint, restFallback),
            joint, mitre.Normalized(), blend);
    }

    private static Vector3 ShoulderLine(in Rig r) => (r.ShoulderR - r.ShoulderL).Normalized();
    private static Vector3 TrunkUp(in Rig r) => (r.Neck - r.Hip).Normalized();
    private static Vector3 TrunkFwd(in Rig r) => ShoulderLine(r).Cross(TrunkUp(r));

    /// <summary>The trunk: hips to waist, waist to neck.</summary>
    private static MeshScratch.RestMap TrunkRest(in Rig r)
    {
        var q = RestRig;
        // forward as the fallback: the trunk never lies along its own shoulder line
        return TwoBoneRest(r.Hip, r.Waist, r.Neck, ShoulderLine(r), TrunkFwd(r), q.Hip, q.Waist, q.Neck, ShoulderLine(q), TrunkFwd(q), 0.08f)
            with { Part = PartTrunk };
    }

    /// <summary>An arm, shoulder to wrist (and the hand, on the forearm).</summary>
    private static MeshScratch.RestMap ArmRest(in Rig r, bool left)
    {
        var q = RestRig;
        return left
            ? TwoBoneRest(r.ShoulderL, r.ElbowL, r.WristL, ShoulderLine(r), TrunkUp(r), q.ShoulderL, q.ElbowL, q.WristL, ShoulderLine(q), TrunkUp(q), 0.04f)
                with { Part = PartArmL }
            : TwoBoneRest(r.ShoulderR, r.ElbowR, r.WristR, ShoulderLine(r), TrunkUp(r), q.ShoulderR, q.ElbowR, q.WristR, ShoulderLine(q), TrunkUp(q), 0.04f)
                with { Part = PartArmR };
    }

    /// <summary>A leg from free joints (a cyclist's too), hip to ankle, <paramref name="side"/> across the figure.</summary>
    private static MeshScratch.RestMap LegRest(Vector3 hip, Vector3 knee, Vector3 ankle, Vector3 side, bool left)
    {
        var q = RestRig;
        var (rh, rk, ra) = left ? (q.HipL, q.KneeL, q.AnkleL) : (q.HipR, q.KneeR, q.AnkleR);
        return TwoBoneRest(hip, knee, ankle, side, Vector3.Back, rh, rk, ra, ShoulderLine(q), Vector3.Back, 0.05f)
            with { Part = left ? PartLegL : PartLegR };
    }

    /// <summary>A foot, ankle to toe.</summary>
    private static MeshScratch.RestMap FootRest(Vector3 ankle, Vector3 toe, Vector3 side, bool left)
    {
        var q = RestRig;
        var (ra, rt) = left ? (q.AnkleL, q.ToeL) : (q.AnkleR, q.ToeR);
        return MeshScratch.RestMap.Rigid(BoneRest(ankle, toe, side, Vector3.Up, ra, rt, ShoulderLine(q), Vector3.Up), left ? PartFootL : PartFootR);
    }

    /// <summary>The head and the neck under it.</summary>
    private static MeshScratch.RestMap HeadRest(in Rig r)
    {
        var q = RestRig;
        return MeshScratch.RestMap.Rigid(BoneRest(r.HeadBase, r.HeadTop, ShoulderLine(r), TrunkFwd(r),
            q.HeadBase, q.HeadTop, ShoulderLine(q), TrunkFwd(q)), PartHead);
    }

    /// <summary>
    /// The figure itself: trunk, limbs, hands, boots, neck, head, face and hair, coloured by where
    /// <paramref name="look"/>'s clothes start and end. <paramref name="body"/> and
    /// <paramref name="head"/> leave out either half (a first-person driver sees their arms but not
    /// the inside of their head); <paramref name="includeLegs"/> leaves out the legs (a cyclist's are
    /// their own mesh, driven by the cranks).
    /// </summary>
    private static Fit AppendBody(MeshScratch s, BodyLook look, Rig r, bool includeLegs = true, bool body = true,
        bool head = true, HairCover cover = HairCover.None)
    {
        // the patterns ride in the colours' alpha, as the clothes' finishes do
        look = Patterned(look);
        var fit = new Fit(r, Physique.Of(look));
        _bandSide = fit.Side;
        // the patterns stay on the cloth however the figure moves (#724): the trunk unless a part says otherwise
        using var trunkRest = s.Resting(TrunkRest(r));
        var shape = fit.Shape;
        var torso = fit.Torso;

        if (body)
        {
            // ---- trunk: the bottom up to its waistband, bare skin to the top's hem, the top to its neckline
            float band = look.Waistband, hem = Mathf.Min(look.TopFrom, 3.8f), neckline = Mathf.Max(look.TopTo, hem);
            using (FurOf(s, look, TagTrunk))
            {
                torso.Band(s, 0f, Mathf.Min(band, hem), look.Bottom);
                if (hem > band) torso.Band(s, band, hem, look.Skin);
                torso.Band(s, hem, neckline, look.Top);
                if (neckline < 4f) torso.Band(s, neckline, 4f, look.Skin);
            }
            if (look.Belt is { } belt) torso.Band(s, band - 0.13f, band, belt, inflate: 0.007f);

            var armZones = new Zones(look.SleeveTo, 9f, look.GloveFrom, look.Top, look.Skin, look.Skin, look.Gloves ?? look.Skin, 0.003f);
            Span<Vector3> armKeys = stackalloc Vector3[ArmKeyCount];
            Span<Vector3> armStations = stackalloc Vector3[(ArmKeyCount - 1) * 2 + 1];
            foreach (float side in stackalloc[] { -1f, 1f })
            {
                bool left = side < 0;
                if (includeLegs)
                {
                    var (hip, knee, ankle, toe) = left ? (r.HipL, r.KneeL, r.AnkleL, r.ToeL) : (r.HipR, r.KneeR, r.AnkleR, r.ToeR);
                    DrawLeg(s, look, shape, hip, knee, ankle, toe, fit.Side, left);
                }

                var (shoulder, elbow, wrist) = left ? (r.ShoulderL, r.ElbowL, r.WristL) : (r.ShoulderR, r.ElbowR, r.WristR);
                // one skin from the shoulder's round (the deltoid, a dome leaning in over the joint to meet the
                // trunk's slope) down into the palm, smooth through its stations and mitred at the elbow
                ArmKeys(armKeys, shape, Mathf.Max(shoulder.DistanceTo(elbow), 0.05f));
                int stations = Smoothed(armKeys, armStations, s.Smooth);
                _armLean = -side * DeltoidLean;
                using var armRest = s.Resting(ArmRest(r, left));
                using var armFur = FurOf(s, look, FursuitRegion.Arms);
                LimbLoft(s, shoulder, elbow, wrist, armStations[..stations], armZones, fit.Side, _armLean);
                var palm = look.Gloves ?? look.Skin;
                var fingers = look.Gloves is { } gloves && !look.Fingerless ? gloves : look.Skin;
                // pointing (#889), the hand bends at the wrist along its own way: it is drawn as from an
                // elbow straight behind it on that line
                bool point = !left && r.PointDirR != Vector3.Zero;
                // a held thing's fist (#1371, #2546): built into the look, on the hands its grip closes
                var grip = HandGrip.Closes(r.Grip, left) ? r.Grip : ForceFist ? GripId.Sword : GripId.None;
                HandPartLog?.Add((left ? "hand-L" : "hand-R", s.BodyTriangleCount, s.BodyTriangleCount));
                if (look.FurHands && look.Suit is { } paws && look.HandSkin is { } handSkin)
                {
                    // under a suit's paw, the wearer's own hand on the same hand bone (the paw rides on a bone of its own, so it can come off)
                    // (not under a paw closed on a handle: that one is the hand, and the wearer's own would only show through it, #2546)
                    if (point || grip == GripId.None)
                        Hand(s, point ? wrist - r.PointDirR : elbow, wrist, side, Physique.Of(look.Build).Hand, handSkin, handSkin, point, grip, null, snug: true);
                    if (!point)
                        using (FurOf(s, look, FursuitRegion.HandsPaws))
                        using (s.Resting(ArmRest(r, left) with { Part = left ? PartGloveL : PartGloveR }))
                        {
                            if (grip == GripId.None) Mitten(s, HandFrameOf(elbow, wrist, side, shape.Hand), wrist, fingers, paws, left);
                            else PawFist(s, elbow, wrist, side, fingers, HandGrip.Of(grip));   // the paw closes round the handle: the same axis, a wider radius (#2546)
                        }
                }
                else if (!(look.PawGarment && HandGrip.Closes(r.Grip, left)))
                    using (FurOf(s, look, FursuitRegion.HandsPaws))
                        Hand(s, point ? wrist - r.PointDirR : elbow, wrist, side, shape.Hand, palm, fingers, point, grip, look.FurHands ? look.Suit : null);
            }
        }
        if (!head) return fit;

        using var headRest = s.Resting(HeadRest(r));
        // a straight neck up into the skull behind the jaw: the jaw's underside overhangs it, so the
        // head reads as a head on a neck rather than one cone running down into the collar
        // from the top of the trunk into the head, so a skinned one (#1202) bends with both
        using (s.Resting(HeadRest(r) with { Part = PartNeck }))
        using (FurOf(s, look, TagTrunk))
            s.Tube(r.Neck - torso.Up(4f) * 0.03f, fit.Head.NeckTop, shape.Neck - 0.003f, look.Skin, 8);
        using (FurOf(s, look, FursuitRegion.Head))
            fit.Head.Draw(s, look.Skin);
        if (cover != HairCover.Head)
        {
            fit.Head.Face(s, look.Suit != null && look.Genome is { } fg ? fg.WithSeed(FaceSeed(look)) : look.Genome ?? FaceGenome.Preset(look.Face).WithSeed(FaceSeed(look)), look.Eyes);
            if (look.Suit is { } suit) fit.Head.Species(s, suit, cover);
            else if (shape.Dome < 0.5f) fit.Head.Ears(s, look.Skin);
            fit.Head.Hair(s, look.HairStyle, look.Hair, look.Skin, cover);
        }
        return fit;
    }

    /// <summary>A style whose hair hangs as a curtain down the back (<c>Head.Fall</c> past the chin).</summary>
    private static bool Curtain(HairStyle style) => style is HairStyle.Long or HairStyle.BluntBangs;

    private static BodyLook Patterned(BodyLook look) => look.TopPattern == Finish.None && look.BottomPattern == Finish.None && look.LegPattern == Finish.None
        ? look
        : look with
        {
            Top = Garments.Fx(look.Top, look.TopPattern),
            Bottom = Garments.Fx(look.Bottom, look.BottomPattern),
            Legwear = look.Legwear is { } legs ? Garments.Fx(legs, look.LegPattern) : null,
            TopPattern = Finish.None, BottomPattern = Finish.None, LegPattern = Finish.None,
        };

    /// <summary>One leg: thigh and shin in the bottom's, the skin's and the legwear's colours, then the boot.</summary>
    private static void DrawLeg(MeshScratch s, BodyLook look, Physique shape, Vector3 hip, Vector3 knee, Vector3 ankle, Vector3 toe, Vector3 sideAxis, bool left)
    {
        using var legRest = s.Resting(LegRest(hip, knee, ankle, sideAxis, left));
        using var legFur = FurOf(s, look, FursuitRegion.Legs);
        _bandSide = sideAxis;
        var legwear = look.Legwear is { } w && !look.LegwearOver ? w : look.Skin;
        var zones = new Zones(look.LegTo, look.LegwearFrom, look.BootFrom, look.Bottom, look.Skin, legwear, look.Shoes, 0.012f);
        // one skin from a dome inside the pelvis (so no seam opens when it swings) to the ankle, mitred at the knee
        float thigh = Mathf.Max(hip.DistanceTo(knee), 0.05f);
        // a digitigrade fur leg (#2178) bulges the thigh forward and the calf back high up, a slim shin below it,
        // all inside the one loft (no pads, no seams), on the same bones
        float pad = look.Suit is { Legs: FursuitLegs.Digitigrade } suit ? suit.Factor(Fursuit.Tune.DigiPad, 0.5f) : 0f;
        if (pad > 0f)
        {
            Span<Vector3> keys = stackalloc Vector3[DigiKeyCount];
            DigiKeys(keys, shape, pad, thigh);
            Span<Vector3> smooth = stackalloc Vector3[(DigiKeyCount - 1) * 2 + 1];
            LimbLoft(s, hip, knee, ankle, smooth[..Smoothed(keys, smooth, s.Smooth)], zones, sideAxis);
        }
        else
        {
            Span<Vector3> keys = stackalloc Vector3[LegKeyCount];
            LegKeys(keys, shape, thigh);
            Span<Vector3> smooth = stackalloc Vector3[(LegKeyCount - 1) * 2 + 1];
            LimbLoft(s, hip, knee, ankle, smooth[..Smoothed(keys, smooth, s.Smooth)], zones, sideAxis);
        }
        // a net over the bare leg, a few mm proud, from where it starts to the boot
        if (look.LegwearOver && look.Legwear is { } over)
        {
            var outer = _legFur;
            _legFur = LegFurOf(look.Suit, sideAxis);
            LimbBand(s, hip, knee, ankle, Mathf.Clamp(look.LegwearFrom, 0f, 2f), Mathf.Clamp(look.BootFrom, 0f, 2f), shape, arm: false, 0.003f, over);
            _legFur = outer;
        }
        using var footRest = s.Resting(FootRest(ankle, toe, sideAxis, left));
        if (look.FurFeet && look.Suit is { } feetSuit)
        {
            using var feetFur = FurOf(s, look, FursuitRegion.Feet);
            FeetPaw(s, ankle, toe, sideAxis, look, feetSuit);
        }
        else Boot(s, ankle, toe, sideAxis, look);
    }

    /// <summary>The digitigrade fur leg's smooth stations (limb parameter, radius, shift): <see cref="DigiKeyCount"/> keys from the pelvis to the ankle.</summary>
    private const int DigiKeyCount = 11;

    private static void DigiKeys(Span<Vector3> k, Physique shape, float pad, float thigh)
    {
        float th = shape.ThighMid, ca = shape.Calf, top = shape.ThighTop;
        k[0] = new(-0.060f / thigh, top * 0.35f, 0f);
        k[1] = new(-0.045f / thigh, top * 0.62f, 0f);
        k[2] = new(-0.020f / thigh, top * 0.86f, 0f);
        k[3] = new(0.25f, th * (1f + 0.22f * pad), th * 0.42f * pad);
        k[4] = new(0.55f, th * (1f + 0.28f * pad), th * 0.60f * pad);
        k[5] = new(0.85f, shape.Knee * (1f + 0.12f * pad), th * 0.42f * pad);
        k[6] = new(1f, shape.Knee * 0.95f, th * 0.24f * pad);
        k[7] = new(1.13f, ca * (1f + 0.35f * pad), -ca * 1.05f * pad);
        k[8] = new(1.38f, ca * (1f + 0.20f * pad), -ca * 1.25f * pad);
        k[9] = new(1.7f, shape.Ankle * 1.0f, -ca * 0.40f * pad);
        k[10] = new(2f, shape.Ankle * 0.95f, 0f);
    }

    /// <summary>A digitigrade suit's leg while its garments are laid on it: how padded it is, and the side its rings are carried from.</summary>
    private readonly record struct LegFurState(float Pad, Vector3 Side);

    [ThreadStatic] private static LegFurState? _legFur;

    private static LegFurState? LegFurOf(Fursuit? suit, Vector3 side) =>
        suit is { Legs: FursuitLegs.Digitigrade } su && su.Factor(Fursuit.Tune.DigiPad, 0.5f) > 0f ? new LegFurState(su.Factor(Fursuit.Tune.DigiPad, 0.5f), side) : null;

    /// <summary>
    /// A leg garment's band on a digitigrade fur leg (#2178): the same smoothed (t, radius, shift) stations as the fur leg itself, cut to
    /// <paramref name="t0"/>..<paramref name="t1"/> and <paramref name="proud"/> over it, lofted by <see cref="LimbLoft"/> so it bends the way the leg does.
    /// </summary>
    private static void FurLegBand(MeshScratch s, LegFurState fur, Vector3 hip, Vector3 knee, Vector3 ankle, Physique shape, float t0, float t1, float proud, Color colour)
    {
        float thigh = Mathf.Max(hip.DistanceTo(knee), 0.05f);
        Span<Vector3> keys = stackalloc Vector3[DigiKeyCount];
        DigiKeys(keys, shape, fur.Pad, thigh);
        Span<Vector3> smooth = stackalloc Vector3[(DigiKeyCount - 1) * 2 + 1];
        int n = Smoothed(keys, smooth, s.Smooth);
        // a hand's breadth over the fur: closer than 8 mm and the two shells fight for the pixels (zfight)
        CutBand(s, hip, knee, ankle, smooth[..n], t0, t1, Mathf.Max(proud + 0.008f, 0.012f), colour, fur.Side);
    }

    /// <summary>The smoothed stations cut to <paramref name="t0"/>..<paramref name="t1"/>, <paramref name="proud"/> over them, as one loft.</summary>
    private static void CutBand(MeshScratch s, Vector3 root, Vector3 joint, Vector3 end, ReadOnlySpan<Vector3> smooth, float t0, float t1, float proud, Color colour, Vector3 side, float lean = 0f)
    {
        t0 = Mathf.Max(t0, smooth[0].X);
        t1 = Mathf.Min(t1, smooth[^1].X);
        if (t1 - t0 < 1e-3f) return;
        Span<Vector3> st = stackalloc Vector3[smooth.Length + 2];
        int c = 0;
        st[c++] = StationAt(smooth, t0);
        for (int i = 0; i < smooth.Length; i++)
            if (smooth[i].X > t0 + 1e-3f && smooth[i].X < t1 - 1e-3f) st[c++] = smooth[i];
        st[c++] = StationAt(smooth, t1);
        for (int i = 0; i < c; i++) st[i] = new Vector3(st[i].X, st[i].Y + proud, st[i].Z);
        LimbLoft(s, root, joint, end, st[..c], new Zones(-1f, 99f, 99f, colour, colour, colour, colour, 0f), side, lean);
    }

    /// <summary>The smoothed stations' (t, radius, shift) at <paramref name="t"/>, straight between two of them as drawn.</summary>
    private static Vector3 StationAt(ReadOnlySpan<Vector3> smooth, float t)
    {
        int i = 0;
        while (i + 2 < smooth.Length && smooth[i + 1].X < t) i++;
        var (a, b) = (smooth[i], smooth[i + 1]);
        float u = b.X - a.X > 1e-5f ? Mathf.Clamp((t - a.X) / (b.X - a.X), 0f, 1f) : 0f;
        return new Vector3(t, Mathf.Lerp(a.Y, b.Y, u), Mathf.Lerp(a.Z, b.Z, u));
    }

    /// <summary>How far (m) the forearm's skin runs past the wrist: into the palm, which closes the slit and hides its end.</summary>
    private const float WristStub = 0.0095f;

    private const int ArmKeyCount = 10, LegKeyCount = 12, LimbSides = 10;

    /// <summary>How far in toward the neck the deltoid's dome leans, metres, along the side the arm's rings are carried from.</summary>
    private const float DeltoidLean = 0.036f;

    /// <summary>The arm being drawn: its dome's lean, signed (the body's side axis points to the figure's right), for the bands over it.</summary>
    [ThreadStatic] private static float _armLean;

    /// <summary>The arm's stations (limb parameter, radius, shift): the deltoid's dome, down into the palm.</summary>
    private static void ArmKeys(Span<Vector3> k, Physique p, float upper)
    {
        float d = Mathf.Lerp(p.UpperArm, p.Deltoid, 0.65f);
        k[0] = new(-0.030f / upper, d * 0.30f, 0f);
        k[1] = new(-0.020f / upper, d * 0.62f, 0f);
        k[2] = new(0f, d * 0.88f, 0f);
        k[3] = new(0.040f / upper, d, 0f);
        k[4] = new(0.34f, p.UpperArm, 0f);
        k[5] = new(0.65f, p.UpperArm * 0.91f, 0f);
        k[6] = new(1f, p.Elbow, 0f);
        k[7] = new(1.3f, p.Forearm, 0f);
        k[8] = new(2f, p.Wrist, 0f);
        // into the palm, which starts 6 mm past the wrist, narrowing (on the forearm's bone: WristStub)
        k[9] = new(2f + WristStub / ForearmLength, p.Wrist * 0.75f, 0f);
    }

    /// <summary>The leg's stations: a dome inside the pelvis, the calf high and to the back.</summary>
    private static void LegKeys(Span<Vector3> k, Physique p, float thigh)
    {
        float t = p.ThighTop;
        k[0] = new(-0.060f / thigh, t * 0.35f, 0f);
        k[1] = new(-0.045f / thigh, t * 0.62f, 0f);
        k[2] = new(-0.025f / thigh, t * 0.80f, 0.003f);
        k[3] = new(0f, t * 0.90f, 0.004f);
        k[4] = new(0.15f, t * 0.98f, 0.005f);
        k[5] = new(0.45f, p.ThighMid, 0.004f);
        k[6] = new(0.82f, p.Knee * 1.02f, 0f);
        k[7] = new(1f, p.Knee, 0f);
        k[8] = new(1.15f, p.Calf * 0.98f, -0.002f);
        k[9] = new(1.36f, p.Calf, -0.004f);
        k[10] = new(1.68f, Mathf.Lerp(p.Calf, p.Ankle, 0.62f), -0.001f);
        k[11] = new(2f, p.Ankle, 0f);
    }

    /// <summary>The arm's radius at arm parameter <paramref name="t"/> (shoulder 0, elbow 1, wrist 2), as the body draws it.</summary>
    private static float ArmRadius(Physique p, float t)
    {
        Span<Vector3> keys = stackalloc Vector3[ArmKeyCount];
        ArmKeys(keys, p, UpperArmLength);
        return SmoothedAt(keys, t).Y;
    }

    /// <summary>The leg's radius at leg parameter <paramref name="t"/> (hip 0, knee 1, ankle 2), as the body draws it.</summary>
    private static float LegRadius(Physique p, float t)
    {
        Span<Vector3> keys = stackalloc Vector3[LegKeyCount];
        LegKeys(keys, p, ThighLength);
        return SmoothedAt(keys, t).Y;
    }

    /// <summary>A point on a limb at parameter <paramref name="t"/> (root 0, middle joint 1, end 2).</summary>
    private static Vector3 Along(Vector3 root, Vector3 joint, Vector3 end, float t) =>
        t <= 1f ? root.Lerp(joint, Mathf.Max(t, 0f)) : joint.Lerp(end, Mathf.Min(t - 1f, 1f));

    /// <summary>The body's own side hint, so a band's facets lie over the limb's.</summary>
    [ThreadStatic] private static Vector3 _bandSide;

    /// <summary>
    /// A band of colour round a limb (an arm, or a leg) from <paramref name="t0"/> to
    /// <paramref name="t1"/>, <paramref name="proud"/> off the skin: a cuff, a sock's top, a boot's
    /// buckle, a sleeve over the arm. Cut at the limb's own stations so it follows the body's taper
    /// and the bend of the joint.
    /// </summary>
    private static void LimbBand(MeshScratch s, Vector3 root, Vector3 joint, Vector3 end, float t0, float t1,
        Physique shape, bool arm, float proud, Color colour)
    {
        if (!arm && _legFur is { } fur)
        {
            FurLegBand(s, fur, root, joint, end, shape, t0, t1, proud, colour);
            return;
        }
        if (shape.Form is { } form)
        {
            RealLimbBand(s, form, root, joint, end, t0, t1, arm, proud, colour);
            return;
        }
        Span<Vector3> buffer = stackalloc Vector3[LegKeyCount];
        var keys = buffer[..(arm ? ArmKeyCount : LegKeyCount)];
        float upper = Mathf.Max(root.DistanceTo(joint), 0.05f);
        if (arm) ArmKeys(keys, shape, upper);
        else LegKeys(keys, shape, upper);
        Span<Vector3> smooth = stackalloc Vector3[(LegKeyCount - 1) * 2 + 1];
        CutBand(s, root, joint, end, smooth[..Smoothed(keys, smooth, s.Smooth)], Mathf.Max(t0, 0f), t1, proud, colour, _bandSide, arm ? _armLean : 0f);
    }

    /// <summary>
    /// Colours along a limb by its length parameter, in order of precedence: <see cref="C3"/> from
    /// <see cref="C"/> on (a boot, a glove; it stands <see cref="Inflate3"/> proud), <see cref="C0"/>
    /// below <see cref="A"/> (the bottom's leg, the sleeve), <see cref="C2"/> from <see cref="B"/>
    /// (legwear), else <see cref="C1"/> (skin).
    /// </summary>
    private readonly record struct Zones(float A, float B, float C, Color C0, Color C1, Color C2, Color C3, float Inflate3)
    {
        public (Color Colour, float Inflate) At(float t) =>
            t >= C ? (C3, Inflate3) : t < A ? (C0, 0f) : t >= B ? (C2, 0f) : (C1, 0f);
    }

    /// <summary>
    /// Smooth stations (#2178): <paramref name="keys"/> (limb parameter, radius, shift) with, where <paramref name="smooth"/>
    /// (not PS1), a station halfway wherever the cubic Hermite curve through them leaves the straight line by more
    /// than <see cref="Straight"/>, so a limb has no crease at its stations. Returns how many it wrote.
    /// </summary>
    private static int Smoothed(ReadOnlySpan<Vector3> keys, Span<Vector3> o, bool smooth)
    {
        int n = 0;
        for (int i = 0; i + 1 < keys.Length; i++)
        {
            o[n++] = keys[i];
            if (smooth && Bends(keys, i, out var mid)) o[n++] = mid;
        }
        o[n++] = keys[^1];
        return n;
    }

    /// <summary>A station only where it shows: the curve this far (m) off the chord.</summary>
    private const float Straight = 0.0013f;

    /// <summary>What <see cref="Smoothed"/>'s stations give at <paramref name="t"/>, without writing them all out.</summary>
    private static Vector3 SmoothedAt(ReadOnlySpan<Vector3> keys, float t)
    {
        int i = 0;
        while (i + 2 < keys.Length && keys[i + 1].X < t) i++;
        var (a, b) = (keys[i], keys[i + 1]);
        if (Bends(keys, i, out var mid)) (a, b) = t < mid.X ? (a, mid) : (mid, b);
        float u = Mathf.Clamp((t - a.X) / (b.X - a.X), 0f, 1f);
        return new Vector3(t, Mathf.Lerp(a.Y, b.Y, u), Mathf.Lerp(a.Z, b.Z, u));
    }

    /// <summary>Whether the curve between keys <paramref name="i"/> and the next needs its middle station.</summary>
    private static bool Bends(ReadOnlySpan<Vector3> keys, int i, out Vector3 mid)
    {
        var a = keys[i];
        var b = keys[i + 1];
        var before = keys[Math.Max(i - 1, 0)];
        var after = keys[Math.Min(i + 2, keys.Length - 1)];
        float h = b.X - a.X;
        var m0 = i == 0 ? (b - a) / h : (b - before) / Mathf.Max(b.X - before.X, 1e-4f);
        var m1 = i + 2 >= keys.Length ? (b - a) / h : (after - a) / Mathf.Max(after.X - a.X, 1e-4f);
        var v = (a + b) * 0.5f + (m0 - m1) * (h * 0.125f);
        mid = new Vector3(a.X + h * 0.5f, v.Y, v.Z);
        return Mathf.Abs(v.Y - (a.Y + b.Y) * 0.5f) + Mathf.Abs(v.Z - (a.Z + b.Z) * 0.5f) > Straight;
    }

    /// <summary>
    /// A whole limb as one loft through <paramref name="stations"/> (limb parameter, radius, <b>shift</b>; root 0, joint 1,
    /// end 2, below 0 back past the root), cut where its colour changes. Every ring is square to the limb, the joint's on the
    /// bisector and stretched across the bend, like a mitre, so the skin runs through the elbow or knee with no seam, gap or
    /// overlap. The rings are carried along without twisting from <paramref name="sideHint"/>. The shift moves a ring's
    /// centre along the limb's forward side (a calf, a digitigrade leg's bulges), <paramref name="lean"/> the rings at the
    /// root along the carried side (the deltoid's dome, in toward the neck); both go with the bone like the ring itself.
    /// </summary>
    private static void LimbLoft(MeshScratch s, Vector3 root, Vector3 joint, Vector3 end, ReadOnlySpan<Vector3> stations, Zones z, Vector3 sideHint, float lean = 0f)
    {
        // the stations, with a cut at every colour change
        Span<Vector3> at = stackalloc Vector3[stations.Length + 3];
        int n = 0;
        foreach (var st in stations) at[n++] = st;
        float first = stations[0].X, last = stations[^1].X;
        foreach (float c in stackalloc[] { z.A, z.B, z.C })
        {
            if (c <= first + 1e-3f || c >= last - 1e-3f) continue;
            int k = 1;
            while (stations[k].X < c) k++;
            var (a, b) = (stations[k - 1], stations[k]);
            at[n++] = new Vector3(c, Mathf.Lerp(a.Y, b.Y, (c - a.X) / (b.X - a.X)), Mathf.Lerp(a.Z, b.Z, (c - a.X) / (b.X - a.X)));
        }
        at = at[..n];
        at.Sort((p, q) => p.X.CompareTo(q.X));

        var d1 = (joint - root).Normalized();
        var d2 = (end - joint).Normalized();
        var mitre = (d1 + d2).LengthSquared() > 1e-6f ? (d1 + d2).Normalized() : d1;
        var bend = d1.Cross(d2);
        var across = bend.LengthSquared() > 1e-6f ? mitre.Cross(bend).Normalized() : Vector3.Zero;
        float stretch = 1f / Mathf.Max(mitre.Dot(d1), 0.7f) - 1f;

        // each station's centre, direction and side, the side carried from one to the next
        Span<Vector3> centres = stackalloc Vector3[n], dirs = stackalloc Vector3[n], sides = stackalloc Vector3[n];
        var u = sideHint;
        for (int i = 0; i < n; i++)
        {
            float t = at[i].X;
            bool atJoint = Mathf.Abs(t - 1f) < 1e-4f;
            centres[i] = t <= 1f ? root.Lerp(joint, t) : joint.Lerp(end, t - 1f);
            dirs[i] = atJoint ? mitre : t < 1f ? d1 : d2;
            u -= dirs[i] * u.Dot(dirs[i]);
            if (u.LengthSquared() < 1e-8f) u = dirs[i].Cross(Mathf.Abs(dirs[i].Y) < 0.9f ? Vector3.Up : Vector3.Right);
            sides[i] = u = u.Normalized();
        }

        int m = s.Smooth ? LimbSides : 7;
        var pool = Rings;
        // one loft per run of bands in the same colour; neighbouring runs share their ring
        int start = 0;
        while (start + 1 < n)
        {
            var (colour, inflate) = z.At(Mathf.Max((at[start].X + at[start + 1].X) * 0.5f, 0f));
            int stop = start + 1;
            while (stop + 1 < n && z.At(Mathf.Max((at[stop].X + at[stop + 1].X) * 0.5f, 0f)) == (colour, inflate)) stop++;
            pool.Begin();
            for (int i = start; i <= stop; i++)
            {
                var ring = pool.Ring(m);
                var v = dirs[i].Cross(sides[i]);
                bool atJoint = Mathf.Abs(at[i].X - 1f) < 1e-4f;
                float r = at[i].Y + inflate;
                var inward = sides[i] * (lean * (1f - Mathf.SmoothStep(-0.05f, 0.45f, at[i].X)));
                for (int k = 0; k < m; k++)
                {
                    float a = Mathf.Tau * k / m;
                    var off = (sides[i] * Mathf.Cos(a) + v * Mathf.Sin(a)) * r;
                    if (atJoint) off += across * off.Dot(across) * stretch;
                    ring[k] = centres[i] + off + v * at[i].Z + inward;
                }
                pool.Sections.Add(ring);
            }
            s.Loft(pool.Sections, pool.Fill(colour), colour, averaged: true);
            start = stop;
        }
    }

    /// <summary>Where a hand is and which way it faces, for what goes on it (a paw's pads).</summary>
    private readonly record struct HandFrame(Vector3 Palm, Vector3 Along, Vector3 Thumb, Vector3 Inward, float Scale);

    private static HandFrame HandFrameOf(Vector3 elbow, Vector3 wrist, float side, float scale)
    {
        var dir = (wrist - elbow).Normalized();
        var inward = new Vector3(-side, 0, 0);
        var n = inward - dir * inward.Dot(dir);
        n = n.LengthSquared() > 1e-4f ? n.Normalized() : (Mathf.Abs(dir.Y) < 0.9f ? Vector3.Up : Vector3.Back).Cross(dir).Normalized();
        var thumbSide = dir.Cross(n) * -side;   // forward for both hands while the arms hang
        return new HandFrame(wrist + dir * 0.042f * scale, dir, thumbSide, n, scale);
    }

    /// <summary>
    /// The closed fist of a sword's grip (#1371), from <see cref="HandGrip"/>: each finger a ring of straight boxes round the handle (the flat sides
    /// tangent to its circle), stacked along the handle's axis, the thumb over the index and middle fingers. Built once, when the sword is equipped.
    /// </summary>
    private static void FistGrip(MeshScratch s, Vector3 wrist, Vector3 t, Vector3 d, Vector3 n, Color colour, in HandGrip grip, float thick = HandGrip.FingerThick, float wide = HandGrip.FingerWide, float thumb = 1f)
    {
        Vector3 At(System.Numerics.Vector3 v) => wrist + t * v.X + d * v.Y + n * v.Z;
        var axis = grip.Axis;
        var axisW = (t * axis.X + d * axis.Y).Normalized();
        Span<System.Numerics.Vector3> pts = stackalloc System.Numerics.Vector3[HandGrip.Segments + 1];
        for (int i = 0; i < 4; i++)
        {
            int from = s.BodyTriangleCount;
            grip.RingPoints(i, pts, thick);
            for (int k = 0; k < HandGrip.Segments; k++)
            {
                var a = At(pts[k]);
                var b = At(pts[k + 1]);
                var along = b - a;
                float len = along.Length();
                var y = along / len;
                var z = axisW.Cross(y).Normalized();
                s.Box((a + b) * 0.5f, new Vector3(wide, len + 0.003f, thick), colour, new Basis(axisW, y, z));
            }
            LogPart(s, HandPartNames[i], from);
        }
        Span<System.Numerics.Vector3> th = stackalloc System.Numerics.Vector3[3];
        grip.ThumbPoints(th);
        int thumbFrom = s.BodyTriangleCount;
        s.Tube(At(th[0]), At(th[1]), HandGrip.ThumbRadius * 1.1f * thumb, HandGrip.ThumbRadius * thumb, colour, 5);
        s.Tube(At(th[1]), At(th[2]), HandGrip.ThumbRadius * thumb, HandGrip.ThumbRadius * 0.9f * thumb, colour, 5);
        LogPart(s, "thumb", thumbFrom);
    }

    /// <summary>
    /// A fursuit's paw closed round a handle (#2546, rule 11): the same axis and finger rings as the hand's fist, a wider radius (fatter toes, a thicker
    /// thumb, a slimmer pad of a palm than the open mitten's, which would sink into the handle).
    /// </summary>
    private static void PawFist(MeshScratch s, Vector3 elbow, Vector3 wrist, float side, Color fur, in HandGrip grip)
    {
        var h = HandFrameOf(elbow, wrist, side, 1f);
        var (dir, thumbSide, n) = (h.Along, h.Thumb, h.Inward);
        int from = s.BodyTriangleCount;
        // the inner face stays 16 mm from the palm's middle (where the handle's underside is); the block is thicker on the back, over the wearer's own hand under it
        s.RoundedBox(h.Palm - n * 0.012f, new Vector3(0.086f, 0.078f, 0.056f), fur, new Basis(thumbSide, dir, thumbSide.Cross(dir)), 4, 8);
        LogPart(s, "palm", from);
        FistGrip(s, wrist, thumbSide, dir, n, fur, grip, HandGrip.PawFingerThick, HandGrip.FingerWide * 1.1f, 1.15f);
    }

    /// <summary>The parts of a hand a check tells apart (<see cref="GripCheck"/>): the triangle range each primitive group was built in, while a log is set.</summary>
    private static readonly string[] HandPartNames = ["index", "middle", "ring", "little"];
    [ThreadStatic] internal static List<(string Part, int From, int To)>? HandPartLog;

    private static void LogPart(MeshScratch s, string part, int from) => HandPartLog?.Add((part, from, s.BodyTriangleCount));

    /// <summary>
    /// A hand: palm, four fingers curled a little toward the palm, and a thumb on the side facing
    /// forward when the arm hangs. The palm faces the body. <paramref name="point"/>: the index
    /// straight on along the hand, the others curled into the palm (a finger on a screen, #889).
    /// </summary>
    /// <summary>The viewer's close-ups of the grip build the unposed figure with closed fists (the game's is <c>FigureLook.Fist</c>).</summary>
    [ThreadStatic] private static bool ForceFist;

    private static void Hand(MeshScratch s, Vector3 elbow, Vector3 wrist, float side, float scale, Color palm, Color fingers, bool point = false, GripId held = GripId.None, Fursuit? suit = null, bool snug = false)
    {
        if (held == GripId.None && ForceFist) held = GripId.Sword;
        bool fist = held != GripId.None;
        if (fist) scale = 1f;   // the grip is described at one hand size (HandGrip), so the sword sits in it whatever the build
        var h = HandFrameOf(elbow, wrist, side, scale);
        var (dir, thumbSide, n, k) = (h.Along, h.Thumb, h.Inward, scale);
        var basis = new Basis(thumbSide, dir, thumbSide.Cross(dir));
        int palmFrom = s.BodyTriangleCount;
        s.Box(h.Palm, new Vector3(0.068f, 0.072f, 0.028f) * k, palm, basis);
        LogPart(s, "palm", palmFrom);
        if (fist)
        {
            FistGrip(s, wrist, thumbSide, dir, n, fingers, HandGrip.Of(held));
            return;
        }
        if (suit != null && !point)
        {
            Mitten(s, h, wrist, fingers, suit);
            return;
        }

        if (_jointed && !point)
        {
            BendingFingers(s, elbow, wrist, side, k, fingers);
            return;
        }

        // fingers from the knuckle line, the index on the thumb side
        var knuckles = h.Palm + dir * 0.036f * k;
        ReadOnlySpan<float> lengths = [0.066f, 0.072f, 0.068f, 0.054f];
        for (int i = 0; i < 4; i++)
        {
            // pointing: the index straight, the rest folded into the palm
            // a closed fist (#1371, a sword in the hand): every finger curled right round into the palm
            float bend = fist ? 1.38f : !point ? 0.35f : i == 0 ? 0.04f : 1.45f;
            var curl = (dir * Mathf.Cos(bend) + n * Mathf.Sin(bend)).Normalized();
            var fingerBasis = new Basis(thumbSide, curl, thumbSide.Cross(curl));
            float across = (1.5f - i) * 0.0168f * k;
            float len = lengths[i] * k * (point && i > 0 ? 0.6f : 1f);
            if (point && i == 0)
            {
                // the pointing index down the hand's middle, ending exactly where ApplyPoint aimed it,
                // whatever this figure's hand size
                across = 0f;
                len = Mathf.Max(0.03f, FingerReach - (0.042f + 0.036f) * k);
            }
            var size = point && i == 0 ? new Vector3(0.0145f * k, len, 0.019f * k) : new Vector3(0.0145f, len, 0.019f) * k;
            int fingerFrom = s.BodyTriangleCount;
            s.Box(knuckles + thumbSide * across + curl * len * 0.5f, size, fingers, fingerBasis);
            LogPart(s, HandPartNames[i], fingerFrom);
        }

        var thumbRoot = wrist + dir * 0.022f * k + thumbSide * 0.028f * k;
        var thumbDir = fist ? (dir * 0.45f + n * 0.55f - thumbSide * 0.40f).Normalized()   // over the curled fingers
            : snug ? (dir * 0.75f + thumbSide * 0.55f + n * 0.12f).Normalized()   // lying along the side, inside a paw's thumb
            : (dir * 0.65f + thumbSide * 0.5f + n * 0.45f).Normalized();
        int thumbFrom = s.BodyTriangleCount;
        s.Tube(thumbRoot, thumbRoot + thumbDir * 0.055f * k, 0.013f * k, 0.009f * k, fingers, 5);
        LogPart(s, "thumb", thumbFrom);
    }

    /// <summary>
    /// Rings for the lofts, reused: a figure is rebuilt whenever its pose changes, and a loft only
    /// reads its rings while it is drawn, so one pool per thread serves every loft in turn.
    /// </summary>
    private sealed class RingPool
    {
        private readonly List<Vector3[]>[] _bySize = new List<Vector3[]>[25];
        private readonly int[] _used = new int[25];
        public readonly List<Vector3[]> Sections = new(16);
        public readonly Color[] Colours = new Color[24];

        /// <summary>Starts a loft: every ring handed out before is free again.</summary>
        public void Begin()
        {
            Array.Clear(_used);
            Sections.Clear();
        }

        public Vector3[] Ring(int size)
        {
            var list = _bySize[size] ??= new List<Vector3[]>();
            if (_used[size] == list.Count) list.Add(new Vector3[size]);
            return list[_used[size]++];
        }

        public Color[] Fill(Color colour)
        {
            Array.Fill(Colours, colour);
            return Colours;
        }
    }

    [ThreadStatic] private static RingPool? _rings;
    private static RingPool Rings => _rings ??= new RingPool();

    /// <summary>
    /// A boot or shoe along ankle→toe: a heel, the instep and a toe box lofted through five
    /// sections, its lowest band the sole's colour so a platform reads from the side.
    /// </summary>
    private static void Boot(MeshScratch s, Vector3 ankle, Vector3 toe, Vector3 sideAxis, BodyLook look)
    {
        var f = toe - ankle;
        float len = f.Length();
        if (len < 1e-4f) return;
        f /= len;
        var side = (sideAxis - f * sideAxis.Dot(f)).Normalized();
        var up = f.Cross(side);
        float k = len / 0.152f;
        // the sole's share of the shoe's height: a platform's grows up into the boot, the ground stays put
        float sole = Mathf.Clamp(0.22f * look.Platform, 0.1f, 0.6f);

        // (along, centre offset up, half width, half height): the sole stays on the standing rig's ground line
        ReadOnlySpan<Vector4> stations =
        [
            new(-0.048f, -0.050f, 0.043f, 0.050f),
            new(0.000f, -0.026f, 0.049f, 0.060f),
            new(0.070f, -0.021f, 0.051f, 0.045f),
            new(0.130f, -0.020f, 0.050f, 0.028f),
            new(0.172f, -0.018f, 0.036f, 0.017f),
        ];
        var pool = Rings;
        pool.Begin();
        for (int i = 0; i < stations.Length; i++)
        {
            var st = stations[i];
            float w = st.Z, h = st.W, welt = -h + sole * 2f * h;
            var c = ankle + f * st.X * k + up * st.Y;
            ReadOnlySpan<Vector2> ring =
            [
                new(w, 0.45f * h), new(0.55f * w, h), new(-0.55f * w, h), new(-w, 0.45f * h),
                new(-w, welt), new(-0.95f * w, -h), new(0.95f * w, -h), new(w, welt),
            ];
            var section = pool.Ring(ring.Length);
            for (int j = 0; j < ring.Length; j++) section[j] = c + side * ring[j].X + up * ring[j].Y;
            pool.Sections.Add(section);
        }
        var colours = pool.Fill(look.Shoes);
        colours[4] = colours[5] = colours[6] = look.Sole;
        s.Loft(pool.Sections, colours, look.Shoes);
    }

    /// <summary>
    /// The trunk as rings along the spine, crotch (0) to neck (4): wide at the shoulders and
    /// hips, in at the waist, front and back depths of their own so a chest and a seat read.
    /// </summary>
    private readonly struct Torso
    {
        private readonly Vector3 _crotch, _hip, _waist, _chest, _neck, _hipSide, _shoulderSide;
        /// <summary>(half width, front depth, back depth, forward offset) of the drawn rings, at <see cref="Levels"/>.</summary>
        private readonly Vector4[] _rings;
        /// <summary>The spine positions of the drawn rings: every key, and the quarters between where the trunk curves.</summary>
        private static readonly float[] Levels = { 0f, 0.5f, 1f, 1.5f, 2f, 2.5f, 3f, 3.25f, 3.5f, 3.75f, 4f };
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<Physique, Vector4[]> Profiles = new();
        private readonly Physique _b;
        /// <summary>How many facets it has round: the realistic figure's own rings are finer.</summary>
        private int Sides => _b.Form != null ? Real.RealForm.Round : 14;

        public Torso(Rig r, Physique b)
        {
            _b = b;
            _hip = r.Hip; _waist = r.Waist; _chest = r.Chest; _neck = r.Neck;
            _crotch = r.Hip - (r.Waist - r.Hip).Normalized() * 0.085f;
            _hipSide = (r.HipR - r.HipL).Normalized();
            _shoulderSide = (r.ShoulderR - r.ShoulderL).Normalized();
            // worked out once a physique: a pose asks for the profile hundreds of times
            // (a realistic figure's profile is its form's own)
            _rings = b.Form != null ? Array.Empty<Vector4>() : Profiles.GetOrAdd(b, static physique =>
            {
                var rings = new Vector4[Levels.Length];
                for (int i = 0; i < rings.Length; i++) rings[i] = Curve(physique, Levels[i]);
                return rings;
            });
        }

        /// <summary>The spine at <paramref name="s"/>.</summary>
        public Vector3 At(float s)
        {
            s = Mathf.Clamp(s, 0f, 4f);
            int i = Mathf.Min((int)s, 3);
            float f = s - i;
            Vector3 a = i switch { 0 => _crotch, 1 => _hip, 2 => _waist, _ => _chest };
            Vector3 b = i switch { 0 => _hip, 1 => _waist, 2 => _chest, _ => _neck };
            return a.Lerp(b, f);
        }

        public Vector3 Up(float s) => (At(s + 0.25f) - At(s - 0.25f)).Normalized();

        /// <summary>The trunk's frame at <paramref name="s"/>: side, up and forward.</summary>
        public (Vector3 Side, Vector3 Up, Vector3 Fwd) Frame(float s)
        {
            var up = Up(s);
            var side = _hipSide.Lerp(_shoulderSide, Mathf.Clamp(s / 4f, 0f, 1f));
            side = (side - up * side.Dot(up)).Normalized();
            return (side, up, side.Cross(up));
        }

        /// <summary>(half width, front depth, back depth, forward offset) at <paramref name="s"/>.</summary>
        public Vector4 Profile(float s)
        {
            if (_b.Form is { } form) return new Vector4(form.TrunkAt(s, 0f), form.TrunkAt(s, Mathf.Pi / 2f), form.TrunkAt(s, -Mathf.Pi / 2f), 0f);
            // straight between the drawn rings, so Surface is the facet drawn
            s = Mathf.Clamp(s, 0f, 4f);
            int k = 0;
            while (k + 2 < Levels.Length && s > Levels[k + 1]) k++;
            return _rings[k].Lerp(_rings[k + 1], (s - Levels[k]) / (Levels[k + 1] - Levels[k]));
        }

        // (spine position, half width, front depth, back depth, forward offset)
        private static Vector4 Key(in Physique b, int i, out float s)
        {
            // the pelvis as wide as the thighs under it, at least as deep as their dome (or its round prints
            // through the front); the shoulder ring ends inside the deltoid's dome
            float hips = Mathf.Max(b.Hip, 0.092f + b.ThighTop);
            float pelvis = Mathf.Max(0.080f * b.Fat, b.ThighTop + 0.008f);
            float shoulders = Mathf.Max(b.Shoulder, 0.6f * b.Shoulder + 0.062f);
            float neck = b.Neck + 0.026f;
            return i switch
            {
                0 => Key(0f, b.Crotch, 0.062f * b.Fat, b.HipBack * 0.78f, 0f, out s),
                1 => Key(0.5f, hips * 0.98f, pelvis, b.HipBack * 0.94f, -0.006f, out s),
                2 => Key(1f, hips, pelvis, b.HipBack, -0.006f, out s),
                3 => Key(2f, b.Waist, 0.072f * b.Fat, 0.070f * b.Fat, 0f, out s),
                4 => Key(2.5f, b.UnderBust, 0.077f * b.Fat, 0.074f * b.Fat, 0f, out s),
                5 => Key(3f, b.Chest, b.ChestFront, b.ChestBack, 0f, out s),
                6 => Key(3.5f, shoulders, 0.066f, 0.074f, -0.004f, out s),
                7 => Key(3.75f, Mathf.Lerp(neck, shoulders, 0.68f), Mathf.Lerp(b.Neck + 0.006f, 0.062f, 0.45f), Mathf.Lerp(b.Neck + 0.012f, 0.070f, 0.45f), -0.002f, out s),
                _ => Key(4f, neck, b.Neck + 0.006f, b.Neck + 0.012f, 0f, out s),
            };
        }

        private const int Keys = 9;

        private static Vector4 Key(float at, float w, float df, float db, float dz, out float s)
        {
            s = at;
            return new Vector4(w, df, db, dz);
        }

        /// <summary>A monotone cubic through the keys (Fritsch-Carlson): round, never past a key.</summary>
        private static Vector4 Curve(in Physique b, float s)
        {
            int i = 0;
            while (i + 2 < Keys) { Key(b, i + 1, out float at); if (s <= at) break; i++; }
            var p1 = Key(b, i, out float s1);
            var p2 = Key(b, i + 1, out float s2);
            var p0 = Key(b, Math.Max(i - 1, 0), out float s0);
            var p3 = Key(b, Math.Min(i + 2, Keys - 1), out float s3);
            float h = s2 - s1, u = Mathf.Clamp((s - s1) / h, 0f, 1f), u2 = u * u, u3 = u2 * u;
            Vector4 o = default;
            for (int c = 0; c < 4; c++)
            {
                float d = (p2[c] - p1[c]) / h;
                float m1 = i == 0 ? d : Slope((p1[c] - p0[c]) / (s1 - s0), s1 - s0, d, h);
                float m2 = i + 2 >= Keys ? d : Slope(d, h, (p3[c] - p2[c]) / (s3 - s2), s3 - s2);
                o[c] = (2f * u3 - 3f * u2 + 1f) * p1[c] + (u3 - 2f * u2 + u) * h * m1 + (-2f * u3 + 3f * u2) * p2[c] + (u3 - u2) * h * m2;
            }
            return o;
        }

        private static float Slope(float d0, float h0, float d1, float h1)
        {
            if (d0 * d1 <= 0f) return 0f;
            float w0 = 2f * h1 + h0, w1 = h1 + 2f * h0;
            return (w0 + w1) / (w0 / d0 + w1 / d1);
        }

        /// <summary>
        /// A point on the trunk's surface at spine <paramref name="s"/> and angle <paramref name="angle"/>
        /// round it (radians; π/2 the front, 0 the figure's left side), lifted <paramref name="proud"/>.
        /// On the flat facets, as drawn, so what is laid on it sits flush.
        /// </summary>
        public Vector3 Surface(float s, float angle, float proud = 0f)
        {
            float t = Mathf.PosMod(angle, Mathf.Tau) / Mathf.Tau * Sides;
            int k = (int)t;
            var a = Vertex(s, k, 0f);
            var b = Vertex(s, k + 1, 0f);
            var p = a.Lerp(b, t - k);
            var (side, up, fwd) = Frame(s);
            // out of the facet: square to its edge and to the spine
            var edge = b - a;
            var normal = up.Cross(edge).Normalized();
            if (normal.Dot(p - Centre(s)) < 0) normal = -normal;
            return p + normal * proud;
        }

        /// <summary>The front of the trunk at <paramref name="s"/>, <paramref name="proud"/> off it.</summary>
        public Vector3 Front(float s, float proud = 0f) => Surface(s, Mathf.Pi / 2f, proud);

        /// <summary>The build's own half width at the hips, what hems flare from (the drawn pelvis is wider, to cover the thighs).</summary>
        public float HipWidth => _b.Form != null ? Profile(1f).X : _b.Hip;

        /// <summary>The drawn trunk's half width at <paramref name="s"/>.</summary>
        public float Width(float s) => Profile(s).X;

        private Vector3 Centre(float s)
        {
            var p = Profile(s);
            return At(s) + Frame(s).Fwd * p.W;
        }

        private Vector3 Vertex(float s, int k, float inflate)
        {
            var (side, _, fwd) = Frame(s);
            if (_b.Form is { } form)
            {
                float t = Mathf.Tau * k / Sides;
                return At(s) + (side * Mathf.Cos(t) + fwd * Mathf.Sin(t)) * (form.TrunkAt(s, t) + inflate);
            }
            var p = Profile(s);
            var centre = At(s) + fwd * p.W;
            float a = Mathf.Tau * k / Sides, c = Mathf.Cos(a), sn = Mathf.Sin(a);
            float z = sn > 0 ? (p.Y + inflate) * sn : (p.Z + inflate) * sn;
            return centre + side * (p.X + inflate) * c + fwd * z;
        }

        private Vector3[] Ring(RingPool pool, float s, float inflate)
        {
            var ring = pool.Ring(Sides);
            for (int k = 0; k < Sides; k++) ring[k] = Vertex(s, k, inflate);
            return ring;
        }

        /// <summary>The trunk from spine position <paramref name="s0"/> to <paramref name="s1"/> in one colour.</summary>
        public void Band(MeshScratch s, float s0, float s1, Color colour, float inflate = 0f)
        {
            s0 = Mathf.Clamp(s0, 0f, 4f);
            s1 = Mathf.Clamp(s1, 0f, 4f);
            if (s1 - s0 < 0.01f) return;
            var pool = Rings;
            pool.Begin();
            pool.Sections.Add(Ring(pool, s0, inflate));
            if (_b.Form != null)
                for (float at = Mathf.Ceil(s0 * 8f + 0.1f) / 8f; at < s1 - 0.02f; at += 0.125f) pool.Sections.Add(Ring(pool, at, inflate));
            else
                foreach (float at in Levels)
                    if (at > s0 + 0.01f && at < s1 - 0.01f) pool.Sections.Add(Ring(pool, at, inflate));
            pool.Sections.Add(Ring(pool, s1, inflate));
            s.Loft(pool.Sections, pool.Fill(colour), colour, averaged: true);
        }

        /// <summary>Alternating bands of <paramref name="colour"/> over the trunk from <paramref name="s0"/> to <paramref name="s1"/>, every other one of <paramref name="count"/>, a few mm proud.</summary>
        public void Stripes(MeshScratch s, float s0, float s1, int count, Color colour)
        {
            for (int i = 1; i < count; i += 2)
                Band(s, Mathf.Lerp(s0, s1, (float)i / count), Mathf.Lerp(s0, s1, (float)(i + 1) / count), colour, 0.004f);
        }
    }

    /// <summary>
    /// A head in the anime proportions of the references: a wide cranium over a narrower jaw,
    /// built as rings up the head's axis, with a flat underside to the jaw that overhangs the neck;
    /// a pixel face over its front. <c>jaw</c> 0 is a soft, pointed chin, 1 a square one.
    /// </summary>
    private readonly partial struct Head
    {
        private readonly Vector3 _base;
        public readonly Vector3 Side, UpAxis, Fwd;
        /// <summary>Metres of the head per metre of the profile tables below.</summary>
        public readonly float K;
        private readonly float _jaw, _dome;
        private readonly int _fur;
        // half the head's width at its widest, and how much wider than a human's at the hat's seat (profile metres): a fursuit head's own
        private readonly float _wide, _hatFit, _vs;
        /// <summary>A realistic figure's own head (#309): the heights of the tables below are then stretched onto it (chin, eyes, crown).</summary>
        private readonly Real.RealForm? _form;
        private int Sides => _form != null ? Real.RealForm.Round : 12;

        // (half width, front depth, back depth, forward offset) at each height, metres at scale 1
        // #671: round rather than an egg, a full jaw and a short, blunt chin, the crown a dome
        private static readonly float[] Heights = { -0.022f, -0.008f, 0.012f, 0.050f, 0.105f, 0.160f, 0.212f, 0.238f, 0.250f };
        private static readonly Vector4[] Soft =
        {
            new(0.034f, 0.024f, 0.020f, 0.044f), new(0.060f, 0.052f, 0.036f, 0.026f),
            new(0.072f, 0.068f, 0.060f, 0.014f), new(0.081f, 0.078f, 0.079f, 0.006f),
            new(0.085f, 0.085f, 0.091f, 0f), new(0.086f, 0.082f, 0.097f, -0.006f),
            new(0.076f, 0.068f, 0.090f, -0.010f), new(0.058f, 0.050f, 0.072f, -0.010f),
            new(0.030f, 0.026f, 0.040f, -0.010f),
        };
        private static readonly Vector4[] Square =
        {
            new(0.046f, 0.024f, 0.022f, 0.042f), new(0.068f, 0.052f, 0.040f, 0.024f),
            new(0.078f, 0.068f, 0.064f, 0.013f), new(0.083f, 0.078f, 0.081f, 0.006f),
            new(0.085f, 0.085f, 0.091f, 0f), new(0.086f, 0.082f, 0.097f, -0.006f),
            new(0.076f, 0.068f, 0.090f, -0.010f), new(0.058f, 0.050f, 0.072f, -0.010f),
            new(0.030f, 0.026f, 0.040f, -0.010f),
        };
        // #880, the aliens': a small pointed chin under a big dome, widest over the brow (Physique.Dome)
        private static readonly Vector4[] Alien =
        {
            new(0.014f, 0.014f, 0.012f, 0.052f), new(0.034f, 0.034f, 0.024f, 0.036f),
            new(0.052f, 0.054f, 0.046f, 0.020f), new(0.072f, 0.074f, 0.074f, 0.008f),
            new(0.092f, 0.090f, 0.098f, 0f), new(0.104f, 0.096f, 0.112f, -0.006f),
            new(0.102f, 0.090f, 0.110f, -0.010f), new(0.088f, 0.076f, 0.096f, -0.010f),
            new(0.054f, 0.046f, 0.062f, -0.010f),
        };

        // #2178, the fursuit heads' (Physique.Fur 1-3): kemono very round with wide cheeks and a small chin;
        // toonie big and egg shaped, widest high over the brow; semi-real narrower with the lower face pushed out into a snout
        private static readonly Vector4[] Kemono =
        {
            new(0.07f, 0.06f, 0.055f, 0.01f),
            new(0.105f, 0.088f, 0.082f, 0.006f),
            new(0.125f, 0.102f, 0.098f, 0.002f),
            new(0.136f, 0.112f, 0.11f, 0.0f),
            new(0.136f, 0.114f, 0.114f, 0.0f),
            new(0.126f, 0.106f, 0.112f, -0.002f),
            new(0.1f, 0.084f, 0.092f, -0.006f),
            new(0.07f, 0.058f, 0.066f, -0.008f),
            new(0.034f, 0.028f, 0.036f, -0.008f),
        };
        private static readonly Vector4[] Toonie =
        {
            new(0.078f, 0.07f, 0.06f, 0.01f),
            new(0.116f, 0.096f, 0.084f, 0.006f),
            new(0.140f, 0.104f, 0.096f, 0.004f),
            new(0.152f, 0.108f, 0.102f, 0.002f),
            new(0.148f, 0.110f, 0.108f, 0.002f),
            new(0.138f, 0.106f, 0.108f, 0.0f),
            new(0.118f, 0.094f, 0.1f, -0.004f),
            new(0.084f, 0.068f, 0.076f, -0.006f),
            new(0.044f, 0.036f, 0.044f, -0.006f),
        };
        private static readonly Vector4[] SemiReal =
        {
            new(0.057f, 0.06f, 0.036f, 0.07f),
            new(0.087f, 0.088f, 0.052f, 0.058f),
            new(0.104f, 0.1f, 0.068f, 0.046f),
            new(0.113f, 0.104f, 0.084f, 0.034f),
            new(0.118f, 0.1f, 0.096f, 0.016f),
            new(0.118f, 0.09f, 0.104f, 0.004f),
            new(0.101f, 0.074f, 0.096f, -0.006f),
            new(0.076f, 0.054f, 0.074f, -0.008f),
            new(0.040f, 0.03f, 0.044f, -0.008f),
        };
        private static readonly Vector4[][] Furs = { Kemono, Toonie, SemiReal };

        /// <summary>How far the pixel face's band stands off the head (profile metres, #947).</summary>
        private const float FaceLift = 0.010f;

        /// <summary>The height of the top of the scalp, and of the hair cap over it (profile metres).</summary>
        public const float Crown = 0.250f, HairCrown = 0.276f;

        public Head(Rig r, Vector3 shoulderSide, float scale, float jaw, float dome = 0f, int fur = 0, Real.RealForm? form = null)
        {
            _form = form;
            _dome = dome;
            _fur = fur;
            _wide = 0f;
            var axis = r.HeadTop - r.HeadBase;
            UpAxis = axis.LengthSquared() > 1e-8f ? axis.Normalized() : Vector3.Up;
            Side = (shoulderSide - UpAxis * shoulderSide.Dot(UpAxis)).Normalized();
            Fwd = Side.Cross(UpAxis);
            _base = r.HeadBase;
            K = scale * axis.Length() / 0.19f;
            _jaw = jaw;
            _hatFit = 1f;
            _vs = fur switch { 1 => 0.92f, 2 => 1.14f, _ => 1f };
            if (fur > 0)
            {
                foreach (var row in Furs[fur - 1]) _wide = Mathf.Max(_wide, row.X);
                _hatFit = Profile(0.184f).X / 0.0855f;
            }
        }

        /// <summary>Where the neck goes into the skull: up behind the jaw.</summary>
        public Vector3 NeckTop => _base + (UpAxis * 0.045f - Fwd * 0.012f) * K;

        public Basis Basis => new(Side, UpAxis, Fwd);

        /// <summary>(half width, front depth, back depth, forward offset) at height <paramref name="y"/>.</summary>
        public Vector4 Profile(float y)
        {
            if (_form is { } form)
            {
                float front = form.HeadAt(y, Mathf.Pi / 2f), back = form.HeadAt(y, -Mathf.Pi / 2f), mid = (front - back) * 0.5f;
                return new Vector4(form.HeadAt(y, 0f), front - mid, back + mid, mid);
            }
            if (_fur > 0)
            {
                var fur = Furs[_fur - 1];
                if (y <= Heights[0]) return fur[0];
                for (int i = 1; i < Heights.Length; i++)
                    if (y <= Heights[i]) return fur[i - 1].Lerp(fur[i], (y - Heights[i - 1]) / (Heights[i] - Heights[i - 1]));
                return fur[^1];
            }
            if (y <= Heights[0]) return Soft[0].Lerp(Square[0], _jaw).Lerp(Alien[0], _dome);
            for (int i = 1; i < Heights.Length; i++)
                if (y <= Heights[i])
                {
                    float f = (y - Heights[i - 1]) / (Heights[i] - Heights[i - 1]);
                    var human = Soft[i - 1].Lerp(Soft[i], f).Lerp(Square[i - 1].Lerp(Square[i], f), _jaw);
                    return _dome > 0f ? human.Lerp(Alien[i - 1].Lerp(Alien[i], f), _dome) : human;
                }
            return Soft[^1].Lerp(Alien[^1], _dome);
        }

        private Vector3 Vertex(float y, int k, float inflate)
        {
            if (_form is { } form)
            {
                float t = Mathf.Tau * k / Sides;
                return _base + (UpAxis * Height(y) + (Side * Mathf.Cos(t) + Fwd * Mathf.Sin(t)) * (form.HeadAt(y, t) + inflate)) * K;
            }
            var p = Profile(y);
            float a = Mathf.Tau * k / Sides, c = Mathf.Cos(a), sn = Mathf.Sin(a);
            float z = sn > 0 ? (p.Y + inflate) * sn : (p.Z + inflate) * sn;
            return _base + (UpAxis * y * _vs + Side * (p.X + inflate) * c + Fwd * (z + p.W)) * K;
        }

        /// <summary>A point on the head's surface (its flat facets) at height <paramref name="y"/> and angle <paramref name="angle"/> (radians, π/2 the front), lifted <paramref name="lift"/>.</summary>
        public Vector3 Point(float y, float angle, float lift = 0f)
        {
            float t = Mathf.PosMod(angle, Mathf.Tau) / Mathf.Tau * Sides;
            int k = (int)t;
            var p = Vertex(y, k, 0f).Lerp(Vertex(y, k + 1, 0f), t - k);
            var radial = p - Centre(y);
            radial -= UpAxis * radial.Dot(UpAxis);
            return p + radial.Normalized() * lift * K;
        }

        /// <summary>A height of the tables on this head.</summary>
        private float Height(float y) => _form?.HeadY(y) ?? y * _vs;

        /// <summary>The head's axis at height <paramref name="y"/>.</summary>
        public Vector3 Centre(float y) => _base + (UpAxis * Height(y) + Fwd * Profile(y).W) * K;

        /// <summary>The top of the head, or of the hair on it.</summary>
        public Vector3 Top(bool hair) => _form is { } form ? _base + UpAxis * (form.Crown + (hair ? form.HairTop : 0f)) * K : _base + UpAxis * (hair ? HairCrown : Crown) * K * _vs;

        /// <summary>
        /// Where a hat's band rests: the head is round, so a hat sits down over the crown to just
        /// above the brow (0.178), where the head is as wide as the band, a little higher over hair;
        /// back a little, as the skull is deeper behind than in front.
        /// </summary>
        public Vector3 Seat(bool hair) => Centre((hair ? 0.192f : 0.184f) - (_form != null ? HatLower : 0f)) - Fwd * 0.008f * K;

        /// <summary>A real forehead is higher than the drawn one: a hat goes down to the same place over the brow.</summary>
        private const float HatLower = 0.016f;

        /// <summary>The hats' radii (authored for a band of about 0.11 m) on this head.</summary>
        public float HatScale(bool hair)
        {
            if (_form is not { } form) return ClassicHatScale(hair);
            // the band goes round this skull and the hair pressed under it (the classic head's mean radius there is 0.088)
            float mean = 0f;
            for (int k = 0; k < 8; k++) mean += form.HeadAt(0.184f - HatLower, Mathf.Tau * k / 8f) / 8f;
            return K * (mean + (hair ? 0.004f : 0f)) / 0.086f;
        }

        private float ClassicHatScale(bool hair) => K * (hair ? 1.06f : 1f) * (1f + 0.12f * _dome) * _hatFit;

        public bool IsReal => _form != null;

        /// <summary>What a round hat's half width must be to clear a realistic head front and back, before the hat's own margin (0 on the others).</summary>
        public float Reach
        {
            get
            {
                if (_form is not { } form) return 0f;
                float most = 0f;
                for (int k = 0; k < 12; k++) most = Mathf.Max(most, form.HeadAt(0.150f, Mathf.Tau * k / 12f));
                return (most - 0.008f) * K;
            }
        }

        /// <summary>Half the head's width at its widest, with hair on or not.</summary>
        public float HalfWidth(bool hair) => _form is { } form ? (form.HeadAt(0.13f, 0f) + (hair ? form.HairSide : 0f)) * K : ((_fur > 0 ? _wide : 0.086f + 0.014f * _dome) + (hair ? 0.013f : 0f)) * K;

        private Vector3[] Ring(RingPool pool, float y, float inflate, float rise = 0f)
        {
            var ring = pool.Ring(Sides);
            for (int k = 0; k < Sides; k++) ring[k] = Vertex(y, k, inflate) + UpAxis * rise * K;
            return ring;
        }

        public void Draw(MeshScratch s, Color skin)
        {
            var pool = Rings;
            pool.Begin();
            for (int i = 0; i < Heights.Length; i++) pool.Sections.Add(Ring(pool, Heights[i], 0f));
            s.Loft(pool.Sections, pool.Fill(skin), skin);
        }

        /// <summary>
        /// The pixel face: a band over the front of the head, from brow to chin, drawn from <paramref name="face"/>
        /// by the shader (#657); its vertex colour is the eye colour. 1 cm proud (#947): its rows and columns are
        /// chords across the head's facets, so at 4 mm parts of it came within 2 mm of the skin and z-fought it.
        /// </summary>
        public void Face(MeshScratch s, FaceGenome face, Color eyes)
        {
            // a fursuit's face band sits on its big round head with the eyes at or just above the middle, a wide band so
            // the huge eyes sit well apart; the muzzle goes below them and the mouth under that
            ReadOnlySpan<float> rows = _fur > 0 ? [0.235f, 0.176f, 0.118f, 0.059f, 0.000f] : [0.178f, 0.135f, 0.090f, 0.045f, 0.010f];
            // #2556: a row under the chin (v 1.19) lets a roar's or a belt's mouth reach it; the shader draws nothing else there
            if (_fur == 0) rows = [0.178f, 0.135f, 0.090f, 0.045f, 0.010f, -0.004f];
            const int columns = 9;
            float spread = _fur > 0 ? 156f : 145f;
            var pool = Rings;
            pool.Begin();
            for (int r = 0; r < rows.Length; r++)
            {
                var row = pool.Ring(columns);
                for (int i = 0; i < columns; i++)
                    row[i] = Point(rows[r], Mathf.DegToRad(Mathf.Lerp(spread, 180f - spread, i / (columns - 1f))), r == 0 && _fur > 0 ? FaceLift + 0.012f : FaceLift);
                pool.Sections.Add(row);
            }
            var (low, high) = face.Code;
            s.FaceBand(pool.Sections, new Rect2(0f, 0f, 1f, 1f), FaceMark(eyes), Centre(0.10f), new Vector2(low, high), _fur == 0 ? 1.19f : 0f);
        }

        /// <summary>Where an ear is (<paramref name="side"/> −1 the figure's right, +1 its left).</summary>
        public Vector3 Ear(float side) => _form is { } form ? _base + (Side * form.Ear.X * side + UpAxis * form.Ear.Y + Fwd * form.Ear.Z) * K : Point(0.095f, side > 0 ? 0f : Mathf.Pi, 0.006f) - Fwd * 0.004f * K;

        public void Ears(MeshScratch s, Color skin)
        {
            foreach (float sgn in stackalloc[] { -1f, 1f })
                s.Box(Ear(sgn), new Vector3(0.016f, 0.048f, 0.030f) * K, skin, Basis);
        }

        private const float Deg = Mathf.Pi / 180f;

        /// <summary>
        /// A strand of hair through <paramref name="points"/> (position, radius), one loft, tapering where it starts so
        /// its end stays under the cap: six sides in the lit styles and four in PS1.
        /// </summary>
        private static void Strand(MeshScratch s, Color colour, ReadOnlySpan<Vector4> points)
        {
            var pool = Rings;
            pool.Begin();
            int sides = s.Smooth ? 6 : 4;
            var u = Vector3.Zero;
            for (int i = 0; i < points.Length; i++)
            {
                var at = new Vector3(points[i].X, points[i].Y, points[i].Z);
                var next = points[Math.Min(i + 1, points.Length - 1)];
                var before = points[Math.Max(i - 1, 0)];
                var along = new Vector3(next.X - before.X, next.Y - before.Y, next.Z - before.Z).Normalized();
                // carried along the strand without twisting
                u = u == Vector3.Zero ? along.Cross(Mathf.Abs(along.Y) < 0.9f ? Vector3.Up : Vector3.Right).Normalized()
                    : (u - along * u.Dot(along)).Normalized();
                var v = along.Cross(u);
                var ring = pool.Ring(sides);
                for (int k = 0; k < sides; k++)
                {
                    float t = Mathf.Tau * k / sides;
                    ring[k] = at + (u * Mathf.Cos(t) + v * Mathf.Sin(t)) * points[i].W;
                }
                pool.Sections.Add(ring);
            }
            s.Loft(pool.Sections, pool.Fill(colour), colour, averaged: true);
        }

        private static void Strand(MeshScratch s, Color colour, Vector3 a, float ra, Vector3 b, float rb, Vector3 c, float rc)
        {
            ReadOnlySpan<Vector4> points = [Knot(a, ra), Knot(b, rb), Knot(c, rc)];
            Strand(s, colour, points);
        }

        private static Vector4 Knot(Vector3 at, float radius) => new(at.X, at.Y, at.Z, radius);

        /// <summary>A lock of hair from the scalp out to <paramref name="lift"/> off it, rooted thin inside the cap and pointed.</summary>
        private void Lock(MeshScratch s, Color colour, float y0, float a0, float y1, float a1, float lift, float r)
        {
            var root = Point(y0, a0 * Deg, 0.002f);
            var tip = Point(y1, a1 * Deg, lift);
            var middle = Point(Mathf.Lerp(y0, y1, 0.4f), Mathf.Lerp(a0, a1, 0.4f) * Deg, Mathf.Lerp(0.010f, lift, 0.5f) + 0.004f);
            Strand(s, colour, root, r * 0.25f * K, middle, r * 0.9f * K, tip, 0.003f * K);
        }

        /// <summary>A spike off the scalp along the head's outward normal there, tilted up by <paramref name="rise"/>.</summary>
        private void Spike(MeshScratch s, Color colour, float y, float a, float length, float rise, float r)
        {
            var root = Point(y, a * Deg, 0f);
            var outward = (root - Centre(y)).Normalized();
            var way = (outward * (1f - rise) + UpAxis * rise).Normalized();
            Strand(s, colour, root, r * 0.55f * K, root + way * length * 0.3f * K, r * 0.8f * K, root + way * length * K, 0.003f * K);
        }

        /// <summary>A Mohawk's crest: one ridge over the midline, brow to nape, and a spike standing on each of its points.</summary>
        private void Crest(MeshScratch s, Color colour)
        {
            // (height, forward offset from the head's axis), front to back over the dome
            ReadOnlySpan<Vector2> line =
            [
                new(0.212f, 0.066f), new(0.242f, 0.048f), new(0.262f, 0.016f), new(0.264f, -0.024f),
                new(0.250f, -0.062f), new(0.222f, -0.086f), new(0.180f, -0.100f),
            ];
            var pool = Rings;
            pool.Begin();
            var middle = _base + UpAxis * 0.160f * K * _vs - Fwd * 0.010f * K;
            for (int i = 0; i < line.Length; i++)
            {
                var at = Ridge(line[i]);
                var outward = (at - middle).Normalized();
                var ring = pool.Ring(3);
                ring[0] = at - outward * 0.012f * K - Side * 0.020f * K;
                ring[1] = at + outward * 0.028f * K;
                ring[2] = at - outward * 0.012f * K + Side * 0.020f * K;
                pool.Sections.Add(ring);
            }
            s.Loft(pool.Sections, pool.Fill(colour), colour);
            foreach (var point in line)
            {
                var at = Ridge(point);
                var way = ((at - middle).Normalized() * 0.4f + UpAxis * 0.6f).Normalized();
                Strand(s, colour, at, 0.022f * K, at + way * 0.035f * K, 0.017f * K, at + way * 0.11f * K, 0.002f * K);
            }
        }

        // a point of the Mohawk's midline: on the cap, which follows the head's own depth
        private Vector3 Ridge(Vector2 point)
        {
            var p = Profile(point.X);
            float z = point.Y - p.W;
            float depth = z >= 0 ? p.Y : p.Z;
            z = Mathf.Clamp(z, -depth - 0.006f, depth + 0.006f);
            return _base + (UpAxis * point.X * _vs + Fwd * (p.W + z)) * K;
        }

        /// <summary>
        /// The hair as a cap over the crown <paramref name="inflate"/> off the scalp, closed in a low dome. The hairline
        /// slants: just above the face band across the brow (the same band, #947: they never overlap), down over the
        /// ears, low at the nape, so short hair does not sit on the head like a beanie.
        /// </summary>
        private void Cap(MeshScratch s, Color colour, float inflate = 0.013f, HairCover cover = HairCover.None)
        {
            // a little further out under what sits on the hair (a party hat), or their faces lie within a few mm
            // and z-fight
            if (cover == HairCover.Worn) inflate += 0.003f;
            // a realistic head wears a cap only under the beehive: its shape there is the realistic look's own
            if (_form != null && cover != HairCover.Hat)
            {
                RealCap(s, colour, inflate);
                return;
            }
            // under a hat the cap ends just inside its band, close to the scalp: nothing of it can reach the hat's crown
            bool hat = cover == HairCover.Hat;
            if (hat) inflate = Mathf.Min(inflate, HatCapInflate);
            var pool = Rings;
            pool.Begin();
            // a ring at every height the scalp bends at (above the hairline), so no chord of the cap cuts into it
            ReadOnlySpan<float> levels = [0f, 0.105f, 0.160f, 0.212f, 0.238f, Crown];
            foreach (float level in levels)
            {
                if (hat && level > HatLine) break;
                var ring = pool.Ring(Sides);
                for (int k = 0; k < Sides; k++)
                {
                    float line = Mathf.Lerp(0.060f, BrowLine, Mathf.SmoothStep(-0.6f, 0.45f, Mathf.Sin(Mathf.Tau * k / Sides)));
                    // over the crown's dome (#671) the scalp is nearly flat: raise the top two, or they z-fight it (#947)
                    ring[k] = Vertex(Mathf.Max(level, line), k, inflate) + UpAxis * (level >= 0.238f ? inflate * 0.5f : 0f) * K;
                }
                pool.Sections.Add(ring);
            }
            if (hat)
            {
                var rim = pool.Ring(Sides);
                for (int k = 0; k < Sides; k++) rim[k] = Vertex(HatLine, k, inflate);
                pool.Sections.Add(rim);
                s.Loft(pool.Sections, pool.Fill(colour), colour, averaged: true);
                return;
            }
            // closed in a dome up to HairCrown's height (for a cap of the usual thickness), no flat lid
            ReadOnlySpan<Vector2> dome = [new(0.72f, 1.35f), new(0.40f, 1.82f), new(0.04f, 2f)];
            var centre = Centre(Crown);
            foreach (var step in dome)
            {
                var ring = pool.Ring(Sides);
                for (int k = 0; k < Sides; k++) ring[k] = centre.Lerp(Vertex(Crown, k, inflate), step.X) + UpAxis * step.Y * inflate * K;
                pool.Sections.Add(ring);
            }
            s.Loft(pool.Sections, pool.Fill(colour), colour, averaged: true);
        }

        private void RealCap(MeshScratch s, Color colour, float inflate)
        {
            var pool = Rings;
            pool.Begin();
            var hairline = pool.Ring(Sides);
            for (int k = 0; k < Sides; k++)
            {
                float front = (Mathf.Sin(Mathf.Tau * k / Sides) + 1f) * 0.5f;
                // 1.2 cm proud of the face band over the brow, or the two z-fight (#947)
                float over = Mathf.Lerp(inflate, Mathf.Max(inflate, FaceLift + 0.012f), Mathf.SmoothStep(0.7f, 0.93f, front));
                hairline[k] = Vertex(Mathf.Lerp(0.060f, 0.172f, front), k, over);
            }
            pool.Sections.Add(hairline);
            pool.Sections.Add(Ring(pool, 0.200f, inflate));
            pool.Sections.Add(Ring(pool, 0.238f, inflate, inflate * 0.5f));
            pool.Sections.Add(Ring(pool, Crown, inflate, inflate * 0.5f));
            pool.Sections.Add(Ring(pool, Crown + inflate * 2f, inflate - 0.013f));
            s.Loft(pool.Sections, pool.Fill(colour), colour);
        }

        /// <summary>The front hairline: clear of the face band's top row (0.178).</summary>
        private const float BrowLine = 0.182f;

        /// <summary>Under a hat no hair goes above this (every hat covers it: the helmet's edge is at 0.180, the witch hat's brim at 0.187).</summary>
        private const float HatLine = 0.186f, HatCapInflate = 0.009f, HatFlat = 0.5f;

        /// <summary>
        /// Hair hanging round the back and sides down to <paramref name="end"/> (profile height, below 0 past the chin),
        /// open over the face: one closed sheet that leaves the cap from under it and flares to <paramref name="flare"/>.
        /// A long one (past the chin) draws back behind the ears and hangs as a curtain down the back, between the
        /// shoulders, to a level hem.
        /// </summary>
        private void Fall(MeshScratch s, Color colour, float end, float flare, bool hat, float gapAngle = 1.05f)
        {
            const int columns = 9;
            float dome = 0.018f * _dome;   // the aliens' head is wider
            bool curtain = end < -0.05f;
            var pool = Rings;
            pool.Begin();
            Span<Vector3> outer = stackalloc Vector3[7];
            Span<Vector3> inner = stackalloc Vector3[7];
            for (int i = 0; i < columns; i++)
            {
                // round the back from one side of the face to the other
                float t = i / (columns - 1f);
                float a = Mathf.Pi / 2f + gapAngle + (Mathf.Tau - 2f * gapAngle) * t;
                int rows = curtain ? 7 : 4;
                for (int face = 0; face < 2; face++)
                {
                    float proud = face == 0 ? 0f : -0.011f;   // the sheet's inner face, under the outer
                    Span<Vector3> at = face == 0 ? outer : inner;
                    at[0] = Point(hat ? HatLine : 0.200f, a, 0.009f + proud * 0.5f);
                    at[1] = Point(0.130f, a, (hat ? 0.021f : 0.024f) + proud);   // (still over the ears under a hat)
                    if (!curtain)
                    {
                        float low = Mathf.Max(end * 0.5f + 0.04f, -0.015f);
                        at[2] = Around(low, a, Mathf.Lerp(0.100f, flare, 0.5f) + dome + proud);
                        at[3] = Around(end, a, flare + dome + proud);
                        continue;
                    }
                    // the front edge over the ear, clear of it (or the two z-fight), then behind the neck
                    at[2] = Around(0.085f, a, 0.118f + dome + proud, -0.018f + proud);
                    at[3] = Around(0.025f, a, 0.114f + dome + proud, -0.052f + proud);
                    at[4] = Drape(-0.045f, t, 0.104f + dome, face, 0.7f, a);
                    at[5] = Drape(-0.105f, t, 0.104f + dome, face, 1f, a);
                    at[6] = Drape(end, t, 0.106f + dome, face, 1f, a);
                }
                var ring = pool.Ring(2 * rows);
                for (int j = 0; j < rows; j++) { ring[j] = outer[j]; ring[2 * rows - 1 - j] = inner[j]; }
                pool.Sections.Add(ring);
            }
            s.Loft(pool.Sections, pool.Fill(colour), colour, averaged: true);
        }

        // a point of a fall at height y round the head's axis, never further forward than front
        private Vector3 Around(float y, float a, float radius, float front = 1f) =>
            _base + (UpAxis * y * _vs + Side * radius * Mathf.Cos(a) + Fwd * Mathf.Min(radius * Mathf.Sin(a) - 0.012f, front)) * K;

        // a point of a long fall's curtain below the jaw (t across it, 0 to 1): a shallow curve behind the back, its
        // middle deepest, 2.5 cm thick, narrow enough to pass between the deltoids; blend 1 is the curtain alone
        private Vector3 Drape(float y, float t, float half, int face, float blend, float a)
        {
            float u = (t - 0.5f) * 2f, mid = Mathf.Cos(u * Mathf.Pi / 2f);
            // the columns run from one side to the other as the angles do: the first is at -X
            float x = half * Mathf.Sin(u * Mathf.Pi / 2f);
            float z = -0.112f - 0.040f * mid + (face == 0 ? 0f : 0.025f);
            var from = new Vector2(0.112f * Mathf.Cos(a), Mathf.Min(0.112f * Mathf.Sin(a) - 0.012f, -0.07f));
            var to = new Vector2(x, z);
            var v = from.Lerp(to, blend);
            return _base + (UpAxis * y * _vs + Side * v.X + Fwd * v.Y) * K;
        }

        /// <summary>A lock beside the face: along the temple and the cheek, then hanging straight below the jaw.</summary>
        private void SideLock(MeshScratch s, Color colour, float a, float y1, float lift, float r)
        {
            float cheek = Mathf.Max(y1, 0.045f);
            var root = Point(0.190f, a * Deg, 0.002f);
            var temple = Point(Mathf.Lerp(0.190f, cheek, 0.45f), a * Deg, 0.010f);
            var low = Point(cheek, a * Deg, lift * 0.3f + 0.004f);
            var tip = low - UpAxis * Mathf.Max(cheek - y1, 0.02f) * _vs * K;
            ReadOnlySpan<Vector4> lock_ = [Knot(root, r * 0.25f * K), Knot(temple, r * 0.85f * K), Knot(low, r * 0.6f * K), Knot(tip, 0.003f * K)];
            Strand(s, colour, lock_);
        }

        private enum Fringe { None, Short, Locks, Spiky, Blunt, Swept }

        private void Bangs(MeshScratch s, Color colour, Fringe fringe, bool hat)
        {
            float brim = hat ? HatLine : 1f, flat = hat ? HatFlat : 1f;   // a fringe under a hat starts inside its band, pressed flat
            ReadOnlySpan<float> at = [58f, 74f, 90f, 106f, 122f];
            switch (fringe)
            {
                case Fringe.Short:
                    for (int i = 0; i < at.Length; i++) Lock(s, colour, Mathf.Min(0.225f, brim), at[i], hat ? 0.168f : 0.185f, at[i] + (i - 2) * 3f, 0.018f * flat, 0.024f * flat);
                    break;
                case Fringe.Locks:
                case Fringe.Spiky:
                    for (int i = 0; i < at.Length; i++)
                        Lock(s, colour, Mathf.Min(0.215f, brim), at[i], fringe == Fringe.Spiky ? 0.142f : 0.150f, at[i] + (i - 2) * 4f, 0.020f * flat, 0.028f * flat);
                    break;
                case Fringe.Blunt:
                {
                    // cut straight across just above the brows: a sheet round the front of the head, out from under the cap
                    const int columns = 7;
                    var pool = Rings;
                    pool.Begin();
                    for (int i = 0; i < columns; i++)
                    {
                        float a = Mathf.DegToRad(Mathf.Lerp(34f, 146f, i / (columns - 1f)));
                        var ring = pool.Ring(4);
                        ring[0] = Point(Mathf.Min(0.214f, brim), a, 0.008f);
                        ring[1] = Point(0.180f, a, 0.019f * flat);
                        ring[2] = Point(0.150f, a, 0.018f * flat);
                        ring[3] = Point(0.150f, a, FaceLift + 0.003f);
                        pool.Sections.Add(ring);
                    }
                    s.Loft(pool.Sections, pool.Fill(colour), colour);
                    break;
                }
                case Fringe.Swept:
                    // long locks all swept to one side, the longest down over one eye
                    for (int i = 0; i < at.Length; i++)
                        Lock(s, colour, Mathf.Min(0.222f, brim), at[i] - 8f, Mathf.Lerp(0.165f, 0.085f, i / 4f), at[i] + 22f, 0.022f * flat, 0.030f * flat);
                    break;
            }
        }

        /// <summary>
        /// The hair. Under a hat (<paramref name="cover"/>) only what would show under a brim is
        /// drawn: the fringe and hair falling past it, no spikes, crest, quiff, bun or tails.
        /// </summary>
        public void Hair(MeshScratch s, HairStyle style, Color colour, Color skin, HairCover cover = HairCover.None)
        {
            bool hat = cover == HairCover.Hat;
            switch (style)
            {
                case HairStyle.None:
                    return;

                case HairStyle.Spiky:
                    Cap(s, colour, cover: cover);
                    Bangs(s, colour, Fringe.Spiky, hat);
                    if (hat) break;
                    // spikes off the crown, out and up, longer at the back
                    for (int i = 0; i < 9; i++)
                    {
                        float a = i * 40f + 20f;
                        Spike(s, colour, 0.230f, a, Mathf.Sin(a * Deg) < 0 ? 0.14f : 0.10f, 0.45f, 0.032f);
                    }
                    Lock(s, colour, 0.20f, 15f, 0.08f, 12f, 0.02f, 0.026f);
                    Lock(s, colour, 0.20f, 165f, 0.08f, 168f, 0.02f, 0.026f);
                    break;

                case HairStyle.Bob:
                case HairStyle.Long:
                {
                    bool longHair = style == HairStyle.Long;
                    Cap(s, colour, cover: cover);
                    Bangs(s, colour, Fringe.Locks, hat);
                    Fall(s, colour, longHair ? -0.20f : 0.005f, longHair ? 0.125f : 0.108f, hat);
                    SideLock(s, colour, 24f, longHair ? -0.045f : 0.02f, 0.04f, 0.032f);
                    SideLock(s, colour, 156f, longHair ? -0.045f : 0.02f, 0.04f, 0.032f);
                    break;
                }

                case HairStyle.Ponytail:
                {
                    Cap(s, colour, cover: cover);
                    Bangs(s, colour, Fringe.Locks, hat);
                    Tail(s, colour, Point(hat ? 0.085f : 0.170f, -90f * Deg, 0.012f), -Fwd, (-UpAxis * 0.9f - Fwd * 0.35f).Normalized(), 0.26f);
                    // long strands in front of the ears
                    SideLock(s, colour, 12f, -0.07f, 0.025f, 0.022f);
                    SideLock(s, colour, 168f, -0.07f, 0.025f, 0.022f);
                    break;
                }

                case HairStyle.Short:
                    Cap(s, colour, 0.0105f, cover);
                    Bangs(s, colour, Fringe.Short, hat);
                    break;

                case HairStyle.Quiff:
                    Cap(s, colour, 0.010f, cover);
                    if (hat) break;
                    // the front swept up and forward over the brow, tallest in the middle
                    foreach (float a in stackalloc[] { 58f, 74f, 90f, 106f, 122f })
                    {
                        float tall = 1f - Mathf.Abs(a - 90f) / 110f;
                        ReadOnlySpan<Vector4> wave =
                        [
                            Knot(Point(0.198f, a * Deg, -0.004f), 0.026f * K),
                            Knot(Point(0.228f, a * Deg, 0.020f + 0.022f * tall) + UpAxis * 0.016f * tall * K, 0.036f * K),
                            Knot(Point(0.252f, a * Deg, 0.018f + 0.024f * tall) + UpAxis * 0.040f * tall * K, 0.028f * K),
                            Knot(Point(0.268f, a * Deg, 0.006f) + UpAxis * 0.028f * tall * K, 0.008f * K),
                        ];
                        Strand(s, colour, wave);
                    }
                    break;

                case HairStyle.Shaggy:
                    Cap(s, colour, cover: cover);
                    Bangs(s, colour, Fringe.Locks, hat);
                    // short locks falling all round the sides and the back, over the ears
                    for (int i = 0; i < 9; i++)
                    {
                        float a = 150f + i * 30f;
                        Lock(s, colour, hat ? HatLine : 0.20f, a, 0.075f, a + 6f, 0.026f * (hat ? HatFlat : 1f), 0.030f * (hat ? HatFlat : 1f));
                    }
                    Lock(s, colour, hat ? HatLine : 0.20f, 20f, 0.075f, 18f, 0.026f * (hat ? HatFlat : 1f), 0.030f * (hat ? HatFlat : 1f));
                    break;

                case HairStyle.Mohawk:
                {
                    // the sides shaved: a scalp just darker than the skin, then a crest front to back
                    if (_form == null) Cap(s, skin.Lerp(colour, 0.35f), 0.0098f, cover);   // (a realistic scalp is its own)
                    if (hat) break;
                    Crest(s, colour);
                    break;
                }

                case HairStyle.BluntBangs:
                    Cap(s, colour, cover: cover);
                    Bangs(s, colour, Fringe.Blunt, hat);
                    Fall(s, colour, -0.22f, 0.118f, hat);
                    // the straight side locks of a hime cut, cut at the jaw
                    foreach (float a in stackalloc[] { 22f, 158f })
                        SideLock(s, colour, a, 0.0f, 0.028f, 0.034f);
                    break;

                case HairStyle.SideSwept:
                    Cap(s, colour, cover: cover);
                    Bangs(s, colour, Fringe.Swept, hat);
                    Fall(s, colour, 0.0f, 0.110f, hat);
                    break;

                case HairStyle.Twintails:
                    Cap(s, colour, cover: cover);
                    Bangs(s, colour, Fringe.Locks, hat);
                    if (hat) break;
                    foreach (float a in stackalloc[] { 15f, 165f })
                    {
                        var outward = (Point(0.20f, a * Deg) - Centre(0.20f)).Normalized();
                        Tail(s, colour, Point(0.20f, a * Deg, 0.012f), outward, (-UpAxis * 0.95f + outward * 0.10f - Fwd * 0.12f).Normalized(), 0.30f);
                    }
                    break;

                case HairStyle.PunkBeehive:
                {
                    // #2555: a cap wider than the skull (teased), a heavy blunt fringe over the whole forehead whose lower edge is chunky
                    // and uneven, side locks framing the face down to the jaw (the ears' hoops hang below them), the nape short
                    Cap(s, colour, 0.028f, cover);
                    Bangs(s, colour, Fringe.Blunt, hat);
                    // the fringe's chunks: blunt tubes reaching to the brows, each its own length
                    // under a hat all of it is flat and starts below the hat's edge
                    float fringeTop = hat ? 0.176f : 0.196f, fringeOff = hat ? 0.012f : 0.026f, fringeThick = hat ? 0.018f : 0.032f;
                    ReadOnlySpan<float> chunkAt = [52f, 66f, 80f, 94f, 108f, 122f, 136f];
                    ReadOnlySpan<float> chunkTo = [0.140f, 0.150f, 0.136f, 0.147f, 0.138f, 0.150f, 0.142f];
                    for (int i = 0; i < chunkAt.Length; i++)
                        s.Tube(Point(fringeTop, chunkAt[i] * Deg, fringeOff), Point(chunkTo[i], chunkAt[i] * Deg + (i - 3) * 0.02f, fringeOff + 0.002f), fringeThick * K, (fringeThick - 0.006f) * K, colour, 5);
                    // the sides: a lock in front of each ear down to the jaw, and the fall behind them
                    foreach (float a in stackalloc[] { 14f, 166f })
                    {
                        s.Tube(Point(hat ? 0.160f : 0.190f, a * Deg, hat ? 0.014f : 0.022f), Point(0.065f, a * Deg, 0.026f), (hat ? 0.022f : 0.036f) * K, 0.030f * K, colour, 5);
                        s.Tube(Point(0.065f, a * Deg, 0.026f), Point(0.030f, (a < 90f ? a + 6f : a - 6f) * Deg, 0.028f), 0.030f * K, 0.018f * K, colour, 5);
                    }
                    // one rounded mass from the crown down into the nape, widest at the crown, tapering below it (behind the ears)
                    var backTop = Centre(hat ? 0.160f : 0.22f) - Fwd * 0.036f * K;
                    var backEnd = Centre(0.015f) - Fwd * 0.036f * K;
                    s.Tube(backTop, backEnd, (hat ? 0.076f : 0.116f) * K, 0.082f * K, colour, 10);
                    foreach (float a in stackalloc[] { 232f, 270f, 308f })
                    {
                        var at = Point(0.085f, a * Deg, 0.040f);
                        s.Tube(at, at + (Point(0.085f, a * Deg, 0.040f) - Centre(0.085f)).Normalized() * 0.012f * K - UpAxis * 0.03f * K, 0.030f * K, 0.012f * K, colour, 5);
                    }
                    if (hat) break;
                    // the teased crown: a rounded mass wider than the skull, tilted back, ragged chunks breaking its outline,
                    // and a small soft tuft at the back of it
                    var root = Point(0.218f, -90f * Deg, 0.006f);
                    var dir = (UpAxis * 0.92f - Fwd * 0.40f).Normalized();
                    var mid = root + dir * 0.050f * K;
                    s.Tube(root - dir * 0.09f * K, mid, 0.114f * K, 0.120f * K, colour, 10);
                    s.Tube(mid, mid + dir * 0.050f * K, 0.120f * K, 0.095f * K, colour, 10);
                    s.Tube(mid + dir * 0.050f * K, mid + dir * 0.075f * K, 0.095f * K, 0.040f * K, colour, 10);
                    ReadOnlySpan<Vector2> chunks = [new(40f, 0.05f), new(100f, 0.04f), new(150f, 0.055f), new(210f, 0.045f), new(255f, 0.05f), new(300f, 0.04f), new(335f, 0.055f)];
                    foreach (var c in chunks)
                    {
                        var at = Point(0.235f, c.X * Deg, 0.01f);
                        var outward = (at - Centre(0.235f)).Normalized();
                        s.Tube(at, at + (outward * 0.8f + UpAxis * 0.5f).Normalized() * c.Y * 0.6f * K, 0.040f * K, 0.020f * K, colour, 5);
                    }
                    var knot = root + dir * 0.06f * K - Fwd * 0.03f * K;
                    s.Tube(knot, knot + (dir - Fwd * 0.35f).Normalized() * 0.055f * K, 0.045f * K, 0.022f * K, colour, 6);
                    foreach (var tilt in stackalloc[] { -0.7f, 0.7f })
                    {
                        var tip = knot + (dir - Fwd * 0.35f).Normalized() * 0.05f * K;
                        s.Tube(tip, tip + (dir + Side * tilt).Normalized() * 0.04f * K, 0.016f * K, 0.002f * K, colour, 4);
                    }
                    break;
                }

                case HairStyle.Bun:
                {
                    Cap(s, colour, cover: cover);
                    Bangs(s, colour, Fringe.Short, hat);
                    if (hat) break;
                    var root = Point(0.225f, -90f * Deg, 0.010f);
                    var dir = (-Fwd * 0.6f + UpAxis * 0.8f).Normalized();
                    s.Tube(root, root + dir * 0.04f * K, 0.050f * K, 0.060f * K, colour, 8);
                    s.Tube(root + dir * 0.04f * K, root + dir * 0.09f * K, 0.060f * K, 0.025f * K, colour, 8);
                    break;
                }
            }
        }

        /// <summary>
        /// A tail of hair: gathered out of the cap at <paramref name="root"/>, a band round it, out along
        /// <paramref name="outward"/>, then hanging along <paramref name="hang"/>.
        /// </summary>
        private void Tail(MeshScratch s, Color colour, Vector3 root, Vector3 outward, Vector3 hang, float length)
        {
            var tie = root + outward * 0.022f * K;
            var bend = tie + (hang * 0.4f + outward * 0.6f).Normalized() * 0.045f * K;
            Strand(s, colour, root - outward * 0.030f * K, 0.052f * K, root, 0.040f * K, tie, 0.022f * K);
            s.Tube(tie - outward * 0.006f * K, tie + outward * 0.008f * K, 0.027f * K, 0.027f * K, colour.Darkened(0.4f), 6);
            ReadOnlySpan<Vector4> fall =
            [
                Knot(tie, 0.022f * K), Knot(bend, 0.040f * K), Knot(bend + hang * length * 0.45f * K, 0.033f * K),
                Knot(bend + hang * length * 0.75f * K, 0.022f * K), Knot(bend + hang * length * K, 0.004f * K),
            ];
            Strand(s, colour, fall);
        }
    }
}
