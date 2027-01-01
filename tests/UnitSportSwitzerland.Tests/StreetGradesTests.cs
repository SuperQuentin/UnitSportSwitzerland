using Godot;
using UnitSport.Airports.Landside;
using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The lanes to a terminal's kerb rise no steeper than a car climbs (#2999).</summary>
public class StreetGradesTests
{
    private static readonly SiteKerb Kerb = new() { Line = [new(0, 0), new(-100, 0)], Ground = 0.6, Terminal = "t" };

    /// <summary>In from 160 m off at the kerb's height, over a hump of 4 m that begins and ends as a cliff.</summary>
    private static List<StreetGrades.Street> Hump() =>
    [
        new([new(160, 0), new(72, 0), new(67, 0)], [0, 0, 4.2], 1.1),
        new([new(67, 0), new(35, 0), new(30, 0), new(-100, 0)], [4.2, 4.4, 0.6, 0.6], 1.1),
    ];

    private static double At(List<SiteLane> lanes, double x) => lanes.Select(l => l.Near(new(x, 0))).MinBy(n => n.Far) is { Far: < 1 } n ? n.Up : double.NaN;

    [Fact]
    public void A_false_hump_before_the_kerb_is_laid_no_steeper_than_a_lane()
    {
        var lanes = StreetGrades.Of(Hump(), [], [Kerb]);
        Assert.NotEmpty(lanes);
        foreach (var l in lanes)
            for (int i = 1; i < l.Line.Count; i++)
                Assert.True(Math.Abs(l.Up[i] - l.Up[i - 1]) <= StreetGrades.Grade * l.Line[i].DistanceTo(l.Line[i - 1]) + 0.03, $"{l.Up[i - 1]} to {l.Up[i]} at {l.Line[i]}");
        // the two pieces meet, and it is only ever lowered
        Assert.InRange(At(lanes, 67.2) - At(lanes, 66.8), -0.1, 0.1);
        Assert.All(lanes, l => Assert.All(l.Up.Zip(l.Was), h => Assert.True(h.First <= h.Second)));
        Assert.InRange(lanes.Max(l => l.Up.Max()), 1, 3.5);
        // the ground goes with it, and rises again beside it
        Assert.InRange(StreetGrades.Most(lanes, new(50, 1), 4.4), At(lanes, 50) - 0.01, At(lanes, 50) + 0.01);
        Assert.Equal(4.4, StreetGrades.Most(lanes, new(50, 12), 4.4), 3);
    }

    /// <summary>Streets end at a junction's edge: the way to the kerb goes on over its paving.</summary>
    [Fact]
    public void The_way_from_the_kerb_goes_over_a_junction()
    {
        List<StreetGrades.Street> streets = [Hump()[0], new([new(67, 0), new(35, 0), new(30, 0), new(18, 0)], [4.2, 4.4, 0.6, 0.6], 1.1), new([new(8, 0), new(-100, 0)], [0.6, 0.6], 1.1)];
        Assert.Empty(StreetGrades.Of(streets, [], [Kerb]));
        var lanes = StreetGrades.Of(streets, [new(new(13, 0), 5.2, 0.6)], [Kerb]);
        Assert.InRange(lanes.Max(l => l.Up.Max()), 1, 3.5);
        // one on another floor joins nothing
        Assert.Empty(StreetGrades.Of(streets, [new(new(13, 0), 5.2, 5)], [Kerb]));
    }

    [Fact]
    public void A_street_that_meets_a_bridge_up_there_stays()
    {
        var streets = Hump();
        streets.Add(new([new(50, 0.5), new(50, 40)], [4.3, 4.3], 3, Other: true));
        Assert.Empty(StreetGrades.Of(streets, [], [Kerb]));
        // one far under or over it does not hold it there
        streets[^1] = new([new(50, 0.5), new(50, 40)], [-6, -6], 3, Other: true);
        Assert.NotEmpty(StreetGrades.Of(streets, [], [Kerb]));
    }

    [Fact]
    public void A_steep_street_that_is_no_cliff_stays_and_so_does_one_far_away()
    {
        Assert.Empty(StreetGrades.Of([new([new(60, 0), new(30, 0), new(-100, 0)], [6, 0.6, 0.6], 3)], [], [Kerb]));
        Assert.Empty(StreetGrades.Of([new([new(400, 0), new(200, 0), new(195, 0), new(-100, 0)], [5, 5, 0.6, 0.6], 3)], [], [Kerb]));
        Assert.Empty(StreetGrades.Of(Hump(), [], []));
    }

    /// <summary>Most of a leaf's points are far from every lane: leaving those lanes out changes nothing (#3363).</summary>
    [Fact]
    public void Lanes_too_far_to_hold_the_ground_down_are_left_out_and_nothing_changes()
    {
        var rng = new Random(3363);
        double In(double a, double b) => a + rng.NextDouble() * (b - a);
        var lanes = Enumerable.Range(0, 12).Select(_ =>
        {
            var line = new List<SitePoint> { new(In(-200, 200), In(-200, 200)) };
            for (int i = 0; i < 5; i++) line.Add(new(line[^1].X + In(-30, 30), line[^1].Y + In(-30, 30)));
            return new SiteLane { Line = line, Up = [.. line.Select(_ => In(-5, 5))], Was = [.. line.Select(_ => 0.0)], Half = In(1, 6) };
        }).ToList();
        var caps = new LaneCaps(lanes);
        int held = 0;
        for (int i = 0; i < 5000; i++)
        {
            var (p, own) = (new SitePoint(In(-300, 300), In(-300, 300)), In(-10, 40));
            double most = StreetGrades.Most(lanes, p, own);
            Assert.Equal(most, caps.Most(p, own));
            if (most < own) held++;
        }
        Assert.InRange(held, 500, 4500);
    }

    /// <summary>What stopped the walk from a car park: a footbridge's slab, whose edge is a step too high where it begins, and further on over one's head.</summary>
    [Fact]
    public void A_footbridges_slab_stops_a_walker_beside_its_end_and_not_where_it_is_high_up()
    {
        // a deck along x, 0.3 m over the ground at its start and 10 m at 20 m
        List<Vector3> faces = [];
        for (int x = 0; x < 20; x += 2)
        {
            Vector3 a = new(x, 0.3f, 0), b = new(x + 2, 0.3f, 0), side = new(0, 0, 2.2f);
            faces.AddRange([a, b, b + side, a, b + side, a + side]);
        }
        var lines = SolidGround.Lines(faces, p => -p.X / 2);
        Assert.Contains(lines, l => l.A.Z == 0 && l.B.Z == 0 && Math.Min(l.A.X, l.B.X) < 1);
        Assert.Contains(lines, l => l.A.Z > 2 && l.B.Z > 2 && Math.Min(l.A.X, l.B.X) < 1);
        Assert.DoesNotContain(lines, l => Math.Min(l.A.X, l.B.X) > 6);
    }
}
