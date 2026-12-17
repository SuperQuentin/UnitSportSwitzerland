using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.PaintArena;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The roster, the phases and the server's match (#2408 phase 2, sections 3 and 6; src/PaintArena/PaintMatchState.cs, PaintMatch.cs, PaintShownGrid.cs, linked in).</summary>
public class PaintMatchTests
{
    /// <summary>A flat floor 48 x 32 with a thin wall across x = 0 at z = 8, and spawns on the floor, A at the west end, B at the east.</summary>
    private static ArenaLayout Flat() => new(
    [
        new ArenaBox(new Vector3(0, -0.5f, 0), new Vector3(48, 1, 32), Faces: ArenaFaces.PosY),
        new ArenaBox(new Vector3(0, 2, 8), new Vector3(0.5f, 4, 10)),
    ],
    [new ArenaSpawn(new Vector3(-20, 0, -3), 0), new ArenaSpawn(new Vector3(-20, 0, 3), 0), new ArenaSpawn(new Vector3(-18, 0, -1.5f), 0), new ArenaSpawn(new Vector3(-18, 0, 1.5f), 0)],
    [new ArenaSpawn(new Vector3(20, 0, 3), 0), new ArenaSpawn(new Vector3(20, 0, -3), 0), new ArenaSpawn(new Vector3(18, 0, 1.5f), 0), new ArenaSpawn(new Vector3(18, 0, -1.5f), 0)],
    new Aabb(new Vector3(-24, 0, -16), new Vector3(48, 4, 32)));

    private static PaintPose Pose(PaintTeam team, bool dive = false, bool trigger = false, int edge = 0) => new(team, dive, dive, false, 0, trigger, false, true, 0, edge);

    // ---- the roster and phases ---------------------------------------------------------------------------------

    [Fact]
    public void A_lobby_needs_two_players_starts_by_its_opener_and_runs_the_phases()
    {
        var s = new PaintMatchState(1, 100, 0);
        Assert.Equal(PaintJoin.Joined, s.Join(100, "a", 0, 0));
        Assert.False(s.Start(100, 1));                                   // one player is not enough
        Assert.Equal(PaintJoin.Joined, s.Join(101, "b", 0, 2));
        Assert.False(s.Start(101, 3));                                   // not the opener
        Assert.True(s.Start(100, 4));
        Assert.Equal(PaintPhase.Countdown, s.Phase);
        Assert.Equal(9.0, s.PlayingAt);
        Assert.Equal(189.0, s.EndsAt);
        Assert.False(s.Update(8.9));
        Assert.True(s.Update(9.0)); Assert.Equal(PaintPhase.Playing, s.Phase);
        Assert.False(s.Update(100));
        Assert.True(s.Update(189.0)); Assert.Equal(PaintPhase.Reveal, s.Phase);
        Assert.Equal(197.0, s.RevealEnds);
        Assert.True(s.Update(197.0)); Assert.Equal(PaintPhase.Results, s.Phase);
        Assert.Equal(217.0, s.ResultsEnds);
        Assert.True(s.Update(217.0)); Assert.Equal(PaintPhase.Lobby, s.Phase);   // a rematch with whoever stayed
        Assert.Equal(2, s.PresentCount);
    }

    [Fact]
    public void The_lobby_starts_by_itself_at_eight_or_at_its_end_and_stays_open_when_too_few()
    {
        var s = new PaintMatchState(1, 100, 0);
        for (int i = 0; i < 8; i++) Assert.Equal(PaintJoin.Joined, s.Join(100 + i, "p" + i, 0, i));
        Assert.Equal(PaintJoin.Full, s.Join(200, "late", 0, 8));
        Assert.True(s.Update(8)); Assert.Equal(PaintPhase.Countdown, s.Phase);

        var t = new PaintMatchState(2, 100, 0);
        t.Join(100, "a", 0, 0);
        Assert.False(t.Update(PaintMatchState.LobbySeconds + 1));        // one player: the lobby waits
        Assert.Equal(PaintPhase.Lobby, t.Phase);
        t.Join(101, "b", 0, 100);
        Assert.True(t.Update(PaintMatchState.LobbySeconds * 2 + 1)); Assert.Equal(PaintPhase.Countdown, t.Phase);
    }

    [Fact]
    public void Teams_fill_evenly_parties_stay_together_and_an_empty_team_is_filled_at_the_start()
    {
        var s = new PaintMatchState(1, 100, 0);
        s.Join(100, "a", 7, 0); s.Join(101, "b", 7, 0); s.Join(102, "c", 0, 0); s.Join(103, "d", 0, 0);
        Assert.Equal(s.Find(100)!.Team, s.Find(101)!.Team);               // the party of two together
        Assert.Equal(2, s.Count(PaintTeam.A)); Assert.Equal(2, s.Count(PaintTeam.B));

        var party = new PaintMatchState(2, 100, 0);
        party.Join(100, "a", 9, 0); party.Join(101, "b", 9, 0);           // two friends, both on A: 2 against 0
        Assert.Equal(2, party.Count(PaintTeam.A));
        Assert.True(party.Start(100, 1));                                // the start fills the empty team
        Assert.Equal(1, party.Count(PaintTeam.A)); Assert.Equal(1, party.Count(PaintTeam.B));

        var full = new PaintMatchState(3, 100, 0);
        for (int i = 0; i < 8; i++) full.Join(100 + i, "p", 0, 0);
        Assert.False(full.SetTeam(100, full.Find(100)!.Team == PaintTeam.A ? PaintTeam.B : PaintTeam.A));   // the other team is full
        var few = new PaintMatchState(4, 100, 0);
        few.Join(100, "a", 0, 0); few.Join(101, "b", 0, 0); few.Join(102, "c", 0, 0);
        Assert.True(few.SetTeam(101, PaintTeam.A));
        Assert.Equal(PaintTeam.A, few.Find(101)!.Team);
    }

