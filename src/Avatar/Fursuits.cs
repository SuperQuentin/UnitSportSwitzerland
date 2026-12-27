using Godot;

namespace UnitSport.Avatar;

/// <summary>The Godot side of <see cref="Fursuit"/> (#2178): the code itself is plain C# (<c>FursuitCode.cs</c>, unit tested).</summary>
public static class FursuitColours
{
    /// <summary>
    /// The <see cref="Avatar.Face.FaceGenome"/> preset a suit's face is: <c>Fursuit.EyeShape</c> 0 is its head type's own
    /// (kemono, toon, snout eyes: presets 19-21), 1-3 pick those three, and 4 up are the older presets from 0.
    /// </summary>
    public static int FaceOf(Fursuit suit) => suit.EyeShape switch
    {
        0 => 19 + (int)suit.Head,
        <= 3 => 18 + suit.EyeShape,
        _ => suit.EyeShape - 4,
    };

    /// <summary>The colour of a suit's 8-bit RGB.</summary>
    public static Color ToColor(this Rgb c) => new(c.R / 255f, c.G / 255f, c.B / 255f);
}

/// <summary>Which suit each rider wears (#2178), the way <c>Appearance.Register</c> does for their figure: rides draw their rider from a rider index alone.</summary>
public static class FursuitRegistry
{
    private static readonly Dictionary<int, Fursuit> Worn = new();

    /// <summary>The suit of a code from a peer: null for empty, too long or malformed (<see cref="Fursuit.Decode"/> never throws).</summary>
    public static Fursuit? Parse(string? code) => Fursuit.Decode(code);

    /// <summary>Records what <paramref name="rider"/> wears, or forgets it when <paramref name="code"/> is empty or bad.</summary>
    public static void Register(int rider, string? code)
    {
        if (Parse(code) is { } suit) Worn[rider] = suit;
        else Worn.Remove(rider);
    }

    /// <summary>What <paramref name="rider"/> wears, or null.</summary>
    public static Fursuit? For(int rider) => Worn.TryGetValue(rider, out var s) ? s : null;
}

/// <summary>
/// Sample suits (#2178) for the model viewer and <c>--skincheck</c>: the head types, legs and builds in a few colourings.
/// The named presets (fox, wolf, dragon…) come with the species parts (slice 2).
/// </summary>
public static class Fursuits
{
    /// <summary>A plain suit: the parts of <paramref name="head"/>, <paramref name="legs"/> and <paramref name="build"/> in the given colours.</summary>
    public static Fursuit Make(FursuitHead head = FursuitHead.Kemono, FursuitLegs legs = FursuitLegs.Plantigrade, FursuitBuild build = FursuitBuild.Standard,
        Rgb? main = null, Rgb? secondary = null, Rgb? pads = null, byte eyeShape = 0, byte eyeColour = 1) => Huge(new()
        {
            Head = head, Legs = legs, Build = build, EyeShape = eyeShape, EyeColour = eyeColour,
            Main = main ?? new Rgb(224, 128, 56), Secondary = secondary ?? new Rgb(246, 236, 216), Pads = pads ?? new Rgb(70, 46, 46),
        });

    // the largest eye-size step on the two cute heads
    private static Fursuit Huge(Fursuit suit) => suit.Head == FursuitHead.SemiReal ? suit : suit.WithTune(Fursuit.Tune.EyeSize, 255);

    public static readonly Rgb Orange = new(224, 128, 56), Grey = new(128, 134, 148), Blue = new(70, 130, 220), Pink = new(236, 140, 186),
        Cream = new(246, 236, 216), Charcoal = new(52, 52, 60), Violet = new(140, 90, 200), Green = new(96, 176, 96);

    /// <summary>Head types x legs, each in its own colouring.</summary>
    public static IEnumerable<(string Name, Fursuit Suit)> HeadsAndLegs()
    {
        Rgb[] colours = [Orange, Grey, Blue];
        foreach (var head in Enum.GetValues<FursuitHead>())
            foreach (var legs in Enum.GetValues<FursuitLegs>())
                yield return ($"{head}, {legs}", Make(head, legs, FursuitBuild.Standard, colours[(int)head], Cream));
    }

