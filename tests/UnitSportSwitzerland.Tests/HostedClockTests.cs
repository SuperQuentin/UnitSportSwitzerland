using System.Globalization;
using UnitSport.Net;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>The flags a hosted game's server gets from the host's Start time and Day length (#2962).</summary>
public class HostedClockTests
{
    [Fact]
    public void TheDayLengthFollowsTheTime_WhichStopsTheClock() =>
        Assert.Equal(["--time", "7.5", "--daylength", "30"], HostedClock.Args(7.5f, 30));

    [Fact]
    public void AStoppedClockStaysStopped() =>
        Assert.Equal(["--time", "21", "--daylength", "0"], HostedClock.Args(21, 0));

    [Fact]
    public void NumbersAreInvariant_OnAFrenchMachine()
    {
        var was = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("fr-CH");
            Assert.Equal("23.99", HostedClock.Args(23.99f, 24)[1]);
        }
        finally { CultureInfo.CurrentCulture = was; }
    }
}
