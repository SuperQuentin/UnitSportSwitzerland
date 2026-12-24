using System;
using System.Numerics;
using UnitSport.Concert;
using Xunit;

namespace UnitSport.Tests;

/// <summary>Whom a shot of the lead widens for (<see cref="PairFraming"/>, #2597): only somebody at about the lead's depth.</summary>
public class PairFramingTests
{
    // a lens at chest height looking down +Z at a lead d metres off; +Z is deeper, X is across the picture
    private static PairView Shot(float d, float tanV = 0.3f) => new(new Vector3(0, 1.3f, 0), new Vector3(0, 1.3f, d), new Vector3(0, 1.3f, d), tanV);

    private static PairOther At(float x, float z, int id = 1, bool op = false) => new(new Vector3(x, 1.3f, z), id, op);

    private static int Choose(PairView view, params PairOther[] others)
    {
        var state = new PairState();
        return PairFraming.Choose(view, others, ref state, 1f / 60f, false);
    }

    [Fact]
    public void SomebodyAtTheSameDepthWidens() => Assert.Equal(0, Choose(Shot(10), At(1.5f, 10.5f)));

    [Fact]
    public void AMusicianThreeMetresUpstageDoesNot() => Assert.Equal(-1, Choose(Shot(12), At(1f, 15f)));

    [Fact]
    public void OnACloseCameraOneMetreNearerAtTheFramesEdgeDoesNot()
    {
        // 3.6 m from the lead: a metre is within 1.5 m but over a quarter of the depth
        Assert.Equal(-1, Choose(Shot(3.6f), At(1.3f, 2.6f)));
        Assert.Equal(0, Choose(Shot(10), At(1.3f, 9f)));
    }

    [Fact]
    public void SomebodyWorkingACameraNeverDoes() => Assert.Equal(-1, Choose(Shot(10), At(1.5f, 10f, op: true)));

    [Fact]
    public void ANearerOneAtTheWrongDepthDoesNotHideTheRightOne() =>
        Assert.Equal(1, Choose(Shot(10), At(0.3f, 12.2f, id: 1), At(2.6f, 10f, id: 2)));

    [Fact]
    public void SomebodyOscillatingAboutTheLimitDoesNotToggle()
    {
        var state = new PairState();
        int changes = 0;
        bool was = false;
        var others = new PairOther[1];
        for (int f = 0; f < 600; f++)
        {
            // 0.4 m either side of the limit, every two seconds
            others[0] = At(1f, 10f + PairFraming.Depth + 0.4f * MathF.Sin(f / 60f * MathF.PI));
            bool now = PairFraming.Choose(Shot(10), others, ref state, 1f / 60f, false) >= 0;
            if (now != was) changes++;
            was = now;
        }
        Assert.Equal(1, changes);
    }

    [Fact]
    public void LetGoItRestsBeforeTakingAnybodyInAgain()
    {
        var state = new PairState();
        var near = new[] { At(1f, 10f) };
        var far = new[] { At(1f, 13f) };
        Assert.Equal(0, PairFraming.Choose(Shot(10), near, ref state, 0.1f, false));
        Assert.Equal(-1, PairFraming.Choose(Shot(10), far, ref state, 0.1f, false));
        Assert.Equal(-1, PairFraming.Choose(Shot(10), near, ref state, 0.5f, false));
        Assert.Equal(-1, PairFraming.Choose(Shot(10), near, ref state, 0.6f, false));
        Assert.Equal(0, PairFraming.Choose(Shot(10), near, ref state, 0.1f, false));
    }

    [Fact]
    public void TheSeparationIsMeasuredAcrossThePicture() =>
        Assert.Equal(2f, PairFraming.Across(Vector3.Zero, Vector3.UnitZ, new(0, 0, 10), new(2, 0, 11)), 4);
}
