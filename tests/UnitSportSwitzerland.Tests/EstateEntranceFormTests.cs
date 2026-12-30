using UnitSport.Terrain;
using Xunit;
using static UnitSport.Terrain.EstateEntrance;

namespace UnitSport.Tests;

/// <summary>Which form an estate's entrance takes, and that its panel cuts no window (#3145).</summary>
public class EstateEntranceFormTests
{
    private static readonly Wall Tall = new(64f, 1f, false), Low = new(64f, 1f, true);

    private static Place? At(Wall w, float at, float from = 0f, float to = 64f, float sign = 1f, float shift = MaxShift) =>
        Choose(w, (from, to), at, sign, 1f, 2.1f, 12, shift);

    [Fact]
    public void The_fullest_form_that_fits_is_taken()
    {
        Assert.Equal(new Shape(1f, 2.1f, 12, true, false), At(Tall, 32f)!.Value.Shape);
        // room for the glass and the bells, not for the letterboxes
        Assert.Equal((0, true), At(Tall, 32f, 30.5f, 33.5f) is { } narrow ? (narrow.Shape.Boxes, narrow.Shape.SideGlass) : default);
        Assert.Equal((0, false), At(Tall, 32f, 31f, 33f) is { } bells ? (bells.Shape.Boxes, bells.Shape.SideGlass) : default);
        Assert.Null(At(Tall, 32f, 31.5f, 32.5f));
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(-1f)]
    public void It_stays_in_the_wall_left_to_it_and_cuts_no_window(float sign)
    {
        foreach (var w in new[] { Tall, Low })
            for (float u = 5f; u < 59f; u += 0.37f)
            {
                var p = At(w, u, u - 5f, u + 5f, sign)!.Value;
                var (a, b) = Reach(p.Shape);
                Assert.InRange(p.At + (sign > 0 ? a : -b), u - 5f, u + 5f);
                Assert.InRange(p.At + (sign > 0 ? b : -a), u - 5f, u + 5f);
                foreach (float end in new[] { p.From, p.To })
                {
                    float f = end / w.Column - MathF.Floor(end / w.Column);
                    Assert.False(f > w.Lo && f < w.Hi, $"door {u}: the panel ends at {f:F2} of a column, in its window");
                }
            }
    }

    [Fact]
    public void Moving_the_door_saves_a_window_where_there_are_no_shutters()
    {
        int still = 0, moved = 0;
        for (float u = 5f; u < 59f; u += 0.37f)
        {
            still += At(Tall, u, shift: 0f)!.Value.Windows;
            var p = At(Tall, u)!.Value;
            Assert.Equal(1, p.Windows);
            Assert.InRange(MathF.Abs(p.At - u), 0f, MaxShift + 1e-3f);
            moved += p.Windows;
        }
        Assert.True(moved < still);
    }

    [Theory]
    [InlineData(3, 6)]
    [InlineData(4, 9)]
    [InlineData(5, 12)]
    [InlineData(18, 12)]
    public void Letterboxes_are_two_a_landing_in_whole_rows(int storeys, int boxes) => Assert.Equal(boxes, BoxesFor(storeys));

    [Fact]
    public void Doors_kept_along_a_side_are_a_stairwell_and_a_flat_apart()
    {
        float wellW = UnitSport.Interiors.GarageRule.WellWidth(true), flat = UnitSport.Interiors.GarageRule.MinFlatSide;
        Assert.InRange(new Stairwells(-50f, 50f, wellW).Gap, 9.35f, 9.45f);
        Assert.False(new Stairwells(0f, wellW + 2f, wellW).Fits(12f, 2.7f));   // no flat beside the stairwell
        Assert.False(new Stairwells(0f, 40f, wellW).Fits(6.5f, 2.7f));          // too shallow for the stair
        Assert.True(new Stairwells(0f, 10f, wellW).Fits(8f, 2.7f));
        var random = new Random(3145);
        for (int round = 0; round < 200; round++)
        {
            float half = 10f + 100f * random.NextSingle();
            var side = new Stairwells(-half, half, wellW);
            var kept = new List<float>();
            foreach (float x in Enumerable.Range(0, 30).Select(_ => (2f * random.NextSingle() - 1f) * half).Order().ToList())
            {
                if (!side.Takes(x)) continue;
                side.Keep(x);
                kept.Add(x);
            }
            Assert.NotEmpty(kept);
            // the planner's own two conditions (InteriorGenerator.TryBlock), or it would leave a door with no stairwell behind
            for (int i = 1; i < kept.Count; i++)
            {
                Assert.True(kept[i] - kept[i - 1] >= wellW + flat + 0.3f);
                Assert.True(side.Well(kept[i]) - wellW / 2 >= side.Well(kept[i - 1]) + wellW / 2 + flat);
            }
        }
    }

    [Fact]
    public void A_block_with_more_entrances_than_it_can_have_keeps_sixteen_spread_along_it()
    {
        Assert.Equal(16, MaxDoors);
        Assert.Equal(new[] { 0, 1, 2 }, Spread(3, MaxDoors));
        Assert.Equal(16, Spread(16, MaxDoors).Count());
        foreach (int count in new[] { 17, 24, 64 })
        {
            var kept = Spread(count, MaxDoors).ToList();
            Assert.Equal(16, kept.Distinct().Count());
            Assert.Equal((0, count - 1), (kept[0], kept[^1]));
            var steps = kept.Zip(kept.Skip(1), (a, b) => b - a).ToList();
            Assert.True(steps.Max() - steps.Min() <= 1);
        }
    }

    [Fact]
    public void A_shops_glass_ends_before_the_entrances_panel_on_the_side_it_is_on()
    {
        // letterboxes to -1.9 m, glass and bells to +2.6 m of the entrance's own +X, which runs against the wall run
        Assert.Equal(6f - 2.0f, GlassRoom(6f, 1f, -1.9f, 2.6f), 3);
        Assert.Equal(6f - 2.7f, GlassRoom(-6f, 1f, -1.9f, 2.6f), 3);
        // any other door: short of the door alone, as before
        Assert.Equal(6f - 0.8f, GlassRoom(6f, 1f, 0f, 0f), 3);
        Assert.True(GlassRoom(1f, 1f, -1.9f, 2.6f) < 0f);
    }
}
