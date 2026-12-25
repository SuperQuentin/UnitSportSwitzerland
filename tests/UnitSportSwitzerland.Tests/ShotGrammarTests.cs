using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Audio.Cd;
using UnitSport.Concert;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The techniques of the concert's cuts (#2597): only what a camera can do, the same on every peer, never twice running.</summary>
public class ShotGrammarTests
{
    private static readonly RigTraits[] Rigs =
    {
        new(RigKind.Fixed, false, false, false, false, false),   // the long lens
        new(RigKind.Rail, false, false, false, true, false),     // the pit dolly
        new(RigKind.Rail, true, true, true, false, false),       // the side track
        new(RigKind.Wire, true, true, true, false, true),
        new(RigKind.Jib, true, true, true, true, false),
        new(RigKind.Steadicam, true, true, false, true, false),
        new(RigKind.Fixed, false, false, true, false, true),     // a wide far stand
        new(RigKind.Drone, true, true, true, false, true),
        new(RigKind.Head, false, false, false, false, false),
    };

    private static readonly ShowSection[] Sections = Enum.GetValues<ShowSection>();
    private static readonly SongFeel[] Feels = Enum.GetValues<SongFeel>();
    // up to the two-shot of a guest: a kind added later would move the samples of the pinned picks
    private static readonly ShotKind[] Kinds = Enum.GetValues<ShotKind>().Where(k => k <= ShotKind.TwoShot).ToArray();

    private static IEnumerable<(Technique T, RigTraits Rig, ShotKind Shot, ShowSection Section, SongFeel Feel, int Cut, uint Seed)> Picks(int cuts = 400, IEnumerable<SongFeel>? feels = null)
    {
        var rng = new Random(5);
        foreach (var section in Sections)
            foreach (var feel in feels ?? Feels)
                for (uint seed = 1; seed <= 3; seed++)
                    for (int cut = 0; cut < cuts; cut++)
                    {
                        var rig = Rigs[rng.Next(Rigs.Length)];
                        var shot = Kinds[rng.Next(Kinds.Length)];
                        yield return (ShotGrammar.Pick(cut, seed, section, feel, shot, rig, 8f), rig, shot, section, feel, cut, seed);
                    }
    }

    [Fact]
    public void ACameraNeverGetsWhatItCannotDo()
    {
        foreach (var p in Picks())
        {
            if (p.Rig.Kind == RigKind.Head) { Assert.True(p.T is Technique.FirstPerson or Technique.Handheld); continue; }
            Assert.True(ShotGrammar.Can(p.T, p.Rig), $"{p.T} on {p.Rig}");
            Assert.True(ShotGrammar.Suits(p.T, p.Shot) || p.T is Technique.LockedOn or Technique.Pan, $"{p.T} on a {p.Shot}");
        }
        Assert.False(ShotGrammar.Can(Technique.Truck, Rigs[0]));       // a tripod never trucks
        Assert.False(ShotGrammar.Can(Technique.Push, Rigs[0]));
        Assert.False(ShotGrammar.Can(Technique.Orbit, Rigs[2]));       // a dolly never leaves its rails
        Assert.False(ShotGrammar.Can(Technique.Pedestal, Rigs[2]));
        Assert.False(ShotGrammar.Can(Technique.Roll, Rigs[1]));        // only a head that can roll rolls
        Assert.False(ShotGrammar.Can(Technique.Dutch, Rigs[0]));
        Assert.False(ShotGrammar.Can(Technique.Aerial, Rigs[4]));
    }

    [Fact]
    public void NeverTheSameTwiceRunning()
    {
        var rng = new Random(9);
        foreach (var section in Sections)
            foreach (var feel in Feels)
            {
                Technique last = default;
                for (int cut = 0; cut < 600; cut++)
                {
                    var rig = Rigs[rng.Next(Rigs.Length - 1)];
                    var t = ShotGrammar.Pick(cut, 7, section, feel, Kinds[rng.Next(Kinds.Length)], rig, rng.Next(2) == 0 ? 2f : 16f);
                    if (cut > 0) Assert.NotEqual(last, t);
                    last = t;
                }
            }
    }