    [Fact]
    public void Leaving_in_the_lobby_hands_the_opener_over_and_an_empty_lobby_closes()
    {
        var s = new PaintMatchState(1, 100, 0);
        s.Join(100, "a", 0, 0); s.Join(101, "b", 0, 0); s.Join(102, "c", 0, 0);
        Assert.True(s.Leave(100, 1));
        Assert.Equal(101, s.Opener);
        Assert.Equal(2, s.Members.Count);
        Assert.False(s.Leave(100, 1));                                   // idempotent
        s.Leave(101, 2); s.Leave(102, 3);
        Assert.Equal(PaintPhase.Closed, s.Phase);
    }

    [Fact]
    public void Leaving_the_countdown_below_the_minimum_goes_back_to_the_lobby()
    {
        var s = new PaintMatchState(1, 100, 0);
        s.Join(100, "a", 0, 0); s.Join(101, "b", 0, 0);
        s.Start(100, 1);
        s.Leave(101, 2);
        Assert.Equal(PaintPhase.Lobby, s.Phase);
    }

    [Fact]
    public void Late_join_is_allowed_until_a_minute_is_left_to_the_smaller_team_and_a_leaver_keeps_their_slot_on_the_roster()
    {
        var s = new PaintMatchState(1, 100, 0);
        s.Join(100, "a", 0, 0); s.Join(101, "b", 0, 0); s.Join(102, "c", 0, 0);   // A, B, A
        s.Start(100, 1); s.Update(6);
        Assert.Equal(PaintPhase.Playing, s.Phase);
        Assert.Equal(PaintJoin.Joined, s.Join(103, "late", 0, 50));
        Assert.Equal(PaintTeam.B, s.Find(103)!.Team);
        Assert.Equal(PaintJoin.NotNow, s.Join(104, "too late", 0, s.EndsAt - 59));
        Assert.True(s.Leave(103, 60));
        Assert.False(s.Find(103)!.Present);
        Assert.Equal(PaintPhase.Playing, s.Phase);
        Assert.Equal(PaintJoin.Joined, s.Join(103, "back", 0, 70));      // a new seat, not the old one
        Assert.True(s.Find(103)!.Present);
    }

    [Fact]
    public void A_team_that_empties_ends_the_match_and_the_other_wins_and_a_draw_is_a_draw()
    {
        var s = new PaintMatchState(1, 100, 0);
        s.Join(100, "a", 0, 0); s.Join(101, "b", 0, 0);
        s.Start(100, 1); s.Update(6);
        Assert.True(s.Leave(101, 20));
        Assert.Equal(PaintPhase.Reveal, s.Phase);
        s.Conclude(5, 900);
        Assert.True(s.Forfeit);
        Assert.Equal(s.Find(100)!.Team, s.Winner);                         // the remaining team, whatever the paint says

        var draw = new PaintMatchState(2, 100, 0);
        draw.Join(100, "a", 0, 0); draw.Join(101, "b", 0, 0);
        draw.Start(100, 1); draw.Update(6); draw.Update(200);
        draw.Conclude(321, 321);
        Assert.Equal(PaintTeam.None, draw.Winner);
        var won = new PaintMatchState(3, 100, 0);
        won.Join(100, "a", 0, 0); won.Join(101, "b", 0, 0);
        won.Start(100, 1); won.Update(6); won.Update(200);
        won.Conclude(10, 11);
        Assert.Equal(PaintTeam.B, won.Winner);
        won.Conclude(99, 1);                                              // the first count stands
        Assert.Equal(PaintTeam.B, won.Winner);
    }

    [Fact]
    public void The_state_round_trips_as_json_and_a_bad_text_is_refused()
    {
        var s = new PaintMatchState(5, 100, 0);
        s.Join(100, "Anna", 3, 0); s.Join(101, "Beat", 0, 0);
        s.Start(100, 1);
        var back = PaintMatchState.FromJson(s.ToJson())!;
        Assert.Equal(s.Id, back.Id); Assert.Equal(PaintPhase.Countdown, back.Phase); Assert.Equal(s.PlayingAt, back.PlayingAt);
        Assert.Equal(s.Members.Select(m => (m.Slot, m.Peer, m.Name, m.Team)), back.Members.Select(m => (m.Slot, m.Peer, m.Name, m.Team)));
        Assert.Equal(0, back.CellsA);                                     // no score in the roster before the reveal
        Assert.Null(PaintMatchState.FromJson("{ not json"));
        Assert.DoesNotContain("PresentCount", s.ToJson());
    }

    // ---- the match -----------------------------------------------------------------------------------------------

