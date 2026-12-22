using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Adventure.Story;
using Xunit;
using static UnitSport.Adventure.Story.StoryScene;

namespace UnitSport.Tests;

/// <summary>
/// The story dialogue's rules (#2564; src/Adventure/Story/StoryScene.cs and Babble.cs, linked in): conditions, branches, the
/// ways a client could cheat the server's run (a question skipped, an answer not offered), a choice step as a question, the
/// written scenes whole, and the babble voices (one per person, told apart, the plan of a line, the samples).
/// </summary>
public class StoryDialogueTests
{
    private static SceneRun Run(StoryScene scene, params (string Flag, string Value)[] flags)
    {
        var d = flags.ToDictionary(f => f.Flag, f => f.Value);
        return new SceneRun(scene, f => d.GetValueOrDefault(f));
    }

    private static StoryScene Hello => StoryScenes.Get("hello")!;
    private static StoryScene Desk => StoryScenes.Get("fundbuero")!;

    [Fact]
    public void The_written_scenes_are_whole_and_every_talk_has_one()
    {
        var problems = StoryScenes.Problems(StoryCatalog.Main, StoryTestChain.Make(2_600_000, 1_200_000));
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Theory]
    [InlineData(0, "warm", "warm")]
    [InlineData(1, "short", "short")]
    public void An_answer_sets_its_flag_and_takes_its_branch(int option, string value, string branch)
    {
        var run = Run(Hello);
        Assert.False(run.Asks);
        Assert.True(run.Next());
        Assert.True(run.Asks);
        Assert.False(run.Next());   // a question waits
        Assert.True(run.Pick(option));
        Assert.Equal(value, run.Picked[StoryTestChain.Greet]);
        Assert.Equal(branch, run.Now!.Id);
        Assert.True(run.Next());
        Assert.Equal("work", run.Now!.Id);   // both branches meet: "warm" passes over "short"
        Assert.True(run.Next());
        Assert.True(run.Over);
    }

    [Theory]
    [InlineData("warm", true)]
    [InlineData("short", false)]
    [InlineData(null, false)]
    public void A_line_is_said_only_when_its_condition_holds(string? greet, bool said)
    {
        var run = greet == null ? Run(Desk) : Run(Desk, (StoryTestChain.Greet, greet));
        var lines = new List<string>();
        while (!run.Asks)
        {
            lines.Add(run.Now!.Text);
            Assert.True(run.Next());
        }
        Assert.Equal(said, lines.Any(l => l.Contains("likes the view")));
    }

    [Fact]
    public void A_question_can_be_come_back_to()
    {
        var run = Run(Desk);
        while (run.Next()) { }
        int ask = run.Beat;
        Assert.True(run.Pick(0));
        Assert.True(run.Next());
        Assert.Equal(ask, run.Beat);
        Assert.True(run.Pick(1));
        Assert.True(run.Over);
        Assert.Empty(run.Picked);
    }

    [Fact]
    public void The_servers_run_refuses_what_the_scene_does_not_allow()
    {
        var run = Run(Hello);
        Assert.False(run.Pick(0));   // no question on yet
        Assert.False(run.Finish());   // the question is still open
        Assert.False(run.Reach(4));   // past the question
        Assert.Equal(0, run.Beat);   // and nothing moved
        Assert.True(run.Reach(1));
        Assert.False(run.Pick(-1));
        Assert.False(run.Pick(2));
        Assert.Empty(run.Picked);
        Assert.True(run.Pick(1));
        Assert.False(run.Pick(1));   // once
        Assert.False(run.Reach(2));   // the other branch
        Assert.True(run.Finish());   // the lines left may be skipped
    }

    [Fact]
    public void An_option_not_offered_is_refused_and_a_question_with_none_is_a_line()
    {
        var scene = S("t", Ask("edith", "?", O("a", "f", "a") with { When = [new FlagCond("k", Is: "yes")] }, O("b", "f", "b")), L("edith", "."));
        Assert.False(Run(scene).Pick(0));
        Assert.True(Run(scene, ("k", "yes")).Pick(0));
        var none = Run(S("u", Ask("edith", "?", O("a") with { When = [new FlagCond("k", Is: "yes")] }), L("edith", ".")));
        Assert.False(none.Asks);
        Assert.True(none.Next());
    }

    [Fact]
    public void An_answer_counts_for_the_conditions_after_it_over_the_saved_flags()
    {
        var scene = S("t", Ask("edith", "?", O("a", "f", "new")), L("edith", "old") with { When = [new FlagCond("f", Is: "old")] }, L("edith", "new"));
        var run = Run(scene, ("f", "old"));
        Assert.True(run.Pick(0));
        Assert.Equal("new", run.Now!.Text);
    }

    [Fact]
    public void A_way_back_past_a_question_that_may_not_be_asked_is_a_problem_and_never_hangs()
    {
        FlagCond[] k = [new FlagCond("k", Is: "yes")];
        // the question itself has a condition
        var hidden = S("t", L("edith", "a") with { Id = "a" }, Ask("edith", "?", O("out", to: End)) with { When = k }, L("edith", "b") with { Goto = "a" });
        Assert.Contains("goes round", Assert.Single(hidden.Problems()));
        // it stands, but none of its answers may be offered
        var empty = S("u", L("edith", "a") with { Id = "a" }, Ask("edith", "?", O("out", to: End) with { When = k }), L("edith", "b") with { Goto = "a" });
        Assert.Equal(2, empty.Problems().Count);
        Assert.Contains(empty.Problems(), p => p.Contains("every answer has a condition"));
        foreach (var scene in new[] { hidden, empty })
        {
            var run = Run(scene);
            run.SkipLines();   // comes back
            Assert.False(run.Asks || run.Over);
            Assert.False(run.Finish());
            run = Run(scene, ("k", "yes"));
            run.SkipLines();
            Assert.True(run.Asks);
        }
        // fine: the question is always asked, or the way is only forward
        Assert.Empty(S("v", L("edith", "a") with { Id = "a" }, Ask("edith", "?", O("again"), O("out", to: End)), L("edith", "b") with { Goto = "a" }).Problems());
        Assert.Empty(S("w", L("edith", "a") with { Goto = "b" }, L("edith", "x") with { When = k }, L("edith", "b") with { Id = "b" }).Problems());
    }

