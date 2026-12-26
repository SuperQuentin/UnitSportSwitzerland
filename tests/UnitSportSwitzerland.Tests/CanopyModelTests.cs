using System;
using System.Collections.Generic;
using UnitSport.Styles;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The exposure under trees (#2731).</summary>
public class CanopyModelTests
{
    private const float Eye = 1.7f;

    /// <summary>A wood 420 m by 120 m, its edge along z = 0: trees 10 to 29 m high about 6 m apart, one in eight missing.</summary>
    private static readonly List<(float X, float Z, float Height)> Wood = MakeWood();

    private static List<(float, float, float)> MakeWood()
    {
        var random = new Random(1);
        var trees = new List<(float, float, float)>();
        for (int i = -5; i < 65; i++)
            for (int j = 0; j < 20; j++)
            {
                float x = i * 6 + 4.4f * random.NextSingle(), z = j * 6 + 4.4f * random.NextSingle(), h = 10 + 19 * MathF.Sqrt(random.NextSingle());
                if (random.NextSingle() >= 0.12f) trees.Add((x, z, h));
            }
        return trees;
    }

    private static float Hidden(IEnumerable<(float X, float Z, float Height)> trees, float x, float z, float eye = Eye)
    {
        var parts = new float[CanopyModel.Parts];
        foreach (var t in trees) CanopyModel.Add(parts, t.X - x, t.Z - z, t.Height - eye, t.Height * 0.26f);
        return CanopyModel.Hidden(parts);
    }

    private static float Stops(float x, float z) => MathF.Log2(CanopyModel.Gain(Hidden(Wood, x, z), 0f));

    [Fact]
    public void Beside_a_wood_nothing_changes()
    {
        for (float x = 60; x < 300; x += 2)
        {
            foreach (float z in new[] { -6f, -8f, -15f, -40f }) Assert.Equal(0f, Stops(x, z));
            Assert.InRange(Stops(x, -3f), 0f, 0.1f);   // under the outermost boughs, which reach 3 to 7 m
        }
    }

    [Fact]
    public void Inside_a_wood_the_eye_opens_fully()
    {
        for (float x = 60; x < 300; x += 2) Assert.Equal(CanopyModel.MostStops, Stops(x, 20f), 2);
        Assert.True(CanopyModel.MostStops <= 1f);
    }

    [Theory]
    [InlineData(0f, 5f)]
    [InlineData(5f, 5f)]
    [InlineData(0f, 20f)]
    [InlineData(5f, 20f)]
    public void Along_the_edge_it_does_not_pump(float z, float speed)
    {
        const float Step = 0.1f;
        float gain = CanopyModel.Gain(Hidden(Wood, 60, z), 0f);
        for (float x = 60; x < 300; x += speed * Step)
        {
            float next = CanopyModel.Follow(gain, CanopyModel.Gain(Hidden(Wood, x, z), 0f), Step);
            Assert.InRange(MathF.Abs(MathF.Log2(next / gain)) / Step, 0f, 0.3f);   // stops a second
            gain = next;
        }
    }

    [Fact]
    public void Over_the_tops_nothing_changes() => Assert.Equal(0f, Hidden(Wood, 150, 50, eye: 30f));

    [Fact]
    public void A_street_with_trees_stays_as_it_is()
    {
        var row = new List<(float, float, float)>();
        for (int i = -5; i <= 5; i++) { row.Add((i * 10, 9, 18)); row.Add((i * 10, -9, 18)); }
        Assert.Equal(1f, CanopyModel.Gain(Hidden(row, 0, 0), 0f));
    }

    [Fact]
    public void By_night_the_eye_is_open_already() => Assert.Equal(1f, CanopyModel.Gain(1f, 1f));

    [Fact]
    public void It_follows_alike_at_every_frame_rate()
    {
        float slow = CanopyModel.Follow(1f, 1.8f, 1f), fast = 1f;
        for (int i = 0; i < 100; i++) fast = CanopyModel.Follow(fast, 1.8f, 0.01f);
        Assert.Equal(slow, fast, 3);
    }
}
