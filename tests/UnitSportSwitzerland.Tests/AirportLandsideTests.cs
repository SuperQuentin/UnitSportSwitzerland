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

    /// <summary>A fence between the car park and the doors is walked round; a kerb is stepped over, a bridge's rail walked under (#2937).</summary>
    [Fact]
    public void A_walk_goes_round_whatever_collides_at_the_height_of_a_body()
    {
        static Godot.Vector3[] Wall(float x, float low, float high) => [new(x, low, 0), new(x, high, 0), new(x, high, 10), new(x, low, 0), new(x, high, 10), new(x, low, 10)];
        // (two triangles make one line, its own two ends or its diagonal's: the same from above)
        Assert.Single(SolidGround.Lines([.. Wall(0, 100, 101.2f), .. Wall(5, 100, 100.15f), .. Wall(9, 104, 105)], _ => 100));
        Assert.Single(SolidGround.Lines([.. Wall(0, 99.7f, 100.3f)], _ => 100));   // a sidewalk's side over lower ground
        // a sheet a body bumps into the edges of, all but the one where the next goes on; none low enough to step up, none over its head
        static Godot.Vector3[] Sheet(float x, float up) => [new(x, up, 0), new(x + 1, up, 0), new(x + 1, up, 1), new(x, up, 0), new(x + 1, up, 1), new(x, up, 1)];
        Assert.Equal(4, SolidGround.Lines(Sheet(0, 100.3f), _ => 100).Count);
        Assert.Equal(6, SolidGround.Lines([.. Sheet(0, 100.3f), .. Sheet(1.05f, 100.35f)], _ => 100).Count);
        Assert.Empty(SolidGround.Lines([.. Sheet(0, 100.15f), .. Sheet(3, 104)], _ => 100));

        var (site, doors, data) = Fixture();
        var park = SiteGeometry.Centroid(site.Landside.CarParks[0].Area.Outer);
        var mid = (park + doors[0]) * 0.5;
        var (a, b) = (mid + new SitePoint(-30, 0), mid + new SitePoint(30, 0));
        // half of it a fence, half of it a steep bank with a gap past its end
        data.Solids.Add((a, mid));
        for (int x = 0; x <= 30; x++) data.Steep.Add(mid + new SitePoint(x, 0));
        var plan = LandsidePlan.Of(site, site.Terminals[0], doors, data);
        Assert.Empty(plan.Walks.Notes);
        foreach (var w in plan.Walks.Walks)
            foreach (var p in LandsideRules.Every(plan.Walks.Whole(w), 0.5))
                Assert.True(SiteGeometry.NearestOnLine(new List<SitePoint> { a, b }, p).Distance > 0.1);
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

    /// <summary>
    /// The marked way through a car park keeps to its aisles and leads through a row from a bay's one end to the other (#3076), however the
    /// car park lies; no post stands in a bay, and the cars beside the way stay.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(17)]
    [InlineData(45)]
    [InlineData(90)]
    public void A_walk_keeps_off_the_bays_of_its_car_park(double turn)
    {
        var (site, doors, data) = Fixture();
        var ring = site.Landside.CarParks[0].Area.Outer;
        var middle = SiteGeometry.Centroid(ring);
        SitePoint Turned(SitePoint p) => middle + SitePoint.Dir(middle.HeadingTo(p) + turn) * p.DistanceTo(middle) * 0.8;
        for (int i = 0; i < ring.Count; i++) ring[i] = Turned(ring[i]);
        var lot = ParkingPlanner.Plan(ring.ConvertAll(p => (p.X, p.Y)), [], new Level());
        Assert.True(lot.Bays.Count > 100);
        foreach (var b in lot.Bays)
        {
            var nose = new SitePoint(Math.Cos(b.HeadingRad), Math.Sin(b.HeadingRad)) * (ParkingBay.StandardDepth / 2);
            data.CarBays.Add(new AccessBay(new SitePoint(b.E, b.N) - nose, new SitePoint(b.E, b.N) + nose, ParkingBay.StandardWidth / 2, (b.Flags & ParkingBayFlags.Disabled) == 0));
        }
        foreach (var a in lot.Areas)
            if (a.Kind == ParkingPlanner.AreaKind.Island) data.Patches.Add(([.. Enumerable.Range(0, 4).Select(k => new SitePoint(a.Ring[k * 2], a.Ring[k * 2 + 1]))], AccessSurface.Blocked));
        var plan = LandsidePlan.Of(site, site.Terminals[0], doors, data);
        Assert.Empty(plan.Walks.Notes);
        var (over, askew) = plan.Walks.OverBays(data.CarBays);
        Assert.True(askew < 3, $"{over:F1} m in bays, {askew:F1} m of them askew");
        var park = plan.Walks.Of(plan.Walks.Places.ToList().FindIndex(p => p.Kind == AccessPlaceKind.CarPark))!;
        Assert.False(plan.Ground.InBay(plan.Ground.Cell(park.Line[0])));
        Assert.All(plan.Walks.Posts, p => Assert.False(plan.Ground.InBay(plan.Ground.Cell(p.At)), $"a post in a bay at {p.At}"));
        // nothing stands in the bays led through; few others are left empty for it
        var clear = new ClearGround(site.Terminals[0].Outline.Outer, plan.Walks.Walks.SelectMany(w => w.OnGround()).ToList());
        int gone = data.CarBays.Count(b => clear.Blocks(b.Tail + (b.Nose - b.Tail) * 0.04, b.Tail + (b.Nose - b.Tail) * 0.96, 0.9, yard: false));
        Assert.True(gone >= over / 5 - 1 && gone <= over / 5 + 6, $"{gone} bays left empty for {over:F0} m through them");
    }

    private sealed class Level : IParkingGround
    {
        public double Ground(double e, double n) => 0;
        public bool Occupied(double e, double n) => false;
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

    /// <summary>The terminal's signs end at any of its street doors: there the first post takes over, for every kind of place.</summary>
    [Fact]
    public void From_every_street_door_the_posts_lead_to_the_marked_ways()
    {
        var (site, near, data) = Fixture();
        var along = (near[1] - near[0]) * (1 / near[0].DistanceTo(near[1]));
        SitePoint[] doors = [near[0] - along * 45, near[0], near[0] + along * 45, near[0] + along * 125];
        var walks = LandsidePlan.Of(site, site.Terminals[0], doors, data).Walks;
        Assert.Empty(walks.Notes);
        var kinds = walks.Walks.Where(w => SiteGeometry.Length(walks.Whole(w)) > 30).Select(w => walks.Places[w.Place].Kind).Distinct().ToList();
        Assert.NotEmpty(kinds);
        foreach (var door in doors)
            foreach (var kind in kinds)
            {
                // from post to post by the fingers for the nearest place of that kind
                AccessPost? post = null;
                var at = door;
                int? want = null;
                var trail = new List<SitePoint>();
                double sight = 12, heading = double.NaN;
                for (int steps = 0; ; steps++)
                {
                    Assert.True(steps < 40, $"in a circle from {door} to {kind} {want} at {(want is { } o ? walks.Of(o)!.Line[0] : default)}: {string.Join(" ", trail.TakeLast(6))}");
                    var next = walks.Posts.Where(p => p != post && p.On.DistanceTo(at) < sight && (double.IsNaN(heading) || SiteGeometry.AngleBetween(heading, at.HeadingTo(p.On)) < 25)
                        && p.Fingers.Any(f => f.Place >= 0 && (want == null ? walks.Places[f.Place].Kind == kind : f.Place == want))).MinBy(p => p.On.DistanceTo(at));
                    // the end, or the place itself before the next post
                    if (next == null || want is { } w && walks.Of(w)!.Line[0] is var there && at.DistanceTo(there) <= at.DistanceTo(next.On) && SiteGeometry.AngleBetween(heading, at.HeadingTo(there)) < 25) break;
                    trail.Add(next.On);
                    var finger = next.Fingers.Where(f => f.Place >= 0 && (want == null ? walks.Places[f.Place].Kind == kind : f.Place == want)).MinBy(f => f.Minutes)!;
                    (post, at, want, heading, sight) = (next, next.On, finger.Place, finger.Heading, AccessWalks.Reach + 12);
                }
                Assert.True(want != null, $"no post at the door at {door} names a {kind}");
                var start = walks.Of(want.Value)!.Line[0];
                // (the place itself is as far as a next post would be at most, and where the finger points)
                Assert.True(at.DistanceTo(start) < 12 || at.DistanceTo(start) <= AccessWalks.Reach && SiteGeometry.AngleBetween(heading, at.HeadingTo(start)) < 25, $"from {door} to {kind} {want}: lost at {at}, it is at {start}");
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

    /// <summary>A shuttle's stop behind the fence is by a road like any other, but one that joins no public street (#3134).</summary>
    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(1, 0, true)]
    [InlineData(1, -1, false)]
    public void A_stop_whose_street_never_reaches_the_kerb_is_no_way_in(int joined, int layer, bool kept)
    {
        var (site, doors, data) = Fixture();
        var kerb = site.Landside.Kerbs[0].Line;
        var (mid, _) = AccessWalks.Along(kerb, SiteGeometry.Length(kerb) / 2);
        var away = (mid - doors[0]) * (1 / mid.DistanceTo(doors[0]));
        var stop = mid + away * 300;
        // (across the end of it; joined by a road from the kerb's middle, or by a tunnel that runs under the front and meets nothing there)
        var side = new SitePoint(-away.Y, away.X);
        data.Roads.Add(new AccessRoad([stop - side * 30, stop + side * 30], RoadClass.Major, 8));
        if (joined == 1) data.Roads.Add(new AccessRoad([mid + away * (layer * 40), stop], RoadClass.Road, 6, Layer: layer, Tunnel: layer < 0));
        site.Landside.Stops.Add(new SiteStop { Id = "shuttle", Kind = LandsideStopKind.Station, Name = "Shuttle", At = stop + away * 60 });

        Assert.Equal(kept, new StreetReach(site, data.Roads).Leads(AccessPlaceKind.Station, stop + away * 60));
        Assert.False(new StreetReach(site, data.Roads).Leads(AccessPlaceKind.Bus, stop + away * 60));
        Assert.Contains(LandsidePlan.PlacesOf(site, site.Terminals[0]), p => p.Id == "shuttle");
        var plan = LandsidePlan.Of(site, site.Terminals[0], doors, data);
        Assert.Equal(kept, plan.Walks.Places.Any(p => p.Id == "shuttle"));
        // (the others keep the ground their ways go round by)
        var open = LandsidePlan.Of(site, site.Terminals[0], doors, new LandsideData());
        Assert.Equal((open.Ground.W, open.Ground.H), (plan.Ground.W, plan.Ground.H));
        if (!kept) Assert.DoesNotContain(plan.Walks.Notes, n => n.Contains("shuttle"));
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

    [Fact]
    public void Where_car_parks_have_numbers_only_those_meant_for_passengers_are_signed()
    {
        var site = FixtureAirport.Site(Place);
        var ring = site.Landside.CarParks[0].Area.Outer;
        SiteCarPark Park(string id, string name) => new() { Id = id, Name = name, Capacity = 300, Area = new SiteArea { Outer = [.. ring] } };
        site.Landside.CarParks.Clear();
        site.Landside.CarParks.AddRange([Park("a", "P1"), Park("b", "P20"), Park("c", "P45 (privé)"), Park("d", "P51"), Park("e", ""), Park("f", "Long stay")]);
        var parks = LandsidePlan.PlacesOf(site, site.Terminals[0]).Where(p => p.Kind == AccessPlaceKind.CarPark).ToList();
        Assert.Equal(["a", "b", "d", "f"], parks.Select(p => p.Id).Order(StringComparer.Ordinal));
        // an unnumbered one takes no number another has
        Assert.Equal(4, parks.Select(p => p.Label).Distinct().Count());
        Assert.DoesNotContain("P45", parks.Select(p => p.Label));
    }

    [Fact]
    public void Nothing_is_parked_on_a_marked_way_nor_a_yards_lorry_before_the_terminal()
    {
        List<SitePoint> terminal = [new(0, 0), new(100, 0), new(100, 40), new(0, 40)];
        var ground = new ClearGround(terminal, [[new(50, 0), new(50, -200)]]);
        // a lorry before the doors, one further off, one whose trailer alone reaches over the way
        Assert.True(ground.Blocks(new(20, -20), new(20, -10), 1.3, yard: true));
        Assert.False(ground.Blocks(new(20, -60), new(20, -45), 1.3, yard: true));
        Assert.True(ground.Blocks(new(52, -60), new(70, -60), 1.3, yard: true));
        // a car in its bay beside the way and at the terminal stays, one across the way goes
        Assert.False(ground.Blocks(new(53, -12), new(57, -12), 0.9, yard: false));
        Assert.True(ground.Blocks(new(48, -12), new(52, -12), 0.9, yard: false));
    }

    /// <summary>A motorway nobody crosses on foot along Y 0, a car park south of it, the door north of it, and a bridge at X 40 (#2999).</summary>
    private static AccessWalks Over(params AccessDeck[] decks)
    {
        var ground = new AccessGround(new(-60, -100), new(160, 100));
        ground.Lay([new AccessRoad([new(-300, 0), new(300, 0)], RoadClass.Motorway, 20)]);
        ground.Lay(decks);
        return new AccessWalks(ground, [new(0, 60)], [new("park", AccessPlaceKind.CarPark, "P1", new(0, -60), Provenance.Mapped)]);
    }

    [Fact]
    public void A_walk_goes_over_a_footbridge_and_joins_the_ground_only_at_its_ends()
    {
        Assert.Single(Over().Notes);
        // drawn in two pieces, as leaves cut it
        var walks = Over(new AccessDeck([new(40, -30), new(40, 0)], [0, 6], 0.1, 6), new AccessDeck([new(40, 0), new(40, 30)], [6, 0.2], 6, 0.2));
        Assert.Empty(walks.Notes);
        var walk = Assert.Single(walks.Walks);
        Assert.Contains(walk.Over, d => d >= 0);
        for (int i = 1; i < walk.Line.Count; i++)
            if (walk.Over[i] >= 0) Assert.All([walk.Line[i - 1], walk.Line[i]], p => Assert.True(Math.Abs(p.X - 40) < 3 && Math.Abs(p.Y) < 34, $"{p}"));
        // what is painted and kept free lies on the ground
        foreach (var part in walk.OnGround())
            Assert.All(LandsideRules.Every(part, 0.5), p => Assert.True(Math.Abs(p.Y) > 10));
        Assert.Empty(walks.Crossings);
        // nobody goes wrong on a bridge: its posts stand at its ends, on the ground
        Assert.All(walks.Posts, p => Assert.True(Math.Abs(p.At.Y) > 25 || Math.Abs(p.At.X - 40) > 30, $"{p.At}"));
        Assert.Contains(walks.Posts, p => p.On.DistanceTo(new(40, -30)) < 4);
        Assert.Contains(walks.Posts, p => p.On.DistanceTo(new(40, 30)) < 4);
    }

    [Fact]
    public void Nobody_is_led_off_a_bridge_that_ends_in_the_air()
    {
        Assert.Single(Over(new AccessDeck([new(40, -30), new(40, 30)], [0, 7], 0.1, 6.9)).Notes);
        // nor from one bridge to another high over it
        Assert.Single(Over(new AccessDeck([new(40, -30), new(40, 0)], [0, 7], 0.1, 7), new AccessDeck([new(40, 0), new(40, 30)], [0, 0], 0, 0)).Notes);
    }

    [Fact]
    public void A_lane_cars_use_too_is_taken_only_where_there_is_no_footbridge_near()
    {
        var lane = new AccessDeck([new(20, -30), new(20, 30)], [0, 0], 0, 0, Shared: true);
        var path = new AccessDeck([new(60, -30), new(60, 30)], [0, 0], 0, 0);
        Assert.Contains(0, Over(lane).Walks[0].Over);
        Assert.DoesNotContain(0, Over(lane, path).Walks[0].Over);
        Assert.Contains(1, Over(lane, path).Walks[0].Over);
    }

    [Fact]
    public void A_parking_house_is_left_at_its_wall()
    {
        var ground = new AccessGround(new(-100, -100), new(100, 100));
        SitePoint[] house = [new(-50, -60), new(50, -60), new(50, 40), new(-50, 40)];
        ground.Fill(house, AccessSurface.Blocked);
        AccessPlace Park(bool edge) => new("park", AccessPlaceKind.CarPark, "P1", new(0, -10), Provenance.Mapped) { Edge = edge ? house : null };
        Assert.Single(new AccessWalks(ground, [new(0, 60)], [Park(false)]).Notes);
        var walks = new AccessWalks(ground, [new(0, 60)], [Park(true)]);
        Assert.Empty(walks.Notes);
        Assert.True(SiteGeometry.Length(walks.Whole(walks.Walks[0])) < 25);
    }

    [Fact]
    public void A_car_park_has_one_number_whatever_sign_names_it()
    {
        var site = FixtureAirport.Site(Place);
        var ring = site.Landside.CarParks[0].Area.Outer;
        SiteCarPark Park(string id, string reference, string name, int places) => new() { Id = id, Ref = reference, Name = name, Capacity = places, Area = new SiteArea { Outer = [.. ring] } };
        site.Landside.CarParks.Clear();
        site.Landside.CarParks.AddRange([Park("house", "PA", "Parking 1", 2000), Park("field", "P1", "", 200), Park("wings", "", "Parking des Ailes", 90)]);
        var parks = LandsidePlan.CarParksOf(site);
        // the larger of two that claim a number has it
        Assert.Equal("P1", parks.Single(p => p.Park.Id == "house").Label);
        Assert.Equal(3, parks.Select(p => p.Label).Distinct().Count());
        Assert.Equal(parks.Select(p => p.Label).Order(), LandsidePlan.PlacesOf(site, site.Terminals[0]).Where(p => p.Kind == AccessPlaceKind.CarPark).Select(p => p.Label).Order());
        string Words(string id) { var p = parks.Single(p => p.Park.Id == id); return new RouteGoal(RouteGoalKind.CarPark, p.Label, p.Park.Name).Words; }
        Assert.Equal("1", Words("house"));
        Assert.EndsWith("Parking des Ailes", Words("wings"));
    }
}
