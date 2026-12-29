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

    [Fact]
    public void AYardsPullerOnlyHasATrailerItAccepts()
    {
        var into = new List<VehicleSlot>();
        // many big depots, over every puller and trailer a yard may hold
        for (int k = 0; k < 40; k++)
            DormantSlots.ForSite(new(2600, 1120), [new SiteYard($"2600_1120_{k}", 5, 100f + k * 20, 470f, 100f + k * 17, k * 0.3f, 80f, 60f)],
                [8], YardFleet.Heavies, YardFleet.Trailers, (int)RideKind.Trailer, YardFleet.Accepts, into);
        var coupled = into.Where(s => s.Train != 0 && s.KindId != (int)RideKind.Trailer).ToList();
        Assert.All(coupled, s => Assert.True(HeavyCatalog.For((RideKind)s.KindId)!.Accepts(TrailerCatalog.For(s.Train)!),
            $"{HeavyCatalog.For((RideKind)s.KindId)!.Label} with {TrailerCatalog.For(s.Train)!.Label}"));
        // and every puller that has a trailer in the yard's list is seen with one
        foreach (int kind in YardFleet.Heavies)
            Assert.Equal(YardFleet.Trailers.Any(c => HeavyCatalog.For((RideKind)kind)!.Accepts(TrailerCatalog.For(c)!)), coupled.Any(s => s.KindId == kind));
    }
}
