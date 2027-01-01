using Godot;
using UnitSport.Terrain;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The ground kept paved before doors on a bank (#3166): a strip along the facade, not a ring round each door.</summary>
public sealed class DoorFeetTests
{
    private static readonly Vector2 South = new(0, 1);

    [Fact]
    public void A_door_keeps_a_square_set_to_its_wall()
    {
        var feet = new DoorFeet([new DoorFoot(new Vector2(100, 100), South)]);
        Assert.True(feet.Contains(new Vector2(100, 101.5f)));
        // the square's corner, past the old ring's 2.8 m: the edge runs along the wall
        Assert.True(feet.Contains(new Vector2(102.5f, 102.5f)));
        Assert.False(feet.Contains(new Vector2(100, 103.2f)));
        Assert.False(feet.Contains(new Vector2(103.2f, 101)));
    }

    [Fact]
    public void Doors_of_one_facade_share_one_strip()
    {
        var feet = new DoorFeet([new DoorFoot(new Vector2(100, 100), South), new DoorFoot(new Vector2(110, 100.3f), South)]);
        // between the two doors, 2 m out: one strip along the wall, no grass gap
        Assert.True(feet.Contains(new Vector2(105, 102)));
        Assert.False(feet.Contains(new Vector2(105, 103.2f)));
        // not behind the wall, into what stands there
        Assert.False(feet.Contains(new Vector2(105, 99)));
    }

    [Fact]
    public void Doors_far_apart_or_facing_away_keep_their_own_squares()
    {
        var far = new DoorFeet([new DoorFoot(new Vector2(100, 100), South), new DoorFoot(new Vector2(120, 100), South)]);
        Assert.False(far.Contains(new Vector2(110, 101)));
        var away = new DoorFeet([new DoorFoot(new Vector2(100, 100), South), new DoorFoot(new Vector2(108, 100), -South)]);
        Assert.False(away.Contains(new Vector2(104, 101)));
    }
}
