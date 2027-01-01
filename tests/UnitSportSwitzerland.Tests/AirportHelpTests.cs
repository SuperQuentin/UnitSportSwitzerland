using Godot;
using UnitSport.Airports.Info;
using UnitSport.Airports.Passenger;
using UnitSport.Airports.People;
using UnitSport.Airports.Terminal;
using Xunit;
using Xunit.Abstractions;

namespace UnitSport.Tests;

/// <summary>Passport control, the information desk and the room for prayer do something (#3296), by what each plan has.</summary>
public class AirportHelpTests(ITestOutputHelper log)
{
    public static IEnumerable<object[]> Terminals() => AirportCrowdTests.Terminals();

    private static TerminalWalk.Field? FromStreet(TerminalPlan plan, TerminalWalk walk) =>
        plan.Doors.Find(d => d.Kind == DoorKind.Entrance && d.To == TerminalDoor.Outside) is { } d ? walk.From(d.Level, d.At - d.Out * 1.1f) : null;

    [Theory]
    [MemberData(nameof(Terminals))]
    public void PassportControlIsToldUntilItIsPassedAndLooksOnce(string name)
    {
        var (plan, _, _) = AirportCrowdTests.For(name, 6, 7);
        if (!plan.Anchors.Exists(a => a.Kind == AnchorKind.Lane) || FromStreet(plan, new TerminalWalk(plan, lifts: false)) is not { } from) return;
        bool border = plan.Zones.Exists(z => z.Kind == ZoneKind.PassportOut);
        int abroad = 0, home = 0;
        foreach (var g in plan.Gates.Where(g => g.Door >= 0))
        {
            var door = plan.Doors[g.Door];
            var way = from.Path(door.Level, door.At - door.Out * 0.8f);
            Assert.True(way.Count > 1, $"{name} gate {g.Ref}");
            bool beyond = border && g.Side == Access.International;
            if (beyond) abroad++; else home++;
            int looks = 0, turns = 0;
            bool ahead = PassengerRules.BorderAhead(plan, way[0].Level, way[0].At, g.Stand);
            Assert.Equal(beyond, ahead);
            for (int i = 1; i < way.Count; i++)
            {
                if (way[i].Level != way[i - 1].Level) continue;
                int n = Math.Max(1, (int)(way[i].At.DistanceTo(way[i - 1].At) / 0.3f));
                for (int k = 1; k <= n; k++)
                {
                    Vector2 a = way[i - 1].At.Lerp(way[i].At, (k - 1f) / n), b = way[i - 1].At.Lerp(way[i].At, (float)k / n);
                    if (PassengerRules.IntoBooth(plan, way[i].Level, a, b) != null) looks++;
                    bool now = PassengerRules.BorderAhead(plan, way[i].Level, b, g.Stand);
                    if (now != ahead) turns++;
                    ahead = now;
                }
            }
            Assert.False(ahead, $"{name} gate {g.Ref}: passport control still ahead at the gate");
            Assert.True(turns == (beyond ? 1 : 0), $"{name} gate {g.Ref}: said otherwise {turns} times");
            if (beyond) Assert.True(looks == 1, $"{name} gate {g.Ref}: {looks} passports looked at");
        }
        log.WriteLine($"{name}: {abroad} gates beyond passport control, {home} not, {PassengerRules.BoothsOf(plan).Length} booths and e-gates");
    }

    [Fact]
    public void TheWayOnNamesPassportControlOnlyWhereItIsAhead()
    {
        Assert.Equal("Follow the signs to All gates, through Security and Passport control.", PassengerRules.WayOn(PassengerNext.Security, "", "", "", true));
        Assert.Equal("Follow the signs to All gates, through Security.", PassengerRules.WayOn(PassengerNext.Security, "", "", "", false));
        Assert.Equal("Follow the signs to gate E4, through Passport control. Boarding 14:20.", PassengerRules.WayOn(PassengerNext.GoToGate, "E4", "", "14:20", true));
        Assert.Equal("Follow the signs to gate A2. Boarding 14:20.", PassengerRules.WayOn(PassengerNext.GoToGate, "A2", "", "14:20", false));
        Assert.Equal("Your flight leaves behind Passport control. Watch the departures board: the gate shows at 13:40.", PassengerRules.WayOn(PassengerNext.WaitForGate, "", "13:40", "", true));
    }