    /// <summary>The four builds, digitigrade, in a pink and a violet.</summary>
    public static IEnumerable<(string Name, Fursuit Suit)> Builds()
    {
        foreach (var build in Enum.GetValues<FursuitBuild>())
            yield return ($"Build {build}", Make(FursuitHead.Kemono, FursuitLegs.Digitigrade, build, build == FursuitBuild.Chubby ? Violet : Pink, Cream));
    }

    /// <summary>A few colourings and tunes: pale, dark, a big head with a long muzzle, a small head, big paws and deep pads.</summary>
    public static IEnumerable<(string Name, Fursuit Suit)> Colourings()
    {
        yield return ("Cream and grey", Make(FursuitHead.SemiReal, FursuitLegs.Digitigrade, main: Cream, secondary: Grey, pads: Charcoal, eyeColour: 5));
        yield return ("Charcoal", Make(FursuitHead.Kemono, FursuitLegs.Plantigrade, main: Charcoal, secondary: Pink, eyeColour: 4));
        yield return ("Green dragon", Make(FursuitHead.Toonie, FursuitLegs.Digitigrade, FursuitBuild.Padded, Green, Cream, eyeColour: 3));
        yield return ("Big head, long muzzle", Make(FursuitHead.SemiReal, FursuitLegs.Plantigrade, main: Orange)
            .WithTune(Fursuit.Tune.HeadSize, 230).WithTune(Fursuit.Tune.MuzzleLength, 230).WithTune(Fursuit.Tune.MuzzleWidth, 60));
        yield return ("Small head, big paws, deep pads", Make(FursuitHead.Kemono, FursuitLegs.Digitigrade, main: Blue)
            .WithTune(Fursuit.Tune.HeadSize, 40).WithTune(Fursuit.Tune.PawSize, 240).WithTune(Fursuit.Tune.DigiPad, 240));
        yield return ("Big belly", Make(FursuitHead.Toonie, FursuitLegs.Plantigrade, FursuitBuild.Chubby, Orange)
            .WithTune(Fursuit.Tune.Belly, 240));
    }

    /// <summary>Every sample, for the viewer and the skin check.</summary>
    public static IEnumerable<(string Name, Fursuit Suit)> All() => HeadsAndLegs().Concat(Builds()).Concat(Colourings());

    // ---- presets (#2178) ----

    private static Rgb C(int r, int g, int b) => new((byte)r, (byte)g, (byte)b);

    private static PaintLayer L(FursuitRegion region, FursuitPattern pattern, Rgb colour, int size = 6, int offset = 0, bool both = true) =>
        new(region, pattern, colour, (byte)size, (byte)offset, both);

    private static Fursuit Species(FursuitHead head, FursuitLegs legs, FursuitBuild build, FursuitEars ears, FursuitMuzzle muzzle, FursuitTail tail,
        FursuitTufts tufts, FursuitPaws paws, Rgb main, Rgb secondary, Rgb accent, Rgb pads, byte eyeColour, params PaintLayer[] layers) =>
        Huge(new Fursuit
        {
            Head = head, Legs = legs, Build = build, Ears = ears, Muzzle = muzzle, Tail = tail, Tufts = tufts, Paws = paws,
            Main = main, Secondary = secondary, Accent = accent, Pads = pads, EyeShape = 0, EyeColour = eyeColour,
        }.WithLayers(layers));

    /// <summary>
    /// The named suits (#2178) the builder offers and bots wear: ten species, each reading at once from its ears, muzzle, tail,
    /// colours and paint (a fox's white chest and tail tip and dark socks, a tiger's stripes, a raccoon's mask and ringed tail…).
    /// Kemono first (the cutest), then Toonie, then SemiReal.
    /// </summary>
    public static IReadOnlyList<(string Name, Fursuit Suit)> Presets { get; } = BuildPresets();

