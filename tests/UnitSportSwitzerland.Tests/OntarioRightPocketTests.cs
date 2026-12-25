using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #2772: in Ontario, the rule that guesses pockets for a one-lane approach with no <c>turn:lanes</c> (#711, at the lights
/// whatever the speed, #971) builds no right-turn pocket. None of the 21 London approaches checked against aerials had one,
/// and 123 of the 163 approaches built wider than OSM's lanes tag ended in a guessed right-only lane. The guessed left pocket
/// stays, as most of the sample's lefts were real, and so does the Swiss guess.
/// </summary>
public sealed class OntarioRightPocketTests
{
    private const SignalMoves L = SignalMoves.Left, R = SignalMoves.Right;

    private static DesignRoad Road(string id, (double X, double Y) a, (double X, double Y) b) => new()
    {
        Id = id, Points = [new(a.X, a.Y), new(b.X, b.Y)], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde",
        Highway = "tertiary",
        Stretches = [new DesignStretch
        {
            From = 0, To = Math.Round(Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y))), Lanes = 2, LanesForward = 1, LanesBackward = 1,
        }],
    };

    /// <summary>A lit crossroads at (500, 500) of four two-lane streets, one lane each way, none with <c>turn:lanes</c>.</summary>
    private static RoadDesign Crossroads(string rules) => new()
    {
        Name = "ontario-right-pocket",
        Rules = rules,
        Area = new DesignArea { Origin = new(2930000, 1330000), TilesE = 1, TilesN = 1 },
        Roads =
        [
            Road("W", (100, 500), (500, 500)),
            Road("E", (500, 500), (900, 500)),
            Road("S", (500, 100), (500, 500)),
            Road("N", (500, 500), (500, 900)),
        ],
        Signals = [new DesignSignal { Id = "J", At = new(500, 500) }],
    };

    /// <summary>The west arm's car lanes at the lights (its arm points out west).</summary>
    private static SignalMoves[] West(RoadDesign design)
    {
        var tile = Assert.Single(DesignBuild.Run(design).RoadTiles);
        var a = tile.Approaches.Where(x => x.Signal >= 0).MinBy(x => Math.Abs(Math.IEEERemainder(x.Heading - Math.PI, 2 * Math.PI)))!;
        Assert.True(Math.Abs(Math.IEEERemainder(a.Heading - Math.PI, 2 * Math.PI)) < 0.3, "no west approach at the lights");
        return a.Lanes.Where(l => l.Kind == ApproachLaneKind.Car).Select(l => l.Moves).ToArray();
    }

    private static string Show(SignalMoves[] lanes) => string.Join(" | ", lanes);

    [Fact]
    public void Ontario_lights_guess_no_right_pocket()
    {
        var lanes = West(Crossroads("ontario"));
        Assert.True(lanes[^1] != R, Show(lanes));
    }

    [Fact]
    public void Ontario_lights_keep_the_guessed_left_pocket()
    {
        var lanes = West(Crossroads("ontario"));
        Assert.True(lanes.Length >= 2 && lanes[0] == L, Show(lanes));
    }

    [Fact]
    public void Swiss_lights_keep_the_guessed_right_pocket()
    {
        var lanes = West(Crossroads("switzerland"));
        Assert.True(lanes[^1] == R, Show(lanes));
    }
}
