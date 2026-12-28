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
}
