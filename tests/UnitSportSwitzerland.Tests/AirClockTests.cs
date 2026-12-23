using System.Text.RegularExpressions;
using UnitSport.Core;
using UnitSport.World;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>The clock the air goes by (#2643): the day picks the wind, the hour the thermals. It sets the static <see cref="SimClock"/>.</summary>
[Collection(SimClockTests.Collection)]
public class AirClockTests
{
    public AirClockTests() => SimClock.Reset();

    /// <summary>A day of 24 min (60 environment seconds to the simulated one) from 0, the sky six hours on.</summary>
    private static readonly AirClock Clock = new(0, 0, 6 * 3600, 24f);

    [Fact]
    public void The_speed_counts_once()
    {
        // 1000 s of the server's clock at 8x: 8000 simulated, 480 000 of the environment's, 5.56 days
        SimClock.Set(0, 0, 8);
        double simNow = SimClock.SimAt(1000);
        Assert.Equal(5, Clock.DayAt(simNow));
        Assert.Equal(480_000 / 3600.0 % 24 + 6, Clock.HourAt(simNow), 6);
    }

    [Fact]
    public void A_change_of_speed_does_not_change_the_wind()
    {
        // 700 s at 1x: day 0; faster from then on, the day is still that one, and the next comes 740 simulated seconds later
        SimClock.Set(700, 700, 8);
        Assert.Equal(0, Clock.DayAt(SimClock.SimAt(700.001)));
        Assert.Equal(AirLift.WindOf(0), AirLift.WindOf(Clock.DayAt(SimClock.SimAt(792))));
        Assert.Equal(1, Clock.DayAt(SimClock.SimAt(793)));
    }

    /// <summary>The gliders' air, the windsocks and the runway in use: whoever works the day out alone may take another clock.
    /// Only <c>--airfieldcheck</c> does, to compare the air's wind with the sky's own day.</summary>
    [Fact]
    public void Everyone_takes_the_wind_from_one_place()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "project.godot"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var own = new Regex(@"\bAirLift\.WindOf\(|\bTerrain\.(DayAt|HourAt)\(");
        var found = Directory.EnumerateFiles(Path.Combine(dir!.FullName, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !Path.GetFileName(f).StartsWith("AirLift", StringComparison.Ordinal) && Path.GetFileName(f) != "AirfieldCheck.cs" && own.IsMatch(File.ReadAllText(f)))
            .Select(f => Path.GetRelativePath(dir.FullName, f)).ToList();
        Assert.True(found.Count == 0, "ask AirLiftField.WindNow (or DayNow) for the wind: " + string.Join(", ", found));
    }
}
