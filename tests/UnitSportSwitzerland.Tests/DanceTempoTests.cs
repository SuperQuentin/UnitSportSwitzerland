using UnitSport.Avatar;
using UnitSport.Concert;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>Dance moves stay inside their authored tempo (src/Avatar/DanceTempo.cs, linked in, #2501).</summary>
public class DanceTempoTests
{
    [Fact]
    public void Every_move_runs_inside_its_range_at_every_tempo_it_can_fit_from_60_to_200()
    {
        foreach (string name in DanceTempo.Names)
        {
            var r = DanceTempo.Of(name);
            for (int bpm = 60; bpm <= 200; bpm++)
            {
                float scale = DanceTempo.Scale(bpm, r);
                Assert.Contains(scale, new[] { 0.5f, 1f, 2f });
                if (DanceTempo.Fits(bpm, r))
                    Assert.True(r.Has(bpm * scale), $"{name} at {bpm} bpm x{scale} = {bpm * scale}, range {r.Min}-{r.Max}");
                if (r.Has(bpm)) Assert.Equal(1f, scale);   // inside the range it is never touched
            }
        }
    }

    [Fact]
    public void A_tempo_between_the_gaps_picks_the_nearest_scale_not_a_wild_one()
    {
        // Sway 60-100 at 110 bpm fits nowhere (110, 220, 55): the nearest (55, 5 bpm short), never the double
        var sway = DanceTempo.Of("Sway");
        Assert.False(DanceTempo.Fits(110f, sway));
        Assert.Equal(0.5f, DanceTempo.Scale(110f, sway));
    }

    [Fact]
    public void A_song_at_any_tempo_has_a_move_for_it()
    {
        // the whole table: at least one move fits at every tempo 60..200 (a style's own table is checked by --emotecheck)
        for (int bpm = 60; bpm <= 200; bpm++)
        {
            int fit = 0;
            foreach (string name in DanceTempo.Names) if (DanceTempo.Fits(bpm, DanceTempo.Of(name))) fit++;
            Assert.True(fit >= DanceTempo.MinAtOne, $"{bpm} bpm: {fit} moves fit");
        }
    }

    [Fact]
    public void A_moves_clock_never_jumps_across_beats_bars_and_slots_at_any_scale()
    {
        foreach (float scale in new[] { 0.5f, 1f, 2f })
        {
            double bpm = 120, prevE = double.NaN;
            for (int i = 0; i < 4000; i++)
            {
                double beats = i * 0.01 * bpm / 60.0;   // 10 ms steps over 33 s: many bars and slots
                DanceClock.At(beats, scale, out float phase, out float barPhase, out int bar);
                double e = bar * 4.0 + barPhase * 4.0;   // the move's own beat count
                Assert.InRange(phase, 0f, 1f);
                Assert.InRange(barPhase, 0f, 1f);
                Assert.Equal(beats * scale, e, 1e-3);
                Assert.Equal(e - System.Math.Floor(e), phase, 1e-3);
                if (!double.IsNaN(prevE)) Assert.InRange(e - prevE, 0.0, 0.1 * scale + 1e-3);
                prevE = e;
            }
        }
    }

    [Fact]
    public void At_the_songs_own_clock_it_is_the_old_bar_clock_and_half_time_alternates_the_bars_parity()
    {
        for (double grid = 0; grid < 40; grid += 0.173)
        {
            DanceClock.At(grid, 1f, out float phase, out float barPhase, out int bar);
            int oldBar = (int)System.Math.Floor(grid / 4.0);
            Assert.Equal(oldBar, bar);
            Assert.Equal((float)(grid / 4.0 - oldBar), barPhase, 1e-4f);
            Assert.Equal((float)(grid - System.Math.Floor(grid)), phase, 1e-4f);
        }
        // x0.5: the move's bar changes every two song bars, so its two bars span four
        DanceClock.At(0.0, 0.5f, out _, out _, out int a);
        DanceClock.At(7.99, 0.5f, out _, out _, out int b);
        DanceClock.At(8.01, 0.5f, out _, out _, out int c);
        Assert.Equal(0, a); Assert.Equal(0, b); Assert.Equal(1, c);
    }

    [Fact]
    public void A_hard_drops_doubled_grid_walks_the_kicks()
    {
        // grid 80, kicks at 160: x2 on the grid, so the move steps on every kick
        DanceClock.At(10.25, 2f, out float phase, out _, out _);
        Assert.Equal(0.5f, phase, 1e-4f);
    }

    [Fact]
    public void The_heard_delay_eases_instead_of_jumping()
    {
        double d = 0.1;
        for (int i = 0; i < 100; i++)
        {
            double next = HeardClockStep(d, 0.4, 1 / 60.0);
            Assert.True(System.Math.Abs(next - d) <= HeardClock.MaxSlew / 60.0 + 1e-9);
            d = next;
        }
        Assert.True(d > 0.1 && d < 0.4);
        for (int i = 0; i < 600; i++) d = HeardClockStep(d, 0.4, 1 / 60.0);
        Assert.Equal(0.4, d, 1e-9);
    }

    private static double HeardClockStep(double d, double target, double dt) => HeardClock.Ease(d, target, dt);

    [Fact]
    public void A_dancer_is_on_the_beat_the_pogo_judge_hears_at_the_same_delay()
    {
        // 120 bpm, a listener 100 m from the hang: the PA is 0.29 s late
        const double bpm = 120, delay = 100 / 343.0;
        double spb = 60 / bpm;
        for (double now = 10; now < 12; now += 0.0137)
        {
            double heard = HeardClock.Time(now, delay);
            double judgeBeats = heard / spb;   // PogoQte.Heard: the song's beat count at the delayed clock
            DanceClock.At(judgeBeats, 1f, out float phase, out _, out _);
            Assert.Equal((float)(judgeBeats - System.Math.Floor(judgeBeats)), phase, 1e-4f);
        }
        // the dancer lands on the beat the judge calls Perfect; the undelayed clock would be half a beat out
        var judge = new PogoBeat();
        double beatAt = System.Math.Ceiling((10.0 - delay) / spb) * spb + delay;   // when the PA's beat reaches the ears
        Assert.Equal(PogoGrade.Perfect, judge.Press(HeardClock.Time(beatAt, delay) / spb, spb));
        Assert.NotEqual(PogoGrade.Perfect, new PogoBeat().Press(beatAt / spb, spb));
    }
}
