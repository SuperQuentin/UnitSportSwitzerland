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
    public void A_semi_basement_row_stays_alone_and_becomes_a_storey_when_storeys_follow_under_it()
    {
        // bb1's tall plinth (2538_1152 #210): its row of semi-basement windows stays the floor's first storey down, the
        // storeys carried under it, 1.5 m of base at the least
        Assert.Equal(0, StoreyFoot.Carried(4.5f, 3f, semi: true));   // the row and 1.5 m: nothing to carry, the row stays
        Assert.Equal(2, StoreyFoot.Carried(7.5f, 3f, semi: true));   // one storey under it: the row becomes a storey too (#3191)
        Assert.Equal(3, StoreyFoot.Carried(11.7f, 3.3f, semi: true));   // bb1: the row and two under it, ordinary storeys
        Assert.Equal(3, StoreyFoot.Carried(11.7f, 3.3f));            // a dressed base has no row to keep
    }

    [Fact]
    public void A_footing_piece_takes_its_walls_colour_bytes()
    {
        // #3091: the house's own number rides in the wall colour's bytes (each modulo 5); a footing piece under its wall
        // triangle takes that colour as it is, so the storeys it carries down get the wall's shutters and lights
        var wall = FacadeColours.Own(new Godot.Color(0.62f, 0.55f, 0.47f, 0.8f), 123456789u);
        var colours = new Godot.Color[12];
        for (int i = 0; i < colours.Length; i++) colours[i] = new Godot.Color(0.3f, 0.2f, 0.1f);
        colours[6] = colours[7] = colours[8] = wall;   // its wall triangle, from vertex 6
        var piece = StoreyFoot.WallColour(colours, at: 6);
        Assert.NotNull(piece);
        static int Byte(float c) => (int)System.MathF.Round(c * 255f);
        Assert.Equal(Byte(wall.R), Byte(piece!.Value.R));
        Assert.Equal(Byte(wall.G), Byte(piece.Value.G));
        Assert.Equal(Byte(wall.B), Byte(piece.Value.B));
        Assert.Equal(wall.A, piece.Value.A);
        Assert.Null(StoreyFoot.WallColour(colours, at: -1));   // a solid not in the main mesh
        Assert.Null(StoreyFoot.WallColour(colours, at: 12));   // past its end
    }

    [Fact]
    public void A_semi_basement_window_is_shortened_to_stand_over_the_ground()
    {
        Assert.Equal(1.75f, StoreyFoot.SemiWindowFoot(3.3f, 11.7f), 3);   // bb1: the street far under it, #2423's window
        Assert.Equal(1.05f, StoreyFoot.SemiWindowFoot(3f, 1.2f), 3);      // a Geneva front: the pavement 1.2 m under the floor
        Assert.True(float.IsNaN(StoreyFoot.SemiWindowFoot(3f, 0.6f)));     // Lutry's high end: 0.2 m would show, none
        Assert.True(float.IsNaN(StoreyFoot.SemiWindowFoot(3f, 0.85f)));    // 0.45 m of its 1.5 m: under a third, a slot (#3238)
        Assert.Equal(0.9f, StoreyFoot.SemiWindowFoot(3f, 1.05f), 3);       // 0.65 m: over a third, drawn
    }

    [Fact]
    public void An_opening_the_ground_covers_at_either_corner_is_left_out()
    {
        // Lutry: a semi-basement's window band (its lower edge 1.75 m under the floor) where the pavement falls along the wall
        Assert.True(StoreyFoot.OpeningStays(1.75f, 2.0f, 2.4f, window: false));
        Assert.False(StoreyFoot.OpeningStays(1.75f, 1.5f, 2.4f, window: false));   // half covered at its upper corner
        // Saillon: a window carried down keeps 0.8 m over the ground at both corners
        Assert.True(StoreyFoot.OpeningStays(4.0f, 4.8f, 5.5f, window: true));
        Assert.False(StoreyFoot.OpeningStays(4.0f, 4.7f, 5.5f, window: true));
        Assert.False(StoreyFoot.OpeningStays(0.5f, 0.4f, 0.4f, window: false));   // under the ground: never
        // Saillon's uphill side: a ground-storey window 1 m over the floor where the ground rises 0.5 m over it at one corner
        Assert.False(StoreyFoot.OpeningStays(-1f, 0.2f, -0.5f, window: true));
        Assert.True(StoreyFoot.OpeningStays(-1f, 0.2f, 0f, window: true));        // a level street a little under the floor
    }

    [Fact]
    public void A_dressed_walls_count_carries_the_grounds_depth_in_its_fraction()
    {
        float x = StoreyFoot.Carry(7, 12.34f);
        Assert.Equal(7f, System.MathF.Floor(x));
        Assert.Equal(12.34f, StoreyFoot.DropOf(x), 2);
        Assert.Equal(7.999f, StoreyFoot.Carry(7, 150f), 4);   // the deepest it says: 89.9 m
        Assert.Equal(-3f, StoreyFoot.DropOf(StoreyFoot.Carry(7, -3f)), 3);   // an uphill side: the ground 3 m over the floor
        Assert.Equal(-9f, StoreyFoot.DropOf(StoreyFoot.Carry(7, -40f)), 3);   // the highest it says
        Assert.True(float.IsNaN(StoreyFoot.DropOf(7f)));                     // a whole count: not known
        // halfway along a wall the shader's interpolated value is the depth halfway, the count still whole
        float mid = (StoreyFoot.Carry(7, 4f) + StoreyFoot.Carry(7, 10f)) / 2f;
        Assert.Equal(7f, System.MathF.Floor(mid));
        Assert.Equal(7f, StoreyFoot.DropOf(mid), 3);
    }

    [Fact]
    public void A_base_is_dressed_outside_a_town_from_three_metres()
    {
        Assert.True(StoreyFoot.Dressed(town: false, deepest: 3f));
        Assert.False(StoreyFoot.Dressed(town: false, deepest: 2.5f));
        Assert.False(StoreyFoot.Dressed(town: true, deepest: 9f));   // a town keeps #2423's plinth (its semi-basement walls carry)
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
    [Fact]
    public void A_ground_line_clear_of_the_ground_between_its_ends_is_left_as_it_was()
    {
        // a street 1.2 m under the floor at both ends, the pavement between them no higher
        Assert.Equal((1.2f, 1.2f), StoreyFoot.RaiseLine(1.2f, 1.2f, new[] { 0.25f, 0.5f, 0.75f }, new[] { 1.3f, 1.2f, 1.25f }));
        // a sloping street: the line follows it
        Assert.Equal((0.5f, 2.5f), StoreyFoot.RaiseLine(0.5f, 2.5f, new[] { 0.5f }, new[] { 1.5f }));
    }

    [Fact]
    public void A_pavement_between_a_walls_corners_raises_its_ground_line_over_every_sample()
    {
        // #3238: a road's camber 0.6 m over the straight line in the middle of a level 12 m wall
        float[] at = { 0.25f, 0.5f, 0.75f }, drop = { 1.0f, 0.6f, 1.0f };
        var (d0, d1) = StoreyFoot.RaiseLine(1.2f, 1.2f, at, drop);
        for (int i = 0; i < at.Length; i++) Assert.True(d0 + (d1 - d0) * at[i] <= drop[i] + 1e-4f, $"sample {i} under the line");
        // both ends lowered alike: keeping one end costs as much and tilts the line
        Assert.Equal(0.6f, d0, 3);
        Assert.Equal(0.6f, d1, 3);
        // a bump near one end: that end is lowered, the far one kept
        (d0, d1) = StoreyFoot.RaiseLine(2f, 2f, new[] { 0.1f, 0.5f }, new[] { 1.5f, 2f });
        Assert.Equal(2f, d1, 3);
        Assert.True(d0 + (d1 - d0) * 0.1f <= 1.5f + 1e-4f);
        Assert.Equal(1.3f / 0.9f, d0, 3);
    }
    [Fact]
    public void The_ground_line_stays_clear_a_window_past_its_triangles_ends()
    {
        // #3238: the shader carries a triangle's line on to a window's far side across the seam with the next triangle;
        // a pavement rising past the far end (share 1.2) lowers the line there, and the samples inside stay clear
        float[] at = { 0.5f, 1.2f }, drop = { 1.0f, 0.4f };
        var (d0, d1) = StoreyFoot.RaiseLine(1.0f, 1.0f, at, drop);
        for (int i = 0; i < at.Length; i++) Assert.True(d0 + (d1 - d0) * at[i] <= drop[i] + 1e-3f, $"sample {i} under the line");
        Assert.True(d0 + d1 > 1.0f, "kept more than both lowered alike");
        // past the near end (share -0.2) too
        (d0, d1) = StoreyFoot.RaiseLine(1.0f, 1.0f, new[] { -0.2f, 0.5f }, new[] { 0.4f, 1.0f });
        Assert.True(d0 + (d1 - d0) * -0.2f <= 0.4f + 1e-3f);
        Assert.True(d0 + (d1 - d0) * 0.5f <= 1.0f + 1e-3f);
    }
}
