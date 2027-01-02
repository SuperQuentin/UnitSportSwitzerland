using UnitSport.Interiors;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>The lock rules of a shop's or a bank's staff door (#3301).</summary>
public class StaffDoorLockTests
{
    private const string Building = "2584_1114_15";

    private static bool Try(DoorLock kind, DoorOpener with, string? code = null, int[]? tried = null,
        bool staffSide = false, float distance = 1f) =>
        StaffDoorLock.Opens(kind, with, staffSide, distance, 1.4f, Building, 0, 2, code, tried);

    [Fact]
    public void The_right_item_opens_its_own_kind_of_lock_only()
    {
        string code = StaffDoorLock.Code(Building, 0);
        Assert.True(Try(DoorLock.Key, DoorOpener.Key, code));
        Assert.True(Try(DoorLock.Card, DoorOpener.Card, code));
        Assert.False(Try(DoorLock.Card, DoorOpener.Key, code));
        Assert.False(Try(DoorLock.Key, DoorOpener.Card, code));
        Assert.False(Try(DoorLock.Key, DoorOpener.Hand));
    }

    [Fact]
    public void A_code_of_another_building_or_unit_is_refused()
    {
        Assert.False(Try(DoorLock.Key, DoorOpener.Key, StaffDoorLock.Code("2584_1114_16", 0)));
        Assert.False(Try(DoorLock.Card, DoorOpener.Card, StaffDoorLock.Code(Building, 1)));
        Assert.False(Try(DoorLock.Card, DoorOpener.Card, null));
    }

    [Fact]
    public void The_dial_picks_a_key_lock_and_the_pads_hack_a_reader()
    {
        var combo = InnerDoorLock.Combination(Building, 2);
        var seq = StaffDoorLock.Sequence(Building, 2);
        Assert.True(Try(DoorLock.Key, DoorOpener.Dial, tried: combo));
        Assert.True(Try(DoorLock.Card, DoorOpener.Pads, tried: seq));
        Assert.False(Try(DoorLock.Card, DoorOpener.Dial, tried: combo));
        Assert.False(Try(DoorLock.Key, DoorOpener.Pads, tried: seq));
        Assert.False(Try(DoorLock.Card, DoorOpener.Pads, tried: seq[..^1]));
        seq[0] = (seq[0] + 1) % 4;
        Assert.False(Try(DoorLock.Card, DoorOpener.Pads, tried: seq));
    }

    [Fact]
    public void The_staff_side_opens_without_anything_and_reach_counts_on_both_sides()
    {
        Assert.True(Try(DoorLock.Key, DoorOpener.Hand, staffSide: true));
        Assert.True(Try(DoorLock.Card, DoorOpener.Hand, staffSide: true));
        Assert.False(Try(DoorLock.Card, DoorOpener.Hand, staffSide: true, distance: 2f));
        Assert.False(Try(DoorLock.Key, DoorOpener.Key, StaffDoorLock.Code(Building, 0), distance: 2f));
    }
}
