using System;
using UnitSport.Styles;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The exposure under trees (#2731).</summary>
public class CanopyModelTests
{
    /// <summary>The sky hidden in a wood of 20 m conifers this far apart, an eye 1.7 m over the ground in the middle of four.</summary>
    private static float Wood(float spacing, float eye = 1.7f)
    {
        float sum = 0f;
        for (int i = -20; i < 20; i++)
            for (int j = -20; j < 20; j++)
            {
                float x = (i + 0.5f) * spacing, z = (j + 0.5f) * spacing;
                sum += CanopyModel.Share(MathF.Sqrt(x * x + z * z), 20f - eye, 5f);
            }
        return CanopyModel.Hidden(sum);
    }

    [Fact]
    public void The_eye_opens_fully_in_a_forest_and_not_at_all_in_the_open()
    {
        Assert.Equal(1f, CanopyModel.Gain(0f, 0f));
        Assert.Equal(MathF.Pow(2f, CanopyModel.MostStops), CanopyModel.Gain(Wood(6f), 0f), 3);
        Assert.InRange(CanopyModel.Gain(Wood(16f), 0f), 1f, 1.1f);
    }

    [Fact]
    public void A_road_between_two_rows_of_trees_stays_as_it_is()
    {
        float sum = 0f;
        for (int i = -5; i <= 5; i++)
            sum += 2f * CanopyModel.Share(MathF.Sqrt(9f * 9f + i * i * 100f), 16f, 4.5f);
        Assert.InRange(CanopyModel.Gain(CanopyModel.Hidden(sum), 0f), 1f, 1.1f);
    }

    [Fact]
    public void Above_the_tops_nothing_is_hidden() => Assert.Equal(0f, Wood(6f, eye: 21f));

    [Fact]
    public void One_tree_hides_less_the_farther_it_stands()
    {
        float last = 1.01f;
        for (float d = 0f; d < 40f; d += 0.5f)
        {
            float share = CanopyModel.Share(d, 18f, 5f);
            Assert.InRange(share, 0f, last);
            last = share;
        }
        Assert.Equal(0f, last);
    }

    [Fact]
    public void By_night_the_eye_is_open_already() => Assert.Equal(1f, CanopyModel.Gain(1f, 1f));

    [Fact]
    public void The_gain_follows_over_about_a_second_whatever_the_frame_rate()
    {
        float slow = CanopyModel.Follow(1f, 1.8f, 1f), fast = 1f;
        for (int i = 0; i < 100; i++) fast = CanopyModel.Follow(fast, 1.8f, 0.01f);
        Assert.Equal(slow, fast, 3);
        Assert.InRange(slow, 1.4f, 1.7f);
    }
}
