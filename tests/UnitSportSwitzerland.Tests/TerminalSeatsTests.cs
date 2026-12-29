using Godot;
using UnitSport.Airports.Terminal;
using Xunit;
using Xunit.Abstractions;

namespace UnitSport.Tests;

/// <summary>The seats of a terminal as a player and a bot find them (#3255): the crowd's, by the same description.</summary>
public class TerminalSeatsTests(ITestOutputHelper log)
{
    public static IEnumerable<object[]> Terminals() => AirportCrowdTests.Terminals();

    [Theory]
    [MemberData(nameof(Terminals))]
    public void EverySeatIsFoundFromTheFloorBeforeIt(string name)
    {
        var (plan, places, _) = AirportCrowdTests.For(name, 6, 7);
        var walk = places.Walk;
        var seats = new TerminalSeats(plan, walk);
        var all = plan.Of(AnchorKind.Seat).SelectMany(a => TerminalSeats.Of(a, walk)).ToList();
        log.WriteLine($"{name}: {seats.Count} seats of {plan.Of(AnchorKind.Seat).Count()} benches");
        Assert.True(seats.Count > 100 && seats.Count == all.Count, $"{seats.Count} and {all.Count}");
        foreach (var s in all)
        {
            Assert.Equal(s.Hip, seats.Nearest(s.Level, s.Hip, 0.2f, _ => true)?.Hip);
            // standing before it, as a chair is reached: it, or one of a bench at right angles as near
            var found = seats.Nearest(s.Level, s.Stand, 1.1f, _ => true);
            Assert.True(found is { } f && f.Hip.DistanceTo(s.Stand) < s.Hip.DistanceTo(s.Stand) + 0.01f, $"{s} gave {found}");
            // taken: another, never the same
            Assert.NotEqual(s.Hip, seats.Nearest(s.Level, s.Stand, 1.1f, o => o.Hip != s.Hip)?.Hip);
            // looks away from its bench
            Assert.True(new Vector2(MathF.Sin(s.Yaw), MathF.Cos(s.Yaw)).Dot((s.Stand - s.Hip).Normalized()) > 0.99f);
        }
    }
}
