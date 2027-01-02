using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Bots;
using UnitSport.PaintArena;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The paint bots' seats in a match, their waypoint graph and their pure decisions (#2590): PaintMatchState, PaintNav, PaintTactics.</summary>
public class PaintBotTests
{
    private static PaintMatchState WithBots(params long[] people)
    {
        var g = new PaintMatchState(1, people[0], 0) { Bots = true };
        foreach (long p in people) g.Join(p, "p" + p, 0, 0);
        return g;
    }

    [Fact]
    public void One_person_starts_and_bots_fill_both_teams_to_four()
    {
        var g = WithBots(10);
        Assert.True(g.Start(10, 1));
        Assert.Equal(1, g.HumanCount);
        Assert.Equal(4, g.Count(PaintTeam.A));
        Assert.Equal(4, g.Count(PaintTeam.B));
        Assert.Equal(8, g.Members.Select(m => m.Slot).Distinct().Count());
        Assert.Equal(7, g.Members.Count(m => m.Bot && m.Peer < 0));
    }

    [Fact]
    public void Without_bots_one_person_cannot_start()
    {
        var g = new PaintMatchState(1, 10, 0);
        g.Join(10, "a", 0, 0);
        Assert.False(g.Start(10, 1));
    }

    [Fact]
    public void A_leaver_is_replaced_by_a_bot_on_the_same_team_and_a_late_joiner_takes_a_bots_seat()
    {
        var g = WithBots(10, 11);
        g.Start(10, 1);
        g.Update(g.PlayingAt);
        var left = g.Find(11)!;
        (int slot, var team) = (left.Slot, left.Team);
        Assert.True(g.Leave(11, 10));
        Assert.True(g.Slot(slot) is { Bot: true, Present: true } && g.Slot(slot)!.Team == team);
        Assert.Equal(PaintPhase.Playing, g.Phase);
        Assert.Equal(PaintJoin.Joined, g.Join(12, "c", 0, 20));
        var joined = g.Find(12)!;
        Assert.False(joined.Bot);
        Assert.NotEqual(g.Find(10)!.Team, joined.Team);   // the team with fewer people
        Assert.Equal(4, g.Count(joined.Team));
        Assert.Equal(8, g.Members.Count);
    }

    [Fact]
    public void The_match_closes_when_no_person_is_left_and_a_rematch_has_no_bots()
    {
        var g = WithBots(10);
        g.Start(10, 1);
        g.Update(g.PlayingAt);
        g.Update(g.EndsAt);
        g.Update(g.RevealEnds);
        g.Update(g.ResultsEnds);
        Assert.Equal(PaintPhase.Lobby, g.Phase);
        Assert.Single(g.Members);
        g.Start(10, g.LobbyEnds - 1);
        g.Leave(10, g.PlayingAt);
        Assert.Equal(PaintPhase.Closed, g.Phase);
    }

    [Fact]
    public void Only_the_opener_or_an_admin_sets_the_bots_and_only_in_the_lobby()
    {
        var l = new PaintLobbies { Bots = true };
        l.Open(10, "a", 0, 0);
        l.Join(11, "b", 0, 0, 0);
        Assert.Contains("opener", l.SetBots(11, "off", false));
        Assert.Equal("bots on (hard).", l.SetBots(10, "hard", false));
        Assert.Equal("bots off.", l.SetBots(11, "off", true));
        Assert.Equal("At least 2 players.", new PaintLobbies { Bots = false }.Also(x => x.Open(1, "a", 0, 0)).Start(1, 0));
        l.SetBots(10, "easy", false);
        l.Start(10, 1);
        Assert.Contains("lobby", l.SetBots(10, "off", false));
    }

    [Fact]
    public void A_lobby_never_starts_by_itself_for_one_person_with_bots()
    {
        var g = WithBots(10);
        g.Update(g.LobbyEnds + 1);
        Assert.Equal(PaintPhase.Lobby, g.Phase);
    }

    // ---- the waypoint graph --------------------------------------------------------------------------------------

    private static readonly ArenaLayout Layout = ArenaLayout.ById("dorfplatz")!;
    private static readonly PaintNav Nav = PaintNav.Of(Layout);

