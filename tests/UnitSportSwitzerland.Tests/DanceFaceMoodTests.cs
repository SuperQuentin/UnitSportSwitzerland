using UnitSport.Audio.Cd;
using UnitSport.Avatar.Face;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>The song's feel on a dancing face (src/Avatar/Face/DanceFace.cs, #2501).</summary>
public class DanceFaceMoodTests
{
    private static FaceState With(SongFeel feel, float valence = 0f, float energy = 0.5f, float kick = 0f, float hold = 0f, int phrase = 0,
        float voice = -1f, float aperture = -1f, uint seed = 0u, int section = 1) =>
        DanceFace.Target(new DanceHearing(0, section, 0.7f, kick, 0f, 0f, 1, 2, 0, voice, voice > 0 ? 0.5f : 0f, 0f, aperture, 0f,
            new SongMood(valence, energy, feel), hold, phrase), seed);

    [Fact]
    public void A_calm_song_shows_a_serene_face_that_still_blinks()
    {
        for (int phrase = 0; phrase < 8; phrase++)
        {
            var f = With(SongFeel.Calm, 0.1f, 0.4f, phrase: phrase, seed: 1u);
            Assert.Equal(FaceEyes.Normal, f.Special);
            Assert.InRange(f.OpenL, 0.45f, 0.75f);
            Assert.True(f.Smile > 0.25f && f.Jaw < 0.1f, $"{f.Smile} {f.Jaw}");
        }
        for (byte energy = 0; energy <= 2; energy++)
            Assert.Equal(UnitSport.Avatar.DancePick.FeelWeight((int)SongFeel.Dreamy, energy), UnitSport.Avatar.DancePick.FeelWeight((int)SongFeel.Calm, energy));
    }

    [Fact]
    public void A_neutral_mood_changes_nothing()
    {
        var plain = DanceFace.Target(new DanceHearing(0, 1, 0.7f, 0.3f, 0f, 0f, 1, 2, 0), 5u);
        Assert.Equal(plain, With(SongFeel.Neutral, kick: 0.3f, seed: 5u));
    }

    [Fact]
    public void Tender_has_soft_eyes_and_a_small_smile_melancholic_sad_brows_and_euphoric_a_wide_grin()
    {
        var tender = With(SongFeel.Tender, 0.4f, 0.3f);
        Assert.True(tender.OpenL < 0.85f && tender.Smile is > 0.1f and < 0.6f);
        var sad = With(SongFeel.Melancholic, -0.6f, 0.3f);
        Assert.True(sad.Smile < 0f && sad.Brow > 0.3f);
        var grin = With(SongFeel.Euphoric, 0.8f, 0.9f, section: 2);
        Assert.True(grin.Smile > 0.9f && grin.Jaw > 0.25f);
        var effort = With(SongFeel.Intense, -0.2f, 0.9f, kick: 1f);
        Assert.True(effort.Squint > 0.5f && effort.Brow < 0f);
    }

    [Fact]
    public void A_sad_face_closes_its_eyes_on_a_long_note()
    {
        var open = With(SongFeel.Melancholic, -0.6f, 0.3f, hold: 0f);
        var held = With(SongFeel.Melancholic, -0.6f, 0.3f, hold: 0.6f);
        Assert.True(held.OpenL < 0.3f && open.OpenL > held.OpenL + 0.3f);
    }

    [Fact]
    public void The_expression_varies_per_phrase_and_per_dancer()
    {
        var looks = new HashSet<(float, FaceEyes, float)>();
        for (int phrase = 0; phrase < 12; phrase++)
        {
            var f = With(SongFeel.Dreamy, 0f, 0.3f, phrase: phrase, seed: 2u);
            looks.Add((f.GazeX, f.Special, f.OpenL));
        }
        Assert.True(looks.Count >= 3, $"{looks.Count} looks in 12 phrases");
        var others = new HashSet<(float, FaceEyes, float)>();
        for (uint seed = 0; seed < 12; seed++)
        {
            var f = With(SongFeel.Dreamy, 0f, 0.3f, phrase: 3, seed: seed);
            others.Add((f.GazeX, f.Special, f.OpenL));
        }
        Assert.True(others.Count >= 3);
    }

    [Fact]
    public void The_mood_never_covers_the_singing_mouth()
    {
        // the same voice, with and without a mood: the lips are the voice's
        foreach (var feel in System.Enum.GetValues<SongFeel>())
        {
            var plain = With(SongFeel.Neutral, voice: 0.9f, aperture: 0.7f, seed: 0u);
            var mood = With(feel, 0.5f, 0.9f, kick: 1f, voice: 0.9f, aperture: 0.7f, seed: 0u);
            Assert.Equal(plain.Jaw, mood.Jaw, 1e-5f);
            Assert.Equal(plain.Wide, mood.Wide, 1e-5f);
            Assert.Equal(FaceMouth.Auto, mood.MouthKind);
        }
    }
}
