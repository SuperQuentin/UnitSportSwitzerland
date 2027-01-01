using UnitSport.Terrain.Format;
using UnitSport.Tools.Preprocessor;
using Xunit;

namespace UnitSport.Tests;

/// <summary>#3104: which register building tells what a merged solid is.</summary>
public class SolidRecordTests
{
    // a box: four walls, a floor and a roof, as closed rings
    private static IEnumerable<double[]> Box(double x0, double y0, double x1, double y1, double z0, double z1)
    {
        double[] Flat(double z) => [x0, y0, z, x1, y0, z, x1, y1, z, x0, y1, z, x0, y0, z];
        double[] Wall(double ax, double ay, double bx, double by) => [ax, ay, z0, bx, by, z0, bx, by, z1, ax, ay, z1, ax, ay, z0];
        return [Flat(z0), Flat(z1), Wall(x0, y0, x1, y0), Wall(x1, y0, x1, y1), Wall(x1, y1, x0, y1), Wall(x0, y1, x0, y0)];
    }

    // Avenue Cardinal-Mermillod 36-40 in Carouge: the office block, 80 x 78 m and 33 m high, and the works beside it, in one solid
    private static readonly List<double[]> Carouge = [.. Box(0, 0, 80, 78, 378, 411), .. Box(80, 0, 200, 40, 378, 385)];
    private static readonly GwrPoint Offices = new(2034817, 40, 40, 1220, null, 9, null, 6221);
    private static readonly GwrPoint Depot = new(295093569, 100, 30, 1252, null, 1, null, 266);

    [Fact]
    public void An_office_block_filed_under_the_depot_beside_it_is_told_by_its_own_record()
    {
        Assert.Same(Offices, SolidRecord.Of(Carouge, Depot, [Depot, Offices]));
        Assert.Same(Offices, SolidRecord.Of(Carouge, Depot, [Offices, Depot]));
        Assert.Same(Offices, SolidRecord.Of(Carouge, Offices, [Offices, Depot]));
        // what the source names itself is not the register's to change
        Assert.Same(Depot, SolidRecord.Of(Carouge, Depot, [Depot, Offices], "Lagertank"));
    }

    [Fact]
    public void A_hall_with_a_small_office_stays_a_hall()
    {
        List<double[]> hall = [.. Box(0, 0, 60, 40, 400, 409)];
        var works = new GwrPoint(1, 30, 20, 1251, 1970, 1, null, 2000);
        var office = new GwrPoint(2, 55, 5, 1220, 1990, 3, null, 300);
        Assert.Same(works, SolidRecord.Of(hall, works, [works, office]));
        // and an office's windows never give way to the hall's blank wall
        Assert.Same(office, SolidRecord.Of(hall, office, [works, office]));
    }

    [Fact]
    public void A_garage_an_annex_and_a_wing_never_speak_for_a_block()
    {
        List<double[]> row = [.. Box(0, 0, 100, 12, 400, 415)];
        var home = new GwrPoint(1, 50, 6, 1122, 1960, 5, 10, 200);
        Assert.Same(home, SolidRecord.Of(row, home, [home, new(2, 20, 6, 1242, null, null, null, 4000), new(3, 80, 6, 1274, null, 5, null, 4000)]));
        Assert.Same(home, SolidRecord.Of(row, home, [home, new(4, 80, 6, 1230, 2000, 5, null, 290)]));   // under a third larger... and a quarter of the plan
        // storeys that do not fit the wall: the record is not of this block
        Assert.Same(home, SolidRecord.Of(row, home, [home, new(5, 80, 6, 1220, 2000, 12, null, 900)]));
    }

    [Fact]
    public void A_neighbours_record_or_a_demolished_one_gives_way_to_what_stands_under_the_roof()
    {
        // an L: the middle of its box is outside it, on the neighbour's point
        List<double[]> ell = [.. Box(0, 0, 40, 10, 400, 412), .. Box(0, 10, 10, 40, 400, 412)];
        var neighbour = new GwrPoint(1, 25, 25, 1110, 1950, 2, 1, 120);
        var own = new GwrPoint(2, 5, 5, 1122, 1980, 4, 12, 700);
        Assert.Same(own, SolidRecord.Of(ell, neighbour, [neighbour, own]));
        Assert.Same(neighbour, SolidRecord.Of(ell, neighbour, [neighbour]));   // nobody under the roof: as before
        var gone = own with { Egid = 3, E = 20, Standing = false };
        Assert.Same(own, SolidRecord.Of(ell, gone, [gone, own]));
        // a barn that fills the solid is a barn; the garage built where a house stood is not the house still drawn there
        var barn = new GwrPoint(4, 3, 3, 1271, 1980, null, null, 600);
        Assert.Same(barn, SolidRecord.Of(ell, neighbour, [neighbour, barn]));
        Assert.Same(neighbour, SolidRecord.Of(ell, neighbour, [neighbour, barn with { Gklas = 1242 }]));
        // but a depot in a corner does not take a block's windows (Avenue Giuseppe-Motta 14bis, 30 m high)
        var depot = new GwrPoint(5, 5, 5, 1252, null, 1, null, 60);
        Assert.Same(neighbour, SolidRecord.Of(ell, neighbour, [neighbour, depot]));
    }

