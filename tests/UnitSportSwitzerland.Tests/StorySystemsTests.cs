using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Adventure;
using UnitSport.Adventure.Story;
using UnitSport.Items;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The prologue's systems (#2662), their pure parts: what is said on the way and when, a name not told yet, an ending that opens
/// its mission again without paying twice, the Journal's line, a mission's load and rope by step.
/// </summary>
public class StorySystemsTests
{
    private sealed class World : IBanterWorld
    {
        public readonly HashSet<string> Near = ["sepp", "edith"];
        public readonly HashSet<string> There = [];
        public string? Ride;
        public readonly Dictionary<string, string> Flags = [];
        public bool Hears(string cast) => Near.Contains(cast);
        public bool Reached(AreaTarget at) => There.Contains(at.Name);
        public bool Rides(string kind) => Ride == kind;
        public bool Holds(FlagCond c) => c.Holds(Flags.GetValueOrDefault(c.Flag));
    }

    private static AreaTarget Place(string name) => new(name, 2_600_000, 1_200_000, 10);

    /// <summary>Every half second, as the server looks; the texts and when each came.</summary>
    private static List<(double T, string Text)> Hear(BanterLine[] lines, double seconds, World w, Func<double, int> step, Action<double>? each = null)
    {
        var track = new StoryBanter(lines);
        var heard = new List<(double, string)>();
        for (double t = 0; t <= seconds; t += 0.5)
        {
            each?.Invoke(t);
            int i = track.Next(step(t), 1000 + t, w);
            if (i >= 0) heard.Add((t, lines[i].Text));
        }
        return heard;
    }

    [Fact]
    public void Lines_come_in_order_each_after_its_silence_counted_from_the_end_of_the_one_before()
    {
        BanterLine[] lines = [new("sepp", "One.") { After = 10 }, new("sepp", "Two.") { After = 40 }, new("sepp", "Three.") { After = 0 }];
        var heard = Hear(lines, 200, new World(), _ => 0);
        Assert.Equal(["One.", "Two.", "Three."], heard.Select(h => h.Text));
        Assert.Equal(10, heard[0].T);
        Assert.InRange(heard[1].T - heard[0].T, 40 + StoryBanter.SecondsOf(lines[0]), 40.5 + StoryBanter.SecondsOf(lines[0]));
        Assert.InRange(heard[2].T - heard[1].T, StoryBanter.QuietSeconds + StoryBanter.SecondsOf(lines[1]), StoryBanter.QuietSeconds + 0.5 + StoryBanter.SecondsOf(lines[1]));
    }

    [Fact]
    public void A_line_waits_for_its_speaker_and_a_line_whose_steps_are_over_is_never_said()
    {
        BanterLine[] lines = [new("sepp", "Here.") { ToStep = 1 }, new("sepp", "Gone.") { ToStep = 1 }, new("", "Late.") { FromStep = 2 }];
        var w = new World();
        w.Near.Clear();
        var heard = Hear(lines, 60, w, t => t < 40 ? 1 : 2, t => { if (t == 20) w.Near.Add("sepp"); if (t == 21) w.Near.Clear(); });
        Assert.Equal([(20.0, "Here."), (44.0, "Late.")], heard);
    }

    [Fact]
    public void A_place_reached_goes_first_and_the_talk_it_cut_into_goes_on_after_it()
    {
        BanterLine[] lines = [new("sepp", "Chat.") { After = 30 }, new("sepp", "More."), new("sepp", "The rock.") { At = Place("rock") }, new("sepp", "It's old.") { Follows = true }];
        var w = new World();
        var heard = Hear(lines, 120, w, _ => 0, t => { if (t == 10) w.There.Add("rock"); });
        Assert.Equal((10.0, "The rock."), heard[0]);
        Assert.Equal(["The rock.", "It's old.", "Chat.", "More."], heard.Select(h => h.Text));
    }

    [Fact]
    public void Running_through_a_place_while_something_else_is_said_or_played_does_not_lose_its_line()
    {
        BanterLine[] lines = [new("sepp", "First."), new("sepp", "The ice.") { At = Place("ice") }, new("sepp", "The hut.") { At = Place("hut") }];
        var w = new World();
        // through both places, half a second in each, in the silence after the first line
        var heard = Hear(lines, 60, w, _ => 0, t => { w.There.Clear(); if (t == 5) w.There.Add("ice"); if (t == 6) w.There.Add("hut"); });
        Assert.Equal(["First.", "The ice.", "The hut."], heard.Select(h => h.Text));

        // and during a talk
        var track = new StoryBanter([new BanterLine("sepp", "The ice.") { At = Place("ice") }]);
        w.There.Add("ice");
        track.Busy(0, 3, w);
        w.There.Clear();
        Assert.Equal(0, track.Next(0, 20, w));

        // on a step the line is not for, the place does not count
        track = new StoryBanter([new BanterLine("sepp", "The ice.") { At = Place("ice"), FromStep = 1 }]);
        w.There.Add("ice");
        Assert.Equal(-1, track.Next(0, 0, w));
        w.There.Clear();
        Assert.Equal(-1, track.Next(1, 20, w));
    }

