using UnitSport.Airports.Flights;
using UnitSport.Airports.Passenger;
using UnitSport.Airports.People;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The other passengers in the cabin (#3049): the same on two peers, never on a player's seat, and in and out at the right time.</summary>
public class CabinCrowdTests
{
    private static readonly SeatPlan A320 = new(28, 3, 3), E175 = new(18, 2, 2);
    private static readonly DateTime Noon = new(2027, 7, 15, 10, 0, 0, DateTimeKind.Utc);
    private static readonly HashSet<int> None = [];

    private static FlightPlanBook Book(string code)
    {
        var library = new FlightLibrary(FlightLibrary.Recorded(typeof(CabinCrowdTests).Assembly));
        return library.Book(library.FindAirport(code)!.Icao, new FlightClock(FlightClockMode.Real, Noon, new DateOnly(2027, 7, 15), []))!;
    }

    private static List<CabinPassenger> Who(CabinCraft c, FlightPlanBook? book, DateTime now, SeatPlan plan, out bool crew)
    {
        var l = new List<CabinPassenger>();
        crew = CabinStay.Who(c, book, now, plan, l);
        return l;
    }

    [Theory]
    [InlineData("SWR1013", 174)]
    [InlineData("EZY42AB", 180)]
    [InlineData("KLM1927", 186)]
    [InlineData("AFR9", 76)]
    public void EverybodyHasASeatOfTheirOwn(string callsign, int seats)
    {
        var plan = seats < 100 ? E175 : A320;
        var l = CabinList.Of(callsign, seats, plan);
        Assert.Equal(CrowdFlight.PeopleOf(seats), l.All.Length);
        Assert.Equal(l.All.Length, l.All.Select(p => p.Seat).Distinct().Count());
        Assert.All(l.All, p => Assert.True(plan.Has(p.Seat) && l.Has(p.Seat) && p.Look is >= 0 and < CrowdPlan.Looks));
        Assert.Equal(Enumerable.Range(0, l.All.Length), l.Out.Order());
        foreach (var a in l.All) Assert.DoesNotContain(l.All, b => b.Seat != a.Seat && b.Look == a.Look && plan.Row(a.Seat) == plan.Row(b.Seat));
        Assert.NotEqual(l.All, CabinList.Of(callsign + "X", seats, plan).All);
    }

    [Fact]
    public void ALittleAircraftIsNeverFull()
    {
        var little = new SeatPlan(4, 1, 2);
        Assert.Equal(little.Count * CabinList.MostPercent / 100, CabinList.Of("X1", 174, little).All.Length);
    }

    /// <summary>Check-in goes round every seat that is free, and twenty players still have one each.</summary>
    [Fact]
    public void NoPlayerIsGivenAPassengersSeat()
    {
        foreach (var (plan, seats) in new[] { (A320, 174), (E175, 76) })
            for (int f = 0; f < 40; f++)
            {
                var others = CabinList.Of($"TST{f}", seats, plan);
                var taken = new HashSet<int>(others.Seats);
                for (int p = 0; p < 20; p++)
                {
                    int seat = PassengerRules.FreeSeat(plan, taken, $"F{f}");
                    Assert.True(seat > 0 && !others.Has(seat));
                    taken.Add(seat);
                }
                Assert.True(plan.Window(PassengerRules.FreeSeat(plan, new HashSet<int>(others.Seats), $"F{f}")));
            }
    }

    [Theory]
    [InlineData("GVA")]
    [InlineData("ZRH")]
    public void TheCabinEmptiesThenFillsWhileItStands(string code)
    {
        var (book, other) = (Book(code), Book(code));
        int seen = 0;
        foreach (var leaves in book.Between(Noon, Noon.AddHours(5)).Where(f => f is { Arrives: false, Cargo: false, Cancelled: false, Turn: not null }))
        {
            if (book.Find(leaves.Turn!, leaves.Blocks) is not { Cargo: false } came || leaves.At(FlightEventKind.Boarding) < came.At(FlightEventKind.DoorsOpen)!.Value.AddMinutes(8)) continue;
            seen++;
            var (type, open) = (leaves.Aircraft.Code, came.At(FlightEventKind.DoorsOpen)!.Value);
            CabinCraft At(bool doors, bool moves = false) => new(leaves.Callsign, type, moves, doors);
            int all = CrowdFlight.PeopleOf(leaves.Aircraft.Seats);
            Assert.Equal(CrowdFlight.PeopleOf(came.Aircraft.Seats), Who(At(false), book, open.AddSeconds(-1), A320, out _).Count);
            int last = int.MaxValue;
            for (int s = 0; s < 480; s += 20)
            {
                var now = Who(At(true), book, open.AddSeconds(s), A320, out bool crew);
                Assert.True(now.Count <= last && crew);
                last = now.Count;
            }
            Assert.Equal(0, last);
            var boards = leaves.At(FlightEventKind.Boarding)!.Value;
            last = 0;
            for (var t = boards.AddMinutes(-1); t < leaves.Blocks; t = t.AddSeconds(30))
            {
                var now = Who(At(true), book, t, A320, out _);
                Assert.Equal(now, Who(At(true), other, t, A320, out _));
                Assert.True(now.Count >= last);
                last = now.Count;
                if (t < boards) Assert.Empty(now);
                if (t > leaves.At(FlightEventKind.GateClosed)) Assert.Equal(all, now.Count);
            }
            // who sat down at the gate is who flies
            Assert.Equal(Who(At(false), book, leaves.Blocks, A320, out _), Who(At(false, moves: true), book, leaves.Blocks.AddMinutes(6), A320, out bool belted));
            Assert.True(belted);
            if (seen == 25) break;
        }
        Assert.True(seen >= 10, $"{seen} turns");
    }

    /// <summary>In the air no airport's book is asked, and the one it comes to may not have the flight: the same people come out.</summary>
    [Fact]
    public void TheSamePeopleComeOutAsWentIn()
    {
        var aboard = Who(new CabinCraft("TST77", "A320", true, false), null, Noon, A320, out _);
        Assert.Equal(CrowdFlight.PeopleOf(174), aboard.Count);
        var book = Book("ZRH");
        Assert.Equal(aboard, Who(new CabinCraft("TST77", "A320", true, false), book, Noon, A320, out _));
        // on the stand it has another flight's name
        var name = book.Between(Noon, Noon.AddHours(4)).First(f => f is { Arrives: false, Turn: null, Cargo: false }).Callsign;
        var stands = new CabinCraft(name, "A320", false, false, null, ("TST77", "A320"));
        Assert.Equal(aboard, Who(stands, book, Noon.AddMinutes(5), A320, out _));
        var open = stands with { Open = true, Opened = Noon.AddMinutes(6) };
        var some = Who(open, book, Noon.AddMinutes(8), A320, out _);
        Assert.InRange(some.Count, 1, aboard.Count - 1);
        Assert.Subset(new HashSet<CabinPassenger>(aboard), new HashSet<CabinPassenger>(some));
        // the front rows are out first
        Assert.True(some.Min(p => A320.Row(p.Seat)) >= aboard.Except(some).Max(p => A320.Row(p.Seat)));
    }

    [Fact]
    public void FreightHasNobody()
    {
        var book = Book("ZRH");
        if (book.Between(Noon.AddDays(-1), Noon.AddDays(1)).FirstOrDefault(f => f.Cargo) is not { } f) return;
        Assert.Empty(Who(new CabinCraft(f.Callsign, f.Aircraft.Code, true, false), book, f.Blocks, A320, out bool crew));
        Assert.False(crew);
    }

    /// <summary>The seats empty as the terminal's passengers come through the gate.</summary>
    [Fact]
    public void TheyLeaveOneByOne()
    {
        int[] l = CabinTimes.Leave("F1", 60);
        for (int i = 1; i < l.Length; i++) Assert.True(l[i] > l[i - 1]);
        Assert.InRange(l[^1], 60_000, 60 * 4600);
        int[] s = CabinTimes.Seated("F1", 90, 22 * 60_000);
        for (int i = 1; i < s.Length; i++) Assert.True(s[i] >= s[i - 1]);
        Assert.InRange(s[^1], 60_000, 22 * 60_000);
    }
}