    [Fact]
    public void Storeys_that_do_not_fit_the_whole_solid_are_left_to_the_game()
    {
        // a merged street down a slope, a tower at its top: the house's three storeys are not the solid's (Saillon, 57 m)
        List<double[]> street = [.. Box(0, 0, 40, 20, 400, 411), .. Box(40, 0, 50, 20, 400, 457)];
        var shop = new GwrPoint(1, 45, 10, 1230, null, null, null, 60);
        var house = new GwrPoint(2, 10, 10, 1122, 1900, 3, 6, 800);
        Assert.Equal(house with { Floors = null }, SolidRecord.Of(street, shop, [shop, house]));
        // of the same kind as the one that names it, it has nothing to add
        Assert.Same(shop, SolidRecord.Of(street, shop, [shop, house with { Gklas = 1230, Dwellings = null }]));
    }
    // #3151: an old house under a merged solid's roof keeps the solid old
    private static readonly List<double[]> Row = [.. Box(0, 0, 60, 12, 500, 512)];

    [Fact]
    public void The_oldest_dwelling_from_before_1919_under_the_roof_is_found()
    {
        var newer = new GwrPoint(1, 40, 6, 1110, 1940, 4, 1, 300);
        var dated = new GwrPoint(2, 10, 6, 1110, 1850, 2, 1, 80);
        var byPeriod = new GwrPoint(3, 20, 6, 1110, null, 2, 1, 80);
        var outside = new GwrPoint(4, 10, 30, 1110, 1700, 2, 1, 80);
        var barn = new GwrPoint(5, 50, 6, 1271, 1800, null, null, 100);
        var gone = new GwrPoint(6, 30, 6, 1110, 1750, 2, 1, 80, Standing: false);
        ushort Periods(uint egid) => egid == 3 ? SolidRecord.OldPeriod : (ushort)0;
        Assert.Same(dated, SolidRecord.OldestUnder(Row, [newer, byPeriod, dated, outside, barn, gone], Periods, out _));
        Assert.Same(byPeriod, SolidRecord.OldestUnder(Row, [newer, byPeriod, outside, barn, gone], Periods, out _));
        // only a newer house, a house outside the roof, a barn and a house that is gone: none
        Assert.Null(SolidRecord.OldestUnder(Row, [newer, outside, barn, gone], Periods, out _));
        // a period that is not the first one is no old house
        Assert.Null(SolidRecord.OldestUnder(Row, [newer, byPeriod], _ => 8014, out _));
        // the share: the old houses' footprint of all under the roof (300 + 80 + 80, the barn's 100 and nothing of the gone one)
        SolidRecord.OldestUnder(Row, [newer, dated, byPeriod, barn, gone], Periods, out var share);
        Assert.Equal(160.0 / 560, share, 3);
        // no areas: by count
        SolidRecord.OldestUnder(Row, [newer with { Area = null }, dated with { Area = null }], Periods, out share);
        Assert.Equal(0.5, share, 3);
    }

    [Fact]
    public void The_dwellings_are_those_of_every_standing_record_under_the_roof()
    {
        // #3305: a block of 25 flats and a small house in one solid, filed under the garage; not the house beside it, nor one that is gone
        List<double[]> row = [.. Box(0, 0, 60, 12, 400, 415)];
        var garage = new GwrPoint(1, 30, 6, 1242, null, null, null, 60);
        var flats = new GwrPoint(2, 10, 6, 1122, 1960, 5, 25, 300);
        var house = new GwrPoint(3, 50, 6, 1110, 1900, 2, 1, 80);
        var beside = new GwrPoint(4, 30, 13, 1110, 1900, 2, 4, 80);
        var gone = new GwrPoint(5, 40, 6, 1110, 1800, 2, 3, 80, Standing: false);
        Assert.Equal(26, SolidRecord.DwellingsUnder(row, [garage, flats, house, beside, gone]));
        Assert.Equal(0, SolidRecord.DwellingsUnder(row, [garage, beside]));
    }
}