    [Fact]
    public void Who_walks_instead_of_riding_hears_everything_else()
    {
        BanterLine[] lines = [new("", "To passengers.") { Ride = "cablecar" }, new("sepp", "The top.") { At = Place("top") }, new("sepp", "You walked."), new("sepp", "Up here.")];
        var w = new World();
        Assert.Equal(["You walked.", "Up here."], Hear(lines, 60, w, _ => 0).Select(h => h.Text));
        // aboard later, it is still the passengers' turn
        Assert.Equal(["You walked.", "Up here.", "To passengers."], Hear(lines, 90, w, _ => 0, t => w.Ride = t < 60 ? null : "cablecar").Select(h => h.Text));
    }

    [Fact]
    public void A_guide_left_behind_keeps_his_lines_until_he_is_caught_up()
    {
        BanterLine[] lines = [new("sepp", "One."), new(StoryScene.You, "Where is he?"), new("sepp", "Two."), new("sepp", "Three.") { Follows = true }];
        var w = new World();
        var heard = Hear(lines, 120, w, _ => 0, t => { if (t == 5) w.Near.Clear(); if (t == 60) w.Near.Add("sepp"); });
        Assert.Equal(["One.", "Where is he?", "Two.", "Three."], heard.Select(h => h.Text));
        Assert.Equal(60, heard[2].T);
    }

    [Fact]
    public void Passengers_flags_and_the_players_own_lines()
    {
        BanterLine[] lines =
        [
            new("", "To passengers.") { Ride = "cablecar" }, new("sepp", "You ate.") { When = new FlagCond("ate", Is: "yes") },
            new("sepp", "You did not.") { When = new FlagCond("ate", Not: "yes") }, new(StoryScene.You, "Up there?"),
        ];
        var w = new World { Ride = "cablecar" };
        Assert.Equal(["To passengers.", "You did not.", "Up there?"], Hear(lines, 60, w, _ => 0).Select(h => h.Text));
    }

    [Fact]
    public void While_the_host_talks_the_silence_starts_again()
    {
        var track = new StoryBanter([new BanterLine("sepp", "Now.") { After = 10 }]);
        var w = new World();
        Assert.Equal(-1, track.Next(0, 0, w));
        track.Busy(0, 9, w);
        Assert.Equal(-1, track.Next(0, 12, w));
        Assert.Equal(0, track.Next(0, 19, w));
        Assert.Equal(-1, track.Next(0, 100, w));   // once
    }

    [Fact]
    public void The_old_womans_name_is_told_nowhere_until_its_flag_is_set()
    {
        var anna = StoryCast.Get("anna")!;
        string? Told(string flag) => flag == StoryCast.AnnaKnown ? "1" : null;
        Assert.Equal("The old woman", anna.Shown(null));
        Assert.Equal("The old woman", anna.Shown(_ => null));
        Assert.Equal("Anna Imboden", anna.Shown(Told));
        Assert.Equal("the old woman", StoryRules.CastName("anna"));
        Assert.Equal("Anna", StoryRules.CastName("anna", Told));
        Assert.Equal("Sepp", StoryRules.CastName("sepp"));
        Assert.Equal("Talk to the old woman", new TalkStep("anna").Describe());
        Assert.DoesNotContain(StoryCast.Places, p => p.At.Name.Contains("Anna"));
    }

    [Fact]
    public void Start_the_story_anyway_opens_the_mission_again_and_it_pays_nothing_the_second_time()
    {
        var chain = StoryTestChain.Make(2_600_000, 1_200_000);
        var lost = chain.Resolve(StoryTestChain.Lost)!;
        var p = new QuestsProgress();
        p.Done[StoryTestChain.Arrival] = p.Done[StoryTestChain.Lost] = 1;
        p.Flags[StoryTestChain.Flag] = "forget";
        Assert.Equal(lost.Rewards, StoryRules.RewardsOf(lost, p));
        Assert.Equal(("The test is over. You handed it in.", "", true), chain.Journal(p));
        Assert.True(StoryRules.Resume(p, chain.Ended(p)!));
        Assert.Equal(StoryTestChain.Lost, chain.Next(p)!.Id);
        Assert.Equal("keep", p.Flags[StoryTestChain.Flag]);
        Assert.Empty(StoryRules.RewardsOf(lost, p));
        Assert.NotEmpty(StoryRules.RewardsOf(chain.Resolve(StoryTestChain.Night)!, p));
        // done again: the story goes on, and the ending is not there any more
        p.Done[StoryTestChain.Lost] = 2;
        Assert.Null(chain.Ended(p));
        Assert.Equal(StoryTestChain.Night, chain.Next(p)!.Id);
    }

