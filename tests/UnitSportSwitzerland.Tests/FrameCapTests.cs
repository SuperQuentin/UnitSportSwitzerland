using UnitSport.Core;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>The frame caps (src/Core/FrameCapPlan.cs, linked in, #3115).</summary>
public class FrameCapTests
{
    [Theory]
    [InlineData(30, false, false, 30)]
    [InlineData(30, true, false, 0)]
    [InlineData(30, false, true, 0)]   // recording, VR, an export
    [InlineData(0, false, false, 0)]   // --bgfps 0
    public void TheBackgroundCapsOnlyAnIdleUnfocusedGame(int fps, bool focused, bool busy, int cap) =>
        Assert.Equal(cap, FrameCapPlan.Background(fps, focused, busy));

    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(0, 30, 0, 30)]
    [InlineData(144, 30, 60, 30)]
    [InlineData(20, 30, 30, 20)]   // a lower limit already set stays
    [InlineData(0, 30, 10, 10)]
    public void TheLowestLimitHolds(int own, int loading, int background, int limit) =>
        Assert.Equal(limit, FrameCapPlan.Limit(own, loading, background));
}
