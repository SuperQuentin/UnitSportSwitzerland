using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Adventure;
using UnitSport.Adventure.Errands;
using UnitSport.Adventure.Story;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The prologue's content (#2659): every reference resolves, both branches reach their end, and the promises the script makes hold.</summary>
public class StoryPrologueTests
{
    private const long Now = 1_793_000_000;
    private static StoryChain Chain => StoryCatalog.Main;

    private static QuestEngine Engine()
    {
        var engine = new QuestEngine(Chain);
        foreach (string plan in QuestCatalog.KnownPlans) engine.Plans.Add(plan);
        return engine;
    }

    /// <summary>Plays a mission from its start to done, each step by its own event; the steps it went through.</summary>
    private static List<Step> Play(QuestEngine engine, QuestsProgress p, string id, string tin = "keep")
    {
        Assert.Null(engine.Start(p, id, Now, given: true));
        var played = new List<Step>();
        while (p.Active.TryGetValue(id, out var state))
        {
            var step = engine.Current(id, state)!;
            played.Add(step);
            Assert.True(played.Count < 40, $"{id} goes on for ever");
            int at = state.Step;
            switch (step)
            {
                case ReachStep { At: AreaTarget a }: engine.OnPosition(p, a.E, a.N, Now); break;
                case EscortNpcStep e: engine.OnEvent(p, new Escorted(1, "x" + played.Count, e.Entity, e.At.Id), Now); break;
                case TalkStep t: engine.OnEvent(p, new Talked(1, "x" + played.Count, t.Cast, t.Scene), Now); break;
                case CutsceneStep c: engine.OnEvent(p, new CutsceneDone(1, "x" + played.Count, c.Cutscene), Now); break;
                case ChoiceStep c:
                    Assert.Contains(tin, c.Options);
                    (state.Set ??= new())[c.Flag] = tin;
                    engine.OnEvent(p, new Chose(1, "x" + played.Count, c.Flag, tin), Now);
                    break;
                case RephotoStep r: engine.OnEvent(p, new Rephotographed(1, "x" + played.Count, r.Photo.Id), Now); break;
                default: Assert.Fail($"{id}: no event for {step}"); break;
            }
            Assert.False(p.Active.TryGetValue(id, out var after) && after.Step == at, $"{id}: step {at} ({step}) does not end");
        }
        Assert.True(p.Done.ContainsKey(id), $"{id} was not done");
        return played;
    }

    [Fact]
    public void Everything_it_names_is_there()
    {
        var bad = StoryScenes.Problems(Chain).Concat(StoryCutscenes.Problems(Chain)).Concat(StoryCast.Problems()).ToList();
        Assert.True(bad.Count == 0, string.Join("\n", bad));
        Assert.Equal([StoryCast.P1, StoryCast.P2, StoryCast.P3], Chain.Missions.Select(m => m.Id));
        // nothing written is left out: every talk and cutscene is some step's
        var steps = Chain.Missions.SelectMany(m => m.Steps).ToList();
        foreach (var s in StoryPrologue.Scenes) Assert.Contains(steps, x => x is TalkStep t && t.Scene == s.Id);
        foreach (var c in StoryPrologue.Cutscenes) Assert.Contains(steps, x => x is CutsceneStep t && t.Cutscene == c.Id);
    }

    [Fact]
    public void Whoever_a_step_needs_is_there_on_it()
    {
        foreach (var m in Chain.Missions)
            for (int i = 0; i < m.Steps.Length; i++)
            {
                string? who = m.Steps[i] switch { TalkStep t => t.Cast, EscortNpcStep e => e.Cast, ChoiceStep c => c.Cast, _ => null };
                if (string.IsNullOrEmpty(who)) continue;
                Assert.True(m.Story!.Actors.Count(a => a.Cast == who && a.On(i)) == 1, $"{m.Id} step {i}: {who}");
            }
        // and nobody is in two places on one step
        foreach (var m in Chain.Missions)
            for (int i = -1; i < m.Steps.Length; i++)
                Assert.Empty(m.Story!.Actors.Where(a => a.On(i)).GroupBy(a => a.Cast).Where(g => g.Count() > 1));
    }

    private static double Apart(TargetRef a, TargetRef b)
    {
        var (_, e, n, _) = Assert.IsType<AreaTarget>(a);
        var (_, f, m, _) = Assert.IsType<AreaTarget>(b);
        return Math.Sqrt((e - f) * (e - f) + (n - m) * (n - m));
    }

