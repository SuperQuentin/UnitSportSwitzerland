using System.Collections.Generic;
using Godot;
using UnitSport.PaintArena;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The server's rules for a paint match (#2408 phase 2, section 3 of the design): each one passes once and fails once (src/PaintArena/PaintMatchRules.cs, PaintHistory.cs, linked in).</summary>
public class PaintMatchRulesTests
{
    private static readonly ArenaLayout Dorf = ArenaLayout.Dorfplatz();

    /// <summary>A flat floor 40 x 40 with one wall across x = 5 (thin, 4 m high, 10 m long).</summary>
    private static readonly ArenaLayout Yard = new(
    [
        new ArenaBox(new Vector3(0, -0.5f, 0), new Vector3(40, 1, 40), Faces: ArenaFaces.PosY),
        new ArenaBox(new Vector3(5, 2, 0), new Vector3(0.5f, 4, 10)),
    ], [], [], new Aabb(new Vector3(-20, 0, -20), new Vector3(40, 6, 40)));

    private static PaintHistory At(Vector3 feet, double t0 = 0, double t1 = 1, int n = 11, bool dive = false, bool hidden = false)
    {
        var h = new PaintHistory();
        for (int i = 0; i < n; i++) h.Add(t0 + (t1 - t0) * i / (n - 1), feet, dive, hidden);
        return h;
    }

    // ---- fire --------------------------------------------------------------------------------------------------

    [Fact]
    public void The_fire_budget_holds_three_shots_then_refills_at_the_weapons_pace()
    {
        var b = new PaintRules.FireBucket();
        Assert.True(b.TryTake(10)); Assert.True(b.TryTake(10)); Assert.True(b.TryTake(10));
        Assert.False(b.TryTake(10));                       // fail: a fourth in the same instant
        Assert.False(b.TryTake(10.05));
        Assert.True(b.TryTake(10.05 + PaintTuning.FireInterval));   // pass: one more after a shot's time
        var steady = new PaintRules.FireBucket();
        int taken = 0;
        for (double t = 0; t < 10; t += 0.01) if (steady.TryTake(t)) taken++;
        Assert.InRange(taken, 60, 80);                     // 30 a second is held to about 7: the weapon's 6.25 plus its leeway
    }

    [Fact]
    public void A_charge_is_clamped_to_the_time_since_the_last_shot()
    {
        Assert.Equal(1f, PaintRules.ClampCharge(1f, 1.0));                         // pass: a full charge after a second
        Assert.Equal(0f, PaintRules.ClampCharge(0f, 0.0));                         // the marker
        float c = PaintRules.ClampCharge(1f, 0.1);                                 // fail: full charge after 0.1 s
        Assert.InRange(c, 0.27f, 0.29f);
        Assert.True(c * PaintTuning.ChargeSeconds <= 0.1f + (float)PaintRules.ChargeGrace + 1e-4f);
    }

    [Fact]
    public void The_muzzle_must_be_near_the_body_and_clear_of_walls()
    {
        var h = At(new Vector3(0, 0, 0), 0, 1);
        Assert.True(PaintRules.MuzzleOk(Yard, h, new Vector3(0.4f, 1.4f, 0.4f), 1.0));       // pass
        Assert.False(PaintRules.MuzzleOk(Yard, h, new Vector3(6f, 1.4f, 0f), 1.0));          // fail: far from the body
        var near = At(new Vector3(4.6f, 0, 0), 0, 1);
        Assert.False(PaintRules.MuzzleOk(Yard, near, new Vector3(5.6f, 1.4f, 0f), 1.0));     // fail: through the wall at x = 5
        Assert.True(PaintRules.MuzzleOk(Yard, near, new Vector3(4.2f, 1.4f, 0f), 1.0));
        Assert.False(PaintRules.MuzzleOk(Yard, new PaintHistory(), Vector3.Zero, 1.0));      // nobody there
        // where the body was 0.3 s ago counts, 1 s ago does not
        var moved = new PaintHistory();
        moved.Add(0.0, new Vector3(-8, 0, 0), false, false);
        moved.Add(0.5, new Vector3(0, 0, 0), false, false);
        Assert.False(PaintRules.MuzzleOk(Yard, moved, new Vector3(-8, 1.4f, 0), 1.0));
    }

