using UnitSport.Build;
using UnitSport.Items;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The build wheel's decisions (#2414): counts, why a piece is dimmed, what letting go picks, tap or hold.</summary>
public class BuildWheelLogicTests
{
    private static Func<ItemId, int> Pack(int planks = 0, int stone = 0, int scrap = 0, int screws = 0, int sandbags = 0) => id => id switch
    {
        ItemId.WoodPlanks => planks,
        ItemId.Stone => stone,
        ItemId.ScrapMetal => scrap,
        ItemId.Screws => screws,
        ItemId.SandBag => sandbags,
        _ => 0,
    };

    private static string Name(ItemId id) => id.ToString();

    [Fact]
    public void The_count_is_what_the_scarcest_item_pays_for()
    {
        Assert.Equal(3, BuildWheelLogic.CanPay(PieceKind.Wall, BuildMaterial.Wood, Pack(planks: 17)));   // 5 planks each
        Assert.Equal(5, BuildWheelLogic.CanPay(PieceKind.Pillar, BuildMaterial.Wood, Pack(planks: 17)));   // a pillar costs about half: 3
        // metal needs scrap AND screws: 4 + 2 each, screws run out first
        Assert.Equal(2, BuildWheelLogic.CanPay(PieceKind.Floor, BuildMaterial.Metal, Pack(scrap: 40, screws: 5)));
        Assert.Equal(0, BuildWheelLogic.CanPay(PieceKind.Floor, BuildMaterial.Wood, Pack()));
    }

    [Fact]
    public void A_material_that_does_not_make_the_piece_pays_for_none_and_says_so()
    {
        var floor = BuildWheelLogic.Row(PieceKind.Floor, BuildMaterial.Sandbag, Pack(sandbags: 99), Name);
        Assert.Equal(PieceStatus.NotAllowed, floor.Status);
        Assert.False(floor.Pickable);
        Assert.True(floor.Dimmed);
        Assert.Equal(0, floor.Count);
        Assert.Contains("walls", floor.Why, StringComparison.OrdinalIgnoreCase);
        Assert.NotEmpty(floor.Short);

        var wall = BuildWheelLogic.Row(PieceKind.HalfWall, BuildMaterial.Sandbag, Pack(sandbags: 6), Name);
        Assert.Equal(PieceStatus.Ok, wall.Status);
        Assert.Equal(3, wall.Count);   // 2 sandbags each (half)
    }

    [Fact]
    public void An_unaffordable_piece_is_dimmed_with_what_is_missing_but_can_be_picked()
    {
        var row = BuildWheelLogic.Row(PieceKind.Wall, BuildMaterial.Stone, Pack(stone: 5), Name);
        Assert.Equal(PieceStatus.Short, row.Status);
        Assert.True(row.Dimmed);
        Assert.True(row.Pickable);
        Assert.Equal(0, row.Count);
        Assert.Contains("3", row.Short);
        Assert.Contains("Stone", row.Short);
        Assert.Contains("3 more Stone", row.Why);
    }

    [Fact]
    public void Metal_names_the_item_that_is_short()
    {
        var row = BuildWheelLogic.Row(PieceKind.Wall, BuildMaterial.Metal, Pack(scrap: 10, screws: 1), Name);
        Assert.Equal(PieceStatus.Short, row.Status);
        Assert.Contains("Screws", row.Short);
    }

    [Fact]
    public void Every_piece_has_a_row_in_every_material_and_none_is_removed()
    {
        foreach (var m in Enum.GetValues<BuildMaterial>())
            foreach (var k in BuildGrid.Kinds)
            {
                var row = BuildWheelLogic.Row(k, m, Pack(), Name);
                Assert.Equal(k, row.Kind);
                Assert.Equal(BuildGrid.Allowed(k, m), row.Pickable);
                Assert.Equal(PieceStatus.Ok != row.Status, row.Dimmed);
                if (row.Dimmed) Assert.NotEmpty(row.Short);
            }
        Assert.Equal(10, BuildGrid.Kinds.Length);
    }

    [Fact]
    public void Costs_give_have_and_need_per_item()
    {
        var lines = BuildWheelLogic.Costs(PieceKind.Floor, BuildMaterial.Metal, Pack(scrap: 3, screws: 9));
        Assert.Equal(2, lines.Count);
        Assert.Equal(new CostLine(ItemId.ScrapMetal, 3, 4), lines[0]);
        Assert.False(lines[0].Enough);
        Assert.True(lines[1].Enough);
    }

