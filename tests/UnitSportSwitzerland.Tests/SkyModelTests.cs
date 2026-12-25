using System.IO;
using Godot;
using UnitSport.Styles;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>The realistic styles' light by the sun's height (#2731), and that the sky shader sums with the same numbers.</summary>
public class SkyModelTests
{
    private const float Haze = 0.8f, Km = 0.5f;

    private static Vector3 Up(float degrees) => new(0f, Mathf.Sin(Mathf.DegToRad(degrees)), Mathf.Cos(Mathf.DegToRad(degrees)));

    [Fact]
    public void AClearDaysSunIsSeveralTimesItsSky()
    {
        var sun = Up(55f);
        float ratio = SkyModel.Luminance(SkyModel.Through(Km, sun.Y, Haze)) / SkyModel.Luminance(SkyModel.Ambient(sun, Km, Haze));
        Assert.InRange(ratio, 4.5f, 9f);
    }

    [Fact]
    public void TheSkyIsBlueAboveAndPalerLow()
    {
        var sun = Up(50f);
        var top = SkyModel.Air(Vector3.Up, sun, Km, Haze);
        var low = SkyModel.Air(new Vector3(1f, 0.05f, 0f).Normalized(), sun, Km, Haze);
        Assert.True(top.Z > 3f * top.X);
        Assert.True(low.Z / low.X < 0.6f * top.Z / top.X);
        Assert.True(SkyModel.Luminance(low) > SkyModel.Luminance(top));
    }

    [Fact]
    public void ALowSunIsRedAndASetOneGivesNothing()
    {
        var low = SkyModel.Through(Km, Up(2f).Y, Haze);
        Assert.True(low.X > 2f * low.Y && low.Y > 2f * low.Z);
        Assert.True(SkyModel.Luminance(SkyModel.Through(Km, Up(-4f).Y, Haze)) < 1e-3f);
    }

    [Fact]
    public void TheSkyFadesAllTheWayDownToNightWithoutAStep()
    {
        float before = float.MaxValue;
        for (float d = 20f; d >= -16f; d -= 1f)
        {
            float now = SkyModel.Luminance(SkyModel.Ambient(Up(d), Km, Haze));
            Assert.True(float.IsFinite(now) && now <= before * 1.001f, $"brighter at {d}");
            before = now;
        }
        Assert.True(before < 1e-3f);
    }

    [Theory]
    [InlineData(55f, 0.1f)]
    [InlineData(10f, 0.3f)]
    [InlineData(50f, 1f)]
    [InlineData(-8f, 0.1f)]
    public void WaterMirrorsTheSkyOneSees(float up, float cover)
    {
        foreach (float y in new[] { 0.004f, 0.1f, 0.5f, 0.99f })
        {
            var dir = new Vector3(Mathf.Sqrt(1f - y * y), y, 0f);
            var (seen, map) = SkyModel.Sky(dir, Up(up), Km, Haze, cover, 2.4f, 1f, new Vector3(0.002f, 0.003f, 0.008f));
            var (colour, share) = SkyModel.WaterSky(seen, map);
            Assert.True(share is >= 0f and <= 1f && colour.X >= 0f && colour.Y >= 0f && colour.Z >= 0f, $"{colour} {share}");
            Assert.True((map * (1f - share) + colour * share - seen).Length() < 1e-3f);
            // the light map is the whiter and brighter one by a high sun, and close to the sky seen under a deck
            if (up == 55f && y == 0.1f) Assert.True(map.X > 4f * seen.X);
            if (cover == 1f) Assert.InRange(SkyModel.Luminance(map) / SkyModel.Luminance(seen), 0.9f, 1.3f);
        }
    }

    [Fact]
    [Trait("Reads", "Repo")]
    public void TheShaderHasTheSameNumbers()
    {
        string dir = Path.GetDirectoryName(typeof(SkyModelTests).Assembly.Location)!;
        while (!File.Exists(Path.Combine(dir, "project.godot"))) dir = Path.GetDirectoryName(dir)!;
        string shader = File.ReadAllText(Path.Combine(dir, "shaders", "real_sky.gdshaderinc")), model = File.ReadAllText(Path.Combine(dir, "src", "Styles", "SkyModel.cs"));
        foreach (string number in new[] { "0.005802", "0.013558", "0.0331", "0.003996", "0.001881", "0.0596831", "0.159", "0.0008", "0.0018", "0.0045", "0.76" })
        {
            Assert.Contains(number, shader);
            Assert.Contains(number + "f", model);
        }
        Assert.Contains("AIR_GAIN = 1.5;", shader);
        Assert.Contains("AirGain = 1.5f;", model);
        // what the water mirrors is the sky as the shader draws and maps it
        foreach (string set in new[] { "0.53, 1.15, 0.50", "1.0, 1.14, 1.62", "0.25, 1.85", "0.6, 1.1" })
        {
            Assert.Contains($"vec{set.Split(',').Length}({set})", shader);
            Assert.Contains("(" + set.Replace(",", "f,") + "f)", model);
        }
        Assert.Contains("vivid = 1.35;", shader);
        Assert.Contains("deep_high = 0.35;", shader);
        Assert.Contains("Vivid = 1.35f, DeepHigh = 0.35f;", model);
    }
}
