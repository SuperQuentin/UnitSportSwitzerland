using Godot;
using UnitSport.Airports.Guards;
using UnitSport.Airports.People;
using UnitSport.Airports.Terminal;
using Xunit;
using Xunit.Abstractions;

namespace UnitSport.Tests;

/// <summary>What a terminal offers before security is used, and who stands at a counter is who the guards are called by (#3224). By what each plan has, never by how much.</summary>
public class AirportCrowdUseTests(ITestOutputHelper log)
{
    private const int Minute = CrowdFlight.Minute;

    public static IEnumerable<object[]> Terminals() => AirportCrowdTests.Terminals();

    private static int Used(CrowdPlan crowd, IEnumerable<CrowdSpot> spots, TerminalPlan plan, params CrowdAct[] acts)
    {
        var at = spots.Select(s => (plan.Levels[s.Level].Y, At: s.Seat ?? s.At)).ToList();
        return crowd.People.Count(p => p.Role == CrowdRole.Departs
            && Array.Exists(p.Track.Keys, k => acts.Contains(k.Act) && at.Exists(s => Math.Abs(s.Y - k.Y) < 0.05f && s.At.DistanceSquaredTo(new Vector2(k.X, k.Z)) < 0.0025f)));
    }

    [Theory]
    [MemberData(nameof(Terminals))]
    public void MachinesTicketOfficesAndSeatsBeforeSecurityAreUsed(string name)
    {
        var (plan, places, crowd) = AirportCrowdTests.For(name, 4, 12);
        int departs = crowd.People.Count(p => p.Role == CrowdRole.Departs);
        int kiosks = Used(crowd, places.Kiosks, plan, CrowdAct.Busy), tickets = Used(crowd, places.Tickets.Select(t => t.Spots[0]), plan, CrowdAct.Busy);
        var seats = places.LandSeats.Values.SelectMany(s => s).ToList();
        int sat = Used(crowd, seats, plan, CrowdAct.Sit);
        log.WriteLine($"{name}: of {departs} who leave {kiosks} at {places.Kiosks.Length} machines, {tickets} at {places.Tickets.Length} ticket desks, {sat} on {seats.Count} seats before security");
        if (places.ToSecurity < 0) return;
        if (plan.Of(AnchorKind.Kiosk).Any()) Assert.True(kiosks > 0, "nobody at the check-in machines");
        if (plan.Of(AnchorKind.TicketDesk).Any()) Assert.True(tickets > 0, "nobody at the ticket office");
        if (seats.Count > 0) Assert.True(sat > 0, "nobody sits before security");
    }

    [Theory]
    [MemberData(nameof(Terminals))]
    public void EveryCounterThatServesHasAClerk(string name)
    {
        var (plan, _, crowd) = AirportCrowdTests.For(name, 6, 8);
        foreach (var a in plan.Anchors.Where(a => a.Kind is AnchorKind.TicketDesk or AnchorKind.RentalDesk or AnchorKind.InfoDesk))
            Assert.True(Clerk(plan, crowd, a, 7 * 60 * Minute), $"{a.Kind} {a.Ref} has nobody");
    }

    /// <summary>The guards ask the same as the crowd shows: whoever would call one stands there.</summary>
    [Theory]
    [MemberData(nameof(Terminals))]
    public void OnlyACounterWithSomebodyCallsAGuard(string name)
    {
        var (plan, places, crowd) = AirportCrowdTests.For(name, 6, 10);
        var flights = AirportCrowdTests.FlightsOf(name, 10);
        int closed = 0, seen = 0;
        for (int t = 6 * 60 * Minute + 7 * Minute; t < 10 * 60 * Minute; t += 23 * Minute)
        {
            var eyes = GuardRules.Eyes(plan, flights, t).ToHashSet();
            foreach (var a in plan.Anchors.Where(a => a.Kind is AnchorKind.Desk or AnchorKind.GateDesk or AnchorKind.CustomsBench))
            {
                if (!eyes.Contains(a)) { closed++; continue; }
                seen++;
                Assert.True(Clerk(plan, crowd, a, t), $"{a.Kind} {a.Ref} at {t / Minute} min calls a guard and has nobody");
            }
        }
        log.WriteLine($"{name}: {seen} times somebody there, {closed} times not");
        Assert.True(plan.Of(AnchorKind.GateDesk).Count() + places.DeskCount == 0 || seen > 0 && closed > 0);
        Assert.Empty(GuardRules.Eyes(plan, [], 0));
    }

    private static bool Clerk(TerminalPlan plan, CrowdPlan crowd, TerminalAnchor a, int t) => crowd.People.Any(p =>
    {
        int h = 0;
        return p.Role == CrowdRole.Staff && p.Track.At(t, ref h, out var at) && Math.Abs(at.At.Y - plan.Levels[a.Level].Y) < 0.05f
            && a.Frame.In(new Vector2(at.At.X, at.At.Z)) is var q && Math.Abs(q.X) < a.W / 2 + 0.2f && Math.Abs(q.Y) < a.D / 2 + 0.6f;
    });
}
