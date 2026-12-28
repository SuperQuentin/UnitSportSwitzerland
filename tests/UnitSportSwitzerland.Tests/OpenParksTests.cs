using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The bays of an airport's open car parks (#3266).</summary>
public class OpenParksTests
{
    private sealed class Slope(double grade, Func<SitePoint, bool>? taken = null) : IParkingGround
    {
        public double Ground(double e, double n) => e * grade;
        public bool Occupied(double e, double n) => taken?.Invoke(new(e, n)) == true;
    }

    private static SiteCarPark Park(double w, double d, params List<SitePoint>[] holes) => new()
    {
        Id = "way/1", Area = new() { Outer = [new(0, 0), new(w, 0), new(w, d), new(0, d)], Holes = [.. holes] },
    };

    private static List<SitePoint> Bays(SiteParkLot lot) => [.. lot.Rows.SelectMany(r => OpenParks.Bays(lot, r))];

    [Fact]
    public void Only_one_floor_on_open_ground_is_laid()
    {
        Assert.True(OpenParks.Open(Park(40, 20)));
        Assert.False(OpenParks.Open(new SiteCarPark { Area = Park(40, 20).Area, Levels = 4 }));
        Assert.False(OpenParks.Open(new SiteCarPark { Area = Park(40, 20).Area, Layer = 1 }));
        Assert.False(OpenParks.Open(new SiteCarPark { Area = Park(40, 20).Area, Underground = true }));
        Assert.Null(OpenParks.Plan(Park(6, 5), [], new Slope(0)));
    }

    [Fact]
    public void The_rows_hold_the_planners_bays_and_a_slope_cuts_none()
    {
        var flat = OpenParks.Plan(Park(100, 34), [], new Slope(0))!;
        var bays = Bays(flat);
        Assert.InRange(bays.Count, 70, 160);
        Assert.InRange(flat.Rows.Count, 2, 6);
        Assert.All(bays, b => Assert.True(SiteGeometry.InRing(Park(100, 34).Area.Outer, b)));
        for (int i = 0; i < bays.Count; i++) for (int j = 0; j < i; j++) Assert.True(bays[i].DistanceTo(bays[j]) > 2.4);
        Assert.Equal(bays.Count, Bays(OpenParks.Plan(Park(100, 34), [], new Slope(0.04))!).Count);
    }

    [Fact]
    public void What_stands_there_and_what_the_map_cuts_out_stays_free()
    {
        bool Street(SitePoint p) => Math.Abs(p.X - 50) < 4;
        var lot = OpenParks.Plan(Park(100, 34, new List<SitePoint> { new(10, 0), new(20, 0), new(20, 34), new(10, 34) }), [], new Slope(0, Street))!;
        Assert.All(Bays(lot), b => Assert.False(Math.Abs(b.X - 50) < 5 || b.X is > 9 and < 21));
        Assert.True(lot.Rows.Count > 4);
        Assert.All(lot.Rows, r => Assert.True(r.Count > 1));
    }

    [Fact]
    public void A_bays_lines_close_its_far_end_and_leave_the_aisle_open()
    {
        var lot = OpenParks.Plan(Park(100, 34), [], new Slope(0))!;
        var row = lot.Rows[0];
        var lines = OpenParks.Lines(lot, row).ToList();
        Assert.Equal(row.Count * 2 + 1, lines.Count);
        var nose = new SitePoint(Math.Cos(row.Heading), Math.Sin(row.Heading));
        var closed = lines.Where(l => Math.Abs(l.A.DistanceTo(l.B) - lot.Cell) < 0.01).ToList();
        Assert.Equal(row.Count, closed.Count);
        Assert.All(closed, l => Assert.Equal(-lot.Depth / 2, SiteGeometry.Dot((l.A + l.B) * 0.5 - row.From, nose), 2));
    }

    [Fact]
    public void The_rows_go_with_the_site()
    {
        var site = new AirportSite();
        site.Landside.Lots.Add(OpenParks.Plan(Park(60, 34), [], new Slope(0))!);
        var back = AirportSite.FromJson(site.ToJson()).Landside.Lots[0];
        Assert.Equal(Bays(site.Landside.Lots[0]).Count, Bays(back).Count);
        Assert.All(Bays(site.Landside.Lots[0]).Zip(Bays(back)), p => Assert.True(p.First.DistanceTo(p.Second) < 0.02));
    }
}
