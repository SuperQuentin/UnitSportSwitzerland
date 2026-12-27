using UnitSport.Core;
using Xunit;

namespace UnitSport.Tests;

/// <summary>What a shot waits for beside its ground (#3072): the rooms of a terminal near the camera, and nothing anywhere else.</summary>
public class ShotRoomsTests
{
    [Fact]
    public void With_no_terminal_near_it_is_over_the_moment_the_ground_is()
    {
        var rooms = new ShotRooms(60);
        Assert.False(rooms.Over(null, false, 10));
        Assert.True(rooms.Over(null, true, 11));
        Assert.Equal((0, 0.0, false), (rooms.First, rooms.Waited, rooms.GaveUp));
    }

    [Fact]
    public void Rooms_that_came_in_before_the_ground_take_no_time()
    {
        var rooms = new ShotRooms(60);
        Assert.False(rooms.Over(4, false, 10));
        for (int i = 0; i < ShotRooms.Frames; i++) Assert.False(rooms.Over(0, false, 11 + i));
        Assert.True(rooms.Over(0, true, 20));
        Assert.Equal((0, 0.0), (rooms.First, rooms.Waited));
    }

    [Fact]
    public void Rooms_still_missing_are_waited_for_and_then_drawn_once()
    {
        var rooms = new ShotRooms(60);
        Assert.False(rooms.Over(5, true, 100));
        Assert.False(rooms.Over(2, true, 101));
        for (int i = 1; i < ShotRooms.Frames; i++) Assert.False(rooms.Over(0, true, 102));
        Assert.True(rooms.Over(0, true, 103));
        Assert.Equal((5, 3.0, false), (rooms.First, rooms.Waited, rooms.GaveUp));
    }

    [Fact]
    public void It_gives_up_after_its_limit_counted_from_the_ground_and_starts_afresh_for_the_next()
    {
        var rooms = new ShotRooms(60);
        Assert.False(rooms.Over(3, false, 0));
        Assert.False(rooms.Over(3, true, 500));
        Assert.False(rooms.Over(3, true, 559));
        Assert.True(rooms.Over(3, true, 560));
        Assert.True(rooms.GaveUp);
        Assert.Equal(3, rooms.Missing);
        rooms.Reset();
        Assert.False(rooms.Over(1, true, 561));
        Assert.False(rooms.GaveUp);
    }
}
