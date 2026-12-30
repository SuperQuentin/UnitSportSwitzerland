using UnitSport.Terrain.Format;
using UnitSport.World.Ropeways;
using Xunit;

namespace UnitSport.Tests;

/// <summary>#3383, R8: who rides and who waits is the same everywhere, leaves seats free, nobody jumps, and a closing sends them home.</summary>
public class LiftPeopleCrowdTests
{
    private const double PerSecond = 1 / 60.0;   // a game day in 24 minutes

    private static RopewayLine Line(string type = "chair_lift", int seats = 4, bool detachable = true)
    {
        var kind = type switch { "chair_lift" => RopewayKind.Chair, "t-bar" or "platter" => RopewayKind.TBar, _ => RopewayKind.Gondola };
        var line = new RopewayLine(kind, [2_600_000, 2_600_000], [1_100_000, 1_101_200], [1000, 1300]);
        line.Apply(new RopewayInfo(0, 0, 0, 0, type, 0, seats, detachable, ""));
        return line;
    }

    private static LiftHours Noon(double lift) => new(lift, 12, PerSecond);

    [Fact]
    public void A_trips_carrier_is_at_the_loading_place_when_it_leaves()
    {
        var line = Line();
        var crowd = new LiftPeopleCrowd(line);
        double q = LiftStationPlan.Of(line, false).Loading[0].Q;
        foreach (long trip in new long[] { -3, 0, 1, 57, 100_003 })
        {
            double at = RopewayMotion.Loop(line, crowd.CarrierOf(trip), crowd.Leaves(trip) + 0.01);
            Assert.InRange(Math.Abs(at - q), 0, 0.2);
        }
    }

    [Theory]
    [InlineData("chair_lift", 8, 2)]
    [InlineData("chair_lift", 4, 2)]
    [InlineData("chair_lift", 2, 1)]
    [InlineData("t-bar", 2, 1)]
    public void Seats_stay_free_for_players(string type, int seats, int free)
    {
        var crowd = new LiftPeopleCrowd(Line(type, seats));
        int most = 0;
        for (long trip = 0; trip < 3000; trip++)
        {
            uint taken = crowd.SeatsOf(trip, Noon(crowd.Leaves(trip)), LiftGap.None);
            int n = System.Numerics.BitOperations.PopCount(taken);
            Assert.Equal(crowd.RidersOf(trip, Noon(crowd.Leaves(trip)), LiftGap.None), n);
            Assert.True(taken < 1u << seats, $"seats {taken:b} of {seats}");
            most = Math.Max(most, n);
        }
        Assert.Equal(seats - free, most);
    }

    [Fact]
    public void Every_other_single_seat_stays_free()
    {
        var crowd = new LiftPeopleCrowd(Line("platter", 1));
        int ridden = 0;
        for (long trip = 0; trip < 500; trip++)
        {
            int a = crowd.RidersOf(trip, Noon(0), LiftGap.None), b = crowd.RidersOf(trip + 1, Noon(0), LiftGap.None);
            Assert.True(a + b <= 1);
            ridden += a;
        }
        Assert.True(ridden > 50, $"{ridden}");
    }

    [Fact]
    public void Nobody_at_night_and_a_level_day()
    {
        Assert.Equal(0, LiftPeopleCrowd.Busy(RopewayKind.Chair, 3));
        Assert.Equal(0, LiftPeopleCrowd.Busy(RopewayKind.Chair, 16.5));
        Assert.Equal(LiftPeopleCrowd.Busy(RopewayKind.Chair, 10.5), LiftPeopleCrowd.Busy(RopewayKind.Chair, 14));
        var people = new List<LiftPerson>();
        new LiftPeopleCrowd(Line()).Queue(new LiftHours(5000, 2, PerSecond), LiftGap.None, people);
        Assert.Empty(people);
    }

    [Theory]
    [InlineData("chair_lift", 6, true)]
    [InlineData("chair_lift", 2, false)]
    [InlineData("t-bar", 2, false)]
    public void Two_peers_see_the_same_and_nobody_jumps(string type, int seats, bool detachable)
    {
        // two peers' own objects, one of which only just joined
        var a = new LiftPeopleCrowd(Line(type, seats, detachable));
        var was = new Dictionary<ulong, LiftPerson>();
        var now = new List<LiftPerson>();
        var other = new List<LiftPerson>();
        const double step = 0.1;
        int most = 0;
        for (double t = 7000; t < 7240; t += step)
        {
            var hours = Noon(7000) is var h ? h with { Lift = t, Hour = 12 + (t - 7000) * PerSecond } : default;
            a.Queue(hours, LiftGap.None, now);
            new LiftPeopleCrowd(Line(type, seats, detachable)).Queue(hours, LiftGap.None, other);
            Assert.Equal(now, other);
            most = Math.Max(most, now.Count);
            var here = new Dictionary<ulong, LiftPerson>();
            foreach (var p in now)
            {
                Assert.True(here.TryAdd(p.Id, p), "the same person twice");
                if (was.TryGetValue(p.Id, out var before))
                {
                    double moved = Math.Sqrt(Math.Pow(p.Spot.Right - before.Spot.Right, 2) + Math.Pow(p.Spot.Up - before.Spot.Up, 2));
                    Assert.True(moved <= 4.5 * step, $"{moved:F2} m in {step} s at {t:F1}");
                }
                else if (t > 7000) Assert.True(Behind(a, type, seats, detachable, p) > LiftPeopleCrowd.Off - 1, "comes from well behind the gates");
            }
            was = here;
        }
        Assert.InRange(most, 3, 90);
    }

