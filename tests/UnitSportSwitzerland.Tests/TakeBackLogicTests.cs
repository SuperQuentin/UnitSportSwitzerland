using UnitSport.Build;
using UnitSport.Items;
using Xunit;

namespace UnitSport.Tests;

/// <summary>What the hammer's take-back mode says about the piece looked at (#2434).</summary>
public class TakeBackLogicTests
{
    private static Piece At(int x, int y, int z, PieceKind kind, bool grounded = false, BuildMaterial m = BuildMaterial.Wood) =>
        new(kind == PieceKind.Floor ? Slot.Floor(x, y, z) : Slot.Edge(x, y, z, 0), kind, 0, m, grounded);

    [Fact]
    public void Only_your_own_pieces_are_yours()
    {
        Assert.True(TakeBackLogic.Mine("local", "local"));       // offline
        Assert.True(TakeBackLogic.Mine("Anna", "anna"));         // the name as the server shows it
        Assert.False(TakeBackLogic.Mine("Ben", "Anna"));
        Assert.False(TakeBackLogic.Mine("(match)", "Anna"));     // a match's prefab
        Assert.False(TakeBackLogic.Mine("(match)", "local"));    // and offline
        Assert.True(TakeBackLogic.Mine("Ben", null));            // own name not known yet: the server decides
        Assert.True(TakeBackLogic.Mine("Ben", ""));
    }

    [Fact]
    public void The_reasons_are_the_servers_words()
    {
        Assert.Null(TakeBackLogic.Refusal(true, true));
        Assert.Equal("That is not yours.", TakeBackLogic.Refusal(false, true));
        Assert.Equal("Too far away.", TakeBackLogic.Refusal(true, false));
        Assert.Equal("That is not yours.", TakeBackLogic.Refusal(false, false));   // whose it is comes first, as on the server
    }

    [Fact]
    public void The_refund_is_the_full_cost()
    {
        string Name(ItemId id) => id switch { ItemId.WoodPlanks => "Wood planks", ItemId.ScrapMetal => "Scrap metal", ItemId.Screws => "Screws", _ => id.ToString() };
        Assert.Equal("+5 Wood planks", TakeBackLogic.RefundText(PieceKind.Wall, BuildMaterial.Wood, Name));
        Assert.Equal("+4 Scrap metal, +2 Screws", TakeBackLogic.RefundText(PieceKind.Floor, BuildMaterial.Metal, Name));
        Assert.Equal("+3 Wood planks", TakeBackLogic.RefundText(PieceKind.Pillar, BuildMaterial.Wood, Name));   // half, rounded up
    }

    [Fact]
    public void A_wall_that_carries_floors_takes_them_down_with_it()
    {
        // a grounded wall on the edge between cells z 0 and z -1 carries a floor in each: both rest on its top
        var wall = At(0, 0, 0, PieceKind.Wall, grounded: true);
        var floorA = At(0, 1, 0, PieceKind.Floor);
        var floorB = At(0, 1, -1, PieceKind.Floor);
        var grid = new[] { wall, floorA, floorB };
        var falling = TakeBackLogic.Falling(grid, wall.Slot);
        Assert.Equal(2, falling.Count);
        Assert.DoesNotContain(wall, falling);
        Assert.Empty(TakeBackLogic.Falling(grid, floorB.Slot));   // a floor on top holds nothing up
    }

    [Fact]
    public void The_fall_line_is_truthful_about_what_becomes_of_them()
    {
        Assert.Equal("", TakeBackLogic.FallText(0, false, 40));
        Assert.Equal("1 piece will fall, lost", TakeBackLogic.FallText(1, false, 40));
        Assert.Equal("3 pieces will fall, lost", TakeBackLogic.FallText(3, false, 40));
        Assert.Equal("3 pieces will fall, 40% left as rubble", TakeBackLogic.FallText(3, true, 40));
    }
}
