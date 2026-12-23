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
}
