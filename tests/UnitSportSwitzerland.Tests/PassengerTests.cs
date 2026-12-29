using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Passenger;
using UnitSport.Airports.Terminal;
using UnitSport.Items;
using Xunit;

namespace UnitSport.Tests;

/// <summary>A player as a passenger (#2935): from the ticket to the seat, and what security holds always coming back.</summary>
public class PassengerTests
{
    private static readonly DateTime Leaves = new(2027, 7, 15, 14, 0, 0, DateTimeKind.Utc);
    private static readonly SeatPlan A320 = new(28, 3, 3), E175 = new(18, 2, 2);

    private static Flight Of(string id = "F1", bool cancelled = false, bool cargo = false, string? stand = "2", FlightDirection way = FlightDirection.Departure) => new()
    {
        Id = id, Direction = way, Callsign = "SWR1013", Airline = new AirlineInfo("SWR", "LX", "Swiss"), Number = "LX 1013", NumberInferred = false,
        Other = new AirportInfo("EDDL", "DUS", "Düsseldorf", "Düsseldorf", "DE", 51.3, 6.8), Aircraft = AircraftKind.Of("A320"), Cargo = cargo, Border = BorderSide.Open,
        Source = FlightSource.Recorded, Scheduled = Leaves, LocalScheduled = new TimeOnly(16, 0), Blocks = Leaves, Taxi = 10, Cancelled = cancelled, Stand = stand, Gate = "2",
    };

    private static DateTime Before(double minutes) => Leaves.AddMinutes(-minutes);
    private static readonly HashSet<int> None = [];

    private static PassengerRecord CheckedIn()
    {
        var r = new PassengerRecord();
        PassengerRules.Buy(r, "TSTA", Of());
        Assert.Equal(PassengerAnswer.Ok, PassengerRules.CheckIn(r, A320, None, false));
        return r;
    }

    [Fact]
    public void AFlightIsOfferedUntilItsGateCloses()
    {
        Assert.Equal(PassengerAnswer.Ok, PassengerRules.Offered(Of(), Before(120), A320));
        Assert.Equal(PassengerAnswer.Ok, PassengerRules.Offered(Of(), Before(8.1), A320));
        Assert.Equal(PassengerAnswer.GateClosed, PassengerRules.Offered(Of(), Before(8), A320));
        Assert.Equal(PassengerAnswer.Cancelled, PassengerRules.Offered(Of(cancelled: true), Before(60), A320));
        Assert.Equal(PassengerAnswer.SoldOut, PassengerRules.Offered(Of(), Before(60), null));
        Assert.Equal(PassengerAnswer.SoldOut, PassengerRules.Offered(Of(stand: null), Before(60), A320));
        Assert.Equal(PassengerAnswer.NoFlight, PassengerRules.Offered(Of(cargo: true), Before(60), A320));
        Assert.Equal(PassengerAnswer.NoFlight, PassengerRules.Offered(Of(way: FlightDirection.Arrival), Before(60), A320));
    }

    /// <summary>What one cannot have is on the list among the next few only, and never in the place of what one can (#3231).</summary>
    [Fact]
    public void TheListGoesOnToFlightsOneCanHave()
    {
        var board = new List<Flight>();
        for (int i = 0; i < 40; i++) board.Add(Of($"F{i}", stand: i % 2 == 0 ? null : "2"));
        var offers = PassengerRules.Choose(board, Before(100), 12, _ => A320);
        Assert.Equal(12, offers.Count);
        Assert.Equal(PassengerRules.Near / 2, offers.Count(o => o.Refused != PassengerAnswer.Ok));
        Assert.All(offers.Skip(PassengerRules.Near), o => Assert.Equal(PassengerAnswer.Ok, o.Refused));
        Assert.Equal(offers.Select(o => board.IndexOf(o.Flight)).Order(), offers.Select(o => board.IndexOf(o.Flight)));
    }