    [Fact]
    public void A_pop_the_pose_never_showed_is_judged_by_the_flips_since()
    {
        // a stalled client sent no pose between its pop (edge 3) and its dive (edge 4): the server saw edge 2 (diving) and now edge 4 (diving)
        var dive = new bool[16];
        var seen = new double[16];
        Array.Fill(seen, -99.0);
        dive[2] = true; dive[4] = true; seen[2] = 1.0; seen[4] = 2.0;
        dive[3] = true;                                                                       // a stale value from sixteen flips ago must not decide
        Assert.Equal(PaintEdgeCall.Ok, PaintRules.ShotEdge(3, 4, dive, seen, 2.2));           // one flip behind a dive: it was up
        Assert.Equal(PaintEdgeCall.Diving, PaintRules.ShotEdge(3, 4, dive, seen, 2.7));       // the pose has stood there too long for it to be a shot that left before
        Assert.Equal(PaintEdgeCall.Diving, PaintRules.ShotEdge(2, 4, dive, seen, 2.2));       // two flips behind a dive: diving as well
    }

    [Fact]
    public void A_shot_is_judged_on_the_pose_of_the_dive_edge_it_left_from()
    {
        var dive = new bool[16];
        var seen = new double[16];
        Array.Fill(seen, -99.0);
        Assert.Equal(PaintEdgeCall.Ok, PaintRules.ShotEdge(0, 0, dive, seen, 1.0));            // pass: up, the pose is at its edge
        dive[1] = true; seen[1] = 2.0;
        Assert.Equal(PaintEdgeCall.Diving, PaintRules.ShotEdge(1, 1, dive, seen, 2.1));        // fail: diving at that edge
        Assert.Equal(PaintEdgeCall.Hold, PaintRules.ShotEdge(2, 1, dive, seen, 2.1));          // the pose has not shown the pop yet
        Assert.Equal(PaintEdgeCall.Ok, PaintRules.ShotEdge(0, 1, dive, seen, 2.3));            // it went under 0.3 s ago: the shot left before
        Assert.Equal(PaintEdgeCall.Diving, PaintRules.ShotEdge(0, 1, dive, seen, 2.7));        // 0.7 s ago: too late to be told apart from a hidden one
        dive[15] = true;
        Assert.Equal(PaintEdgeCall.Diving, PaintRules.ShotEdge(15, 1, dive, seen, 2.1));       // behind by two, but diving there
        Assert.Equal(PaintEdgeCall.Diving, PaintRules.ShotEdge(5, 1, dive, seen, 2.1));        // far behind: gone
        Assert.Equal(PaintEdgeCall.Hold, PaintRules.ShotEdge(0, 14, dive, seen, 2.1));         // the counter wraps (14 -> 0 is two ahead)
        Assert.Equal(PaintEdgeCall.Diving, PaintRules.ShotEdge(16, 0, dive, seen, 2.1));
    }

    // ---- hits --------------------------------------------------------------------------------------------------

    [Fact]
    public void A_claim_must_come_in_time_and_for_an_age_the_shot_can_have()
    {
        Assert.True(PaintRules.ClaimInTime(10.0, 10.8, 40));                                   // pass
        Assert.False(PaintRules.ClaimInTime(10.0, 12.5, 40));                                  // fail: too long ago
        Assert.False(PaintRules.ClaimInTime(10.0, 10.8, 200));                                 // fail: older than a shot lives
        Assert.True(PaintRules.ClaimInTime(10.0, 10.0 + PaintTuning.ShotLifetime + 0.4, 96));  // the link's delay is allowed
    }

    [Fact]
    public void A_claimed_point_must_lie_on_the_servers_own_arc_before_its_first_wall()
    {
        var muzzle = new Vector3(0, 1.4f, 0); var dir = Vector3.Right;
        PaintArc.PointAfter(Yard, muzzle, dir, PaintTeam.A, 0f, 6, out _, out var onArc);
        Assert.True(PaintRules.PathOk(Yard, muzzle, dir, PaintTeam.A, 0f, 6, onArc));                         // pass
        Assert.True(PaintRules.PathOk(Yard, muzzle, dir, PaintTeam.A, 0f, 6, onArc + new Vector3(0, 0.4f, 0.3f)));   // within 0.6 m
        Assert.False(PaintRules.PathOk(Yard, muzzle, dir, PaintTeam.A, 0f, 6, onArc + new Vector3(0, 0, 2f)));      // fail: 2 m off
        Assert.False(PaintRules.PathOk(Yard, muzzle, dir, PaintTeam.A, 0f, 30, new Vector3(9f, 1.2f, 0)));          // fail: past the wall at x = 5
        Assert.False(PaintRules.PathOk(Yard, muzzle, dir, PaintTeam.A, 0f, 6, onArc + new Vector3(3f, 0, 0)));      // fail: ahead of where the shot is
    }

