using UnitSport.Styles;
using UnitSport.World;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>Who sees the glider pilot's rising specks (#2731).</summary>
public class ThermalCueRuleTests
{
    [Theory]
    [InlineData(VisualStyle.Ps1, false, true)]
    [InlineData(VisualStyle.Ps1, true, true)]
    [InlineData(VisualStyle.Cartoon, false, true)]
    [InlineData(VisualStyle.Cartoon, true, true)]
    [InlineData(VisualStyle.RealisticLow, false, false)]
    [InlineData(VisualStyle.RealisticLow, true, true)]
    [InlineData(VisualStyle.RealisticHigh, false, false)]
    [InlineData(VisualStyle.RealisticHigh, true, true)]
    public void RealisticShowsThemInFlightOnly(VisualStyle style, bool flying, bool shown) =>
        Assert.Equal(shown, ThermalCueRule.Shown(style, flying));
}
