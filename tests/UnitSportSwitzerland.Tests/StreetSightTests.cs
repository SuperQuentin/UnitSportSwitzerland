using Godot;
using UnitSport.World;
using Xunit;

namespace UnitSport.Tests;

/// <summary>What a player in a town sees of the streets (#2717, <c>StreetSight</c>): down its street, not round the corner.</summary>
public class StreetSightTests
{
    // a crossroads: a street along x through 0, another along z through x = 200
    private static StreetSight Crossroads()
    {
        var s = new StreetSight();
        s.Mark([new Vector3(-400, 0, 0), new Vector3(400, 0, 0)]);
        s.Mark([new Vector3(200, 0, -400), new Vector3(200, 0, 400)]);
        return s;
    }

    [Fact]
    public void Down_the_street_is_in_sight()
    {
        var s = Crossroads();
        Assert.False(s.Blocked(Vector3.Zero, new Vector3(350, 0, 0)));
        Assert.False(s.Blocked(Vector3.Zero, new Vector3(-300, 0, 2)));
    }

    [Fact]
    public void Round_the_corner_is_out_of_sight()
    {
        var s = Crossroads();
        // the side street, 150 m up from the crossroads, seen from 200 m short of it: the block between
        Assert.True(s.Blocked(Vector3.Zero, new Vector3(200, 0, 150)));
        // from the crossroads itself, straight up the side street: in sight
        Assert.False(s.Blocked(new Vector3(200, 0, 0), new Vector3(200, 0, 150)));
    }

    [Fact]
    public void A_spot_on_the_next_corner_is_in_sight_past_the_skips()
    {
        var s = Crossroads();
        // a few metres into the side street: the line runs along street space all the way
        Assert.False(s.Blocked(Vector3.Zero, new Vector3(200, 0, 5)));
    }

    [Fact]
    public void Nothing_marked_hides_nothing_only_through_Any()
    {
        var s = new StreetSight();
        Assert.False(s.Any);
        Assert.True(s.Blocked(Vector3.Zero, new Vector3(100, 0, 0)));   // the caller asks Any first (Traffic.Hidden)
    }
}
