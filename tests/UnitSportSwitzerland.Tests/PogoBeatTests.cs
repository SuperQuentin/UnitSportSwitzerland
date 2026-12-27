using UnitSport.Concert;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>The concert pogo's rhythm judge (src/Concert/PogoBeat.cs, linked in, #1150).</summary>
public class PogoBeatTests
{
    private const double Spb = 0.5;   // 120 BPM

    [Fact]
    public void Grades_by_time_off_the_beat()
    {
        var j = new PogoBeat();
        Assert.Equal(PogoGrade.Perfect, j.Press(10.0 + 0.05 / Spb, Spb));
        Assert.Equal(PogoGrade.Good, j.Press(11.0 - 0.12 / Spb, Spb));
        Assert.Equal(PogoGrade.Miss, j.Press(12.5, Spb));
        Assert.Equal(0, j.Combo);
        Assert.Equal(2, j.Best);
    }

    [Fact]
    public void Two_presses_on_one_beat_is_a_miss()
    {
        var j = new PogoBeat();
        Assert.NotEqual(PogoGrade.Miss, j.Press(4.0, Spb));
        Assert.Equal(PogoGrade.Miss, j.Press(4.05, Spb));
    }

    [Fact]
    public void A_hit_starts_the_pogo_and_two_beats_let_go_end_it()
    {
        var j = new PogoBeat();
        j.Tick(7.5, Spb);
        Assert.False(j.Pogoing);
        j.Press(8.0, Spb);
        Assert.True(j.Pogoing);
        for (double b = 8.0; b < 9.25; b += 0.05) Assert.False(j.Tick(b, Spb));   // beat 9 still open
        Assert.True(j.Pogoing);
        bool stopped = false;
        for (double b = 9.25; b < 11.0; b += 0.05) stopped |= j.Tick(b, Spb);
        Assert.True(stopped);
        Assert.False(j.Pogoing);
        Assert.Equal(0, j.Combo);
    }

    [Fact]
    public void Hitting_every_beat_keeps_the_combo()
    {
        var j = new PogoBeat();
        for (int n = 20; n < 36; n++)
        {
            for (double b = n - 0.5; b < n; b += 0.05) j.Tick(b, Spb);
            Assert.Equal(PogoGrade.Perfect, j.Press(n + 0.02, Spb));
            for (double b = n; b < n + 0.5; b += 0.05) j.Tick(b, Spb);
        }
        Assert.Equal(16, j.Combo);
        Assert.True(j.Pogoing);
    }

    [Fact]
    public void A_fast_song_narrows_the_window_to_a_share_of_the_beat()
    {
        double spb = 60.0 / 200.0;
        Assert.Equal(spb * PogoBeat.MaxBeatShare, PogoBeat.Window(spb), 6);
        Assert.Equal(PogoGrade.Miss, new PogoBeat().Press(5.45, spb));
    }

    [Fact]
    public void A_seek_does_not_count_the_skipped_beats_as_misses()
    {
        var j = new PogoBeat();
        j.Press(3.0, Spb);
        j.Tick(3.1, Spb);
        Assert.False(j.Tick(200.0, Spb));
        Assert.True(j.Pogoing);
    }

    // ---- the rhythm cue (#2501) ----

    private static void Hit(PogoBeat j, int n) => Assert.NotEqual(PogoGrade.Miss, j.Press(n + 0.02, Spb));

    [Fact]
    public void The_cue_waits_for_two_hits()
    {
        var j = new PogoBeat();
        Assert.False(j.Cueing);
        Hit(j, 10);
        Assert.False(j.Cueing);   // one first hit: nothing yet
        Hit(j, 11);
        Assert.True(j.Cueing);
    }

    [Fact]
    public void A_second_hit_within_four_beats_starts_it_a_later_one_does_not()
    {
        var j = new PogoBeat();
        Hit(j, 10);
        Hit(j, 14);   // four beats on
        Assert.True(j.Cueing);
        var late = new PogoBeat();
        Hit(late, 10);
        Hit(late, 15);   // five beats on: another first hit
        Assert.False(late.Cueing);
        Hit(late, 16);
        Assert.True(late.Cueing);
    }

