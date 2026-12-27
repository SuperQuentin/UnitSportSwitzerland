using UnitSport.Terrain;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #2777: where a slope solid's register storeys end (the bare-wall audit's line), and when its base is dressed.
/// </summary>
public class StoreyFootTests
{
    private static float Line(int floors, float[] eaves, float[] grounds) =>
        StoreyFoot.Line(floors, (float[])eaves.Clone(), (float[])grounds.Clone());

    [Fact]
    public void A_slope_house_without_floors_ends_on_the_median_ground()
    {
        // its base on the low side's ground 12 m under the ground its roofs stand over
        Assert.Equal(412f, Line(0, [421f, 421f, 421f], [411f, 412f, 413f]), 3);
    }

    [Fact]
    public void Register_floors_reach_down_the_larger_of_their_height_and_the_eave_over_the_ground()
    {
        // two floors (7.6 m) are less than the eave's 9 m over the median ground
        Assert.Equal(412f, Line(2, [421f, 421f, 421f], [411f, 412f, 413f]), 3);
        // four floors (14.2 m) reach under a high ground
        Assert.Equal(406.8f, Line(4, [421f, 421f, 421f], [415f, 416f, 417f]), 3);
    }

    [Fact]
    public void Each_roof_face_is_measured_over_its_own_ground()
    {
        // over the ground under each: 1, 20 and 5 m, median 5; the median eave 20: the line 15, not 20 - median(9, 0, 25)
        Assert.Equal(15f, Line(0, [10f, 20f, 30f], [9f, 0f, 25f]), 3);
    }

    [Fact]
    public void No_roof_face_gives_no_line()
    {
        Assert.True(float.IsNaN(Line(0, [], [])));
    }

    [Fact]
    public void A_base_carries_whole_storeys_down_while_one_and_a_half_metres_are_left_under_them()
    {
        Assert.Equal(0, StoreyFoot.Carried(4.6f, 3.2f));    // 3.1 m over the least base: not a storey
        Assert.Equal(1, StoreyFoot.Carried(4.8f, 3.2f));    // one storey, 1.6 m of base
        Assert.Equal(3, StoreyFoot.Carried(12f, 3f));       // 10.5 m over the least base: three storeys, 3 m of base left
        Assert.Equal(0, StoreyFoot.Carried(-2f, 3f));       // the ground over the floor
        Assert.Equal(0, StoreyFoot.Carried(20f, 0f));       // no storeys
    }

    [Fact]
    public void A_dressed_walls_count_carries_the_grounds_depth_in_its_fraction()
    {
        float x = StoreyFoot.Carry(7, 12.34f);
        Assert.Equal(7f, System.MathF.Floor(x));
        Assert.Equal(12.34f, (x - 7f) * 100f, 2);
        Assert.Equal(7.999f, StoreyFoot.Carry(7, 150f), 4);   // the deepest it says: 99.9 m
        Assert.Equal(7f, StoreyFoot.Carry(7, -3f));           // the ground over the floor: nothing to carry
        // halfway along a wall the shader's interpolated value is the depth halfway, the count still whole
        float mid = (StoreyFoot.Carry(7, 4f) + StoreyFoot.Carry(7, 10f)) / 2f;
        Assert.Equal(7f, System.MathF.Floor(mid));
        Assert.Equal(7f, (mid - 7f) * 100f, 3);
    }

    [Fact]
    public void A_base_is_dressed_outside_a_town_from_three_metres()
    {
        Assert.True(StoreyFoot.Dressed(3f));
        Assert.False(StoreyFoot.Dressed(2.5f));
        Assert.True(StoreyFoot.DressedRun(town: false, runDrop: 0.5f));   // outside a town every run of a dressed solid
        Assert.True(StoreyFoot.DressedRun(town: true, runDrop: 9f));      // a town's tall plinth carries storeys down too
        Assert.False(StoreyFoot.DressedRun(town: true, runDrop: 2f));     // its shallow runs keep #2423's semi-basement
    }
}
