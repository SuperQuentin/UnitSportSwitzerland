using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Village ground (#2388): a village's town paving becomes yards (gravel, asphalt, grass) round its buildings and grass beyond;
/// a town keeps its paving; nothing else in the cover moves.
/// </summary>
public sealed class VillageGroundTests
{
    private static readonly TileId Tile = new(2550, 1160);

    private static Building Box(float x, float z, float w, float d, float h, BuildingKind kind)
    {
        float x0 = x - w / 2, x1 = x + w / 2, z0 = z - d / 2, z1 = z + d / 2;
        return new Building { Kind = kind, MinY = 0, MaxY = h, Triangles = [x0, h, z0, x1, h, z0, x1, h, z1, x0, h, z0, x1, h, z1, x0, h, z1] };
    }

    private static int I(int x, int z) => z * ChunkFormat.GridSize + x;

    /// <summary>A cover all open with a paved band 30 m wide along z 480-510 (the street and its "town paving").</summary>
    private static byte[] PavedBand()
    {
        int n = ChunkFormat.GridSize;
        var cover = new byte[n * n];
        for (int z = 480; z <= 510; z++)
            for (int x = 0; x < n; x++)
                cover[I(x, z)] = (byte)CoverClass.TownPaving;
        cover[I(10, 10)] = (byte)CoverClass.Forest;
        return cover;
    }

    [Fact]
    public void A_villages_paving_becomes_yards_by_its_houses_and_grass_beyond()
    {
        // twelve farmhouses 40 m apart north of the street, their walls 3 m off the paved band's edge: a village
        var houses = Enumerable.Range(0, 12).Select(i => Box(200 + i * 40, 470, 14, 12, 9, BuildingKind.House)).ToList();
        var tile = new BuildingTile { Id = Tile, Buildings = houses };
        var map = SettlementMap.For(tile, Tile);
        Assert.True(VillageGround.IsVillage(map.At(400, 495)), $"{map.At(400, 495)}");
        var cover = PavedBand();
        var after = VillageGround.Remap(cover, map, new FootprintGrid(tile), Tile);
        Assert.NotNull(after);
        Assert.DoesNotContain((byte)CoverClass.TownPaving, after!);
        // by the houses: yards of every kind along the row; far from any (x < 150): grass
        var yard = Enumerable.Range(190, 460).Select(x => (CoverClass)after![I(x, 481)]).ToHashSet();
        Assert.Contains(CoverClass.Gravel, yard);
        Assert.Contains(CoverClass.PavedArea, yard);
        Assert.All(Enumerable.Range(0, 140), x => Assert.Equal((byte)CoverClass.Open, after![I(x, 500)]));
        // the street's far side, 30 m from the houses: a verge
        Assert.Equal((byte)CoverClass.Open, after![I(400, 510)]);
        // nothing else changed, and the source cover is left as it was
        Assert.Equal((byte)CoverClass.Forest, after![I(10, 10)]);
        Assert.Equal((byte)CoverClass.TownPaving, cover[I(400, 500)]);
        // the same input, the same ground (every peer, every LOD)
        Assert.Equal(after, VillageGround.Remap(cover, map, new FootprintGrid(tile), Tile));
    }

    [Fact]
    public void A_town_keeps_its_paving()
    {
        // four-storey blocks of flats 26 m apart over the whole middle of the tile: a city
        var blocks = new List<Building>();
        for (int i = 0; i < 30; i++)
            for (int j = 0; j < 30; j++)
                if (Math.Abs(110 + j * 26 - 495) > 25)
                    blocks.Add(Box(110 + i * 26, 110 + j * 26, 20, 14, 16, BuildingKind.Apartment));
        var tile = new BuildingTile { Id = Tile, Buildings = blocks };
        var map = SettlementMap.For(tile, Tile);
        Assert.False(VillageGround.IsVillage(map.At(500, 495)), $"{map.At(500, 495)}");
        var after = VillageGround.Remap(PavedBand(), map, new FootprintGrid(tile), Tile);
        Assert.True(after is null || after[I(500, 495)] == (byte)CoverClass.TownPaving);
    }

    [Fact]
    public void No_paving_no_copy()
    {
        var cover = new byte[ChunkFormat.GridSize * ChunkFormat.GridSize];
        Assert.Same(cover, VillageGround.Apply(cover, null, Tile));
        Assert.Null(VillageGround.Apply(null, null, Tile));
    }
}
