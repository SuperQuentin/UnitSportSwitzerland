using Godot;
using UnitSport.ShootingRange;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RangeSight;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// What keeps a shooter's view free (#2407): the pad in front of the real front of the house (cause 1), ranges standing round each other found by where they stand, not by their facility id,
/// and a nearer range's bank and frames out of a longer lane (cause 2).
/// </summary>
public class RangeSightTests
{
    // ---- cause 1: the pad and the real front -------------------------------------------------------------------------------

    private static (double X, double S)[] House(double x0, double x1, double front, double back = -10) => [(x0, back), (x1, back), (x1, front), (x0, front)];

    [Fact]
    public void ThePadStandsInFrontOfTheRealFrontOfTheHouse()
    {
        // the front 1.3 m in front of the nominal line, as at many a house: the default setback holds
        Assert.Equal(2.7, LanePlanner.Setback(-1, 1, [House(-8, 8, 1.3)], 2.7, 15, 1.35, 2.15));
        // the front 8.2 m in front of it: the pad's rear clears it
        double s = LanePlanner.Setback(-1, 1, [House(-8, 8, 8.2)], 2.7, 15, 1.35, 2.15)!.Value;
        Assert.InRange(s - 1.35, 8.2, 8.3);
        // the house is all the room there is
        Assert.Null(LanePlanner.Setback(-1, 1, [House(-8, 8, 20)], 2.7, 15, 1.35, 2.15));
        // a house beside the pad is in nobody's way
        Assert.Equal(2.7, LanePlanner.Setback(-1, 1, [House(1.2, 8, 20)], 2.7, 15, 1.35, 2.15));
        // a pad wholly inside a footprint is inside, though no edge crosses it
        Assert.True(LanePlanner.Overlaps(House(-50, 50, 50, -50), -1, -1, 1, 1));
    }

    [Fact]
    public void ThePadMovesOnWhenTheHouseStillStandsAhead()
    {
        // free at 2.7 m already, but a wing ends 6 m ahead: the first place with a clear view is taken, the first free one when there is none
        Assert.Equal(6.0, LanePlanner.Setback(-1, 1, [], 2.7, 15, 1.35, 2.15, s => s >= 6));
        Assert.Equal(2.7, LanePlanner.Setback(-1, 1, [], 2.7, 15, 1.35, 2.15, _ => false));
    }

    private static ShootingRangeRecord Row(string id, string facility, int dist, double n0 = 1200000, double e0 = 2600000, double len = 17) =>
        new(id, ShootingPoint.FromLv95(e0, n0, 500), ShootingPoint.FromLv95(e0 + len, n0, 500), dist, ShootingSide.Left,
            ShootingPoint.FromLv95(e0, n0 + dist, 500), ShootingPoint.FromLv95(e0 + len, n0 + dist, 500), facility, ShootingConfidence.Mapped, "", "");

    [Fact]
    public void EachLaneStandsAtItsOwnSetback()
    {
        // the shooters look south: lane 1 is the eastern one
        var l = RangeLayout.Of(Row("r", "f", 300) with { Setback = "9.5,9.5,2.7,2.7," }, []);
        Assert.Equal([290.5, 290.5, 297.3, 297.3], l.Lanes.Take(4).Select(x => Math.Round(x.Firing!.Value.Z, 1)));
        Assert.Null(l.Lanes[4].Firing);   // no room for a pad
        Assert.True(l.Lanes[4].HasTarget);
        Assert.All(RangeLayout.Of(Row("r", "f", 300) with { Setback = "4.0" }, []).Lanes, x => Assert.Equal(296.0, x.Firing!.Value.Z, 1));
        // the platform steps back with it: two roofs, not one through the house
        var parts = RangeParts.Firing(l, (_, _) => 0);
        Assert.Equal([1, 2, 3, 4], parts.Numbers.Select(n => n.Number));
        Assert.All(parts.Solids, s => Assert.True(s.Centre.Z + s.Size.Z / 2 <= 290.5 + RangeLayout.PadBehind + 0.2 || s.Centre.X + s.Size.X / 2 >= l.Lanes[2].Firing!.Value.X - 1.8));
    }

