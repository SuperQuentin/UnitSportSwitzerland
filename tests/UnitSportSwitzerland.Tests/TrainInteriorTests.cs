using UnitSport.Player;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// Walking aboard a driven train (#2135): which vehicles have a saloon, its seats clear of the doors and inside the walls,
/// gangways only between two saloons (a unit's joints, coach to coach; never into the loco or between wagons), and the seats
/// numbered across the consist, the same seat found again when the train is driven from its other end.
/// </summary>
public class TrainInteriorTests
{
    [Fact]
    public void Units_and_coaches_have_a_saloon_locos_and_wagons_none()
    {
        for (int i = 0; i < RollingStock.Vehicles.Length; i++)
        {
            var v = RollingStock.Vehicles[i];
            var layout = TrainInterior.Of(i);
            Assert.Equal(v.Kind is RailVehicleKind.UnitCar or RailVehicleKind.Coach, layout != null);
            if (layout == null) continue;
            Assert.True(layout.Seats.Length >= 16, $"{v.Name}: {layout.Seats.Length} seats");
            Assert.True(layout.Ceiling - layout.Floor > 2.1f, v.Name);
            Assert.True(layout.PassageTop - layout.Floor > 1.9f, v.Name);
            Assert.True(layout.AisleHalf * 2f > 0.55f, $"{v.Name}: aisle {layout.AisleHalf * 2f:F2} m");
        }
    }

    [Fact]
    public void Seats_are_inside_the_walls_clear_of_the_doors_and_the_cabs()
    {
        for (int i = 0; i < RollingStock.Vehicles.Length; i++)
        {
            if (TrainInterior.Of(i) is not { } l) continue;
            foreach (var s in l.Seats)
            {
                Assert.InRange(s.At, l.From + 0.3f, l.To - 0.3f);
                Assert.True(Math.Abs(s.X) + 0.23f <= l.Inner + 1e-3f, $"{l.Spec.Name}: seat at x {s.X}");
                Assert.True(Math.Abs(s.X) - 0.23f >= l.AisleHalf - 1e-3f, $"{l.Spec.Name}: seat in the aisle at x {s.X}");
                foreach (var d in l.Spec.Doors)
                    Assert.True(Math.Abs(s.At - d.At) > d.Width * 0.5f + 0.4f, $"{l.Spec.Name}: seat at {s.At} in the door at {d.At}");
            }
            if (l.Spec.CabFront) Assert.Equal(l.BodyFront + TrainInterior.CabLength, l.From, 3);
        }
    }

    [Fact]
    public void Gangways_join_saloons_only()
    {
        // the FLIRT: every joint walkable, the cabs at both ends shut
        var flirt = TrainInterior.OpenEnds(RollingStock.Consists[RollingStock.Flirt]);
        Assert.Equal([(false, true), (true, true), (true, true), (false, true)], flirt);
        // the turned end car's front is the train's rear: its joint is its own rear
        Assert.True(RollingStock.Consists[RollingStock.Flirt].Slots[3].Flipped);
        // the InterCity: nothing into the loco, coach to coach, the Bt's plain end to the coach ahead
        var ic = TrainInterior.OpenEnds(RollingStock.Consists[RollingStock.InterCity]);
        Assert.Equal((false, false), ic[0]);
        Assert.Equal((false, true), ic[1]);
        Assert.Equal((true, true), ic[2]);
        Assert.Equal((false, true), ic[5]);   // the Bt runs turned: its rear (plain) end faces the coach ahead
        // the goods train: none
        Assert.All(TrainInterior.OpenEnds(RollingStock.Consists[RollingStock.Freight]), e => Assert.Equal((false, false), e));
        // the metre-gauge unit: both joints
        Assert.Equal([(false, true), (true, true), (false, true)], TrainInterior.OpenEnds(RollingStock.Consists[RollingStock.MetreGauge]));
    }

    [Fact]
    public void Seats_are_numbered_across_the_train_and_found_again_from_its_other_end()
    {
        foreach (var c in RollingStock.Consists)
        {
            var turned = RollingStock.Reversed(c);
            var (first, count) = TrainInterior.SeatIndices(c);
            Assert.Equal(1, first[0]);
            Assert.Equal(count, TrainInterior.SeatIndices(turned).Count);
            Assert.Equal(0, TrainInterior.Turned(0, c, turned));
            for (int seat = 1; seat < count; seat++)
            {
                int k = TrainInterior.CarOf(seat, c);
                int other = TrainInterior.Turned(seat, c, turned);
                // the same car, seen from the other end, and back again
                Assert.Equal(c.Slots.Length - 1 - k, TrainInterior.CarOf(other, turned));
                Assert.Equal(seat - first[k], other - TrainInterior.SeatIndices(turned).First[c.Slots.Length - 1 - k]);
                Assert.Equal(seat, TrainInterior.Turned(other, turned, c));
            }
            Assert.Equal(-1, TrainInterior.Turned(count, c, turned));
        }
    }
}
