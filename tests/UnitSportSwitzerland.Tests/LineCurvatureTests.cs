using Godot;
using UnitSport.Player;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The curvature a driven line reports (#3401: it was half the true one, so every bend was driven √2 too fast).</summary>
public class LineCurvatureTests
{
    // the point s metres along a bend of radius r (turn +1: left) that starts northward (-Z), on a slope
    private static Vector3 On(float r, int turn, float s) =>
        new(-turn * r * (1f - Mathf.Cos(s / r)), s * 0.05f, -r * Mathf.Sin(s / r));

    [Theory]
    [InlineData(12f)]
    [InlineData(20f)]
    [InlineData(60f)]
    [InlineData(200f)]
    public void ABendReadsAsItsOwnRadiusAndSide(float r)
    {
        foreach (int turn in new[] { 1, -1 })
            foreach (float half in new[] { 4f, 6f })
            {
                float k = LineCurvature.At(On(r, turn, 10f - half), On(r, turn, 10f), On(r, turn, 10f + half), half);
                Assert.Equal(turn, Mathf.Sign(k));
                Assert.InRange(1f / Mathf.Abs(k), r * 0.97f, r * 1.03f);
            }
    }

    [Fact]
    public void AStraightAndAStubHaveNoCurvature()
    {
        Assert.Equal(0f, LineCurvature.At(new(0, 0, 6), new(0, 0, 0), new(0, 0, -6), 6f), 5);
        Assert.Equal(0f, LineCurvature.At(new(0, 0, 0.5f), new(0, 0, 0), new(3, 0, -5), 6f));
    }
}
