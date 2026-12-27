using UnitSport.Airports.Journey;
using UnitSport.Airports.Landside;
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
}