    [Fact]
    public void Materials_step_round_the_row_both_ways()
    {
        Assert.Equal(BuildMaterial.Stone, BuildWheelLogic.StepMaterial(BuildMaterial.Wood, 1));
        Assert.Equal(BuildMaterial.Sandbag, BuildWheelLogic.StepMaterial(BuildMaterial.Wood, -1));
        Assert.Equal(BuildMaterial.Wood, BuildWheelLogic.StepMaterial(BuildMaterial.Sandbag, 1));
    }

    [Fact]
    public void Letting_go_on_a_piece_picks_it_in_the_shown_material()
    {
        int roof = Array.IndexOf(BuildWheelLogic.Order, PieceKind.Roof);
        var pick = BuildWheelLogic.Resolve(roof, PieceKind.Floor, BuildMaterial.Wood, BuildMaterial.Metal);
        Assert.Equal(new WheelPick(PieceKind.Roof, BuildMaterial.Metal), pick);
    }

    [Fact]
    public void Letting_go_with_nothing_aimed_keeps_the_piece_and_a_material_change()
    {
        var pick = BuildWheelLogic.Resolve(-1, PieceKind.Wall, BuildMaterial.Wood, BuildMaterial.Stone);
        Assert.Equal(new WheelPick(PieceKind.Wall, BuildMaterial.Stone), pick);
    }

    [Fact]
    public void A_material_the_kept_piece_does_not_allow_is_not_applied()
    {
        // a floor cannot be sandbags: the floor stays wood
        var pick = BuildWheelLogic.Resolve(-1, PieceKind.Floor, BuildMaterial.Wood, BuildMaterial.Sandbag);
        Assert.Equal(new WheelPick(PieceKind.Floor, BuildMaterial.Wood), pick);
    }

    [Fact]
    public void A_piece_the_shown_material_does_not_make_cannot_be_picked()
    {
        int roof = Array.IndexOf(BuildWheelLogic.Order, PieceKind.Roof);
        var pick = BuildWheelLogic.Resolve(roof, PieceKind.Wall, BuildMaterial.Stone, BuildMaterial.Sandbag);
        Assert.Equal(new WheelPick(PieceKind.Wall, BuildMaterial.Sandbag), pick);   // nothing picked; the wall takes the sandbags
        var floorAim = BuildWheelLogic.Resolve(0, PieceKind.Pillar, BuildMaterial.Stone, BuildMaterial.Sandbag);
        Assert.Equal(new WheelPick(PieceKind.Pillar, BuildMaterial.Stone), floorAim);
    }

    [Fact]
    public void A_cancel_changes_nothing()
    {
        int roof = Array.IndexOf(BuildWheelLogic.Order, PieceKind.Roof);
        var pick = BuildWheelLogic.Close(false, roof, PieceKind.Floor, BuildMaterial.Wood, BuildMaterial.Metal);
        Assert.Equal(new WheelPick(PieceKind.Floor, BuildMaterial.Wood), pick);
        Assert.Equal(new WheelPick(PieceKind.Roof, BuildMaterial.Metal),
            BuildWheelLogic.Close(true, roof, PieceKind.Floor, BuildMaterial.Wood, BuildMaterial.Metal));
    }

    [Fact]
    public void It_stays_open_only_with_the_hammer_in_a_usable_body()
    {
        Assert.True(BuildWheelLogic.StaysOpen(true, true));
        Assert.False(BuildWheelLogic.StaysOpen(false, true));   // put away
        Assert.False(BuildWheelLogic.StaysOpen(true, false));   // mounted, downed, in a menu
    }

    [Fact]
    public void A_short_press_is_a_tap_when_it_lets_go()
    {
        var g = new TapHold();
        g.Press(10.0);
        Assert.Equal(PressGesture.None, g.Update(10.1, true));
        Assert.Equal(PressGesture.Tap, g.Update(10.2, false));
        Assert.Equal(PressGesture.None, g.Update(10.3, false));   // decided once
    }

    [Fact]
    public void A_long_press_is_a_hold_once_and_its_release_is_nothing()
    {
        var g = new TapHold();
        g.Press(5.0);
        Assert.Equal(PressGesture.None, g.Update(5.4, true));
        Assert.Equal(PressGesture.Hold, g.Update(5.0 + BuildWheelLogic.HoldSeconds, true));
        Assert.Equal(PressGesture.None, g.Update(5.8, true));
        Assert.Equal(PressGesture.None, g.Update(6.2, false));   // no turn on the release after a hold
        Assert.False(g.Active);
    }

