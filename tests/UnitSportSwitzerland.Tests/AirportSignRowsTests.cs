using UnitSport.Airports.Landside;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The road signs of three real airports, as who drives past them reads them (#3386): one after the other at the road's speed, none on
/// paving, none behind a railing, a wall or a bank. The paving is worked out here again, from the roads of the region.
/// </summary>
public class AirportSignRowsTests
{
    [Theory]
    [InlineData("LSZH")]
    [InlineData("LSGG")]
    [InlineData("CYXU")]
    public void Signs_along_a_road_are_read_one_after_the_other(string icao)
    {
        var routes = AirportRealSignsTests.Planned(icao, true, []);
        var posts = routes.Signs.Where(s => s.Over == 0).ToList();
        var close = new List<string>();
        for (int i = 0; i < posts.Count; i++)
            for (int j = 0; j < posts.Count; j++)
            {
                var (a, b) = (posts[i], posts[j]);
                if (i == j || SiteGeometry.AngleBetween(a.Drives, b.Drives) >= 40) continue;
                var (ahead, to) = (SitePoint.Dir(a.Drives), b.At - a.At);
                double along = SiteGeometry.Dot(ahead, to), beside = Math.Abs(SiteGeometry.Cross(ahead, to)), row = AccessRoutes.InARow(a.On);
                if (along < 0 || beside > 8 || along >= row - 0.1) continue;
                close.Add($"{Name(a)} and {Name(b)} {along:F0} m on, of {row:F0} m on a {a.On}");
            }
        Assert.True(close.Count == 0, $"{icao}: {close.Count} of {posts.Count} posts\n{string.Join("\n", close)}");
    }

    [Theory]
    [InlineData("LSZH")]
    [InlineData("LSGG")]
    [InlineData("CYXU")]
    public void No_sign_stands_on_paving(string icao)
    {
        var routes = AirportRealSignsTests.Planned(icao, true, []);
        var (near, far) = AirportRealSignsTests.Roads(icao);
        List<AccessRoad> roads = [.. near.Roads, .. far.Roads];
        List<AccessJunction> junctions = [.. near.Junctions, .. far.Junctions];
        List<AccessPaving> lanes = [.. near.Paving, .. far.Paving];
        Assert.NotEmpty(lanes);
        var on = new List<string>();
        foreach (var s in routes.Signs)
        {
            var road = roads.Where(r => r.Class == s.On).MinBy(r => SiteGeometry.NearestOnLine(r.Line, s.OnRoad).Distance)!;
            var (wide, legs) = routes.Size(s);
            foreach (double x in new[] { -wide / 2, -legs, 0, legs, wide / 2 })
            {
                var q = s.At + SitePoint.Dir(s.Drives + 90) * x;
                string? what = junctions.Any(j => j.Layer == road.Layer && j.From(q) <= 0) ? "a junction"
                    : lanes.Any(a => a.Layer == road.Layer && SiteGeometry.InRing(a.Ring, q)) ? "a lane"
                    : roads.Any(r => r.Layer == road.Layer && !r.Tunnel && r.Drivable && SiteGeometry.NearestOnLine(r.Line, q).Distance < r.Width / 2 - 0.05) ? "a road" : null;
                if (what != null) { on.Add($"{Name(s)}, {x:F1} m from its middle, over {what}, {AlongRoad(road, s)}"); break; }
            }
        }
        Assert.True(on.Count == 0, $"{icao}: {on.Count} of {routes.Signs.Count}\n{string.Join("\n", on)}");
    }

    [Theory]
    [InlineData("LSZH")]
    [InlineData("LSGG")]
    [InlineData("CYXU")]
    public void No_railing_wall_or_bank_hides_a_sign(string icao)
    {
        var routes = AirportRealSignsTests.Planned(icao, true, []);
        var (near, far) = AirportRealSignsTests.Roads(icao);
        var ground = near.Sight.And(far.Sight);
        // (where the ground is not known nothing hides a sign: beside a large road that would be no answer)
        List<AccessRoad> large = [.. near.Roads.Concat(far.Roads).Where(AccessSight.Matters)];
        var unknown = routes.Signs.Where(s => s.Over == 0 && large.Any(r => r.Class == s.On && SiteGeometry.NearestOnLine(r.Line, s.OnRoad).Distance < 0.5) && double.IsNaN(ground.Ground(s.At))).ToList();
        Assert.True(unknown.Count == 0, $"{icao}: no ground read under {string.Join("\n", unknown.Select(Name))}");
        var hidden = routes.Signs.Where(s => s.Over == 0 && routes.Seen(s) == AccessRoutes.View.Hidden).ToList();
        Assert.True(hidden.Count == 0, $"{icao}: {hidden.Count} of {routes.Signs.Count(s => s.Over == 0)}\n{string.Join("\n", hidden.Select(Name))}");
    }

    [Theory]
    [InlineData("LSZH")]
    [InlineData("LSGG")]
    [InlineData("CYXU")]
    public void No_tree_hides_a_sign(string icao)
    {
        var (near, far) = AirportRealSignsTests.Roads(icao);
        Assert.NotEmpty(near.Sight.And(far.Sight).Trees);
        var routes = AirportRealSignsTests.Planned(icao, true, []);
        var posts = routes.Signs.Where(s => s.Over == 0).ToList();
        var hidden = posts.Where(s => routes.Seen(s) != AccessRoutes.View.Clear).ToList();
        Assert.True(hidden.Count == 0, $"{icao}: {hidden.Count} of {posts.Count}\n{string.Join("\n", hidden.Select(Name))}");
    }

    [Fact]
    public void A_trunk_and_a_crown_hide_what_stands_behind_them()
    {
        var (eye, board) = (new SitePoint(0, 0), new SitePoint(0, 40));
        bool Past(SitePoint at, double foot, double height, byte kind) => AccessSight.Past(eye, 1.2, board, 3, [new(at, foot, height, kind)]);
        // a fir's lowest branches at 3.3 m of 15, 3.9 m wide: over the line, and in it where the fir stands lower or is small
        Assert.True(Past(new(3, 20), 0, 15, 0));
        Assert.False(Past(new(3, 20), -3, 15, 0));
        Assert.False(Past(new(1, 20), 0, 6, 0));
        // its trunk
        Assert.False(Past(new(0.2, 20), 0, 15, 0));
        Assert.True(Past(new(1, 20), 0, 15, 0));
        // a broad crown under which one looks, and a shrub
        Assert.True(Past(new(3, 20), 0, 15, 3));
        Assert.False(Past(new(3, 20), -7, 15, 3));
        Assert.False(Past(new(0.5, 20), 0, 3, 1));
        // behind the board, or behind the driver
        Assert.True(Past(new(0, 46), 0, 15, 0));
        Assert.True(Past(new(0, -6), 0, 15, 0));
        var sight = new AccessSight([], []);
        sight.Add(new(new(3, 20), 0, 15, 0));
        sight.Add(new(new(300, 20), 0, 15, 0));
        Assert.Single(sight.TreesBetween(eye, board));
        Assert.Equal(2, new AccessSight([], []).And(sight).Trees.Values.Sum(l => l.Count));
    }

    [Fact]
    public void A_railing_and_a_bank_hide_what_stands_behind_them()
    {
        var (eye, board) = (new SitePoint(0, 0), new SitePoint(0, 40));
        var rail = new AccessScreen(new(-5, 30), new(5, 30), 0.8, 0.8);
        var open = new AccessSight([], []);
        Assert.True(open.Free(eye, 1.2, board, 1.7, []));
        Assert.True(open.Free(eye, 1.2, board, 1.7, [rail]));
        Assert.False(open.Free(eye, 1.2, board, 1.7, [rail with { TopA = 2, TopB = 2 }]));
        // (behind the board it hides nothing)
        Assert.True(open.Free(eye, 1.2, board, 1.7, [new(new(-5, 45), new(5, 45), 9, 9)]));
        var bank = new AccessSight([], []);
        for (int x = -3; x <= 3; x++) for (int y = -1; y <= 9; y++) bank.Cells[(x, y)] = y == 5 ? 3 : 0;
        Assert.False(bank.Free(eye, 1.2, board, 1.7, []));
        Assert.True(double.IsNaN(bank.Ground(new(500, 500))));
    }

    private static string AlongRoad(AccessRoad r, RouteSign s) => $"by a road {r.Width:F1} m wide, {SiteGeometry.NearestOnLine(r.Line, s.At).Distance:F1} m off its middle";
    private static string Name(RouteSign s) => $"{string.Join("+", s.For)} at {s.At} ({s.On}, {s.Ahead:F0} m before {s.Speaks})";
}
