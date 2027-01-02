using System.Collections.Generic;
using System.Linq;
using UnitSport.Audio.Cd.Motion;
using UnitSport.Avatar.Face;
using Xunit;

namespace UnitSportSwitzerland.Tests;

public class LipLineTests
{
    private const double Frame = 1.0 / 30;

    private static List<LipShape> Frames(string text, double seconds) =>
        Enumerable.Range(0, (int)(seconds / Frame) + 1).Select(i => new LipLine(text, seconds).Sample(i * Frame)).ToList();

    private static bool Shut(LipShape l) => l.Open * (1f - l.Press) < 0.01f;

    /// <summary>Closures inside the line (not its quiet start and end), each at least a frame long.</summary>
    private static int Closures(List<LipShape> f)
    {
        int count = 0;
        for (int i = 2; i < f.Count - 2; i++)
            if (Shut(f[i]) && !Shut(f[i - 1])) count++;
        return count;
    }

    [Theory]
    [InlineData("ama")]
    [InlineData("aba")]
    [InlineData("apa")]
    public void Lips_press_shut_on_m_b_p(string text) =>
        Assert.Contains(Frames(text, 0.6), l => l.Press == 1f && Shut(l));

    [Fact]
    public void The_hosts_line_closes_for_its_m_sounds_and_its_pause() =>
        Assert.Equal(3, Closures(Frames("Hi! I'm Murmel.", 15 / 14.0)));

    [Fact]
    public void Vowels_have_their_shapes()
    {
        Assert.Contains(Frames("zoo", 0.5), l => l.Round > 0.7f);
        Assert.Contains(Frames("see", 0.5), l => l.Wide > 0.9f);
        Assert.Contains(Frames("la", 0.5), l => l.Open > 0.8f);
    }

    [Fact]
    public void Shut_outside_the_line_and_in_a_pause()
    {
        var line = new LipLine("Aha, aha.", 2.0);
        Assert.True(Shut(line.Sample(-0.1)));
        Assert.True(Shut(line.Sample(0)));
        Assert.True(Shut(line.Sample(2.0)));
        Assert.True(Shut(line.Sample(3.0)));
        Assert.Equal(1, Closures(Frames("Aha, aha.", 2.0)));
    }

    [Fact]
    public void Same_twice_and_scaled_to_the_seconds()
    {
        Assert.Equal(Frames("Every week, one thing.", 2.0), Frames("Every week, one thing.", 2.0));
        LipLine once = new("banana", 1.0), slow = new("banana", 3.0);
        Assert.Equal(3f, slow.Seconds);
        Assert.False(Shut(slow.Sample(2.6)));
        Assert.True(Shut(once.Sample(2.6)));
    }

    [Theory]
    [InlineData("Grüezi! Schön, dass du da bist.")]
    [InlineData("Déjà l'été, à bientôt.")]
    [InlineData("È già mezzanotte? 8000 kWh!")]
    public void Other_languages_open_and_close(string text)
    {
        var f = Frames(text, text.Length / 14.0);
        Assert.Contains(f, l => l.Open > 0.5f);
        Assert.True(Closures(f) >= 1);
    }

    [Fact]
    public void Accents_keep_their_base_shape_and_a_said_e_is_not_silent()
    {
        Assert.Contains(Frames("zü", 0.5), l => l.Round > 0.7f);
        Assert.Contains(Frames("té", 0.5), l => l.Wide > 0.6f);
        Assert.DoesNotContain(Frames("kate", 0.6), l => l.Wide > 0.6f);
    }

    [Fact]
    public void Recorded_phrases_keep_to_their_spans()
    {
        var line = new LipLine("Aha, aha.", 3.0, [(0.1f, 0.6f), (2.0f, 2.8f)]);
        Assert.True(line.Anchored);
        Assert.True(Shut(line.Sample(0.05)));
        Assert.False(Shut(line.Sample(0.2)));
        for (double t = 0.6; t <= 2.0; t += Frame) Assert.True(Shut(line.Sample(t)), $"open in the pause at {t:F2} s");
        Assert.False(Shut(line.Sample(2.1)));
        Assert.True(Shut(line.Sample(2.85)));
    }

    [Fact]
    public void Spans_that_do_not_match_the_phrases_leave_the_line_spread_whole()
    {
        var line = new LipLine("Aha, aha.", 2.0, [(0.1f, 0.5f), (0.7f, 1.0f), (1.2f, 1.9f)]);
        Assert.False(line.Anchored);
        var plain = new LipLine("Aha, aha.", 2.0);
        for (double t = 0; t <= 2.0; t += Frame) Assert.Equal(plain.Sample(t), line.Sample(t));
    }

    [Fact]
    public void A_recording_without_a_pause_is_not_shut_at_the_punctuation()
    {
        var line = new LipLine("Aha, aha.", 1.0, [(0f, 1f)]);
        var f = Enumerable.Range(0, 31).Select(i => line.Sample(i * Frame)).ToList();
        Assert.Equal(0, Closures(f));
    }

    [Fact]
    public void A_thousands_comma_is_no_pause() =>
        Assert.True(new LipLine("For 6,000 a year, eight.", 2.0, [(0f, 0.9f), (1.2f, 2f)]).Anchored);

    [Theory]
    [InlineData("")]
    [InlineData("... !")]
    public void Nothing_to_say_is_a_shut_mouth(string text) => Assert.All(Frames(text, 1.0), l => Assert.True(Shut(l)));

    [Fact]
    public void Spoken_lips_keep_the_mood_and_clear_a_drawn_mouth()
    {
        var face = FaceExpressions.Of(FaceExpression.Proud);
        var eyes = (face.Special, face.Brow, face.Smile);
        LipLine.Over(ref face, new LipLine("la", 0.5).Sample(0.3));
        Assert.Equal(eyes, (face.Special, face.Brow, face.Smile));
        Assert.Equal(FaceMouth.Auto, face.MouthKind);
        Assert.True(face.Jaw > 0.8f);
    }
}
