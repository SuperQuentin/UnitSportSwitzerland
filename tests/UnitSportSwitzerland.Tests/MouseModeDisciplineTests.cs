using System.Text.RegularExpressions;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The game reads the pointer mode as "a menu is open" or "in game", and on Android Godot's own
/// <c>Input.MouseMode</c> stops changing once a finger has touched the screen: it stayed Visible from
/// the menus and the touch controls never armed (#1020). So every read and write goes through
/// <c>Core.MouseCapture.Mode</c>, which remembers what the game asked for. Pure file-system logic, no
/// Godot — see docs/notes/core/touch-controls.md.
/// </summary>
public class MouseModeDisciplineTests
{
    private static readonly Regex RawMode = new(@"\bInput\.MouseMode\b(?!Enum)", RegexOptions.Compiled);
    private static readonly Regex LineComment = new(@"//.*$", RegexOptions.Compiled | RegexOptions.Multiline);

    [Trait("Reads", "Repo")]
    [Fact]
    public void Every_pointer_mode_read_and_write_goes_through_MouseCapture()
    {
        var files = GameSources.Files;
        Assert.NotEmpty(files);

        var offenders = new List<string>();
        foreach (var file in files)
        {
            string relative = file.Path;
            if (relative == "src/Core/MouseCapture.cs") continue;
            if (file.Text.Contains("Input.MouseMode", StringComparison.Ordinal) && RawMode.IsMatch(LineComment.Replace(file.Text, ""))) offenders.Add(relative);
        }

        Assert.True(offenders.Count == 0,
            "These files use Input.MouseMode directly. Use Core.MouseCapture.Mode (or MouseCapture.Capture()):\n"
            + "on Android, Input.MouseMode stops following what the game sets once the screen is touched (#1020).\n  "
            + string.Join("\n  ", offenders));
    }
}