    private static double Behind(LiftPeopleCrowd _, string type, int seats, bool detachable, LiftPerson p)
    {
        var plan = LiftStationPlan.Of(Line(type, seats, detachable), false);
        var end = plan.Queue!.Back(plan.Queue.Length);
        return -((p.Spot.Right - end.Right) * plan.Queue.Head.FaceRight + (p.Spot.Up - end.Up) * plan.Queue.Head.FaceUp);
    }

    [Fact]
    public void A_closing_sends_the_queue_home_and_leaves_the_riders_aboard()
    {
        var crowd = new LiftPeopleCrowd(Line());
        double shut = 7000;
        var gap = LiftGap.None.Then(true, false, shut);
        var before = new List<LiftPerson>();
        var after = new List<LiftPerson>();
        crowd.Queue(Noon(shut - 0.01), LiftGap.None, before);
        crowd.Queue(Noon(shut + 0.01), gap, after);
        Assert.NotEmpty(before);
        // the same people, a step away from where they were
        Assert.Subset(before.Select(p => p.Id).ToHashSet(), after.Select(p => p.Id).ToHashSet());
        Assert.InRange(after.Count, before.Count - 6, before.Count);
        crowd.Queue(Noon(shut + 90), gap, after);
        Assert.Empty(after);

        long aboard = crowd.Trip(shut) - 5, late = crowd.Trip(shut) + 5;
        Assert.Equal(crowd.RidersOf(aboard, Noon(shut), LiftGap.None), crowd.RidersOf(aboard, Noon(shut), gap));
        Assert.Equal(0, crowd.RidersOf(late, Noon(shut), gap));

        // open again: what left empty stays empty, and the first come on foot
        var open = gap.Then(false, true, shut + 300);
        Assert.Equal(0, crowd.RidersOf(late, Noon(shut + 300), open));
        crowd.Queue(Noon(shut + 300.1), open, after);
        Assert.All(after, p => Assert.Equal(LiftAct.Walk, p.Act));
        crowd.Queue(Noon(shut + 420), open, after);
        Assert.Contains(after, p => p.Act == LiftAct.Wait);
    }

    [Fact]
    public void A_course_keeps_when_nobody_boarded()
    {
        var run = new LiftRun(99, 99, 1, 1, false);
        var closed = LiftCourse.After(null, run, LiftWhy.Hand, 98);
        Assert.Equal(new LiftGap(99, double.PositiveInfinity), closed.Gap);
        // it empties and stands, still the same gap; then it opens
        var stands = LiftCourse.After(closed, run.Then(400, 0, false), LiftWhy.Hand, 399);
        Assert.Equal(closed.Gap, stands.Gap);
        var open = LiftCourse.After(stands, stands.Run.Then(900, 1, true), LiftWhy.None, 899);
        Assert.Equal(99, open.Gap.Shut);
        Assert.Equal(open.Run.Lift, open.Gap.Opened);
        // a stop with people aboard is none
        Assert.Equal(LiftGap.None, LiftCourse.After(null, LiftRun.Normal.Then(50, 0, true), LiftWhy.None, 49).Gap);
        // found closed as somebody first came near: its chairs were always empty
        var found = LiftCourse.After(null, new LiftRun(10, 10, 0, 0, false), LiftWhy.Hours, 10).Gap;
        Assert.False(found.Boards(-5000));
    }

    [Fact]
    public void A_stop_changes_nobody()
    {
        var crowd = new LiftPeopleCrowd(Line());
        // stood for 30 s: the hour went on, the lift's time did not
        var before = new LiftHours(7000, 12, PerSecond);
        var after = new LiftHours(7000, 12.5, PerSecond);
        for (long trip = crowd.Trip(7000) - 60; trip < crowd.Trip(7000) + 20; trip++)
            Assert.Equal(crowd.SeatsOf(trip, before, LiftGap.None), crowd.SeatsOf(trip, after, LiftGap.None));
    }
}
