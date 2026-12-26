using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Where OSM marks a lane for a turn, an unmarked lane beside it (empty or <c>none</c>) does not also make that turn on Ontario
/// tiles, unless no other lane could serve a movement allowed there (London trailer shot 8, Adelaide St N at Kipps Ln: a guide
/// line curved through the junction as if two lanes turned right). Swiss tiles keep OSM's unmarked lanes making every move.
/// </summary>
public sealed class UnmarkedLaneTurnTests
{
    private static DesignStretch Lanes(int forward, int backward, params string[] turns) => new()
    {
        From = 0, To = 400, LanesForward = forward, LanesBackward = backward,
        TurnForward = turns.Length == 0 ? null : turns.Select(t => t.Length == 0 ? new List<string>() : t.Split(';').ToList()).ToList(),
    };

    private static DesignRoad Road(string id, (double X, double Y) a, (double X, double Y) b, DesignStretch? lanes = null) => new()
    {
        Id = id, Points = [new(a.X, a.Y), new(b.X, b.Y)], Class = "10m Strasse", Importance = "Durchgangsstrasse", Owner = "Kanton",
        Highway = "primary", Stretches = lanes is null ? null : [lanes],
    };

    /// <summary>A lit junction: the west arm arrives with <paramref name="west"/>'s lanes, the south one (if any) with <paramref name="south"/>'s.</summary>
    private static RoadDesign Junction(string rules, DesignStretch west, DesignStretch? south, bool north) => new()
    {
        Name = "unmarked-lanes",
        Rules = rules,
        Area = new DesignArea { Origin = new(2930000, 1330000), TilesE = 1, TilesN = 1 },
        Roads =
        [
            Road("W", (100, 500), (500, 500), west),
            Road("E", (500, 500), (900, 500), new DesignStretch { From = 0, To = 400, LanesForward = 2, LanesBackward = 2 }),
            Road("S", (500, 100), (500, 500), south ?? new DesignStretch { From = 0, To = 400, LanesForward = 2, LanesBackward = 2 }),
            .. north ? [Road("N", (500, 500), (500, 900), new DesignStretch { From = 0, To = 400, LanesForward = 2, LanesBackward = 2 })] : Array.Empty<DesignRoad>(),
        ],
        Signals = [new DesignSignal { Id = "J", At = new(500, 500) }],
    };

    /// <summary>The car lanes of the approach whose arm points out <paramref name="heading"/> (radians, east 0).</summary>
    private static List<ApproachLane> Approach(RoadDesign design, double heading)
    {
        var tile = Assert.Single(DesignBuild.Run(design).RoadTiles);
        var a = tile.Approaches.MinBy(x => Math.Abs(Math.IEEERemainder(x.Heading - heading, 2 * Math.PI)))!;
        Assert.True(Math.Abs(Math.IEEERemainder(a.Heading - heading, 2 * Math.PI)) < 0.3, $"no approach heading {heading:0.00}");
        return a.Lanes.Where(l => l.Kind == ApproachLaneKind.Car).ToList();
    }

    private static string Show(List<ApproachLane> lanes) => string.Join(" | ", lanes.Select(l => l.Moves));

    [Fact]
    public void Ontario_an_unmarked_lane_beside_a_right_lane_does_not_turn_right()
    {
        // left|||right on a crossroads' west arm: the two unmarked lanes go straight on, one lane turns each way
        var lanes = Approach(Junction("ontario", Lanes(4, 2, "left", "", "", "right"), south: null, north: true), Math.PI);
        Assert.True(lanes.Count(l => (l.Moves & SignalMoves.Right) != 0) == 1, Show(lanes));
        Assert.True(lanes.Count(l => (l.Moves & SignalMoves.Left) != 0) == 1, Show(lanes));
        Assert.True(lanes.Count(l => l.Moves == SignalMoves.Through) >= 2, Show(lanes));
    }

    [Fact]
    public void Ontario_a_tees_unmarked_lane_beside_a_left_lane_turns_right_only()
    {
        // the stem of a T (no north arm) arrives left|none: the left lane turns left, the unmarked one is all the right turn has
        var lanes = Approach(Junction("ontario", Lanes(2, 2), south: Lanes(2, 1, "left", "none"), north: false), -Math.PI / 2);
        Assert.True(lanes.Count == 2 && lanes[0].Moves == SignalMoves.Left && lanes[1].Moves == SignalMoves.Right, Show(lanes));
    }

    [Fact]
    public void Ontario_an_unmarked_lane_keeps_a_turn_no_marked_lane_serves()
    {
        // left|| on a crossroads: no lane is marked right, so the unmarked kerb lane keeps the right turn (and goes straight on)
        var lanes = Approach(Junction("ontario", Lanes(3, 2, "left", "", ""), south: null, north: true), Math.PI);
        Assert.True(lanes.Count(l => (l.Moves & SignalMoves.Left) != 0) == 1, Show(lanes));
        Assert.True((lanes[^1].Moves & SignalMoves.Right) != 0, Show(lanes));
        // and only the kerb lane (#2821): the unmarked lane between goes straight on
        Assert.True(lanes.Count(l => (l.Moves & SignalMoves.Right) != 0) == 1, Show(lanes));
        Assert.True(lanes.Count(l => l.Moves == SignalMoves.Through) >= 1, Show(lanes));
    }

    [Fact]
    public void Swiss_unmarked_lanes_still_make_every_move()
    {
        var lanes = Approach(Junction("switzerland", Lanes(4, 2, "left", "", "", "right"), south: null, north: true), Math.PI);
        Assert.True(lanes.Count(l => (l.Moves & SignalMoves.Right) != 0) > 1, Show(lanes));
    }
}
