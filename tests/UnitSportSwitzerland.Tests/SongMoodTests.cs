using UnitSport.Audio.Cd;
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
}
