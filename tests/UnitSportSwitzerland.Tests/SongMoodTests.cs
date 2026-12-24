using System;
using UnitSport.Audio.Cd;
using UnitSport.Audio.Cd.Lyrics;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>The musical mood of a song's section (src/Audio/Cd/SongMood.cs, linked in, #2501).</summary>
public class SongMoodTests
{
    // sung pitch classes, C first, weighted like a tune: the tonic, the fifth and the third carry it
    private static float[] Tune(int tonic, bool major)
    {
        var h = new float[12];
        int[] scale = major ? new[] { 0, 2, 4, 5, 7, 9, 11 } : new[] { 0, 2, 3, 5, 7, 8, 10 };
        float[] weight = { 6f, 2f, 4f, 3f, 5f, 2f, 1.5f };
        for (int i = 0; i < 7; i++) h[(tonic + scale[i]) % 12] = weight[i];
        return h;
    }

    private static MoodFeatures Section(float bpm = 118, float level = 0.5f, float bright = 0.5f, int kind = 1, float voiced = 20f) =>
        new(level, bright, 0.5f, bpm, kind, voiced, 0f, 0f, 0f, false, false);

    [Fact]
    public void A_major_tune_reads_happy_and_a_minor_one_sad_at_the_same_tempo_and_loudness()
    {
        foreach (int tonic in new[] { 0, 2, 5, 9 })
        {
            var major = SongMoodMath.Of(Section(), Tune(tonic, true));
            var minor = SongMoodMath.Of(Section(), Tune(tonic, false));
            Assert.True(major.Valence > 0.1f, $"tonic {tonic}: major {major}");
            Assert.True(minor.Valence < major.Valence - 0.3f, $"tonic {tonic}: minor {minor}, major {major}");
        }
    }

    [Fact]
    public void A_slow_quiet_minor_song_is_melancholic_a_soft_major_one_tender_and_a_loud_major_one_euphoric()
    {
        var sad = SongMoodMath.Of(Section(bpm: 72, level: 0.45f, bright: 0.35f, kind: 1), Tune(9, false));
        Assert.Equal(SongFeel.Melancholic, sad.Feel);
        var soft = SongMoodMath.Of(Section(bpm: 90, level: 0.2f, bright: 0.5f, kind: 0), Tune(0, true));
        Assert.Equal(SongFeel.Tender, soft.Feel);
        var big = SongMoodMath.Of(Section(bpm: 128, level: 0.9f, bright: 0.65f, kind: 3), Tune(7, true));
        Assert.Equal(SongFeel.Euphoric, big.Feel);
        Assert.True(big.Energy > 0.7f && big.Valence > 0.2f);
    }

    [Fact]
    public void A_loud_dark_part_is_intense_and_a_quiet_ambiguous_one_dreamy()
    {
        var hard = SongMoodMath.Of(Section(bpm: 150, level: 0.95f, bright: 0.3f, kind: 2) with { Bass = 0.9f }, Tune(4, false));
        Assert.Equal(SongFeel.Intense, hard.Feel);
        var dream = SongMoodMath.Of(Section(bpm: 95, level: 0.15f, bright: 0.45f, kind: 0, voiced: 0f), new float[12]);
        Assert.Equal(SongFeel.Dreamy, dream.Feel);
    }

    [Fact]
    public void Without_a_vocal_the_sound_the_tempo_and_the_form_still_give_a_mood()
    {
        var none = new float[12];
        var bright = SongMoodMath.Of(Section(bpm: 128, level: 0.7f, bright: 0.8f, kind: 3, voiced: 0f), none);
        var dull = SongMoodMath.Of(Section(bpm: 70, level: 0.3f, bright: 0.2f, kind: 0, voiced: 0f), none);
        Assert.True(bright.Valence > dull.Valence + 0.5f, $"{bright} {dull}");
        Assert.InRange(bright.Valence, -1f, 1f);
        Assert.InRange(dull.Energy, 0f, 1f);
        // an empty histogram is no key, not a crash
        Assert.Equal(0f, SongMoodMath.Mode(none, out float strength));
        Assert.Equal(0f, strength);
        Assert.Equal(0f, SongMoodMath.Mode(new float[3], out _));
    }

    [Fact]
    public void Moods_ease_from_one_section_to_the_next()
    {
        var a = new SongMood(-0.6f, 0.2f, SongFeel.Melancholic);
        var b = new SongMood(0.8f, 0.9f, SongFeel.Euphoric);
        Assert.Equal(a.Valence, SongMoodMath.Lerp(a, b, 0f).Valence, 1e-5f);
        Assert.Equal(SongFeel.Melancholic, SongMoodMath.Lerp(a, b, 0.2f).Feel);
        Assert.Equal(b.Valence, SongMoodMath.Lerp(a, b, 1f).Valence, 1e-5f);
        Assert.Equal(SongFeel.Euphoric, SongMoodMath.Lerp(a, b, 1f).Feel);
        var mid = SongMoodMath.Lerp(a, b, 0.5f);
        Assert.Equal(0.1f, mid.Valence, 1e-4f);
        Assert.Equal(0.55f, mid.Energy, 1e-4f);
    }

    // ---- the words (#2552): axes joy_sadness, love_anger, excitement_calm, surprise_boredom

    private static SongMood Words(SongMood music, float joy = 0f, float love = 0f, float excite = 0f, float surprise = 0f) =>
        SongMoodMath.WithWords(music, stackalloc[] { joy, love, excite, surprise });

    private static readonly SongMood Middling = new(0.15f, 0.55f, SongFeel.Neutral);