    [Fact]
    public void AnotherTimeAndAnotherGateAreToldOnce()
    {
        var f = Of();
        var late = f with { Blocks = Leaves.AddMinutes(35) };
        var news = new PassengerNews();
        Assert.Null(news.Look(f, "A2", Before(200)));
        // (a gate no board shows yet is no news, nor the first one)
        Assert.Null(news.Look(f, "A3", Before(190)));
        Assert.Null(news.Look(f, "A2", Before(70)));
        Assert.Equal("LX 1013 now leaves at 16:35, not 16:00.", news.Look(late, "A2", Leaves));
        Assert.Null(news.Look(late, "A2", Leaves));
        Assert.Equal("LX 1013 now leaves from gate B4, not A2.", news.Look(late, "B4", Leaves));
        Assert.Null(news.Look(late, null, Leaves));
        Assert.Null(news.Look(late, "B4", Leaves));
        // both at once, and back
        Assert.Equal("LX 1013 leaves on time after all, at 16:00, and from gate A2, not B4.", news.Look(f, "A2", Before(5)));
        // another ticket begins anew; a cancelled flight is told elsewhere
        Assert.Null(news.Look(late with { Id = "F2" }, "C1", Leaves));
        Assert.Null(news.Look(late with { Id = "F2", Cancelled = true }, "C2", Leaves));
        Assert.Null(news.Look(null, null, Leaves));
    }

    [Fact]
    public void APrintedPassSaysWhatCountsNow()
    {
        const string pass = "LX 1013|Düsseldorf|16:00|A2|12A";
        Assert.Equal("LX 1013 to Düsseldorf, 16:00, gate A2, seat 12A.", PassengerNews.ReadPass(pass, Of(), "A2", Before(60)));
        Assert.Equal("LX 1013 to Düsseldorf, 16:00 (now 16:35), gate A2 (now B4), seat 12A.", PassengerNews.ReadPass(pass, Of() with { Blocks = Leaves.AddMinutes(35) }, "B4", Leaves));
        Assert.Equal("LX 1013 to Düsseldorf, 16:00, gate B4, seat 12A.", PassengerNews.ReadPass("LX 1013|Düsseldorf|16:00| |12A", Of(), "B4", Before(60)));
        // an old pass, of another flight or without a journey, stays as printed
        Assert.Equal("LX 1013 to Düsseldorf, 16:00, gate A2, seat 12A.", PassengerNews.ReadPass(pass, Of() with { Number = "LX 7" }, "B4", Before(60)));
        Assert.Equal("LX 1013 to Düsseldorf, 16:00, gate A2, seat 12A.", PassengerNews.ReadPass(pass, null, null, Before(60)));
        Assert.Equal("Too crumpled to read.", PassengerNews.ReadPass("x", null, null, Before(60)));
    }

    [Fact]
    public void TheWholeWayFromTheTicketToTheSeat()
    {
        var r = new PassengerRecord();
        var f = Of();
        PassengerNext Next(PassengerPlace p, double before, bool gate = false, bool seated = false) => PassengerRules.Next(r, f, p, gate, seated, Before(before));
        Assert.Equal(PassengerNext.Ticket, Next(PassengerPlace.Landside, 100));
        Assert.Equal(PassengerAnswer.NoTicket, PassengerRules.CheckIn(r, A320, None, false));
        PassengerRules.Buy(r, "TSTA", f);
        Assert.Equal(("16:00", "LX 1013", "Düsseldorf"), (r.Time, r.Number, r.City));
        Assert.Equal(PassengerNext.CheckIn, Next(PassengerPlace.Landside, 100));
        Assert.Equal(PassengerAnswer.NoPass, PassengerRules.ReadPass(r, f, "2", "2", Before(20)));
        PassengerRules.CheckIn(r, A320, None, false);
        Assert.True(A320.Has(r.Seat) && A320.Window(r.Seat) && r.SeatName == A320.Name(r.Seat));
        Assert.Equal(PassengerNext.Security, Next(PassengerPlace.Landside, 100));
        Assert.Equal(PassengerNext.WaitForGate, Next(PassengerPlace.Airside, 100));
        Assert.Equal(PassengerNext.GoToGate, Next(PassengerPlace.Airside, 70));
        Assert.Equal(PassengerNext.WaitAtGate, Next(PassengerPlace.Airside, 70, gate: true));
        Assert.Equal(PassengerAnswer.NotBoarding, PassengerRules.ReadPass(r, f, "2", "2", Before(70)));
        Assert.Equal(PassengerNext.ShowPass, Next(PassengerPlace.Airside, 20, gate: true));
        Assert.Equal(PassengerAnswer.OtherGate, PassengerRules.ReadPass(r, f, "2", "3", Before(20)));
        Assert.Equal(PassengerAnswer.Ok, PassengerRules.ReadPass(r, f, "2", "2", Before(20)));
        Assert.Equal(PassengerStep.Boarded, r.Step);
        Assert.Equal(PassengerNext.GoAboard, Next(PassengerPlace.Airside, 7));
        Assert.Equal(PassengerNext.Sit, Next(PassengerPlace.Aboard, 7));
        Assert.Equal(PassengerNext.Fly, Next(PassengerPlace.Aboard, -5, seated: true));
    }