    [Fact]
    public void Off_beat_taps_never_start_the_cue()
    {
        var j = new PogoBeat();
        Assert.Equal(PogoGrade.Miss, j.Press(10.5, Spb));
        Assert.Equal(PogoGrade.Miss, j.Press(11.5, Spb));
        Assert.False(j.Cueing);
    }

    [Fact]
    public void The_cue_lets_go_two_beats_after_the_last_hit()
    {
        var j = new PogoBeat();
        Hit(j, 10);
        Hit(j, 11);
        for (double b = 11.0; b < 13.0; b += 0.05) j.Tick(b, Spb);
        Assert.True(j.Cueing);
        for (double b = 13.0; b < 13.5; b += 0.05) j.Tick(b, Spb);
        Assert.False(j.Cueing);
    }

    [Fact]
    public void Reset_clears_the_cue()
    {
        var j = new PogoBeat();
        Hit(j, 10);
        Hit(j, 11);
        j.Reset();
        Assert.False(j.Cueing);
    }

    // ---- the special move on a new best (#2501) ----

    private static int RunTo(PogoBeat j, int from, int combo)
    {
        int specials = 0;
        for (int i = 0; i < combo; i++)
        {
            Hit(j, from + i);
            if (j.TakeSpecial()) specials++;
        }
        return specials;
    }

    [Fact]
    public void A_first_ever_run_fires_at_eight_and_not_before()
    {
        var j = new PogoBeat();
        Assert.Equal(0, RunTo(j, 100, 7));
        Hit(j, 107);
        Assert.True(j.TakeSpecial());
        Assert.Equal(8, j.Combo);
    }

    [Fact]
    public void It_fires_once_a_run_then_every_sixteen_more()
    {
        var j = new PogoBeat();
        Assert.Equal(1, RunTo(j, 100, 20));          // x8 only
        Assert.Equal(1, RunTo(j, 120, 4));           // x24
        Assert.Equal(0, RunTo(j, 124, 15));          // x25..39
        Assert.Equal(1, RunTo(j, 139, 1));           // x40
    }

    [Fact]
    public void It_waits_to_pass_the_stored_best()
    {
        var j = new PogoBeat { Stored = 20 };
        Assert.Equal(0, RunTo(j, 100, 20));          // level with the best, not past it
        Assert.Equal(1, RunTo(j, 120, 1));           // x21
        Assert.Equal(21, j.Stored);
    }

    [Fact]
    public void A_run_that_ends_can_fire_again_past_the_new_best()
    {
        var j = new PogoBeat();
        RunTo(j, 100, 10);                           // special at x8; best now 10
        Assert.Equal(10, j.Stored);
        Assert.Equal(PogoGrade.Miss, j.Press(120.5, Spb));   // the run ends
        Assert.Equal(0, RunTo(j, 130, 10));          // x10 again: level with the best
        Assert.Equal(1, RunTo(j, 140, 1));           // x11: a new best
    }

    [Fact]
    public void A_stored_best_below_eight_still_waits_for_eight()
    {
        var j = new PogoBeat { Stored = 3 };
        Assert.Equal(0, RunTo(j, 100, 7));
        Assert.Equal(1, RunTo(j, 107, 1));
    }

    [Fact]
    public void The_special_is_never_the_same_twice_in_a_row_and_never_the_break_set_off_the_beat()
    {
        PogoSpecial? last = null;
        var seen = new System.Collections.Generic.HashSet<PogoSpecial>();
        for (uint salt = 0; salt < 400; salt++)
        {
            bool fits = salt % 4 == 0;
            var next = PogoBeat.PickSpecial(last, fits, salt);
            Assert.NotEqual(last, next);
            Assert.True(fits || next != PogoSpecial.Break);
            seen.Add(next);
            last = next;
        }
        Assert.Equal(4, seen.Count);   // all of them come up
    }
}