    [Fact]
    public void The_victim_must_have_been_there_in_the_last_six_tenths_of_a_second()
    {
        var h = new PaintHistory();
        h.Add(0.0, new Vector3(0, 0, 0), false, false);
        h.Add(0.5, new Vector3(0, 0, 0), false, false);
        h.Add(1.0, new Vector3(4, 0, 0), false, false);
        Assert.True(PaintRules.VictimThere(h, new Vector3(4.3f, 1f, 0), 1.0));                 // pass: where it is now
        Assert.True(PaintRules.VictimThere(h, new Vector3(0.2f, 1f, 0), 1.0));                 // pass: where it was 0.5 s ago
        Assert.False(PaintRules.VictimThere(h, new Vector3(0, 1f, 3f), 1.0));                  // fail: 3 m away from every pose
        Assert.False(PaintRules.VictimThere(h, new Vector3(0.2f, 1f, 0), 2.0));                // fail: a claim for a window that has passed (the last pose stands, 4 m away)
        Assert.False(PaintRules.VictimThere(h, new Vector3(0f, 3.5f, 0), 1.0));                // fail: above its head
    }

    [Fact]
    public void A_victim_is_hidden_only_if_the_dive_was_backed_for_the_whole_window()
    {
        Assert.True(PaintRules.VictimHidden(At(Vector3.Zero, 0.4, 1.0, 7, dive: true, hidden: true), 1.0));    // pass
        var h = At(Vector3.Zero, 0.4, 1.0, 7, dive: true, hidden: true);
        h.Add(1.1, Vector3.Zero, true, false);                                                                   // fail: backing lost
        Assert.False(PaintRules.VictimHidden(h, 1.1));
        Assert.False(PaintRules.VictimHidden(At(Vector3.Zero, 0.4, 1.0, 7, dive: false, hidden: false), 1.0));
        Assert.False(PaintRules.VictimHidden(new PaintHistory(), 1.0));                                         // nothing recorded: not hidden
    }

    // ---- the dive and paint ------------------------------------------------------------------------------------

    [Fact]
    public void A_dive_needs_own_paint_under_the_feet_and_a_climb_own_paint_on_the_wall()
    {
        var g = new PaintGrid(Yard);
        var feet = new Vector3(0.125f, 0, 0.125f);
        Assert.False(PaintRules.DivePainted(g, feet, PaintTeam.A, false, 0));                  // fail: bare
        g.Apply(Splat.At(new Vector3(0.125f, 0.02f, 0.125f), 1.2f, PaintTeam.A, 1));
        Assert.True(PaintRules.DivePainted(g, feet, PaintTeam.A, false, 0));                   // pass
        Assert.False(PaintRules.DivePainted(g, feet, PaintTeam.B, false, 0));                  // fail: the other team's
        // the wall's west face (normal -x), a climber west of it
        var climber = new Vector3(4.6f, 0, 0);
        Assert.False(PaintRules.DivePainted(g, climber, PaintTeam.A, true, 0));
        g.Apply(Splat.At(new Vector3(4.73f, 1.2f, 0), 1.0f, PaintTeam.A, 2));
        Assert.True(PaintRules.DivePainted(g, climber, PaintTeam.A, true, 0));                 // wall direction 0: +x, the wall is east
        Assert.False(PaintRules.DivePainted(g, climber, PaintTeam.A, true, 1));                // fail: it says the wall is west
    }

    // ---- movement ----------------------------------------------------------------------------------------------

    [Fact]
    public void A_move_must_fit_the_speed_the_climb_the_walls_and_the_bounds()
    {
        var h = At(new Vector3(0, 0, 0), 0, 1);
        Assert.Equal(PaintMoveVerdict.Ok, PaintRules.CheckMove(Yard, h, new Vector3(2, 0, 0), 1.1));           // pass: 2 m in 0.1 s is under the slack
        Assert.Equal(PaintMoveVerdict.Ok, PaintRules.CheckMove(Yard, h, new Vector3(0, 1.0f, 0), 1.0 + 0.05));   // a jump
        Assert.Equal(PaintMoveVerdict.TooFast, PaintRules.CheckMove(Yard, h, new Vector3(-15, 0, 0), 1.1));     // fail: 15 m in 0.1 s
        Assert.Equal(PaintMoveVerdict.TooHigh, PaintRules.CheckMove(Yard, h, new Vector3(0, 6, 0), 1.1));      // fail: 6 m up in 0.1 s (inside the bounds)
        var wall = At(new Vector3(4.5f, 0, 0), 0.95, 1.0, 4);
        Assert.Equal(PaintMoveVerdict.ThroughWall, PaintRules.CheckMove(Yard, wall, new Vector3(5.5f, 0, 0), 1.05));   // fail: across the wall in 0.05 s
        Assert.Equal(PaintMoveVerdict.Ok, PaintRules.CheckMove(Yard, wall, new Vector3(4.6f, 0, 0.5f), 1.05));
        Assert.Equal(PaintMoveVerdict.OutOfBounds, PaintRules.CheckMove(Yard, h, new Vector3(0, -6, 0), 1.1));   // fail: below the world
        Assert.Equal(PaintMoveVerdict.OutOfBounds, PaintRules.CheckMove(Yard, h, new Vector3(25, 0, 0), 1.1));   // fail: past the walls and their margin
        Assert.Equal(PaintMoveVerdict.Ok, PaintRules.CheckMove(Yard, new PaintHistory(), new Vector3(0, 0, 0), 1.0));
    }

