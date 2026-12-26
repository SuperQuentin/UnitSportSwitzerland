using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnitSport.Styles;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>The realistic ground (#2732): which rock stands where, and the shader's material numbers against the C# list.</summary>
public class RealGroundTests
{
    [Theory]
    [InlineData(8.03, 46.44, 1)]   // the Aletsch glacier's walls: gneiss and granite
    [InlineData(7.66, 45.98, 1)]   // Matterhorn
    [InlineData(8.60, 46.57, 1)]   // Gotthard
    [InlineData(6.95, 46.45, 0)]   // Rochers de Naye
    [InlineData(7.12, 46.95, 0)]   // Jura and Plateau
    [InlineData(9.34, 47.25, 0)]   // Säntis
    [InlineData(10.30, 46.72, 0)]  // Piz Pisoc, the Engadine Dolomites
    public void EachMountainHasItsRock(double lon, double lat, double gneiss) => Assert.Equal(gneiss, RockRegions.Gneiss(lon, lat), 2);

    [Fact]
    [Trait("Reads", "Repo")]
    public void TheShadersLayersAreTheListsOrder()
    {
        string code = File.ReadAllText(Path.Combine(Root(), "src", "Styles", "RealGround.cs"));
        var list = Regex.Matches(Regex.Match(code, @"Layers =\s*\[(.*?)\];", RegexOptions.Singleline).Groups[1].Value, "\"(\\w+)\"")
            .Select(m => m.Groups[1].Value.ToUpperInvariant()).ToArray();
        string shader = File.ReadAllText(Path.Combine(Root(), "shaders", "body", "terrain_real.gdshaderinc"));
        var numbers = Regex.Matches(shader, @"const int G_(\w+) = (\d+);").ToDictionary(m => m.Groups[1].Value, m => int.Parse(m.Groups[2].Value));
        Assert.Equal(list.Length, numbers["COUNT"]);
        for (int i = 0; i < list.Length; i++) Assert.Equal(i, numbers[list[i]]);
        // a pattern point repeats every 9,600 m: every material's size goes a whole number of times into it
        foreach (string size in Regex.Match(shader, @"G_SIZE\[19\] = \{(.*?)\}").Groups[1].Value.Split(','))
        {
            double times = 9600 / double.Parse(size, System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(Math.Round(times), times, 6);
        }
    }

    private static string Root()
    {
        string dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "project.godot"))) dir = Path.GetDirectoryName(dir)!;
        return dir;
    }
}
