using System.Text.Json.Serialization;

namespace UnitSport.Core;

/// <summary>How much of a costly effect is drawn (#2731).</summary>
public enum EffectLevel { Off, Low, High }

/// <summary>How far under the window's resolution the realistic styles draw their 3D, enlarged again by an upscaler (#2791).</summary>
public enum UpscaleLevel { Off, Quality, Balanced, Performance }

/// <summary>What enlarges the picture then: one frame at a time, or gathered over several frames.</summary>
public enum UpscaleMethod { Fsr1, Fsr2 }

/// <summary>The realistic styles' graphics presets (#2791). Custom is what no preset gives: never stored, only found.</summary>
public enum GraphicsPreset { Low, Medium, High, Ultra, Custom }

/// <summary>
/// Every option a preset sets: the realistic styles' own only, so that no preset changes Cartoon or PS1. A record: two
/// sets of options are equal when each option is.
/// </summary>
public sealed record RealOptions(
    EffectLevel Shadows, int ShadowRangeM, EffectLevel SoftShadows,
    EffectLevel Ambient, EffectLevel Bounce, bool Reflections, bool AirLight, EffectLevel Clouds,
    int GrassPercent, int GrassReachM, int TreeReachM, EffectLevel TreeShadows,
    int Anisotropy, UpscaleLevel Upscale);

/// <summary>
/// The presets of the realistic styles and the one a graphics card is given at first (docs/notes/styles/realistic-options.md).
/// Godot-free: tests compile it alone.
/// </summary>
public static class GraphicsPresets
{
    /// <summary>The presets, from <see cref="GraphicsPreset.Low"/>. High is the settings' own defaults.</summary>
    private static readonly RealOptions[] Table =
    [
        new(EffectLevel.Low, 200, EffectLevel.Off, EffectLevel.Off, EffectLevel.Off, false, false, EffectLevel.Low,
            40, 30, 50, EffectLevel.Off, 4, UpscaleLevel.Balanced),
        new(EffectLevel.Low, 400, EffectLevel.Low, EffectLevel.Low, EffectLevel.Off, false, false, EffectLevel.Low,
            60, 35, 70, EffectLevel.Low, 8, UpscaleLevel.Off),
        new(EffectLevel.High, 700, EffectLevel.High, EffectLevel.High, EffectLevel.Off, true, true, EffectLevel.High,
            100, 50, 95, EffectLevel.High, 16, UpscaleLevel.Off),
        new(EffectLevel.High, 1000, EffectLevel.High, EffectLevel.High, EffectLevel.High, true, true, EffectLevel.High,
            100, 80, 140, EffectLevel.High, 16, UpscaleLevel.Off),
    ];

    /// <summary>What a settings file that says nothing holds: High.</summary>
    public static RealOptions Defaults => Table[(int)GraphicsPreset.High];

    /// <summary>What a preset sets; null for <see cref="GraphicsPreset.Custom"/>.</summary>
    public static RealOptions? Options(GraphicsPreset preset) => preset is >= GraphicsPreset.Low and < GraphicsPreset.Custom ? Table[(int)preset] : null;

    /// <summary>The preset that gives exactly these options, or Custom.</summary>
    public static GraphicsPreset Of(RealOptions options)
    {
        int i = System.Array.IndexOf(Table, options);
        return i < 0 ? GraphicsPreset.Custom : (GraphicsPreset)i;
    }

    /// <summary>The share of the window's width and height an upscaler draws at most.</summary>
    public static float ScaleOf(UpscaleLevel level) => level switch
    {
        UpscaleLevel.Quality => 0.67f,
        UpscaleLevel.Balanced => 0.59f,
        UpscaleLevel.Performance => 0.5f,
        _ => float.MaxValue,
    };

    /// <summary>
    /// The preset a graphics card starts with, by its name as the driver gives it. A rough class, not a measurement: the
    /// player changes it. A card of its own nobody listed is taken as Medium, a graphics chip in the processor as Low.
    /// </summary>
    public static GraphicsPreset For(string? card, bool discrete)
    {
        string name = (card ?? "").ToUpperInvariant();
        // Apple's chips are "integrated" and say their size
        if (name.Contains("APPLE")) return name.Contains("MAX") || name.Contains("ULTRA") ? GraphicsPreset.High : name.Contains("PRO") ? GraphicsPreset.Medium : GraphicsPreset.Low;
        int speed = Speed(name);
        if (speed == 0) return discrete ? GraphicsPreset.Medium : GraphicsPreset.Low;
        // a laptop's card of the same name has about two thirds of the power
        if (name.Contains("LAPTOP") || name.Contains("MOBILE") || name.Contains("MAX-Q")) speed = speed * 2 / 3;
        return speed >= 145 ? GraphicsPreset.Ultra : speed >= 90 ? GraphicsPreset.High : speed >= 45 ? GraphicsPreset.Medium : GraphicsPreset.Low;
    }