    /// <summary>
    /// A quit, a match or a failure on any step: the mission opens again at its last checkpoint with nobody walked yet, and the player
    /// is where that step was. Whoever the steps from there need must be with them, or stand where they were sent anyway.
    /// </summary>
    [Fact]
    public void Come_back_on_any_step_and_whoever_it_needs_is_there()
    {
        foreach (var m in Chain.Missions)
            for (int left = 0; left < m.Steps.Length; left++)
            {
                int at = left;
                while (at > 0 && !m.Steps[at].Checkpoint) at--;
                // where the player was: the last place they were sent to
                TargetRef was = m.Story!.StartAt;
                for (int i = 0; i < left; i++) if (StoryPhasing.PlaceOf(m, i) is { } to) was = to;
                for (int step = at; step <= left; step++)
                {
                    string? who = m.Steps[step] switch { TalkStep t => t.Cast, EscortNpcStep e => e.Cast, _ => null };
                    if (who == null) continue;
                    var actor = m.Story.Actors.Single(a => a.Cast == who && a.On(step));
                    // walks with the host (put beside them from wherever it starts), or the marker leads to it
                    bool walks = StoryPhasing.WalksFrom(m, step, who) != null;
                    Assert.True(walks || Equals(StoryPhasing.PlaceOf(m, step), actor.At), $"{m.Id}, back on step {step} from {left}: {who} is nowhere to be found");
                    if (step == left && !walks && step > 0) Assert.True(Apart(was, actor.At) < 1500, $"{m.Id} step {step}: {who} is {Apart(was, actor.At):F0} m away");
                }
            }
        var p2 = Chain.Resolve(StoryCast.P2)!;
        for (int i = 4; i <= 9; i++) Assert.NotNull(StoryPhasing.WalksFrom(p2, i, "sepp"));   // on the ice he is never left behind
        Assert.Equal(StoryPrologue.LastRock, StoryPhasing.WalksFrom(p2, 6, "sepp"));
        Assert.Equal(StoryPrologue.View, StoryPhasing.WalksFrom(p2, 3, "sepp"));
        Assert.Null(StoryPhasing.WalksFrom(p2, 10, "sepp"));
        Assert.Null(StoryPhasing.WalksFrom(p2, 0, "sepp"));
    }

    [Fact]
    public void Every_step_somebody_must_go_to_has_a_place()
    {
        foreach (var m in Chain.Missions)
            for (int i = 0; i < m.Steps.Length; i++)
                if (m.Steps[i] is not (CutsceneStep or ChoiceStep)) Assert.True(StoryPhasing.PlaceOf(m, i) is AreaTarget, $"{m.Id} step {i} ({m.Steps[i]}) has no place");
        var p1 = Chain.Resolve(StoryCast.P1)!;
        Assert.Equal(StoryCast.BeizDoor, StoryPhasing.PlaceOf(p1, 2));
        Assert.Equal(StoryCast.BeizTerrace, StoryPhasing.PlaceOf(p1, 3));
        var p2 = Chain.Resolve(StoryCast.P2)!;
        Assert.Equal(StoryPrologue.LastRock, StoryPhasing.PlaceOf(p2, 5));   // he walked there with the player
        Assert.Equal(StoryPrologue.Stake, StoryPhasing.PlaceOf(p2, 7));
        // the glint is there to be found first, and his question comes before the marker
        Assert.Equal(10, p2.Steps[8].UnmarkedSeconds);
        Assert.True(p2.Story!.Banter[^1] is { FromStep: 8 } asks && Math.Max(asks.After, StoryBanter.QuietSeconds) < p2.Steps[8].UnmarkedSeconds);
    }

    [Fact]
    public void The_Journal_lists_the_way_the_player_took()
    {
        foreach (string tin in new[] { "keep", "forget" })
        {
            var engine = Engine();
            var p = new QuestsProgress();
            Play(engine, p, StoryCast.P1);
            Play(engine, p, StoryCast.P2);
            var played = Play(engine, p, StoryCast.P3, tin).Where(s => s is not CutsceneStep).ToList();
            var listed = Chain.Resolve(StoryCast.P3)!.Steps.Where(s => StoryRules.Listed(s, p, null)).ToList();
            Assert.Equal(played, listed);
        }
    }

    [Fact]
    public void A_check_of_something_else_has_no_story()
    {
        Assert.True(StoryRules.ChecksElse(["--adventurecheck", "--systems", "ui"]));
        Assert.True(StoryRules.ChecksElse(["--driveprobe"]));
        Assert.False(StoryRules.ChecksElse(["--prologuecheck", "keep"]));
        Assert.False(StoryRules.ChecksElse(["--storycheck"]));
        Assert.False(StoryRules.ChecksElse(["--connect", "check", "--time", "10"]));
    }

