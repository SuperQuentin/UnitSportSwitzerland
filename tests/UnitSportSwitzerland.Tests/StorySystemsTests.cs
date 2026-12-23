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
    public void A_place_reached_passes_over_the_lines_before_it_but_a_line_without_one_never_jumps_the_queue()
    {
        BanterLine[] lines = [new("sepp", "Slow.") { After = 500 }, new("sepp", "Chat."), new("sepp", "The rock.") { At = Place("rock") }, new("sepp", "After.") { After = 5 }];
        var w = new World();
        var heard = Hear(lines, 60, w, _ => 0, t => { if (t == 10) w.There.Add("rock"); });
        Assert.Equal((10.0, "The rock."), heard[0]);
        Assert.Equal(["The rock.", "After."], heard.Select(h => h.Text));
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
        track.Busy(9);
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
        Assert.Equal(ItemId.SupplyPack, night.Loads[0].Item);
    }
}
