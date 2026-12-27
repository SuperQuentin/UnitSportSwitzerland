using UnitSport.Terrain;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #2777: a slope solid's storeys stand on their own foot, not on the low side's base. The storeys' height is the larger of
/// the register's floors and the median eave over the ground; a foot under 2 m over the floor stays the floor, so a house on
/// level ground or one whose register storeys fill the height down to the low side keeps its windows to the ground.
/// </summary>
public class StoreyFootTests
{
    private static float Foot(int floors, float floorY, float maxY, float[] eaves, float[] grounds) =>
        StoreyFoot.Of(floors, floorY, maxY, (float[])eaves.Clone(), (float[])grounds.Clone());

    [Fact]
    public void A_house_on_level_ground_keeps_its_storeys_on_its_floor()
    {
        // seated 0.8 m under the ground, its eaves 10 m over it
        Assert.Equal(400f, Foot(0, 400f, 414f, [410.8f, 410.8f, 410.8f], [400.8f, 400.8f, 400.8f]));
    }

    [Fact]
    public void A_slope_house_without_floors_stands_on_the_median_ground()
    {
        // its base on the low side's ground 12 m under the ground its roofs stand over
        Assert.Equal(412f, Foot(0, 400f, 425f, [421f, 421f, 421f], [411f, 412f, 413f]), 3);
    }

    [Fact]
    public void Register_floors_that_fill_the_height_to_the_low_side_keep_their_windows()
    {
        // six floors of 3.3 m and the attic reach from the eave to 0.2 m over the floor
        Assert.Equal(400f, Foot(6, 400f, 425f, [421f, 421f, 421f], [411f, 412f, 413f]));
    }

    [Fact]
    public void Register_floors_short_of_the_height_stand_on_the_lower_of_their_foot_and_the_ground()
    {
        // two floors (7.6 m) would put the foot 413.4 m up, over the median ground: the eave's height over the ground wins
        Assert.Equal(412f, Foot(2, 400f, 425f, [421f, 421f, 421f], [411f, 412f, 413f]), 3);
        // under a high ground, four floors (14.2 m) put the foot under it: the register's storeys show down to 406.8 m
        Assert.Equal(406.8f, Foot(4, 400f, 425f, [421f, 421f, 421f], [415f, 416f, 417f]), 3);
    }

    [Fact]
    public void Each_roof_face_is_measured_over_its_own_ground()
    {
        // over the ground under each: 1, 20 and 5 m, median 5; the median eave 20: the foot 15, not 20 - median(9, 0, 25)
        Assert.Equal(15f, Foot(0, 0f, 40f, [10f, 20f, 30f], [9f, 0f, 25f]), 3);
    }

    [Fact]
    public void A_foot_too_close_to_the_top_or_with_no_roof_stays_the_floor()
    {
        Assert.Equal(400f, Foot(0, 400f, 414f, [413f], [412f]));
        Assert.Equal(400f, Foot(0, 400f, 414f, [], []));
    }

    [Fact]
    public void A_run_shows_one_garden_floor_where_its_ground_falls_two_metres_and_stays_within_a_storey_and_two()
    {
        Assert.False(StoreyFoot.Garden(0.5f, 1.5f));   // the ground at the foot: the facade's own ground floor
        Assert.True(StoreyFoot.Garden(2f, 2f));
        Assert.True(StoreyFoot.Garden(5.3f, 5.3f));
        Assert.True(StoreyFoot.Garden(3f, 9f));        // a run down a sloping street: its high end within reach
        Assert.False(StoreyFoot.Garden(8f, 12f));      // deeper all along, a base is a base
    }

    [Fact]
    public void A_solid_whose_floors_fill_its_height_stays_on_the_floor_without_its_ground()
    {
        Assert.True(StoreyFoot.OnTheFloor(2, 400f, 408f));     // two floors, 7.6 m of them in 8 m
        Assert.True(StoreyFoot.OnTheFloor(0, 400f, 404f));     // too short for a raise and a wall over it
        Assert.False(StoreyFoot.OnTheFloor(2, 400f, 420f));    // 12 m to spare: the ground decides
        Assert.False(StoreyFoot.OnTheFloor(0, 400f, 420f));
        // never wrong: where it says floor, Of says floor for any ground
        Assert.Equal(400f, Foot(2, 400f, 408f, [407f, 407f], [380f, 380f]));
    }

    [Fact]
    public void A_footing_is_dressed_under_a_raised_foot_or_outside_a_town_from_three_metres()
    {
        Assert.True(StoreyFoot.Dressed(raised: true, town: true, deepest: 0f));
        Assert.True(StoreyFoot.Dressed(raised: false, town: false, deepest: 3f));
        Assert.False(StoreyFoot.Dressed(raised: false, town: false, deepest: 2.5f));
        Assert.False(StoreyFoot.Dressed(raised: false, town: true, deepest: 9f));   // a town keeps #2423's plinth
    }
}
