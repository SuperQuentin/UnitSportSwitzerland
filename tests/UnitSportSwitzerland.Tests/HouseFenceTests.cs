using Godot;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Village;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Garden fences only before houses (#3557): the frontage by the building behind it, a block of flats a low hedge at most, an estate's
/// block and a building with a shop front or a venue none, and on a made-up village street a row of blocks with shops gets no fence while
/// a row of houses keeps theirs.
/// </summary>
public sealed class HouseFenceTests
{
    private static readonly TileId Tile = new(2550, 1160);
    private static readonly DressKind[] Fronts = [DressKind.Hedge, DressKind.PicketFence, DressKind.RailFence, DressKind.StoneWall, DressKind.WallFence];

    [Fact]
    public void AHouseKeepsItsRegionsFrontage()
    {
        for (float u = 0; u < 1; u += 0.01f)
        {
            Assert.Equal(VillagePlan.FrontKind(DressRegion.Plateau, u), VillagePlan.FrontFor(BuildingKind.House, false, false, DressRegion.Plateau, u));
            Assert.Equal(VillagePlan.FrontKind(DressRegion.Jura, u), VillagePlan.FrontFor(BuildingKind.Other, false, false, DressRegion.Jura, u));
        }
    }

    [Fact]
    public void ABlockOfFlatsGetsAHedgeAtMost()
    {
        int hedges = 0;
        for (float u = 0; u < 1; u += 0.01f)
        {
            var k = VillagePlan.FrontFor(BuildingKind.Apartment, false, false, DressRegion.Plateau, u);
            Assert.True(k is null or DressKind.Hedge, $"{k} before a block at u {u}");
            if (k == DressKind.Hedge) hedges++;
        }
        Assert.True(hedges > 0);
    }

    [Theory]
    [InlineData(BuildingKind.Apartment, true, false)]
    [InlineData(BuildingKind.Apartment, false, true)]
    [InlineData(BuildingKind.House, false, true)]
    public void AnEstateOrAShopFrontGetsNone(BuildingKind kind, bool estate, bool shops)
    {
        for (float u = 0; u < 1; u += 0.01f) Assert.Null(VillagePlan.FrontFor(kind, estate, shops, DressRegion.Plateau, u));
    }

    /// <summary>A 16 x 12 m building with its middle at (x, z) and its door on the +Z side, toward a street south of it.</summary>
    private static (Building B, Plot Fp) Block(float x, float z, BuildingKind kind)
    {
        const float w = 16, d = 12, h = 15;
        float x0 = x - w / 2, x1 = x + w / 2, z0 = z - d / 2, z1 = z + d / 2;
        var b = new Building { Kind = kind, MinY = 0, MaxY = h, Triangles = [x0, h, z0, x1, h, z0, x1, h, z1, x0, h, z0, x1, h, z1, x0, h, z1] };
        return (b, new Plot(new Vector2(x, z), new Vector2(-1, 0), w, d, new Vector3(x, 0, z1), new Vector3(0, 0, 1), 1.0f));
    }

    private static List<DressItem> Street(BuildingKind kind, bool shops)
    {
        // ten buildings 30 m apart, their doors 8 m from the edge of a 6 m street at z 500
        var row = Enumerable.Range(0, 10).Select(i => Block(300 + i * 30, 500f - 3f - 8f - 6f, kind)).ToList();
        var roads = new RoadTile
        {
            Id = Tile,
            Segments = [new RoadSegment { Class = RoadClass.Minor, Surface = RoadSurface.Paved, Width = 6f, Points = [0, 0, 500, 1000, 0, 500] }],
        };
        var doors = row.Select((h, i) => new EdgeDoor(i, new Vector2(h.Fp.DoorAt.X, h.Fp.DoorAt.Z), new Vector2(0, 1), 0, 1.2f,
            Vehicle: false, Main: true, Linked: false, Shop: shops)).ToList();
        var input = new VillagePlan.VillageInput(Tile, new BuildingTile { Id = Tile, Buildings = row.Select(h => h.B).ToList() },
            row.Select(h => (Plot?)h.Fp).ToList(), roads, _ => 0f, "VD", DressRegion.Plateau) { Doors = doors };
        return VillagePlan.Plan(input).Where(i => Fronts.Contains(i.Kind)).ToList();
    }

    [Fact]
    public void ARowOfShopsGetsNoFenceAndARowOfHousesKeepsTheirs()
    {
        Assert.NotEmpty(Street(BuildingKind.House, shops: false));
        Assert.Empty(Street(BuildingKind.Apartment, shops: true));
        Assert.All(Street(BuildingKind.Apartment, shops: false), f => Assert.Equal(DressKind.Hedge, f.Kind));
    }
}
