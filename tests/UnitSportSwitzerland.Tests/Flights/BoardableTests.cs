using System.Reflection;
using UnitSport.Airports.Fleet;
using UnitSport.Airports.Flights;
using Xunit;

namespace UnitSport.Tests.Flights;

/// <summary>How many of the recorded weeks' departures have a cabin (#3275): the others say "Sold out".</summary>
public class BoardableTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public void Departures_one_can_board()
    {
        foreach (var pack in FlightLibrary.Recorded(Assembly.GetExecutingAssembly()))
        {
            // every day a row left, by what flew it; freight and what has no other end are on no board
            var left = pack.Rows.Where(r => r.Direction == FlightDirection.Departure && r.Other.Length > 0 && !FlightRules.IsCargo(r.Callsign[..3]))
                .SelectMany(r => r.Days.Where(d => d is { Cancelled: false }).Select(d => AircraftTypes.For(AircraftKind.Of(d!.Value.Type ?? r.Type)))).ToList();
            Assert.NotEmpty(left);
            int can = left.Count(t => t.Walkable), before = left.Count(t => t.Code is "A320" or "B738" or "E75S");
            output.WriteLine($"{pack.Airport.Icao}: {can} of {left.Count} ({100.0 * can / left.Count:F0} %), before #3275 {before} ({100.0 * before / left.Count:F0} %)");
            output.WriteLine("  shut: " + string.Join(", ", left.Where(t => !t.Walkable).GroupBy(t => t.Code).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}")));
            // London flies small ones, one here and there: too few to hold it to a share
            if (left.Count > 100) Assert.True(can > 0.8 * left.Count, $"{pack.Airport.Icao}: {can} of {left.Count}");
        }
    }
}
