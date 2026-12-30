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

    private static readonly LiftCourse Normal = new(LiftRun.Normal, LiftWhy.None);

    /// <summary>Noon at 7000 s, on a lift that ran like that.</summary>
    private static LiftHours Noon(double sim, LiftCourse? course = null) => new(course ?? Normal, sim, 12 + (sim - 7000) * PerSecond, PerSecond);
    /// <summary>Always noon.</summary>
    private static LiftHours Still(double sim) => new(Normal, sim, 12, 0);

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
            uint taken = crowd.SeatsOf(trip, Still(0));
            int n = System.Numerics.BitOperations.PopCount(taken);
            Assert.Equal(crowd.RidersOf(trip, Still(0)), n);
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
            int a = crowd.RidersOf(trip, Still(0)), b = crowd.RidersOf(trip + 1, Still(0));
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
        new LiftPeopleCrowd(Line()).Queue(new LiftHours(Normal, 5000, 2, PerSecond), people);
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
            var hours = Noon(t);
            a.Queue(hours, now);
            new LiftPeopleCrowd(Line(type, seats, detachable)).Queue(hours, other);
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
        const double shut = 7000;
        var closed = LiftCourse.After(null, LiftRun.Normal.Then(shut, 1, false), LiftWhy.Hand, shut - 1);
        var before = new List<LiftPerson>();
        var after = new List<LiftPerson>();
        crowd.Queue(Noon(shut - 0.01), before);
        crowd.Queue(Noon(shut + 0.01, closed), after);
        Assert.NotEmpty(before);
        // the same people, where they were
        Assert.Subset(before.Select(p => p.Id).ToHashSet(), after.Select(p => p.Id).ToHashSet());
        Assert.InRange(after.Count, before.Count - 6, before.Count);
        crowd.Queue(Noon(shut + 90, closed), after);
        Assert.Empty(after);

        long aboard = crowd.Trip(shut) - 5, late = crowd.Trip(shut) + 5;
        Assert.Equal(crowd.RidersOf(aboard, Noon(shut)), crowd.RidersOf(aboard, Noon(shut, closed)));
        Assert.Equal(0, crowd.RidersOf(late, Noon(shut, closed)));

        // open again: what left empty stays empty, and the first come on foot
        const double opened = shut + 300;
        var open = LiftCourse.After(closed, closed.Run.Then(opened, 1, true), LiftWhy.None, opened - 1);
        Assert.Equal(0, crowd.RidersOf(late, Noon(opened, open)));
        crowd.Queue(Noon(opened + 0.1, open), after);
        Assert.All(after, p => Assert.Equal(LiftAct.Walk, p.Act));
        int waited = 0;
        for (int s = 40; s < 200; s += 10)
        {
            crowd.Queue(new LiftHours(open, opened + s, 12, 0), after);
            waited += after.Count(p => p.Act == LiftAct.Wait);
        }
        Assert.True(waited > 0);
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

    /// <summary>Stopped for a moment, slowed, closed, opened: 20 minutes of a lift somebody plays with.</summary>
    private static IEnumerable<(double Sim, LiftRun Run, LiftWhy Why)> Played()
    {
        var desk = new LiftDesk(Line());
        var last = desk.Run;
        for (double sim = 7000; sim < 8200; sim += 0.5)
        {
            if (sim == 7010) desk.Order(LiftOrder.Stop, sim);
            if (sim == 7100) desk.Order(LiftOrder.Slow, sim);
            if (sim == 7300) desk.Order(LiftOrder.Open, sim);
            if (sim == 7400) desk.Order(LiftOrder.Close, sim);
            if (sim == 7500) desk.Order(LiftOrder.Open, sim);
            desk.Tick(sim);
            if (desk.Run == last) continue;
            last = desk.Run;
            yield return (sim, desk.Run, desk.Why);
        }
    }

    [Fact]
    public void A_course_knows_when_it_was_what_oclock()
    {
        LiftCourse course = Normal;
        foreach (var (sim, run, why) in Played())
        {
            course = LiftCourse.After(course, run, why, sim);
            for (double t = 6990; t < sim + 60; t += 0.7)
                if (course.RateAt(t) > 0.01f) Assert.Equal(t, course.SimAt(course.TimeAt(t)), 3);
        }
        Assert.True(course.History().Count() >= 6);
    }

    [Fact]
    public void Whatever_is_done_to_the_lift_no_rider_changes_and_who_joins_late_sees_them()
    {
        var line = Line();
        var crowd = new LiftPeopleCrowd(line);
        var orders = Played().ToList();
        LiftCourse course = Normal;
        double ride = line.Profile.RideTime;
        var aboard = new Dictionary<long, uint>();
        int next = 0;
        for (double sim = 6900; sim < 8200; sim += 1)
        {
            while (next < orders.Count && orders[next].Sim <= sim)
            {
                var (at, run, why) = orders[next++];
                course = LiftCourse.After(course, run, why, at);
            }
            var hours = Noon(sim, course);
            // told every run in one go, now
            LiftCourse? told = null;
            foreach (var one in course.History())
                if (one.Run != LiftRun.Normal) told = LiftCourse.After(told, one.Run, one.Why, sim);
            var joined = Noon(sim, told ?? Normal);
            for (long trip = crowd.Trip(hours.Lift - ride); trip <= crowd.Trip(hours.Lift); trip++)
            {
                uint seats = crowd.SeatsOf(trip, hours);
                if (aboard.TryGetValue(trip, out uint had)) Assert.True(had == seats, $"trip {trip} had {had:b}, has {seats:b} at {sim}");
                aboard[trip] = seats;
                Assert.Equal(seats, crowd.SeatsOf(trip, joined));
            }
        }
        Assert.Contains(aboard.Values, s => s != 0);
    }
}
