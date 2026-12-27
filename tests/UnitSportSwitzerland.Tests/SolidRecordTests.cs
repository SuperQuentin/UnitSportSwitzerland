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
        // a garage under the roof tells a garage filed as the house next door
        var garage = new GwrPoint(4, 3, 3, 1242, 1980, 1, null, 370);
        Assert.Same(garage, SolidRecord.Of([.. Box(0, 0, 40, 5, 400, 403), .. Box(0, 5, 5, 40, 400, 403)], neighbour, [neighbour, garage]));
        // but a depot in a corner does not take a block's windows (Avenue Giuseppe-Motta 14bis, 30 m high)
        var depot = new GwrPoint(5, 5, 5, 1252, null, 1, null, 60);
        Assert.Same(neighbour, SolidRecord.Of(ell, neighbour, [neighbour, depot]));
    }
}
