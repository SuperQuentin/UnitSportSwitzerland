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
        double q = LiftBoarding.TakesAt(line, LiftLoading.Of(line).Load);
        foreach (long trip in new long[] { -3, 0, 1, 57, 100_003 })
        {
            double at = RopewayMotion.Loop(line, crowd.CarrierOf(trip), crowd.Leaves(trip) + 0.01);
            Assert.InRange(Math.Abs(at - q), 0, 0.2);
        }
    }

    [Theory]
    [InlineData("chair_lift", 8, 2)]
    [InlineData("chair_lift", 4, 2)]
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

    /// <summary>On small carriers every other one is wholly free: two friends may share a T-bar however busy it is.</summary>
    [Theory]
    [InlineData("platter", 1)]
    [InlineData("t-bar", 2)]
    [InlineData("chair_lift", 2)]
    [InlineData("chair_lift", 3)]
    public void Every_other_small_carrier_stays_free(string type, int seats)
    {
        var crowd = new LiftPeopleCrowd(Line(type, seats));
        int ridden = 0;
        for (long trip = 0; trip < 500; trip++)
        {
            int a = crowd.RidersOf(trip, Still(0)), b = crowd.RidersOf(trip + 1, Still(0));
            Assert.True(a == 0 || b == 0);
            Assert.True(a <= seats);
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
        var closed = LiftCourse.After(null, LiftRun.Normal.Then(shut, 1, false), LiftWhy.Hand);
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
        var open = LiftCourse.After(closed, closed.Run.Then(opened, 1, true), LiftWhy.None);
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
        var closed = LiftCourse.After(null, run, LiftWhy.Hand);
        Assert.Equal(new LiftGap(99, double.PositiveInfinity), closed.Gap);
        // it empties and stands, still the same gap; then it opens
        var stands = LiftCourse.After(closed, run.Then(400, 0, false), LiftWhy.Hand);
        Assert.Equal(closed.Gap, stands.Gap);
        var open = LiftCourse.After(stands, stands.Run.Then(900, 1, true), LiftWhy.None);
        Assert.Equal(99, open.Gap.Shut);
        Assert.Equal(open.Run.Lift, open.Gap.Opened);
        // a stop with people aboard is none
        Assert.Equal(LiftGap.None, LiftCourse.After(null, LiftRun.Normal.Then(50, 0, true), LiftWhy.None).Gap);
        // found closed as somebody first came near: its chairs were always empty
        var found = LiftCourse.After(null, new LiftRun(10, 10, 0, 0, false), LiftWhy.Hours).Gap;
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
            course = LiftCourse.After(course, run, why);
            for (double t = 6990; t < sim + 60; t += 0.7)
                if (course.RateAt(t) > 0.01f) Assert.Equal(t, course.SimAt(course.TimeAt(t)), 3);
        }
        Assert.True(course.History().Count() >= 6);
    }

    /// <summary>A real lift's line, straight between its ends.</summary>
    private static RopewayLine Real(RopewayInfo info)
    {
        var line = new RopewayLine(info.Type == "chair_lift" ? RopewayKind.Chair : RopewayKind.TBar, [info.E0, info.E1], [info.N0, info.N1], [info.Ground0 ?? 1000, info.Ground1 ?? 1300]);
        line.Apply(info);
        return line;
    }

    [Theory]
    [InlineData(10)]
    [InlineData(12)]
    [InlineData(15)]
    public void The_slowest_lift_is_as_full_along_its_whole_length_as_a_fast_one(double hour)
    {
        var real = KnownLifts.All.Where(l => l.Type is "chair_lift" or "t-bar" or "platter").Select(Real).Where(l => !l.Closed(false) && !l.Closed(true)).Select(l => (Line: l, Crowd: new LiftPeopleCrowd(l))).OrderBy(l => l.Crowd.Ride).ToList();
        var slow = real[^1];
        // a fast one: the quickest there is of some length
        var fast = real.Where(l => l.Line.Length > 800).MinBy(l => l.Crowd.Ride);
        Assert.True(slow.Crowd.Ride > 3 * fast.Crowd.Ride, $"{slow.Crowd.Ride:F0} s and {fast.Crowd.Ride:F0} s");
        double[] a = Shares(slow.Line, slow.Crowd), b = Shares(fast.Line, fast.Crowd);
        for (int k = 0; k < 4; k++)
        {
            Assert.InRange(a[k], 0.5, 1);
            Assert.True(Math.Abs(a[k] - b[k]) < 0.22, $"quarter {k}: {a[k]:F2} of {slow.Line.Name} ({slow.Crowd.Ride:F0} s), {b[k]:F2} of {fast.Line.Name} ({fast.Crowd.Ride:F0} s)");
        }

        // of the places the crowd may have, the share it has on each quarter of the ride
        double[] Shares(RopewayLine line, LiftPeopleCrowd crowd)
        {
            var had = new double[4];
            var might = new double[4];
            for (int day = 0; day < 20; day++)
            {
                var hours = new LiftHours(Normal, 100_000 + day * 1440, hour, PerSecond);
                for (long trip = crowd.Trip(hours.Lift); hours.Lift - crowd.Leaves(trip) < crowd.Ride; trip--)
                {
                    int k = Math.Min((int)((hours.Lift - crowd.Leaves(trip)) / crowd.Ride * 4), 3);
                    had[k] += crowd.RidersOf(trip, hours);
                    might[k] += crowd.Seats < 4 ? crowd.Riders / 2.0 : crowd.Riders;
                }
            }
            return had.Zip(might, (h, m) => h / m).ToArray();
        }
    }

    /// <summary>A closed hall has no queue of the crowd's yet: nobody comes through its walls, and nobody has a player's seat.</summary>
    [Fact]
    public void Nobody_of_the_crowd_uses_a_chairlift_with_a_closed_station()
    {
        var people = new List<LiftPerson>();
        var riders = new List<LiftRider>();
        int closed = 0;
        foreach (var line in KnownLifts.All.Where(l => l.Type is "chair_lift").Select(Real).Where(l => l.Closed(false) || l.Closed(true)))
        {
            closed++;
            var crowd = new LiftPeopleCrowd(line);
            var hours = Still(100_000);
            crowd.Queue(hours, people);
            Assert.Empty(people);
            crowd.Aboard(hours, riders);
            Assert.Empty(riders);
            crowd.Leaving(hours, true, people);
            Assert.Empty(people);
            for (int c = 0; c < line.Profile.Count; c++) Assert.Equal(0u, crowd.TakenOn(c, hours));
        }
        Assert.True(closed > 50, $"{closed}");
    }

    private static float Apart(LiftSpot a, LiftSpot b) => MathF.Sqrt((a.Right - b.Right) * (a.Right - b.Right) + (a.Up - b.Up) * (a.Up - b.Up));

    /// <summary>At every real station: in no carrier's way, by no cabin's door, in no wall, post or rail, and inside a hall that has one.</summary>
    [Fact]
    public void An_attendant_stands_in_nobodys_way()
    {
        var wrong = new List<string>();
        int stations = 0, none = 0;
        foreach (var l in KnownLifts.All.Where(l => l.Type is not "magic_carpet"))
        {
            var kind = l.Type switch { "gondola" or "cable_car" or "mixed_lift" => RopewayKind.Gondola, "chair_lift" => RopewayKind.Chair, _ => RopewayKind.TBar };
            float g0 = l.Ground0 ?? 1000, g1 = l.Ground1 ?? 1100;
            var line = new RopewayLine(kind, [l.E0, l.E1], [l.N0, l.N1], [g0 + 6, g1 + 6]);
            line.Apply(l);
            foreach (bool top in new[] { false, true })
            {
                var plan = new LiftStationPlan(line, top);
                if (plan.Loading.Count + plan.Unloading.Count == 0) continue;
                stations++;
                if (LiftPeopleCrowd.Attendant(plan) is not { } at) { none++; continue; }
                string where = $"{l.Name} ({l.Type}, {l.Seats}) {(top ? "top" : "bottom")} at {at.Right:F1}, {at.Up:F1}";
                var body = new LiftRect(at.Right, at.Up, at.Right, at.Up).Grown(LiftPeopleCrowd.AttendantHalf);
                if (LiftStationParts.Swept(plan, body)) wrong.Add($"{where}: in a carrier's way");
                if (plan.Loading.Concat(plan.Unloading).Any(b => Apart(b.Stand, at) < LiftPeopleCrowd.Elbow)) wrong.Add($"{where}: where people get on or off");
                if (plan.Hall is { } hall && !hall.Inside.Contains(at.Right, at.Up)) wrong.Add($"{where}: outside its hall");
                float floor = plan.Height(plan.Walks((_, _) => 0), at, (_, _) => 0);
                foreach (var p in LiftStationParts.Build(plan, (_, _) => 0, covered: true))
                    if (p.Solid && p.Box.End.Y > floor + 0.4f && p.Box.Position.Y < floor + 1.8f
                        && LiftRect.Between(p.Box.Position.X, -p.Box.Position.Z, p.Box.End.X, -p.Box.End.Z).Overlaps(body)) { wrong.Add($"{where}: in {p.Shape} {p.Surface} {p.Box}"); break; }
            }
        }
        Assert.True(wrong.Count == 0, $"{wrong.Count} of {stations}, {none} without one:\n{string.Join("\n", wrong.Take(30))}");
        Assert.True(none < stations / 20, $"{none} of {stations} without an attendant");
    }

    /// <summary>Who waits keeps their lane, looks ahead and only ever goes forward; nobody stands in anybody.</summary>
    [Theory]
    [InlineData("chair_lift", 4, true)]
    [InlineData("chair_lift", 6, true)]
    [InlineData("chair_lift", 2, false)]
    [InlineData("t-bar", 2, false)]
    [InlineData("platter", 1, false)]
    public void A_queue_moves_straight_on(string type, int seats, bool detachable)
    {
        var line = Line(type, seats, detachable);
        var crowd = new LiftPeopleCrowd(line);
        var head = LiftStationPlan.Of(line, false).Queue!.Head;
        var waited = new Dictionary<ulong, (float Across, float Along)>();
        var people = new List<LiftPerson>();
        var lanes = new HashSet<float>();
        int moves = 0;
        for (double t = 9000; t < 9400; t += 0.25)
        {
            crowd.Queue(Still(t), people);
            foreach (var p in people)
            {
                if (p.Act == LiftAct.Load) { waited.Remove(p.Id); continue; }
                float right = p.Spot.Right - head.Right, up = p.Spot.Up - head.Up;
                float along = right * head.FaceRight + up * head.FaceUp, across = right * head.FaceUp - up * head.FaceRight;
                if (waited.TryGetValue(p.Id, out var before))
                {
                    Assert.Equal(before.Across, across, 0.01f);
                    Assert.True(along > before.Along - 0.01f, $"{t}: back from {before.Along} to {along}");
                    Assert.True(p.Spot.FaceRight * head.FaceRight + p.Spot.FaceUp * head.FaceUp > 0.999f, $"{t}: looks aside");
                    if (along > before.Along + 0.01f) moves++;
                }
                else if (p.Act != LiftAct.Wait) continue;
                waited[p.Id] = (across, along);
                lanes.Add(MathF.Round(across, 1));
            }
            var standing = people.Where(p => p.Act == LiftAct.Wait).ToList();
            for (int i = 0; i < standing.Count; i++)
                for (int k = 0; k < i; k++) Assert.True(Apart(standing[i].Spot, standing[k].Spot) > 0.4f, $"{t}: two in one place");
        }
        Assert.True(moves > 50, $"{moves}");
        Assert.Equal(LiftStationPlan.Of(line, false).Queue!.Abreast, lanes.Count);
    }

    [Fact]
    public void Who_was_never_picked_up_has_no_gap_left()
    {
        Assert.Equal(1, LiftBoarding.Settling(0));
        Assert.Equal(0, LiftBoarding.Settling(double.PositiveInfinity));
        for (double s = 0; s < 12; s += 0.05) Assert.InRange(LiftBoarding.Settling(s) - LiftBoarding.Settling(s + 0.05), 0, 0.1);
    }

    [Fact]
    public void A_short_ride_goes_by_the_hour_it_left()
    {
        for (double hour = 0; hour < 24; hour += 0.1)
        {
            Assert.Equal(LiftPeopleCrowd.Busy(RopewayKind.Chair, hour), LiftPeopleCrowd.Busy(RopewayKind.Chair, hour, 0), 3);
            // and never fewer than at any hour of a longer one
            for (double x = 0; x <= 8; x += 0.5)
                Assert.True(LiftPeopleCrowd.Busy(RopewayKind.Chair, hour, 8) >= LiftPeopleCrowd.Busy(RopewayKind.Chair, (hour + x) % 24) - 0.001f, $"{hour:F1} + {x}");
        }
    }

    [Theory]
    [InlineData("chair_lift", 4, true)]
    [InlineData("t-bar", 2, false)]
    public void Whatever_is_done_to_the_lift_no_rider_changes_and_who_joins_late_sees_them(string type, int seats, bool detachable)
    {
        var line = Line(type, seats, detachable);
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
                var (_, run, why) = orders[next++];
                course = LiftCourse.After(course, run, why);
            }
            var hours = Noon(sim, course);
            // told every run in one go, now
            LiftCourse? told = null;
            foreach (var one in course.History())
                if (one.Run != LiftRun.Normal) told = LiftCourse.After(told, one.Run, one.Why);
            var joined = Noon(sim, told ?? Normal);
            for (long trip = crowd.Trip(hours.Lift - ride); trip <= crowd.Trip(hours.Lift); trip++)
            {
                uint sit = crowd.SeatsOf(trip, hours);
                if (aboard.TryGetValue(trip, out uint had)) Assert.True(had == sit, $"trip {trip} had {had:b}, has {sit:b} at {sim}");
                aboard[trip] = sit;
                Assert.Equal(sit, crowd.SeatsOf(trip, joined));
            }
        }
        Assert.Contains(aboard.Values, s => s != 0);
    }

    [Fact]
    public void Somebody_who_keeps_pressing_stop_and_start_makes_no_endless_history()
    {
        var line = Line();
        var crowd = new LiftPeopleCrowd(line);
        var desk = new LiftDesk(line);
        var rng = new Random(3489);
        LiftCourse? course = null;
        int changes = 0, most = 0;
        for (double sim = 7000; sim < 7900; sim += 0.5)
        {
            var was = desk.Run;
            // two orders a second for a minute, then one now and then
            if (sim < 7060 || rng.Next(20) == 0) desk.Order((LiftOrder)rng.Next(4), sim);
            desk.Tick(sim);
            if (desk.Run == was) continue;
            changes++;
            course = LiftCourse.After(course, desk.Run, desk.Why);
            var history = course.History().ToList();
            most = Math.Max(most, history.Count);
            Assert.True(history.Count <= LiftCourse.Most);

            // who joins now, told these runs, has the same riders on every chair
            LiftCourse? told = null;
            foreach (var one in history)
                if (one.Run != LiftRun.Normal) told = LiftCourse.After(told, one.Run, one.Why);
            Assert.Equal(course.Gap, told!.Gap);
            var here = Noon(sim, course);
            var there = Noon(sim, told);
            Assert.Equal(here.Lift, there.Lift, 9);
            for (long trip = crowd.Trip(here.Lift - line.Profile.RideTime); trip <= crowd.Trip(here.Lift) + 12; trip++)
                Assert.Equal(crowd.SeatsOf(trip, here), crowd.SeatsOf(trip, there));
        }
        Assert.True(changes > 3 * LiftCourse.Most && most == LiftCourse.Most, $"{changes} changes, {most} kept");
    }

    [Fact]
    public void Those_of_one_chair_look_different()
    {
        var crowd = new LiftPeopleCrowd(Line(seats: 8));
        for (long trip = 0; trip < 200; trip++)
            foreach (int looks in new[] { 8, 12 })
                Assert.Equal(8, Enumerable.Range(0, 8).Select(i => LiftPeopleCrowd.LookOf(crowd.IdOf(trip, i), looks)).Distinct().Count());
    }

    [Fact]
    public void Past_the_bound_nobody_changes_who_left_in_the_busy_hours()
    {
        var line = Line();
        var crowd = new LiftPeopleCrowd(line);
        // 14:00 now. It is as busy as it gets from 10:00 to 14:45; who left before that may change, the hour being off by about 35 minutes
        static LiftHours At(double sim, LiftCourse c) => new(c, sim, 14 + (sim - 7000) * PerSecond, PerSecond);
        long first = crowd.Trip(7000 - line.Profile.RideTime) + 1, last = crowd.Trip(7000);
        LiftCourse course = Normal;
        var run = LiftRun.Normal;
        for (int i = 0; i < 2 * LiftCourse.Most; i++)
        {
            run = run.Then(7000 + i * 3, i % 2, true);
            course = LiftCourse.After(course, run, LiftWhy.None);
        }
        Assert.DoesNotContain(course.History(), c => c.Run == LiftRun.Normal);
        var before = At(7000, Normal);
        var after = At(7000 + 6 * LiftCourse.Most, course);
        int busy = 0;
        for (long trip = first; trip <= last; trip++)
        {
            Assert.InRange(Math.Abs(after.At(crowd.Leaves(trip)) - before.At(crowd.Leaves(trip))), 0, 0.75);
            if (before.At(crowd.Leaves(trip)) < 10) continue;
            busy++;
            Assert.Equal(crowd.SeatsOf(trip, before), crowd.SeatsOf(trip, after));
        }
        Assert.True(busy > 10, $"{busy} chairs");
    }

    /// <summary>Everybody of a lift at one moment, in metres to the right of the cable and up the line from its bottom end.</summary>
    private static Dictionary<ulong, (float Right, float Up, bool Rides)> Everybody(RopewayLine line, LiftPeopleCrowd crowd, in LiftHours hours)
    {
        var all = new Dictionary<ulong, (float, float, bool)>();
        var people = new List<LiftPerson>();
        crowd.Queue(hours, people);
        foreach (var p in people) Assert.True(all.TryAdd(p.Id, (p.Spot.Right, p.Spot.Up, false)), "twice at the bottom");
        var riders = new List<LiftRider>();
        crowd.Aboard(hours, riders);
        var places = new HashSet<(int, int)>();
        foreach (var r in riders)
        {
            Assert.True(places.Add((r.Carrier, r.Place)), "two in one place");
            float s = RopewayMotion.Loop(line, r.Carrier, hours.Lift) + LiftBoarding.Ahead(line) - LiftBoarding.Behind(line, LiftLoading.Of(line), r.Carrier, hours.Lift);
            Assert.True(all.TryAdd(r.Id, (LiftBoarding.Across(line, r.Place), s, true)), "waits and rides");
        }
        crowd.Leaving(hours, true, people);
        foreach (var p in people) Assert.True(all.TryAdd(p.Id, (p.Spot.Right, p.Spot.Up + line.Length, false)), "rides and is off");
        return all;
    }

    [Theory]
    [InlineData("chair_lift", 6, true)]
    [InlineData("chair_lift", 4, true)]
    [InlineData("chair_lift", 2, false)]
    [InlineData("t-bar", 2, false)]
    [InlineData("platter", 1, false)]
    public void From_the_queue_to_the_way_off_nobody_is_snatched_or_vanishes(string type, int seats, bool detachable)
    {
        var line = Line(type, seats, detachable);
        var crowd = new LiftPeopleCrowd(line);
        const double step = 0.1;
        // (always noon: a slow lift takes 8 minutes, a third of the day)
        var was = Everybody(line, crowd, Still(7000));
        int boarded = 0, off = 0;
        for (double t = 7000 + step; t < 7200; t += step)
        {
            var now = Everybody(line, crowd, Still(t));
            foreach (var (id, a) in was)
            {
                if (!now.TryGetValue(id, out var b))
                {
                    Assert.True(a.Up > line.Length + LiftPeopleCrowd.OffFar - 2 || Math.Abs(a.Right) > LiftPeopleCrowd.OffFar - 2, $"gone at {a} at {t:F1}");
                    continue;
                }
                double moved = Math.Sqrt(Math.Pow(a.Right - b.Right, 2) + Math.Pow(a.Up - b.Up, 2));
                if (a.Rides != b.Rides)
                {
                    // picked up from the mark, let off where the chair is
                    Assert.True(moved < 0.9, $"{moved:F2} m from {a} to {b} at {t:F1}");
                    if (b.Rides) boarded++; else off++;
                }
                else Assert.True(moved <= Math.Max(4.5, line.Profile.LineSpeed * 1.1) * step, $"{moved:F2} m from {a} to {b} at {t:F1}");
            }
            was = now;
        }
        Assert.True(boarded > 5 && off > 5, $"{boarded} on, {off} off");
    }

    [Theory]
    [InlineData("chair_lift", 4)]
    [InlineData("chair_lift", 2)]
    [InlineData("t-bar", 2)]
    [InlineData("platter", 1)]
    public void A_player_is_never_given_the_place_of_somebody_of_the_crowd(string type, int seats)
    {
        var line = Line(type, seats);
        var crowd = new LiftPeopleCrowd(line);
        var riders = new List<LiftRider>();
        int count = line.Profile.Count, given = 0;
        double interval = line.Profile.Interval;
        for (int k = 0; k < 40; k++)
        {
            // asked for a moment before it is there, as players do
            long trip = crowd.Trip(7000) + 1 + k;
            double asks = crowd.Leaves(trip) - Math.Min(LiftBoarding.ClaimAhead, interval * 0.5);
            int carrier = crowd.CarrierOf(trip);
            uint taken = crowd.TakenOn(carrier, Still(asks));
            Assert.Equal(crowd.SeatsOf(trip, Still(asks)), taken);
            int place = new LiftSeats().Claim("p", line.Id, carrier, 0, LiftBoarding.Places(line), asks, asks + 600, (int)taken);
            Assert.True(seats < 4 || place >= 0, "no place left for a player");
            if (place < 0) continue;
            given++;
            crowd.Aboard(Still(crowd.Leaves(trip) + 1), riders);
            Assert.DoesNotContain(riders, r => r.Carrier == carrier && r.Place == place);
        }
        Assert.InRange(given, 20, 40);
        Assert.True(count > 0);
    }

    [Fact]
    public void A_closed_lift_takes_nobody_of_the_crowd()
    {
        var line = Line();
        var crowd = new LiftPeopleCrowd(line);
        const double shut = 7000;
        var closed = LiftCourse.After(null, LiftRun.Normal.Then(shut, 1, false), LiftWhy.Hand);
        var before = new List<LiftRider>();
        var after = new List<LiftRider>();
        crowd.Aboard(Noon(shut, closed), before);
        Assert.NotEmpty(before);
        for (double t = shut; t < shut + crowd.Ride + 5; t += 5)
        {
            crowd.Aboard(Noon(t, closed), after);
            Assert.Subset(before.Select(r => r.Id).ToHashSet(), after.Select(r => r.Id).ToHashSet());
        }
        Assert.Empty(after);
        for (int c = 0; c < line.Profile.Count; c++) Assert.Equal(0u, crowd.TakenOn(c, Noon(shut + 20, closed)));
    }
}
