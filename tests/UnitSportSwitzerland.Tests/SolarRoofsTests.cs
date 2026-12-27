using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// The share of large flat roofs that carry a solar field, by rules profile (#2778): Switzerland's is the mesh builder's
/// old 7 in 10 to the building, Ontario's is rare (1 in 20).
/// </summary>
public class SolarRoofsTests
{
    // the mesh builder's pick before #2778, for every profile
    private static bool Before(int index, int tileCount) => (uint)(index * 2654435761u + tileCount) % 10 < 7;

    [Fact]
    public void SwitzerlandKeepsEveryBuildingsPanelsAsBefore()
    {
        var solar = RulesProfile.Switzerland.SolarRoofs;
        for (int count = 1; count < 300; count += 7)
            for (int i = 0; i < count; i++)
                Assert.Equal(Before(i, count), solar.Carries(i, count));
    }

    [Fact]
    public void OntarioPutsPanelsOnAboutOneLargeRoofInTwenty()
    {
        var solar = RulesProfile.Ontario.SolarRoofs;
        int with = 0, all = 0;
        for (int count = 1; count < 400; count += 3)
            for (int i = 0; i < count; i++, all++)
                if (solar.Carries(i, count)) with++;
        double share = (double)with / all;
        Assert.InRange(share, 0.04, 0.06);
    }

    [Fact]
    public void EveryProfileSaysItsShare()
    {
        Assert.Equal(0.7, RulesProfile.Switzerland.SolarRoofs.Share, 6);
        Assert.Equal(0.05, RulesProfile.Ontario.SolarRoofs.Share, 6);
    }
}
