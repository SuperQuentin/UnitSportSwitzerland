using System;
using Godot;
using UnitSport.Airports.Ramp;
using Xunit;

namespace UnitSport.Tests.Ramp;

/// <summary>Whether somebody was seen in a bus where they stood (#3183).</summary>
public class RideTrackTests
{
    /// <summary>A ride of 100 s with three staggers of 0.6 m each.</summary>
    private static Vector2 Stood(double t)
    {
        float z = -5;
        foreach (double at in new[] { 20.0, 50, 75 }) z += 0.6f * (float)Math.Clamp((t - at) / 0.8, 0, 1);
        return new Vector2(0.3f, z);
    }

    private static RideTrack Track(Func<double, Vector2> at, double from = 0)
    {
        var made = new RideTrack();
        for (double t = from; t < 100; t += 1 / 60.0) made.Add(t, at(t));
        return made;
    }

    [Theory]
    [InlineData(0.1)]
    [InlineData(0.9)]
    [InlineData(3)]
    public void SeenLateIsSeenInItsPlace(double late)
    {
        var still = Track(Stood).Still(6);
        Assert.Equal(6, still.Count);
        var seen = Track(t => Stood(t - late));
        // (at one moment in the middle of the ride it was up to a whole stagger off)
        Assert.True(Stood(50.7).DistanceTo(Stood(50.7 - late)) > 0.07f);
        var (times, off) = seen.Against(still);
        Assert.Equal(6, times);
        Assert.InRange(off, 0, 0.031f);
    }

    [Fact]
    public void ShownOffItsPlaceIsFound()
    {
        var still = Track(Stood).Still(6);
        Assert.InRange(Track(t => Stood(t) + new Vector2(0.15f, 0)).Against(still).Worst, 0.12f, 0.18f);
        // one stagger that never came over
        Assert.InRange(Track(t => Stood(Math.Min(t, 40))).Against(still).Worst, 0.5f, 1.3f);
    }

    [Fact]
    public void WhoNeverStandsStillOrIsNotSeenGivesNothing()
    {
        Assert.Empty(Track(t => new Vector2(0, (float)Math.Sin(t))).Still(6));
        Assert.Empty(new RideTrack().Still(6));
        Assert.Equal(0, new RideTrack().Against(Track(Stood).Still(6)).Seen);
    }
}