    /// <summary>Two players (A slot 0, B slot 1) in a started match, placed by hand during the countdown; playing from t = 6.</summary>
    private static PaintMatch Started(Vector3 a, Vector3 b)
    {
        var m = new PaintMatch(new PaintMatchState(1, 100, 0), Flat());
        m.Join(100, "a", 0, 0); m.Join(101, "b", 0, 0);
        Assert.True(m.Start(100, 1));
        m.Moved(0, a, Pose(PaintTeam.A), 4.9);
        m.Moved(1, b, Pose(PaintTeam.B), 4.9);
        m.Tick(1f / 60f, 6.0);
        Assert.Equal(PaintPhase.Playing, m.State.Phase);
        return m;
    }

    private static readonly Vector3 AFeet = new(-10, 0, 0);

    /// <summary>The shot A fires: its message, and where its flight is after <paramref name="steps"/> steps.</summary>
    private static (FireMsg Msg, Vector3 Point) Shot(ushort seq, int steps = 18, byte edge = 0)
    {
        var msg = FireMsg.Make(seq, AFeet + new Vector3(0.5f, 1.4f, 0), Vector3.Right, 0f, edge);
        PaintArc.PointAfter(Flat(), msg.Muzzle.ToVector(), msg.Dir, PaintTeam.A, 0f, steps, out _, out var p);
        return (msg, p);
    }

    /// <summary>The feet of a victim whose body the point is in: on the floor under it.</summary>
    private static Vector3 Feet(Vector3 point) => new(point.X, 0f, point.Z);

    private static PaintMatch Duel(out Vector3 point)
    {
        point = Shot(1).Point;
        return Started(AFeet, Feet(point));
    }

    private static ClaimMsg Claim(ushort seq, int victim, Vector3 at, byte age) => new(seq, (byte)victim, PaintPoint.At(at), age);

    [Fact]
    public void A_shot_that_hits_hurts_tells_both_and_four_of_them_splat_the_victim_with_a_burst_in_the_attackers_colour()
    {
        var m = Duel(out var p);
        double t = 6.0;
        for (ushort seq = 1; seq <= 4; seq++, t += 0.2)
        {
            Assert.Equal(PaintFireVerdict.Ok, m.Fire(0, Shot(seq).Msg, t));
            Assert.Equal(PaintClaimVerdict.Ok, m.Claim(0, Claim(seq, 1, p, 18), t + 0.3));
            m.Tick(0.05f, t + 0.3);
        }
        var hits = m.Events.Where(e => e.Kind == PaintEventKind.HitTold).ToList();
        Assert.Equal(4, hits.Count);
        Assert.All(hits, e => { Assert.Equal((0, 1), (e.Slot, e.Other)); Assert.InRange(e.Value, 26, 34); });
        var down = Assert.Single(m.Events, e => e.Kind == PaintEventKind.Down);
        Assert.Equal((1, 0), (down.Slot, down.Other));
        Assert.True(m.TryVitals(1, out var v) && !v.Alive && v.Health == 0);
        Assert.Equal(PaintTeam.A, m.Grid.Near(Feet(p), Vector3.Up, 0.3f, out _));   // the burst at the victim's feet is A's
        Assert.Contains(m.Log, s => s.Kind == PaintKind.Burst && s.Team == PaintTeam.A);
        Assert.Equal(PaintPhase.Playing, m.State.Phase);
        Assert.Equal(PaintClaimVerdict.Dead, m.Claim(1, Claim(1, 0, AFeet + Vector3.Up, 3), t + 0.5));   // the dead do not shoot back
    }

    [Fact]
    public void The_victim_respawns_after_five_seconds_at_a_spawn_protected_for_two_and_is_hit_again_only_after()
    {
        var m = Duel(out var p);
        double t = 6.0;
        for (ushort seq = 1; seq <= 4; seq++, t += 0.2) { m.Fire(0, Shot(seq).Msg, t); m.Claim(0, Claim(seq, 1, p, 18), t + 0.3); }
        m.Events.Clear();
        double dead = t;
        m.Tick(0.1f, dead + 1.0);
        Assert.DoesNotContain(m.Events, e => e.Kind == PaintEventKind.Up);
        Assert.Equal(PaintClaimVerdict.BadVictim, m.Claim(0, Claim(5, 1, p, 18), dead + 1.0));   // a dead player cannot be hit
        m.Tick(6f, dead + 6.0);
        var up = Assert.Single(m.Events, e => e.Kind == PaintEventKind.Up);
        Assert.Equal(1, up.Slot);
        Assert.Contains(m.Layout.SpawnsB, s => s.Position == up.Pos);
        Assert.Equal(up.Pos, m.SpawnOf(1).Position);
        Assert.True(m.TryVitals(1, out var v) && v.Alive && v.Health == 100 && v.Protected > 0);

        // back in the line of fire, shot at while protected, then after
        double t2 = dead + 6.2;
        m.Moved(1, Feet(p), Pose(PaintTeam.B), t2);                    // within a second of the Up: unchecked
        Assert.Equal(PaintFireVerdict.Ok, m.Fire(0, Shot(10).Msg, t2));
        Assert.Equal(PaintClaimVerdict.Protected, m.Claim(0, Claim(10, 1, p, 18), t2 + 0.2));
        double t3 = dead + 8.5;
        m.Tick(2.2f, t3 - 0.1);
        m.Moved(1, Feet(p), Pose(PaintTeam.B), t3);
        Assert.Equal(PaintFireVerdict.Ok, m.Fire(0, Shot(11).Msg, t3));
        Assert.Equal(PaintClaimVerdict.Ok, m.Claim(0, Claim(11, 1, p, 18), t3 + 0.2));
    }