    private static IReadOnlyList<(string, Fursuit)> BuildPresets()
    {
        var dark = C(58, 38, 32);
        var cream = C(238, 226, 204);   // a warm off-white: pure white blows out under the toon light
        var white = C(234, 228, 216);
        return
        [
            ("Kemono fox", Species(FursuitHead.Kemono, FursuitLegs.Digitigrade, FursuitBuild.Padded, FursuitEars.Fox, FursuitMuzzle.Fox, FursuitTail.Fox,
                FursuitTufts.Cheeks, FursuitPaws.Round, C(232, 128, 52), cream, cream, C(40, 30, 32), 3,
                L(FursuitRegion.EarTips, FursuitPattern.Solid, dark), L(FursuitRegion.Tail, FursuitPattern.Gradient, cream, 2, 5),
                L(FursuitRegion.TailTip, FursuitPattern.Solid, cream), L(FursuitRegion.NeckChest, FursuitPattern.Solid, cream),
                L(FursuitRegion.Legs, FursuitPattern.Tips, dark, 5), L(FursuitRegion.Arms, FursuitPattern.Tips, dark, 3))),
            ("Kemono cat", Species(FursuitHead.Kemono, FursuitLegs.Digitigrade, FursuitBuild.Standard, FursuitEars.Cat, FursuitMuzzle.Cat, FursuitTail.Cat,
                FursuitTufts.None, FursuitPaws.Bare, C(238, 166, 96), cream, C(244, 168, 180), C(236, 138, 150), 2,
                L(FursuitRegion.Back, FursuitPattern.Tabby, C(204, 126, 64), 8), L(FursuitRegion.HeadTop, FursuitPattern.Tabby, C(204, 126, 64), 8),
                L(FursuitRegion.Tail, FursuitPattern.Stripes, C(204, 126, 64), 6), L(FursuitRegion.Muzzle, FursuitPattern.Solid, cream),
                L(FursuitRegion.NeckChest, FursuitPattern.Solid, cream), L(FursuitRegion.Belly, FursuitPattern.Solid, cream),
                L(FursuitRegion.Legs, FursuitPattern.Tips, cream, 3))),
            ("Kemono bunny", Species(FursuitHead.Kemono, FursuitLegs.Plantigrade, FursuitBuild.Padded, FursuitEars.Long, FursuitMuzzle.Bunny, FursuitTail.Bunny,
                FursuitTufts.Cheeks, FursuitPaws.Round, white, C(236, 230, 220), C(240, 184, 190), C(240, 150, 166), 5,
                L(FursuitRegion.Back, FursuitPattern.Patch, C(212, 198, 186), 5), L(FursuitRegion.EyePatch, FursuitPattern.Mask, C(212, 198, 186), 1))),
            ("Kemono bear", Species(FursuitHead.Kemono, FursuitLegs.Plantigrade, FursuitBuild.Chubby, FursuitEars.Round, FursuitMuzzle.Bear, FursuitTail.Bunny,
                FursuitTufts.None, FursuitPaws.Round, C(156, 104, 64), C(226, 196, 154), C(226, 196, 154), C(52, 38, 34), 1,
                L(FursuitRegion.Belly, FursuitPattern.Solid, C(226, 196, 154)), L(FursuitRegion.InnerEars, FursuitPattern.Solid, C(226, 196, 154)))),
            ("Toonie dog", Species(FursuitHead.Toonie, FursuitLegs.Plantigrade, FursuitBuild.Padded, FursuitEars.Floppy, FursuitMuzzle.Dog, FursuitTail.Dog,
                FursuitTufts.None, FursuitPaws.Round, C(236, 198, 140), cream, C(150, 98, 60), C(44, 34, 34), 1,
                L(FursuitRegion.EarTips, FursuitPattern.Solid, C(150, 98, 60)), L(FursuitRegion.Back, FursuitPattern.Patch, C(150, 98, 60), 7),
                L(FursuitRegion.Legs, FursuitPattern.Tips, cream, 4), L(FursuitRegion.NeckChest, FursuitPattern.Solid, cream))),
            ("Toonie dragon", Species(FursuitHead.Toonie, FursuitLegs.Digitigrade, FursuitBuild.Padded, FursuitEars.Horns, FursuitMuzzle.Reptile, FursuitTail.Lizard,
                FursuitTufts.Crest, FursuitPaws.Clawed, C(92, 178, 104), C(238, 232, 160), C(246, 206, 120), C(70, 110, 70), 4,
                L(FursuitRegion.Belly, FursuitPattern.Stripes, C(238, 232, 160), 4), L(FursuitRegion.NeckChest, FursuitPattern.Solid, C(238, 232, 160)),
                L(FursuitRegion.Back, FursuitPattern.Spots, C(64, 140, 84), 3))),
            ("Toonie raccoon", Species(FursuitHead.Toonie, FursuitLegs.Plantigrade, FursuitBuild.Padded, FursuitEars.Round, FursuitMuzzle.Short, FursuitTail.Raccoon,
                FursuitTufts.Cheeks, FursuitPaws.Round, C(150, 150, 162), C(226, 224, 222), C(226, 224, 222), C(36, 32, 38), 1,
                L(FursuitRegion.EyePatch, FursuitPattern.Mask, C(54, 50, 60), 5), L(FursuitRegion.Tail, FursuitPattern.Stripes, C(54, 50, 60), 5),
                L(FursuitRegion.Legs, FursuitPattern.Tips, C(70, 66, 76), 4), L(FursuitRegion.EarTips, FursuitPattern.Solid, C(54, 50, 60)))),
            ("Wolf", Species(FursuitHead.SemiReal, FursuitLegs.Digitigrade, FursuitBuild.Standard, FursuitEars.Wolf, FursuitMuzzle.Wolf, FursuitTail.Wolf,
                FursuitTufts.Cheeks, FursuitPaws.Clawed, C(126, 132, 148), C(222, 220, 216), C(222, 214, 210), C(36, 34, 40), 4,
                L(FursuitRegion.Back, FursuitPattern.Gradient, C(70, 74, 88), 5, 3), L(FursuitRegion.EarTips, FursuitPattern.Solid, C(60, 64, 78)),
                L(FursuitRegion.NeckChest, FursuitPattern.Solid, C(222, 220, 216)), L(FursuitRegion.Legs, FursuitPattern.Tips, C(70, 74, 88), 3))),
            ("Horse", Species(FursuitHead.SemiReal, FursuitLegs.Digitigrade, FursuitBuild.Standard, FursuitEars.Horse, FursuitMuzzle.Horse, FursuitTail.Horse,
                FursuitTufts.Mane, FursuitPaws.Hooves, C(152, 92, 52), C(176, 116, 72), C(50, 32, 28), C(40, 30, 28), 1,
                L(FursuitRegion.Legs, FursuitPattern.Tips, cream, 3), L(FursuitRegion.Muzzle, FursuitPattern.Solid, C(190, 132, 88)))),
            ("Tiger", Species(FursuitHead.SemiReal, FursuitLegs.Digitigrade, FursuitBuild.Padded, FursuitEars.Round, FursuitMuzzle.Cat, FursuitTail.Cat,
                FursuitTufts.Cheeks, FursuitPaws.Round, C(236, 142, 48), cream, cream, C(60, 38, 38), 3,
                L(FursuitRegion.Back, FursuitPattern.Stripes, C(30, 24, 22), 14), L(FursuitRegion.HeadTop, FursuitPattern.Stripes, C(30, 24, 22), 4),
                L(FursuitRegion.Arms, FursuitPattern.Stripes, C(30, 24, 22), 14), L(FursuitRegion.Legs, FursuitPattern.Stripes, C(30, 24, 22), 14), L(FursuitRegion.Belly, FursuitPattern.Solid, cream),
                L(FursuitRegion.NeckChest, FursuitPattern.Solid, cream), L(FursuitRegion.Tail, FursuitPattern.Stripes, C(30, 24, 22), 4),
                L(FursuitRegion.EarTips, FursuitPattern.Solid, C(30, 24, 22)))),
            // the Swiss set (append only): cute first, each told by its ears or horns, colours and one paint touch
            ("Bernese mountain dog", Species(FursuitHead.Toonie, FursuitLegs.Plantigrade, FursuitBuild.Padded, FursuitEars.Floppy, FursuitMuzzle.Dog, FursuitTail.Wolf,
                FursuitTufts.Cheeks, FursuitPaws.Round, C(46, 40, 42), white, C(176, 92, 48), C(36, 30, 32), 1,
                L(FursuitRegion.Cheeks, FursuitPattern.Solid, C(176, 92, 48)), L(FursuitRegion.NeckChest, FursuitPattern.Solid, white),
                L(FursuitRegion.Legs, FursuitPattern.Tips, C(176, 92, 48), 3), L(FursuitRegion.Feet, FursuitPattern.Solid, white),
                L(FursuitRegion.TailTip, FursuitPattern.Solid, white), L(FursuitRegion.InnerEars, FursuitPattern.Solid, C(176, 92, 48)))),
            ("St. Bernard", Species(FursuitHead.Toonie, FursuitLegs.Plantigrade, FursuitBuild.Chubby, FursuitEars.Floppy, FursuitMuzzle.Dog, FursuitTail.Dog,
                FursuitTufts.Cheeks, FursuitPaws.Round, C(156, 84, 50), cream, C(70, 44, 36), C(46, 34, 34), 1,
                L(FursuitRegion.Muzzle, FursuitPattern.Solid, cream), L(FursuitRegion.EyePatch, FursuitPattern.Mask, C(70, 44, 36), 4),
                L(FursuitRegion.NeckChest, FursuitPattern.Solid, cream), L(FursuitRegion.Belly, FursuitPattern.Solid, cream),
                L(FursuitRegion.Legs, FursuitPattern.Tips, cream, 4), L(FursuitRegion.TailTip, FursuitPattern.Solid, cream))),
            ("Alpine ibex", Species(FursuitHead.Kemono, FursuitLegs.Digitigrade, FursuitBuild.Padded, FursuitEars.Ibex, FursuitMuzzle.Short, FursuitTail.Bunny,
                FursuitTufts.None, FursuitPaws.Hooves, C(158, 132, 102), C(226, 208, 176), C(96, 80, 68), C(52, 42, 38), 1,
                L(FursuitRegion.Belly, FursuitPattern.Solid, C(226, 208, 176)), L(FursuitRegion.Back, FursuitPattern.Gradient, C(104, 82, 64), 5, 3),
                L(FursuitRegion.Legs, FursuitPattern.Tips, C(70, 56, 46), 4), L(FursuitRegion.Muzzle, FursuitPattern.Solid, C(226, 208, 176)))),
            ("Chamois", Species(FursuitHead.Kemono, FursuitLegs.Digitigrade, FursuitBuild.Slim, FursuitEars.Hooked, FursuitMuzzle.Short, FursuitTail.Bunny,
                FursuitTufts.None, FursuitPaws.Hooves, C(176, 130, 80), cream, C(40, 34, 30), C(46, 36, 32), 1,
                L(FursuitRegion.Head, FursuitPattern.Solid, cream), L(FursuitRegion.EyePatch, FursuitPattern.Mask, C(54, 42, 34), 3),
                L(FursuitRegion.HeadTop, FursuitPattern.Solid, C(176, 130, 80)), L(FursuitRegion.Back, FursuitPattern.Gradient, C(100, 70, 46), 5, 3),
                L(FursuitRegion.Legs, FursuitPattern.Tips, C(70, 52, 38), 4))),
            ("Alpine marmot", Species(FursuitHead.Toonie, FursuitLegs.Plantigrade, FursuitBuild.Round, FursuitEars.Marmot, FursuitMuzzle.Marmot, FursuitTail.Marmot,
                FursuitTufts.None, FursuitPaws.Round, C(166, 114, 70), C(250, 218, 164), C(166, 114, 70), C(66, 46, 40), 1,
                L(FursuitRegion.Belly, FursuitPattern.Solid, C(250, 218, 164)), L(FursuitRegion.Back, FursuitPattern.Gradient, C(104, 72, 48), 5, 3),
                L(FursuitRegion.Muzzle, FursuitPattern.Solid, C(250, 218, 164)), L(FursuitRegion.HeadTop, FursuitPattern.Solid, C(108, 74, 50)),
                L(FursuitRegion.EarTips, FursuitPattern.Solid, C(84, 58, 42)), L(FursuitRegion.TailTip, FursuitPattern.Solid, C(66, 46, 36)), L(FursuitRegion.Chin, FursuitPattern.Solid, C(250, 218, 164)))),
            ("Lynx", Species(FursuitHead.Kemono, FursuitLegs.Digitigrade, FursuitBuild.Padded, FursuitEars.Fox, FursuitMuzzle.Cat, FursuitTail.Bunny,
                FursuitTufts.Cheeks, FursuitPaws.Round, C(210, 170, 118), cream, C(230, 170, 168), C(70, 50, 46), 3,
                L(FursuitRegion.Back, FursuitPattern.Spots, C(110, 78, 52), 3), L(FursuitRegion.Legs, FursuitPattern.Spots, C(110, 78, 52), 3),
                L(FursuitRegion.EarTips, FursuitPattern.Solid, C(34, 28, 28)), L(FursuitRegion.TailTip, FursuitPattern.Solid, C(34, 28, 28)),
                L(FursuitRegion.Belly, FursuitPattern.Solid, cream), L(FursuitRegion.NeckChest, FursuitPattern.Solid, cream))),
            ("Golden eagle", Species(FursuitHead.Toonie, FursuitLegs.Digitigrade, FursuitBuild.Padded, FursuitEars.None, FursuitMuzzle.Beak, FursuitTail.Horse,
                FursuitTufts.Crest, FursuitPaws.Clawed, C(112, 80, 52), C(214, 166, 84), C(226, 188, 78), C(214, 170, 86), 3,
                L(FursuitRegion.HeadTop, FursuitPattern.Solid, C(214, 166, 84)), L(FursuitRegion.NeckChest, FursuitPattern.Solid, C(214, 166, 84)),
                L(FursuitRegion.Tail, FursuitPattern.Stripes, cream, 5), L(FursuitRegion.Legs, FursuitPattern.Tips, C(214, 166, 84), 4),
                L(FursuitRegion.Arms, FursuitPattern.Tips, C(76, 54, 38), 4))),
            ("Bern bear", Species(FursuitHead.Kemono, FursuitLegs.Plantigrade, FursuitBuild.Chubby, FursuitEars.Round, FursuitMuzzle.Bear, FursuitTail.Bunny,
                FursuitTufts.Cheeks, FursuitPaws.Round, C(116, 72, 44), C(190, 142, 94), C(190, 142, 94), C(50, 36, 34), 1,
                L(FursuitRegion.Muzzle, FursuitPattern.Solid, C(190, 142, 94)), L(FursuitRegion.InnerEars, FursuitPattern.Solid, C(190, 142, 94)),
                L(FursuitRegion.Belly, FursuitPattern.Solid, C(150, 100, 64)), L(FursuitRegion.HandsPaws, FursuitPattern.Solid, C(92, 58, 38)))),
        ];
    }

