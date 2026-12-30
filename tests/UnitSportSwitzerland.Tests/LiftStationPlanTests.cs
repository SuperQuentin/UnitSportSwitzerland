using System;
using System.Linq;
using UnitSport.Terrain.Format;
using UnitSport.World.Ropeways;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// The stations' plans (#3383): the places people use are where the carriers really pass, nothing stands in the carriers'
/// way, and the frame goes to the world and back.
/// </summary>
public class LiftStationPlanTests
{
    private static RopewayLine Line(RopewayKind kind, double length, int seats, bool? detachable = null, double e = 0, double n = 0, double turned = 0, bool island = false, int? only = null, int? turn = null, float? run = null, int? side = null)
    {
        double de = Math.Sin(turned) * length, dn = Math.Cos(turned) * length;
        var line = new RopewayLine(kind == RopewayKind.CableCar ? RopewayKind.Gondola : kind, [e, e + de], [n, n + dn], [1000, 1000 + (float)length / 4]);
        string osm = kind switch
        {
            RopewayKind.CableCar => "cable_car", RopewayKind.Gondola => "gondola", RopewayKind.Chair => "chair_lift",
            RopewayKind.TBar => "t-bar", _ => "rope_tow",
        };
        line.Apply(new RopewayInfo(0, 0, 0, 0, osm, 0, seats, detachable, "") { Island = island ? true : null, Room0 = island ? 6f : null, Only = only, Turn0 = turn, Turn1 = turn, Long0 = run, Long1 = run, Side0 = side, Side1 = side });
        return line;
    }

