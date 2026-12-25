using UnitSport.Audio.Cd.Motion;
using Xunit;

namespace UnitSportSwitzerland.Tests;

public class CdMotionTests
{
    [Fact]
    public void An_entry_is_of_its_file_and_no_other()
    {
        var file = MotionTrack.Synth(40f);
        var m = CdMotion.Of(file)!;
        Assert.True(m.Valid);
        Assert.Equal(file.Length, m.Bytes);
        Assert.Equal(0.9f, m.Dance, 2);
        Assert.Equal(3, m.Cameras);
        Assert.NotNull(m.Open(file));
        Assert.Null(m.Open(MotionTrack.Synth(41f)));
        Assert.Null(CdMotion.Of(new byte[100]));
        Assert.Null(CdMotion.Of(new byte[CdMotion.MaxBytes + 1]));
        Assert.False((m with { Hash = "../../x" }).Valid);
        Assert.False((m with { Dance = float.NaN }).Valid);
        Assert.StartsWith("dance 90 %, lips 90 %, stage 90 % of 0:40, 3 camera(s)", m.Describe());
    }

    [Theory]
    [InlineData("[track] 37% finding the singer", true, 37, "finding the singer")]
    [InlineData("[track] 100%", true, 100, "")]
    [InlineData("[track] 137% x", false, 0, "")]
    [InlineData("[track] abc% x", false, 0, "")]
    [InlineData("37% x", false, 0, "")]
    [InlineData("[track] no percent", false, 0, "")]
    public void Progress_lines(string line, bool is_, int percent, string text)
    {
        Assert.Equal(is_, CdMotion.TryProgress(line, out int p, out string t));
        if (is_) { Assert.Equal(percent, p); Assert.Equal(text, t); }
    }

    [Fact]
    public void Inputs_split_at_spaces_outside_quotes() =>
        Assert.Equal(new[] { "https://youtu.be/a", @"C:\my clips\one.mp4", "b.mp4" }, CdMotion.SplitInputs("https://youtu.be/a  \"C:\\my clips\\one.mp4\" b.mp4 "));
}