    /// <summary>A card's speed about, a GeForce RTX 4070 being 100; 0 for a name that says nothing.</summary>
    private static int Speed(string name)
    {
        int model = Model(name);
        bool ti = name.Contains(" TI") || name.Contains("SUPER") || name.Contains(" XT");
        int speed = 0;
        if (name.Contains("RTX"))
            speed = model switch
            {
                2060 => 45, 2070 => 55, 2080 => 65,
                3050 => 36, 3060 => 50, 3070 => 78, 3080 => 100, 3090 => 115,
                4050 => 45, 4060 => 60, 4070 => 100, 4080 => 155, 4090 => 200,
                5050 => 52, 5060 => 72, 5070 => 115, 5080 => 170, 5090 => 240,
                _ => 0,
            };
        else if (name.Contains("GTX") || name.Contains("GEFORCE")) speed = model == 1080 ? 45 : 25;
        else if (name.Contains("RADEON") && name.Contains("RX"))
            speed = model switch
            {
                5700 => 48, >= 5000 and < 5700 => 35, 6600 or 6650 => 48, 6700 or 6750 => 70, 6800 => 95, 6900 or 6950 => 115,
                7600 => 55, 7700 => 85, 7800 => 105, 7900 => 145, 9060 => 72, 9070 => 120,
                >= 400 and < 600 => 20,
                _ => 0,
            };
        return ti ? speed * 11 / 10 : speed;
    }

    /// <summary>The first number of three or four digits in a card's name.</summary>
    private static int Model(string name)
    {
        for (int i = 0; i < name.Length; i++)
        {
            if (!char.IsAsciiDigit(name[i])) continue;
            int from = i, n = 0;
            while (i < name.Length && char.IsAsciiDigit(name[i])) n = n * 10 + (name[i++] - '0');
            if (i - from is 3 or 4) return n;
        }
        return 0;
    }
}

/// <summary>
/// The realistic styles' graphics options as the settings file holds them, the base of <c>GameSettings</c> (Godot-free: tests
/// read files with it alone). Cartoon and PS1 read none of them.
/// </summary>
public abstract class RealSettings
{
    /// <summary>Realistic+'s costly light (#2731), each on its own; the other styles have none of them (<c>Styles/StyleKit.Realistic</c>).</summary>
    public EffectLevel RealShadows { get; set; } = GraphicsPresets.Defaults.Shadows;
    /// <summary>How far the sun's shadows are drawn, metres; Realistic− at most 400 (#2791).</summary>
    public int RealShadowRangeM { get; set; } = GraphicsPresets.Defaults.ShadowRangeM;
    public const int MinShadowRangeM = 100, MaxShadowRangeM = 1000;
    /// <summary>How finely the shadows' edges are filtered: hard, soft, softer.</summary>
    public EffectLevel RealSoftShadows { get; set; } = GraphicsPresets.Defaults.SoftShadows;
    /// <summary>Contact shadows (SSAO), and on High light bounced between near surfaces (SSIL).</summary>
    public EffectLevel RealAmbient { get; set; } = GraphicsPresets.Defaults.Ambient;
    /// <summary>Light bounced through the whole scene (SDFGI): off, at half size, in full.</summary>
    public EffectLevel RealBounce { get; set; } = GraphicsPresets.Defaults.Bounce;
    /// <summary>Clouds: off, thin steps, full steps.</summary>
    public EffectLevel RealClouds { get; set; } = GraphicsPresets.Defaults.Clouds;
    /// <summary>Reflections of what is on screen, in water and glass (SSR).</summary>
    public bool RealReflections { get; set; } = GraphicsPresets.Defaults.Reflections;
    /// <summary>Light caught in the near air (volumetric fog).</summary>
    public bool RealAirLight { get; set; } = GraphicsPresets.Defaults.AirLight;

    /// <summary>The realistic styles' grass, flowers and stones near the eye (#2732, <c>GroundScatter</c>): how thick, 0 (none) to 1.</summary>
    public double GrassDensity { get; set; } = GraphicsPresets.Defaults.GrassPercent / 100.0;