    [Fact]
    public void NoPostStandsBeforeAShooter()
    {
        var l = RangeLayout.Of(Row("r", "f", 50, len: 9.6) with { FiringLift = 0.9 }, []);
        foreach (var lane in l.Lanes)
        {
            var eye = new Vector3((float)lane.Firing!.Value.X, 0.9f + 0.35f, (float)lane.Firing.Value.Z);
            Assert.DoesNotContain(RangeParts.Firing(l, (_, _) => 0).Solids, s => s.Centre.Z - s.Size.Z / 2 < eye.Z && Math.Abs(s.Centre.X - eye.X) < s.Size.X / 2 + 0.1 && s.Centre.Y + s.Size.Y / 2 > eye.Y);
        }
    }

    // ---- cause 2: the ranges round a range -----------------------------------------------------------------------------------

    [Fact]
    public void RangesAreFoundByWhereTheyStandNotByTheirFacility()
    {
        var far = Row("far", "one", 300);
        var near = Row("near", "two", 50, n0: 1200200, len: 9.6);   // filed apart, across the 300 m lanes
        var away = Row("away", "one", 50, e0: 2601000);             // the same facility, a kilometre off
        ShootingRangeRecord[] rows = [far, near, away];
        var circles = rows.Select(ShootingRanges.Circle).ToList();
        Assert.Equal(["far", "near"], ShootingRanges.Around(far, rows, circles).Select(r => r.Id));
        Assert.Equal(["far", "near"], ShootingRanges.Around(near, rows, circles).Select(r => r.Id));
        Assert.Equal(["away"], ShootingRanges.Around(away, rows, circles).Select(r => r.Id));
        // and the longer one keeps its line of fire clear of the nearer one's pads, as inside one facility
        Assert.False(RangeLayout.Of(near, ShootingRanges.Around(near, rows, circles)).HasFiring);
        Assert.All(RangeLayout.Of(far, ShootingRanges.Around(far, rows, circles)).Lanes, x => Assert.NotNull(x.Firing));
    }

    [Fact]
    public void JussysThreeRangesKnowEachOther()
    {
        // 300 m filed under its own id, 50 and 25 m under another
        var r300 = ShootingRanges.List.Single(r => r.Id == "{CDF6538A-07A4-4730-ABE6-905AB845034A}");
        var round = ShootingRanges.Around(r300);
        Assert.Equal([25, 50, 300], round.Select(r => r.DistanceM).Order());
        Assert.True(round.Select(r => r.Facility).Distinct().Count() > 1);
    }

    [Fact]
    public void ABankIsLoweredUnderALongerRangesLinesOfFireAndLeftOutWhereTooLow()
    {
        // five sections of 2 m on flat ground, a crown at 3.7 m; a line of fire crosses the second one at about 1.5 m
        double[] xs = [0, 2, 4, 6, 8, 10], flat = new double[6];
        var over = new LanePlanner.Sight(3, 1.5, 200, 3, 1.5, -80);
        var limits = LanePlanner.Bank(xs, flat, 3.7, 12, 4, 0.6, [over]);
        Assert.Equal([null, null, 1.2, null, null, null, null], limits);
        Assert.Equal(0, LanePlanner.Bank(xs, flat, 3.7, 12, 4, 0.6, [over with { Y0 = 0.8, Y1 = 0.8 }])[2]);
        // past the end: the slope there goes; over the crown or beside it all: nothing changes
        Assert.Equal(0, LanePlanner.Bank(xs, flat, 3.7, 12, 4, 0.6, [over with { X0 = -2, X1 = -2 }])[0]);
        Assert.Empty(LanePlanner.Bank(xs, flat, 3.7, 12, 4, 0.6, [over with { Y0 = 4.1, Y1 = 4.1 }]));
        Assert.Empty(LanePlanner.Bank(xs, flat, 3.7, 12, 4, 0.6, [over with { X0 = 30, X1 = 30 }]));
        // two lines: one level from the first to the last, not a notch at each
        var two = LanePlanner.Bank(xs, flat, 3.7, 12, 4, 0.6, [over, over with { X0 = 7, X1 = 7, Y0 = 2, Y1 = 2 }]);
        Assert.Equal([null, null, 1.2, 1.2, 1.2, null, null], two);
    }