    [Fact]
    public void Problems_finds_the_mistakes_a_writer_makes()
    {
        var bad = S("t",
            L("nobody", "x"),
            L("tin", "a prop does not talk"),
            L("edith", ""),
            L("edith", new string('x', MaxLine + 1)),
            Ask("edith", "?", O("1"), O("2"), O("3"), O("4")),
            Ask("edith", "?", O("away", to: "nowhere")),
            L("edith", "round") with { Id = "a" },
            L("edith", "and round") with { Goto = "a" }).Problems();
        Assert.True(bad.Count == 7, string.Join("\n", bad));
    }

    [Fact]
    public void A_choice_step_is_a_question_with_its_labels()
    {
        var step = new ChoiceStep("f", ["keep", "forget"]) { Prompt = "Keep it?", Labels = ["Keep it, of course"], Cast = "corinne" };
        var scene = StoryScenes.Of(step)!;
        Assert.Empty(scene.Problems());
        Assert.Equal("corinne", scene.Beats[0].Speaker);
        Assert.Equal(["Keep it, of course", "Forget"], scene.Beats[0].Options.Select(o => o.Text));
        var run = Run(scene);
        Assert.True(run.Pick(1));
        Assert.Equal("forget", run.Picked["f"]);
        Assert.True(run.Over);
        Assert.Null(StoryScenes.Of(new CutsceneStep("x")));
    }

    // ---- the voices ----------------------------------------------------------------------------------------

    [Fact]
    public void Every_person_has_a_voice_and_no_two_sound_alike()
    {
        foreach (var c in StoryCast.All)
            Assert.True(c.IsProp ? StoryVoices.Of(c.Id) == null : StoryVoices.Of(c.Id) != null, c.Id);
        Assert.NotNull(StoryVoices.Of(You));
        Assert.Null(StoryVoices.Of(""));
        var all = StoryVoices.All;
        Assert.Equal(all.Length, all.Select(v => v.Id).Distinct().Count());
        for (int i = 0; i < all.Length; i++)
            for (int j = i + 1; j < all.Length; j++)
            {
                double semitones = Math.Abs(12 * Math.Log2(all[i].PitchHz / all[j].PitchHz));
                double pace = Math.Abs(all[i].LettersPerSecond / all[j].LettersPerSecond - 1);
                double colour = Math.Abs(all[i].Breath - all[j].Breath) + Math.Abs(all[i].Rough - all[j].Rough);
                Assert.True(semitones / 2 + pace * 3 + colour * 3 > 0.75, $"{all[i].Id} and {all[j].Id}");
            }
    }

    [Fact]
    public void A_line_is_revealed_in_order_with_pauses_and_its_syllables_on_vowels()
    {
        const string text = "So. That's far enough, for tonight?";
        var voice = StoryVoices.Get("sepp")!;
        var line = BabbleLine.Plan(text, voice);
        Assert.Equal(text.Length, line.LetterAt.Length);
        for (int i = 1; i < text.Length; i++) Assert.True(line.LetterAt[i] > line.LetterAt[i - 1]);
        Assert.True(line.LetterAt[3] - line.LetterAt[2] > 0.3, "the full stop holds");
        Assert.True(line.Seconds - line.LetterAt[^1] < 0.05, "the last mark does not");
        Assert.InRange(line.Syllables.Length, 5, 10);
        float last = -1;
        foreach (var y in line.Syllables)
        {
            Assert.Contains(char.ToLowerInvariant(text[y.Letter]), "aeiouy");
            Assert.True(line.LetterAt[y.Letter] - last >= BabbleLine.MinGap || last < 0);
            Assert.InRange(y.Pitch, 0.7f, 1.6f);
            last = line.LetterAt[y.Letter];
        }
        Assert.True(line.Syllables[^1].Pitch > line.Syllables[^3].Pitch, "a question rises");
        Assert.Equal(line.Syllables, BabbleLine.Plan(text, voice).Syllables);   // the same on every peer
        Assert.Empty(BabbleLine.Plan(text, null).Syllables);
        Assert.Equal(0, BabbleLine.Plan("", voice).Seconds);
    }

    [Fact]
    public void Every_syllable_is_sound_not_noise_or_silence()
    {
        foreach (var v in StoryVoices.All)
            for (int i = 0; i < BabbleSynth.Vowels; i++)
                for (int o = 0; o < BabbleSynth.Onsets; o++)
                {
                    var s = BabbleSynth.Syllable(v, (BabbleVowel)i, (BabbleOnset)o, 22050);
                    double rms = Math.Sqrt(s.Average(x => x * (double)x));
                    Assert.All(s, x => Assert.True(float.IsFinite(x) && Math.Abs(x) <= 1f, $"{v.Id} {i} {o}"));
                    Assert.InRange(rms, 0.05, 0.3);
                    Assert.True(Math.Abs(s[^1]) < 0.02, $"{v.Id} {i} {o} ends in a click");
                }
    }
}
