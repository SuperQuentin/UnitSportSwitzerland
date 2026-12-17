using System.Linq;
using Godot;
using UnitSport.PaintArena;
using Xunit;

namespace UnitSport.Tests;

/// <summary>What a match shows (#2408 phase 2, steps 13 and 15): the other bodies from the replicated pose, the clock and roster, the reveal and the results table.</summary>
public class PaintMatchViewTests
{
    private static PaintPose Pose(bool dive = false, bool inPaint = false, bool climbing = false, bool alive = true) =>
        new(PaintTeam.A, dive, inPaint, climbing, 0, false, false, alive, 1);

    [Fact]
    public void A_standing_body_shows_its_figure_steps_and_a_teammates_tag_only()
    {
        var mate = PaintRemote.Of(Pose(), alive: true, exposed: false, speed: 4f, teammate: true);
        Assert.True(mate.Figure && mate.Steps && mate.Tag && !mate.Marmot && !mate.Bump && !mate.Concealed);
        var enemy = PaintRemote.Of(Pose(), true, false, 4f, teammate: false);
        Assert.True(enemy.Figure && enemy.Steps && !enemy.Tag);   // an enemy's tag is never shown
    }

    [Fact]
    public void A_slow_swimmer_in_paint_shows_nothing_at_all()
    {
        foreach (bool teammate in new[] { true, false })
        {
            var s = PaintRemote.Of(Pose(dive: true, inPaint: true), true, false, 1f, teammate);
            Assert.Equal(new PaintShown(false, false, false, false, false, true), s);
        }
    }

    [Fact]
    public void A_swimmer_over_three_metres_a_second_shows_the_bump_and_still_no_figure_tag_or_steps()
    {
        var s = PaintRemote.Of(Pose(dive: true, inPaint: true), true, false, PaintTuning.BumpSpeed + 0.1f, teammate: true);
        Assert.True(s.Bump && !s.Figure && !s.Marmot && !s.Tag && !s.Steps && s.Concealed);
        Assert.False(PaintRemote.Of(Pose(dive: true, inPaint: true), true, false, PaintTuning.BumpSpeed - 0.1f, true).Bump);
    }

    [Fact]
    public void A_marmot_off_paint_is_seen_and_silent()
    {
        var s = PaintRemote.Of(Pose(dive: true, inPaint: false), true, false, 5f, teammate: false);
        Assert.True(s.Marmot && !s.Figure && !s.Bump && !s.Steps && !s.Concealed && !s.Tag);
    }

    [Fact]
    public void A_swimmer_the_server_exposed_is_a_marmot_in_plain_view_whatever_its_pose_claims()
    {
        // a forged "diving in paint" pose with no paint under it: the server said so, so the others see it
        var s = PaintRemote.Of(Pose(dive: true, inPaint: true), true, exposed: true, 1f, teammate: true);
        Assert.True(s.Marmot && !s.Concealed);
        Assert.False(PaintRemote.HidesInPaint(Pose(dive: true, inPaint: true), exposed: true));
        Assert.True(PaintRemote.HidesInPaint(Pose(dive: true, inPaint: true), exposed: false));
    }

    [Fact]
    public void A_splatted_body_shows_nothing_and_stays_hidden_until_it_reached_its_spawn()
    {
        Assert.Equal(new PaintShown(false, false, false, false, false, true), PaintRemote.Of(Pose(alive: false), false, false, 0f, true));
        Assert.False(PaintRemote.Settled(10.1, 10.0, 0f));    // too soon, even standing on the spot
        Assert.False(PaintRemote.Settled(10.6, 10.0, 30f));   // still gliding from where it died
        Assert.True(PaintRemote.Settled(10.6, 10.0, 0.5f));   // there
        Assert.True(PaintRemote.Settled(11.3, 10.0, 30f));    // the wait ran out
    }

    [Fact]
    public void The_wall_direction_and_the_aim_pitch_round_trip()
    {
        foreach (var n in new[] { new Vector3(-1, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 0, -1), new Vector3(0, 0, 1) })
            Assert.Equal(n, PaintRemote.WallNormal(PaintRemote.WallDir(n)));
        foreach (float p in new[] { -1.2f, -0.5f, 0f, 0.3f, 1.2f })
            Assert.InRange(PaintRemote.DecodeAim(PaintRemote.EncodeAim(p)), p - 0.03f, p + 0.03f);
        Assert.Equal(0, PaintRemote.EncodeAim(-9f));
        Assert.Equal(63, PaintRemote.EncodeAim(9f));
        int bits = PaintPose.WithAim(Pose(dive: true, inPaint: true).Pack(), 40);
        Assert.True(PaintPose.TryUnpack(bits, out var back) && back.Dive && back.InPaint && back.Slot == 1);   // the aim rides above the pose
        Assert.Equal(40, PaintPose.AimOf(bits));
        Assert.False(PaintPose.TryUnpack(1 << 19, out _));
    }

