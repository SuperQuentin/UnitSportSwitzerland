using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #2527: OSM's <c>turn:lanes</c> ending on a way short of the junction (Oxford St E at Highbury Ave N: tagged on the ways that stop
/// 55-60 m before it, the last way untagged) are carried along the chain to the junction on Ontario tiles, where it is safe: the
/// ways meet where no other car road joins, are of one class and have as many lanes that way. Otherwise the lanes are guessed
/// as before (#711), and Swiss tiles never carry them.
/// </summary>
public sealed class CarriedTurnLanesTests
{
    private const SignalMoves L = SignalMoves.Left, T = SignalMoves.Through, R = SignalMoves.Right;

    private static DesignStretch Lanes(int forward, params string[] turns) => new()
    {
        From = 0, To = 1000, LanesForward = forward, LanesBackward = 2,
        TurnForward = turns.Length == 0 ? null : turns.Select(t => t.Length == 0 ? new List<string>() : t.Split(';').ToList()).ToList(),
    };

    private static DesignRoad Road(string id, (double X, double Y) a, (double X, double Y) b, DesignStretch lanes) => new()
    {
        Id = id, Points = [new(a.X, a.Y), new(b.X, b.Y)], Class = "10m Strasse", Importance = "Durchgangsstrasse", Owner = "Kanton",
        Highway = "primary",
        Stretches = [new DesignStretch
        {
            From = 0, To = Math.Round(Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y))), LanesForward = lanes.LanesForward,
            LanesBackward = lanes.LanesBackward, TurnForward = lanes.TurnForward,
        }],
    };

    /// <summary>
    /// A lit crossroads at (500, 500). The west arm is two ways meeting at (380, 500): the far one tagged
    /// <c>left;through|through|through|right</c> on <paramref name="farLanes"/> lanes, the last one untagged on 4. With
    /// <paramref name="sideStreet"/> a street joins where they meet.
    /// </summary>
    private static RoadDesign Split(string rules, int farLanes = 4, bool sideStreet = false)
    {
        var two = new DesignStretch { From = 0, To = 1000, LanesForward = 2, LanesBackward = 2 };
        string[] turns = farLanes == 4 ? ["left;through", "through", "through", "right"] : ["left;through", "through", "right"];
        return new()
        {
            Name = "carried-turn-lanes",
            Rules = rules,
            Area = new DesignArea { Origin = new(2930000, 1330000), TilesE = 1, TilesN = 1 },
            Roads =
            [
                Road("W1", (100, 500), (380, 500), Lanes(farLanes, turns)),
                Road("W2", (380, 500), (500, 500), Lanes(4)),
                Road("E", (500, 500), (900, 500), two),
                Road("S", (500, 100), (500, 500), two),
                Road("N", (500, 500), (500, 900), two),
                .. sideStreet ? [Road("X", (380, 500), (380, 850), two)] : Array.Empty<DesignRoad>(),
            ],
            Signals = [new DesignSignal { Id = "J", At = new(500, 500) }],
        };
    }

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
    public void Ontario_turn_lanes_tagged_short_of_the_junction_reach_it()
    {
        var lanes = West(Split("ontario"));
        Assert.True(lanes.SequenceEqual([L | T, T, T, R]), Show(lanes));
    }

    [Fact]
    public void Not_past_a_street_that_joins_between()
    {
        var lanes = West(Split("ontario", sideStreet: true));
        Assert.False(lanes.SequenceEqual([L | T, T, T, R]), Show(lanes));
    }

    [Fact]
    public void Not_from_a_way_with_another_lane_count()
    {
        var lanes = West(Split("ontario", farLanes: 3));
        Assert.False(lanes.Length == 4 && lanes[0] == (L | T) && lanes[3] == R, Show(lanes));
    }

    [Fact]
    public void Swiss_tiles_keep_the_guess()
    {
        var lanes = West(Split("switzerland"));
        Assert.False(lanes.SequenceEqual([L | T, T, T, R]), Show(lanes));
    }
}
