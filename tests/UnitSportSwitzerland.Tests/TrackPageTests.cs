using UnitSport.Audio.Cd;
using UnitSport.Audio.Cd.Motion;
using UnitSport.Concert;
using Xunit;

namespace UnitSportSwitzerland.Tests;

public class TrackPageTests
{
    private const int Line = 240;
    private static readonly string[] Two = { "https://youtu.be/aaaaaaaaaaa", "https://youtu.be/bbbbbbbbbbb" };
    private static readonly TrackVideo[] Heard = { new(Two[0], "Live", true, ""), new(Two[1], "Fan", false, "not this song") };

    private static TrackJob Job(TrackState state, bool mine = false) => new(3, state, 37, "", 0, "No video", mine);

    [Theory]
    [InlineData(TrackState.Waiting, false, TrackKey.Stop)]
    [InlineData(TrackState.Tracking, true, TrackKey.Stop)]
    [InlineData(TrackState.Stopped, false, TrackKey.Start)]
    [InlineData(TrackState.Failed, true, TrackKey.Again)]
    public void MainButton(TrackState state, bool tracked, TrackKey key) => Assert.Equal(key, TrackPage.Main(Job(state), tracked));

    [Fact]
    public void Refusals()
    {
        Assert.NotNull(TrackPage.Refusal(null, false, new string[0], null, true, 3, Line));
        Assert.Null(TrackPage.Refusal(null, false, Two, null, false, 3, Line));   // anyone, on a song without a performance
        Assert.NotNull(TrackPage.Refusal(null, true, Two, null, false, 3, Line));
        Assert.Equal("Change the videos to track again.", TrackPage.Refusal(null, true, Two, Heard, true, 3, Line));
        Assert.Null(TrackPage.Refusal(null, true, new[] { Two[0] }, Heard, true, 3, Line));
        Assert.Null(TrackPage.Refusal(Job(TrackState.Failed), true, Two, Heard, true, 3, Line));
        Assert.NotNull(TrackPage.Refusal(Job(TrackState.Tracking), false, Two, null, false, 3, Line));
        Assert.Null(TrackPage.Refusal(Job(TrackState.Tracking, mine: true), false, Two, null, false, 3, Line));
    }

    [Fact]
    public void Adding()
    {
        Assert.Null(TrackPage.AddRefusal(" https://www.youtube.com/watch?v=ccccccccccc&list=x ", 3, Two, Line, out string url));
        Assert.Equal("https://youtu.be/ccccccccccc", url);
        foreach (string bad in new[] { "", "https://example.com/a", "youtu.be/ccccccccccc", "https://youtube.com/a b", Two[0] })
            Assert.NotNull(TrackPage.AddRefusal(bad, 3, Two, Line, out _));
    }

    [Fact]
    public void TwelveFitAServersLine()
    {
        var list = new List<string>();
        while (TrackPage.AddRefusal($"https://youtu.be/dddddddddd{(char)('a' + list.Count)}", 99999, list, Line, out string url) == null) list.Add(url);
        Assert.Equal(CdLimits.TrackInputs, list.Count);
        Assert.True(TrackPage.Command(99999, list).Length <= Line);
    }

    [Fact]
    public void LinksWithNoIdStayLong_AndMayNotFit()
    {
        var list = new List<string>();
        while (TrackPage.AddRefusal($"https://www.youtube.com/playlist?list=PLxxxxxxxxxxxxxxxx{list.Count}", 3, list, Line, out string url) == null) list.Add(url);
        Assert.InRange(list.Count, 1, CdLimits.TrackInputs - 1);
        Assert.Equal(TrackPage.Full, TrackPage.AddRefusal("https://www.youtube.com/playlist?list=" + new string('a', 200), 3, list, Line, out _));
    }

    [Fact]
    public void ShortForm_RoundTrips_AndTheServerReadsItInFull()
    {
        const string link = "https://youtu.be/EK2w6qA5_-8";
        Assert.Equal("yt:EK2w6qA5_-8", SongLink.Wire(link));
        Assert.Equal(link, SongLink.Expand("yt:EK2w6qA5_-8"));
        foreach (string bad in new[] { "yt:", "yt:short", "yt:twelve_chars", "yt:EK2w6qA5 zz", "yt:../../../etc", "yt:https://x.y", "YT:EK2w6qA5zz8" })
        {
            Assert.Equal(bad, SongLink.Expand(bad));
            Assert.False(SongLink.Allowed(SongLink.Expand(bad)));
        }
        foreach (string long_ in new[] { "https://www.youtube.com/watch?v=EK2w6qA5zz8", link + "?t=1", "https://youtu.be/short" })
            Assert.Equal(long_, SongLink.Wire(long_));

        var read = CdMotion.ReadTrack($"#3 yt:EK2w6qA5_-8 {Two[0]}", null);
        Assert.Equal("#3", read.Song);
        Assert.Equal(new[] { link, Two[0] }, read.Inputs);
        // a wrong id is a refused link, not a song's title
        Assert.Equal(new[] { "yt:nope" }, CdMotion.ReadTrack("yt:nope", null).Inputs);
        Assert.True(NewSong.TryParse("yt:EK2w6qA5_-8 track yt:EK2w6qA5_-8", null, out var song, out _));
        Assert.Equal(link, song.Source);
        Assert.Equal(new[] { link }, song.Videos);
        Assert.False(NewSong.TryParse("yt:nope", null, out _, out _));
    }

    [Fact]
    public void Words()
    {
        Assert.Equal("Not tracked", TrackPage.Title(null, false));
        Assert.Equal("Tracked", TrackPage.Title(null, true));
        Assert.Equal("Tracking, 37%", TrackPage.Title(Job(TrackState.Tracking), true));
        Assert.Equal("From 1 of 2 videos.", TrackPage.Line(null, true, Heard));
        Assert.StartsWith("No video. The song keeps", TrackPage.Line(Job(TrackState.Failed), true, null));
        Assert.Equal("37%", TrackPage.Row(Job(TrackState.Tracking)));
        Assert.Equal("waiting", TrackPage.Row(Job(TrackState.Waiting)));
        Assert.Equal("", TrackPage.Row(Job(TrackState.Stopped)));
        Assert.Equal("/concert track #3 yt:aaaaaaaaaaa yt:bbbbbbbbbbb", TrackPage.Command(3, Two));
    }
}
