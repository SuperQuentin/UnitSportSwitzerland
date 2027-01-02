using UnitSport.Adventure.Together;
using UnitSport.Items;
using UnitSport.Player;
using Xunit;

namespace UnitSport.Tests;

public class TerrainScanTests
{
    private static double Up(double degrees) => Math.Cos(degrees * Math.PI / 180);

    [Theory]
    [InlineData(0, 0, 0, ScanClass.Easy)]
    [InlineData(35, 35, 0, ScanClass.Easy)]
    [InlineData(45, 45, 0, ScanClass.Steep)]
    [InlineData(60, 45, 0, ScanClass.Steep)]     // one steep facet in a hillside does not slide you
    [InlineData(30, 45, 0, ScanClass.Steep)]
    [InlineData(55, 55, 0, ScanClass.TooSteep)]
    [InlineData(30, 60, 0, ScanClass.Steep)]     // nor does a cliff beside flat ground
    [InlineData(70, 20, 0, ScanClass.TooSteep)]  // a wall
    [InlineData(0, 0, 1.0, ScanClass.Easy)]      // waded
    [InlineData(0, 0, 2.0, ScanClass.DeepWater)]
    [InlineData(60, 60, 2.0, ScanClass.DeepWater)]
    public void Classify_FollowsTheWalk(double facet, double average, double water, ScanClass expected) =>
        Assert.Equal(expected, TerrainScan.Classify(Up(facet), Up(average), water));

    [Fact]
    public void TheLimitsAreTheWalksOwn()
    {
        double stand = WalkRules.StandMaxDeg, climb = WalkRules.SlowestClimbDeg;
        Assert.Equal(ScanClass.TooSteep, TerrainScan.Classify(Up(stand + 0.1), Up(stand + 0.1), 0));
        Assert.Equal(ScanClass.Steep, TerrainScan.Classify(Up(stand - 0.1), Up(stand - 0.1), 0));
        Assert.Equal(ScanClass.Easy, TerrainScan.Classify(Up(climb - 0.1), Up(climb - 0.1), 0));
        Assert.Equal(ScanClass.Steep, TerrainScan.Classify(Up(climb + 0.1), Up(climb + 0.1), 0));
        Assert.Equal(WalkRules.MaxClimbSlowdown, WalkRules.ClimbPace((float)Math.Sin(climb * Math.PI / 180)), 3);
        Assert.Equal(ScanClass.DeepWater, TerrainScan.Classify(1, 1, Wading.SwimEnter + 0.01));
        Assert.Equal(ScanClass.Easy, TerrainScan.Classify(1, 1, Wading.SwimEnter - 0.01));
    }

    [Fact]
    public void NormalY_IsTheSlopesCosine()
    {
        // 45 degrees rising east: 2 m higher 2 m east than at the middle
        Assert.Equal(Up(45), TerrainScan.NormalY(-2, 2, 0, 0, 2), 6);
        Assert.Equal(1.0, TerrainScan.NormalY(5, 5, 5, 5, 2), 6);
    }

    [Fact]
    public void Points_AreInReach_NearestFirst_AndFixedToTheGround()
    {
        double e = 2_600_000.7, n = 1_100_000.3;
        var points = TerrainScan.Points(e, n);
        Assert.InRange(points.Count, 1000, 2600);
        Assert.All(points, p => Assert.InRange(p.Distance, 0f, (float)TerrainScan.Radius + 0.01f));
        Assert.True(points.Zip(points.Skip(1)).All(p => p.First.Distance <= p.Second.Distance));
        foreach (var p in points.Where(p => !p.Strip))
        {
            double pe = e + p.East, pn = n + p.North;
            Assert.Equal(0, Math.IEEERemainder(pe, TerrainScan.NearStep), 3);
            Assert.Equal(0, Math.IEEERemainder(pn, TerrainScan.NearStep), 3);
        }
        foreach (var p in points.Where(p => p.Strip))
            Assert.True(Crevasses.At(e + p.East, n + p.North), "a strip's point lies on a crevasse");
        Assert.Contains(points, p => p.Strip);
    }
}
