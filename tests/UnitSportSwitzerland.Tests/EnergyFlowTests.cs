using UnitSport.World.Energy;
using Xunit;

namespace UnitSport.Tests;

public class EnergyFlowTests
{
    private static EnergyState State(float solar = 0, float from = 0, float house = 1, float grid = 0) =>
        new(solar, 0f, from, house, grid, 0.5f, 1f, 0f);

    [Fact]
    public void TheTrunkTakesTheColourOfItsBiggestSource()
    {
        Assert.Equal(PowerSource.Sun, EnergyFlow.HouseSource(State(solar: 1f, from: 0.2f)));
        Assert.Equal(PowerSource.Battery, EnergyFlow.HouseSource(State(solar: 0.1f, from: 0.8f)));
        Assert.Equal(PowerSource.Grid, EnergyFlow.HouseSource(State(grid: 0.5f)));
        Assert.Equal(PowerSource.None, EnergyFlow.HouseSource(State()));
        Assert.Equal(PowerSource.None, EnergyFlow.HouseSource(State(solar: 1f, house: 0f)));
    }

    [Fact]
    public void TheGridLineRunsOutWhileTheSurplusIsSold()
    {
        Assert.Equal((0.5f, false), EnergyFlow.GridFlow(State(grid: 0.5f)));
        Assert.Equal((1f, true), EnergyFlow.GridFlow(State() with { ToGrid = 1f }));
        Assert.Equal((0f, false), EnergyFlow.GridFlow(State()));
        // selling is not a source of the house
        Assert.Equal(PowerSource.None, EnergyFlow.HouseSource(State() with { ToGrid = 1f }));
    }

    [Fact]
    public void BeadsDependOnTheTimeAlone()
    {
        Assert.Equal(EnergyFlow.BeadPhase(12.34), EnergyFlow.BeadPhase(12.34));
        Assert.InRange(EnergyFlow.BeadPhase(3600.5), 0f, EnergyFlow.BeadSpacing);
        Assert.Equal(0.008f, EnergyFlow.BeadPhase(0.1), 4);
    }

    [Theory]
    [InlineData(0f, 0)]
    [InlineData(0.02f, 1)]
    [InlineData(0.6f, 3)]
    [InlineData(0.8f, 4)]
    [InlineData(1f, 5)]
    public void TheBatteryBarsFollowTheCharge(float charge, int bars) => Assert.Equal(bars, EnergyFlow.Bars(charge));
}
