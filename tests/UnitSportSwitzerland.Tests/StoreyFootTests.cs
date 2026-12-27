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
    public void A_base_is_dressed_outside_a_town_from_three_metres()
    {
        Assert.True(StoreyFoot.Dressed(town: false, deepest: 3f));
        Assert.False(StoreyFoot.Dressed(town: false, deepest: 2.5f));
        Assert.False(StoreyFoot.Dressed(town: true, deepest: 9f));   // a town keeps #2423's plinth
    }

    [Fact]
    public void A_building_with_its_own_semi_basement_windows_keeps_them()
    {
        // bb1 (2538_1152 #210): a Lausanne block whose ground falls 11.7 m under its floor, a row of #2423's semi-basement
        // windows under its ground floor; #3077's first pictures showed them gone (they were taken with #2841's town rule)
        Assert.False(StoreyFoot.Dressed(town: true, deepest: 11.7f, semiBasements: true));
        Assert.False(StoreyFoot.Dressed(town: false, deepest: 11.7f, semiBasements: true));   // not outside a town either
        Assert.True(StoreyFoot.Dressed(town: false, deepest: 11.7f, semiBasements: false));
    }
}