    [Fact]
    public void Claims_in_the_wrong_order_twice_for_one_shot_or_for_a_shot_never_fired_are_refused()
    {
        var m = Duel(out var p);
        Assert.Equal(PaintClaimVerdict.UnknownShot, m.Claim(0, Claim(1, 1, p, 18), 6.1));          // before the shot was fired
        Assert.Equal(PaintFireVerdict.Ok, m.Fire(0, Shot(1).Msg, 6.2));
        Assert.Equal(PaintFireVerdict.Duplicate, m.Fire(0, Shot(1).Msg, 6.5));                      // the same sequence number again
        Assert.Equal(PaintClaimVerdict.UnknownShot, m.Claim(0, Claim(2, 1, p, 18), 6.6));          // a shot never fired
        Assert.Equal(PaintClaimVerdict.Ok, m.Claim(0, Claim(1, 1, p, 18), 6.6));
        Assert.Equal(PaintClaimVerdict.UsedShot, m.Claim(0, Claim(1, 1, p, 18), 6.7));             // the same hit twice
        Assert.Equal(PaintClaimVerdict.BadVictim, m.Claim(0, Claim(1, 0, p, 18), 6.8));            // yourself
        Assert.Equal(PaintClaimVerdict.BadVictim, m.Claim(0, Claim(1, 5, p, 18), 6.8));            // nobody
        Assert.Equal(PaintClaimVerdict.NoSuchPlayer, m.Claim(6, Claim(1, 1, p, 18), 6.8));
    }

    [Fact]
    public void A_claim_is_refused_for_a_late_one_a_point_off_the_arc_a_victim_elsewhere_and_a_hit_on_the_team()
    {
        var m = Duel(out var p);
        m.Fire(0, Shot(1).Msg, 6.0);
        m.Fire(0, Shot(2).Msg, 6.2);
        m.Fire(0, Shot(3).Msg, 6.4);
        m.Fire(0, Shot(4).Msg, 6.6);
        Assert.Equal(PaintClaimVerdict.Path, m.Claim(0, Claim(1, 1, p + new Vector3(0, 0, 3f), 18), 6.5));
        Assert.Equal(PaintClaimVerdict.Path, m.Claim(0, Claim(1, 1, p, 40), 6.5));          // right place, wrong age
        Assert.Equal(PaintClaimVerdict.VictimFar, m.Claim(0, Claim(2, 1, Shot(2, 30).Point, 30), 6.9));   // on the arc, the victim is not there
        Assert.Equal(PaintClaimVerdict.TooLate, m.Claim(0, Claim(3, 1, p, 18), 9.0));
        Assert.Equal(PaintClaimVerdict.TooLate, m.Claim(0, Claim(4, 1, p, 200), 6.7));
        Assert.Equal(PaintClaimVerdict.Ok, m.Claim(0, Claim(4, 1, p, 18), 6.7));
        // the same side: a friend is not a target
        var team = new PaintMatch(new PaintMatchState(1, 100, 0), Flat());
        team.Join(100, "a", 0, 0); team.Join(101, "b", 0, 0); team.Join(102, "c", 0, 0);   // A, B, A
        team.Start(100, 1);
        team.Moved(0, AFeet, Pose(PaintTeam.A), 4.9);
        team.Moved(2, Feet(p), Pose(PaintTeam.A), 4.9);
        team.Tick(0.016f, 6.0);
        team.Fire(0, Shot(1).Msg, 6.0);
        Assert.Equal(PaintTeam.A, team.State.Slot(2)!.Team);
        Assert.Equal(PaintClaimVerdict.BadVictim, team.Claim(0, Claim(1, 2, p, 18), 6.3));
    }

    [Fact]
    public void Nothing_is_taken_before_the_shooting_starts_or_by_a_stranger()
    {
        var m = new PaintMatch(new PaintMatchState(1, 100, 0), Flat());
        m.Join(100, "a", 0, 0); m.Join(101, "b", 0, 0);
        Assert.Equal(PaintFireVerdict.NotPlaying, m.Fire(0, Shot(1).Msg, 0.5));                    // lobby
        m.Start(100, 1);
        m.Moved(0, AFeet, Pose(PaintTeam.A), 4.9);
        Assert.Equal(PaintFireVerdict.NotPlaying, m.Fire(0, Shot(1).Msg, 5.0));                    // countdown
        Assert.Equal(PaintClaimVerdict.NotPlaying, m.Claim(0, new ClaimMsg(1, 1, default, 0), 5.0));
        m.Tick(0.016f, 6.0);
        Assert.Equal(PaintFireVerdict.NoSuchPlayer, m.Fire(5, Shot(1).Msg, 6.0));
        Assert.Equal(PaintFireVerdict.NoSuchPlayer, m.Fire(99, Shot(1).Msg, 6.0));
        Assert.Equal(PaintFireVerdict.Ok, m.Fire(0, Shot(1).Msg, 6.0));
    }