    [Fact]
    public void Nothing_is_decided_without_a_press()
    {
        var g = new TapHold();
        Assert.Equal(PressGesture.None, g.Update(1.0, false));
        g.Press(1.0);
        g.Cancel();
        Assert.Equal(PressGesture.None, g.Update(1.1, false));
    }

    // ---- take back on the wheel (#2434) ----

    [Fact]
    public void The_row_has_five_choices_and_wraps_round_them()
    {
        Assert.Equal(4, BuildWheelLogic.StepChoice(3, 1));   // sandbags, then take back
        Assert.Equal(0, BuildWheelLogic.StepChoice(4, 1));   // and round to wood
        Assert.Equal(4, BuildWheelLogic.StepChoice(0, -1));
        Assert.Equal(3, BuildWheelLogic.StepChoice(4, -1));
        Assert.Equal(BuildWheelLogic.TakeBackChoice, BuildWheelLogic.Choice(BuildMaterial.Wood, takeBack: true));
        Assert.Equal((int)BuildMaterial.Metal, BuildWheelLogic.Choice(BuildMaterial.Metal, takeBack: false));
    }

    [Fact]
    public void Letting_go_on_take_back_enters_the_mode_whatever_is_aimed()
    {
        var aimed = BuildWheelLogic.Decide(true, takeBackShown: true, takeBackNow: false, Array.IndexOf(BuildWheelLogic.Order, PieceKind.Roof), PieceKind.Wall, BuildMaterial.Stone, BuildMaterial.Metal);
        Assert.Equal(new WheelPick(PieceKind.Wall, BuildMaterial.Stone, true), aimed);   // the piece and material in hand are kept
        var none = BuildWheelLogic.Decide(true, true, false, -1, PieceKind.Wall, BuildMaterial.Stone, BuildMaterial.Metal);
        Assert.Equal(aimed, none);
    }

    [Fact]
    public void A_material_leaves_the_mode_and_picks_as_before()
    {
        var pick = BuildWheelLogic.Decide(true, false, takeBackNow: true, Array.IndexOf(BuildWheelLogic.Order, PieceKind.Roof), PieceKind.Wall, BuildMaterial.Stone, BuildMaterial.Metal);
        Assert.Equal(new WheelPick(PieceKind.Roof, BuildMaterial.Metal), pick);
        Assert.False(pick.TakeBack);
        var kept = BuildWheelLogic.Decide(true, false, true, -1, PieceKind.Wall, BuildMaterial.Stone, BuildMaterial.Wood);
        Assert.Equal(new WheelPick(PieceKind.Wall, BuildMaterial.Wood), kept);   // nothing aimed: the piece kept, the material changed
    }

    [Fact]
    public void Cancel_changes_nothing_in_either_direction()
    {
        Assert.Equal(new WheelPick(PieceKind.Wall, BuildMaterial.Stone, true),
            BuildWheelLogic.Decide(false, takeBackShown: false, takeBackNow: true, 2, PieceKind.Wall, BuildMaterial.Stone, BuildMaterial.Metal));
        Assert.Equal(new WheelPick(PieceKind.Wall, BuildMaterial.Stone, false),
            BuildWheelLogic.Decide(false, takeBackShown: true, takeBackNow: false, 2, PieceKind.Wall, BuildMaterial.Stone, BuildMaterial.Metal));
    }

    [Fact]
    public void The_ring_has_every_piece_once_with_the_floor_at_the_bottom_and_each_sector_picks_its_own()
    {
        Assert.Equal(BuildGrid.Kinds.OrderBy(k => k), BuildWheelLogic.Order.OrderBy(k => k));
        Assert.Equal(PieceKind.Roof, BuildWheelLogic.Order[0]);
        Assert.Equal(PieceKind.Floor, BuildWheelLogic.Order[BuildWheelLogic.Order.Length / 2]);
        for (int i = 0; i < BuildWheelLogic.Order.Length; i++)
            Assert.Equal(BuildWheelLogic.Order[i],
                BuildWheelLogic.Resolve(i, PieceKind.Floor, BuildMaterial.Wood, BuildMaterial.Wood).Kind);
        Assert.Equal(PieceKind.Roof, BuildWheelLogic.StepKind(PieceKind.Pillar, 1));
        Assert.Equal(PieceKind.Pillar, BuildWheelLogic.StepKind(PieceKind.Roof, -1));
    }
}