    [Fact]
    public void AMissedFlightEndsTheJourneyAndNothingElse()
    {
        var r = CheckedIn();
        Assert.False(PassengerRules.Missed(r, Of(), Before(9), false));
        Assert.True(PassengerRules.Missed(r, Of(), Before(7), false));
        Assert.False(PassengerRules.Missed(r, Of(), Before(-1), true));   // it flies with them, pass or no pass
        r.Step = PassengerStep.Boarded;
        Assert.False(PassengerRules.Missed(r, Of(), Before(7), false));
        Assert.True(PassengerRules.Missed(r, Of(), Before(0), false));
        Assert.True(PassengerRules.Missed(r, null, Before(60), false));
        Assert.True(PassengerRules.Missed(r, Of(cancelled: true), Before(60), false));
        r.Held.Add(new HeldThing("t", HeldKind.Bag, "TSTA", []));
        r.EndJourney();
        Assert.False(r.Travels);
        Assert.Single(r.Held);
        Assert.False(r.Empty);
    }

    [Fact]
    public void WhoeverIsAboardAsTheDoorsShutFliesWithOrWithoutThatTicket()
    {
        var trip = new PassengerTrip { Airport = "LSZH", Lat = 47.46, Lon = 8.55, Gate = "A71", Belt = 3, Due = 1e9 };
        var ticket = CheckedIn();
        int seat = ticket.Seat;
        PassengerRules.Depart(ticket, "TSTA", Of(), trip);
        Assert.Equal((PassengerStep.Flying, seat, trip), (ticket.Step, ticket.Seat, ticket.Trip));
        Assert.True(ticket.HasPass);
        // none, and another flight's: this one's number and city, no seat of it
        var none = new PassengerRecord();
        var wrong = CheckedIn();
        wrong.Held.Add(Kept(HeldKind.Bag));
        PassengerRules.Depart(none, "TSTA", Of(), trip);
        PassengerRules.Depart(wrong, "TSTA", Of("F2"), trip);
        Assert.Equal(("F1", "Düsseldorf", false), (none.Flight, none.City, none.HasPass));
        Assert.Equal(("F2", 0, true), (wrong.Flight, wrong.Seat, wrong.BagDropped));
        // under way nothing is missed, whatever the book says by now; there, one goes out
        Assert.False(PassengerRules.Missed(ticket, null, Before(-300), false));
        Assert.Equal(PassengerNext.Fly, PassengerRules.Next(ticket, null, PassengerPlace.Aboard, false, false, Before(-30)));
        var back = PassengerRecord.FromJson(ticket.ToJson())!;
        Assert.Equal((trip, PassengerStep.Flying), (back.Trip, back.Step));
        PassengerRules.Arrive(back);
        Assert.Equal(PassengerNext.GoOut, PassengerRules.Next(back, null, PassengerPlace.Airside, false, false, Before(-300)));
        PassengerRules.Arrive(none = new PassengerRecord());
        Assert.False(none.Travels);
        back.EndJourney();
        Assert.True(back is { Travels: false, Trip: null });
    }

    [Theory]
    [InlineData(28, 3, 3)]
    [InlineData(18, 2, 2)]
    public void EverySeatIsGivenOnceAndTheNameSaysWhichItIs(int rows, int left, int right)
    {
        var plan = new SeatPlan(rows, left, right);
        var taken = new HashSet<int>();
        for (int i = 0; i < plan.Count; i++)
        {
            int s = PassengerRules.FreeSeat(plan, taken, "F1");
            Assert.True(plan.Has(s) && taken.Add(s));
            if (i < rows * 2) Assert.True(plan.Window(s));
        }
        Assert.Equal(0, PassengerRules.FreeSeat(plan, taken, "F1"));
        Assert.Equal(plan.Count, taken.Select(plan.Name).Distinct().Count());
        Assert.False(plan.Has(0) || plan.Has(1) || plan.Has(2 + plan.Count));
        // asked for another seat again and again, one gets round the whole cabin
        var seen = new HashSet<int>();
        for (int i = 0, s = 0; i < plan.Count; i++) seen.Add(s = PassengerRules.FreeSeat(plan, None, "F1", s));
        Assert.Equal(plan.Count, seen.Count);
    }

