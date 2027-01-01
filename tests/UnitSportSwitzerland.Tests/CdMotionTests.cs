using UnitSport.Audio.Cd;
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

    [Theory]
    [InlineData("", TrackVerb.Run, "", "")]
    [InlineData("https://youtu.be/a", TrackVerb.Run, "", "https://youtu.be/a")]
    [InlineData("2 https://youtu.be/a https://youtu.be/b", TrackVerb.Run, "2", "https://youtu.be/a|https://youtu.be/b")]
    [InlineData("Chess Type Beat https://youtu.be/a", TrackVerb.Run, "Chess Type Beat", "https://youtu.be/a")]
    [InlineData("\"Chess Type Beat\" https://youtu.be/a", TrackVerb.Run, "Chess Type Beat", "https://youtu.be/a")]
    [InlineData("AC/DC live", TrackVerb.Run, "AC/DC live", "")]
    [InlineData("off", TrackVerb.Off, "", "")]
    [InlineData("OFF 3", TrackVerb.Off, "3", "")]
    [InlineData("stop", TrackVerb.Stop, "", "")]
    [InlineData("stop the night", TrackVerb.Stop, "the night", "")]
    [InlineData("stop the night https://youtu.be/a", TrackVerb.Run, "stop the night", "https://youtu.be/a")]
    [InlineData("\"C:/my clips/a.mp4\"", TrackVerb.Run, "", "C:/my clips/a.mp4")]
    [InlineData("/etc/passwd", TrackVerb.Run, "", "/etc/passwd")]
    [InlineData("youtu.be/abc", TrackVerb.Run, "", "youtu.be/abc")]
    public void The_track_commands_words(string text, TrackVerb verb, string song, string inputs)
    {
        var read = CdMotion.ReadTrack(text, null);
        Assert.Equal((verb, song, inputs), (read.Verb, read.Song, string.Join('|', read.Inputs)));
    }

    [Fact]
    public void A_file_is_an_input_only_where_files_are_allowed()
    {
        Assert.Equal(["clip.mp4"], CdMotion.ReadTrack("2 clip.mp4", w => w == "clip.mp4").Inputs);
        Assert.Equal("2 clip.mp4", CdMotion.ReadTrack("2 clip.mp4", null).Song);
    }

    [Fact]
    public void A_line_of_the_tracker_about_an_input()
    {
        Assert.True(CdMotion.TryVideo("[video] {\"i\": 1, \"used\": false, \"title\": \"a \\\"b\\\"\\nc \\u00e9\", \"why\": \"the sound is not this song\"}",
            out int i, out bool used, out string title, out string why));
        Assert.Equal((1, false, "a \"b\"c é", "the sound is not this song"), (i, used, title, why));
    }

    [Theory]
    [InlineData("[video] ")]
    [InlineData("[video] 1 used title")]
    [InlineData("[video] []")]
    [InlineData("[video] {\"i\": -1, \"used\": true}")]
    [InlineData("[video] {\"i\": 12, \"used\": true}")]
    [InlineData("[video] {\"i\": \"0\", \"used\": true}")]
    [InlineData("[video] {\"i\": 0, \"used\": \"yes\"}")]
    [InlineData("[video] {\"i\": 0, \"used\": true")]
    [InlineData("[track] 10% x")]
    public void A_bad_video_line_is_not_read(string line) => Assert.False(CdMotion.TryVideo(line, out _, out _, out _, out _));

    [Fact]
    public void Only_sane_video_links_are_kept()
    {
        var hostile = System.Text.Json.JsonSerializer.Deserialize<TrackVideo[]>(
            "[null, {}, {\"Url\": \"file:///etc/passwd\"}, {\"Url\": \"C:/a.mp4\", \"Used\": true}, {\"Url\": \"https://youtu.be/a\", \"Title\": \"x\\u0007y\"}, "
            + "{\"Url\": \"https://youtu.be/" + new string('a', 300) + "\"}]");
        var kept = TrackVideo.Sane(hostile)!;
        Assert.Equal([new TrackVideo("https://youtu.be/a", "xy", false, "")], kept);
        var many = Enumerable.Range(0, 30).Select(n => new TrackVideo($"https://youtu.be/{n}", new string('t', 500), true, new string('w', 500)));
        var twelve = TrackVideo.Sane(many)!;
        Assert.Equal(CdLimits.TrackInputs, twelve.Length);
        Assert.Equal((TrackVideo.MaxText, TrackVideo.MaxText), (twelve[0].Title.Length, twelve[0].Why.Length));
        Assert.Null(TrackVideo.Sane([]));
    }

    [Fact]
    public void Video_links_survive_the_disk_and_the_wire()
    {
        TrackVideo[] videos = [new("https://youtu.be/a", "A \"song\"", true, ""), new("https://youtu.be/b", "", false, "the sound is not this song")];
        Assert.Equal(videos, TrackVideo.Sane(System.Text.Json.JsonSerializer.Deserialize<TrackVideo[]>(System.Text.Json.JsonSerializer.Serialize(videos))));
        var (url, title, used, why) = TrackVideo.Pack(videos);
        Assert.Equal(videos, TrackVideo.Unpack(url, title, used, why));
        Assert.Null(TrackVideo.Unpack(url, title, used, []));
        Assert.Null(TrackVideo.Unpack(["https://example.com/x"], ["t"], [1], [""]));
    }
}
