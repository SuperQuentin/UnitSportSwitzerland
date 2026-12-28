using UnitSport.World;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>Who sees the glider pilot's rising specks (#2731, #2671).</summary>
public class ThermalCueRuleTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void OnlyAPilotSeesThem(bool flying, bool shown) => Assert.Equal(shown, ThermalCueRule.Shown(flying));
}