    [Fact]
    public void SeatsAreNamedAsAirlinesDo()
    {
        Assert.Equal(["1A", "1B", "1C", "1D", "1E", "1F", "2A"], Enumerable.Range(2, 7).Select(A320.Name));
        Assert.Equal(["1A", "1C", "1D", "1F", "2A"], Enumerable.Range(2, 5).Select(E175.Name));
        Assert.True(A320.Aisle(4) && A320.Aisle(5) && !A320.Aisle(3));
    }

    [Fact]
    public void AFullCabinKeepsTheSeatOneHas()
    {
        var r = CheckedIn();
        int had = r.Seat;
        var full = Enumerable.Range(SeatPlan.First, A320.Count).ToHashSet();
        Assert.Equal(PassengerAnswer.Ok, PassengerRules.CheckIn(r, A320, full, another: true));
        Assert.Equal(had, r.Seat);
        Assert.Equal(PassengerAnswer.Ok, PassengerRules.CheckIn(r, A320, None, another: true));
        Assert.NotEqual(had, r.Seat);
        var late = new PassengerRecord();
        PassengerRules.Buy(late, "TSTA", Of());
        Assert.Equal(PassengerAnswer.Full, PassengerRules.CheckIn(late, A320, full, false));
        Assert.Equal(PassengerStep.Ticket, late.Step);
    }

    // ---- what is held ----------------------------------------------------------------------------------------------------------

    private static HeldThing Kept(HeldKind kind) => new("t", kind, "TSTA", [new("Pistol", 1, "K7QM-3XPD-R94T")]);

    [Fact]
    public void WeaponsStayWhileOneIsPastSecurityAndComeBackOnEveryWayOut()
    {
        foreach (var inside in new[] { PassengerPlace.Airside, PassengerPlace.Apron, PassengerPlace.Aboard, PassengerPlace.Unknown })
            Assert.False(PassengerRules.Returns(Kept(HeldKind.Weapons), inside, "TSTA", dead: false, travels: true));
        // out by the street, or another way than one came; gone (a teleport, another airport, a flight); dead
        Assert.True(PassengerRules.Returns(Kept(HeldKind.Weapons), PassengerPlace.Landside, "TSTA", false, true));
        Assert.True(PassengerRules.Returns(Kept(HeldKind.Weapons), PassengerPlace.Landside, "LSGG", false, false));
        Assert.True(PassengerRules.Returns(Kept(HeldKind.Weapons), PassengerPlace.Away, "", false, true));
        Assert.True(PassengerRules.Returns(Kept(HeldKind.Weapons), PassengerPlace.Airside, "TSTA", true, true));
    }

    [Fact]
    public void ADroppedBagComesBackOnceTheOwnerIsOutAgainOrGivesUp()
    {
        var bag = Kept(HeldKind.Bag);
        Assert.False(PassengerRules.Returns(bag, PassengerPlace.Landside, "TSTA", false, true));   // still at the desk
        Assert.False(PassengerRules.Returns(bag, PassengerPlace.Airside, "TSTA", false, true));
        Assert.True(PassengerRules.Returns(bag, PassengerPlace.Landside, "TSTA", false, true));
        Assert.True(PassengerRules.Returns(bag, PassengerPlace.Airside, "TSTA", false, true));     // once due, it stays due
        Assert.True(PassengerRules.Returns(Kept(HeldKind.Bag), PassengerPlace.Landside, "TSTA", false, travels: false));
        Assert.True(PassengerRules.Returns(Kept(HeldKind.Bag), PassengerPlace.Landside, "LSGG", false, true));
        Assert.True(PassengerRules.Returns(Kept(HeldKind.Bag), PassengerPlace.Away, "", false, true));
    }

    [Fact]
    public void TheRecordComesBackFromItsFileAsItWas()
    {
        var r = CheckedIn();
        r.Held.Add(Kept(HeldKind.Weapons));
        r.Held[0].Through = true;
        var back = PassengerRecord.FromJson(r.ToJson())!;
        Assert.Equal(r.ToJson(), back.ToJson());
        Assert.True(back.Held[0].Through && back.Held[0].Stacks[0].Data == "K7QM-3XPD-R94T");
        Assert.Null(PassengerRecord.FromJson("{"));
    }