    [Fact]
    public void TheSameOnEveryPeer()
    {
        // fixed picks, one in 1499 of them, over the first seven moods (a mood added later moves the samples, not the picks):
        // every peer and every build must take these
        Assert.Equal(new[]
        {
            Technique.Tilt, Technique.Handheld, Technique.Pedestal, Technique.Pull,
            Technique.ZoomIn, Technique.Pan, Technique.CentralFraming, Technique.ZoomOut,
        }, Picks(100, Feels.Where(f => f <= SongFeel.Dreamy)).Select(p => p.T).Where((_, i) => i % 1499 == 750).ToArray());
    }

    [Fact]
    public void WildOnesAreRareAndOnlyWhenTheSongIsWild()
    {
        foreach (var p in Picks())
            if (ShotGrammar.IsWild(p.T))
            {
                Assert.True(p.Section is ShowSection.Peak or ShowSection.Chorus, $"{p.T} in {p.Section}");
                Assert.False(p.Feel is SongFeel.Tender or SongFeel.Dreamy or SongFeel.Melancholic or SongFeel.Calm, $"{p.T} in a {p.Feel} song");
                if (p.Section == ShowSection.Chorus) Assert.True(p.Feel is SongFeel.Euphoric or SongFeel.Intense);
            }
        int wild = 0;
        for (int cut = 0; cut < 800; cut++)
            if (ShotGrammar.IsWild(ShotGrammar.Pick(cut, 3, ShowSection.Peak, SongFeel.Intense, ShotKind.Bust, Rigs[5], 8f))) wild++;
        Assert.InRange(wild, 1, 800 / ShotGrammar.WildEvery);
    }

    [Fact]
    public void EveryTechniqueIsUsedSomewhere()
    {
        var seen = Picks(1500).Select(p => p.T).ToHashSet();
        Assert.Empty(Enum.GetValues<Technique>().Except(seen));
    }

    [Fact]
    public void AFaceFromTheFrontStaysFromTheFront()
    {
        foreach (var t in ShotGrammar.Techniques().Where(t => !ShotGrammar.Exempt(t)))
            foreach (var shot in new[] { ShotKind.Face, ShotKind.Bust })
                for (float p = 0; p <= 1f; p += 0.05f)
                {
                    var m = ShotGrammar.At(t, p, 1f, shot, 12.3);
                    Assert.True(MathF.Abs(m.Arc) <= 0.25f, $"{t}: {m.Arc}");
                    Assert.True(MathF.Abs(m.AimX) <= 0.2f && MathF.Abs(m.AimY) <= 0.2f, $"{t}: {m.AimX}, {m.AimY}");
                }
    }

    /// <summary>A close shot of the singer never loses the top of their head for more than half a second, whatever it is filmed with.</summary>
    [Theory]
    [InlineData(ShotKind.Face, 0.55f, 0.18f, 0.27f)]
    [InlineData(ShotKind.Bust, 1.25f, 0.15f, 0.1f)]
    public void A_close_shot_keeps_the_head_in_the_frame(ShotKind shot, float view, float closes, float aim)
    {
        // over the chest, m: the top of the head; the view and aim are ConcertCameras.Subject's
        const float crown = 0.43f, seconds = 8f;
        foreach (var t in ShotGrammar.Techniques().Where(t => ShotGrammar.Suits(t, shot)))
        {
            float cropped = 0f;
            for (int k = 0; k < 800; k++)
            {
                float p = (k + 0.5f) / 800f;
                var m = ShotGrammar.At(t, p, 1f, shot, p * seconds);
                float high = view * (1f - closes * p) * m.View;
                if (aim + m.AimY * high + high / 2f < crown) cropped += seconds / 800f;
            }
            Assert.True(cropped <= 0.5f, $"{t} on a {shot}: the head cropped for {cropped:F1} s");
        }
    }

    [Fact]
    public void Hands_are_filmed_from_the_front() => Assert.False(ShotGrammar.Exempt(Technique.Gesture));

    [Fact]
    public void Behind_or_side_on_is_never_how_a_face_or_a_bust_is_filmed()
    {
        foreach (var t in new[] { Technique.OverShoulder, Technique.Silhouette, Technique.Profile })
        {
            Assert.False(ShotGrammar.Suits(t, ShotKind.Face), $"{t} on a face");
            Assert.False(ShotGrammar.Suits(t, ShotKind.Bust), $"{t} on a bust");
        }
    }
}
