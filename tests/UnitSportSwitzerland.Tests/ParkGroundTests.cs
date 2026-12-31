using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The even ground of an airport's open car parks (#3363).</summary>
public class ParkGroundTests
{
    private static readonly SiteArea Area = new() { Outer = [new(0, 0), new(120, 0), new(120, 60), new(0, 60)] };
    private static double Slope(SitePoint p) => 3 + p.X * 0.04 - p.Y * 0.01;
    private static double Bumps(SitePoint p) => 0.08 * Math.Sin(p.X * 1.3) * Math.Cos(p.Y * 1.7);

    [Fact]
    public void Bumps_and_a_pit_go_and_the_slope_stays()
    {
        // (Geneva's P33 has such a pit, 14 m by 8 and 2.8 m deep)
        var g = ParkGround.Of(Area, p => Slope(p) + Bumps(p) - (p.X is > 50 and < 64 && p.Y is > 20 and < 28 ? 2.8 : 0))!;
        for (double x = 0; x <= 120; x += 1.5)
            for (double y = 0; y <= 60; y += 1.5)
            {
                Assert.InRange(g.At(new(x, y)) - Slope(new(x, y)), -0.12, 0.12);
                if (x < 119) Assert.InRange(g.At(new(x + 1, y)) - g.At(new(x, y)), 0.0, 0.08);
            }
    }

    [Fact]
    public void A_bank_to_what_is_beside_it_stays()
    {
        // the last 6 m of what the map has as the car park are a wall down to a street
        double Ground(SitePoint p) => Slope(p) - (p.X > 114 ? 4 : 0);
        var g = ParkGround.Of(Area, Ground)!;
        Assert.Equal(double.NaN, g.At(new(117, 30)));
        Assert.Equal(-1.0, g.Settled(Area, new(122, 30), -1.0));
        Assert.InRange(g.At(new(108, 30)) - Slope(new(108, 30)), -0.1, 0.1);
    }

    [Fact]
    public void It_goes_over_softly_into_the_ground_round_it()
    {
        var g = ParkGround.Of(Area, p => Slope(p) + (SiteGeometry.InRing(Area.Outer, p) ? 0 : 0.3))!;
        double before = 0;
        for (double y = 59; y <= 66; y += 0.5)
        {
            var p = new SitePoint(60, y);
            double raised = g.Settled(Area, p, Slope(p) + 0.3) - Slope(p);
            Assert.InRange(raised - before, -0.01, 0.07);
            before = raised;
        }
        Assert.Equal(0.3, before, 6);
    }

    [Fact]
    public void What_has_its_own_ground_keeps_it()
    {
        var g = ParkGround.Of(Area, Slope, p => p.X < 20)!;
        Assert.Equal(double.NaN, g.At(new(10, 30)));
        Assert.InRange(g.At(new(40, 30)) - Slope(new(40, 30)), -0.02, 0.02);
        Assert.Null(ParkGround.Of(Area, _ => double.NaN));
    }

    [Fact]
    public void A_low_bank_of_a_street_is_in_it_and_a_high_one_is_not()
    {
        // a street takes the first 10 m 0.2 m up with it, and the last 10 m 2 m down
        double Laid(SitePoint p, double up) => p.X < 10 ? Math.Max(up, Slope(p) + 0.2) : p.X > 110 ? Math.Min(up, Slope(p) - 2) : up;
        var even = ParkGround.Of(Area, Slope)!;
        var g = even.Banked(Laid);
        for (double y = 4; y <= 56; y += 2)
        {
            Assert.InRange(g.At(new(4, y)) - Slope(new(4, y)), 0.19, 0.21);
            Assert.Equal(even.At(new(60, y)), g.At(new(60, y)));
            Assert.Equal(even.At(new(116, y)), g.At(new(116, y)));
            // laid over it once more it stays
            Assert.InRange(Laid(new(4, y), g.At(new(4, y))) - g.At(new(4, y)), -0.01, 0.01);
        }
    }

    [Fact]
    public void A_client_gets_the_servers()
    {
        var site = new AirportSite { Code = "TEST" };
        site.Landside.Lots.Add(new SiteParkLot { Park = "way/1", Ground = ParkGround.Of(Area, p => Slope(p) + Bumps(p), p => p.X is > 40 and < 50) });
        string json = site.ToJson();
        var (a, b) = (site.Landside.Lots[0].Ground!, AirportSite.FromJson(json).Landside.Lots[0].Ground!);
        for (double x = -9; x <= 130; x += 0.7)
            for (double y = -9; y <= 70; y += 0.7) Assert.Equal(a.At(new(x, y)), b.At(new(x, y)));
        // (it is sent to each)
        Assert.True(json.Length < 12000, json.Length.ToString(CultureInfo.InvariantCulture));
    }
}
