using UnitSport.Airports.Terminal;
using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSport.Tests;

/// <summary>An airport's terminals as one (#2965): who waits where for a bus, and where a dock's passengers check in.</summary>
public class TerminalAirportTests
{
    [Fact]
    public void Remote_stands_are_shared_by_the_terminals_with_bus_gates()
    {
        var made = PlannedTerminals.Airport("LSZH").Terminals;
        var site = made[0].Place.Site;
        var served = made.SelectMany(t => t.Place.Input.Stands.Select(s => (s.Ref, t.Place.Terminal.Id, s.Contact))).ToList();
        Assert.Equal(served.Count, served.Select(s => s.Ref).Distinct().Count());
        int remote = served.Count(s => !s.Contact);
        var bus = site.Gates.Where(g => g.Stand == null).GroupBy(g => g.Terminal).ToDictionary(g => g.Key, g => g.Count());
        int all = bus.Values.Sum();
        Assert.True(remote > 20 && bus.Count > 3);
        foreach (var t in made)
        {
            int mine = served.Count(s => !s.Contact && s.Id == t.Place.Terminal.Id), gates = bus.GetValueOrDefault(t.Place.Terminal.Id);
            // no more than its part of them, and none left out
            Assert.InRange(mine, gates > 0 ? remote * gates / all / 2 : 0, gates > 0 ? remote * gates / all + 1 : remote / 4);
        }
        // where people check in somebody flies: Terminal 1 too, which has no gate mapped (Terminal 2's hall for the buses has no wall to the apron)
        Assert.NotEmpty(made.Single(t => t.Place.Terminal.Id == "A").Plan!.Gates);
    }

    [Fact]
    public void A_dock_without_a_street_sends_its_passengers_through_the_terminals_that_have_one()
    {
        var made = PlannedTerminals.Airport("LSZH").Terminals;
        float docks = made.Where(t => t.Place.Input.Role == TerminalRole.Satellite).Sum(t => t.Place.Input.Stands.Sum(s => TerminalNorms.Passengers(s.Seats)));
        var mains = made.Where(t => t.Place.Input.Role == TerminalRole.Main).ToList();
        Assert.True(docks > 5000);
        Assert.Equal(docks, mains.Sum(t => t.Place.Input.Through), docks * 0.01f);
        Assert.All(made.Except(mains), t => Assert.Equal(0, t.Place.Input.Through));
        // an airport of one terminal has nobody else's
        Assert.All(PlannedTerminals.Airport("CYXU").Terminals, t => Assert.Equal(0, t.Place.Input.Through));
    }

    [Theory]
    [InlineData("LSZH")]
    [InlineData("LSGG")]
    [InlineData("CYXU")]
    public void No_room_stands_before_a_gate_and_a_kiosk_building_has_no_duty_free(string code)
    {
        foreach (var t in PlannedTerminals.Airport(code).Terminals)
        {
            if (t.Plan is not { } plan) continue;
            foreach (var door in plan.Doors.Where(d => d.Kind is DoorKind.Gate or DoorKind.Apron))
                Assert.DoesNotContain(plan.Zones, z => !z.IsHall && !z.Patch && z.Level == door.Level && z.Holds(door.At - door.Out * 1.5f));
            // and a door to the outside is not one into another part of the building
            foreach (var door in plan.Doors.Where(d => d.To == TerminalDoor.Outside && d.Kind != DoorKind.Opening))
                Assert.False(plan.Outline.Contains(door.At + door.Out * 0.5f), $"{code} {t.Place.Terminal.Id}: {door.Kind} {door.Ref} at {door.At} opens into the building");
            if (t.Place.Input.Role == TerminalRole.Satellite && plan.Outline.Area < 2500) Assert.DoesNotContain(plan.Zones, z => z.Kind == ZoneKind.DutyFree);
        }
    }
}
