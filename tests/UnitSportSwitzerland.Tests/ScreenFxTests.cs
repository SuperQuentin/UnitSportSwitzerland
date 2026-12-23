using System;
using System.Collections.Generic;
using UnitSport.Audio.Cd;
using UnitSport.Concert;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>Which effect the concert screens show (#2597): mostly clean, on the music's moments, never twice running, nothing that flashes.</summary>
public class ScreenFxTests
{
    private const int SectionBars = 16;
    private static readonly ShowSection[] Form =
        { ShowSection.Groove, ShowSection.Chorus, ShowSection.Groove, ShowSection.Peak, ShowSection.Chorus, ShowSection.Calm };

    // a song: the form above, 16 bars a section, a build into the peak and a drop on its first beat
    private static ScreenFxInput At(float beat, int seed, SongFeel feel = SongFeel.Neutral, ScreenFxLevel level = ScreenFxLevel.Full,
        int pick = ScreenFx.PickAuto, bool face = false)
    {
        int bar = (int)(beat / 4f);
        int s = bar / SectionBars % Form.Length;
        float inForm = beat % (Form.Length * SectionBars * 4f);
        float peak = 3 * SectionBars * 4f;
        float build = inForm >= peak - 32f && inForm < peak ? (inForm - peak + 32f) / 32f : 0f;
        float since = inForm >= peak && inForm < peak + 64f ? inForm - peak : float.PositiveInfinity;
        return new ScreenFxInput(beat, seed, Form[s], feel, false, bar % SectionBars, build, since, level, pick, face);
    }

    private static List<(float Beat, ScreenFxFrame Frame)> Play(int seed, SongFeel feel = SongFeel.Neutral,
        ScreenFxLevel level = ScreenFxLevel.Full, float beats = 3000f, float step = 0.125f, bool face = false)
    {
        var all = new List<(float, ScreenFxFrame)>();
        for (float b = 0; b < beats; b += step) all.Add((b, ScreenFx.At(At(b, seed, feel, level, face: face))));
        return all;
    }

    private static List<ScreenEffect> Runs(List<(float Beat, ScreenFxFrame Frame)> show)
    {
        var runs = new List<ScreenEffect>();
        var last = ScreenEffect.None;
        foreach (var (_, f) in show)
        {
            var e = f.Effect;
            if (e != ScreenEffect.None && e != last) runs.Add(e);
            last = e;
        }
        return runs;
    }

    [Fact]
    public void NoAutomaticTitleWhileAScreenIsFilmed()
    {
        for (float b = 0; b < 6000f; b += 0.5f)
            Assert.NotEqual(ScreenEffect.Title, ScreenFx.At(At(b, 7) with { ScreenInShot = true }).Effect);
        Assert.Equal(ScreenEffect.Title, ScreenFx.At(At(10f, 7, pick: ScreenFx.PickOf(ScreenEffect.Title)) with { ScreenInShot = true }).Effect);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(12345)]
    [InlineData(98765)]
    public void MostBarsAreTheCleanPicture(int seed)
    {
        var show = Play(seed);
        int bars = 0, clean = 0;
        for (int bar = 0; bar < 750; bar++)
        {
            bars++;
            bool any = false;
            for (int i = bar * 32; i < bar * 32 + 32 && i < show.Count; i++) any |= show[i].Frame.Effect != ScreenEffect.None;
            if (!any) clean++;
        }
        Assert.InRange(clean / (float)bars, 0.6f, 0.9f);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(77)]
    [InlineData(4242)]
    public void NeverTheSameEffectTwiceRunning_AndManyOfThem(int seed)
    {
        var runs = Runs(Play(seed));
        // two runs of one effect with no other effect between them, told apart from one run by the clean bars between
        var show = Play(seed);
        var ran = new List<(ScreenEffect Effect, float From)>();
        var last = ScreenEffect.None;
        foreach (var (b, f) in show)
        {
            if (f.Effect != ScreenEffect.None && f.Effect != last) ran.Add((f.Effect, b));
            last = f.Effect;
        }
        for (int i = 1; i < ran.Count; i++)
            Assert.True(ran[i].Effect != ran[i - 1].Effect, $"{ran[i].Effect} again at beat {ran[i].From}, last {ran[i - 1].From}");
        Assert.True(new HashSet<ScreenEffect>(runs).Count >= 30, $"{new HashSet<ScreenEffect>(runs).Count} effects in 12 minutes");
    }

    [Fact]
    public void TheSameMomentGivesTheSameEffect()
    {
        for (float b = 0; b < 800f; b += 0.7f)
            Assert.Equal(ScreenFx.At(At(b, 5)), ScreenFx.At(At(b, 5)));
    }

    [Theory]
    [InlineData(SongFeel.Tender)]
    [InlineData(SongFeel.Dreamy)]
    [InlineData(SongFeel.Melancholic)]
    public void TenderSongsGetOnlyGentleOnes(SongFeel feel)
    {
        var show = Play(3, feel);
        Assert.Contains(show, s => s.Frame.Effect != ScreenEffect.None);
        Assert.All(show, s => Assert.True(s.Frame.Effect == ScreenEffect.None || ScreenFx.IsGentle(s.Frame.Effect), $"{s.Frame.Effect}"));
    }

    [Fact]
    public void TheSettingIsKept()
    {
        Assert.All(Play(3, level: ScreenFxLevel.Off), s => Assert.Equal(ScreenEffect.None, s.Frame.Effect));
        Assert.All(Play(3, level: ScreenFxLevel.Gentle), s => Assert.True(s.Frame.Effect == ScreenEffect.None || ScreenFx.IsGentle(s.Frame.Effect)));
        // the operator's pick holds, but not against this player's Off or Gentle
        var at = At(100f, 3, pick: ScreenFx.PickOf(ScreenEffect.Kaleidoscope));
        Assert.Equal(ScreenEffect.Kaleidoscope, ScreenFx.At(at).Effect);
        Assert.Equal(ScreenEffect.None, ScreenFx.At(at with { Level = ScreenFxLevel.Gentle }).Effect);
        Assert.Equal(ScreenEffect.None, ScreenFx.At(at with { Level = ScreenFxLevel.Off }).Effect);
        Assert.Equal(ScreenEffect.None, ScreenFx.At(at with { Pick = ScreenFx.PickOff }).Effect);
    }

    [Fact]
    public void ACloseFaceStaysAFace()
    {
        Assert.All(Play(9, face: true), s => Assert.True(s.Frame.Effect == ScreenEffect.None || s.Frame.Strength <= ScreenFx.FaceMix(s.Frame.Effect) + 1e-4f));
    }

    // photosensitivity: an effect coming in or leaving is the only jump the director makes. Whatever the tempo, no more than
    // three of them fall in any second (the effects' own picture changes are measured by --screenfxcheck)
    [Theory]
    [InlineData(90f)]
    [InlineData(128f)]
    [InlineData(200f)]
    public void EffectsNeverComeAndGoMoreThanThreeTimesASecond(float bpm)
    {
        foreach (int seed in new[] { 1, 7, 99, 31337 })
        {
            var rises = new Queue<float>();
            var last = ScreenEffect.None;
            bool on = false;
            for (float t = 0; t < 900f; t += 1f / 60f)
            {
                var f = ScreenFx.At(At(t * bpm / 60f, seed));
                bool now = f.Effect != ScreenEffect.None && f.Strength > 0.3f;
                if (now != on || f.Effect != last)
                {
                    rises.Enqueue(t);
                    while (rises.Peek() < t - 1f) rises.Dequeue();
                    Assert.True(rises.Count <= 3, $"{rises.Count} changes in a second at {t:F2} s (seed {seed})");
                }
                on = now;
                last = f.Effect;
            }
        }
    }
}