    [Fact]
    public void Kept_the_tin_leads_to_the_bench_and_then_nowhere()
    {
        var engine = Engine();
        var p = new QuestsProgress();
        Play(engine, p, StoryCast.P1);
        Play(engine, p, StoryCast.P2);
        var last = Play(engine, p, StoryCast.P3);
        Assert.Equal("p3-bench", Assert.IsType<CutsceneStep>(last[^1]).Cutscene);
        Assert.DoesNotContain(last, s => s is CutsceneStep { Cutscene: "p3-forgotten" or "p3-credits" });
        Assert.Null(Chain.Next(p));
        Assert.Null(Chain.Ended(p));
        Assert.Equal(("The story continues in a later version.", "", false), Chain.Journal(p));
    }

    [Fact]
    public void Handed_in_it_is_over_and_opens_again_at_Corinnes_without_her_first_talk()
    {
        var engine = Engine();
        var p = new QuestsProgress();
        Play(engine, p, StoryCast.P1);
        Play(engine, p, StoryCast.P2);
        var last = Play(engine, p, StoryCast.P3, "forget");
        Assert.Equal(["p3-forgotten", "p3-paper", "p3-empty", "p3-credits"], last.OfType<CutsceneStep>().Select(c => c.Cutscene));
        Assert.DoesNotContain(last, s => s is RephotoStep);
        var end = Chain.Ended(p);
        Assert.NotNull(end);
        Assert.Equal(("The story is over. You handed it in.", "", true), Chain.Journal(p));

        StoryRules.Resume(p, end!);
        Assert.Equal(StoryCast.P3, Chain.Next(p)?.Id);
        var again = Play(engine, p, StoryCast.P3);
        Assert.Equal("p3.copy", Assert.IsType<TalkStep>(again[0]).Scene);
        Assert.DoesNotContain(again, s => s is ChoiceStep);
        Assert.Equal("p3-bench", Assert.IsType<CutsceneStep>(again[^1]).Cutscene);
        Assert.Null(Chain.Ended(p));
    }

    [Fact]
    public void Any_hour_no_clock_no_name_and_nothing_fails_on_time()
    {
        foreach (var m in Chain.Missions)
        {
            Assert.Null(m.Story!.Window);
            Assert.All(m.Steps, s => Assert.Equal(0, s.LimitSeconds));
        }
        // the old woman is nobody yet, and no line can hold a player's name
        var said = StoryPrologue.Scenes.SelectMany(s => s.Beats.SelectMany(b => b.Options.Select(o => o.Text).Append(b.Text)))
            .Concat(StoryPrologue.Cutscenes.SelectMany(c => c.Shots.SelectMany(s => s.Lines.Select(l => l.Text).Append(s.Card ?? "").Append(s.CardSub ?? ""))))
            .Concat(Chain.Missions.SelectMany(m => m.Story!.Banter.Select(b => b.Text).Append(m.Story.Call?.Line ?? "").Append(m.Blurb).Append(m.Title)))
            // and what the game makes of them for somebody who has not been told: the tracker, the toasts, the talk's name
            .Concat(Chain.Missions.SelectMany(m => m.Steps.Select(s => s.LineFor(_ => null)).Concat(m.Story!.Presents.Select(g => g.Says)).Append(m.Story.NextLine(m.Title))))
            .Concat(Chain.Missions.SelectMany(m => m.Story!.Actors.Select(a => StoryRules.CastName(a.Cast))));
        Assert.All(said, t =>
        {
            Assert.DoesNotContain("Anna", t);
            Assert.DoesNotContain(StoryScene.PlayerName, t);
        });
    }

    [Fact]
    public void One_cutscene_leaves_the_players_a_short_walk_above_the_ice()
    {
        var down = StoryCutscenes.Get("p2-down")!;
        Assert.Equal(StoryPrologue.WayDown, down.EndsAt);
        double e = StoryPrologue.WayDown.E - StoryPrologue.LastRock.E, n = StoryPrologue.WayDown.N - StoryPrologue.LastRock.N;
        Assert.InRange(Math.Sqrt(e * e + n * n), 900, 1400);   // the master's bar: four to five minutes, not eight
        var bench = StoryCutscenes.Get("p3-bench")!.Timing;
        Assert.Equal("anna", bench.StartledIn(-1, bench.Seconds));
        Assert.Null(bench.StartledIn(4, bench.Seconds));
    }
}