    [Fact]
    public void Silent_words_leave_the_music_exactly_as_it_was_and_surprise_changes_nothing()
    {
        // a feel FeelOf would not give these numbers: it comes back untouched all the same
        var music = new SongMood(0.123456f, 0.71f, SongFeel.Dreamy);
        Assert.Equal(music, Words(music));
        Assert.Equal(music, Words(music, surprise: 1f));
        Assert.Equal(music, Words(music, surprise: -1f));
    }

    [Fact]
    public void Each_pole_leans_the_mood_its_way()
    {
        SongMood joy = Words(Middling, joy: 1f), sad = Words(Middling, joy: -1f), love = Words(Middling, love: 1f);
        SongMood anger = Words(Middling, love: -1f), excited = Words(Middling, excite: 1f), calm = Words(Middling, excite: -1f);
        Assert.True(joy.Valence > 0.7f && love.Valence > 0.7f);
        Assert.True(sad.Valence < -0.5f && anger.Valence < -0.5f);
        Assert.True(anger.Energy > Middling.Energy && excited.Energy > Middling.Energy);
        Assert.True(sad.Energy < Middling.Energy && calm.Energy < Middling.Energy);
        Assert.Equal(SongFeel.Joyful, joy.Feel);
        Assert.Equal(SongFeel.Tender, love.Feel);
        Assert.Equal(SongFeel.Intense, anger.Feel);
        Assert.Equal(SongFeel.Melancholic, sad.Feel);
        Assert.Equal(SongFeel.Calm, calm.Feel);
        Assert.Equal(Middling.Valence, calm.Valence);
        // loud music: love and sadness are not soft then
        var loud = new SongMood(0.15f, 0.8f, SongFeel.Euphoric);
        Assert.NotEqual(SongFeel.Tender, Words(loud, love: 1f).Feel);
        Assert.NotEqual(SongFeel.Melancholic, Words(loud, joy: -1f).Feel);
    }

    [Fact]
    public void Excitement_alone_does_not_turn_a_middling_part_euphoric()
    {
        var m = Words(Middling, excite: 1f);
        Assert.NotEqual(SongFeel.Euphoric, m.Feel);
        Assert.InRange(m.Energy - Middling.Energy, 0.01f, SongMoodMath.WordEnergy);
    }

    [Fact]
    public void Words_stay_in_range_and_music_alone_never_says_calm()
    {
        foreach (float a in new[] { -1f, 1f })
            foreach (float b in new[] { -1f, 1f })
                foreach (var music in new[] { new SongMood(1f, 1f, SongFeel.Euphoric), new SongMood(-1f, 0f, SongFeel.Dreamy) })
                {
                    var m = Words(music, a, b, a);
                    Assert.InRange(m.Valence, -1f, 1f);
                    Assert.InRange(m.Energy, 0f, 1f);
                    Assert.True(Math.Abs(m.Energy - music.Energy) <= SongMoodMath.WordEnergy + 1e-5f);
                }
        for (float v = -1f; v <= 1f; v += 0.05f)
            for (float e = 0f; e <= 1f; e += 0.05f)
                Assert.NotEqual(SongFeel.Calm, SongMoodMath.FeelOf(v, e));
    }

    [Fact]
    public void Section_feels_take_the_words_that_arrive_on_the_same_analysis_and_are_never_saved()
    {
        object analysis = new(), other = new();
        var music = new[] { Middling, Middling };
        float[] starts = { 0f, 20f };
        var words = new LyricTimeline { Events = new[] { new LyricEvent(2f, 18f, 2, false, 255) } };
        string json = words.ToJson();
        var feels = SongMoodMath.SectionFeels(words, analysis, music, starts, 40f);
        Assert.Equal(new[] { SongFeel.Calm, SongFeel.Neutral }, feels);
        Assert.Same(feels, SongMoodMath.SectionFeels(words, analysis, music, starts, 40f));
        Assert.NotSame(feels, SongMoodMath.SectionFeels(words, other, music, starts, 40f));
        Assert.Equal(json, words.ToJson());
        // covering a fifth of its section, the same words name nothing
        var brief = new LyricTimeline { Events = new[] { new LyricEvent(2f, 6f, 2, false, 255) } };
        Assert.Equal(SongFeel.Neutral, SongMoodMath.SectionFeels(brief, analysis, music, starts, 40f)[0]);
    }

    [Fact]
    public void A_word_feel_is_held_at_least_a_slot_however_busy_the_words_are()
    {
        var random = new Random(7);
        var events = new LyricEvent[120];
        for (int i = 0; i < events.Length; i++)
        {
            float t0 = i * 0.9f;
            events[i] = new LyricEvent(t0, t0 + 1.5f + (float)random.NextDouble(), (byte)random.Next(4), random.Next(2) == 0, (byte)random.Next(90, 256));
        }
        Span<float> axes = stackalloc float[4];
        var last = (SongFeel?)null;
        double since = 0, shortest = double.MaxValue;
        int switches = 0;
        for (int i = 0; i < 2000; i++)
        {
            float t = i * 0.05f + 0.025f, t0 = MathF.Floor(t / SongMoodMath.FeelSlot) * SongMoodMath.FeelSlot;
            SongMoodMath.SlotWords(events, t0, t0 + SongMoodMath.FeelSlot, axes);
            var feel = SongMoodMath.WithWords(Middling, axes).Feel;
            if (feel == last) continue;
            if (last != null && switches++ > 0) shortest = Math.Min(shortest, t - since);
            since = t;
            last = feel;
        }
        Assert.True(switches > 5);
        Assert.InRange(shortest, SongMoodMath.FeelSlot - 0.06, double.MaxValue);
    }
}
