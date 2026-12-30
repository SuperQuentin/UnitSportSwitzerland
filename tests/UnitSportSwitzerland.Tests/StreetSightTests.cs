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

    // (#3411, item 7) a big square, 150 m a side, framed by one two-way road, with nothing else round it
    private static readonly Vector3[] SquareRing =
    [
        new(-75, 0, -75), new(75, 0, -75), new(75, 0, 75), new(-75, 0, 75), new(-75, 0, -75),
    ];

    [Fact]
    public void A_big_square_with_few_roads_is_no_town()
    {
        // the place factor counts weighted road only: the square itself adds nothing, as open ground or as "houses". Its ring,
        // 600 m of a two-lane road (Traffic.CarWeight: 0.7 a lane m), is 0.84 km against the town's 4 x PlaceRefKm
        float ringKm = 0f;
        for (int i = 0; i + 1 < SquareRing.Length; i++) ringKm += SquareRing[i].DistanceTo(SquareRing[i + 1]) / 1000f;
        float weighted = ringKm * 2 * 0.7f;
        Assert.True(TrafficRings.PlaceShare(weighted, 1f) < 2f);   // Traffic.TownFactor: under it, no sight hiding at all
        // a town takes four times the reference disc's road; the ring is about a sixth of that
        Assert.True(weighted < 4f * TrafficRings.PlaceRefKm / 5f);   // under a fifth
    }

    [Fact]
    public void Across_a_square_with_no_path_is_hidden_and_with_one_in_sight()
    {
        // in a town, a square with no path across counts as houses: a car on its far side is out of sight (the known cost: it may
        // show up across one); a walkway across opens it
        var s = new StreetSight();
        s.Mark(SquareRing);
        var near = new Vector3(0, 0, -75);
        var far = new Vector3(0, 0, 75);
        Assert.True(s.Blocked(near, far));
        s.Mark([near, far]);
        Assert.False(s.Blocked(near, far));
    }
}
