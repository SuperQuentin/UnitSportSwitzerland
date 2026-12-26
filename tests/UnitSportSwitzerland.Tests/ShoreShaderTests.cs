using System.Globalization;
using System.Text.RegularExpressions;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The shore's map and panorama (#2957) are written by C# and read by <c>shore_map.gdshaderinc</c>: the numbers both sides
/// have must be the same, or a lake mirrors its hills in the wrong place with nothing said. Pure source scan, no Godot.
/// </summary>
public class ShoreShaderTests
{
    private static readonly string Root = FindRoot();
    private static readonly string Shader = Read("shaders/common/shore_map.gdshaderinc"),
        Map = Read("src/World/Globe/ShoreMap.cs"), Panorama = Read("src/World/Globe/ShorePanorama.cs");

    [Fact, Trait("Reads", "Repo")]
    public void MapRings()
    {
        double n = One(Map, @"\bN = (\d+)");
        var cells = Regex.Match(Map, @"Cell = \[([\d., ]+)\]").Groups[1].Value.Split(',').Select(Number).ToArray();
        double half = One(Shader, @"SHORE_HALF = ([\d.]+)");
        Assert.Equal(half, cells[0] * n / 2);
        var reach = Regex.Match(Shader, @"ring < 0\.5 \? 1\.0 : ring < 1\.5 \? ([\d.]+) : ([\d.]+)");
        Assert.Equal(Number(reach.Groups[1].Value), cells[1] / cells[0]);
        Assert.Equal(Number(reach.Groups[2].Value), cells[2] / cells[0]);
    }

    [Fact, Trait("Reads", "Repo")]
    public void PanoramaSides()
    {
        Assert.Equal(One(Shader, @"PANO_LOW = (-?[\d.]+)"), One(Panorama, @"\bLow = (-?[\d.]+)f"));
        Assert.Equal(One(Shader, @"PANO_HIGH = ([\d.]+)"), One(Panorama, @"\bHigh = ([\d.]+)f"));
        double w = One(Panorama, @"\bW = (\d+)"), h = One(Panorama, @"\bH = (\d+)");
        Assert.Equal(One(Shader, @"PANO_CELL = vec2\(([\d.]+)"), w);
        Assert.Equal(One(Shader, @"PANO_CELL = vec2\([\d.]+, ([\d.]+)"), h);
        // a side is a quarter of the way round: as wide as its slopes say
        Assert.Equal(2.0 / (One(Panorama, @"\bHigh = ([\d.]+)f") - One(Panorama, @"\bLow = (-?[\d.]+)f")), w / h, 6);
    }

    private static double One(string text, string pattern)
    {
        var m = Regex.Match(text, pattern);
        Assert.True(m.Success, pattern);
        return Number(m.Groups[1].Value);
    }

    private static double Number(string s) => double.Parse(s.Trim(), CultureInfo.InvariantCulture);

    private static string Read(string path) => File.ReadAllText(Path.Combine(Root, path));

    private static string FindRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "project.godot"))) return d.FullName;
        throw new DirectoryNotFoundException("project.godot");
    }
}
