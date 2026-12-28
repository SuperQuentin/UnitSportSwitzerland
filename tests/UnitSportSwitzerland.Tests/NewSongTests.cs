using UnitSport.Audio.Cd;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>What the desk asks for with "New song" (#3000), as the server reads it.</summary>
public class NewSongTests
{
    private const string Link = "https://youtu.be/EK2w6qA5zz8";

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=EK2w6qA5zz8&list=PL123&t=42s", Link)]
    [InlineData("https://www.youtube.com/watch?list=PL123&v=EK2w6qA5zz8", Link)]
    [InlineData("https://m.youtube.com/shorts/EK2w6qA5zz8?feature=share", Link)]
    [InlineData("https://www.youtube.com/live/EK2w6qA5zz8", Link)]
    [InlineData(" https://youtu.be/EK2w6qA5zz8?si=abc ", Link)]
    [InlineData("https://www.youtube.com/playlist?list=PL123", "https://www.youtube.com/playlist?list=PL123")]
    [InlineData("https://example.com/watch?v=EK2w6qA5zz8", "https://example.com/watch?v=EK2w6qA5zz8")]
    public void A_link_is_cut_to_its_video(string given, string expected) => Assert.Equal(expected, SongLink.Short(given));

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=EK2w6qA5zz8", true)]
    [InlineData("https://example.com/watch?v=EK2w6qA5zz8", false)]
    [InlineData("https://youtube.com.example.com/x", false)]
    [InlineData("file:///etc/passwd", false)]
    [InlineData("--exec", false)]
    public void Only_youtube_is_allowed(string url, bool allowed) => Assert.Equal(allowed, SongLink.Allowed(url));

    [Fact]
    public void Every_choice_survives_the_command_line()
    {
        foreach (var ask in new[]
        {
            new NewSong(Link, false, false, []), new NewSong(Link, true, false, []), new NewSong(Link, true, true, []),
            new NewSong(Link, false, true, ["https://youtu.be/Zc4r7GGXAvw", "https://youtu.be/WxJR8L3y4gY"]),
            new NewSong(NewSong.Upload, true, true, [Link]), new NewSong("C:/my music/set me.mp3", true, false, []),
        })
        {
            Assert.True(NewSong.TryParse(ask.Words(), f => f.EndsWith(".mp3"), out var read, out string error), error);
            Assert.Equal((ask.Source, ask.ToSet, ask.Track), (read.Source, read.ToSet, read.Track));
            Assert.Equal(ask.Videos, read.Videos);
        }
    }

    [Theory]
    [InlineData("", "/concert song new")]
    [InlineData("https://example.com/a", "Only YouTube")]
    [InlineData(Link + " sett", "'sett'")]
    [InlineData(Link + " track nonsense", "'nonsense'")]
    [InlineData("upload track", "no picture")]
    [InlineData("C:/music/song.mp3", "Only YouTube")]   // a path from another machine
    public void What_cannot_be_asked_says_why(string text, string why)
    {
        Assert.False(NewSong.TryParse(text, null, out _, out string error));
        Assert.Contains(why, error);
    }

    [Fact]
    public void An_audio_file_needs_a_video_to_be_tracked()
    {
        Assert.False(NewSong.TryParse("a.mp3 set track", _ => true, out _, out string error));
        Assert.Contains("no picture", error);
        Assert.True(NewSong.TryParse("a.mp4 set track", _ => true, out var clip, out _));
        Assert.Equal(["a.mp4"], clip.Inputs);   // a video file is its own picture
        Assert.True(NewSong.TryParse($"a.mp3 set track {Link}", _ => true, out var song, out _));
        Assert.Equal([Link], song.Inputs);
    }

    [Theory]
    [InlineData("Uploading… 50 %", BurnProgress.Kind.Working, 0.2f)]
    [InlineData("Uploading… asking the server", BurnProgress.Kind.Working, 0.05f)]
    [InlineData("Encoding…", BurnProgress.Kind.Working, 0.85f)]
    [InlineData("Burnt: A song · 120 bpm", BurnProgress.Kind.Done, 1f)]
    [InlineData("Tracking 37 %: finding the singer", BurnProgress.Kind.Tracking, 0.37f)]
    [InlineData("Tracking the video: this takes a few minutes.", BurnProgress.Kind.Tracking, 0f)]
    [InlineData("Tracking failed: no Python", BurnProgress.Kind.Failed, 0f)]
    [InlineData("Tracking waits: another video is being tracked first.", BurnProgress.Kind.Tracking, 0f)]
    [InlineData("Tracked \"A song\": dance 80 %", BurnProgress.Kind.Tracked, 1f)]
    [InlineData("Download failed (is yt-dlp installed?)", BurnProgress.Kind.Failed, 0f)]
    public void A_status_line_moves_the_bar(string line, BurnProgress.Kind kind, float share)
    {
        var (k, s) = BurnProgress.Of(line);
        Assert.Equal(kind, k);
        Assert.Equal(share, s, 3);
    }

    [Fact]
    public void TrackingStartsBesideASeparationOnlyWithMemoryForBoth()
    {
        Assert.True(NewSong.TrackNow(false, false, null));
        Assert.True(NewSong.TrackNow(false, true, NewSong.TrackBesideSeparation));
        Assert.False(NewSong.TrackNow(false, true, NewSong.TrackBesideSeparation - 1));
        Assert.False(NewSong.TrackNow(false, true, null));
        Assert.False(NewSong.TrackNow(true, false, long.MaxValue));
        foreach (bool tracking in new[] { false, true })
            Assert.Equal((BurnProgress.Kind.Tracking, 0f), BurnProgress.Of(NewSong.TrackWaits(tracking)));
        Assert.Equal(10L << 30, NewSong.MemAvailable(new[] { "MemTotal:       16384000 kB", "MemAvailable:   10485760 kB" }));
        Assert.Null(NewSong.MemAvailable(new[] { "MemTotal: 1 kB" }));
    }
}