    /// <summary>How far that grass is drawn, metres.</summary>
    public int GrassReachM { get; set; } = GraphicsPresets.Defaults.GrassReachM;
    public const int MinGrassReachM = 20, MaxGrassReachM = 100;

    /// <summary>How far the realistic styles draw trees in 3D, metres; pictures of them beyond (#2791, <c>NearTrees</c>).</summary>
    public int RealTreeReachM { get; set; } = GraphicsPresets.Defaults.TreeReachM;
    public const int MinTreeReachM = 40, MaxTreeReachM = 160;
    /// <summary>Those trees' shadows: none, from a part of their leaves, from more of them.</summary>
    public EffectLevel RealTreeShadows { get; set; } = GraphicsPresets.Defaults.TreeShadows;
    /// <summary>The realistic styles' texture filtering at a slant: 1 (off), 2, 4, 8 or 16 samples.</summary>
    public int RealAnisotropy { get; set; } = GraphicsPresets.Defaults.Anisotropy;
    /// <summary>Realistic+ drawn at fewer pixels and enlarged by <c>RealUpscaler</c>; <c>RenderScale</c> when that is lower still.</summary>
    public UpscaleLevel RealUpscale { get; set; } = GraphicsPresets.Defaults.Upscale;
    /// <summary>Which upscaler: FSR 1 by default, since FSR 2 can smear what moves (grass, trees). No preset's: a taste.</summary>
    public UpscaleMethod RealUpscaler { get; set; } = UpscaleMethod.Fsr1;

    /// <summary>
    /// The file has had its preset from the graphics card (#2791): one without this flag, whose realistic options are all
    /// still the defaults, is given <c>SuggestedPreset</c>'s as it is read.
    /// </summary>
    public bool RealPresetGiven { get; set; } = true;

    /// <summary>The options a preset sets, as one value: comparing and setting them all.</summary>
    [JsonIgnore]
    public RealOptions Real
    {
        get => new(RealShadows, RealShadowRangeM, RealSoftShadows, RealAmbient, RealBounce, RealReflections, RealAirLight, RealClouds,
            (int)System.Math.Round(GrassDensity * 100), GrassReachM, RealTreeReachM, RealTreeShadows, RealAnisotropy, RealUpscale);
        set
        {
            (RealShadows, RealShadowRangeM, RealSoftShadows) = (value.Shadows, value.ShadowRangeM, value.SoftShadows);
            (RealAmbient, RealBounce, RealReflections, RealAirLight, RealClouds) = (value.Ambient, value.Bounce, value.Reflections, value.AirLight, value.Clouds);
            (GrassDensity, GrassReachM) = (value.GrassPercent / 100.0, value.GrassReachM);
            (RealTreeReachM, RealTreeShadows, RealAnisotropy, RealUpscale) = (value.TreeReachM, value.TreeShadows, value.Anisotropy, value.Upscale);
        }
    }

    /// <summary>
    /// Whether a settings file's text is from before the presets and its realistic options were never changed: those take
    /// the graphics card's preset. Any other file keeps what it says.
    /// </summary>
    public bool WantsPreset(string file) =>
        !file.Contains("\"realPresetGiven\"", System.StringComparison.OrdinalIgnoreCase) && Real == GraphicsPresets.Defaults;

    /// <summary>
    /// A file from before the shadows' distance and edges were options of their own (#2791): Low meant 400 m and the plainer
    /// filter, and keeps them. High's are the defaults.
    /// </summary>
    public void CarryShadows(string file)
    {
        if (RealShadows != EffectLevel.Low || file.Contains("\"realShadowRangeM\"", System.StringComparison.OrdinalIgnoreCase)) return;
        (RealShadowRangeM, RealSoftShadows) = (400, EffectLevel.Low);
    }

    /// <summary>What a file edited by hand may hold brought into range.</summary>
    protected void ClampReal()
    {
        GrassDensity = System.Math.Clamp(GrassDensity, 0, 1);
        GrassReachM = System.Math.Clamp(GrassReachM, MinGrassReachM, MaxGrassReachM);
        RealShadowRangeM = System.Math.Clamp(RealShadowRangeM, MinShadowRangeM, MaxShadowRangeM);
        RealTreeReachM = System.Math.Clamp(RealTreeReachM, MinTreeReachM, MaxTreeReachM);
        RealAnisotropy = RealAnisotropy switch { <= 1 => 1, <= 2 => 2, <= 4 => 4, <= 8 => 8, _ => 16 };
    }
}