    [Fact]
    public void SecurityKnowsAWeapon()
    {
        foreach (var id in new[] { ItemId.Pistol, ItemId.Rifle, ItemId.Knife, ItemId.Sword, ItemId.FlareGun, ItemId.Ammo9mm, ItemId.Shells, ItemId.FireworkBox, ItemId.Fass90PrecisionPink })
            Assert.True(PassengerRules.IsWeapon(id), id.ToString());
        foreach (var id in new[] { ItemId.None, ItemId.Camera, ItemId.Bread, ItemId.WaterBottle, ItemId.Francs })
            Assert.False(PassengerRules.IsWeapon(id), id.ToString());
    }

    // ---- in every terminal ------------------------------------------------------------------------------------------------------

    public static IEnumerable<object[]> RealOnes() => TerminalPlanTests.RealOnes();

    [Theory]
    [MemberData(nameof(RealOnes))]
    public void EveryTerminalTakesAPassengerFromTheStreetToEveryGate(string name)
    {
        var plan = PlannedTerminals.Sample(name);
        var walk = new TerminalWalk(plan, lifts: false);
        // (a satellite: its passengers have been through security elsewhere)
        if (!plan.Anchors.Exists(a => a.Kind == AnchorKind.Lane)) return;
        var street = plan.Doors.First(d => d.Kind == DoorKind.Entrance && d.To == TerminalDoor.Outside);
        Assert.Equal(PassengerPlace.Landside, PassengerRules.Outside(plan, street.At + street.Out * 5));
        Assert.Equal(PassengerPlace.Away, PassengerRules.Outside(plan, street.At + street.Out * 5000));
        // every counter can be stood at, and the terminal has all three services before security
        var from = walk.From(street.Level, street.At - street.Out * 1.1f);
        var had = CounterService.None;
        foreach (var a in plan.Anchors)
        {
            if (PassengerRules.ServiceOf(plan, a) is var s && s is CounterService.None or CounterService.Gate or CounterService.Info) continue;
            var at = a.Frame.Out(new Vector2(0, a.D / 2 + 0.5f));
            if (from.To(a.Level, at) == float.MaxValue || PassengerRules.PlaceIn(plan, a.Level, at) != PassengerPlace.Landside) continue;
            Assert.NotNull(PassengerRules.CounterAt(plan, a.Level, at));
            had |= s;
        }
        Assert.Equal(CounterService.Tickets | CounterService.CheckIn | CounterService.Bags, had);
        foreach (var g in plan.Gates.Where(g => g.Door >= 0))
        {
            var door = plan.Doors[g.Door];
            var way = from.Path(door.Level, door.At - door.Out * 1.1f);
            Assert.True(way.Count > 1, $"{name} gate {g.Ref}");
            // through exactly one arch, landside before it and airside after
            int arches = 0;
            var last = PassengerPlace.Landside;
            for (int i = 1; i < way.Count; i++)
            {
                if (way[i].Level != way[i - 1].Level) continue;
                int n = Math.Max(1, (int)(way[i].At.DistanceTo(way[i - 1].At) / 0.1f));
                for (int k = 1; k <= n; k++)
                {
                    Vector2 a = way[i - 1].At.Lerp(way[i].At, (k - 1f) / n), b = way[i - 1].At.Lerp(way[i].At, (float)k / n);
                    if (PassengerRules.ThroughArch(plan, way[i].Level, a, b) != null) arches++;
                    var place = PassengerRules.PlaceIn(plan, way[i].Level, b);
                    if (place == PassengerPlace.Unknown) continue;
                    Assert.False(last == PassengerPlace.Airside && place == PassengerPlace.Landside, $"{name} gate {g.Ref}: landside again at {b}");
                    Assert.False(place == PassengerPlace.Airside && arches == 0, $"{name} gate {g.Ref}: airside at {b} before an arch");
                    last = place;
                }
            }
            Assert.Equal(1, arches);
            Assert.Equal(PassengerPlace.Airside, last);
            Assert.Equal(PassengerPlace.Apron, PassengerRules.Outside(plan, door.At + door.Out * 6));
            // the gate's reader is at hand on the way to its door
            var reader = plan.Anchors.FirstOrDefault(a => a.Kind == AnchorKind.GateReader && a.Ref == g.Ref);
            if (reader != null) Assert.Equal(g.Ref, PassengerRules.CounterAt(plan, reader.Level, reader.Frame.Out(new Vector2(0, reader.D / 2 + 0.6f)))?.Ref);
        }
    }
}
