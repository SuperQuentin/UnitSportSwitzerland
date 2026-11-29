using UnitSport.World;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// The bus timetable (#2064): which trips of a repeated hour run at a moment, where each should be (standing at its stops, the
/// run between them from standing to standing), and the pacing rules that keep a bus to its times.
/// </summary>
public class BusTimetableTests
{
    // three stops, 0 / 600 / 1500 m; a trip at :05 and one at :35, two minutes between stops, 30 s at the middle one
    private static BusTimetable Line() => new(
        [0, 600, 1500],
        [
            new BusTrip([300, 420, 570], [300, 450, 570]),
            new BusTrip([2100, 2220, 2370], [2100, 2250, 2370]),
        ]);

    [Fact]
    public void Running_RepeatsTheHour()
    {
        var line = Line();
        var runs = new List<BusRun>();
        line.Running(3600 * 5 + 400, runs);
        Assert.Equal([new BusRun(0, 5)], runs);
        line.Running(3600 * 5 + 1000, runs);
        Assert.Empty(runs);
        line.Running(-3600 + 2200, runs);   // before the clock's zero too
        Assert.Equal([new BusRun(1, -1)], runs);
    }

    [Fact]
    public void Running_ATripPastTheHour_RunsInBothHours()
    {
        var line = new BusTimetable([0, 2000], [new BusTrip([3500, 3800], [3500, 3800])]);
        var runs = new List<BusRun>();
        line.Running(3600 + 100, runs);   // :01:40 of hour 1: the trip of hour 0 is still on its way
        Assert.Equal([new BusRun(0, 0)], runs);
        line.Running(3600 + 3550, runs);
        Assert.Equal([new BusRun(0, 1)], runs);
    }

    [Fact]
    public void Where_StandsAtItsStopsAndRunsBetween()
    {
        var line = Line();
        var run = new BusRun(0, 2);
        double h = 7200;
        Assert.Equal(new BusPlace(0, 0, 1, 0), line.Where(run, h + 300));
        var half = line.Where(run, h + 360);
        Assert.Equal(-1, half.AtStop);
        Assert.InRange(half.Distance, 290, 300);   // a little short of halfway: the brake is harder than the pull-away
        Assert.Equal(new BusPlace(600, 1, 2, 0), line.Where(run, h + 430));
        Assert.Equal(new BusPlace(1500, 2, 2, 0), line.Where(run, h + 600));
    }

    [Fact]
    public void Profile_StartsAndEndsStanding_AndCoversTheRun()
    {
        double length = 600, time = 120;
        double last = -1;
        for (double t = 0; t <= time; t += 0.5)
        {
            var (s, v) = BusTimetable.Profile(length, time, t);
            Assert.True(s >= last - 1e-9, $"went back at {t}");
            Assert.True(v >= 0);
            last = s;
        }
        Assert.Equal(0, BusTimetable.Profile(length, time, 0).Distance);
        Assert.Equal(length, BusTimetable.Profile(length, time, time).Distance, 6);
        Assert.Equal(0, BusTimetable.Profile(length, time, time - 1e-6).Speed, 3);
        double v0 = BusTimetable.Cruise(length, time);
        // cruise: L = v T - v²/2a - v²/2b
        Assert.Equal(length, v0 * time - v0 * v0 / (2 * BusTimetable.Accel) - v0 * v0 / (2 * BusTimetable.Brake), 6);
    }

    [Fact]
    public void Profile_TooLittleTime_StillArrivesOnTime()
    {
        Assert.True(double.IsNaN(BusTimetable.Cruise(1000, 30)));
        Assert.Equal(1000, BusTimetable.Profile(1000, 30, 30).Distance, 6);
        var (mid, _) = BusTimetable.Profile(1000, 30, 15);
        Assert.InRange(mid, 1, 999);
    }

    [Fact]
    public void Times_AreInClockSeconds()
    {
        var line = Line();
        var run = new BusRun(1, 3);
        Assert.Equal(3 * 3600 + 2220, line.ArriveAt(run, 1));
        Assert.Equal(3 * 3600 + 2250, line.DepartAt(run, 1));
    }

    [Fact]
    public void Line_RefusesTimesThatGoBack()
    {
        Assert.Throws<ArgumentException>(() => new BusTimetable([0, 500], [new BusTrip([100, 90], [100, 90])]));
        Assert.Throws<ArgumentException>(() => new BusTimetable([0, 500], [new BusTrip([100], [100])]));
        Assert.Throws<ArgumentException>(() => new BusTimetable([500, 0], []));
    }

    [Fact]
    public void Pacing_EarlyWaits_LateShortensItsDwell()
    {
        // early: due at 100, stood 30 s at 90: stays
        Assert.False(BusPacing.MayLeave(90, 100, 30));
        Assert.True(BusPacing.MayLeave(100, 100, 30));
        // late: due long ago, leaves once its doors have been open the minimum
        Assert.False(BusPacing.MayLeave(500, 100, BusPacing.MinDwell - 1));
        Assert.True(BusPacing.MayLeave(500, 100, BusPacing.MinDwell));
    }

    [Fact]
    public void Pacing_NeverAboveTheLimit()
    {
        double limit = 13.9;
        Assert.Equal(limit, BusPacing.Pace(600, -5, limit));       // late: the limit
        Assert.Equal(limit, BusPacing.Pace(600, 20, limit));       // can't make it: the limit, not more
        double v = BusPacing.Pace(600, 120, limit);
        Assert.InRange(v, BusPacing.MinCruise, limit);
        Assert.Equal(BusPacing.MinCruise, BusPacing.Pace(100, 3000, limit));   // very early: not a crawl, it waits at the stop
        Assert.Equal(3, BusPacing.Pace(100, 3000, 3));             // a limit under the floor is still the limit
    }

    [Fact]
    public void Snap_OnlyFarBehindAndUnseen()
    {
        Assert.False(BusPacing.Snaps(BusPacing.SnapLate - 1, seen: false));
        Assert.True(BusPacing.Snaps(BusPacing.SnapLate + 1, seen: false));
        Assert.False(BusPacing.Snaps(BusPacing.SnapLate * 5, seen: true));
    }
}

/// <summary>The service hours on the sky's clock (#2064, the user's decision): the day, the night thinning, the interval.</summary>
public class BusServiceTests
{
    [Theory]
    [InlineData(5.4, false)]
    [InlineData(5.5, true)]
    [InlineData(12, true)]
    [InlineData(23.9, true)]
    [InlineData(0.4, true)]
    [InlineData(0.5, false)]
    [InlineData(3, false)]
    public void InService_FromFirstToLastPastMidnight(double hour, bool running) => Assert.Equal(running, BusService.InService(hour));

    [Fact]
    public void Night_EveryOtherTrip()
    {
        Assert.True(BusService.Runs(1, 12));
        Assert.True(BusService.Runs(0, 22));
        Assert.False(BusService.Runs(1, 22));
        Assert.False(BusService.Runs(0, 3));   // out of service altogether
        Assert.Equal(900, BusService.Interval(4, 3600, night: false));
        Assert.Equal(1800, BusService.Interval(4, 3600, night: true));
        Assert.Equal((5.5, 24.5), BusService.Hours("tpg-8"));
    }
}
