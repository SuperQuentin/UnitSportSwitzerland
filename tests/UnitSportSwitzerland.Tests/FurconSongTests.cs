using UnitSport.Occasions.Festivals.Fasnacht;
using UnitSport.Occasions.Festivals.Furcon;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>Asking the convention's DJ for a song (#2342, playtest note 5): the audition's paws, its grade, what no hand plays, who may ask when.</summary>
public class FurconSongTests
{
    private static readonly SongRules.Ask Fine = new(Party: true, Contest: false, Show: false, Near: true, Known: true, OnOrWaiting: false, Playing: false,
        MineWaits: false, Waiting: 0, Wait: 0, Bot: false, BotTurn: false);

    private static double[] Played(SongAudition s, double off, int seed = 5)
    {
        var rng = new Random(seed);
        return [.. s.Due.Select(t => t + (rng.NextDouble() * 2 - 1) * off)];
    }

    [Theory]
    [InlineData(45)] [InlineData(70)] [InlineData(90)] [InlineData(132.5)] [InlineData(150)] [InlineData(175)] [InlineData(220)]
    public void An_audition_lasts_about_ten_seconds_on_the_beat_of_its_song(double bpm)
    {
        for (int seed = 1; seed < 40; seed++)
        {
            var s = new SongAudition(seed, bpm);
            Assert.InRange(s.Seconds, 8, 14);
            Assert.InRange(s.Step, 0.4, 1.0);
            Assert.InRange(s.Due.Length, 6, 20);
            double beat = 60 / bpm;
            foreach (double d in s.Due)
            {
                double half = d / (beat / 2);
                Assert.Equal(Math.Round(half), half, 6);   // on the song's beat, or its half beat
            }
            Assert.Equal(s.Due, new SongAudition(seed, bpm).Due);
        }
        Assert.Contains(Enumerable.Range(1, 40), n => !new SongAudition(n, bpm).Due.SequenceEqual(new SongAudition(1, bpm).Due));
    }

    [Fact]
    public void Playing_on_the_beat_is_a_yes_and_mashing_or_off_it_a_no()
    {
        for (int seed = 1; seed < 60; seed++)
        {
            var s = new SongAudition(seed, 120);
            double end = s.Seconds + 0.3;
            Assert.Equal(SongVerdict.Yes, SongRules.Judge(s, Played(s, 0.05), end).Verdict);
            Assert.Equal(SongVerdict.No, SongRules.Judge(s, [.. Played(s, 0.03).Select(t => t + s.Step / 2)], end).Verdict);
            Assert.Equal(SongVerdict.No, SongRules.Judge(s, [.. Played(s, 0.03).Take(s.Due.Length / 3)], end).Verdict);
            var mash = Enumerable.Range(0, (int)(s.Seconds / 0.3)).Select(i => i * 0.3).ToArray();
            Assert.Equal(SongVerdict.No, SongRules.Judge(s, mash, end).Verdict);
        }
    }

    [Fact]
    public void What_no_hand_played_is_not_graded()
    {
        var s = new SongAudition(3, 120);
        double end = s.Seconds + 0.3;
        var good = Played(s, 0.05);
        Assert.Equal(SongVerdict.Implausible, SongRules.Judge(s, good, 1).Verdict);                       // before the song was through
        Assert.Equal(SongVerdict.Implausible, SongRules.Judge(s, good, s.Seconds + 60).Verdict);          // long after
        Assert.Equal(SongVerdict.Implausible, SongRules.Judge(s, s.Due, end).Verdict);                    // to the millisecond
        Assert.Equal(SongVerdict.Implausible, SongRules.Judge(s, [.. s.Due.Select(t => t + 0.04)], end).Verdict);
        Assert.Equal(SongVerdict.Implausible, SongRules.Judge(s, [.. good.Reverse()], end).Verdict);
        Assert.Equal(SongVerdict.Implausible, SongRules.Judge(s, [.. good, double.NaN], end).Verdict);
        Assert.Equal(SongVerdict.Implausible, SongRules.Judge(s, [.. good, s.Seconds + 5], end).Verdict);
        Assert.Equal(SongVerdict.Implausible, SongRules.Judge(s, [.. Enumerable.Range(0, 200).Select(i => i * 0.06)], end).Verdict);
        Assert.Equal(SongVerdict.Left, SongRules.Judge(s, [], 2).Verdict);
    }