    /// <summary>Murmel the marmot, the recurring host of the explainer videos (#3123): the marmot preset, with a larger head.</summary>
    public static Fursuit Murmel { get; } = Presets.First(p => p.Name == "Alpine marmot").Suit
        .WithTune(Fursuit.Tune.HeadSize, 110).WithTune(Fursuit.Tune.PawSize, 235).WithTune(Fursuit.Tune.EyeSize, 140);

    /// <summary>What Murmel wears (#3123): round glasses and the glacier scarf.</summary>
    public static Outfit MurmelOutfit => Outfit.Of([Items.ItemId.RoundGlasses, Items.ItemId.GletscherScarf]);

    /// <summary>
    /// A suit from a name or a code (<c>--fursuit</c>): a preset by its full name or its last word ("fox", "Toonie dragon"), else a
    /// share code. Null when it is neither (or "off"/"none").
    /// </summary>
    public static Fursuit? Named(string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        v = v.Trim();
        foreach (var (name, suit) in Presets)
            if (name.Equals(v, StringComparison.OrdinalIgnoreCase) || name.EndsWith(" " + v, StringComparison.OrdinalIgnoreCase)) return suit;
        foreach (var (name, suit) in Colourings())   // the tuned samples too (a probe's --fursuit "Big head, long muzzle")
            if (name.Equals(v, StringComparison.OrdinalIgnoreCase)) return suit;
        return Fursuit.Decode(v);
    }

