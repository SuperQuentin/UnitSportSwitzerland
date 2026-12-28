using UnitSport.Audio.Cd;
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
    public void TwelveAtMost_AndWhatAServerLineHolds()
    {
        var list = new List<string>();
        while (TrackPage.AddRefusal($"https://youtu.be/dddddddddd{(char)('a' + list.Count)}", 3, list, int.MaxValue, out string url) == null) list.Add(url);
        Assert.Equal(CdLimits.TrackInputs, list.Count);
        list.Clear();
        while (TrackPage.AddRefusal($"https://youtu.be/dddddddddd{(char)('a' + list.Count)}", 3, list, Line, out string url) == null) list.Add(url);
        Assert.Equal(7, list.Count);
        Assert.True(TrackPage.Command(3, list).Length <= Line);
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
        Assert.Equal($"/concert track #3 {Two[0]} {Two[1]}", TrackPage.Command(3, Two));
    }
}