    [Fact]
    public void The_Journal_keeps_a_missed_call_and_says_when_there_is_no_more()
    {
        var chain = StoryTestChain.Make(2_600_000, 1_200_000);
        var p = new QuestsProgress();
        Assert.Equal(("Next: Arrival · the spawn", "", false), chain.Journal(p));
        p.Done[StoryTestChain.Arrival] = 1;
        Assert.StartsWith("Edith called: \"Somebody left a tin", chain.Journal(p)!.Value.Call);
        p.Active[StoryTestChain.Lost] = new QuestState();
        Assert.Equal(("Story test: Lost and found", "", false), chain.Journal(p));
        p.Active.Clear();
        foreach (var m in chain.Missions) p.Done[m.Id] = 1;
        Assert.Equal(("The test continues in a later version.", "", false), chain.Journal(p));
        Assert.Null(new StoryChain("empty", "Nothing yet").Journal(p));
    }

    [Fact]
    public void A_load_and_a_rope_are_there_on_their_steps_only()
    {
        var night = StoryTestChain.Make(2_600_000, 1_200_000).Resolve(StoryTestChain.Night)!.Story!;
        Assert.Equal([true, true, false], Enumerable.Range(0, 3).Select(night.Loads[0].On));
        Assert.Equal([true, true, false], Enumerable.Range(0, 3).Select(night.Ropes[0].On));
        Assert.Equal(ItemId.StakeBundle, night.Loads[0].Item);
    }

    [Fact]
    public void What_a_mission_lends_is_nobody_elses_and_goes_when_no_step_has_it()
    {
        foreach (var m in StoryCatalog.Main.Missions.Concat(StoryTestChain.Make(2_600_000, 1_200_000).Missions))
            foreach (var l in m.Story!.Loads)
            {
                Assert.True(StoryRules.IsLent(l.Item), $"{m.Id} lends {l.Item}");
                Assert.False(UnitSport.Adventure.Errands.Specialties.IsCargo(l.Item), $"{m.Id} lends an errand's {l.Item}");
            }
        StoryLoad[] loads = [new(ItemId.StakeBundle, 1, 3), new(ItemId.StakeBundle, 3, 4, Count: 2)];
        Assert.Equal([0, 1, 1, 3, 2, 0], Enumerable.Range(0, 6).Select(s => StoryRules.Lent(loads, ItemId.StakeBundle, s)));
        Assert.Equal(0, StoryRules.Lent([], ItemId.StakeBundle, 1));
    }

    [Fact]
    public void A_helper_of_a_mission_opened_again_gets_the_answer_the_host_was_not_asked_again()
    {
        var lost = StoryTestChain.Make(2_600_000, 1_200_000).Resolve(StoryTestChain.Lost)!;
        var host = new QuestsProgress();
        host.Flags[StoryTestChain.Flag] = "keep";
        host.Flags["another"] = "1";
        Assert.Equal("keep", Assert.Single(StoryRules.HandedOn(lost, host, null)!).Value);
        Assert.Equal("forget", StoryRules.HandedOn(lost, host, new Dictionary<string, string> { [StoryTestChain.Flag] = "forget" })![StoryTestChain.Flag]);
        Assert.Null(StoryRules.HandedOn(lost, new QuestsProgress(), null));
    }

    [Fact]
    public void An_objective_names_someone_once_their_name_is_told()
    {
        Assert.Equal("Talk to Anna", new TalkStep("anna").LineFor(f => f == StoryCast.AnnaKnown ? "1" : null));
        Assert.Equal("Talk to the old woman", new TalkStep("anna").LineFor(null));
        Assert.Equal("Bring Anna to the inn", new EscortNpcStep("anna", Place("the inn")).LineFor(_ => "1"));
        Assert.Equal("Look", (new TalkStep("anna") { Text = "Look" }).LineFor(null));
    }

    [Fact]
    public void Every_ending_opens_a_mission_of_its_own_chain_which_does_not_call_again()
    {
        foreach (var chain in new[] { StoryCatalog.Main, StoryTestChain.Make(2_600_000, 1_200_000) })
            foreach (var e in chain.Endings)
                Assert.True(e.Reopens == null || chain.Resolve(e.Reopens) != null, $"{chain.Id}: {e.Reopens}");
        var test = StoryTestChain.Make(2_600_000, 1_200_000);
        var p = new QuestsProgress();
        p.Done[StoryTestChain.Arrival] = 1;
        Assert.NotEqual("", test.Journal(p)!.Value.Call);
        p.Flags[StoryEnding.AgainFlag(StoryTestChain.Lost)] = "1";
        Assert.Equal("", test.Journal(p)!.Value.Call);
    }
}
