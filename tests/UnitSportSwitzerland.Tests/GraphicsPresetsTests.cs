using System.Text.Json;
using UnitSport.Core;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>The realistic styles' presets and options (#2791), and what an older settings file makes of them.</summary>
public class GraphicsPresetsTests
{
    private sealed class Settings : RealSettings
    {
        public void Clamp() => ClampReal();
    }

    /// <summary>As GameSettings reads its file.</summary>
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };

    private static Settings Read(string file)
    {
        var s = JsonSerializer.Deserialize<Settings>(file, Json)!;
        s.Clamp();
        return s;
    }

    public static TheoryData<GraphicsPreset> Presets => new() { GraphicsPreset.Low, GraphicsPreset.Medium, GraphicsPreset.High, GraphicsPreset.Ultra };

    [Theory, MemberData(nameof(Presets))]
    public void APresetIsFoundAgainAfterItIsSetClampedAndSaved(GraphicsPreset preset)
    {
        var s = new Settings { Real = GraphicsPresets.Options(preset)! };
        s.Clamp();
        Assert.Equal(preset, GraphicsPresets.Of(s.Real));
        Assert.Equal(preset, GraphicsPresets.Of(Read(JsonSerializer.Serialize(s, Json)).Real));
    }

    [Theory, MemberData(nameof(Presets))]
    public void AnyOneOptionChangedIsCustom(GraphicsPreset preset)
    {
        var o = GraphicsPresets.Options(preset)!;
        static EffectLevel Other(EffectLevel l) => l == EffectLevel.Off ? EffectLevel.High : EffectLevel.Off;
        RealOptions[] changed =
        [
            o with { Shadows = Other(o.Shadows) }, o with { ShadowRangeM = o.ShadowRangeM - 50 }, o with { SoftShadows = Other(o.SoftShadows) },
            o with { Ambient = Other(o.Ambient) }, o with { Reflections = !o.Reflections },
            o with { AirLight = !o.AirLight }, o with { Clouds = Other(o.Clouds) }, o with { GrassPercent = o.GrassPercent - 10 },
            o with { GrassReachM = o.GrassReachM + 5 }, o with { TreeReachM = o.TreeReachM + 5 }, o with { TreeShadows = Other(o.TreeShadows) },
            o with { Anisotropy = 2 }, o with { Upscale = UpscaleLevel.Performance },
        ];
        // one for every option: a new one belongs in the list
        Assert.Equal(typeof(RealOptions).GetConstructors()[0].GetParameters().Length, changed.Length);
        foreach (var c in changed)
        {
            // through the settings, so an option they forget to carry shows here
            Assert.Equal(c, new Settings { Real = c }.Real);
            Assert.Equal(GraphicsPreset.Custom, GraphicsPresets.Of(c));
        }
    }

    [Fact]
    public void AFileFromBeforeKeepsItsPictureAndTakesTheCardsPreset()
    {
        // the options of #2731 and #2732 as they were saved, at their defaults
        const string old = """{"realShadows":2,"realAmbient":2,"realBounce":0,"realClouds":2,"realReflections":true,"realAirLight":true,"grassDensity":1,"grassReachM":50,"renderScale":0.75}""";
        var s = Read(old);
        Assert.Equal(GraphicsPreset.High, GraphicsPresets.Of(s.Real));
        Assert.True(s.WantsPreset(old));
        Assert.True(Read("{}").WantsPreset("{}"));
    }

    [Fact]
    public void AFileFromBeforeWithAChoiceInItKeepsIt()
    {
        // bounced light is no option any more: a file that has it still loads
        const string old = """{"realShadows":1,"realBounce":1,"grassDensity":0.5}""";
        var s = Read(old);
        Assert.False(s.WantsPreset(old));
        Assert.Equal((EffectLevel.Low, 50), (s.RealShadows, s.Real.GrassPercent));
        Assert.Equal(GraphicsPreset.Custom, GraphicsPresets.Of(s.Real));
    }

    [Fact]
    public void LowShadowsFromBeforeKeepTheirDistanceAndEdges()
    {
        const string old = """{"realShadows":1}""";
        var s = Read(old);
        s.CarryShadows(old);
        Assert.Equal((400, EffectLevel.Low), (s.RealShadowRangeM, s.RealSoftShadows));

        // saved since: a chosen distance stays, and High never changes
        const string now = """{"realShadows":1,"realShadowRangeM":700,"realSoftShadows":2}""";
        s = Read(now);
        s.CarryShadows(now);
        Assert.Equal((700, EffectLevel.High), (s.RealShadowRangeM, s.RealSoftShadows));
        s = Read("{}");
        s.CarryShadows("{}");
        Assert.Equal(GraphicsPresets.Defaults, s.Real);
    }

    [Fact]
    public void AFileSavedSinceIsNeverGivenAPresetAgain()
    {
        string now = JsonSerializer.Serialize(new Settings(), Json);
        Assert.False(Read(now).WantsPreset(now));
    }

    [Fact]
    public void NumbersOutOfRangeAreBroughtIn()
    {
        var s = Read("""{"realShadowRangeM":9,"realTreeReachM":9000,"realAnisotropy":7,"grassDensity":-1}""");
        Assert.Equal((RealSettings.MinShadowRangeM, RealSettings.MaxTreeReachM, 8, 0.0), (s.RealShadowRangeM, s.RealTreeReachM, s.RealAnisotropy, s.GrassDensity));
    }

    [Theory]
    [InlineData("NVIDIA GeForce RTX 4070", true, GraphicsPreset.High)]
    [InlineData("NVIDIA GeForce RTX 4090", true, GraphicsPreset.Ultra)]
    [InlineData("NVIDIA GeForce RTX 4070 Laptop GPU", true, GraphicsPreset.Medium)]
    [InlineData("NVIDIA GeForce RTX 3060", true, GraphicsPreset.Medium)]
    [InlineData("NVIDIA GeForce GTX 1650", true, GraphicsPreset.Low)]
    [InlineData("AMD Radeon RX 7900 XTX", true, GraphicsPreset.Ultra)]
    [InlineData("AMD Radeon RX 6800 XT", true, GraphicsPreset.High)]
    [InlineData("AMD Radeon RX 580", true, GraphicsPreset.Low)]
    [InlineData("AMD Radeon(TM) Graphics", false, GraphicsPreset.Low)]
    [InlineData("Intel(R) UHD Graphics 770", false, GraphicsPreset.Low)]
    [InlineData("Apple M1 Pro", false, GraphicsPreset.Medium)]
    [InlineData("A card of next year", true, GraphicsPreset.Medium)]
    [InlineData("", false, GraphicsPreset.Low)]
    public void ACardStartsWithAPresetOfItsClass(string card, bool discrete, GraphicsPreset expected) =>
        Assert.Equal(expected, GraphicsPresets.For(card, discrete));
}
