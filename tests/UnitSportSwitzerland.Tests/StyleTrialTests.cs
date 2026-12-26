using System.Text.Json;
using UnitSport.Styles;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>Realistic+ on trial (#2940): every way a trial can end, start by start.</summary>
public class StyleTrialTests
{
    private const VisualStyle Plus = VisualStyle.RealisticHigh, Cartoon = VisualStyle.Cartoon;

    private static StyleTrial At(TrialStage stage) => new(Cartoon, stage);

    private static TrialStep Start(TrialStage? stage, bool restarted, bool forwardPlus, VisualStyle saved = Plus) =>
        StyleTrial.AtStart(stage is { } s ? At(s) : null, saved, restarted, forwardPlus);

    [Theory]
    // kept: picked, restarted, asked; then its first world
    [InlineData(TrialStage.Picked, false, false, TrialStep.Restart)]
    [InlineData(TrialStage.Restarting, true, true, TrialStep.Ask)]
    [InlineData(TrialStage.Kept, false, false, TrialStep.Nothing)]
    [InlineData(TrialStage.Kept, true, true, TrialStep.Nothing)]
    // the new game never got as far as its own code, or died before an answer, or in its first world
    [InlineData(TrialStage.Restarting, false, false, TrialStep.Revert)]
    [InlineData(TrialStage.Asking, false, false, TrialStep.Revert)]
    [InlineData(TrialStage.Asking, true, true, TrialStep.Revert)]
    [InlineData(TrialStage.FirstWorld, false, false, TrialStep.Revert)]
    // no Forward+ on this computer
    [InlineData(TrialStage.Restarting, true, false, TrialStep.NoForwardPlus)]
    // started on Forward+ by hand after picking it
    [InlineData(TrialStage.Picked, false, true, TrialStep.Ask)]
    public void AStartDoes(TrialStage stage, bool restarted, bool forwardPlus, TrialStep step) =>
        Assert.Equal(step, Start(stage, restarted, forwardPlus));

    [Fact]
    public void ATrustedRealisticPlusStartsAsBefore()
    {
        Assert.Equal(TrialStep.Nothing, Start(null, false, false));
        Assert.Equal(TrialStep.Nothing, Start(null, true, true));
        Assert.Equal(TrialStep.NoForwardPlus, Start(null, true, false));
    }

    [Fact]
    public void AfterTheCountdownTheFormerStyleSaysSoOnce()
    {
        Assert.Equal(TrialStep.TellGoneBack, Start(TrialStage.GoneBack, false, false, Cartoon));
        Assert.Equal(TrialStep.Nothing, Start(null, false, false, Cartoon));
    }

    [Theory]
    [InlineData(TrialStage.Picked)]
    [InlineData(TrialStage.Asking)]
    public void AnotherSavedStyleHasNoTrial(TrialStage stage) => Assert.Equal(TrialStep.Nothing, Start(stage, false, false, Cartoon));

    [Fact]
    public void PickingItRemembersTheStyleItCameFrom()
    {
        var trial = StyleTrial.AfterChoice(null, VisualStyle.Ps1, Plus, here: false);
        Assert.Equal(new StyleTrial(VisualStyle.Ps1, TrialStage.Picked), trial);
        Assert.Same(trial, StyleTrial.AfterChoice(trial, Plus, Plus, here: false));
        Assert.Null(StyleTrial.AfterChoice(trial, Plus, Cartoon, here: false));
        Assert.Null(StyleTrial.AfterChoice(null, Cartoon, Plus, here: true));   // already running on Forward+
    }

    [Fact]
    public void ItIsSavedByNameAndReadBack()
    {
        string json = JsonSerializer.Serialize(At(TrialStage.Asking));
        Assert.Contains("\"Cartoon\"", json);
        Assert.Contains("\"Asking\"", json);
        // GameSettings reads its file without regard to case
        Assert.Equal(At(TrialStage.Asking), JsonSerializer.Deserialize<StyleTrial>("{\"from\":\"Cartoon\",\"stage\":\"Asking\"}", new JsonSerializerOptions { PropertyNameCaseInsensitive = true }));
    }
}
