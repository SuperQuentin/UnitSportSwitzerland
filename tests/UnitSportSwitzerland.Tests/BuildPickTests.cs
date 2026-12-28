using System.Numerics;
using UnitSport.Build;
using Xunit;

namespace UnitSport.Tests;

/// <summary>Which slot the hammer's ghost takes out over an edge or through a gap (#2398).</summary>
public class BuildPickTests
{
    private const float S = BuildGrid.Cell, H = BuildGrid.Storey;
    private const BuildMaterial Wood = BuildMaterial.Wood;

    private static Piece Floor(int x, int y, int z, bool grounded = false) =>
        new(Slot.Floor(x, y, z), PieceKind.Floor, 0, Wood, grounded);

    private static Piece Wall(int x, int y, int z, int side, bool grounded = false) =>
        new(Slot.Edge(x, y, z, side), PieceKind.Wall, 0, Wood, grounded);

    /// <summary>A raised platform: two floors at storey 1 (cells x 0..1) on two grounded pillars.</summary>
    private static List<Piece> Platform() => new()
    {
        new(Slot.Volume(0, 0, 0), PieceKind.Pillar, 0, Wood, true),
        new(Slot.Volume(1, 0, 0), PieceKind.Pillar, 0, Wood, true),
        Floor(0, 1, 0), Floor(1, 1, 0),
    };

    /// <summary>A sight from the eye of someone standing at (x, z) on storey <paramref name="level"/>.</summary>
    private static Sight From(float x, float z, int level, Vector3 dir, float length = 6.5f) =>
        new(new Vector3(x, level * H + 1.6f, z), Vector3.Normalize(dir), length);

    [Fact]
    public void Looking_level_over_the_edge_offers_the_next_cell_of_the_storey()
    {
        var pick = BuildPick.Level(Platform(), From(3.6f, 1.2f, 1, Vector3.UnitX), 1, 6.5f, Wood);
        Assert.Equal(Slot.Floor(2, 1, 0), pick?.Slot);
        Assert.True(pick!.Value.Held);
    }

    [Fact]
    public void Looking_level_takes_the_furthest_held_cell_in_reach()
    {
        // a wide platform (cells x 0..3 along the view): standing at its start, the last held cell in reach is offered
        var grid = Platform();
        grid.Add(Floor(2, 1, 0)); grid.Add(Floor(3, 1, 0));
        var pick = BuildPick.Level(grid, From(6f, 1.2f, 1, Vector3.UnitX), 1, 6.5f, Wood);
        Assert.Equal(Slot.Floor(4, 1, 0), pick?.Slot);   // cell 5's middle is 7.2 m out, past the reach, and touches nothing anyway
    }

    [Fact]
    public void Looking_level_with_nothing_to_hang_off_offers_nothing()
    {
        Assert.Null(BuildPick.Level(Platform(), From(30f, 1.2f, 1, Vector3.UnitX), 1, 6.5f, Wood));
        Assert.Null(BuildPick.Level(Platform(), From(3.6f, 1.2f, 1, Vector3.UnitY), 1, 6.5f, Wood));   // straight up: no way along
    }

    [Fact]
    public void A_bridge_ends_where_the_material_spans_and_says_so()
    {
        // wood spans 6: floors 1..6 off a grounded one stand; the 7th touches the 6th but nothing holds it
        int span = BuildGrid.Spec(Wood).Span;
        var grid = new List<Piece> { Floor(0, 0, 0, grounded: true) };
        for (int x = 1; x <= span; x++) grid.Add(Floor(x, 0, 0));
        var pick = BuildPick.Level(grid, From((span + 0.5f) * S, 1.2f, 0, Vector3.UnitX), 0, 6.5f, Wood);
        Assert.Equal(Slot.Floor(span + 1, 0, 0), pick?.Slot);
        Assert.False(pick!.Value.Held);
        Assert.NotNull(BuildGrid.CannotPlace(grid, new Piece(pick.Value.Slot, PieceKind.Floor, 0, Wood, false)));
    }

