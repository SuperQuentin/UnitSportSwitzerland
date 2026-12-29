using UnitSport.Airports.Landside;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using Xunit;
using Xunit.Abstractions;

namespace UnitSport.Tests;

/// <summary>Car parks of several floors one can drive into (#3398).</summary>
public class ParkHousesTests(ITestOutputHelper output)
{
    private static SiteCarPark Park(double wide, double deep, int levels = 4) => new()
    {
        Id = "p", Levels = levels, Capacity = 400, Area = SiteGeometry.Area([new(0, 0), new(wide, 0), new(wide, deep), new(0, deep)]),
    };

    private static AccessRoad Street(double y = -10) => new([new(-200, y), new(300, y)], RoadClass.Road, 6);

    private static (SiteParkHouse? House, string Why) Of(SiteCarPark park, IReadOnlyList<AccessRoad>? roads = null, Func<SitePoint, double>? ground = null, params ParkHouses.Solid[] solids) =>
        ParkHouses.Of(park, roads ?? [Street()], _ => true, ground ?? (_ => 0), solids, new(0, 500));

    private static ParkHouses.Solid Box(double x0, double y0, double x1, double y1, double tall) =>
        new(1, new((x0 + x1) / 2, (y0 + y1) / 2), SiteGeometry.Area([new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)]), tall);

    /// <summary>What every house has to be: nothing of it outside, nothing in a car's way, every bay reached.</summary>
    private static void Sound(SiteParkHouse h, SiteArea area)
    {
        var bays = h.Bays(1).ToList();
        Assert.True(bays.Count >= ParkHouses.Fewest);
        Assert.True(h.Floors >= 2);
        // the ramp, the aisles round it and every bay lie in the outline
        SitePoint[] ramp = [h.At(h.RampU - SiteParkHouse.Across, h.RampV), h.At(h.RampU + SiteParkHouse.RampLong + SiteParkHouse.Across, h.RampV + SiteParkHouse.RampWide)];
        Assert.All(ramp, p => Assert.True(SiteGeometry.InRing(area.Outer, p)));
        foreach (var (at, heading) in bays)
        {
            var (way, q) = (new SitePoint(Math.Cos(heading), Math.Sin(heading)), h.In(at));
            var side = new SitePoint(-way.Y, way.X);
            foreach (var p in new[] { at + way * 2.5 + side * 1.2, at + way * 2.5 - side * 1.2, at - way * 2.5 + side * 1.2, at - way * 2.5 - side * 1.2 })
                Assert.True(SiteGeometry.InRing(area.Outer, p) && SiteGeometry.NearestOnRing(area.Outer, p).Distance > 0.2, $"bay at {at}");
            // before it is an aisle: no other bay, no column, no ramp
            var front = at + way * 5.5;
            Assert.DoesNotContain(bays, b => b.At != at && Math.Abs(SiteGeometry.Dot(b.At - front, way)) < 2.5 && Math.Abs(SiteGeometry.Dot(b.At - front, side)) < 1.2);
            Assert.DoesNotContain(h.Columns, c => Math.Abs(SiteGeometry.Dot(c - front, way)) < 2.6 && Math.Abs(SiteGeometry.Dot(c - front, side)) < 1.2);
            Assert.False(q.X > h.RampU && q.X < h.RampU + SiteParkHouse.RampLong && q.Y > h.RampV - 2 && q.Y < h.RampV + SiteParkHouse.RampWide + 2, $"bay on the ramp at {at}");
        }
        // the way in: from a street into the house, over no bay and no column, no steeper than a car climbs
        Assert.False(SiteGeometry.InRing(area.Outer, h.Street));
        Assert.True(SiteGeometry.InRing(area.Outer, h.Inside));
        Assert.DoesNotContain(h.Bays(0), b => SiteGeometry.Project(b.At, h.Inside, h.Door).At.DistanceTo(b.At) < 3.4);
        Assert.DoesNotContain(h.Columns, c => SiteGeometry.Project(c, h.Inside, h.Door).At.DistanceTo(c) < 3.2);
        Assert.InRange(Math.Abs(h.Base - h.StreetUp), 0, h.Street.DistanceTo(h.Door) * 0.081 + 0.1);
        // the stairs are in no bay, no ramp and no aisle
        var stair = new SitePoint(h.StairU + SiteParkHouse.StairWide / 2, h.StairV + SiteParkHouse.StairDeep / 2);
        Assert.True(SiteGeometry.InRing(area.Outer, h.At(stair.X, stair.Y)));
        Assert.DoesNotContain(bays, b => h.In(b.At) is var q && Math.Abs(q.X - stair.X) < 3.7 && Math.Abs(q.Y - stair.Y) < 4.9);
    }

    [Fact]
    public void A_ramp_climbs_a_storey_and_is_eased_at_both_ends()
    {
        Assert.Equal(0, SiteParkHouse.Rise(0), 6);
        Assert.Equal(SiteParkHouse.Storey, SiteParkHouse.Rise(SiteParkHouse.RampLong), 6);
        for (double u = 0; u < SiteParkHouse.RampLong; u += 0.25)
            Assert.InRange((SiteParkHouse.Rise(u + 0.25) - SiteParkHouse.Rise(u)) / 0.25, 0.05, 0.155);
    }

    [Fact]
    public void A_wide_outline_beside_a_street_is_built()
    {
        var park = Park(100, 50);
        var (house, why) = Of(park);
        Assert.True(house != null, why);
        Assert.Equal(4, house.Floors);
        Sound(house, park.Area);
        Assert.True(house.Bays(1).Count() > 100);
    }

    [Theory]
    // (18 m wide and 36 m long is the least)
    [InlineData(30, 20, "no room for a ramp")]
    [InlineData(120, 15, "no room for a ramp")]
    public void An_outline_too_small_for_a_ramp_stays_as_it_is(double wide, double deep, string why) => Assert.StartsWith(why, Of(Park(wide, deep)).Why);

    [Fact]
    public void Without_a_street_beside_it_there_is_no_way_in()
    {
        Assert.Null(Of(Park(100, 50), [Street(-60)]).House);
        // nor from a bridge over it, nor from one the public does not drive on
        Assert.Null(Of(Park(100, 50), [Street() with { Bridge = true, Layer = 1 }]).House);
        Assert.Null(ParkHouses.Of(Park(100, 50), [Street()], _ => false, _ => 0, [], new(0, 500)).House);
    }

    [Fact]
    public void Open_lots_and_garages_are_none()
    {
        Assert.Null(Of(Park(100, 50, levels: 1)).House);
        Assert.Null(Of(new SiteCarPark { Area = Park(100, 50).Area, Levels = 3, Underground = true }).House);
    }

    [Fact]
    public void As_many_decks_as_fit_under_the_surveys_roof()
    {
        var park = Park(100, 50, levels: 12);
        var (house, _) = Of(park, solids: Box(1, 1, 99, 49, 15));
        Assert.NotNull(house);
        Assert.Equal(6, house.Floors);
        Assert.Single(house.Solids);
        Assert.Empty(house.Towers);
        Assert.Null(Of(park, solids: Box(1, 1, 99, 49, 2)).House);
    }

    [Fact]
    public void A_stair_tower_stays_and_the_stairs_are_beside_it()
    {
        var park = Park(100, 50);
        var (house, _) = Of(park, solids: Box(94, 40, 100, 50, 14));
        Assert.NotNull(house);
        Sound(house, park.Area);
        Assert.Empty(house.Solids);
        Assert.Single(house.Towers);
        Assert.DoesNotContain(house.Bays(1), b => b.At.X > 92.5 && b.At.Y > 38);
        Assert.InRange(house.At(house.StairU + 2.5, house.StairV + 2.5).DistanceTo(new(97, 45)), 0, 25);
    }

    [Fact]
    public void The_ground_floor_lies_where_a_car_can_drive_in()
    {
        // the ground of the house lies 3 m over the street
        var (house, why) = Of(Park(100, 50), ground: p => p.Y < -3 ? 0 : 3);
        Assert.True(house != null, why);
        Assert.InRange(house.Base, 0.1, 1.5);
    }

    [Fact]
    public void A_house_is_the_same_read_back()
    {
        var site = PlannedTerminals.OwnSite("LSGG");
        site.Landside.CarParks[0].House = Of(Park(100, 50)).House;
        var back = AirportSite.FromJson(site.ToJson()).Landside.CarParks[0].House!;
        Assert.Equal(site.Landside.CarParks[0].House!.Bays(0), back.Bays(0));
        Assert.Equal(site.Landside.CarParks[0].House!.At(3, 4), back.At(3, 4));
        Assert.All(site.Landside.CarParks.Skip(1), p => Assert.Null(p.House));
    }

    /// <summary>Every car park of three airports that the map gives several floors: built, or the reason why not (the outlines and the roads, without the survey's solids and ground).</summary>
    [Theory]
    [InlineData("LSGG", "way/26163660", "way/577541171")]
    [InlineData("LSZH", "PA", "PB", "PC", "PF")]
    [InlineData("CYXU")]
    public void Every_house_of_three_airports_can_be_driven_into(string icao, params string[] built)
    {
        var site = PlannedTerminals.OwnSite(icao);
        var (near, _) = AirportRealSignsTests.Roads(icao);
        var reach = new StreetReach(site, near.Roads);
        var made = new List<string>();
        foreach (var park in site.Landside.CarParks.Where(p => p.Levels > 1 || p.Underground))
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var (house, why) = ParkHouses.Of(park, near.Roads, reach.Public, _ => double.NaN, [], SiteGeometry.Centroid(site.Terminals[0].Outline.Outer));
            output.WriteLine($"{icao} {park.Id} {park.Name}: {(house == null ? why : $"{house.Floors} floors of {house.Bays(1).Count()} bays, {house.Kept.Count} kept free, way in {house.Street.DistanceTo(house.Door):0} m from {house.Street}, {house.Columns.Count} columns")} ({clock.ElapsedMilliseconds} ms)");
            if (house == null) continue;
            made.Add(park.Id);
            Sound(house, park.Area);
        }
        Assert.Equal(built, made.Order(StringComparer.Ordinal));
    }
}
