using Godot;
using UnitSport.Airports.Info;
using UnitSport.Airports.Journey;
using UnitSport.Airports.Landside;
using UnitSport.Airports.Passenger;
using UnitSport.Airports.Terminal;
using UnitSport.Terrain.Fixture;
using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSport.Tests;

/// <summary>What the whole journey through an airport is judged by (#3025): its table, and somebody who has only the signs.</summary>
public class AirportJourneyTests
{
    private static SitePoint P(double x, double y) => new(x, y);

    [Fact]
    public void A_promise_is_kept_within_what_whole_minutes_allow()
    {
        static JourneyPart Part(double metres, int? says, bool furthest = false) => new("p") { Metres = metres, Promised = says, ToFurthest = furthest };
        Assert.True(Part(500, null).Kept);
        Assert.True(Part(216, 3).Kept);          // three minutes' walk
        Assert.True(Part(280, 3).Kept);          // under a minute more
        Assert.False(Part(360, 3).Kept);         // five minutes' walk
        Assert.True(Part(36, 3).Kept);
        Assert.False(Part(72, 6).Kept);          // a minute's walk
        Assert.True(Part(72, 6, true).Kept);     // the furthest of several gates
        Assert.False(Part(720, 6, true).Kept);
    }

    [Fact]
    public void The_table_says_what_failed_and_why()
    {
        var good = new JourneyPart("walk") { Metres = 144, Seconds = 100.4, Promised = 2 };
        good.Frames.Add(10);
        good.Frames.Add(30);
        var bad = new JourneyPart("gate") { Why = "stuck" };
        bad.Notes.Add("waited 3 min");
        var table = JourneySheet.Table([good, bad]);
        Assert.Contains(table, l => l.Contains("walk") && l.Contains("ok") && l.Contains("100 s") && l.Contains("2 min") && l.Contains("20.0 ms") && l.Contains("30 ms"));
        Assert.Contains(table, l => l.Contains("in all") && l.Contains("1 of 2"));
        Assert.Contains("gate: stuck", table);
        Assert.Contains("gate: (waited 3 min)", table);
        Assert.Single(table.Where(l => l.StartsWith('|')).Select(l => l.Length).Distinct());
        Assert.False(JourneySheet.Good([good, bad]));
        Assert.True(JourneySheet.Good([good]));
    }

    [Fact]
    public void A_way_in_that_passes_its_own_later_part_is_driven_in_its_order()
    {
        // out along a motorway, round a loop and back 4 m beside it, across the first stretch
        var line = SignedRoad.Dense([P(0, 0), P(640, 0), P(690, 40), P(640, 80), P(580, 80), P(540, 4), P(300, 4), P(300, -100)], 2);
        double at = 0, whole = SiteGeometry.Length(line);
        for (double s = 0; s <= whole; s += 0.25)
        {
            var on = AccessWalks.Along(line, s);
            // 2.5 m to the left: nearer to the way back than to the way out
            at = SignedRoad.Ahead(line, on.At + SitePoint.Dir(on.Heading - 90) * 2.5, at);
            Assert.InRange(at, s - 10, s + 10);   // (the inside of a corner is cut)
        }
    }

    private static AccessPost Post(SitePoint on, SitePoint to, int minutes) => new(on + P(1.8, 0), on, [new AccessFinger(-1, on.HeadingTo(to), minutes)]);

    [Fact]
    public void The_fingers_lead_round_a_corner_to_the_door()
    {
        var (a, b, door) = (P(0, 0), P(50, 0), P(50, 40));
        var trip = PostReader.ToTerminal([Post(a, b, 2), Post(b, door, 1)], [door, P(-30, 40)], P(-3, 2));
        Assert.True(trip.Found, trip.Why);
        Assert.Equal(2, trip.Posts);
        Assert.Equal(2, trip.Minutes);
        Assert.Equal(door, trip.Way[^1]);
    }

    [Fact]
    public void A_finger_that_misleads_loses_somebody()
    {
        var (a, b, door) = (P(0, 0), P(50, 0), P(50, 40));
        // the corner's finger points on, away from the door
        var trip = PostReader.ToTerminal([Post(a, b, 2), Post(b, P(100, 0), 1)], [door], P(-3, 2));
        Assert.False(trip.Found);
        Assert.Contains("lost", trip.Why);
        // two that point at each other
        Assert.False(PostReader.ToTerminal([Post(a, b, 2), Post(b, a, 1)], [door], a).Found);
        // none in sight
        Assert.False(PostReader.ToTerminal([Post(a, b, 2)], [door], P(-300, 0)).Found);
    }

    [Fact]
    public void Who_follows_the_paint_takes_its_bends()
    {
        List<SitePoint> marked = [P(0, 0), P(25, 10), P(50, 0), P(50, 40)];
        var trip = PostReader.ToTerminal([Post(P(0, 0), P(50, 0), 2), Post(P(50, 0), P(50, 40), 1)], [P(50, 40)], P(-3, 0));
        Assert.True(trip.Found, trip.Why);
        Assert.Contains(P(25, 10), PostReader.Along(marked, trip));
        // posts of another way: straight from one to the next
        Assert.Equal(trip.Way, PostReader.Along([P(0, 0), P(0, 90)], trip));
    }