    [Fact]
    public void TheBuiltBankKeepsToItsLimitsAndLeftOutTargetsAreNotBuilt()
    {
        var plain = Row("r", "f", 50, len: 8);
        double top = RangeParts.Targets(RangeLayout.Of(plain, []), (_, _) => 0).Mesh.Points.Max(p => p.Y);
        var l = RangeLayout.Of(plain with { Bank = "0.0,1.0,1.0,1.0,1.0,1.0,0.0", Omit = "2,3" }, []);
        Assert.Equal([2, 3], l.Lanes.Where(x => !x.HasTarget).Select(x => x.Number));
        Assert.All(l.Lanes.Where(x => !x.HasTarget), x => Assert.True(x.Firing == null && !x.Shootable));
        var parts = RangeParts.Targets(l, (_, _) => 0);
        Assert.Equal([1, 4, 5], parts.Numbers.Select(n => n.Number));
        Assert.True(top > 2.5 && parts.Mesh.Points.Where(p => p.Z < -1).Max(p => p.Y) <= 1.001, "the bank stands under its limit");
        // nothing past the ends where the slopes are left out
        var xs = RangeParts.ButtBorders(l);
        Assert.InRange(parts.Mesh.Points.Min(p => p.X), xs[0] - 0.01, 0);
        var none = RangeParts.Targets(RangeLayout.Of(plain with { Bank = "0.0,0.0,0.0,0.0,0.0,0.0,0.0" }, []), (_, _) => 0);
        Assert.True(none.Mesh.Points.Min(p => p.Z) > -0.6, "no bank at all");
    }

    [Fact]
    public void EveryRealRowsOpenLanesHaveATargetAPadAndRoomRoundThem()
    {
        foreach (var r in ShootingRanges.List)
        {
            var l = RangeLayout.Of(r);
            if (r.Setbacks.Count > 1) Assert.True(r.Setbacks.Count == l.Lanes.Count || (l.Lanes.Count == 1 && r.Setbacks.Count == 2));
            if (r.BankLimits.Count > 0) Assert.Equal(l.Lanes.Count + 2, r.BankLimits.Count);
            foreach (var lane in l.Lanes)
            {
                if (!lane.HasTarget) Assert.True(lane.Firing == null && !lane.Shootable);
                if (lane.Firing is { } f) Assert.InRange(f.Z, r.DistanceM - 17.5, r.DistanceM - RangeLayout.SetbackM + 2.5);
            }
        }
    }

    [Fact]
    public void TheSightPasssColumnsSurviveTheFile()
    {
        var row = Row("r", "f", 300) with { Setback = "9.5,2.7,,2.7,2.7", Omit = "3", Bank = "0.0,1.2,,,0.0,,", Flag = 2, ClearWalls = true, NoSteps = "-1,5" };
        using var ms = new MemoryStream();
        ShootingRangeFormat.Write(ms, "test", [row]);
        var back = ShootingRangeFormat.Read(new MemoryStream(ms.ToArray())).Single();
        Assert.Equal([9.5, 2.7, null, 2.7, 2.7], back.Setbacks);
        Assert.Equal([3], back.OmittedLanes);
        Assert.Equal([0, 1.2, null, null, 0, null, null], back.BankLimits);
        Assert.True(back.Flag == 2 && back.ClearWalls);
        Assert.Equal([-1, 5], back.StepsLeftOut);
        Assert.Throws<InvalidDataException>(() => ShootingRangeFormat.Write(new MemoryStream(), "test", [row with { Setback = "x" }]));
        Assert.Throws<InvalidDataException>(() => ShootingRangeFormat.Write(new MemoryStream(), "test", [row with { Flag = 3 }]));
    }
}
