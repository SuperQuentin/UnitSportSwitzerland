using UnitSport.Airports.Landside;
using UnitSport.Terrain.Fixture;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The street side of an airport (#2633): the walks from the car parks and stops, their posts, the kerb's bays.</summary>
public class AirportLandsideTests
{
    private static readonly CoursePlace Place = CoursePlace.Flat(2600000, 1200000);

    /// <summary>The test airport with its roads as the course lays them; its doors in the middle of the hall's front.</summary>
    private static (AirportSite Site, SitePoint[] Doors, LandsideData Data) Fixture(double turn = 0)
    {
        var site = FixtureAirport.Site(Place);
        var t = site.Terminals[0].Outline.Outer;
        // the hall's front is the outline's southernmost wall
        var front = t.OrderBy(p => p.Y).Take(2).OrderBy(p => p.X).ToArray();
        SitePoint Door(double k) => front[0] + (front[1] - front[0]) * k + new SitePoint(0, -2.5);
        var data = new LandsideData();
        data.Roads.Add(new AccessRoad(site.Landside.Kerbs[0].Line, RoadClass.Road, 7, 1));
        return (site, [Door(0.3), Door(0.7)], data);
    }

    private static LandsidePlan Plan() { var (s, d, r) = Fixture(); return LandsidePlan.Of(s, s.Terminals[0], d, r); }

    [Fact]
    public void Every_place_has_a_walk_to_a_door_round_what_is_solid()
    {
        var (site, doors, data) = Fixture();
        // a building between the car park and the terminal
        var park = SiteGeometry.Centroid(site.Landside.CarParks[0].Area.Outer);
        var mid = (park + doors[0]) * 0.5;
        SitePoint[] house = [mid + new SitePoint(-30, -4), mid + new SitePoint(30, -4), mid + new SitePoint(30, 4), mid + new SitePoint(-30, 4)];
        data.Buildings.Add(house);
        var plan = LandsidePlan.Of(site, site.Terminals[0], doors, data);
        Assert.Empty(plan.Walks.Notes);
        Assert.Equal(plan.Walks.Places.Count, plan.Walks.Walks.Count);
        foreach (var w in plan.Walks.Walks)
        {
            var line = plan.Walks.Whole(w);
            Assert.True(doors.Min(d => d.DistanceTo(line[^1])) < 1.5);
            foreach (var p in LandsideRules.Every(line, 0.5))
            {
                Assert.False(SiteGeometry.InRing(house, p));
                Assert.NotEqual(AccessSurface.Blocked, plan.Ground.At(p));
            }
        }
    }

    [Fact]
    public void A_station_is_walked_to_by_its_entrance()
    {
        var (site, doors, data) = Fixture();
        site.Landside.Stops.Add(new SiteStop { Id = "station", Kind = LandsideStopKind.Station, Name = "Airport", At = doors[0] + new SitePoint(60, -45) });
        site.Landside.Stops.Add(new SiteStop { Id = "entrance", Kind = LandsideStopKind.StationEntrance, At = doors[0] + new SitePoint(-60, -32) });
        var walks = LandsidePlan.Of(site, site.Terminals[0], doors, data).Walks;
        int at = walks.Places.ToList().FindIndex(p => p.Kind == AccessPlaceKind.Station);
        Assert.Equal("entrance", walks.Places[at].Id);
        Assert.Single(walks.Places, p => p.Kind == AccessPlaceKind.Station);
        Assert.True(doors.Min(d => d.DistanceTo(walks.Whole(walks.Of(at)!)[^1])) < 1.5);
        Assert.Contains(walks.Posts, p => p.Fingers.Any(f => f.Place == at));
    }

    [Fact]
    public void A_walk_crosses_the_road_once_and_square()
    {
        var plan = Plan();
        var park = plan.Walks.Places.ToList().FindIndex(p => p.Kind == AccessPlaceKind.CarPark);
        var c = Assert.Single(plan.Walks.Crossings);
        Assert.InRange(c.From.DistanceTo(c.To), 5.5, 9);
        Assert.NotNull(plan.Walks.Of(park));
    }

    /// <summary>Somebody who has never been here: goes where the post's finger points until the next post that names it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_posts_alone_lead_to_the_terminal_and_back(bool there)
    {
        var walks = Plan().Walks;
        for (int place = 0; place < walks.Places.Count; place++)
        {
            var line = walks.Whole(walks.Of(place)!);
            // (a stop at the doors themselves needs no post)
            if (SiteGeometry.Length(line) < 15) continue;
            if (!there) line.Reverse();
            int want = there ? -1 : place;
            var post = walks.Posts.MinBy(p => p.On.DistanceTo(line[0]))!;
            Assert.True(post.On.DistanceTo(line[0]) < 12, $"no post where the way of {walks.Places[place]} starts: {string.Join(" ", line)}; posts {string.Join(" ", walks.Posts.Select(p => p.On))}");
            var seen = new HashSet<AccessPost>();
            while (post.On.DistanceTo(line[^1]) > 12)
            {
                Assert.True(seen.Add(post), $"in a circle at {post.On}");
                var finger = Assert.Single(post.Fingers, f => f.Place == want);
                var next = walks.Posts.Where(p => !seen.Contains(p) && p.On.DistanceTo(post.On) <= AccessWalks.Reach + 12
                    && SiteGeometry.AngleBetween(finger.Heading, post.On.HeadingTo(p.On)) < 25).MinBy(p => p.On.DistanceTo(post.On));
                if (next == null)
                {
                    // the end in sight
                    Assert.True(post.On.DistanceTo(line[^1]) < 45 && SiteGeometry.AngleBetween(finger.Heading, post.On.HeadingTo(line[^1])) < 25, $"lost at {post.On}");
                    break;
                }
                post = next;
            }
        }
    }

    [Fact]
    public void The_kerb_has_its_mapped_stop_a_drop_off_and_taxis_apart_from_each_other_and_the_crossings()
    {
        var plan = Plan();
        Assert.Single(plan.Bays, b => b is { Use: KerbUse.DropOff, Provenance: Provenance.Inferred });
        Assert.Single(plan.Bays, b => b.Use == KerbUse.Taxi);
        Assert.Single(plan.Bays, b => b is { Use: KerbUse.Bus, Provenance: Provenance.Mapped });
        foreach (var a in plan.Bays)
        {
            foreach (var b in plan.Bays) if (a != b) Assert.True(a.Edge.Min(p => b.Edge.Min(q => q.DistanceTo(p))) > 3);
            foreach (var c in plan.Walks.Crossings) Assert.True(SiteGeometry.NearestOnLine(a.Edge, (c.From + c.To) * 0.5).Distance > 3);
            Assert.NotEqual(AccessSurface.Carriageway, plan.Ground.At(a.Post));
        }
    }

    [Fact]
    public void The_same_ground_gives_the_same_plan()
    {
        var (a, b) = (Plan(), Plan());
        Assert.Equal(a.Walks.Walks.SelectMany(w => w.Line), b.Walks.Walks.SelectMany(w => w.Line));
        Assert.Equal(a.Walks.Posts.Select(p => p.At), b.Walks.Posts.Select(p => p.At));
    }

    [Fact]
    public void Staff_and_small_car_parks_are_not_signed_and_numbers_are_the_mapped_ones()
    {
        var site = FixtureAirport.Site(Place);
        var ring = site.Landside.CarParks[0].Area.Outer;
        SiteCarPark Park(string id, string name, int places, bool priv) => new() { Id = id, Name = name, Capacity = places, Private = priv, Area = new SiteArea { Outer = [.. ring] } };
        site.Landside.CarParks.AddRange([Park("staff", "P9", 500, true), Park("tiny", "P8", 10, false), Park("rental", "P51, rental cars", 900, false), Park("plain", "Long stay", 300, false)]);
        var parks = LandsidePlan.PlacesOf(site, site.Terminals[0]).Where(p => p.Kind == AccessPlaceKind.CarPark).ToList();
        Assert.Equal(["P1", "P2", "P51"], parks.Select(p => p.Label).Order(StringComparer.Ordinal));
    }
}
