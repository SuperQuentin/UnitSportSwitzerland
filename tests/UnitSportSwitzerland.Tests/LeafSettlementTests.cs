using UnitSport.Terrain.Format;
using UnitSport.World;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// (#2709) The walkers' settlement classes on the earth world come from a leaf's own buildings, in its anchor frame: the same
/// classes and footprints as the flat map gives its stand-in tile, whatever else is loaded.
/// </summary>
public class LeafSettlementTests
{
    /// <summary>A village round the anchor: rows of 12 x 10 m houses, two storeys, along a street at z = 0, in the anchor frame.</summary>
    private static BuildingTile Village(float cx = 0f, int houses = 14)
    {
        var list = new List<Building>();
        for (int i = 0; i < houses; i++)
            foreach (float side in new[] { -14f, 14f })
                list.Add(Copy(ConstructionSiteTests.Box(cx - houses * 9f + i * 18f, side, 12f, 10f, 7f, 2, kind: BuildingKind.House), 0f, (ushort)1890));
        return new BuildingTile { Id = default, Buildings = list };
    }

    private static BuildingTile Shifted(BuildingTile leaf)
    {
        var list = leaf.Buildings.Select(b => Copy(b, LeafSettlement.StandInOffset, b.YearBuilt)).ToList();
        return new BuildingTile { Id = default, Buildings = list };
    }

    private static Building Copy(Building b, float shift, ushort year)
    {
        var t = (float[])b.Triangles.Clone();
        for (int k = 0; k + 2 < t.Length; k += 3) { t[k] += shift; t[k + 2] += shift; }
        return new Building { Kind = b.Kind, Egid = b.Egid, YearBuilt = year, Floors = b.Floors, MinY = b.MinY, MaxY = b.MaxY, Triangles = t };
    }

    [Fact]
    public void A_leaf_reads_as_the_flat_map_of_its_buildings_laid_in_a_tile()
    {
        var leaf = Village();
        var place = LeafSettlement.Of(Shifted(leaf));
        var flat = SettlementMap.Of(Shifted(leaf));
        int built = 0;
        for (float x = -290; x <= 290; x += 12.5f)
            for (float z = -290; z <= 290; z += 12.5f)
            {
                var c = place.At(x, z);
                Assert.Equal(flat.At(x + LeafSettlement.StandInOffset, z + LeafSettlement.StandInOffset), c);
                if (c != SettlementClass.OpenCountry) built++;
            }
        Assert.True(built > 0, "the village reads as built somewhere");
        Assert.Equal(SettlementClass.OpenCountry, place.At(280, 280));
    }

    [Fact]
    public void The_same_leaf_gives_the_same_classes_every_time_and_a_bare_leaf_is_open_country()
    {
        var a = LeafSettlement.Of(Shifted(Village()));
        var b = LeafSettlement.Of(Shifted(Village()));
        for (float x = -200; x <= 200; x += 25)
            Assert.Equal(a.At(x, 0), b.At(x, 0));
        Assert.Same(LeafSettlement.Open, LeafSettlement.Of(null));
        Assert.Same(LeafSettlement.Open, LeafSettlement.Of(new BuildingTile { Id = default, Buildings = new List<Building>() }));
        Assert.Equal(SettlementClass.OpenCountry, LeafSettlement.Open.At(0, 0));
        Assert.False(LeafSettlement.Open.Solid(0, 0));
    }

    [Fact]
    public void A_house_is_solid_and_the_street_between_the_rows_is_not()
    {
        var place = LeafSettlement.Of(Shifted(Village()));
        // the first house of the north row stands at x = -126, z = -14 (12 x 10 m)
        Assert.True(place.Solid(-126, -14));
        Assert.False(place.Solid(-126, 0));
        Assert.False(place.Solid(250, 250));
    }
}