    [Fact]
    public void The_fire_rules_refuse_a_burst_a_quick_charge_a_diver_a_far_muzzle_and_an_empty_tank()
    {
        var m = Started(AFeet, new Vector3(10, 0, 0));
        // rate: three at once pass, the fourth does not
        Assert.Equal(PaintFireVerdict.Ok, m.Fire(0, Shot(1).Msg, 6.0));
        Assert.Equal(PaintFireVerdict.Ok, m.Fire(0, Shot(2).Msg, 6.0));
        Assert.Equal(PaintFireVerdict.Ok, m.Fire(0, Shot(3).Msg, 6.0));
        Assert.Equal(PaintFireVerdict.Rate, m.Fire(0, Shot(4).Msg, 6.0));
        // charge: a full one 0.05 s after the last shot is clamped under the useful minimum; later ones pass, clamped to what the time allows
        var c = Started(AFeet, new Vector3(10, 0, 0));
        var muzzle = AFeet + new Vector3(0.5f, 1.4f, 0);
        Assert.Equal(PaintFireVerdict.Ok, c.Fire(0, Shot(1).Msg, 6.0));
        Assert.Equal(PaintFireVerdict.Charge, c.Fire(0, FireMsg.Make(5, muzzle, Vector3.Right, 1f), 6.05));
        Assert.Equal(PaintFireVerdict.Ok, c.Fire(0, FireMsg.Make(6, muzzle, Vector3.Right, 1f), 7.3));
        Assert.Equal(255, c.Events.Last(e => e.Kind == PaintEventKind.Shot).Shot.Charge);
        Assert.Equal(PaintFireVerdict.Ok, c.Fire(0, FireMsg.Make(7, muzzle, Vector3.Right, 1f), 7.9));   // 0.6 s after the last: about 83 % fits
        Assert.InRange((int)c.Events.Last(e => e.Kind == PaintEventKind.Shot).Shot.Charge, 150, 215);
        // the muzzle: 6 m from the body
        var far = FireMsg.Make(8, AFeet + new Vector3(6f, 1.4f, 0), Vector3.Right, 0f);
        Assert.Equal(PaintFireVerdict.Muzzle, m.Fire(0, far, 10.0));
        // a muzzle behind the wall at z = 8: the shooter stands beside it
        var wall = Started(new Vector3(-0.6f, 0, 8), new Vector3(10, 0, -8));
        var through = FireMsg.Make(1, new Vector3(0.9f, 1.4f, 8), Vector3.Right, 0f);
        Assert.Equal(PaintFireVerdict.Muzzle, wall.Fire(0, through, 6.0));
        // a diver does not shoot, and a shot ordered with the pose: it is judged on the pose of the edge it says it left from
        var dive = Started(AFeet, new Vector3(10, 0, 0));
        dive.Moved(0, AFeet, Pose(PaintTeam.A, dive: true, edge: 1), 6.0);
        Assert.Equal(PaintFireVerdict.Diving, dive.Fire(0, Shot(1, edge: 1).Msg, 6.05));          // diving at its own edge
        Assert.Equal(PaintFireVerdict.Held, dive.Fire(0, Shot(2, edge: 2).Msg, 6.06));            // says it popped, the pose has not shown it: it waits
        Assert.Empty(dive.Events.Where(e => e.Kind == PaintEventKind.Shot));
        dive.Moved(0, AFeet, Pose(PaintTeam.A, edge: 2), 6.1);                                    // the pop arrives: the held shot goes out at the next tick
        dive.Tick(0.016f, 6.1);
        Assert.Single(dive.Events, e => e.Kind == PaintEventKind.Shot);
        Assert.Equal(PaintFireVerdict.Ok, dive.Fire(0, Shot(3, edge: 2).Msg, 6.3));              // up at its own edge, 0.2 s after the pop
        dive.Moved(0, AFeet, Pose(PaintTeam.A, dive: true, edge: 3), 6.4);
        Assert.Equal(PaintFireVerdict.Ok, dive.Fire(0, Shot(4, edge: 2).Msg, 6.5));              // left before it went back under: the shot is late, not hidden
        Assert.Equal(PaintFireVerdict.Diving, dive.Fire(0, Shot(5, edge: 3).Msg, 6.6));
        Assert.Equal(PaintFireVerdict.Diving, dive.Fire(0, Shot(6, edge: 2).Msg, 7.2));          // an edge the pose left long ago is gone
        // a shot that claims a pop the pose never shows is refused when the wait runs out, and the log says so
        var liar = Started(AFeet, new Vector3(10, 0, 0));
        liar.Moved(0, AFeet, Pose(PaintTeam.A, dive: true, edge: 1), 6.0);
        liar.Events.Clear();
        Assert.Equal(PaintFireVerdict.Held, liar.Fire(0, Shot(1, edge: 2).Msg, 6.1));
        liar.Moved(0, AFeet, Pose(PaintTeam.A, dive: true, edge: 1), 6.3);
        liar.Tick(0.016f, 6.3);
        Assert.Empty(liar.Events.Where(e => e.Kind == PaintEventKind.Refused));
        liar.Moved(0, AFeet, Pose(PaintTeam.A, dive: true, edge: 1), 6.6);
        liar.Tick(0.016f, 6.6);
        Assert.Single(liar.Events, e => e.Kind == PaintEventKind.Refused && e.Value == (int)PaintFireVerdict.Diving);
        Assert.Empty(liar.Events.Where(e => e.Kind == PaintEventKind.Shot));
        // the tank: 100 shots at the weapon's pace empty it, three more are the slack, then no
        var tank = Started(AFeet, new Vector3(10, 0, 0));
        double t = 6.0;
        int ok = 0;
        for (ushort i = 1; i <= 110; i++, t += 0.17)
            if (tank.Fire(0, Shot(i).Msg, t) == PaintFireVerdict.Ok) ok++;
        Assert.InRange(ok, 100, 104);
        Assert.Equal(PaintFireVerdict.Tank, tank.Fire(0, Shot(200).Msg, t));
        Assert.True(tank.TryVitals(0, out var vit) && vit.Tank == 0);
    }

