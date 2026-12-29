using UnitSport.Airports.Flights;
using UnitSport.Airports.People;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The two doors of the landing at a jet bridge's head (#3327): who gets off goes down, who leaves comes from the gate, and never the other way.</summary>
public class LandingDoorsTests
{
    private static readonly DateTime Noon = new(2027, 7, 15, 12, 0, 0, DateTimeKind.Utc);

    private static Flight Of(FlightDirection way, DateTime blocks, string? turn = null, string type = "A320", bool cargo = false, bool cancelled = false) => new()
    {
        Id = way == FlightDirection.Arrival ? "in" : "out", Direction = way, Callsign = "SWR1013", Airline = new AirlineInfo("SWR", "LX", "Swiss"), Number = "LX 1013", NumberInferred = false,
        Other = new AirportInfo("EDDL", "DUS", "Düsseldorf", "Düsseldorf", "DE", 51.3, 6.8), Aircraft = AircraftKind.Of(type), Cargo = cargo, Border = BorderSide.Open,
        Source = FlightSource.Recorded, Scheduled = blocks, LocalScheduled = new TimeOnly(14, 0), Blocks = blocks, Taxi = 10, Cancelled = cancelled, Stand = "1", Gate = "1", Turn = turn,
    };

    private static LandingDoors At(DateTime now, params Flight[] flights) => LandingDoors.At(flights, id => flights.FirstOrDefault(f => f.Id == id), now);

    [Fact]
    public void WhoGetsOffGoesDownAndWhoLeavesComesFromTheGate()
    {
        var (came, goes) = (Of(FlightDirection.Arrival, Noon, "out"), Of(FlightDirection.Departure, Noon.AddMinutes(60), "in"));
        LandingDoors shut = new(false, false), off = new(false, true), on = new(true, false);
        Assert.Equal(shut, At(Noon.AddMinutes(-10), came, goes));
        Assert.Equal(shut, At(Noon.AddMinutes(2.9), came, goes));
        Assert.Equal(off, At(Noon.AddMinutes(3), came, goes));
        var last = Noon.AddMinutes(3).AddMilliseconds(CabinTimes.Leave("in", CrowdFlight.PeopleOf(came.Aircraft.Seats))[^1]);
        Assert.Equal(off, At(last.AddSeconds(1), came, goes));
        // the last one is off: both shut until boarding is called
        Assert.Equal(shut, At(last.AddMilliseconds(LandingDoors.Over + 1), came, goes));
        var boards = goes.At(FlightEventKind.Boarding)!.Value;
        Assert.Equal(shut, At(boards.AddSeconds(-1), came, goes));
        Assert.Equal(on, At(boards, came, goes));
        Assert.Equal(on, At(goes.At(FlightEventKind.GateClosed)!.Value, came, goes));
        Assert.Equal(shut, At(goes.At(FlightEventKind.GateClosed)!.Value.AddMilliseconds(LandingDoors.Through), came, goes));
        Assert.Equal(shut, At(goes.Blocks, came, goes));
    }

    /// <summary>However short the turn: never both open, and the gate only once the last one is off.</summary>
    [Fact]
    public void TheTwoAreNeverOpenAtOnce()
    {
        foreach (string type in new[] { "E175", "A320", "A388" })
            for (int turn = 12; turn <= 120; turn += 6)
            {
                var (came, goes) = (Of(FlightDirection.Arrival, Noon, "out", type), Of(FlightDirection.Departure, Noon.AddMinutes(turn), "in", type));
                var off = LandingDoors.Off(came)!.Value;
                int down = 0;
                for (var t = Noon.AddMinutes(-5); t < goes.Blocks.AddMinutes(5); t = t.AddSeconds(5))
                {
                    var d = At(t, goes, came);
                    Assert.False(d.Gate && d.Stairs);
                    if (d.Gate) Assert.True(t >= off.To, $"{type}, {turn} min: the gate opens while passengers get off");
                    if (d.Stairs) down++;
                }
                Assert.True(down > 0);
            }
    }

    /// <summary>From the stairs nobody gets onto the landing in any state, and off it everybody does in every state.</summary>
    [Fact]
    public void NobodyComesUpAndNobodyIsShutIn()
    {
        foreach (bool gate in new[] { false, true })
            foreach (bool stairs in new[] { false, true })
            {
                var d = new LandingDoors(gate, stairs);
                Assert.False(d.ToLanding(stairs: true));
                Assert.True(d.FromLanding(stairs: true));
                Assert.Equal(gate, d.ToLanding(stairs: false));
            }
    }

    [Fact]
    public void FreightAndCancelledFlightsOpenNothing()
    {
        for (int m = -90; m <= 90; m += 3)
            Assert.Equal(default, At(Noon.AddMinutes(m), Of(FlightDirection.Arrival, Noon, cargo: true), Of(FlightDirection.Departure, Noon, cancelled: true), Of(FlightDirection.Arrival, Noon, cancelled: true)));
    }
}
