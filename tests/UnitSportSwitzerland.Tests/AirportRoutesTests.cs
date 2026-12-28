using UnitSport.Airports.Landside;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The road signs to an airport (#2633): from the large roads to the kerb by signs alone.</summary>
public class AirportRoutesTests
{
    private static SitePoint P(double x, double y) => new(x, y);

    /// <summary>
    /// A motorway (Y 0, eastbound and westbound) with an exit up to a main road (X 1000), a junction with a minor street on it, the airport's
    /// road off it to the east at Y 900, a side street straight on where that road bends, and the kerb's one-way loop.
    /// </summary>
    private static (List<AccessRoad> Roads, List<AccessJunction> Junctions, SiteKerb Kerb) Town()
    {
        var roads = new List<AccessRoad>();
        var junctions = new List<AccessJunction>();
        const double r = 8;
        void Road(RoadClass c, float w, int oneWay, params SitePoint[] line) => roads.Add(new AccessRoad(line, c, w, oneWay));
        void Junction(double x, double y) => junctions.Add(new AccessJunction(P(x, y), r, 0));
        // the motorway eastbound: it parts at 600
        Road(RoadClass.Motorway, 11, 1, P(-2000, 0), P(-700, 0), P(0, 0));
        Road(RoadClass.Motorway, 11, 1, P(0, 0), P(600, 0));
        Road(RoadClass.Motorway, 11, 1, P(600, 0), P(3000, 0));
        Road(RoadClass.Ramp, 6, 1, P(600, 0), P(700, -12), P(900, -60), P(1000 - r, -100));
        Junction(1000, -100);
        // the main road
        Road(RoadClass.Major, 8, 0, P(1000, -1500), P(1000, -100 - r));
        Road(RoadClass.Major, 8, 0, P(1000, -100 + r), P(1000, 400 - r));
        Junction(1000, 400);
        Road(RoadClass.Minor, 5, 0, P(1000 + r, 400), P(1400, 400));
        Road(RoadClass.Major, 8, 0, P(1000, 400 + r), P(1000, 900 - r));
        Junction(1000, 900);
        Road(RoadClass.Major, 8, 0, P(1000, 900 + r), P(1000, 3000));
        // the airport's road, in two tiles, then it turns north while a street goes straight on
        Road(RoadClass.Road, 7, 0, P(1000 + r, 900), P(1200, 900));
        Road(RoadClass.Road, 7, 0, P(1200.8, 900), P(1500 - r, 900));
        Junction(1500, 900);
        Road(RoadClass.Road, 6, 0, P(1500 + r, 900), P(1900, 900));
        Road(RoadClass.Road, 7, 0, P(1500, 900 + r), P(1500, 1200 - r));
        Junction(1500, 1200);
        // the loop: in to the east, round by the terminal, back
        Road(RoadClass.Road, 7, 1, P(1500 + r, 1200), P(1700, 1200), P(1700, 1300), P(1500, 1300), P(1500, 1200 + r));
        return (roads, junctions, new SiteKerb { Line = [P(1690, 1300), P(1510, 1300)], Terminal = "t" });
    }

    [Fact]
    public void The_signs_alone_lead_from_every_large_road_to_the_kerb()
    {
        var (roads, junctions, kerb) = Town();
        var routes = new AccessRoutes(roads, junctions, kerb, []);
        Assert.Empty(routes.Notes);
        // off the motorway, and off the main road from either side
        Assert.Contains(routes.Routes, r => r[0].X < 600 && r[0].Y == 0);
        Assert.Contains(routes.Routes, r => r[0].Y > 900);
        for (int i = 0; i < routes.Routes.Count; i++) Assert.Equal(0, routes.DriveBySigns(i));
        Assert.Contains(routes.Signs, s => s is { Motorway: true, On: RoadClass.Motorway, Turn: RouteTurn.HalfRight });
        Assert.Contains(routes.Signs, s => s is { On: RoadClass.Major, Turn: RouteTurn.Right });
        Assert.Contains(routes.Signs, s => s is { On: RoadClass.Major, Turn: RouteTurn.Left });
    }

    /// <summary>The test airport: a one-way loop off the middle of a main road, with no junction paved.</summary>
    [Fact]
    public void A_road_that_ends_on_another_joins_it()
    {
        List<AccessRoad> roads = [new([P(-1200, 0), P(-200, 0)], RoadClass.Major, 8), new([P(-200, 0), P(800, 0)], RoadClass.Major, 8),
            new([P(0, 1), P(0, 240), P(230, 240), P(230, 1)], RoadClass.Road, 6, 1)];
        var routes = new AccessRoutes(roads, [], new SiteKerb { Line = [P(15, 240), P(215, 240)] }, []);
        Assert.Equal(2, routes.Routes.Count);
        for (int i = 0; i < 2; i++) Assert.Equal(0, routes.DriveBySigns(i));
        Assert.Contains(routes.Signs, s => s.Turn == RouteTurn.Left);
        Assert.Contains(routes.Signs, s => s.Turn == RouteTurn.Right);
    }

    /// <summary>The same with its loop open both ways and every road cut wherever a leaf ends, as the game has it: no way in turns back at a cut.</summary>
    [Theory]
    [InlineData(-700)]
    [InlineData(-9)]
    [InlineData(3)]
    [InlineData(120)]
    [InlineData(300)]
    public void Roads_cut_at_the_edges_of_leaves_are_one_road(double at)
    {
        const double leaf = 610;
        var roads = new List<AccessRoad>();
        void Cut(RoadClass c, float w, params SitePoint[] line)
        {
            var piece = new List<SitePoint> { line[0] };
            foreach (var (a, b) in line.Zip(line.Skip(1)))
            {
                var cuts = Enumerable.Range(-10, 21).Select(k => at + k * leaf).Where(x => a.X != b.X && x > Math.Min(a.X, b.X) + 0.5 && x < Math.Max(a.X, b.X) - 0.5).Order().ToList();
                if (b.X < a.X) cuts.Reverse();
                foreach (double x in cuts) { var p = a + (b - a) * ((x - a.X) / (b.X - a.X)); roads.Add(new([.. piece, p], c, w)); piece = [p]; }
                piece.Add(b);
            }
            roads.Add(new(piece, c, w));
        }
        Cut(RoadClass.Major, 8, P(-1200, 0), P(800, 0));
        Cut(RoadClass.Road, 6, P(0, 0), P(0, 240), P(230, 240), P(230, 0));
        var routes = new AccessRoutes(roads, [], new SiteKerb { Line = [P(15, 240), P(215, 240)] }, []);
        Assert.Equal(2, routes.Routes.Count);
        for (int i = 0; i < 2; i++)
        {
            Assert.True(routes.DriveBySigns(i) == 0, $"lost at {routes.LostAt} from {routes.Routes[i][0]}");
            Assert.True(SiteGeometry.Length(routes.Routes[i]) < 2000);
        }
    }

    /// <summary>Past the airport's turning a block lets a driver come round again: that is no way in, and no sign says so.</summary>
    [Fact]
    public void Nobody_is_signed_the_way_round_a_block()
    {
        var (roads, junctions, kerb) = Town();
        // north of the turning: a block to the west of the main road
        roads.RemoveAll(r => r.Class == RoadClass.Major && r.Line[^1].Y == 3000);
        roads.Add(new([P(1000, 908), P(1000, 1392)], RoadClass.Major, 8));
        junctions.Add(new AccessJunction(P(1000, 1400), 8, 0));
        roads.Add(new([P(1000, 1408), P(1000, 3000)], RoadClass.Major, 8));
        roads.Add(new([P(992, 1400), P(600, 1400), P(600, 900), P(992, 900)], RoadClass.Road, 6));
        var routes = new AccessRoutes(roads, junctions, kerb, []);
        Assert.NotEmpty(routes.Routes);
        Assert.DoesNotContain(routes.Routes, r => r.Any(p => p is { X: 600, Y: > 0 }));
        for (int i = 0; i < routes.Routes.Count; i++) Assert.Equal(0, routes.DriveBySigns(i));
    }

    [Fact]
    public void Without_its_signs_the_way_is_lost()
    {
        var (roads, junctions, kerb) = Town();
        var routes = new AccessRoutes(roads, junctions, kerb, []);
        routes.Signs.Clear();
        Assert.All(Enumerable.Range(0, routes.Routes.Count), i => Assert.NotEqual(0, routes.DriveBySigns(i)));
    }

    [Fact]
    public void Signs_stand_right_of_the_road_on_none_and_clear_of_others()
    {
        var (roads, junctions, kerb) = Town();
        var other = new AccessRoutes(roads, junctions, kerb, []).Signs[0].At;
        var routes = new AccessRoutes(roads, junctions, kerb, [other]);
        foreach (var s in routes.Signs)
        {
            Assert.True(SiteGeometry.Cross(SitePoint.Dir(s.Drives), s.At - s.OnRoad) < 0, "right of the way driven");
            Assert.All(roads, r => Assert.True(SiteGeometry.NearestOnLine(r.Line, s.At).Distance > r.Width / 2 + 0.5));
            Assert.True(s.At.DistanceTo(other) >= 9);
        }
    }

    /// <summary>A car swings wide out of a tight turn: the post of a sign right behind one was driven into at Geneva.</summary>
    [Fact]
    public void No_sign_stands_right_behind_a_tight_turn()
    {
        // north, round a corner to the east for 22 m to where the kerb's street leaves north
        List<AccessRoad> roads = [new([P(0, -1200), P(0, 0)], RoadClass.Major, 8), new([P(0, 0), P(22, 0)], RoadClass.Minor, 3), new([P(22, 0), P(400, 0)], RoadClass.Minor, 3),
            new([P(22, 0), P(22, 200)], RoadClass.Road, 6, 1)];
        var routes = new AccessRoutes(roads, [], new SiteKerb { Line = [P(22, 60), P(22, 180)] }, []);
        Assert.NotEmpty(routes.Signs);
        Assert.DoesNotContain(routes.Signs, s => s.OnRoad.Y == 0 && s.OnRoad.X < AccessRoutes.SwingOut);
        for (int i = 0; i < routes.Routes.Count; i++) Assert.Equal(0, routes.DriveBySigns(i));
        // nor where the road itself bends so
        roads = [new([P(0, -1200), P(0, 0), P(34, 0)], RoadClass.Major, 8), new([P(34, 0), P(400, 0)], RoadClass.Minor, 3), new([P(34, 0), P(34, 200)], RoadClass.Road, 6, 1)];
        routes = new AccessRoutes(roads, [], new SiteKerb { Line = [P(34, 60), P(34, 180)] }, []);
        Assert.NotEmpty(routes.Signs);
        Assert.DoesNotContain(routes.Signs, s => s.OnRoad.Y == 0 && s.OnRoad.X < AccessRoutes.SwingOut);
    }

    [Fact]
    public void One_way_streets_and_closed_roads_are_not_signed_the_wrong_way()
    {
        var (roads, junctions, kerb) = Town();
        for (int i = 0; i < roads.Count; i++)
            if (roads[i].Line[0].Y == 900 && roads[i].Class == RoadClass.Road && roads[i].Line[0].X < 1100) roads[i] = roads[i] with { Restricted = true };
        var routes = new AccessRoutes(roads, junctions, kerb, []);
        Assert.Empty(routes.Routes);
        Assert.Empty(routes.Signs);
        Assert.NotEmpty(routes.Notes);
    }

    /// <summary>Two junctions eight metres apart (Geneva's forecourt, #2937): no sign fits between them, one before both says the way out.</summary>
    [Fact]
    public void Junctions_close_together_are_signed_as_one()
    {
        List<AccessRoad> roads = [new([P(0, -1500), P(0, -6)], RoadClass.Major, 8), new([P(-6, 0), P(-600, 0)], RoadClass.Road, 6), new([P(6, 0), P(14, 0)], RoadClass.Road, 6),
            new([P(26, 0), P(600, 0)], RoadClass.Road, 6), new([P(20, 6), P(20, 300)], RoadClass.Road, 6)];
        var routes = new AccessRoutes(roads, [new(P(0, 0), 6, 0), new(P(20, 0), 6, 0)], new SiteKerb { Line = [P(20, 150), P(20, 290)] }, []);
        Assert.Single(routes.Routes);
        Assert.Empty(routes.Notes);
        var sign = Assert.Single(routes.Signs, s => s.Through);
        Assert.Equal(RoadClass.Major, sign.On);
        Assert.Equal(0, routes.DriveBySigns(0));
    }

    /// <summary>A junction's paving is long and thin where roads meet at an angle: the round about it holds ends that are not its own.</summary>
    [Fact]
    public void A_road_belongs_to_the_junction_whose_paving_it_ends_at()
    {
        SitePoint[][] Box(double x0, double y0, double x1, double y1) => [[P(x0, y0), P(x1, y0), P(x1, y1)], [P(x0, y0), P(x1, y1), P(x0, y1)]];
        var wide = new AccessJunction(P(0, 0), 15, 0, Box(-15, -3, 15, 3));
        var small = new AccessJunction(P(0, 10), 5, 0, Box(-3, 6, 3, 14));
        Assert.Equal(0, wide.From(P(14, 0)));
        Assert.Equal(7, wide.From(P(0, 10)), 3);
        Assert.True(small.Misfit(P(0, 6)) < wide.Misfit(P(0, 6)));
        // the airport's road ends at the small one, inside the round of the wide one
        List<AccessRoad> roads = [new([P(-800, 0), P(-15, 0)], RoadClass.Major, 6), new([P(15, 0), P(800, 0)], RoadClass.Major, 6),
            new([P(-800, 10), P(-3, 10)], RoadClass.Major, 6), new([P(0, 14), P(0, 400)], RoadClass.Road, 6)];
        var routes = new AccessRoutes(roads, [wide, small], new SiteKerb { Line = [P(0, 200), P(0, 390)] }, []);
        Assert.All(routes.Routes, r => Assert.Equal(10, r[0].Y));
        Assert.Single(routes.Routes);
    }

    /// <summary>A kerb is drawn as somebody drew it: a one-way street under it is driven its own way.</summary>
    [Fact]
    public void A_kerb_drawn_against_its_one_way_street_is_reached_all_the_same()
    {
        var (roads, junctions, kerb) = Town();
        kerb.Line.Reverse();
        var routes = new AccessRoutes(roads, junctions, kerb, []);
        Assert.NotEmpty(routes.Routes);
        for (int i = 0; i < routes.Routes.Count; i++) Assert.Equal(0, routes.DriveBySigns(i));
        var terminal = new SiteTerminal { Outline = new SiteArea { Outer = [P(1520, 1310), P(1680, 1310), P(1680, 1350), P(1520, 1350)] } };
        var bays = KerbPlan.Of(kerb, terminal, [P(1600, 1308)], [], roads, []);
        Assert.NotEmpty(bays);
        // (that street is driven to the west there)
        Assert.All(bays, b => Assert.True(SiteGeometry.AngleBetween(b.Drives, P(1700, 1300).HeadingTo(P(1500, 1300))) < 5));
    }

    private static RouteGoal Park(string label, params SitePoint[] ring) => new(RouteGoalKind.CarPark, label, "") { Area = ring };
    private static SitePoint[] Box(double x0, double y0, double x1, double y1) => [P(x0, y0), P(x1, y0), P(x1, y1), P(x0, y1)];

    /// <summary>A car park on the side street, one off the kerb's loop, both signed only from where their way leaves the airport's (#2999).</summary>
    [Fact]
    public void Signs_lead_to_a_car_park_from_where_its_way_leaves_the_kerbs()
    {
        var (roads, junctions, kerb) = Town();
        RouteGoal straight = Park("P1", Box(1800, 880, 1880, 960)), inside = Park("P2", Box(1560, 1215, 1660, 1285));
        var plain = new AccessRoutes(roads, junctions, kerb, []);
        var routes = new AccessRoutes(roads, junctions, kerb, [], [straight, inside]);
        Assert.Equal(plain.Routes.Count, routes.Partings.Count(p => p.Goal == 1));
        Assert.Equal(plain.Routes.Count, routes.Partings.Count(p => p.Goal == 2));
        for (int g = 0; g <= 2; g++)
            for (int i = 0; i < routes.Routes.Count; i++) Assert.True(routes.DriveBySigns(i, g) == 0, $"{routes.Goals[g]} from {routes.Routes[i][0]}: lost at {routes.LostAt}");
        // the airport's own are as they were, none of the car park's is on a large road or before the parting
        Assert.Equal(plain.Signs.Select(s => s.At), routes.Signs.Where(s => s.For.Contains(routes.Goals[0])).Select(s => s.At));
        var parks = routes.Signs.Where(s => s.For.Contains(straight)).ToList();
        Assert.NotEmpty(parks);
        Assert.All(parks, s => Assert.True(s.OnRoad.X > 1100, $"{s.OnRoad}"));
        // without them the driver goes on to the airport
        foreach (var s in parks) routes.Signs.Remove(s);
        Assert.NotEqual(0, routes.DriveBySigns(0, 1));
    }

    [Fact]
    public void A_car_park_behind_its_own_closed_lane_is_signed_to_that_lanes_mouth()
    {
        var (roads, junctions, kerb) = Town();
        // off the side street to the south; the car park's box touches no public road
        roads[roads.FindIndex(r => r.Line[^1] == P(1900, 900))] = new([P(1508, 900), P(1692, 900)], RoadClass.Road, 6);
        roads.Add(new([P(1708, 900), P(1900, 900)], RoadClass.Road, 6));
        junctions.Add(new(P(1700, 900), 8, 0));
        roads.Add(new([P(1700, 892), P(1700, 700)], RoadClass.Lane, 4, 0, 0, Restricted: true));
        var park = Park("P1", Box(1660, 600, 1740, 705));
        var routes = new AccessRoutes(roads, junctions, kerb, [], [park]);
        Assert.True(routes.Routes.Count == routes.Partings.Count, string.Join(" | ", routes.Notes));
        var last = routes.Signs.Where(s => s.For.Contains(park)).MinBy(s => s.OnRoad.DistanceTo(P(1700, 900)))!;
        Assert.True(last.OnRoad.DistanceTo(P(1700, 900)) < 60);
        Assert.Equal(RouteTurn.Right, last.Turn);
    }

    [Fact]
    public void Car_parks_the_same_way_share_a_board_and_boards_a_post()
    {
        var (roads, junctions, kerb) = Town();
        RouteGoal a = Park("P1", Box(1800, 880, 1880, 960)), b = Park("P2", Box(1700, 905, 1780, 960));
        var routes = new AccessRoutes(roads, junctions, kerb, [], [a, b]);
        Assert.Contains(routes.Signs, s => s.For.Contains(a) && s.For.Contains(b));
        foreach (var post in routes.Signs.GroupBy(s => s.At))
            Assert.Equal(Enumerable.Range(0, post.Count()), post.Select(s => s.Over).Order());
        // a car park no road leads to gets none
        var far = Park("P9", Box(5000, 5000, 5100, 5100));
        routes = new AccessRoutes(roads, junctions, kerb, [], [far]);
        Assert.Empty(routes.Partings);
        Assert.DoesNotContain(routes.Signs, s => s.For.Contains(far));
        Assert.NotEmpty(routes.Notes);
    }

    [Fact]
    public void Another_terminal_with_a_kerb_of_its_own_is_signed_by_its_name()
    {
        var (roads, junctions, kerb) = Town();
        var site = new AirportSite { Origin = new GeoPoint(46, 6, 400) };
        SiteTerminal Hall(string id, string name) => new() { Id = id, Name = name, Outline = new SiteArea { Outer = [.. Box(0, 0, 10, 10)] } };
        site.Terminals.AddRange([Hall("t", "Main"), Hall("east", "East Wing"), Hall("dock", "Dock")]);
        site.Landside.Kerbs.AddRange([kerb, new SiteKerb { Line = [P(1800, 900), P(1890, 900)], Terminal = "east" }]);
        var east = Assert.Single(RouteGoal.Of(site, kerb));
        Assert.Equal("East Wing", east.Words);
        var routes = new AccessRoutes(roads, junctions, kerb, [], [east]);
        Assert.Equal(routes.Routes.Count, routes.Partings.Count);
        for (int i = 0; i < routes.Routes.Count; i++) Assert.Equal(0, routes.DriveBySigns(i, 1));
    }

    /// <summary>The kerb and its road are two surveys': the road that runs along it is its own, up to 25 m beside it, and no stub across it (#3096).</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(20)]
    public void A_kerb_belongs_to_the_road_that_runs_along_it(double beside)
    {
        var (roads, junctions, kerb) = Town();
        kerb = new SiteKerb { Line = [.. kerb.Line.Select(p => p - P(0, beside))], Terminal = kerb.Terminal };
        // a link across the kerb that no road joins, as the survey has them between two decks
        roads.Add(new AccessRoad([P(1602, 1298 - beside), P(1602, 1302 - beside)], RoadClass.Minor, 4));
        var routes = new AccessRoutes(roads, junctions, kerb, []);
        Assert.NotEmpty(routes.Routes);
        for (int i = 0; i < routes.Routes.Count; i++) Assert.Equal(0, routes.DriveBySigns(i));
        // (along the kerb's own street, never up the link)
        Assert.All(routes.Routes, r => Assert.DoesNotContain(r, p => Math.Abs(p.X - 1602) < 1 && Math.Abs(p.Y - 1300) > 0.5));
    }

    [Fact]
    public void A_kerb_far_from_every_road_has_no_way_in()
    {
        var (roads, junctions, kerb) = Town();
        var routes = new AccessRoutes(roads, junctions, new SiteKerb { Line = [.. kerb.Line.Select(p => p + P(0, 40))] }, []);
        Assert.Empty(routes.Routes);
    }

    /// <summary>What lies in a car park and joins no road, and what only passes over it into a tunnel, does not hide the road that ends at it (#3096).</summary>
    [Fact]
    public void A_car_park_is_signed_to_the_road_that_ends_at_it()
    {
        var (roads, junctions, kerb) = Town();
        var park = Park("P1", Box(1910, 860, 1990, 940));
        roads.Add(new AccessRoad([P(1930, 880), P(1960, 880)], RoadClass.Minor, 4));
        roads.Add(new AccessRoad([P(1500, 700), P(1950, 700), P(1950, 865)], RoadClass.Minor, 4, 1, 1, Bridge: true));
        roads.Add(new AccessRoad([P(1950, 865), P(1950, 1100)], RoadClass.Minor, 4, 1, -1, Tunnel: true));
        var routes = new AccessRoutes(roads, junctions, kerb, [], [park]);
        Assert.Equal(routes.Routes.Count, routes.Partings.Count + routes.Past.Count);
        Assert.NotEmpty(routes.Partings);
        Assert.All(routes.Partings, p => Assert.True(p.Line[^1].DistanceTo(P(1900, 900)) < 1));
        foreach (var p in routes.Partings) Assert.Equal(0, routes.DriveBySigns(p.Route, 1));
    }

    /// <summary>A street on the ground through a building is no way in; over or under it, or along its wall, it is.</summary>
    [Fact]
    public void A_street_through_a_terminals_walls_is_closed()
    {
        SiteTerminal[] halls = [new() { Id = "t", Outline = new SiteArea { Outer = [.. Box(0, 0, 100, 60)] } }];
        var through = new AccessRoad([P(50, -40), P(50, 100)], RoadClass.Minor, 4);
        Assert.True(AccessRoutes.Walled(through, halls));
        Assert.False(AccessRoutes.Walled(through with { Layer = 1, Bridge = true }, halls));
        Assert.False(AccessRoutes.Walled(through with { Tunnel = true }, halls));
        Assert.False(AccessRoutes.Walled(new([P(-20, -1), P(120, -1)], RoadClass.Minor, 4), halls));
    }
}