    [Fact]
    public void Looking_down_past_the_edge_takes_the_cell_beside_the_platform_not_the_ground()
    {
        var sight = From(3.6f, 1.2f, 1, new Vector3(1, -1, 0), length: 5.66f);   // the ground at y 0 is 5.66 m along
        var pick = BuildPick.Gap(Platform(), sight, Wood, 4f);
        Assert.Equal(Slot.Floor(2, 1, 0), pick?.Slot);
    }

    [Fact]
    public void A_gap_is_not_taken_when_the_ray_ends_before_the_storey_plane()
    {
        // the ray hits something 1 m out, before it gets down to the platform's plane
        Assert.Null(BuildPick.Gap(Platform(), From(3.6f, 1.2f, 1, new Vector3(1, -1, 0), length: 1f), Wood, 4f));
    }

    [Fact]
    public void A_gap_far_from_every_piece_is_not_taken()
    {
        Assert.Null(BuildPick.Gap(Platform(), From(30f, 1.2f, 1, new Vector3(1, -1, 0)), Wood, 4f));
    }

    [Fact]
    public void A_gap_above_a_wall_is_held_by_the_wall_top()
    {
        // a hut: grounded floor, four walls, a ceiling; outside it, looking up toward the plane of its ceiling
        var grid = new List<Piece> { Floor(0, 0, 0, grounded: true), Floor(0, 1, 0) };
        for (int side = 0; side < 4; side++) grid.Add(Wall(0, 0, 0, side));
        var pick = BuildPick.Gap(grid, From(6f, 1.2f, 0, new Vector3(-1, 0.5f, 0)), Wood, 4f);
        Assert.Equal(Slot.Floor(1, 1, 0), pick?.Slot);
    }

    [Fact]
    public void Looking_at_the_last_floor_offers_the_next_cell_on()
    {
        var at = new Vector3(4.4f, H + 0.1f, 1.2f);   // on the platform's last floor, near its edge
        var pick = BuildPick.Beyond(Platform(), 1, at, new Vector3(1, -0.3f, 0), Wood);
        Assert.Equal(Slot.Floor(2, 1, 0), pick?.Slot);
    }

    [Fact]
    public void Looking_at_a_floor_in_the_middle_offers_nothing_within_a_cell()
    {
        var grid = Platform();
        for (int x = 2; x <= 5; x++) grid.Add(Floor(x, 1, 0));
        Assert.Null(BuildPick.Beyond(grid, 1, new Vector3(2.4f, H + 0.1f, 1.2f), new Vector3(1, -0.3f, 0), Wood));
    }

    [Fact]
    public void Walls_look_back_from_the_end_of_the_ray_for_a_held_slot()
    {
        var grid = new List<Piece> { Floor(0, 0, 0, grounded: true), Floor(1, 0, 0) };
        var pick = BuildPick.Back(grid, From(1.2f, 1.2f, 0, Vector3.UnitX), PieceKind.Wall, Wood, 0);
        Assert.Equal(Slot.Edge(2, 0, 0, 3), pick?.Slot);   // the wall on the east edge of the last floor
    }

    [Fact]
    public void Walking_back_finds_nothing_when_nothing_holds_a_piece()
    {
        var grid = new List<Piece> { Floor(0, 0, 0, grounded: true) };
        Assert.Null(BuildPick.Back(grid, From(20f, 20f, 0, Vector3.UnitX), PieceKind.Wall, Wood, 0));
    }

