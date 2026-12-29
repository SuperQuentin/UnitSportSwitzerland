using Godot;
using UnitSport.Airports.Landside;
using UnitSport.Airports.Terminal;
using UnitSport.Core;
using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSport.Tests;

/// <summary>Where the signs outside the three shipped airports lead (#3322): to places one can use.</summary>
public class AirportWaysOutsideTests
{
    /// <summary>The street side of every terminal with a check-in, over its region's roads (no houses, trees or walls: those are not in the fixture).</summary>
    private static List<(SiteTerminal Terminal, LandsidePlan Plan)> Streets(string icao)
    {
        var (site, terminals) = PlannedTerminals.Airport(icao);
        var data = new LandsideData();
        data.Roads.AddRange(AirportRealSignsTests.Roads(icao).Near.Roads);
        var arrivals = TerminalPlace.Arrivals(site);
        return [.. terminals.Where(t => arrivals.Contains(t.Place.Terminal) && t.Plan != null).Select(t => (t.Place.Terminal, LandsidePlan.Of(site, t.Place.Terminal,
            Doors(t.Place, t.Plan!), data)))];
    }

    /// <summary>As <c>LandsideStore.DoorsOf</c>: a step outside each street door of the lowest storey that has one.</summary>
    private static List<SitePoint> Doors(TerminalPlace place, TerminalPlan plan)
    {
        var doors = plan.Doors.Where(d => d.Kind == DoorKind.Entrance).ToList();
        return [.. doors.Where(d => d.Level == doors.Min(o => o.Level)).Select(d =>
        {
            var f = TerminalPlace.Stand(plan) * new Vector3(d.At.X + d.Out.X * 1.6f, 0, d.At.Y + d.Out.Y * 1.6f);
            var g = GlobalPos.FromEcef(place.Frame.ToEcef(f.X, 0, f.Z)).Geodetic;
            return place.Site.FromGeo(g.LatDeg, g.LonDeg);
        })];
    }

    [Theory]
    [InlineData("LSZH")]
    [InlineData("LSGG")]
    [InlineData("CYXU")]
    public void Every_car_park_that_is_signed_can_be_parked_in_and_walked_from(string icao)
    {
        var site = PlannedTerminals.Airport(icao).Site;
        var parks = LandsidePlan.CarParksOf(site);
        Assert.NotEmpty(parks);
        Assert.All(parks, p => Assert.True(p.Park is { Levels: 1, Layer: 0, Underground: false, Private: false }, p.Label));
        var main = site.Landside.Kerbs.First(k => k.Line.Count > 1);
        Assert.Equal(parks.Select(p => p.Label), RouteGoal.Of(site, main).Where(g => g.Kind == RouteGoalKind.CarPark).Select(g => g.Label));
        var streets = Streets(icao);
        foreach (var (park, terminal, label) in parks)
        {
            var walks = streets.Single(s => s.Terminal == terminal).Plan.Walks;
            int at = walks.Places.ToList().FindIndex(p => p.Id == park.Id);
            Assert.True(at >= 0 && walks.Of(at) != null, $"{icao} {label}: no way on foot to {terminal.Name}");
            double length = SiteGeometry.Length(walks.Whole(walks.Of(at)!));
            // (the footbridges come from the leaves: without them Geneva's furthest is walked round by the road, 2,120 m)
            Assert.True(length < 2200, $"{icao} {label}: {length:F0} m on foot to {terminal.Name}");
        }
    }

    /// <summary>Zurich's people mover has stops of its own beside the railway's station; every terminal leads to the latter, by its name.</summary>
    [Theory]
    [InlineData("LSZH", "node/1240260092", "Zürich Flughafen", 3)]
    [InlineData("LSGG", "node/2388447150", "Genève-Aéroport", 1)]
    [InlineData("CYXU", "", "", 0)]
    public void Only_the_railway_station_is_called_one_and_it_has_its_name(string icao, string id, string name, int terminals)
    {
        var stations = Streets(icao).SelectMany(s => s.Plan.Walks.Places.Where(p => p.Kind == AccessPlaceKind.Station).Select(p => (s.Terminal, s.Plan, Place: p))).ToList();
        Assert.Equal(terminals, stations.Count);
        Assert.All(stations, s => Assert.Equal((id, name), (s.Place.Id, s.Place.Name)));
        // one of them has it for its own and puts the board up
        if (terminals > 0) Assert.Single(stations, s => !s.Place.Shared);
        // where the terminals' ways come together one post stands, with a finger to each, and the station on it once
        var walks = stations.ConvertAll(s => s.Plan.Walks);
        var posts = SharedPosts.Of(walks);
        for (int i = 0; i < posts.Count; i++)
            for (int k = 0; k < i; k++)
                Assert.True(posts[i].Plan == posts[k].Plan || posts[i].At.At.DistanceTo(posts[k].At.At) >= SharedPosts.Together);
        Assert.All(posts, p => Assert.True(p.Fingers.Count(f => f.Finger.Place >= 0 && walks[f.Plan].Places[f.Finger.Place].Id == id) <= 1));
        // the board stands clear of every post, and of the way
        foreach (var (_, plan, place) in stations.Where(s => !s.Place.Shared))
        {
            const double width = 3.8;
            var line = plan.Walks.Whole(plan.Walks.Of(plan.Walks.Places.ToList().IndexOf(place))!);
            var board = SharedPosts.Board(line, width, posts, p => plan.Ground.At(p) is not (AccessSurface.Carriageway or AccessSurface.Zebra or AccessSurface.Blocked));
            Assert.All(posts, p => Assert.True(p.At.At.DistanceTo(board) >= SharedPosts.OffFingers, $"{icao}: the board {p.At.At.DistanceTo(board):F1} m from a post"));
            Assert.True(SiteGeometry.NearestOnLine([line[0], line[1]], board).Distance >= width / 2);
        }
        if (terminals > 1) Assert.Contains(posts, p => p.Fingers.Count(f => f.Finger.Place < 0) > 1);
        Assert.All(stations, s => Assert.Contains(s.Plan.Walks.Posts, p => p.Fingers.Any(f => f.Place >= 0 && s.Plan.Walks.Places[f.Place] == s.Place)));
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("subway", true)]
    [InlineData("funicular", false)]
    [InlineData("monorail", false)]
    public void A_people_movers_stop_is_no_station(string station, bool kept)
    {
        var hall = new SiteTerminal { Id = "T", Outline = new SiteArea { Outer = [new(0, 0), new(50, 0), new(50, 30), new(0, 30)] } };
        List<(string, string)> tags = [("railway", "station"), ("name", "Airport")];
        if (station.Length > 0) tags.Add(("station", station));
        Assert.Equal(kept ? 1 : 0, LandsideRules.Stops([AirportFeature.Node("node/1", new(20, -40), [.. tags])], [hall]).Count);
    }
}
