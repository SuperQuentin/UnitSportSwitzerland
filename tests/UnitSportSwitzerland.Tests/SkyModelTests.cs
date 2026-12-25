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
    }
}