    [Fact]
    public void The_indexed_paint_lookup_answers_as_a_scan_of_every_panel()
    {
        var grid = new PaintGrid(Layout);
        var rng = new Random(2590);
        var b = Layout.Bounds.Grow(1f);
        int found = 0;
        for (int i = 0; i < 6000; i++)
        {
            var at = b.Position + new Vector3(rng.NextSingle() * b.Size.X, rng.NextSingle() * 4f, rng.NextSingle() * b.Size.Z);
            var normal = (i % 3) switch { 0 => Vector3.Up, 1 => Vector3.Right, _ => Vector3.Forward };
            float reach = i % 2 == 0 ? 0.3f : 0.5f;
            int expected = -1;
            float best = reach;
            for (int p = 0; p < grid.Panels.Count; p++)
            {
                var panel = grid.Panels[p];
                if (panel.Normal.Normalized().Dot(normal) < 0.5f) continue;
                float dist = MathF.Abs(panel.Project(at, out float u, out float v));
                if (dist >= best || u < 0 || v < 0 || u >= panel.SizeU || v >= panel.SizeV) continue;
                (best, expected) = (dist, p);
            }
            grid.Near(at, normal, reach, out int got);
            Assert.Equal(expected, got);
            if (got >= 0) found++;
        }
        Assert.True(found > 300, $"only {found} places had a panel");
    }

    [Fact]
    public void Every_waypoint_is_reached_from_both_spawns_and_leads_back_to_both_teams_ground()
    {
        Assert.InRange(Nav.Count, 800, 2500);
        foreach (var spawns in new[] { Layout.SpawnsA, Layout.SpawnsB })
        {
            var seen = Flood(Nav.Nearest(spawns[0].Position));
            // the other team's spawn platform is left by dropping off it and never climbed back to
            for (int i = 0; i < Nav.Count; i++)
                Assert.True(seen[i] || Nav.Platform(i), $"waypoint {Nav[i]} is not reached from {spawns[0].Position}");
        }
        // no pit: from every waypoint the middle of the arena is reached
        int middle = Nav.Nearest(new Vector3(2.5f, 1.25f, 0.5f));
        for (int i = 0; i < Nav.Count; i++) Assert.True(Flood(i)[middle], $"no way back from {Nav[i]}");
    }

    private static bool[] Flood(int from)
    {
        var seen = new bool[Nav.Count];
        var queue = new Queue<int>();
        seen[from] = true;
        queue.Enqueue(from);
        while (queue.Count > 0)
            foreach (var e in Nav.EdgesOf(queue.Dequeue()))
                if (!seen[e.To]) { seen[e.To] = true; queue.Enqueue(e.To); }
        return seen;
    }

    [Fact]
    public void Every_edge_passes_its_clearance_and_the_graph_is_symmetric()
    {
        int climbs = 0, drops = 0, ramps = 0;
        for (int i = 0; i < Nav.Count; i++)
        {
            var a = Nav[i];
            Assert.True(PaintNav.Clear(Layout, a.X, a.Y, a.Z));
            int twin = Nav.Nearest(new Vector3(-a.X, a.Y, -a.Z));
            Assert.True((Nav[twin] - new Vector3(-a.X, a.Y, -a.Z)).Length() < 0.01f, $"{a} has no twin");
            Assert.Equal(Nav.EdgesOf(i).Length, Nav.EdgesOf(twin).Length);
            foreach (var e in Nav.EdgesOf(i))
            {
                var b = Nav[e.To];
                switch (e.Step)
                {
                    case PaintStep.Walk: Assert.True(PaintNav.CanWalk(Layout, a, b)); if (MathF.Abs(a.Y - b.Y) > 0.1f) ramps++; break;
                    case PaintStep.Drop: Assert.True(b.Y < a.Y && PaintNav.Clear(Layout, b.X, a.Y + 0.05f, b.Z)); drops++; break;
                    case PaintStep.Climb: Assert.True(PaintNav.Climbable(Layout, a, b, out _)); climbs++; break;
                }
            }
        }
        Assert.True(ramps > 20 && drops > 50 && climbs > 30, $"ramps {ramps}, drops {drops}, climbs {climbs}");
        // the high lane's west end wall is a climb (the plan's route up)
        int foot = Nav.Nearest(new Vector3(-22.5f, 0, -14.5f));
        Assert.Contains(Nav.EdgesOf(foot).ToArray(), e => e.Step == PaintStep.Climb && Nav[e.To].Y > 2.9f);
    }

