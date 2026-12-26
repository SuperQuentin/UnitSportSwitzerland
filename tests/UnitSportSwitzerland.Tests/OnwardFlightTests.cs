using UnitSport.Airports.Flights;
using UnitSport.Airports.Passenger;
using Xunit;

namespace UnitSport.Tests;

/// <summary>A departure as its destination has it, and when its doors are shut (#2935).</summary>
public class OnwardFlightTests
{
    private static readonly AirportInfo Here = new("AAAA", "AAA", "A", "Aville", "CH", 46.2, 6.1), There = new("BBBB", "BBB", "B", "Bville", "GB", 51.5, -0.4);
    private static readonly DateTime Off = new(2027, 7, 15, 10, 0, 0, DateTimeKind.Utc);

    private static Flight Departure() => new()
    {
        Id = "AAAA-1", Direction = FlightDirection.Departure, Callsign = "XYZ123", Number = "XY 123", NumberInferred = false, Cargo = false, Cancelled = false, Source = default, Airline = new AirlineInfo("XYZ", "XY", "Xyz"), Other = There,
        Aircraft = AircraftKind.Of("A320"), Scheduled = Off, LocalScheduled = new TimeOnly(12, 0), Blocks = Off, Taxi = 12, Border = BorderSide.Controlled, Stand = "7", Gate = "A7",
    };

    [Fact]
    public void It_lands_after_a_time_that_goes_with_the_distance()
    {
        var d = Departure();
        Assert.InRange(OnwardFlight.Metres(Here.Lat, Here.Lon, There.Lat, There.Lon), 700_000, 800_000);
        Assert.InRange((OnwardFlight.Lands(d, Here) - d.Runway).TotalMinutes, 55, 85);
    }

    [Fact]
    public void Without_the_other_airports_book_an_arrival_is_made_up()
    {
        var d = Departure();
        var a = OnwardFlight.Arrival(d, Here, There, null, belts: 3);
        Assert.True(a.Arrives);
        Assert.Equal((Here, d.Aircraft, d.Callsign, BorderSide.Controlled), (a.Other, a.Aircraft, a.Callsign, a.Border));
        Assert.True(OnwardFlight.MadeUp(a) && !OnwardFlight.MadeUp(d));
        Assert.Null(a.Stand);
        Assert.Null(a.Gate);
        Assert.InRange(a.Belt, 1, 3);
        Assert.True(a.Runway < a.Blocks && a.Runway > d.Runway);
        Assert.Equal(a, OnwardFlight.Arrival(d, Here, There, null, belts: 3));
        Assert.Equal(0, OnwardFlight.Arrival(d, Here, There, null, belts: 0).Belt);
    }

    [Fact]
    public void Shut_doors_are_a_departure_only_shortly_before_it()
    {
        var d = Departure();
        Assert.False(PassengerRules.DoorsShut(d, Off.AddMinutes(-30), open: false));
        Assert.False(PassengerRules.DoorsShut(d, Off.AddMinutes(-1), open: true));
        Assert.True(PassengerRules.DoorsShut(d, Off.AddMinutes(-1), open: false));
        Assert.True(PassengerRules.DoorsShut(d, Off.AddMinutes(20), open: false));
    }
}
