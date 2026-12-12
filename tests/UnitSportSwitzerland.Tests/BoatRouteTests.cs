using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The boat lines' lake routes (#379): berths, water paths round a headland, never over shallows.</summary>
public class BoatRouteTests
{
    private const double Water = 372.0;

    /// <summary>
    /// A lake 4 km by 2 km (E 0..4000, N 0..2000), 30 m deep away from its shores, shelving over 100 m, with a headland of
    /// dry land from the south shore up to N 1400 between E 1900 and 2100.
    /// </summary>
    private sealed class Lake : IShoreSampler
    {
        public double Ground(double e, double n)
        {
            if (e is >= 1900 and <= 2100 && n <= 1400) return Water + 2;
            double shore = Math.Min(Math.Min(e, 4000 - e), Math.Min(n, 2000 - n));
            // the distance to the headland (a box E 1900-2100, N up to 1400)
            double dx = Math.Max(0, Math.Abs(e - 2000) - 100), dy = Math.Max(0, n - 1400);
            shore = Math.Min(shore, Math.Sqrt(dx * dx + dy * dy));
            if (shore <= 0) return Water + 2;
            return Water - Math.Min(30, 0.5 + shore * 0.3);
        }

        public double Level(double e, double n) => Ground(e, n) >= Water ? double.NaN : Water;
    }

    [Fact]
    public void A_stop_far_from_any_landing_gets_open_water_lying_along_the_shore()
    {
        var b = BoatRoute.BerthFor("West (lac)", 30, 1000, [], new Lake());
        Assert.NotNull(b);
        Assert.True(LandingPlanner.Depth(new Lake(), b!.Value.E, b.Value.N) >= BoatRoute.Keel);
        // the west shore runs north-south: the berth lies along it
        double h = b.Value.Heading % 180;
        Assert.True(Math.Abs(h) < 20 || Math.Abs(h - 180) < 20, $"heading {b.Value.Heading}");
    }

    [Fact]
    public void A_route_comes_to_a_pier_berth_off_it_clear_of_the_head_and_its_stop_is_there()
    {
        // heading east (90): the bow's right is south; a port-side pier (north) puts the lane south of the berth, ahead of it
        var pier = new BoatRoute.Berth(1000, 300, 90, Water, "landing", Side: 0);
        var lane = pier.Lane;
        Assert.Equal(1000 + BoatRoute.Overrun, lane.E, 6);
        Assert.Equal(300 - BoatRoute.Standoff, lane.N, 6);
        Assert.Equal(300 + BoatRoute.Standoff, (pier with { Side = 1 }).Lane.N, 6);
        Assert.Equal((1000.0, 300.0), (pier with { Side = -1 }).Lane);
        // the paddle box (7.95 m out) stays clear of a head whose face is planned ~1.3 m off the hull's side (4.25 m)
        Assert.True(BoatRoute.Standoff > 7.95 - 4.25 - 1.3 + 0.5);
        var plan = BoatRoute.Plan([pier, new BoatRoute.Berth(3000, 300, 90, Water, "b", Side: 0)], new Lake());
        Assert.NotNull(plan);
        var (pts, at) = plan!.Value;
        Assert.Equal((pts[0].E, pts[0].N), lane);
        Assert.Equal((pts[^1].E, pts[^1].N), (3000 + BoatRoute.Overrun, 300 - BoatRoute.Standoff));
        Assert.True(at[1] > 0);
        // the run in is straight along the berth over its last metres: the hull lies along it before the bow reaches the pier head
        var check = BoatRoute.Check(pts, at, new Lake());
        Assert.True(check.CrookedSpots == 0, check.ToString());
        // a route that swings in over the last 40 m fails the check
        var bent = new List<(double E, double N, double Z)>();
        for (int i = 0; i <= 20; i++) bent.Add((1000 + i * 20, 600, Water));
        for (int i = 1; i <= 4; i++) bent.Add((1400 + i * 10, 600 - i * 6, Water));
        double end = 400 + 4 * Math.Sqrt(136);
        Assert.True(BoatRoute.Check(bent, [0, end], new Lake()).CrookedSpots > 0);
    }

    [Fact]
    public void A_route_goes_round_the_headland_in_deep_water_and_its_berths_lie_on_it()
    {
        var lake = new Lake();
        var a = new BoatRoute.Berth(1000, 300, 90, Water, "test");
        var c = new BoatRoute.Berth(3000, 300, 90, Water, "test");
        var plan = BoatRoute.Plan([a, c], lake);
        Assert.NotNull(plan);
        var (pts, at) = plan!.Value;
        Assert.Equal(0, at[0], 3);
        Assert.Equal((pts[^1].E, pts[^1].N), (c.E, c.N));
        // round the cape's tip (N 1400), never over it
        Assert.Contains(pts, p => p.N > 1400 && p.E is > 1850 and < 2150);
        for (int i = 1; i < pts.Count; i++)
        {
            Assert.True(BoatRoute.Clear(lake, (pts[i - 1].E, pts[i - 1].N), (pts[i].E, pts[i].N)), $"leg {i} crosses shallows");
            double step = Math.Sqrt(Math.Pow(pts[i].E - pts[i - 1].E, 2) + Math.Pow(pts[i].N - pts[i - 1].N, 2));
            Assert.True(step <= BoatRoute.Step + 0.01, $"leg {i}: {step:F1} m");
        }
        Assert.True(at[1] > 2000, $"the second berth {at[1]:F0} m along");
        Assert.All(pts, p => Assert.Equal(Water, p.Z, 3));
    }

    [Fact]
    public void The_route_check_walks_the_hull_and_its_turns()
    {
        var lake = new Lake();
        var plan = BoatRoute.Plan([new BoatRoute.Berth(1000, 300, 90, Water, "a"), new BoatRoute.Berth(3000, 300, 90, Water, "b")], lake);
        Assert.NotNull(plan);
        // the planned route never runs the hull aground (its hairpin round the headland's tip is a turn the check reports;
        // the real lines' routes are checked turn and depth in the transit step's log)
        var ok = BoatRoute.Check(plan!.Value.Points, plan.Value.At, lake);
        Assert.True(ok.ShallowSpots == 0, ok.ToString());
        // straight over the headland: aground; a hairpin on the open lake: too tight
        var over = new List<(double E, double N, double Z)> { (1000, 1000, Water), (3000, 1000, Water) };
        var dry = BoatRoute.Check(over, [], lake);
        Assert.True(dry.ShallowSpots > 0, dry.ToString());
        var hairpin = new List<(double E, double N, double Z)> { (1000, 1700, Water), (1400, 1700, Water), (1000, 1650, Water) };
        var tight = BoatRoute.Check(hairpin, [], lake);
        Assert.True(tight.TightSpots > 0, tight.ToString());
    }

    [Fact]
    public void No_path_through_dry_land_gives_null()
    {
        // two lakes split by a dry band
        var split = new Split();
        Assert.Null(BoatRoute.Plan([new BoatRoute.Berth(200, 500, 0, Water, "a"), new BoatRoute.Berth(1800, 500, 0, Water, "b")], split));
    }

    private sealed class Split : IShoreSampler
    {
        public double Ground(double e, double n) => e is > 900 and < 1100 ? Water + 1 : Water - 20;
        public double Level(double e, double n) => Ground(e, n) >= Water ? double.NaN : Water;
    }
}
