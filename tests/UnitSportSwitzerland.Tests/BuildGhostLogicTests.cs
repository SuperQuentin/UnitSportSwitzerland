using UnitSport.Build;
using Xunit;

namespace UnitSport.Tests;

/// <summary>What the hammer's ghost says about itself (#2429): stability, the arrow, the one reason.</summary>
public class BuildGhostLogicTests
{
    private static Piece Floor(int x, int y, int z, bool grounded = false, BuildMaterial m = BuildMaterial.Wood) =>
        new(Slot.Floor(x, y, z), PieceKind.Floor, 0, m, grounded);

    [Fact]
    public void A_floor_on_the_ground_is_solid_and_the_end_of_the_span_is_the_last_one()
    {
        Assert.Equal(1f, BuildGhostLogic.Support(0, 6));
        Assert.Equal(Stability.Solid, BuildGhostLogic.Level(0, 6));
        Assert.Equal(Stability.Solid, BuildGhostLogic.Level(3, 6));   // half the span is still solid
        Assert.Equal(Stability.Weak, BuildGhostLogic.Level(4, 6));
        Assert.Equal(Stability.Weak, BuildGhostLogic.Level(5, 6));
        Assert.Equal(Stability.Last, BuildGhostLogic.Level(6, 6));
        Assert.Equal(0f, BuildGhostLogic.Support(6, 6));
    }

    [Fact]
    public void Each_material_reads_against_its_own_span()
    {
        // sandbags (span 2): one step out is already half, the second is the last
        Assert.Equal(Stability.Solid, BuildGhostLogic.Level(1, BuildGrid.Spec(BuildMaterial.Sandbag).Span));
        Assert.Equal(Stability.Last, BuildGhostLogic.Level(2, BuildGrid.Spec(BuildMaterial.Sandbag).Span));
        // metal (span 10) is still solid five steps out; the same distance in stone (4) is past its span
        Assert.Equal(Stability.Solid, BuildGhostLogic.Level(5, BuildGrid.Spec(BuildMaterial.Metal).Span));
        Assert.Equal(Stability.Last, BuildGhostLogic.Level(4, BuildGrid.Spec(BuildMaterial.Stone).Span));
    }

    [Fact]
    public void The_word_is_never_the_colour_alone()
    {
        Assert.Equal("Solid", BuildGhostLogic.Word(Stability.Solid));
        Assert.Equal("Weak", BuildGhostLogic.Word(Stability.Weak));
        Assert.Equal("Last one", BuildGhostLogic.Word(Stability.Last));
    }

    [Fact]
    public void An_arrow_only_where_turning_changes_what_you_see()
    {
        Assert.Equal(GhostArrow.Climb, BuildGhostLogic.Arrow(PieceKind.Stairs));
        Assert.Equal(GhostArrow.Ridge, BuildGhostLogic.Arrow(PieceKind.Roof));
        Assert.Equal(GhostArrow.TurnLeft, BuildGhostLogic.Arrow(PieceKind.CornerLeft));
        Assert.Equal(GhostArrow.TurnRight, BuildGhostLogic.Arrow(PieceKind.CornerRight));
        foreach (var k in new[] { PieceKind.Floor, PieceKind.Wall, PieceKind.WindowWall, PieceKind.DoorWall, PieceKind.HalfWall, PieceKind.Pillar })
            Assert.Equal(GhostArrow.None, BuildGhostLogic.Arrow(k));
    }

    [Fact]
    public void The_arrow_follows_what_BuildPick_does_with_a_turn()
    {
        // an edge piece: a turn moves it to another edge of the cell, the piece itself is symmetric
        var a = BuildPick.SlotAt(PieceKind.Wall, 0, new(1f, 0.5f, 0.2f), new(0, 0, -1), out _);
        var b = BuildPick.SlotAt(PieceKind.Wall, 1, new(1f, 0.5f, 0.2f), new(0, 0, -1), out _);
        Assert.NotEqual(a, b);
        // a floor ignores it
        Assert.Equal(BuildPick.SlotAt(PieceKind.Floor, 0, new(1f, 0.5f, 0.2f), new(0, 0, -1), out int d0),
            BuildPick.SlotAt(PieceKind.Floor, 3, new(1f, 0.5f, 0.2f), new(0, 0, -1), out int d3));
        Assert.Equal(d0, d3);
        // stairs and a roof take their direction from it
        BuildPick.SlotAt(PieceKind.Stairs, 0, new(1f, 0.5f, 0.2f), new(0, 0, -1), out int s0);
        BuildPick.SlotAt(PieceKind.Stairs, 1, new(1f, 0.5f, 0.2f), new(0, 0, -1), out int s1);
        Assert.NotEqual(s0, s1);
    }

    [Fact]
    public void Check_gives_the_distance_support_gives_and_the_reason_CannotPlace_gives()
    {
        var pieces = new List<Piece> { Floor(0, 0, 0, grounded: true) };
        for (int x = 1; x <= 6; x++) pieces.Add(Floor(x, 0, 0));

        Assert.Null(BuildGrid.Check(pieces, Floor(0, 0, 5, grounded: true), out int onGround));
        Assert.Equal(0, onGround);
        // the 7th floor out from the grounded one: past wood's span of 6
        var last = Floor(7, 0, 0);
        Assert.NotNull(BuildGrid.Check(pieces, last, out int refused));
        Assert.Equal(-1, refused);
        Assert.Equal(BuildGrid.CannotPlace(pieces, last), BuildGrid.Check(pieces, last, out _));
        // one nearer is the last it allows
        var shorter = pieces.Take(6).ToList();
        Assert.Null(BuildGrid.Check(shorter, Floor(6, 0, 0), out int atEnd));
        Assert.Equal(BuildGrid.Spec(BuildMaterial.Wood).Span, atEnd);
        Assert.Equal(Stability.Last, BuildGhostLogic.Level(atEnd, BuildGrid.Spec(BuildMaterial.Wood).Span));
    }

    [Fact]
    public void The_reason_is_shown_once_at_the_ghost_or_at_the_centre_when_there_is_none()
    {
        Assert.Equal("", BuildGhostLogic.CentreReason(ghostShown: true, "Too far away."));
        Assert.Equal("Too far away.", BuildGhostLogic.CentreReason(ghostShown: false, "Too far away."));
    }
}