    [Fact]
    public void A_path_crosses_the_arena_and_a_banned_edge_is_walked_round()
    {
        var path = new int[96];
        int from = Nav.Nearest(Layout.SpawnsA[0].Position), to = Nav.Nearest(new Vector3(18, 0, 0));
        int n = Nav.Path(from, to, path);
        Assert.InRange(n, 30, 96);
        Assert.Equal(to, path[n - 1]);
        int m = Nav.Path(from, to, path, from, path[0]);
        Assert.True(m > 0);
    }

    // ---- the decisions -------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(0f)]
    [InlineData(1.3f)]
    [InlineData(-2.6f)]
    public void The_stick_walks_where_it_is_told_whatever_the_view(float yaw)
    {
        var wish = new Vector3(0.6f, 0, -0.8f);
        var stick = PaintTactics.Stick(wish, yaw);
        var walked = new PaintIntent(stick, yaw, 0, false, false, false).Wish;
        Assert.True((walked - wish).Length() < 0.01f, $"{walked}");
    }

    [Fact]
    public void Eyes_see_ahead_not_behind_and_not_through_a_wall()
    {
        var eye = new Vector3(-20, 3, 0);
        var ahead = new Vector3(-12, 0, 0);
        float east = PaintTactics.YawTo(eye, ahead);
        Assert.True(PaintTactics.Sees(Layout, eye, east, ahead, false, out _));
        Assert.False(PaintTactics.Sees(Layout, eye, east + MathF.PI, ahead, false, out _));
        // behind the fountain
        Assert.False(PaintTactics.Sees(Layout, new Vector3(-6, 2.2f, 0), east, new Vector3(6, 0.6f, 0), false, out _));
    }

    [Fact]
    public void A_bot_retreats_when_hurt_or_dry_and_comes_back_stocked()
    {
        var skill = PaintSkill.From(BotProfile.For(1, 1, BotDifficulty.Normal));
        Assert.False(PaintTactics.Retreat(false, 100, 100, skill));
        Assert.True(PaintTactics.Retreat(false, 30, 100, skill));
        Assert.True(PaintTactics.Retreat(false, 100, 5, skill));
        Assert.True(PaintTactics.Retreat(true, 60, 100, skill));
        Assert.False(PaintTactics.Retreat(true, 90, 80, skill));
    }

    [Fact]
    public void Team_mates_go_to_different_ground()
    {
        var owner = new PaintTeam[Nav.Count];
        var from = new Vector3(-16, 0, 0);
        int first = PaintTactics.ChooseGround(Nav, owner, PaintTeam.A, from, ReadOnlySpan<Vector3>.Empty, -1);
        Span<Vector3> mates = stackalloc Vector3[1] { Nav[first] };
        int second = PaintTactics.ChooseGround(Nav, owner, PaintTeam.A, from, mates, -1);
        Assert.True((Nav[first] - Nav[second]).Length() >= 7f, $"{Nav[first]} and {Nav[second]}");
        Array.Fill(owner, PaintTeam.A);
        Assert.Equal(-1, PaintTactics.ChooseGround(Nav, owner, PaintTeam.A, from, mates, -1));
    }

    [Fact]
    public void A_bot_that_reached_its_block_goes_on_to_another()
    {
        var owner = new PaintTeam[Nav.Count];
        int first = PaintTactics.ChooseGround(Nav, owner, PaintTeam.A, new Vector3(-16, 0, 0), ReadOnlySpan<Vector3>.Empty, -1);
        var there = Nav[first];
        var on = Nav[PaintTactics.ChooseGround(Nav, owner, PaintTeam.A, there, ReadOnlySpan<Vector3>.Empty, first)];
        Assert.True(new Vector2(on.X - there.X, on.Z - there.Z).Length() >= PaintTactics.MinMove, $"{there} then {on}");
    }
}

file static class TestExtensions
{
    public static T Also<T>(this T value, Action<T> act) { act(value); return value; }
}