    /// <summary>One bot in ten (by its number, so the same bot always is) wears a suit; never one of the aliens (<c>n % 13 == 7</c>).</summary>
    public static bool IsFursuitBot(int n) => n % 10 == 3 && !Aliens.IsAlienBot(n);

    /// <summary>A made-up suit for the builder's Randomise: random parts, colours, a few tunes and up to three paint layers.</summary>
    public static Fursuit Roll(System.Random rng)
    {
        T Pick<T>() where T : struct, Enum { var all = Enum.GetValues<T>(); return all[rng.Next(all.Length)]; }
        Rgb Col(float s0, float s1, float v0, float v1)
        {
            var c = Color.FromHsv((float)rng.NextDouble(), s0 + (s1 - s0) * (float)rng.NextDouble(), v0 + (v1 - v0) * (float)rng.NextDouble());
            return new((byte)(c.R * 255f + 0.5f), (byte)(c.G * 255f + 0.5f), (byte)(c.B * 255f + 0.5f));
        }
        var accent = Col(0.25f, 0.85f, 0.25f, 0.85f);
        var layers = new List<PaintLayer>();
        for (int i = rng.Next(4); i > 0; i--)
            layers.Add(new(Pick<FursuitRegion>(), Pick<FursuitPattern>(), i % 2 == 0 ? accent : Col(0f, 0.3f, 0.8f, 0.95f), (byte)rng.Next(2, 10), (byte)rng.Next(0, 8), true));
        return Huge(new Fursuit
        {
            Head = Pick<FursuitHead>(), Ears = Pick<FursuitEars>(), Muzzle = Pick<FursuitMuzzle>(), Tail = Pick<FursuitTail>(),
            Tufts = Pick<FursuitTufts>(), Paws = Pick<FursuitPaws>(), Legs = Pick<FursuitLegs>(), Build = Pick<FursuitBuild>(),
            EyeColour = (byte)rng.Next(Appearance.EyeColours.Length),
            Main = Col(0.35f, 0.9f, 0.55f, 0.95f), Secondary = Col(0f, 0.3f, 0.8f, 0.95f), Accent = accent, Pads = Col(0.2f, 0.6f, 0.15f, 0.45f),
        }.WithLayers(layers)
            .WithTune(Fursuit.Tune.EarSize, (byte)rng.Next(100, 170)).WithTune(Fursuit.Tune.TailFluff, (byte)rng.Next(100, 170))
            .WithTune(Fursuit.Tune.TailLength, (byte)rng.Next(100, 160)).WithTune(Fursuit.Tune.Belly, (byte)rng.Next(100, 160)));
    }

    /// <summary>A preset by seed (bots, crowds): deterministic, its eye colour and its ears and tail varied a little.</summary>
    public static Fursuit ForSeed(int seed)
    {
        uint h = (uint)seed * 2654435761u;
        var (_, suit) = Presets[(int)(h >> 8) % Presets.Count];
        return suit.WithTune(Fursuit.Tune.EarSize, (byte)(110 + (h >> 16) % 40)).WithTune(Fursuit.Tune.TailFluff, (byte)(110 + (h >> 20) % 40))
            .WithEyeColour((byte)((h >> 4) % Appearance.EyeColours.Length));
    }
}