    [Fact]
    public void Many_small_moves_that_add_up_to_a_teleport_are_caught_by_the_second_long_window()
    {
        var h = new PaintHistory();
        double t = 0;
        var at = Vector3.Zero;
        for (; t < 1.0; t += 0.033) { h.Add(t, at, false, false); at += new Vector3(0.32f, 0, 0); }   // 9.7 m/s: inside the speed
        Assert.Equal(PaintMoveVerdict.Ok, PaintRules.CheckMove(Dorf, h, at, t));
        for (int i = 0; i < 12; i++) { h.Add(t, at, false, false); at += new Vector3(0.6f, 0, 0); t += 0.033; }   // 18 m/s a step: each step is under the slack
        Assert.Equal(PaintMoveVerdict.TooFast, PaintRules.CheckMove(Dorf, h, at, t));
    }

    // ---- teams -------------------------------------------------------------------------------------------------

    [Fact]
    public void Parties_stay_together_if_sizes_allow_and_the_smaller_team_is_filled()
    {
        var empty = new List<(PaintTeam, int)>();
        Assert.Equal(PaintTeam.A, PaintRules.TeamFor(empty, 0, false));                                         // a tie: A
        Assert.Equal(PaintTeam.B, PaintRules.TeamFor([(PaintTeam.A, 0)], 0, false));                             // the smaller
        Assert.Equal(PaintTeam.A, PaintRules.TeamFor([(PaintTeam.A, 5), (PaintTeam.B, 0), (PaintTeam.B, 0)], 5, false));   // party mate on A: A, though B is bigger
        Assert.Equal(PaintTeam.B, PaintRules.TeamFor([(PaintTeam.A, 5), (PaintTeam.A, 5)], 5, false));           // 3 against 0: too uneven, the smaller team
        Assert.Equal(PaintTeam.B, PaintRules.TeamFor([(PaintTeam.A, 5), (PaintTeam.A, 0)], 0, false));           // no party: the smaller
        Assert.Equal(PaintTeam.B, PaintRules.TeamFor([(PaintTeam.A, 5), (PaintTeam.B, 0), (PaintTeam.A, 0)], 5, true));    // late: always the smaller
        var fullA = new List<(PaintTeam, int)> { (PaintTeam.A, 5), (PaintTeam.A, 5), (PaintTeam.A, 5), (PaintTeam.A, 5), (PaintTeam.B, 0), (PaintTeam.B, 0), (PaintTeam.B, 0) };
        Assert.Equal(PaintTeam.B, PaintRules.TeamFor(fullA, 5, false));                                          // A is full
        fullA.Add((PaintTeam.B, 0));
        Assert.Equal(PaintTeam.None, PaintRules.TeamFor(fullA, 5, false));                                       // both
    }

    // ---- the history -------------------------------------------------------------------------------------------

    [Fact]
    public void The_history_keeps_the_last_poses_in_order_and_refuses_old_ones()
    {
        var h = new PaintHistory();
        for (int i = 0; i < PaintHistory.Capacity + 10; i++) Assert.True(h.Add(i * 0.03, new Vector3(i, 0, 0), false, false));
        Assert.Equal(PaintHistory.Capacity, h.Count);
        Assert.Equal((PaintHistory.Capacity + 9) * 0.03, h.Last.T, 6);
        Assert.False(h.Add(0.0, Vector3.Zero, false, false));
        Assert.True(h.Speed() > 30f);
        Assert.True(h.Since(h.Last.T - 0.1, out var s) && s.T >= h.Last.T - 0.1);
        h.Clear();
        Assert.Equal(0, h.Count);
        Assert.False(h.Since(0, out _));
    }
}