    [Fact]
    public void A_car_keeps_right_and_stops_beside_the_kerb()
    {
        var line = SignedRoad.Until([P(0, 0), P(100, 0), P(100, 100)], P(103, 50));
        Assert.Equal(150, SiteGeometry.Length(line), 0.01);
        var driven = SignedRoad.Driven(line, 1.7);
        Assert.Equal(-1.7, driven[10].Y, 0.05);        // eastbound: right is south
        Assert.Equal(101.7, driven[^1].X, 0.05);       // northbound: right is east
        for (int i = 1; i < driven.Count; i++) Assert.InRange(driven[i].DistanceTo(driven[i - 1]), 0.3, 3.5);
    }

    [Fact]
    public void A_car_stays_on_a_narrow_road_and_in_a_one_way_carriageway()
    {
        Assert.Equal(1.7, SignedRoad.KeepsRight(7, false, 1.7), 0.01);
        Assert.Equal(0, SignedRoad.KeepsRight(5, true, 1.7), 0.01);
        foreach (double width in (double[])[2.2, 3, 4, 6]) Assert.InRange(SignedRoad.KeepsRight(width, false, 1.7), 0, width / 4);
        // from a road of two lanes into a one-way one: over some metres, not at once
        var middle = SignedRoad.Driven([P(0, 0), P(100, 0)], 0);
        var beside = SignedRoad.Beside(middle, [.. middle.Select(p => p.X < 50 ? 1.7 : 0)]);
        Assert.Equal(-1.7, beside[5].Y, 0.01);
        Assert.Equal(0, beside[^3].Y, 0.01);
        for (int i = 1; i < beside.Count; i++) Assert.InRange(Math.Abs(beside[i].Y - beside[i - 1].Y), 0, 0.3);
    }

    [Fact]
    public void A_driver_brakes_for_a_bend_before_it()
    {
        var line = SignedRoad.Driven([P(0, 0), P(100, 0), P(100, 100)], 0);
        var pace = SignedRoad.Pace(line, 14);
        int bend = line.FindIndex(p => p.X > 97);
        Assert.Equal(14, pace[5], 0.01);
        Assert.InRange(pace[bend..(bend + 5)].Min(), 3, 6);
        // never more than its brakes take off, and at speed again after it
        for (int i = 1; i < pace.Length; i++) Assert.True(pace[i - 1] * pace[i - 1] - pace[i] * pace[i] <= 2 * 2 * line[i].DistanceTo(line[i - 1]) + 0.01);
        Assert.Equal(14, pace[^3], 0.01);
    }

    [Fact]
    public void A_way_to_a_car_park_ends_some_metres_into_it_or_beside_it()
    {
        SitePoint[] ring = [P(50, -10), P(90, -10), P(90, 10), P(50, 10)];
        Assert.Equal(58, SignedRoad.Into([P(0, 0), P(200, 0)], ring)[^1].X, 1.01);
        // the road beside it: where it first comes as near as it does
        var beside = SignedRoad.Into([P(0, 15), P(200, 15)], ring)[^1];
        Assert.InRange(beside.X, 47, 51);
    }

    [Fact]
    public void A_car_is_driven_round_the_others_to_a_free_place()
    {
        // a row of cars across, with a gap at one end; the place wished for is taken
        var cars = Enumerable.Range(0, 12).Select(i => P(i * 2.5, 20)).Append(P(10, 40)).ToList();
        bool Open(SitePoint p) => cars.TrueForAll(c => c.DistanceTo(p) >= 2.9);
        var found = LotWay.ToFree(P(10, 0), P(10, 40), Open, p => p.Y > 30);
        Assert.NotNull(found);
        var (bay, way) = found.Value;
        Assert.InRange(bay.DistanceTo(P(10, 40)), 2.9, 6);
        Assert.All(way, p => Assert.True(Open(p)));
        for (int i = 1; i < way.Count; i++) Assert.True(way[i].DistanceTo(way[i - 1]) < 2.3);
        // walled in: no way
        Assert.Null(LotWay.ToFree(P(0, 0), P(0, 100), p => Math.Abs(p.Y - 50) > 3, p => p.Y > 60));
    }

    /// <summary>Who has just dropped the bag stands with their back to every sign made for who comes from the street.</summary>
    [Fact]
    public void From_every_desk_the_signs_lead_to_every_gate()
    {
        var place = TerminalPlace.Of(FixtureAirport.Site(CoursePlace.Flat(2600000, 1200000)))[0];
        var plan = TerminalPlanner.Plan(place.Input, out string why);
        Assert.True(plan != null, why);
        var ways = new WayPlan(plan);
        var gates = ways.Targets.Where(t => t.Kind == WayKind.Gate).ToList();
        var desks = plan.Anchors.Where(a => (PassengerRules.ServiceOf(plan, a) & CounterService.Bags) != 0).ToList();
        Assert.True(gates.Count > 0 && desks.Count > 0);
        int looked = 0;
        foreach (var d in desks)
            foreach (var g in gates)
            {
                var trip = HallReader.Find(ways, d.Level, d.Frame.Out(new Vector2(0, d.D / 2 + 0.6f)), g.Id);
                Assert.True(trip.Found, $"from the desk at {d.At} to gate {g.Ref}: {trip.Why}");
                Assert.NotNull(trip.Minutes);
                Assert.True(HallReader.Metres(plan, trip.Way) > 10);
                if (trip.LookedRound) looked++;
            }
        Assert.True(looked <= desks.Count * gates.Count / 5, $"{looked} of {desks.Count * gates.Count} only by looking round");
    }
}