    [Fact]
    public void A_swimmer_in_its_own_paint_cannot_be_hit_and_one_whose_paint_ran_out_can()
    {
        var p = Shot(1).Point;
        var feet = Feet(p);
        var m = Started(AFeet, feet);
        m.Grid.Apply(Splat.At(feet + new Vector3(0, 0.02f, 0), 1.5f, PaintTeam.B, 3));              // B's paint under B
        for (double t = 6.0; t <= 6.8; t += 0.1) m.Moved(1, feet, Pose(PaintTeam.B, dive: true), t);
        Assert.True(m.IsHidden(1));
        Assert.Equal(PaintFireVerdict.Ok, m.Fire(0, Shot(1).Msg, 6.8));
        Assert.Equal(PaintClaimVerdict.Hidden, m.Claim(0, Claim(1, 1, p, 18), 6.85));
        // it comes up for air at 6.9: a pose in the window that is not backed makes it a target at once
        m.Moved(1, feet, Pose(PaintTeam.B), 6.9);
        Assert.Equal(PaintFireVerdict.Ok, m.Fire(0, Shot(2).Msg, 7.0));
        Assert.Equal(PaintClaimVerdict.Ok, m.Claim(0, Claim(2, 1, p, 18), 7.1));
        for (double t = 7.2; t <= 7.8; t += 0.1) m.Moved(1, feet, Pose(PaintTeam.B), t);
        Assert.False(m.IsHidden(1));
        Assert.Equal(PaintFireVerdict.Ok, m.Fire(0, Shot(3).Msg, 7.8));
        Assert.Equal(PaintClaimVerdict.Ok, m.Claim(0, Claim(3, 1, p, 18), 7.9));
        // a diver on bare floor is not hidden, and one on the other team's paint is not either
        var bare = Started(AFeet, feet);
        for (double t = 6.0; t <= 6.8; t += 0.1) bare.Moved(1, feet, Pose(PaintTeam.B, dive: true), t);
        Assert.False(bare.IsHidden(1));
        var wrong = Started(AFeet, feet);
        wrong.Grid.Apply(Splat.At(feet + new Vector3(0, 0.02f, 0), 1.5f, PaintTeam.A, 3));
        for (double t = 6.0; t <= 6.8; t += 0.1) wrong.Moved(1, feet, Pose(PaintTeam.B, dive: true), t);
        Assert.False(wrong.IsHidden(1));
    }

    [Fact]
    public void Shots_paint_the_grid_through_the_log_and_cells_painted_are_counted_per_player()
    {
        var m = Started(AFeet, new Vector3(10, 0, 0));
        double t = 6.0;
        for (ushort i = 1; i <= 6; i++, t += 0.17) Assert.Equal(PaintFireVerdict.Ok, m.Fire(0, FireMsg.Make(i, AFeet + new Vector3(0.5f, 1.4f, 0), new Vector3(1, -0.25f, 0).Normalized(), 0f), t));
        for (int i = 0; i < 120; i++) m.Tick(1f / 60f, t + i / 60.0);
        Assert.True(m.Log.Count > 6);
        Assert.Contains(m.Log, s => s.Kind == PaintKind.Drip);
        Assert.Contains(m.Log, s => s.Kind == PaintKind.Impact);
        Assert.True(m.Grid.Count(PaintTeam.A) > 20);
        Assert.Equal(0, m.Grid.Count(PaintTeam.B));
        // a client that replays the log has the same paint
        var client = new PaintShownGrid(m.Layout);
        foreach (var s in m.Log) client.Confirm(s.ToSplat());
        Assert.Equal(m.Grid.Checksum(), client.Checksum());
        Assert.Equal(m.Grid.Count(PaintTeam.A), client.Confirmed.Count(PaintTeam.A));
        var final = m.Final();
        Assert.Contains(final.Players, s => s.Slot == 0 && s.Painted > 20);
    }

