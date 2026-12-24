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

    // fixed values: every peer and every build must show these at these moments. A change of the director changes them on purpose
    [Theory]
    [InlineData(6.3f, ScreenEffect.Tiles, 1f, 6.3f, 0.6455f)]
    [InlineData(38.5f, ScreenEffect.Split, 1f, 6.5f, 0.9951f)]
    [InlineData(70.7f, ScreenEffect.ZoomPulse, 1f, 6.7f, 0.8223f)]
    [InlineData(182f, ScreenEffect.Cmyk, 0.5625f, 3f, 0.7661f)]
    [InlineData(231.7f, ScreenEffect.Freeze, 0.2169f, 7.699f, 0.5377f)]
    [InlineData(511.7f, ScreenEffect.OneColour, 0.6374f, 3.704f, 0.5589f)]
    [InlineData(644f, ScreenEffect.Shatter, 1f, 4.006f, 0.7457f)]
    public void TheSameMomentGivesTheSameEffect(float beat, ScreenEffect effect, float strength, float since, float variant)
    {
        // the beats as a walk in steps of 0.7 reaches them
        float b = 0f;
        while (b < beat - 0.35f) b += 0.7f;
        var f = ScreenFx.At(At(b, 5));
        Assert.Equal(effect, f.Effect);
        Assert.Equal(strength, f.Strength, 3);
        Assert.Equal(since, f.Since, 2);
        Assert.Equal(variant, f.Variant, 3);
    }

    [Theory]
    [InlineData(SongFeel.Tender)]
    [InlineData(SongFeel.Dreamy)]
    [InlineData(SongFeel.Melancholic)]
    [InlineData(SongFeel.Calm)]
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
    public void AStrobeFlashedPictureIsLeftClean()
    {
        foreach (var level in new[] { ScreenFxLevel.Gentle, ScreenFxLevel.Full })
            for (float b = 0; b < 1500f; b += 0.5f)
                Assert.Equal(ScreenEffect.None, ScreenFx.At(At(b, 7, level: level) with { Strobe = true }).Effect);
        // a held one too
        for (int i = 1; i < ScreenFx.Count; i++)
            Assert.Equal(ScreenEffect.None, ScreenFx.At(At(100f, 3, pick: ScreenFx.PickOf((ScreenEffect)i)) with { Strobe = true }).Effect);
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

    // a chorus (or a peak) of eight bars beginning on bar 8k, and a drop on its own on a groove's bar line
    private static ScreenFxInput Chorus(float beat, int seed, int startBar) =>
        new(beat, seed, ShowSection.Chorus, SongFeel.Neutral, false, (int)(beat / 4f) - startBar, 0f, float.PositiveInfinity,
            ScreenFxLevel.Full, ScreenFx.PickAuto, false, SectionStartBar: startBar);

    private static ScreenFxInput Drop(float beat, int seed, float dropBeat) =>
        new(beat, seed, ShowSection.Groove, SongFeel.Neutral, false, 0, 0f, beat - dropBeat, ScreenFxLevel.Full, ScreenFx.PickAuto, false);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACentreWallFilmsAboutHalfOfTheBigMoments_OncePerMoment_UntilABarLine(bool drop)
    {
        int taken = 0, all = 0;
        for (int seed = 1; seed <= 50; seed++)
            for (int k = 1; k <= 20; k++)
            {
                int start = k * 8;
                float from = start * 4f;
                var changes = new List<float>();
                bool was = false, ran = false;
                for (float b = from; b < from + 32f; b += 0.0625f)
                {
                    var s = drop ? Drop(b, seed, from) : Chorus(b, seed, start);
                    bool on = ScreenFx.WallOnCamera(s);
                    // the same again from the same numbers, and whatever the player's setting, pick or strobe
                    Assert.Equal(on, ScreenFx.WallOnCamera(s with { Level = ScreenFxLevel.Off, Pick = ScreenFx.PickOff, Strobe = true }));
                    if (on != was) changes.Add(b);
                    was = on;
                    // the automatic effect is there while the wall films
                    if (on && b - from is > 0.5f and < 6f) ran |= ScreenFx.At(s).Effect != ScreenEffect.None;
                }
                all++;
                if (changes.Count == 0) continue;
                taken++;
                Assert.Equal(from, changes[0]);
                Assert.True(changes.Count <= 2, $"{changes.Count} changes (seed {seed}, bar {start})");
                foreach (float b in changes) Assert.Equal(0f, b % 4f, 3);
                Assert.True(ran, $"no effect on the filmed moment (seed {seed}, bar {start})");
            }
        Assert.InRange(taken / (float)all, 0.4f, 0.6f);
    }

    [Fact]
    public void ACentreWallKeepsItsGraphicsOutsideTheBigMoments()
    {
        for (int seed = 1; seed <= 50; seed++)
        {
            // late in a chorus, a groove, between songs, and a gentle song's drop
            Assert.False(ScreenFx.WallOnCamera(Chorus(56f * 4f, seed, 48)));
            Assert.False(ScreenFx.WallOnCamera(Chorus(48f * 4f, seed, 48) with { Section = ShowSection.Groove }));
            Assert.False(ScreenFx.WallOnCamera(Chorus(48f * 4f, seed, 48) with { Section = ShowSection.Blackout }));
            Assert.False(ScreenFx.WallOnCamera(Drop(129f, seed, 128f) with { Feel = SongFeel.Tender }));
        }
    }

    [Fact]
    public void ABigMomentRunsForItsBarsWhateverTheSettingOrPick()
    {
        for (int seed = 1; seed <= 50; seed++)
        {
            foreach (var s in new[] { Chorus(48f * 4f, seed, 48), Drop(129f, seed, 128f) })
            {
                Assert.True(ScreenFx.InBigMoment(s));
                Assert.True(ScreenFx.InBigMoment(s with { Level = ScreenFxLevel.Off, Pick = ScreenFx.PickOff, Strobe = true }));
            }
            Assert.False(ScreenFx.InBigMoment(Chorus(56f * 4f, seed, 48)));
            Assert.False(ScreenFx.InBigMoment(Chorus(48f * 4f, seed, 48) with { Section = ShowSection.Groove }));
        }
    }

    [Fact]
    public void AHeldEffectIsObviousOnACloseFace()
    {
        for (int i = 1; i < ScreenFx.Count; i++)
        {
            var e = (ScreenEffect)i;
            var f = ScreenFx.At(At(100f, 3, pick: ScreenFx.PickOf(e), face: true));
            Assert.Equal(e, f.Effect);
            Assert.True(f.Strength >= 0.85f, $"{e} held at {f.Strength:F2} on a close shot");
        }
    }

    [Fact]
    public void AHeldEffectTakesTheScreensOnlyWhereItIsDrawn()
    {
        int vivid = ScreenFx.PickOf(ScreenEffect.Kaleidoscope), soft = ScreenFx.PickOf(ScreenEffect.Glow);
        Assert.True(ScreenFx.HeldShows(vivid, ScreenFxLevel.Full));
        Assert.True(ScreenFx.HeldShows(soft, ScreenFxLevel.Gentle));
        Assert.False(ScreenFx.HeldShows(vivid, ScreenFxLevel.Gentle));
        Assert.False(ScreenFx.HeldShows(vivid, ScreenFxLevel.Off));
        Assert.False(ScreenFx.HeldShows(ScreenFx.PickAuto, ScreenFxLevel.Full));
        Assert.False(ScreenFx.HeldShows(ScreenFx.PickOff, ScreenFxLevel.Full));
    }
}
