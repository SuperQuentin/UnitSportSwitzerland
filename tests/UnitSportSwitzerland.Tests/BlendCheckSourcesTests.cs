using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// <c>tools/BlendCheck</c> compiles <c>src/Terrain/Leaves</c> without Godot and is built only by the checks that run it, so a new
/// leaf file that needs Godot broke it unseen (#1726, #1742, #2980). Such a file goes in its project's Exclude list.
/// </summary>
public sealed partial class BlendCheckSourcesTests
{
    [Fact, Trait("Reads", "Repo")]
    public void LeafFilesItCompilesNeedNoGodot()
    {
        string root = RepoRoot(), leaves = Path.Combine(root, "src", "Terrain", "Leaves");
        var item = XDocument.Load(Path.Combine(root, "tools", "BlendCheck", "BlendCheck.csproj")).Descendants("Compile")
            .Single(x => ((string?)x.Attribute("Include"))?.EndsWith(@"\Leaves\*.cs") == true);
        var excluded = ((string)item.Attribute("Exclude")!).Split(';').Select(x => x[(x.LastIndexOf('\\') + 1)..]).ToHashSet();
        var compiled = Directory.GetFiles(leaves, "*.cs").Where(f => !excluded.Contains(Path.GetFileName(f))).ToList();
        Assert.NotEmpty(compiled);
        var needing = compiled.Where(f => File.ReadLines(f).Any(l => !l.TrimStart().StartsWith("//") && NeedsGodot().IsMatch(l.Split("//")[0])))
            .Select(Path.GetFileName);
        Assert.Empty(needing);
    }

    // GlobalPos and LeafStandIn are plain names for types whose own files need Godot
    [GeneratedRegex(@"\busing Godot\b|\bGodot\.|\bGlobalPos\b|\bLeafStandIn\b")]
    private static partial Regex NeedsGodot();

    private static string RepoRoot()
    {
        var at = new DirectoryInfo(AppContext.BaseDirectory);
        while (at != null && !File.Exists(Path.Combine(at.FullName, "project.godot"))) at = at.Parent;
        return at!.FullName;
    }
}