    public static TheoryData<RopewayKind, double, int, bool> Every()
    {
        var all = new TheoryData<RopewayKind, double, int, bool>();
        foreach (var kind in Enum.GetValues<RopewayKind>())
            foreach (double length in new[] { 30.0, 90, 1200 })
                foreach (int seats in kind == RopewayKind.Chair ? new[] { 1, 2, 4, 6, 8 } : [0])
                    foreach (bool detachable in kind == RopewayKind.Chair ? new[] { true, false } : [true])
                        all.Add(kind, length, seats, detachable);
        return all;
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void A_carrier_at_a_berths_metre_is_where_the_plan_says(RopewayKind kind, double length, int seats, bool detachable)
    {
        var line = Line(kind, length, seats, detachable, 2_600_000, 1_100_000, 0.7);
        var p = line.Profile;
        foreach (bool top in new[] { false, true })
        {
            var plan = LiftStationPlan.Of(line, top);
            foreach (var berth in plan.Loading.Concat(plan.Unloading))
            {
                int carrier = berth.SecondTrack ? 1 : 0;
                // a cable car's second cabin is half a trip ahead of the first
                double time = p.TimeAt(berth.Q) - carrier * p.Interval;
                var real = RopewayMotion.Place(line, carrier, time);
                var said = plan.InWorld(berth.Carrier);
                Assert.Equal(real.E, said.E, 2);
                Assert.Equal(real.N, said.N, 2);
                Assert.Equal(real.DirE, said.DirE, 3);
                Assert.Equal(real.DirN, said.DirN, 3);
                if (!line.Shuttle)
                    Assert.True(p.Where(p.TimeAt(berth.Q)).Speed <= p.StationSpeed + 0.01, "one boards at the station's speed");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void The_way_through_the_station_is_the_carriers(RopewayKind kind, double length, int seats, bool detachable)
    {
        var line = Line(kind, length, seats, detachable);
        var p = line.Profile;
        foreach (bool top in new[] { false, true })
        {
            var plan = LiftStationPlan.Of(line, top);
            for (double q = 0.01; q < p.Round; q += p.Round / 211)
            {
                var real = RopewayMotion.Place(line, 0, p.TimeAt(q));
                var way = plan.InWorld(plan.Way(q));
                Assert.True(Math.Abs(real.E - way.E) < 0.02 && Math.Abs(real.N - way.N) < 0.02, $"{kind} {length} m, {q:0.0} m round");
                Assert.Equal(real.DirE, way.DirE, 3);
                Assert.Equal(real.DirN, way.DirN, 3);
            }
        }
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void Nothing_and_nobody_stands_where_the_carriers_pass(RopewayKind kind, double length, int seats, bool detachable)
    {
        var line = Line(kind, length, seats, detachable);
        var p = line.Profile;
        foreach (bool top in new[] { false, true })
        {
            var plan = LiftStationPlan.Of(line, top);
            var standing = plan.Gates.Concat(plan.PassGates).Append(plan.Booth.Door).Append(plan.Booth.Desk).ToList();
            if (plan.Queue is { } queue) standing.AddRange(Enumerable.Range(0, queue.Places).Select(queue.At));
            if (line.Cabin) standing.AddRange(plan.Loading.Concat(plan.Unloading).Select(b => b.Stand));
            if (plan.WayOut is { } way) standing.Add(way);
            for (double q = 0; q < p.Round; q += line.Shuttle ? 1 : 0.2)
            {
                var c = plan.Way(q);
                if (Math.Abs(c.Up) > 40) continue;
                foreach (var track in line.Shuttle ? new[] { c, c.Moved(-line.Side, 0) } : [c])
                {
                    foreach (var s in standing)
                    {
                        double along = (s.Right - track.Right) * track.FaceRight + (s.Up - track.Up) * track.FaceUp;
                        double across = (s.Right - track.Right) * track.FaceUp - (s.Up - track.Up) * track.FaceRight;
                        Assert.False(Math.Abs(along) < 0.8 && Math.Abs(across) < plan.HalfWidth + 0.2, $"{kind} {seats} top={top}: {s} is hit at {q:0.0} m");
                    }
                    Assert.False(plan.Booth.Area.Contains(track.Right, track.Up, plan.HalfWidth * 0.9f), $"{kind} {seats} top={top}: the booth is hit");
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void The_control_cabin_is_clear_of_the_carriers_at_each_of_its_places(RopewayKind kind, double length, int seats, bool detachable)
    {
        foreach (var line in kind == RopewayKind.CableCar ? new[] { Line(kind, length, seats), Line(kind, length, seats, island: true), Line(kind, length, seats, only: 0), Line(kind, length, seats, only: 1) } : [Line(kind, length, seats, detachable)])
            foreach (bool top in new[] { false, true })
            {
                var plan = LiftStationPlan.Of(line, top);
                Assert.Same(plan.BoothPlaces[0], plan.Booth);
                for (double q = 0; q < line.Profile.Round; q += line.Shuttle ? 1 : 0.2)
                {
                    var c = plan.Way(q);
                    if (Math.Abs(c.Up) > 40) continue;
                    for (int i = 0; i < plan.BoothPlaces.Count; i++)
                        foreach (var track in line.Shuttle ? new[] { c, c.Moved(-line.Side, 0) } : [c])
                            Assert.False(plan.BoothPlaces[i].Area.Contains(track.Right, track.Up, plan.HalfWidth * 0.9f), $"{kind} {seats} top={top} island={line.Island} only={line.Only}: hit at place {i}");
                }
            }
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void The_parts_of_a_station_keep_apart_and_on_level_ground(RopewayKind kind, double length, int seats, bool detachable)
    {
        var line = Line(kind, length, seats, detachable);
        foreach (bool top in new[] { false, true })
        {
            var plan = LiftStationPlan.Of(line, top);
            if (plan.Queue is { } queue)
            {
                Assert.False(queue.Area.Overlaps(plan.Booth.Area));
                foreach (var gate in plan.Gates) Assert.False(queue.Area.Contains(gate.Right, gate.Up));
                for (int i = 0; i < queue.Places; i++)
                    Assert.True(queue.Area.Contains(queue.At(i).Right, queue.At(i).Up, 0.01f));
            }
            if (plan.Exit is { } exit) Assert.False(exit.Area.Overlaps(plan.Booth.Area));
            foreach (var berth in plan.Loading.Concat(plan.Unloading))
            {
                Assert.True(plan.Bounds.Contains(berth.Stand.Right, berth.Stand.Up));
                foreach (var seat in berth.Seats) Assert.True(plan.Bounds.Contains(seat.Right, seat.Up));
            }
            foreach (var gate in plan.Gates) Assert.True(plan.Bounds.Contains(gate.Right, gate.Up));
            Assert.Equal(line.Cabin, plan.Lane != null);
        }
    }

    public static TheoryData<RopewayKind, int, int?, float?, int?> Moved()
    {
        var all = new TheoryData<RopewayKind, int, int?, float?, int?>();
        foreach (var (kind, seats) in new[] { (RopewayKind.Chair, 1), (RopewayKind.Chair, 4), (RopewayKind.Chair, 8), (RopewayKind.TBar, 2), (RopewayKind.Gondola, 8), (RopewayKind.CableCar, 60) })
            foreach (int turn in new[] { 0, 1, 2 })
                foreach (float? run in new float?[] { null, 3 }) all.Add(kind, seats, turn, run, null);
        foreach (int side in new[] { 0, 1 }) all.Add(RopewayKind.Gondola, 8, null, null, side);
        return all;
    }

    /// <summary>A queue or an exit moved for the ground or a neighbour is as good as the usual one: nobody waits in the carriers' way.</summary>
    [Theory]
    [MemberData(nameof(Moved))]
    public void A_moved_queue_keeps_clear_of_the_carriers_and_leads_onto_the_platform(RopewayKind kind, int seats, int? turn, float? run, int? side)
    {
        var line = Line(kind, 1200, seats, turn: turn, run: run, side: side);
        var p = line.Profile;
        foreach (bool top in new[] { false, true })
        {
            var plan = LiftStationPlan.Of(line, top);
            var standing = plan.Gates.Concat(plan.PassGates).Append(plan.Booth.Door).Append(plan.Booth.Desk).ToList();
            if (plan.Queue is { } queue)
            {
                standing.AddRange(Enumerable.Range(0, queue.Places).Select(queue.At));
                Assert.False(queue.Area.Overlaps(plan.Booth.Area));
                foreach (var gate in plan.Gates) Assert.False(queue.Area.Contains(gate.Right, gate.Up));
                Assert.True(plan.Bounds.Contains(queue.Back(-0.2f).Right, queue.Back(-0.2f).Up, plan.Graded ? 0.8f : 9), "the front is at the platform");
                if (run is { } asked) Assert.Equal(asked, queue.Length);
            }
            if (line.Cabin) standing.AddRange(plan.Loading.Concat(plan.Unloading).Select(b => b.Stand));
            if (line.Cabin) standing.Add(plan.WayOut!.Value);
            if (side is { } one)
                foreach (var b in plan.Loading.Concat(plan.Unloading)) Assert.Equal(one == 0, b.Stand.Right > 0);
            for (double q = 0; q < p.Round; q += line.Shuttle ? 1 : 0.2)
            {
                var c = plan.Way(q);
                if (Math.Abs(c.Up) > 40) continue;
                foreach (var track in line.Shuttle ? new[] { c, c.Moved(-line.Side, 0) } : [c])
                    foreach (var s in standing)
                    {
                        double along = (s.Right - track.Right) * track.FaceRight + (s.Up - track.Up) * track.FaceUp;
                        double across = (s.Right - track.Right) * track.FaceUp - (s.Up - track.Up) * track.FaceRight;
                        Assert.False(Math.Abs(along) < 0.8 && Math.Abs(across) < plan.HalfWidth + 0.2, $"{kind} top={top}: {s} is hit at {q:0.0} m");
                    }
            }
        }
    }

    [Fact]
    public void A_way_stays_on_the_ground_where_it_can()
    {
        // level ground a hand under the platform, then a hill falling away beside it by one in twenty, one in four, and a cliff
        LiftWalk Walk(Func<float, float> fall) => new(new LiftSpot(0, 0, 0, 1, 0), 2, 9, (right, _) => -fall(right));
        var level = Walk(_ => 0.05f);
        Assert.DoesNotContain(true, level.Decked);
        Assert.Equal(-0.05f, level.Height(5), 2);
        var gentle = Walk(r => r / 20);
        Assert.True(gentle.Highest < LiftWalk.Near && gentle.Leads);
        var steep = Walk(r => r / 4);
        Assert.InRange(steep.Highest, 0.9f, 2.5f);
        Assert.True(steep.Leads);
        Assert.InRange(steep.Places[^1].Y - steep.Places[^1].High, -0.01f, 0.05f);   // it ends on the ground, not in the air
        for (int i = 1; i < steep.Places.Count; i++) Assert.True(steep.Places[i - 1].Y - steep.Places[i].Y <= LiftWalk.Steep * 1.01f);
        Assert.False(Walk(r => r > 3 ? 30 : 0).Leads);
        // ground rising above the platform's height is walked on too
        Assert.Equal(0.5f, Walk(r => -r / 10).Height(5), 2);
    }

    [Fact]
    public void Each_rider_of_a_chair_has_a_gate_of_their_own_and_no_two_ways_cross()
    {
        var plan = LiftStationPlan.Of(Line(RopewayKind.Chair, 1200, 6, true), false);
        var seats = plan.Loading.Single().Seats;
        Assert.Equal(6, seats.Count);
        Assert.Equal(6, plan.Gates.Count);
        Assert.NotNull(plan.Carpet);
        for (int step = 0; step <= 20; step++)
        {
            float t = step / 20f;
            var at = seats.Select((s, i) => (X: plan.Gates[i].Right + (s.Right - plan.Gates[i].Right) * t, Y: plan.Gates[i].Up + (s.Up - plan.Gates[i].Up) * t)).ToArray();
            for (int i = 0; i < 6; i++)
                for (int j = 0; j < i; j++)
                    Assert.True(Math.Sqrt(Math.Pow(at[i].X - at[j].X, 2) + Math.Pow(at[i].Y - at[j].Y, 2)) > 0.4);
        }
    }

    [Fact]
    public void Chairs_and_drag_lifts_carry_up_only_and_cabins_both_ways()
    {
        foreach (var kind in Enum.GetValues<RopewayKind>())
        {
            var line = Line(kind, 1200, kind == RopewayKind.Chair ? 4 : 0);
            var bottom = LiftStationPlan.Of(line, false);
            var top = LiftStationPlan.Of(line, true);
            Assert.NotEmpty(bottom.Loading);
            Assert.NotEmpty(top.Unloading);
            Assert.Equal(line.Cabin, bottom.Unloading.Count > 0);
            Assert.Equal(line.Cabin, top.Loading.Count > 0);
            Assert.Equal(line.Cabin, top.Exit == null);
            Assert.NotEmpty(bottom.PassGates);
        }
    }

    [Fact]
    public void The_floor_is_level_with_the_carriers()
    {
        var chair = Line(RopewayKind.Chair, 1200, 4);
        Assert.Equal(1000 - chair.Hang - 0.5, LiftStationPlan.Of(chair, false).GroundAlt, 3);
        var cabin = LiftStationPlan.Of(Line(RopewayKind.Gondola, 1200, 0), true);
        Assert.Equal(1300 - 3.2, cabin.GroundAlt + cabin.Floor, 3);
    }

    [Fact]
    public void A_place_goes_to_the_world_and_back()
    {
        var plan = LiftStationPlan.Of(Line(RopewayKind.Chair, 1200, 4, true, 2_600_000, 1_100_000, 2.1), true);
        var (e, n, _, _, _) = plan.InWorld(new LiftSpot(3, -4, 0, 1, 0));
        var (right, up) = plan.FromWorld(e, n);
        Assert.Equal(3, right, 3);
        Assert.Equal(-4, up, 3);
    }

    [Fact]
    public void A_line_keeps_its_plan_until_it_is_told_more()
    {
        var line = Line(RopewayKind.Chair, 1200, 4);
        var before = LiftStationPlan.Of(line, false);
        Assert.Same(before, LiftStationPlan.Of(line, false));
        line.Apply(new RopewayInfo(0, 0, 0, 0, "chair_lift", 0, 6, true, ""));
        Assert.Equal(6, LiftStationPlan.Of(line, false).Gates.Count);
    }

    [Fact]
    public void Where_the_tracks_have_no_room_outside_both_cabins_are_boarded_from_between_them()
    {
        var line = Line(RopewayKind.CableCar, 800, 48, island: true);
        Assert.True(line.Island);
        float inside = line.Side - 2 * LiftStationPlan.Of(line, false).HalfWidth;
        foreach (bool top in new[] { false, true })
        {
            var plan = LiftStationPlan.Of(line, top);
            Assert.InRange(plan.Bounds.Width, inside - 0.21f, inside - 0.19f);   // 0.1 m from each cabin
            Assert.Equal(-line.Side / 2, plan.Bounds.Centre.Right, 3);
            Assert.Equal(2, plan.Loading.Count);
            foreach (var berth in plan.Loading)
            {
                Assert.True(plan.Bounds.Contains(berth.Stand.Right, berth.Stand.Up));
                Assert.True((berth.Carrier.Right - berth.Stand.Right) * berth.Stand.FaceRight > 0);   // looks at its own cabin
            }
            Assert.NotEqual(plan.Loading[0].Stand.FaceRight, plan.Loading[1].Stand.FaceRight);
            Assert.False(plan.Queue!.Area.Overlaps(plan.Booth.Area));
            Assert.False(plan.Bounds.Overlaps(plan.Booth.Area));
            foreach (var spot in new[] { plan.Queue.Head, plan.WayOut!.Value }) Assert.InRange(spot.Right, plan.Bounds.Right0 + 0.8f, plan.Bounds.Right1 - 0.8f);
            Assert.True(plan.Booth.Area.Up0 * plan.Past >= 2.2f || plan.Booth.Area.Up1 * plan.Past >= 2.2f);
        }
        // the queue ends before the railway behind the bottom end
        var last = LiftStationPlan.Of(line, false).Queue!;
        Assert.InRange(last.Back(last.Length).Up, -6.01f, -5f);
        Assert.Equal(8, LiftStationPlan.Of(line, true).Queue!.Length);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void With_no_room_between_the_tracks_either_one_cabin_is_boarded_from_its_outer_side(int only)
    {
        var line = Line(RopewayKind.CableCar, 800, 48, only: only);
        Assert.Equal(only, line.Only);
        float half = LiftStationPlan.Of(line, false).HalfWidth;
        // out from the served cabin, m
        float Out(float right) => only == 0 ? right : -line.Side - right;
        foreach (bool top in new[] { false, true })
        {
            var plan = LiftStationPlan.Of(line, top);
            var berth = Assert.Single(plan.Loading);
            Assert.Equal(only == 1, berth.SecondTrack);
            Assert.Equal(berth, Assert.Single(plan.Unloading));
            Assert.True(plan.Bounds.Contains(berth.Stand.Right, berth.Stand.Up));
            var queue = plan.Queue!;
            var way = plan.WayOut!.Value;
            Assert.False(queue.Area.Overlaps(plan.Booth.Area));
            Assert.False(plan.Bounds.Overlaps(plan.Booth.Area));
            Assert.False(queue.Area.Contains(way.Right, way.Up, 0.4f));
            Assert.False(plan.Booth.Area.Contains(way.Right, way.Up, 0.4f));
            // everybody stays on that side, and nobody behind the end but the one in the control cabin
            foreach (var r in new[] { plan.Bounds, queue.Area, plan.Booth.Area }) Assert.True(Math.Min(Out(r.Right0), Out(r.Right1)) > half);
            foreach (var r in new[] { plan.Bounds, queue.Area }) Assert.True(Math.Max(r.Up0 * plan.Past, r.Up1 * plan.Past) < 2.4f);
            // the queue looks at the cabin from further out
            Assert.True(Out(queue.Back(queue.Length).Right) > Out(queue.Head.Right));
            Assert.True(Out(way.Right + way.FaceRight) > Out(way.Right));
        }
    }

    [Fact]
    public void The_cable_comes_down_to_the_ground_its_station_stands_on()
    {
        // drawn top first and 8 m above the ground at both ends, with a bend 10 m from the bottom one
        var line = new RopewayLine(RopewayKind.Gondola, [0, 0, 0, 0], [1000, 500, 10, 0], [1408, 1300, 1010, 1008]);
        line.Apply(new RopewayInfo(0, 1000, 0, 0, "gondola", 0, 8, null, "") { Ground0 = 1400, Ground1 = 1000, Closed0 = true });
        var bottom = LiftStationPlan.Of(line, false);
        Assert.Equal(1000, bottom.GroundAlt, 2);
        Assert.Equal(1400, LiftStationPlan.Of(line, true).GroundAlt, 2);
        Assert.Equal(1010 - 1008 + line.Alt[0], line.Alt[1], 2);
        Assert.Equal(1300, line.Alt[2]);
        Assert.True(line.Closed(true));
        Assert.False(line.Closed(false));
    }

    [Fact]
    public void A_lift_no_data_tells_of_keeps_the_maps_cable()
    {
        var line = Line(RopewayKind.Chair, 1200, 4);
        Assert.False(line.Grounded(false));
        Assert.Equal(1000, line.Alt[0]);
    }

    /// <summary>
    /// The lifts of the main story's first two missions (docs/notes/adventure/prologue.md), from what the game has built in alone: a map
    /// without <c>ropeways.json</c> has their stations too, for nobody boards a cabin without a platform.
    /// </summary>
    [Theory]
    [InlineData("Betten - Bettmeralp", RopewayKind.CableCar, 2649119.6, 1135759.0)]
    [InlineData("Bettmeralp - Bettmerhorn", RopewayKind.Gondola, 2648129.8, 1138068.7)]
    public void The_storys_lifts_have_stations_on_any_map(string name, RopewayKind kind, double e, double n)
    {
        var info = Assert.Single(KnownLifts.With(null).Ropeways, r => r.Name == name);
        Assert.InRange(Math.Abs(info.E0 - e) + Math.Abs(info.N0 - n), 0, 2);
        Assert.NotNull(info.Ground0);
        Assert.NotNull(info.Ground1);
        // as the map draws it: its ends well above the ground
        var line = new RopewayLine(kind, [info.E0, info.E1], [info.N0, info.N1], [info.Ground0!.Value + 11, info.Ground1!.Value + 11]);
        line.Apply(info);
        foreach (bool top in new[] { false, true })
        {
            var plan = LiftStationPlan.Of(line, top);
            Assert.True(line.Grounded(top));
            Assert.NotEmpty(plan.Loading);
            Assert.NotEmpty(plan.Unloading);
            Assert.NotNull(plan.Lane);
            Assert.Equal(top ? info.Ground1!.Value : info.Ground0!.Value, plan.GroundAlt, 2);
            Assert.InRange(plan.Cable - line.Hang - plan.Floor, -0.02f, 0.02f);   // the cabin's floor and the station's
        }
    }
}