    [Fact]
    public void Three_strikes_of_a_move_the_rules_forbid_in_two_seconds_put_the_body_back_and_leaving_the_arena_respawns_it()
    {
        var m = Started(AFeet, new Vector3(10, 0, 0));
        m.Tick(0.1f, 8.0);
        m.Moved(0, AFeet, Pose(PaintTeam.A), 8.0);
        Assert.Equal(PaintMoveVerdict.TooFast, m.Moved(0, new Vector3(5, 0, 0), Pose(PaintTeam.A), 8.1));
        Assert.Equal(PaintMoveVerdict.TooFast, m.Moved(0, new Vector3(6, 0, 0), Pose(PaintTeam.A), 8.2));
        Assert.DoesNotContain(m.Events, e => e.Kind == PaintEventKind.PutBack);
        Assert.Equal(PaintMoveVerdict.TooFast, m.Moved(0, new Vector3(7, 0, 0), Pose(PaintTeam.A), 8.3));
        var back = Assert.Single(m.Events, e => e.Kind == PaintEventKind.PutBack);
        Assert.Equal((0, AFeet), (back.Slot, back.Pos));                                       // the last good place
        // strikes spread over more than two seconds do not add up
        var slow = Started(AFeet, new Vector3(10, 0, 0));
        slow.Tick(0.1f, 8.0);
        slow.Moved(0, AFeet, Pose(PaintTeam.A), 8.0);
        foreach (double t in new[] { 8.1, 10.5, 13.0 }) slow.Moved(0, AFeet + new Vector3(8f, 0, 0), Pose(PaintTeam.A), t);
        Assert.DoesNotContain(slow.Events, e => e.Kind == PaintEventKind.PutBack);
        // out of the arena: one pose is enough, and it goes to a spawn
        var oob = Started(AFeet, new Vector3(10, 0, 0));
        oob.Tick(0.1f, 8.0);
        Assert.Equal(PaintMoveVerdict.OutOfBounds, oob.Moved(0, new Vector3(0, -9, 0), Pose(PaintTeam.A), 8.1));
        var put = Assert.Single(oob.Events, e => e.Kind == PaintEventKind.PutBack);
        Assert.Contains(oob.Layout.SpawnsA, s => s.Position == put.Pos);
    }

    [Fact]
    public void A_late_joiner_gets_a_snapshot_and_then_the_splats_from_its_number_and_has_the_same_checksum()
    {
        var m = new PaintMatch(new PaintMatchState(1, 100, 0), Flat());
        m.Join(100, "a", 0, 0); m.Join(101, "b", 0, 0); m.Join(102, "c", 0, 0);
        m.Start(100, 1);
        for (int i = 0; i < 3; i++) m.Moved(i, m.SpawnOf(i).Position, Pose(i == 1 ? PaintTeam.B : PaintTeam.A), 4.9);
        m.Tick(0.016f, 6.0);
        double t = 6.0;
        var muzzle = m.SpawnOf(0).Position + new Vector3(0.5f, 1.4f, 0);
        for (ushort i = 1; i <= 8; i++, t += 0.17) m.Fire(0, FireMsg.Make(i, muzzle, new Vector3(1, -0.3f, 0.2f).Normalized(), 0f), t);
        for (int i = 0; i < 90; i++) m.Tick(1f / 60f, t + i / 60.0);
        int n = m.Log.Count;
        Assert.True(n > 10);
        Assert.Equal(PaintJoin.Joined, m.Join(103, "late", 0, t + 2));
        var snapshot = m.Snapshot();
        var late = new PaintShownGrid(m.Layout);
        Assert.True(late.LoadSnapshot(snapshot, out uint number));
        Assert.Equal((uint)n, number);
        Assert.Equal(m.Grid.Checksum(), late.Checksum());
        // the paint goes on: the joiner reads from its number
        for (ushort i = 9; i <= 12; i++, t += 0.17) m.Fire(0, FireMsg.Make(i, muzzle, new Vector3(1, -0.3f, -0.2f).Normalized(), 0f), t);
        for (int i = 0; i < 90; i++) m.Tick(1f / 60f, t + 2 + i / 60.0);
        Assert.True(m.Log.Count > n);
        foreach (var s in m.LogFrom((int)number)) late.Confirm(s.ToSplat());
        Assert.Equal(m.Grid.Checksum(), late.Checksum());
        Assert.Equal(m.Grid.Count(PaintTeam.A), late.Confirmed.Count(PaintTeam.A));
    }

    [Fact]
    public void A_whole_match_goes_through_every_phase_and_the_reveal_holds_the_score_and_the_winner()
    {
        var m = Started(AFeet, new Vector3(10, 0, 0));
        m.Grid.Apply(Splat.At(new Vector3(-5, 0.02f, 0), 3f, PaintTeam.A, 1));                        // A is ahead
        m.Tick(0.1f, m.State.EndsAt + 0.1);
        Assert.Equal(PaintPhase.Reveal, m.State.Phase);
        Assert.True(m.State.CellsA > 0);
        Assert.Equal(0, m.State.CellsB);
        Assert.Equal(PaintTeam.A, m.State.Winner);
        Assert.Equal(m.State.CellsA, m.Final().CellsA);
        Assert.Equal(PaintFireVerdict.NotPlaying, m.Fire(0, Shot(1).Msg, m.State.EndsAt + 1));
        m.Tick(0.1f, m.State.RevealEnds + 0.1);
        Assert.Equal(PaintPhase.Results, m.State.Phase);
        m.Tick(0.1f, m.State.ResultsEnds + 0.1);
        Assert.Equal(PaintPhase.Lobby, m.State.Phase);
        Assert.True(m.Start(100, m.State.ResultsEnds + 1));                                           // a rematch starts with a clean grid
        Assert.Equal(0, m.Grid.Count(PaintTeam.A));
        Assert.Empty(m.Log);
    }

