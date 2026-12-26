using Godot;
using UnitSport.Airports.Passenger;
using UnitSport.Airports.People;
using UnitSport.Airports.Terminal;
using Xunit;

namespace UnitSport.Tests;

/// <summary>A passenger's arrival (#2935): border, bag, customs, street, each only where there is one.</summary>
public class ArrivalTests
{
    private static readonly TerminalPlan Geneva = PlannedTerminals.Airport("LSGG").Terminals.First(t => t.Plan != null && t.Plan.Anchors.Exists(a => a.Kind == AnchorKind.Belt)).Plan!;

    private static PassengerRecord Arrived(bool border, bool bag) => new()
    {
        Step = PassengerStep.Arrived, Airport = "TSTA", City = "Geneva", Trip = new PassengerTrip { Airport = "LSGG", Border = border, Belt = 3 },
        Held = bag ? [new HeldThing("t", HeldKind.Bag, "TSTA", [new HeldStack("HikingPack", 1)])] : [],
    };

    private static TerminalZone? Zone(ZoneKind kind) => Geneva.Zones.Find(z => z.Kind == kind);

    [Fact]
    public void TheStopsComeInTheOrderOneWalksThem()
    {
        var (reclaim, customs, gate) = (Zone(ZoneKind.Reclaim), Zone(ZoneKind.Customs), Geneva.Zones.First(z => z.Access is Access.Airside or Access.International));
        Assert.NotNull(reclaim);
        var r = Arrived(border: Zone(ZoneKind.PassportIn) != null, bag: true);
        if (r.Trip!.Border) Assert.Equal(ArrivalStop.Border, ArrivalRules.Next(r, Geneva, gate, false));
        Assert.Equal(ArrivalStop.BagWaits, ArrivalRules.Next(r, Geneva, reclaim, false));
        Assert.Equal(ArrivalStop.BagIsHere, ArrivalRules.Next(r, Geneva, reclaim, true));
        r.Held.Clear();
        Assert.Equal(ArrivalStop.Exit, ArrivalRules.Next(r, Geneva, reclaim, false));
        if (customs != null) Assert.Equal(ArrivalStop.Customs, ArrivalRules.Next(r, Geneva, customs, false));
        Assert.Equal(ArrivalStop.Exit, ArrivalRules.Next(Arrived(false, false), Geneva, gate, false));
        Assert.Equal(ArrivalStop.BagWaits, ArrivalRules.Next(Arrived(false, true), Geneva, gate, false));
        Assert.Equal(ArrivalStop.None, ArrivalRules.Next(new PassengerRecord(), Geneva, gate, false));
    }

    [Theory]
    [InlineData("LSZH")]
    [InlineData("LSGG")]
    public void WhoLandsAtADockIsSentToItsTerminalForTheBag(string code)
    {
        var plans = PlannedTerminals.Airport(code).Terminals.Where(t => t.Plan is { Stations.Count: > 0 }).Select(t => t.Plan!).ToList();
        var docks = plans.Where(p => p.Role == TerminalRole.Satellite).ToList();
        Assert.NotEmpty(docks);
        foreach (var dock in docks)
        {
            Assert.Equal(ArrivalStop.Cabin, ArrivalRules.Next(Arrived(true, true), dock, dock.Zones[0], false));
            Assert.Contains("cabin", ArrivalRules.Say(ArrivalStop.Cabin, ArrivalStop.None, "Zurich", 0), StringComparison.Ordinal);
        }
        // and there is a belt where the cabins go
        Assert.All(plans.Where(p => p.Role == TerminalRole.Main), p => Assert.NotEmpty(ArrivalRules.Belts(p)));
    }

    [Fact]
    public void ItIsOverInTheStreet()
    {
        var r = Arrived(true, true);
        Assert.False(ArrivalRules.Over(r, PassengerPlace.Airside));
        Assert.False(ArrivalRules.Over(r, PassengerPlace.Unknown));
        Assert.True(ArrivalRules.Over(r, PassengerPlace.Landside));
        Assert.True(ArrivalRules.Over(r, PassengerPlace.Away));
        r.Step = PassengerStep.CheckedIn;
        Assert.False(ArrivalRules.Over(r, PassengerPlace.Landside));
        Assert.False(ArrivalRules.Over(r, PassengerPlace.Away));
    }

    [Fact]
    public void ABagComesOutOfTheHoodAndGoesRoundOnItsBelt()
    {
        var belts = ArrivalRules.Belts(Geneva);
        Assert.Equal(belts.Count, belts.Select(b => b.Number).Distinct().Count());
        Assert.Equal(belts[0].Number, ArrivalRules.BeltOf(belts, 0));
        Assert.Equal(belts[0].Number, ArrivalRules.BeltOf(belts, belts.Count + 1));
        Assert.Equal(0, ArrivalRules.BeltOf([], 3));
        const double clock = 1_900_000_000;
        foreach (var belt in belts)
        {
            var bag = ArrivalRules.Put("t", "x", belt, "HikingPack", clock);
            Assert.True(ArrivalRules.Where(bag, belt, clock).At.DistanceTo(belt.Point(belt.Mouth.Along).At) < 0.05f);
            var later = ArrivalRules.Where(bag, belt, clock + 2).At;
            Assert.InRange(later.DistanceTo(ArrivalRules.Where(bag, belt, clock).At), 0.5f, 1.0f);
            Assert.True(ArrivalRules.Where(bag, belt, clock + belt.Round / CrowdBelt.Speed).At.DistanceTo(ArrivalRules.Where(bag, belt, clock).At) < 0.05f);
            var a = belt.Anchor;
            Assert.True(ArrivalRules.At(belt, a.Level, a.Frame.Out(new Vector2(a.W / 2 + 1, 0))));
            Assert.False(ArrivalRules.At(belt, a.Level, a.Frame.Out(new Vector2(a.W / 2 + 4, 0))));
        }
    }

    [Fact]
    public void WhatIsSaid()
    {
        Assert.Equal("Welcome to Geneva. Follow the signs to Passport control.", ArrivalRules.Say(ArrivalStop.Border, ArrivalStop.None, "Geneva", 3));
        Assert.Equal("Your passport is checked. Your bag comes on belt 3: follow the signs to Baggage reclaim.", ArrivalRules.Say(ArrivalStop.BagWaits, ArrivalStop.Border, "Geneva", 3));
        Assert.Equal("Your bag is on belt 3.", ArrivalRules.Say(ArrivalStop.BagIsHere, ArrivalStop.BagWaits, "Geneva", 3));
    }
}
