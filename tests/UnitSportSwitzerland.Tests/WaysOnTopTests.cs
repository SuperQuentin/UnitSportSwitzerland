using UnitSport.Tools.TerrainPreprocessor;
using Xunit;

namespace UnitSport.Tests;

/// <summary>One street mapped as two OSM ways on one line is one road (#3213); forks, side roads and roads on another layer are left alone.</summary>
public class WaysOnTopTests
{
    private static WaysOnTop.Way Way(long id, bool named, int rank, string kind, params (long Id, double E, double N)[] p) =>
        new(id, kind, named, rank, p.Select(q => q.Id).ToArray(), p.Select(q => q.E).ToArray(), p.Select(q => q.N).ToArray());

    private static WaysOnTop.Result Drop(params WaysOnTop.Way[] ways) => WaysOnTop.Drop(ways, _ => false);

    /// <summary>Well Road's own two ways (28555827 and 584045403), metres from the place: 196 m on each other, 11 m of the unnamed one left.</summary>
    [Fact]
    public void WellRoadStaysAndTheUnnamedWayKeepsItsOtherEnd()
    {
        var well = Way(28555827, true, 0, "", (4126690103, 446.877, 262.307), (313705811, 315.752, 215.256), (313705818, 117.77, 142.319));
        var other = Way(584045403, false, 0, "", (1739306164, 107.308, 138.475), (313705818, 117.77, 142.319), (5583417999, 302.308, 210.157));
        var r = Drop(well, other);
        var t = Assert.Single(r.Found);
        Assert.Equal((0, 1), (t.Kept, t.Dropped));
        Assert.InRange(t.Metres, 195, 198);
        Assert.Equal(new long[] { 1739306164, 313705818 }, Assert.Single(r.Pieces[1]).Refs);
        Assert.False(r.Pieces.ContainsKey(0));
        Assert.Empty(r.Moved);
        Assert.Equal((1, 0), (Drop(other, well).Found[0].Kept, Drop(other, well).Found[0].Dropped));
    }

    [Fact]
    public void WhatHangsOnTheDroppedWayJoinsTheOneThatStays()
    {
        var kept = Way(1, true, 0, "", (1, 0, 0), (2, 100, 0));
        var twin = Way(2, false, 0, "", (1, 0, 0), (10, 40, 0.2), (11, 99.8, 0.1), (12, 100, 30));
        var side = Way(3, false, 0, "", (10, 40, 0.2), (13, 40, 50));
        var r = Drop(kept, twin, side);
        Assert.Equal(new long[] { 1, 10, 2 }, Assert.Single(r.Pieces[0]).Refs);         // the side road's node, put into the way that stays
        Assert.Equal((10L, 40.0, 0.0), r.Moved[10]);
        Assert.Equal((2L, 100.0, 0.0), r.Moved[11]);                       // the piece left hangs on the end that is there already
        Assert.Equal(new long[] { 11, 12 }, Assert.Single(r.Pieces[1]).Refs);
    }

    [Fact]
    public void ANodeSomethingElseUsesIsKept()
    {
        var kept = Way(1, true, 0, "", (1, 0, 0), (2, 100, 0));
        var twin = Way(2, false, 0, "", (1, 0, 0), (10, 40, 0.2), (2, 100, 0));
        Assert.Empty(Drop(kept, twin).Moved);
        var r = WaysOnTop.Drop([kept, twin], id => id == 10);
        Assert.Equal((10L, 40.0, 0.0), r.Moved[10]);
        Assert.Empty(r.Pieces[1]);
    }

    [Fact]
    public void ALongWayOverAShortOneLosesOnlyThatStretch()
    {
        var kept = Way(1, true, 0, "", (1, 50, 0), (2, 100, 0));
        var over = Way(2, false, 0, "", (10, 0, 0.1), (11, 200, 0.1));
        var r = Drop(kept, over);
        Assert.InRange(Assert.Single(r.Found).Metres, 49, 51);
        Assert.Equal("10,1 2,11", string.Join(' ', r.Pieces[1].Select(p => string.Join(',', p.Refs))));
    }

    [Theory]
    [InlineData(false, 0, 100, false, 5, 50, 1)]    // the bigger class
    [InlineData(true, 0, 50, false, 5, 100, 0)]     // a name before the class
    [InlineData(false, 0, 50, false, 0, 100, 1)]    // the longer
    [InlineData(false, 0, 100, false, 0, 100, 0)]   // alike: the older way
    public void WhichOneStays(bool nameA, int rankA, double lenA, bool nameB, int rankB, double lenB, int stays) =>
        Assert.Equal(stays, Assert.Single(Drop(Way(1, nameA, rankA, "", (1, 0, 0), (2, lenA, 0)), Way(2, nameB, rankB, "", (3, 0, 0.1), (4, lenB, 0.1))).Found).Kept);

    [Fact]
    public void RoadsOfTheirOwnAreLeftAlone()
    {
        var main = Way(1, true, 3, "0:0", (1, 0, 0), (2, 300, 0));
        // a carriageway or side road beside it; a fork as narrow as a freeway's ramp (0.5 m off after 10 m); a street across; a bridge over it
        Assert.Empty(Drop(main, Way(2, false, 0, "0:0", (3, 0, 3), (4, 300, 3))).Found);
        Assert.Empty(Drop(main, Way(3, false, 0, "0:0", (1, 0, 0), (4, 100, 5), (5, 200, 20))).Found);
        Assert.Empty(Drop(main, Way(4, false, 0, "0:0", (6, 150, -50), (7, 150, 50))).Found);
        Assert.Empty(Drop(main, Way(5, false, 0, "1:1", (8, 0, 0), (9, 300, 0))).Found);
        // ... and a short stretch of one line where two streets meet
        Assert.Empty(Drop(main, Way(6, false, 0, "0:0", (1, 0, 0), (10, 15, 0), (11, 40, 60))).Found);
    }
}
