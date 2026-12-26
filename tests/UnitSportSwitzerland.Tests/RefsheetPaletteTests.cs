using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using UnitSport.Avatar.Face;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// <c>tools/refsheet/palettes.json</c> (#2550): the palettes and names of <c>Avatar.Appearance</c> in the format
/// <c>tools/refsheet/README.md</c> pins, so the photo tool snaps to what the Character menu can show. Appearance lives in the Godot
/// assembly (src/Avatar/HumanMeshBuilder.Body.cs), which this project cannot compile, so its tables are read from that source;
/// the face names come from the linked <see cref="FaceGenome"/>. The committed file must equal what this builds: after a change to
/// the tables run <c>REFSHEET_WRITE=1 dotnet test tests/UnitSportSwitzerland.Tests --filter RefsheetPaletteTests</c> and commit the file.
/// </summary>
public class RefsheetPaletteTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "project.godot"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static readonly string Source = File.ReadAllText(Path.Combine(Root(), "src", "Avatar", "HumanMeshBuilder.Body.cs"));

    /// <summary>The <c>new("rrggbb")</c> entries of one <c>public static readonly Color[] Name = { ... };</c>, as sRGB 0-255.</summary>
    private static List<int[]> Colours(string name)
    {
        var m = Regex.Match(Source, @"Color\[\]\s+" + name + @"\s*=\s*\{(.*?)\};", RegexOptions.Singleline);
        Assert.True(m.Success, $"Appearance.{name} not found in HumanMeshBuilder.Body.cs");
        var list = new List<int[]>();
        foreach (Match c in Regex.Matches(m.Groups[1].Value, @"new\(""([0-9a-fA-F]{6})""\)"))
        {
            int v = int.Parse(c.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            list.Add([v >> 16 & 255, v >> 8 & 255, v & 255]);
        }
        Assert.NotEmpty(list);
        return list;
    }

    /// <summary>The names of an enum, by value (every value 0..n-1 present).</summary>
    private static List<string> EnumNames(string name)
    {
        var m = Regex.Match(Source, @"public enum " + name + @"\s*\{(.*?)\n\}", RegexOptions.Singleline);
        Assert.True(m.Success, $"enum {name} not found in HumanMeshBuilder.Body.cs");
        var byValue = new SortedDictionary<int, string>();
        foreach (Match e in Regex.Matches(m.Groups[1].Value, @"^\s*(\w+)\s*=\s*(\d+),", RegexOptions.Multiline))
            byValue[int.Parse(e.Groups[2].Value, CultureInfo.InvariantCulture)] = e.Groups[1].Value;
        Assert.Equal(Enumerable.Range(0, byValue.Count), byValue.Keys);
        return byValue.Values.ToList();
    }

    private static string Rgb(IEnumerable<int[]> colours) =>
        string.Join(",\n    ", colours.Select(c => string.Create(CultureInfo.InvariantCulture, $"[{c[0]},{c[1]},{c[2]}]")));

    private static string Strings(IEnumerable<string> names) => string.Join(", ", names.Select(n => "\"" + n + "\""));

    public static string Build()
    {
        var faces = Enumerable.Range(0, FaceGenome.PresetCount).Select(FaceGenome.PresetName);
        var sb = new StringBuilder();
        sb.Append("{\n");
        sb.Append($"  \"skin\": [\n    {Rgb(Colours("SkinTones"))}\n  ],\n");
        sb.Append($"  \"eyes\": [\n    {Rgb(Colours("EyeColours"))}\n  ],\n");
        sb.Append($"  \"hair\": [\n    {Rgb(Colours("HairColours"))}\n  ],\n");
        sb.Append($"  \"builds\": [{Strings(EnumNames("BodyBuild"))}],\n");
        sb.Append($"  \"hairStyles\": [{Strings(EnumNames("HairStyle"))}],\n");
        sb.Append($"  \"faces\": [{Strings(faces)}]\n");
        sb.Append("}\n");
        return sb.ToString();
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void Committed_palettes_json_is_what_the_code_builds()
    {
        string path = Path.Combine(Root(), "tools", "refsheet", "palettes.json");
        string built = Build();
        if (Environment.GetEnvironmentVariable("REFSHEET_WRITE") == "1") File.WriteAllText(path, built, new UTF8Encoding(false));
        Assert.True(File.Exists(path), "tools/refsheet/palettes.json is missing: REFSHEET_WRITE=1 dotnet test --filter RefsheetPaletteTests");
        Assert.True(File.ReadAllText(path).Replace("\r\n", "\n") == built,
            "tools/refsheet/palettes.json is stale: REFSHEET_WRITE=1 dotnet test tests/UnitSportSwitzerland.Tests --filter RefsheetPaletteTests, then commit it");
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void Tables_are_not_empty_and_faces_are_named()
    {
        Assert.True(Colours("SkinTones").Count >= 8);
        Assert.Equal(8, Colours("EyeColours").Count);
        Assert.Contains("Alien", EnumNames("BodyBuild"));
        Assert.Contains("anime", Enumerable.Range(0, FaceGenome.PresetCount).Select(FaceGenome.PresetName));
    }
}
