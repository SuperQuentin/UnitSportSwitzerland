using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.World.Ropeways;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>What the lifts stand on is built nearest first, and nothing goes before its replacement is there (#3383).</summary>
public class LiftBuildQueueTests
{
    private sealed record Thing(string Name, bool Station, double E, double N, bool Stands = false);

    /// <summary>Four lifts 56 m apart, each 500 m long, with pylons and a cable, as in the Ski area.</summary>
    private static List<Thing> Lifts()
    {
        var all = new List<Thing>();
        for (int i = 0; i < 4; i++)
        {
            all.Add(new($"cable{i}", false, i * 56, double.NaN));
            all.Add(new($"bottom{i}", true, i * 56, 0));
            all.Add(new($"top{i}", true, i * 56, 500));
            for (int k = 1; k < 5; k++) all.Add(new($"pylon{i}.{k}", false, i * 56, k * 100));
        }
        return all;
    }

    private static double Away(Thing t, (double E, double N) eye) =>
        Math.Sqrt(Math.Pow(t.E - eye.E, 2) + (double.IsNaN(t.N) ? Math.Pow(Math.Max(0, Math.Max(-eye.N, eye.N - 500)), 2) : Math.Pow(t.N - eye.N, 2)));

    private static List<string> Queue(List<Thing> things, params (double E, double N)[] eyes)
    {
        var nearest = eyes.Select(eye => things.Where(t => t.Station).MinBy(t => Away(t, eye))).ToHashSet();
        return [.. things.OrderBy(t => LiftBuildQueue.Key(t.Station, t.Stands, nearest.Contains(t), eyes.Min(eye => Away(t, eye)))).Select(t => t.Name)];
    }

    [Fact]
    public void The_station_somebody_is_at_comes_first_whatever_was_found_before_it()
    {
        for (int i = 0; i < 4; i++)
        {
            Assert.Equal($"bottom{i}", Queue(Lifts(), (i * 56 + 3, -5))[0]);
            Assert.Equal($"top{i}", Queue(Lifts(), (i * 56 - 4, 512))[0]);
        }
    }

    [Fact]
    public void Two_players_at_two_lifts_each_have_theirs_before_anything_else()
    {
        var queue = Queue(Lifts(), (2, 0), (3 * 56 + 5, 505));
        Assert.Equal(["bottom0", "top3"], queue.Take(2));
    }

    [Fact]
    public void Far_from_every_lift_each_players_nearest_station_still_comes_before_cables_and_pylons()
    {
        // one 700 m west of the first lift's foot, one 700 m beyond the last one's top
        var queue = Queue(Lifts(), (-700, 0), (3 * 56, 1200));
        Assert.Equal(new[] { "bottom0", "top3" }.ToHashSet(), queue.Take(2).ToHashSet());
        // halfway up a lift its pylons are nearer than either station: one station first all the same, then by distance
        var half = Queue(Lifts(), (56, 210));
        Assert.Equal("bottom1", half[0]);
        Assert.True(half.IndexOf("pylon1.2") < half.IndexOf("top1"));
    }

    [Fact]
    public void Only_a_missing_station_somebody_is_at_is_urgent()
    {
        Assert.True(LiftBuildQueue.Urgent(LiftBuildQueue.Key(true, false, false, LiftBuildQueue.StandsBy - 1)));
        Assert.False(LiftBuildQueue.Urgent(LiftBuildQueue.Key(true, false, true, LiftBuildQueue.StandsBy + 1)));
        Assert.False(LiftBuildQueue.Urgent(LiftBuildQueue.Key(true, true, true, 0)));   // the old one carries them
        Assert.False(LiftBuildQueue.Urgent(LiftBuildQueue.Key(false, false, false, 0)));
        // a missing one far off never passes one that is wanted now, however far
        Assert.True(LiftBuildQueue.Key(true, false, false, 29) < LiftBuildQueue.Key(true, false, true, 40));
        Assert.True(LiftBuildQueue.Key(true, false, true, 1e9) < LiftBuildQueue.Key(false, false, false, 0));
    }

    [Theory]
    [InlineData(true, true, false, LiftBuildQueue.Fate.Stay)]
    [InlineData(true, true, true, LiftBuildQueue.Fate.Swap)]
    [InlineData(false, false, true, LiftBuildQueue.Fate.Stay)]   // its lines are being read: nobody knows yet
    [InlineData(false, false, false, LiftBuildQueue.Fate.Stay)]
    [InlineData(false, true, true, LiftBuildQueue.Fate.Go)]      // no longer one of them
    [InlineData(false, true, false, LiftBuildQueue.Fate.Go)]
    public void A_line_goes_only_when_the_lines_read_again_do_not_have_it(bool found, bool loaded, bool older, LiftBuildQueue.Fate fate) =>
        Assert.Equal(fate, LiftBuildQueue.Of(found, loaded, older));

    [Fact]
    public void What_stands_is_kept_by_its_place_along_the_line()
    {
        // the same line, read again
        float[] line = [0, 900, 100, 300, 500, 700];
        Assert.Equal([0, 1, 2, 3, 4, 5], LiftBuildQueue.Kept(line, line));
        // two metres longer, a pylon less, one more in another place
        Assert.Equal([0, 1, 2, -1, 4, 5], LiftBuildQueue.Kept(line, [0, 902, 100.4f, 250, 500, 699.5f]));
        // no old pylon stands in for two
        Assert.Equal([0, 1, 2, -1], LiftBuildQueue.Kept([0, 900, 100], [0, 900, 100.2f, 100.6f]));
        Assert.Equal([0, 1], LiftBuildQueue.Kept(line, [0, 900]));
    }
}
