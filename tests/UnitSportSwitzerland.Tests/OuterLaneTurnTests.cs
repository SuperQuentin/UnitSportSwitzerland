using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Layout;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #2821: on Ontario's tiles a turn no marked lane makes goes to the outer unmarked lane on its side alone (right to the
/// rightmost, left to the leftmost), and the unmarked lanes between go straight on. London built <c>left|none|none</c> as
/// Left | Through+Right | Through+Right and painted a through+right arrow on the middle lane. Swiss tiles keep every move.
/// </summary>
public sealed class OuterLaneTurnTests
{
    private const SignalMoves L = SignalMoves.Left, T = SignalMoves.Through, R = SignalMoves.Right, N = SignalMoves.None;

    private static string Show(SignalMoves[] lanes) => string.Join(" | ", lanes);

    [Fact]
    public void Ontario_left_none_none_turns_right_from_the_kerb_lane_only()
    {
        var lanes = DataLanes.Unmarked([L, N, N], L | T | R, leaveTurns: true, out var lost);
        Assert.True(lanes.SequenceEqual([L, T, T | R]), Show(lanes));
        Assert.Equal(N, lost);
    }

    [Fact]
    public void Ontario_an_inner_left_lane_leaves_the_others_straight_but_the_kerb_one()
    {
        // none|left|none|none: the left turn is the marked lane's; the right turn is the kerb lane's, the rest go straight on
        var lanes = DataLanes.Unmarked([N, L, N, N], L | T | R, leaveTurns: true, out var lost);
        Assert.True(lanes.SequenceEqual([T, L, T, T | R]), Show(lanes));
        Assert.Equal(N, lost);
    }

    [Fact]
    public void Ontario_all_unmarked_lanes_turn_from_the_outer_ones()
    {
        var lanes = DataLanes.Unmarked([N, N, N], L | T | R, leaveTurns: true, out _);
        Assert.True(lanes.SequenceEqual([L | T, T, T | R]), Show(lanes));
    }

    [Fact]
    public void Ontario_a_turn_whose_outer_lane_is_marked_otherwise_is_not_invented()
    {
        // none|none|left: the right turn's kerb lane is marked left, so no lane is given the right turn, and it is counted
        var lanes = DataLanes.Unmarked([N, N, L], L | T | R, leaveTurns: true, out var lost);
        Assert.True(lanes.SequenceEqual([T, T, L]), Show(lanes));
        Assert.Equal(R, lost);
    }

    [Fact]
    public void Ontario_lanes_all_marked_lose_nothing()
    {
        // a lone right lane: the left turn was never any lane's, so nothing is counted lost
        var lanes = DataLanes.Unmarked([R], L | T | R, leaveTurns: true, out var lost);
        Assert.True(lanes.SequenceEqual([R]), Show(lanes));
        Assert.Equal(N, lost);
    }

    [Fact]
    public void Ontario_a_tees_stem_keeps_todays_lanes()
    {
        // no straight on: the unmarked lanes keep what is left, so every lane still leads somewhere
        var lanes = DataLanes.Unmarked([L, N, N], L | R, leaveTurns: true, out var lost);
        Assert.True(lanes.SequenceEqual([L, R, R]), Show(lanes));
        Assert.Equal(N, lost);
    }

    [Fact]
    public void Ontario_one_unmarked_lane_keeps_both_turns()
    {
        var lanes = DataLanes.Unmarked([N], L | T | R, leaveTurns: true, out _);
        Assert.True(lanes.SequenceEqual([L | T | R]), Show(lanes));
    }

    [Fact]
    public void Ontario_marked_lanes_stay_as_osm_has_them()
    {
        var lanes = DataLanes.Unmarked([L, T | R, N, R], L | T | R, leaveTurns: true, out _);
        Assert.True(lanes.SequenceEqual([L, T | R, T, R]), Show(lanes));
    }

    [Fact]
    public void Swiss_unmarked_lanes_keep_every_move()
    {
        var lanes = DataLanes.Unmarked([L, N, N], L | T | R, leaveTurns: false, out var lost);
        Assert.True(lanes.SequenceEqual([L, L | T | R, L | T | R]), Show(lanes));
        Assert.Equal(N, lost);
    }
}
