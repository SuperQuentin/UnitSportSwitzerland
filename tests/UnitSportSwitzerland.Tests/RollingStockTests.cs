using UnitSport.Player;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// The rolling stock catalogue (#71): every vehicle sits on pivots inside its length, a consist's cars follow one another
/// without a gap or an overlap, an articulated car shares its front pivot with the car ahead (and draws no bogie there), and
/// a turned-round vehicle swaps its pivots.
/// </summary>
public class RollingStockTests
{
    [Fact]
    public void Every_vehicle_sits_on_pivots_inside_its_length()
    {
        foreach (var v in RollingStock.Vehicles)
        {
            Assert.InRange(v.PivotFront, 0f, v.Length);
            Assert.InRange(v.PivotRear, v.PivotFront + 3f, v.Length);
            Assert.InRange(v.Width, 2.4f, 3.15f);   // the Swiss loading gauges
            Assert.True(v.MassT > 10f, v.Name);
        }
    }

    [Fact]
    public void A_consist_runs_car_after_car_and_articulated_cars_share_their_pivot()
    {
        foreach (var c in RollingStock.Consists)
        {
            var places = RollingStock.Layout(c);
            Assert.Equal(c.Slots.Length, places.Length);
            Assert.Equal(0f, places[0].Front);
            Assert.True(places[0].BogieFront, c.Name);
            for (int i = 1; i < places.Length; i++)
            {
                var a = places[i - 1];
                var b = places[i];
                Assert.Equal(a.Front + a.Length, b.Front, 3);
                if (c.Slots[i].Articulated)
                {
                    // the Jakobs bogie: the rear pivot of the car ahead is this car's front pivot, drawn once
                    Assert.Equal(a.Mid + a.Half, b.Mid - b.Half, 3);
                    Assert.False(b.BogieFront, c.Name);
                }
                else
                {
                    Assert.True(b.Mid - b.Half > a.Mid + a.Half, c.Name);
                    Assert.True(b.BogieFront, c.Name);
                }
            }
            var last = places[^1];
            Assert.Equal(RollingStock.Length(c), last.Front + last.Length, 3);
        }
    }

    [Fact]
    public void A_turned_vehicle_swaps_its_pivots()
    {
        // the FLIRT's last car: the end car turned, its motor bogie 3.0 m from its nose now at the train's rear
        var flirt = RollingStock.Layout(RollingStock.Consists[RollingStock.Flirt]);
        var end = RollingStock.Vehicles[flirt[^1].Vehicle];
        Assert.True(flirt[^1].Flipped);
        Assert.Equal(flirt[^1].Front + flirt[^1].Length - end.PivotFront, flirt[^1].Mid + flirt[^1].Half, 3);
        Assert.Equal(74.1f, RollingStock.Length(RollingStock.Consists[RollingStock.Flirt]), 1);
    }

    [Fact]
    public void Metre_gauge_and_racks_get_the_metre_gauge_unit()
    {
        Assert.Equal(RollingStock.MetreGauge, RollingStock.ForTrack(true, false, 0.1));
        Assert.Equal(RollingStock.MetreGauge, RollingStock.ForTrack(false, true, 0.9));
        Assert.True(RollingStock.Consists[RollingStock.MetreGauge].MetreGauge);
        Assert.All(RollingStock.Consists[RollingStock.MetreGauge].Slots, s => Assert.Equal(1.0f, RollingStock.Vehicles[s.Vehicle].Gauge));
        Assert.Equal(RollingStock.Flirt, RollingStock.ForTrack(false, false, 0.2));
        Assert.Equal(RollingStock.InterCity, RollingStock.ForTrack(false, false, 0.6));
        Assert.Equal(RollingStock.Freight, RollingStock.ForTrack(false, false, 0.9));
    }
}
