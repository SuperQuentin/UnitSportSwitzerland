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
}
