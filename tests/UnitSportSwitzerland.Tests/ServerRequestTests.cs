using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Vehicles;
using Xunit;

namespace UnitSport.Tests;

/// <summary>What the server lets a client ask for (#2677): its book of who took which vehicle, and its range checks.</summary>
public class ServerRequestTests
{
    private const long A = 11, B = 12;
    private const RideKind Car = RideKind.Coupe86, Truck = (RideKind)96;

    [Fact]
    public void A_vehicle_taken_is_put_back_once()
    {
        var book = new VehicleLedger();
        book.Add(A, Car, 0);
        Assert.False(book.Remove(B, Car, 0));
        Assert.True(book.Remove(A, Car, 0));
        Assert.False(book.Remove(A, Car, 0));
    }

    [Fact]
    public void Another_kind_is_not_the_one_taken()
    {
        var book = new VehicleLedger();
        book.Add(A, RideKind.RoadBike, 0);
        Assert.False(book.Remove(A, Car, 0));
        Assert.True(book.Holds(A, RideKind.RoadBike, 0));
    }

    [Fact]
    public void A_truck_and_a_trailer_couple_and_come_apart()
    {
        var book = new VehicleLedger();
        book.Add(A, Truck, 0);
        Assert.False(book.Holds(A, Truck, 5));
        book.Add(A, RideKind.Trailer, 5);
        // parked as a train (its load has changed the trailer's code), taken again, uncoupled
        Assert.True(book.Remove(A, Truck, 9));
        book.Add(A, Truck, 9);
        Assert.True(book.Remove(A, RideKind.Trailer, 9));
        Assert.True(book.Remove(A, Truck, 0));
    }

    [Fact]
    public void A_vehicle_given_up_in_part_leaves_nothing_behind()
    {
        var book = new VehicleLedger();
        book.Add(A, Truck, 0);
        Assert.False(book.Remove(A, Truck, 5));   // the trailer was conjured
        Assert.False(book.Remove(A, Truck, 0));
    }

    [Fact]
    public void A_rail_train_is_one_vehicle_whatever_its_consist()
    {
        var book = new VehicleLedger();
        book.Add(A, RideKind.Train, 0);
        Assert.True(book.Remove(A, RideKind.Train, 257));   // driven from the far end
    }

    [Fact]
    public void A_peer_that_left_holds_nothing()
    {
        var book = new VehicleLedger();
        book.Add(A, Car, 0);
        book.Forget(A);
        Assert.False(book.Remove(A, Car, 0));
    }

    private static readonly GlobalPos Here = GlobalPos.FromLv95(2600000, 1200000, 550);

    [Theory]
    [InlineData(3, 0, true)]
    [InlineData(8, 0, true)]      // the reach and the slack
    [InlineData(9, 0, false)]
    [InlineData(30, 25, true)]    // a second at 90 km/h
    [InlineData(1000, 0, false)]
    public void In_reach_with_a_tolerance_for_lag(double away, double speed, bool near) =>
        Assert.Equal(near, ServerReach.Within(Here, Here.Moved(away, 0), 3, speed));

    [Fact]
    public void Another_body_or_no_place_is_never_in_reach()
    {
        Assert.False(ServerReach.Within(Here, GlobalPos.On(BodyId.Moon, Here.Ecef), 1e9, 0));
        Assert.False(ServerReach.Within(Here, GlobalPos.FromWire(double.NaN, 0, 0), 3, 0));
        Assert.False(ServerReach.Within(Here, Here, 3, double.NaN));
    }
}
