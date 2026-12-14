using UnitSport.World;
using Xunit;
using Phase = UnitSport.World.TransitDwell.Phase;

namespace UnitSport.Tests;

/// <summary>A transit vehicle's doors and dwell, and its record for every peer (#2105, <c>TransitRules</c>).</summary>
public class TransitRulesTests
{
    /// <summary>Steps the dwell from <paramref name="from"/> to <paramref name="to"/> at 10 Hz, someone on a step while <paramref name="onStep"/> says.</summary>
    private static void Run(TransitDwell d, double from, double to, System.Func<double, bool>? onStep = null)
    {
        for (double t = from; t <= to + 1e-9; t += 0.1) d.Step(t, onStep?.Invoke(t) ?? false);
    }

    [Fact]
    public void Doors_open_after_standing_stay_the_dwell_close_with_the_chime_and_then_it_may_leave()
    {
        var d = new TransitDwell();
        Assert.Equal(Phase.Driving, d.State);
        d.Arrive(2, now: 100, departAt: 120);
        Assert.Equal((Phase.Opening, 2), (d.State, d.Stop));
        Assert.False(d.DoorsOpen);
        Run(d, 100, 101.2);
        Assert.Equal(Phase.Open, d.State);
        Run(d, 101.3, 119.9);
        Assert.True(d.DoorsOpen && !d.MayLeave);
        Run(d, 120, 121);
        Assert.Equal(Phase.Closing, d.State);
        Assert.True(d.DoorsOpen && d.Closing);
        Run(d, 121.1, 122.2);
        Assert.Equal(Phase.Ready, d.State);
        Assert.True(d.MayLeave && !d.DoorsOpen);
        d.Depart();
        Assert.Equal(Phase.Driving, d.State);
    }

    [Fact]
    public void A_dwell_is_never_shorter_than_its_minimum()
    {
        var d = new TransitDwell();
        d.Arrive(0, now: 50, departAt: 45);   // late already
        Assert.Equal(50 + TransitDwell.OpenAfter + TransitDwell.MinDwell, d.DepartAt, 6);
    }

    [Fact]
    public void Someone_on_a_door_step_holds_the_doors_but_not_for_good()
    {
        var d = new TransitDwell();
        d.Arrive(0, 0, 20);
        Run(d, 0, 25, _ => true);
        Assert.Equal(Phase.Open, d.State);   // held past the time
        Run(d, 25.1, 31, _ => true);
        Assert.Equal(Phase.Closing, d.State);   // ten seconds of holding at most
        // stepping onto a step while they close opens them again
        var e = new TransitDwell();
        e.Arrive(0, 0, 10);
        Run(e, 0, 11.5);
        Assert.Equal(Phase.Closing, e.State);
        e.Step(11.6, true);
        Assert.Equal(Phase.Open, e.State);
    }

    [Fact]
    public void A_door_button_reopens_during_a_dwell_and_does_nothing_while_it_drives()
    {
        var d = new TransitDwell();
        Assert.False(d.Button(5));
        d.Arrive(0, 0, 10);
        Run(d, 0, 13.5);
        Assert.Equal(Phase.Ready, d.State);
        Assert.True(d.Button(13.6));
        Assert.Equal(Phase.Open, d.State);
        Assert.InRange(d.DepartAt, 16.5, 16.7);   // a few seconds more, not the whole dwell again
        d.Depart();
        Assert.False(d.Button(30));
        Assert.Equal(Phase.Driving, d.State);
    }

    [Fact]
    public void A_record_round_trips_and_a_foreign_one_is_refused()
    {
        var seats = TransitRecord.SeatBits(65);
        seats[0] = 0b101;
        seats[8] = 1;   // seat 64
        var r = new TransitRecord(TransitKind.Steamer, "Nyon – Yvoire", 3, Phase.Closing, true, -42, 12345.678, seats);
        var back = TransitRecord.Unpack(r.Pack())!.Value;
        Assert.True(back.SameAs(r));
        Assert.Equal("Nyon – Yvoire", back.Line);
        Assert.True(back.Taken(0) && !back.Taken(1) && back.Taken(2) && back.Taken(64) && !back.Taken(65) && !back.Taken(-1));
        var packed = r.Pack();
        packed[0] = 9;
        Assert.Null(TransitRecord.Unpack(packed));
        Assert.Null(TransitRecord.Unpack(r.Pack().AsSpan(0, 10)));
        Assert.Equal(9, TransitRecord.SeatBits(65).Length);
    }

    [Fact]
    public void A_bus_serves_its_ends_a_request_and_someone_waiting_and_passes_the_rest()
    {
        Assert.True(StopRules.Serves(0, 4, requested: false, waiting: false));
        Assert.True(StopRules.Serves(4, 4, false, false));
        Assert.False(StopRules.Serves(2, 4, false, false));
        Assert.True(StopRules.Serves(2, 4, requested: true, waiting: false));
        Assert.True(StopRules.Serves(2, 4, false, waiting: true));
    }

    [Fact]
    public void Waiting_is_near_the_pole_and_not_walking_away()
    {
        Assert.True(StopRules.Waiting(3, 4, 0, 0));
        Assert.True(StopRules.Waiting(3, 4, -1.2, -1.6));   // walking to it
        Assert.False(StopRules.Waiting(3, 4, 1.2, 1.6));    // walking off at 2 m/s
        Assert.True(StopRules.Waiting(3, 4, 0.3, 0.4));     // shuffling at 0.5 m/s
        Assert.False(StopRules.Waiting(12, 12, 0, 0));      // 17 m away
        Assert.True(StopRules.Waiting(0, 0, 5, 0));         // on the pole
    }
}