    [Fact]
    public void A_player_who_leaves_a_running_match_forfeits_when_it_was_the_last_of_its_team_and_the_paint_stays()
    {
        var m = Started(AFeet, new Vector3(10, 0, 0));
        m.Grid.Apply(Splat.At(new Vector3(5, 0.02f, 0), 3f, PaintTeam.B, 1));
        Assert.True(m.Leave(101, 20));
        Assert.Equal(PaintPhase.Reveal, m.State.Phase);
        Assert.Equal(PaintTeam.A, m.State.Winner);                                                   // B had the paint, A has the match
        Assert.True(m.State.Forfeit);
        Assert.True(m.Grid.Count(PaintTeam.B) > 0);
        Assert.False(m.Leave(101, 21));
    }

    // ---- the shown grid ------------------------------------------------------------------------------------------

    private static readonly Vector3 Spot = new(-5f, 0, 1f);

    [Fact]
    public void A_predicted_splat_shows_at_once_and_the_confirmed_grid_and_its_checksum_do_not_move()
    {
        var g = new PaintShownGrid(Flat());
        uint sum = g.Checksum();
        g.Predict(new PackedSplat(-500, 2, 100, PaintKind.Impact, PaintTeam.A).ToSplat(), 10.0, 0.6);
        Assert.True(g.Pending > 0);
        Assert.Equal(PaintTeam.A, g.Shown.Near(Spot, Vector3.Up, 0.3f, out _));
        Assert.Equal(PaintTeam.None, g.Confirmed.Near(Spot, Vector3.Up, 0.3f, out _));
        Assert.Equal(sum, g.Checksum());
        Assert.Equal(0, g.Confirmed.Count(PaintTeam.A));
    }

    [Fact]
    public void A_predicted_splat_that_is_confirmed_is_the_same_cells_and_clears_its_pending_cells()
    {
        var g = new PaintShownGrid(Flat());
        var p = new PackedSplat(-500, 2, 100, PaintKind.Impact, PaintTeam.A);
        g.Predict(p.ToSplat(), 10.0, 0.6);
        var shownBefore = (byte[])g.Shown.Cells.Clone();
        g.Confirm(p.ToSplat());
        Assert.Equal(0, g.Pending);
        Assert.Equal(shownBefore, g.Shown.Cells);                                                    // what was shown is what is confirmed
        Assert.Equal(g.Confirmed.Cells, g.Shown.Cells);
        Assert.True(g.Confirmed.Count(PaintTeam.A) > 0);
    }

    [Fact]
    public void An_unconfirmed_prediction_expires_to_the_confirmed_colour()
    {
        var g = new PaintShownGrid(Flat());
        g.Confirm(new PackedSplat(-500, 2, 100, PaintKind.Burst, PaintTeam.B).ToSplat());          // B owns the ground
        g.Predict(new PackedSplat(-500, 2, 100, PaintKind.Impact, PaintTeam.A).ToSplat(), 10.0, 0.6);
        Assert.Equal(PaintTeam.A, g.Shown.Near(Spot, Vector3.Up, 0.3f, out _));
        g.Expire(10.5);
        Assert.Equal(PaintTeam.A, g.Shown.Near(Spot, Vector3.Up, 0.3f, out _));  // not yet
        g.Expire(10.7);
        Assert.Equal(0, g.Pending);
        Assert.Equal(PaintTeam.B, g.Shown.Near(Spot, Vector3.Up, 0.3f, out _));
        Assert.Equal(g.Confirmed.Cells, g.Shown.Cells);
        Assert.InRange(PaintShownGrid.Lifetime(0.05), 0.6, 0.61);
        Assert.Equal(1.3, PaintShownGrid.Lifetime(0.5), 6);
    }

    [Fact]
    public void An_enemy_splat_over_a_pending_cell_wins_and_the_cell_is_no_longer_pending()
    {
        var g = new PaintShownGrid(Flat());
        g.Predict(new PackedSplat(-500, 2, 100, PaintKind.Impact, PaintTeam.A).ToSplat(), 10.0, 0.6);
        g.Confirm(new PackedSplat(-500, 2, 100, PaintKind.Burst, PaintTeam.B).ToSplat());
        Assert.Equal(0, g.Pending);
        Assert.Equal(PaintTeam.B, g.Shown.Near(Spot, Vector3.Up, 0.3f, out _));
        g.Expire(20);
        Assert.Equal(PaintTeam.B, g.Shown.Near(Spot, Vector3.Up, 0.3f, out _));
    }

    [Fact]
    public void A_confirmed_splat_elsewhere_leaves_a_prediction_alone_and_a_snapshot_replaces_everything()
    {
        var g = new PaintShownGrid(Flat());
        g.Predict(new PackedSplat(-500, 2, 100, PaintKind.Impact, PaintTeam.A).ToSplat(), 10.0, 0.6);
        int pending = g.Pending;
        g.Confirm(new PackedSplat(1500, 2, -800, PaintKind.Impact, PaintTeam.B).ToSplat());
        Assert.Equal(pending, g.Pending);
        var server = new PaintGrid(Flat());
        server.Apply(new PackedSplat(0, 2, 0, PaintKind.Burst, PaintTeam.B).ToSplat());
        Assert.True(g.LoadSnapshot(PaintWire.PackSnapshot(77, server), out uint n));
        Assert.Equal(77u, n);
        Assert.Equal(0, g.Pending);
        Assert.Equal(server.Checksum(), g.Checksum());
        Assert.Equal(server.Cells, g.Shown.Cells);
        Assert.False(g.LoadSnapshot(new byte[10], out _));
        Assert.Equal(server.Checksum(), g.Checksum());
    }
}