    [Fact]
    public void The_slot_at_a_spot_is_as_it_always_was()
    {
        Assert.Equal(Slot.Floor(0, 0, 0), BuildPick.SlotAt(PieceKind.Floor, 0, new Vector3(1f, 0.1f, 1f), Vector3.UnitX, out _));
        Assert.Equal(Slot.Floor(1, 1, -1), BuildPick.SlotAt(PieceKind.Floor, 0, new Vector3(3f, 2.3f, -1f), Vector3.UnitX, out _));
        // an edge piece takes the nearest edge of the cell, R turns it
        Assert.Equal(Slot.Edge(0, 0, 0, 3), BuildPick.SlotAt(PieceKind.Wall, 0, new Vector3(0.2f, 0.1f, 1.2f), Vector3.UnitX, out _));
        Assert.Equal(Slot.Edge(0, 0, 0, 0), BuildPick.SlotAt(PieceKind.Wall, 1, new Vector3(0.2f, 0.1f, 1.2f), Vector3.UnitX, out _));
        // a volume faces the view, turned by R
        var roof = BuildPick.SlotAt(PieceKind.Roof, 1, new Vector3(1f, 0.1f, 1f), new Vector3(0, 0, 1), out int dir);
        Assert.Equal(Slot.Volume(0, 0, 0), roof);
        Assert.Equal(3, dir);
    }

    // ---- the storey one stands on (#3092) ----

    private static Vector3? Stood(List<Piece> grid, float feetX, Vector3 at, PieceKind kind = PieceKind.Stairs, int level = 1)
    {
        var feet = new Vector3(feetX, level * H, 1.2f);
        return BuildPick.OnStorey(grid, From(feetX, 1.2f, level, at - (feet + new Vector3(0, 1.6f, 0))), feet, level, 9f, kind, Wood);
    }

    private static (int X, int Level)? Cell(Vector3? p) =>
        p is { } v ? ((int)MathF.Floor(v.X / S), (int)MathF.Round(v.Y / H)) : null;

    [Fact]
    public void Standing_is_the_storey_of_the_floor_under_the_feet()
    {
        Assert.Equal(1, BuildPick.Standing(Platform(), new Vector3(1.2f, H, 1.2f)));
        Assert.Equal(1, BuildPick.Standing(Platform(), new Vector3(2 * S + 0.2f, H + 0.05f, 1.2f)));   // toes over the edge
        Assert.Null(BuildPick.Standing(Platform(), new Vector3(1.2f, 0f, 1.2f)));                      // under it
        Assert.Null(BuildPick.Standing(Platform(), new Vector3(2 * S + 1f, H, 1.2f)));                 // beside it
    }

    [Theory]
    [InlineData(PieceKind.Stairs)]
    [InlineData(PieceKind.Roof)]
    [InlineData(PieceKind.Wall)]
    [InlineData(PieceKind.Pillar)]
    public void Past_the_edge_and_level_into_the_air_stay_on_the_storey_stood_on(PieceKind kind)
    {
        var past = Stood(Platform(), 3.6f, new Vector3(2 * S + 0.5f, H, 1.2f), kind);
        Assert.Equal(1, Cell(past)?.Level);
        Assert.Equal(1, Cell(Stood(Platform(), 3.6f, new Vector3(20f, H + 1.6f, 1.2f), kind))?.Level);
    }

    [Fact]
    public void Stairs_past_the_edge_take_the_free_cell_beyond()
    {
        Assert.Equal((2, 1), Cell(Stood(Platform(), 3.6f, new Vector3(2 * S + 0.5f, H, 1.2f))));
        Assert.Equal((2, 1), Cell(Stood(Platform(), 3.6f, new Vector3(20f, H + 1.6f, 1.2f))));
        Assert.Equal((1, 1), Cell(Stood(Platform(), 1.2f, new Vector3(3.6f, H, 1.2f))));   // the floor looked at
    }

    [Fact]
    public void Below_is_meant_by_a_steep_look_past_the_edge_and_a_look_up_is_not_this_rule()
    {
        Assert.Null(Stood(Platform(), 2 * S - 0.25f, new Vector3(2 * S + 0.6f, 0f, 1.2f)));
        Assert.Null(Stood(Platform(), 3.6f, new Vector3(6f, H + 5f, 1.2f)));
        Assert.Null(Stood(Platform(), 3.6f, new Vector3(2 * S + 0.5f, H, 1.2f), PieceKind.Floor));
    }
}
