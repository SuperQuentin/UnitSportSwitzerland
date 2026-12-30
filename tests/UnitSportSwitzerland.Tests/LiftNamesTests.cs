using System.IO.Compression;
using System.Text.Json;
using UnitSport.World.Ropeways;
using Xunit;

namespace UnitSport.Tests;

/// <summary>#3383: every real lift's name fits its board, in one line or two, and reads as a name.</summary>
public class LiftNamesTests
{
    [Theory]
    [InlineData("Médran", "Médran", "")]
    [InlineData("Klosters - Gotschnaboden", "Klosters - Gotschnaboden", "")]
    [InlineData("Trockener Steg - Matterhorn glacier paradise", "Trockener Steg -", "Matterhorn glacier paradise")]
    [InlineData("FlemXpress Flims - Foppa - FlemXpress Foppa - Startgels - FlemXpress Startgels - Segnes - FlemXpress Segnes - Nagens Sura",
        "FlemXpress Flims …", "Nagens Sura")]
    [InlineData("", "", "")]
    public void A_name_takes_one_line_or_two(string name, string first, string second) =>
        Assert.Equal((first, second), LiftNames.Lines(name));

    [Theory]
    [InlineData("Médran", "gondola", "Médran gondola")]
    [InlineData("Gondola", "gondola", "Gondola")]
    [InlineData("Cable car", "cable car", "Cable car")]
    [InlineData("Eiger Gondola", "gondola", "Eiger Gondola")]
    [InlineData("Gondelbahn Grindelwald", "gondola", "Gondelbahn Grindelwald gondola")]
    [InlineData("", "T-bar", "T-bar")]
    public void A_lift_is_called_what_it_is_once(string name, string kind, string called) =>
        Assert.Equal(called, LiftNames.Called(name, kind));

    [Fact, Trait("Reads", "Repo")]
    public void Every_real_name_fits()
    {
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "project.godot"))) root = Path.GetDirectoryName(root)!;
        string file = Path.Combine(root, "src", "World", "Ropeways", "ropeways.json.gz");
        using var json = JsonDocument.Parse(new GZipStream(File.OpenRead(file), CompressionMode.Decompress));
        int two = 0, all = 0;
        foreach (var lift in json.RootElement.GetProperty("ropeways").EnumerateArray())
        {
            if (!lift.TryGetProperty("name", out var said) || said.GetString() is not { Length: > 0 } name) continue;
            all++;
            var (first, second) = LiftNames.Lines(name);
            if (second.Length > 0) two++;
            Assert.True(first.Length > 0 && first.Length <= LiftNames.TwoLines && second.Length <= LiftNames.TwoLines, $"{name}: '{first}' / '{second}'");
            Assert.False(second.StartsWith('-'), name);
        }
        Assert.True(all > 1000 && two > 100, $"{all} names, {two} on two lines");
    }
}
