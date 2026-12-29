using UnitSport.Player;
using UnitSport.Vehicles;
using Xunit;

namespace UnitSport.Tests;

/// <summary>What an industrial yard may hold (#3356).</summary>
public class YardFleetTests
{
    [Fact]
    public void AYardHoldsNoFarmMachine()
    {
        Assert.NotEmpty(YardFleet.Heavies);
        Assert.NotEmpty(YardFleet.Trailers);
        Assert.All(YardFleet.Heavies, k => Assert.False(HeavyCatalog.For((RideKind)k)!.Class is HeavyClass.FarmTractor or HeavyClass.Combine, HeavyCatalog.For((RideKind)k)!.Label));
        Assert.All(YardFleet.Trailers, c => Assert.False(TrailerCatalog.For(c)!.Farm, TrailerCatalog.For(c)!.Label));
    }

    [Fact]
    public void ATrailerIsAFarmsWhenItIsAnImplementOrHoldsAHarvest()
    {
        foreach (var t in TrailerCatalog.All)
            Assert.Equal(t.Body is TrailerBody.Plough or TrailerBody.SeedDrill or TrailerBody.Mower or TrailerBody.Tipper, t.Farm);
    }

    [Fact]
    public void AYardKeepsTheLorriesAndTheirTrailers()
    {
        Assert.Contains(YardFleet.Heavies, k => HeavyCatalog.For((RideKind)k)!.Class == HeavyClass.Tractor);
        Assert.Contains(YardFleet.Heavies, k => HeavyCatalog.For((RideKind)k)!.Class == HeavyClass.Rigid);
        // every trailer that is no farm's, at its three loads
        Assert.Equal(TrailerCatalog.All.Count(t => !t.Farm) * 3, YardFleet.Trailers.Length);
    }
}
