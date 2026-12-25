using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// A test's window starts minimized on Windows and <c>Core/BackgroundWindow</c> shows it behind the others
/// (#2747). Both halves hang on the <c>window_behind</c> feature in project.godot, which the Godot editor
/// drops when it saves the project settings; the window then opens in front of a person's work again.
/// See docs/notes/core/windows-launch-focus.md.
/// </summary>
public class TestWindowFeatureTests
{
    [Trait("Reads", "Repo")]
    [Fact]
    public void Project_declares_the_feature_its_test_windows_start_under()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "project.godot"))) dir = dir.Parent;
        Assert.NotNull(dir);
        string root = dir!.FullName;
        Assert.Contains("\n_custom_features=\"window_behind\"", File.ReadAllText(Path.Combine(root, "project.godot")));
        Assert.Contains("mode.window_behind=1", File.ReadAllText(Path.Combine(root, "tools", "lib", "guard.sh")));
        Assert.Contains("BackgroundWindow.ShowBehind()", File.ReadAllText(Path.Combine(root, "src", "Core", "Main.cs")));
    }
}