    [Theory]
    [MemberData(nameof(Terminals))]
    public void TheDeskKnowsTheWayToWhatIsThere(string name)
    {
        var (plan, _, _) = AirportCrowdTests.For(name, 6, 7);
        var walk = new TerminalWalk(plan, lifts: false);
        DeskOutside[] outside = [new(DeskTopic.Station, 143), new(DeskTopic.Bus, 61)];
        foreach (var desk in plan.Of(AnchorKind.InfoDesk))
        {
            var at = desk.Frame.Out(new Vector2(0, desk.D / 2 + DeskTalk.Before));
            Assert.True(walk.Free(desk.Level, desk.Frame.Out(new Vector2(0, desk.D / 2 + 0.8f))), $"{name}: something stands before the desk");
            Assert.True(PassengerRules.CounterAt(plan, desk.Level, at) == desk, $"{name}: another counter is at hand before the desk");
            var talk = new DeskTalk(plan, walk, desk);
            var topics = talk.Topics(outside).ToList();
            foreach (var t in topics)
            {
                string said = talk.Say(t, outside);
                log.WriteLine($"{name}: {DeskTalk.Name(t)}: {said}");
                Assert.True(said.Length > 10 && said.EndsWith('.') && !said.Contains("NaN") && !said.Contains('∞'), said);
            }
            Assert.NotNull(talk.Street);
            Assert.Contains(DeskTopic.Station, topics);
            Assert.DoesNotContain(DeskTopic.Tram, topics);
            if (plan.Anchors.Exists(a => a.Kind == AnchorKind.Lane && plan.Zones[a.Zone].Land == plan.Zones[desk.Zone].Land)) Assert.Contains(DeskTopic.Security, topics);
            Assert.Equal("Your bag is checked in.", talk.Say(DeskTopic.Bags, outside, "Your bag is checked in."));
        }
    }

    [Theory]
    [InlineData(0, 20, "past this desk")]
    [InlineData(20, 0, "to your left")]
    [InlineData(-20, 0, "to your right")]
    [InlineData(0, -20, "behind you")]
    [InlineData(12, -12, "behind you to the left")]
    public void LeftAndRightAreThoseOfWhoLooksAtTheDesk(float x, float y, string side)
    {
        // (z grows toward whoever looks along it: with the eyes on +z, +x is at the left hand)
        var to = new Vector2(x, y);
        Assert.Equal(side, DeskTalk.Side(Vector2.Zero, new Vector2(0, 1), [(0, Vector2.Zero), (0, to)], to));
    }

    [Fact]
    public void AWayIsSaidInRoundNumbers()
    {
        Assert.Equal("10 m away, behind you", DeskTalk.Words(new DeskWay(11.2f, 0, "behind you")));
        Assert.Equal("60 m away, one floor up, to your left", DeskTalk.Words(new DeskWay(63, 1, "to your left")));
        Assert.Equal("120 m away, 2 floors down, to your left", DeskTalk.Words(new DeskWay(118, -2, "to your left")));
    }

    [Theory]
    [MemberData(nameof(Terminals))]
    public void SomeAskAtTheDeskAndNobodyWaitsInARoomForPrayer(string name)
    {
        var (plan, places, crowd) = AirportCrowdTests.For(name, 4, 12);
        int At(CrowdRole role, CrowdVisit[] desks) => crowd.People.Count(p => p.Role == role && Array.Exists(p.Track.Keys, k => k.Act == CrowdAct.Busy
            && Array.Exists(desks, d => Math.Abs(plan.Levels[d.Spots[0].Level].Y - k.Y) < 0.05f && d.Spots[0].At.DistanceSquaredTo(new Vector2(k.X, k.Z)) < 0.0025f)));
        int leave = At(CrowdRole.Departs, places.AsksOut), land = At(CrowdRole.Arrives, places.AsksIn);
        log.WriteLine($"{name}: {leave} who leave ask at {places.AsksOut.Length} desks, {land} who land at {places.AsksIn.Length}, {crowd.People.Length} people");
        if (places.AsksOut.Length > 0) Assert.True(leave > 0, "nobody asks the way before security");
        var rooms = plan.Zones.Where(z => z.Kind == ZoneKind.Prayer).ToList();
        foreach (var room in rooms.Where(z => z.Room is { W: >= 4.5f, D: >= 4 }))
        {
            var bench = Assert.Single(plan.Of(AnchorKind.Seat), a => a.Zone == room.Id);
            int free = TerminalSeats.Of(bench, places.Walk).Count();
            log.WriteLine($"{name}: a room for prayer, {room.Room!.Value.W} by {room.Room.Value.D} m, {free} seats");
            Assert.Equal(4, free);
            for (int x = -1; x <= 1; x += 2) for (int z = -1; z <= 1; z += 2) Assert.True(room.Holds(bench.Frame.Out(new Vector2(x * bench.W / 2, z * bench.D / 2))));
        }
        Assert.DoesNotContain(crowd.People, p => Array.Exists(p.Track.Keys, k => k.Act == CrowdAct.Sit && rooms.Exists(r => Math.Abs(plan.Levels[r.Level].Y - k.Y) < 0.05f && r.Holds(new Vector2(k.X, k.Z)))));
    }
}