    /// <summary>The headphones take a second to change heads and the first count comes after it: the taps are still from the first count, the answer that much later.</summary>
    [Theory]
    [InlineData(45)] [InlineData(120)] [InlineData(220)]
    public void The_handover_costs_no_time_and_opens_no_door(double bpm)
    {
        var s = new SongAudition(3, bpm);
        var good = Played(s, 0.05);
        Assert.Equal(SongVerdict.Yes, SongRules.Judge(s, good, s.Seconds + SongRules.Handover + 0.3).Verdict);
        Assert.Equal(SongVerdict.Yes, SongRules.Judge(s, good, s.Seconds + SongRules.Handover + 5).Verdict);         // a slow line
        Assert.Equal(SongVerdict.Implausible, SongRules.Judge(s, good, s.Seconds - 0.6).Verdict);
        Assert.Equal(SongVerdict.Implausible, SongRules.Judge(s, good, s.Seconds + SongRules.Late + 0.1).Verdict);
    }

    [Fact]
    public void The_wire_keeps_a_good_play_good()
    {
        var s = new SongAudition(9, 132.5);
        Assert.Equal(SongVerdict.Yes, SongRules.Judge(s, GuggenWire.Decode(GuggenWire.Encode(Played(s, 0.05)))!, s.Seconds + 0.2).Verdict);
    }

    [Fact]
    public void The_dj_says_when_not()
    {
        Assert.Null(SongRules.Refusal(Fine));
        Assert.Contains("contest", SongRules.Refusal(Fine with { Contest = true }));
        Assert.Contains("puppets", SongRules.Refusal(Fine with { Show = true }));
        Assert.Contains("parties", SongRules.Refusal(Fine with { Party = false }));
        Assert.Contains("music is off", SongRules.Refusal(Fine with { MusicOff = true }));
        Assert.Contains("booth", SongRules.Refusal(Fine with { Near = false }));
        Assert.Contains("don't have", SongRules.Refusal(Fine with { Known = false }));
        Assert.NotNull(SongRules.Refusal(Fine with { OnOrWaiting = true }));
        Assert.NotNull(SongRules.Refusal(Fine with { Playing = true }));
        Assert.Contains("headphones", SongRules.Refusal(Fine with { Lent = true }));
        Assert.NotNull(SongRules.Refusal(Fine with { MineWaits = true }));
        Assert.Contains("12 s", SongRules.Refusal(Fine with { Wait = 11.2 }));
        Assert.Contains("full", SongRules.Refusal(Fine with { Waiting = SongRules.MaxWaiting }));
        Assert.Contains("Visitors first", SongRules.Refusal(Fine with { Bot = true }));
        Assert.Null(SongRules.Refusal(Fine with { Bot = true, BotTurn = true }));
        Assert.True(SongRules.MaxWaiting < StageMusic.MaxQueued);
    }

    [Fact]
    public void Bots_play_like_people_and_ask_rarely()
    {
        int yes = 0;
        for (int n = 1; n <= 200; n++)
        {
            var s = new SongAudition(n, 124);
            var v = SongRules.Judge(s, SongRules.BotTaps(s, new Random(n)), s.Seconds + 1).Verdict;
            Assert.NotEqual(SongVerdict.Implausible, v);
            if (v == SongVerdict.Yes) yes++;
        }
        Assert.InRange(yes, 100, 199);
        var party = FurconProgramme.Items.Where(i => i.Activity == FurconActivity.Party).Take(1).ToArray();
        int asks = 0, all = 0;
        for (int n = 1; n <= 30; n++)
            for (int round = 1; round <= 40; round++, all++)
                if (FurconBotRules.ErrandFor(new ErrandContext(party, false, 22, n, round, true, 0, new HashSet<string>(), [], 0)).Kind == BotErrandKind.Song) asks++;
        Assert.InRange((double)asks / all, 0.005, 0.05);
        // an admin has the music off (the events page): none goes to ask
        for (int n = 1; n <= 30; n++)
            for (int round = 1; round <= 40; round++)
                Assert.NotEqual(BotErrandKind.Song, FurconBotRules.ErrandFor(new ErrandContext(party, false, 22, n, round, true, 0, new HashSet<string>(), [], 0, MusicOff: true)).Kind);
    }

    [Theory]
    [InlineData(180, 132.5, 0.1, 0)] [InlineData(55, 90, 0.4, 2)] [InlineData(49, 60, 1.2, 3)]
    public void The_song_is_heard_from_the_first_beat_of_a_bar(double duration, double bpm, double first, int down)
    {
        var s = new SongAudition(1, bpm);
        double from = SongAudition.From(duration, bpm, first, down, s.Seconds), beat = 60 / bpm;
        Assert.InRange(from, 0, duration - s.Seconds);
        double bars = (from - first) / beat - down;
        Assert.Equal(0, Math.IEEERemainder(bars, 4), 6);
    }
}
