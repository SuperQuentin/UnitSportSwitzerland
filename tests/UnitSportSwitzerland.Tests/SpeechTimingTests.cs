using UnitSport.Trailer;
using Xunit;

namespace UnitSport.Tests;

public class SpeechTimingTests
{
    [Fact]
    public void SentencesFollowEachOtherAndTheShotHoldsThemAll()
    {
        var (lines, steps) = SpeechTiming.Lay(["One.", "Two."], text => (1.0, [(0f, 1f)]));
        Assert.Equal(SpeechTiming.Lead, lines[0].T, 3);
        Assert.Equal(SpeechTiming.Lead + 1.0 + SpeechTiming.Gap, lines[1].T, 3);
        double after = steps * SpeechTiming.Step - (lines[1].T + lines[1].Seconds);
        Assert.InRange(after, SpeechTiming.Tail - 1e-9, SpeechTiming.Tail + SpeechTiming.Step);
    }

    [Fact]
    public void AWordIsFoundInItsPhrasesSpan()
    {
        var line = new TimedLine("When it is empty, the grid steps in.", 1.0, 3.0, [(0f, 1f), (1.5f, 3f)]);
        Assert.Equal(1.0, line.At("When"), 3);
        Assert.Equal(2.5, line.At("the grid"), 3);
        Assert.InRange(line.At("grid"), 2.6, 3.5);
    }

    [Fact]
    public void ANumbersCommaIsNoPause()
    {
        Assert.Equal(2, SpeechTiming.Phrases("For 6,000 kilowatt hours a year, that is around eight.").Count);
        Assert.Equal(2, SpeechTiming.Phrases("The battery takes over: lamp").Count);
    }

    [Fact]
    public void WithoutARecordingLettersShareTheTime()
    {
        var line = new TimedLine("The meter counts.", 0.0, 2.0);
        Assert.InRange(line.At("meter"), 0.3, 0.6);
    }
}
