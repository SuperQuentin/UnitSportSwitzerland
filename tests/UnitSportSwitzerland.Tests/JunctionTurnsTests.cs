using System.Collections.Generic;
using System.Linq;
using UnitSport.World.Rules;
using Xunit;
using Move = UnitSport.World.Rules.JunctionTurns.Move;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// Taking turns at an all-way stop or an uncontrolled junction (#2228, Ontario P5b, <see cref="JunctionTurns"/>): first to
/// arrive first, the one on the right on a tie, the left turn last between opposite arms, movements that do not cross together,
/// and nobody waiting for good when four arrive at once.
/// </summary>
public class JunctionTurnsTests
{
    // a crossroads: arm 0 heads north (comes from the south), 1 west (from the east), 2 south, 3 east (from the west);
    // a path is arm * 3 + move
    private static readonly (double X, double Y)[] Heading = { (0, 1), (-1, 0), (0, -1), (1, 0) };

    private static int PathOf(int arm, Move move) => arm * 3 + (int)move;

    /// <summary>A plain crossroads' conflicts: two paths cross unless from the same arm, both right turns, or opposite throughs.</summary>
    private static bool Crosses(int a, int b)
    {
        int armA = a / 3, armB = b / 3;
        var moveA = (Move)(a % 3);
        var moveB = (Move)(b % 3);
        if (armA == armB) return false;
        if (moveA == Move.Right && moveB == Move.Right) return false;
        bool opposite = (armA + 2) % 4 == armB;
        if (opposite && moveA == Move.Through && moveB == Move.Through) return false;
        // an opposite right turn and through do not cross
        if (opposite && (moveA, moveB) is (Move.Right, Move.Through) or (Move.Through, Move.Right)) return false;
        return true;
    }

    private static JunctionTurns Junction() => new(Crosses);

    private static void Arrive(JunctionTurns j, int id, int arm, Move move, double t) =>
        j.Arrive(id, PathOf(arm, move), Heading[arm].X, Heading[arm].Y, move, t);

    [Fact]
    public void The_first_to_arrive_goes_first_and_the_next_waits_until_it_has_cleared()
    {
        var j = Junction();
        Arrive(j, 1, 0, Move.Through, 0);
        Arrive(j, 2, 1, Move.Through, 3);
        Assert.True(j.MayGo(1));
        Assert.False(j.MayGo(2));
        j.Enter(1);
        Assert.Equal(1, j.Blocker(2));
        j.Leave(1);
        Assert.True(j.MayGo(2));
    }

    [Fact]
    public void On_a_tie_the_one_on_the_right_goes_first()
    {
        var j = Junction();
        Arrive(j, 1, 0, Move.Through, 0);      // north-bound
        Arrive(j, 2, 1, Move.Through, 0.5);    // west-bound: from the north-bound car's right
        Assert.False(j.MayGo(1));
        Assert.True(j.MayGo(2));
    }

    [Fact]
    public void A_clear_lead_beats_the_right()
    {
        var j = Junction();
        Arrive(j, 1, 0, Move.Through, 0);
        Arrive(j, 2, 1, Move.Through, JunctionTurns.Tie + 0.2);
        Assert.True(j.MayGo(1));
        Assert.False(j.MayGo(2));
    }

    [Fact]
    public void Opposite_throughs_go_together()
    {
        var j = Junction();
        Arrive(j, 1, 0, Move.Through, 0);
        Arrive(j, 2, 2, Move.Through, 0.2);
        j.Enter(1);
        Assert.True(j.MayGo(2));
    }

    [Fact]
    public void Between_opposite_arms_the_left_turn_yields()
    {
        var j = Junction();
        Arrive(j, 1, 0, Move.Left, 0);
        Arrive(j, 2, 2, Move.Through, 0.4);
        Assert.False(j.MayGo(1));
        Assert.True(j.MayGo(2));
    }

    [Fact]
    public void A_mover_nobody_registered_may_go() => Assert.True(Junction().MayGo(7));

    [Fact]
    public void Four_arriving_at_once_all_get_through()
    {
        foreach (var move in new[] { Move.Through, Move.Left })
        {
            var j = Junction();
            for (int arm = 0; arm < 4; arm++) Arrive(j, arm + 1, arm, move, 0.1 * arm);
            var order = new List<int>();
            for (int step = 0; step < 20 && j.Count > 0; step++)
            {
                var go = Enumerable.Range(1, 4).Where(id => j.Knows(id) && j.MayGo(id)).ToList();
                Assert.NotEmpty(go);
                foreach (var id in go) { j.Enter(id); order.Add(id); }
                foreach (var id in go) j.Leave(id);
            }
            Assert.Equal(4, order.Count);
            Assert.Equal(0, j.Count);
        }
    }

    [Fact]
    public void Two_crossing_movers_never_go_together()
    {
        // every pair of arms and moves, arriving in either order or at once: never both allowed
        foreach (var t in new[] { 0.0, 0.5, 3.0 })
            for (int a = 0; a < 12; a++)
                for (int b = 0; b < 12; b++)
                {
                    if (!Crosses(a, b)) continue;
                    var j = Junction();
                    Arrive(j, 1, a / 3, (Move)(a % 3), 0);
                    Arrive(j, 2, b / 3, (Move)(b % 3), t);
                    Assert.False(j.MayGo(1) && j.MayGo(2), $"{a} and {b} at +{t}");
                    Assert.True(j.MayGo(1) || j.MayGo(2), $"{a} and {b} at +{t}: nobody goes");
                }
    }
}
