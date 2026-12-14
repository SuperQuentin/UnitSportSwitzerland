using UnitSport.World.Stops;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>A boarded vehicle's next-stops display from its live trip (#2105 B3).</summary>
public class LiveTripTests
{
    private static readonly LineBadge Line = new("7", "#E2001A", "#FFFFFF");
    private static readonly string[] Names = ["A", "B", "C", "D", "E", "F"];

    [Fact]
    public void Repeat_FindsTheRunNearestNow()
    {
        double[] arrive = [100, 200, 300];
        // an hour and a bit later, going to stop 1, on time: the second hour's run
        Assert.Equal(1, LiveTrip.Repeat(arrive, 1, 0, 3600 + 150, 3600));
        // two minutes late, it is still that run
        Assert.Equal(1, LiveTrip.Repeat(arrive, 1, 120, 3600 + 320, 3600));
        Assert.Equal(0, LiveTrip.Repeat(arrive, 2, 0, 250, 3600));
    }

    [Fact]
    public void View_ShowsTheNextThreeBeforeTheTerminus_WithTheDelay()
    {
        double[] at = [0, 60, 120, 180, 240, 300];
        var v = LiveTrip.View(Line, "F", Names, at, 1, 90, 30, [], "12:00");
        // next stop B at 60 + 90 late = 150, seen at 30: two minutes
        Assert.Equal([("B", 2), ("C", 3), ("D", 4)], v.Next);
        Assert.Equal("F", v.Last.Name);
        Assert.Equal(6, v.Last.Minutes);
    }

    [Fact]
    public void View_NearTheEnd_ListsOnlyWhatIsLeft()
    {
        double[] at = [0, 60, 120, 180, 240, 300];
        var v = LiveTrip.View(Line, "F", Names, at, 4, 0, 200, [], "");
        Assert.Equal([("E", 0)], v.Next);
        Assert.Equal(1, v.Last.Minutes);
        var end = LiveTrip.View(Line, "F", Names, at, 5, 0, 290, [], "");
        Assert.Empty(end.Next);
        Assert.Equal("F", end.Last.Name);
    }

    [Fact]
    public void Connections_AreTheOtherLinesAtTheStop_OncePerNumber_InOrder()
    {
        var lines = new (string, string, string, string[])[]
        {
            ("7", "#E2001A", "#FFF", ["A", "F"]),
            ("12", "#000", "#FFF", ["F", "X"]),
            ("2", "#000", "#FFF", ["Y", "F"]),
            ("2", "#111", "#FFF", ["F"]),
            ("N1", "#000", "#FFF", ["F"]),
            ("3", "#000", "#FFF", ["Z"]),
        };
        var c = LiveTrip.Connections("F", "7", lines);
        Assert.Equal(["2", "12", "N1"], c.Select(b => b.Number));
    }
}
