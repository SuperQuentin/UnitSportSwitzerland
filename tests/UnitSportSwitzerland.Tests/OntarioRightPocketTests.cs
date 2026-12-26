using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #2772: in Ontario, the rule that guesses pockets for a one-lane approach with no <c>turn:lanes</c> (#711, at the lights
/// whatever the speed, #971) builds no right-turn pocket. None of the 21 London approaches checked against aerials had one,
/// and 123 of the 163 approaches built wider than OSM's lanes tag ended in a guessed right-only lane. The guessed left pocket
/// stays on secondary roads and larger (real on 7-9 of 10 sampled); on smaller ones with OSM's lanes tagged, OSM's lane count is
/// the whole approach (3 of 11 sampled had a left pocket). Without a lanes tag the left guess stays in every class, and the Swiss
/// guess is untouched.
/// </summary>
public sealed class OntarioRightPocketTests
{
    private const SignalMoves L = SignalMoves.Left, R = SignalMoves.Right;

    private static DesignRoad Road(string id, (double X, double Y) a, (double X, double Y) b, string highway, bool tagged) => new()
    {
        Id = id, Points = [new(a.X, a.Y), new(b.X, b.Y)], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde",
        Highway = highway,
        Stretches = [new DesignStretch
        {
            From = 0, To = Math.Round(Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y))),
            Lanes = tagged ? 2 : null, LanesForward = tagged ? 1 : null, LanesBackward = tagged ? 1 : null,
        }],
    };

    /// <summary>
    /// A lit crossroads at (500, 500) of four two-lane streets of OSM class <paramref name="highway"/>, one lane each way (tagged
    /// <c>lanes=2</c> unless <paramref name="tagged"/> is false), none with <c>turn:lanes</c>.
    /// </summary>
    private static RoadDesign Crossroads(string rules, string highway = "secondary", bool tagged = true) => new()
    {
        Name = "ontario-right-pocket",
        Rules = rules,
        Area = new DesignArea { Origin = new(2930000, 1330000), TilesE = 1, TilesN = 1 },
        Roads =
        [
            Road("W", (100, 500), (500, 500), highway, tagged),
            Road("E", (500, 500), (900, 500), highway, tagged),
            Road("S", (500, 100), (500, 500), highway, tagged),
            Road("N", (500, 500), (500, 900), highway, tagged),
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
    public void Ontario_secondary_keeps_the_guessed_left_pocket()
    {
        var lanes = West(Crossroads("ontario", "secondary"));
        Assert.True(lanes.Length == 2 && lanes[0] == L, Show(lanes));
    }

    [Fact]
    public void Ontario_tertiary_with_its_lanes_tagged_gets_osms_one_lane()
    {
        var lanes = West(Crossroads("ontario", "tertiary"));
        Assert.True(lanes.Length == 1, Show(lanes));
    }

    [Fact]
    public void Ontario_tertiary_without_a_lanes_tag_keeps_the_left_guess()
    {
        var lanes = West(Crossroads("ontario", "tertiary", tagged: false));
        Assert.True(lanes.Length == 2 && lanes[0] == L, Show(lanes));
    }

    [Fact]
    public void Swiss_lights_keep_both_guessed_pockets()
    {
        var lanes = West(Crossroads("switzerland", "tertiary"));
        Assert.True(lanes.Length == 3 && lanes[0] == L && lanes[^1] == R, Show(lanes));
    }
}