    private static PaintMatchState Game(PaintPhase phase, double now = 100)
    {
        var g = new PaintMatchState(1, 10, now - 10);
        g.Join(10, "Ann", 0, now - 9); g.Join(11, "Bob", 0, now - 9); g.Join(12, "Cy", 0, now - 9); g.Join(13, "Di", 0, now - 9);
        g.Start(10, now - 5);   // playing at now, ends 180 s later
        g.Phase = phase;
        return g;
    }

    [Fact]
    public void The_clock_counts_down_before_the_start_and_names_the_seconds_left_in_the_last_ten()
    {
        var g = Game(PaintPhase.Countdown);
        var c = PaintMatchHud.Clock(g, g.PlayingAt - 3.2);
        Assert.Equal(4, c.Count);
        Assert.Equal("3:00", c.Text);
        g.Phase = PaintPhase.Playing;
        c = PaintMatchHud.Clock(g, g.PlayingAt + 0.2);
        Assert.True(c.Go && c.LastSecond == 0 && !c.Danger);
        c = PaintMatchHud.Clock(g, g.EndsAt - 61.0);
        Assert.Equal("1:01", c.Text);
        c = PaintMatchHud.Clock(g, g.EndsAt - 9.5);
        Assert.True(c.Danger);
        Assert.Equal(10, c.LastSecond);
        Assert.Equal(1, PaintMatchHud.Clock(g, g.EndsAt - 0.5).LastSecond);
        Assert.Equal("", PaintMatchHud.Clock(Game(PaintPhase.Reveal), 0).Text);
    }

    [Fact]
    public void Each_side_has_four_seats_and_a_splatted_player_is_greyed()
    {
        var g = Game(PaintPhase.Playing);
        var seats = new PaintSeat[PaintMatchHud.Seats];
        foreach (var team in new[] { PaintTeam.A, PaintTeam.B })
        {
            PaintMatchHud.SeatsOf(g, team, _ => true, seats);
            Assert.Equal(g.Count(team), seats.Count(s => s == PaintSeat.Up));
            Assert.Equal(PaintSeat.Empty, seats[3]);
        }
        var m = g.Members.First(x => x.Team == PaintTeam.A);
        PaintMatchHud.SeatsOf(g, PaintTeam.A, slot => slot != m.Slot, seats);
        Assert.Equal(1, seats.Count(s => s == PaintSeat.Down));
        g.Leave(m.Peer, 120);   // playing: it stays on the roster, gone
        PaintMatchHud.SeatsOf(g, PaintTeam.A, _ => true, seats);
        Assert.Equal(PaintMatchHud.Seats - g.Count(PaintTeam.A), seats.Count(s => s == PaintSeat.Empty));
    }

    [Fact]
    public void The_reveal_bar_fills_then_names_the_winner_and_handles_a_draw()
    {
        Assert.Equal(0f, PaintResults.Fill(0.05f));
        Assert.Equal(1f, PaintResults.Fill(0.6f));
        Assert.InRange(PaintResults.Fill(0.35f), 0.4f, 0.95f);
        Assert.Equal(612, PaintResults.Permille(1357, 2217 * 1));
        Assert.Equal("61.2 %", PaintResults.Percent(612));
        var g = Game(PaintPhase.Reveal);
        g.RevealEnds = 200;
        Assert.Equal(0f, PaintResults.Progress(g, 190));
        Assert.Equal(0.5f, PaintResults.Progress(g, 196), 2);
        Assert.Equal(1f, PaintResults.Progress(g, 300));
        g.Conclude(100, 100);
        Assert.Equal("A draw", PaintResults.Winner(g, PaintTeam.A));
        g.Conclude(100, 100);
        var h = Game(PaintPhase.Reveal);
        h.Conclude(300, 200);
        Assert.Equal("Your team wins", PaintResults.Winner(h, PaintTeam.A));
        Assert.Equal("Team A wins", PaintResults.Winner(h, PaintTeam.B));
        h.Forfeit = true;
        Assert.Contains("left", PaintResults.Winner(h, PaintTeam.A));
    }

    [Fact]
    public void The_results_table_puts_the_winners_first_and_each_team_by_ground_painted()
    {
        var g = Game(PaintPhase.Reveal);
        g.Conclude(100, 300);   // B wins
        g.ApplyStats(g.Members.Select((m, i) => new PaintPlayerStat((byte)m.Slot, m.Team, 10 * (i + 1), (ushort)i, (ushort)(3 - i))).ToArray());
        var rows = PaintResults.Table(g, me: 10);
        Assert.Equal(g.Members.Count, rows.Count);
        Assert.All(rows.Take(g.Count(PaintTeam.B)), r => Assert.Equal(PaintTeam.B, r.Team));
        var b = rows.Where(r => r.Team == PaintTeam.B).ToList();
        Assert.Equal(b.OrderByDescending(r => r.Painted).Select(r => r.Slot), b.Select(r => r.Slot));
        Assert.Single(rows, r => r.Me);
        Assert.Equal(25, PaintResults.Metres(400));   // 400 cells of 0.25 m
    }
}
