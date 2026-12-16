using System.Collections.Generic;
using System.Linq;
using UnitSport.Adventure;
using UnitSport.Adventure.Errands;
using UnitSport.Adventure.Story;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The story runtime's rules (#2445; src/Adventure/Story and the quest engine's story parts, linked in): the chain and its
/// branches, one story mission at a time, the hour window, checkpoints and restarts, step conditions, flags written on
/// completion, the area's grace, the co-op credit table, joins, the ride kinds, the server switch, and the test chain whole.
/// </summary>
public class StoryRuntimeTests
{
    private const long Now = 1_793_000_000;
    private const double E0 = 2_600_000, N0 = 1_200_000;

    private static (QuestEngine Engine, StoryChain Chain) TestChain()
    {
        var chain = StoryTestChain.Make(E0, N0);
        var engine = new QuestEngine(StoryCatalog.Main, chain);
        foreach (string plan in QuestCatalog.KnownPlans) engine.Plans.Add(plan);
        return (engine, chain);
    }

    private static List<QuestChange> Feed(QuestEngine engine, QuestsProgress p, AdventureEvent e) => engine.OnEvent(p, e, Now);

    private static void At(QuestEngine engine, QuestsProgress p, AreaTarget a) => engine.OnPosition(p, a.E, a.N, Now);

    /// <summary>Plays Arrival through: the talk, B, the cutscene.</summary>
    private static void PlayArrival(QuestEngine engine, QuestsProgress p)
    {
        Assert.Null(engine.Start(p, StoryTestChain.Arrival, Now, given: true));
        Feed(engine, p, new Talked(1, "k", "edith", "hello"));
        At(engine, p, StoryTestChain.B(E0, N0));
        Feed(engine, p, new CutsceneDone(1, "k", "test-arrival"));
        Assert.True(p.Done.ContainsKey(StoryTestChain.Arrival));
    }

    [Fact]
    public void The_next_mission_is_the_first_not_done_whose_conditions_hold()
    {
        var (engine, chain) = TestChain();
        var p = new QuestsProgress();
        Assert.Equal(StoryTestChain.Arrival, chain.Next(p)?.Id);
        PlayArrival(engine, p);
        Assert.Equal(StoryTestChain.Lost, chain.Next(p)?.Id);
        p.Done[StoryTestChain.Lost] = Now;
        p.Flags[StoryTestChain.Flag] = "forget";
        // Night walk's condition fails: its branch is not taken, Drive is not reached either (its own condition holds, but in order)
        Assert.Equal(StoryTestChain.Drive, chain.Next(p)?.Id);
    }

    [Fact]
    public void A_story_mission_starts_only_as_the_chains_next_and_by_its_own_path()
    {
        var (engine, _) = TestChain();
        var p = new QuestsProgress();
        Assert.Equal("Walk to its start.", engine.Start(p, StoryTestChain.Arrival, Now));
        Assert.Equal("Not the story's next mission.", engine.Start(p, StoryTestChain.Lost, Now, given: true));
        Assert.Null(engine.Start(p, StoryTestChain.Arrival, Now, given: true));
        Assert.Equal(StoryTestChain.Arrival, p.Tracked);
        Assert.Equal(StoryTestChain.Arrival, engine.RunningStory(p));
        // never in the log
        Assert.DoesNotContain(engine.Available(p), q => q.Story != null);
    }

    [Fact]
    public void One_story_mission_at_a_time_across_chains()
    {
        var test = StoryTestChain.Make(E0, N0);
        var other = new StoryChain("side", "Side",
            StoryChain.M("side-1", "Side one", "", "side", "here", StoryTestChain.T1(E0, N0), [new TalkStep("lea")], []));
        var engine = new QuestEngine(test, other);
        engine.Plans.Add(StoryMission.Plan);
        var p = new QuestsProgress();
        Assert.Null(engine.Start(p, StoryTestChain.Arrival, Now, given: true));
        Assert.StartsWith("First finish", engine.Start(p, "side-1", Now, given: true));
        Assert.Equal(2, engine.Chains.Count());
    }

    [Fact]
    public void The_story_off_makes_every_mission_unplayable()
    {
        var (engine, chain) = TestChain();
        engine.Plans.Remove(StoryMission.Plan);
        Assert.False(engine.Playable(chain.Missions[0]));
        Assert.Equal("Not in this world yet.", engine.Start(new QuestsProgress(), StoryTestChain.Arrival, Now, given: true));
        Assert.True(StoryRules.ParseOn(null));
        Assert.True(StoryRules.ParseOn("on"));
        Assert.False(StoryRules.ParseOn("off"));
        Assert.False(StoryRules.ParseOn("OFF"));
    }

    [Theory]
    [InlineData(21, 24, 20.99, false)]
    [InlineData(21, 24, 21.0, true)]
    [InlineData(21, 24, 23.9, true)]
    [InlineData(21, 24, 0.5, false)]
    [InlineData(21, 3, 2.5, true)]
    [InlineData(21, 3, 3.0, false)]
    [InlineData(21, 3, 12, false)]
    [InlineData(6, 9, 7, true)]
    [InlineData(6, 9, 25, false)]
    public void Hour_windows_open_and_wrap(double from, double to, double hour, bool open) =>
        Assert.Equal(open, new HourWindow(from, to).Open(hour));

    [Fact]
    public void Hour_windows_say_themselves()
    {
        Assert.Equal("from 21:00", new HourWindow(21).Describe());
        Assert.Equal("21:00–03:00", new HourWindow(21, 3).Describe());
        Assert.Equal("06:30–09:00", new HourWindow(6.5, 9).Describe());
        var night = StoryTestChain.Make(E0, N0).Resolve(StoryTestChain.Night)!;
        Assert.Equal("Night walk · the south · from 21:00", night.Story!.NextLine(night.Title));
    }

    [Fact]
    public void A_failure_restarts_at_the_last_checkpoint()
    {
        var (engine, _) = TestChain();
        var p = new QuestsProgress();
        engine.Start(p, StoryTestChain.Arrival, Now, given: true);
        Assert.Equal(0, p.Active[StoryTestChain.Arrival].Checkpoint);
        Assert.True(engine.Restart(p, StoryTestChain.Arrival, Now + 5));
        Assert.Equal(0, p.Active[StoryTestChain.Arrival].Step);
        Feed(engine, p, new Talked(1, "k", "edith", "hello"));
        var state = p.Active[StoryTestChain.Arrival];
        Assert.Equal(1, state.Step);
        Assert.Equal(1, state.Checkpoint);   // the reach of B is a checkpoint
        state.Outside = true;
        Assert.True(engine.Restart(p, StoryTestChain.Arrival, Now + 9));
        Assert.Equal(1, state.Step);
        Assert.False(state.Outside);
        Assert.Equal(Now + 9, state.StepAt);
        Assert.False(engine.Restart(p, "nothing", Now));
    }

    [Fact]
    public void A_steps_time_limit_counts_from_its_start()
    {
        var (engine, chain) = TestChain();
        var p = new QuestsProgress();
        engine.Start(p, StoryTestChain.Arrival, Now, given: true);
        Feed(engine, p, new Talked(1, "k", "edith", "hello"));
        var step = chain.Missions[0].Steps[1];
        Assert.Equal(90, step.LimitSeconds);
        Assert.False(StoryRules.TimedOut(step, p.Active[StoryTestChain.Arrival].StepAt, Now + 89));
        Assert.True(StoryRules.TimedOut(step, p.Active[StoryTestChain.Arrival].StepAt, Now + 90));
        Assert.False(StoryRules.TimedOut(chain.Missions[0].Steps[0], Now, Now + 100_000));
    }

    [Theory]
    [InlineData("keep", "corinne", null)]
    [InlineData("forget", null, "test-credits")]
    public void A_choice_takes_its_branch_and_becomes_the_players_flag_on_completion(string option, string? talk, string? cutscene)
    {
        var (engine, chain) = TestChain();
        var p = new QuestsProgress();
        PlayArrival(engine, p);
        engine.Start(p, StoryTestChain.Lost, Now, given: true);
        At(engine, p, StoryTestChain.C(E0, N0));
        var state = p.Active[StoryTestChain.Lost];
        Assert.IsType<ChoiceStep>(chain.Missions[1].Steps[state.Step]);
        // the service writes the attempt's flag, then raises the event
        (state.Set ??= new Dictionary<string, string>())[StoryTestChain.Flag] = option;
        Assert.Null(p.Flags.GetValueOrDefault(StoryTestChain.Flag));
        Assert.Equal(option, QuestEngine.Flag(p, state, StoryTestChain.Flag));
        Feed(engine, p, new Chose(1, "k", StoryTestChain.Flag, option));
        if (talk != null)
        {
            Assert.IsType<TalkStep>(chain.Missions[1].Steps[state.Step]);
            Feed(engine, p, new Talked(1, "k", talk, "fundbuero"));
        }
        if (cutscene != null)
        {
            Assert.IsType<CutsceneStep>(chain.Missions[1].Steps[state.Step]);
            Feed(engine, p, new CutsceneDone(1, "k", cutscene));
        }
        Assert.True(p.Done.ContainsKey(StoryTestChain.Lost));
        Assert.Equal(option, p.Flags[StoryTestChain.Flag]);
    }

    [Fact]
    public void A_choice_outside_its_options_never_counts()
    {
        var choice = new ChoiceStep("f", ["a", "b"]);
        Assert.False(choice.Matches(new Chose(1, "k", "f", "c")));
        Assert.False(choice.Matches(new Chose(1, "k", "g", "a")));
        Assert.True(choice.Matches(new Chose(1, "k", "f", "b")));
        Assert.Equal("a", choice.Picked);
        Assert.Equal("b", (choice with { Default = "b" }).Picked);
    }

    [Fact]
    public void The_walk_away_ends_the_chain_and_its_resume_goes_on()
    {
        var (engine, chain) = TestChain();
        var p = new QuestsProgress();
        PlayArrival(engine, p);
        engine.Start(p, StoryTestChain.Lost, Now, given: true);
        At(engine, p, StoryTestChain.C(E0, N0));
        p.Active[StoryTestChain.Lost].Set = new() { [StoryTestChain.Flag] = "forget" };
        Feed(engine, p, new Chose(1, "k", StoryTestChain.Flag, "forget"));
        Feed(engine, p, new CutsceneDone(1, "k", "test-credits"));
        // Drive's condition holds, so for the ending, the test chain's last mission stands in: mark it done
        p.Done[StoryTestChain.Drive] = Now;
        Assert.Null(chain.Next(p));
        var ending = chain.Ended(p);
        Assert.Equal("forgotten", ending?.Id);
        p.Flags[ending!.Resume!.Value.Flag] = ending.Resume.Value.Value;
        Assert.Equal(StoryTestChain.Night, chain.Next(p)?.Id);
        Assert.Null(chain.Ended(p));
    }

    [Theory]
    [InlineData("x", null, null, null, false)]
    [InlineData("x", null, null, "1", true)]
    [InlineData("x", "a", null, "a", true)]
    [InlineData("x", "a", null, "b", false)]
    [InlineData("x", "a", null, null, false)]
    [InlineData("x", null, "a", null, true)]
    [InlineData("x", null, "a", "a", false)]
    [InlineData("x", null, "a", "b", true)]
    public void Flag_conditions(string flag, string? isValue, string? notValue, string? value, bool holds) =>
        Assert.Equal(holds, new FlagCond(flag, isValue, notValue).Holds(value));

    [Fact]
    public void The_co_op_credit_table()
    {
        var (engine, chain) = TestChain();
        var lost = chain.Resolve(StoryTestChain.Lost)!;
        var behind = new QuestsProgress();                 // its next is Arrival
        var same = new QuestsProgress();
        PlayArrival(engine, same);                          // its next is Lost and found
        var past = new QuestsProgress();
        past.Done[StoryTestChain.Arrival] = Now;
        past.Done[StoryTestChain.Lost] = Now;
        Assert.Equal(CoopCredit.NotYet, StoryRules.Credit(behind, lost, chain));
        Assert.Equal(CoopCredit.Full, StoryRules.Credit(same, lost, chain));
        Assert.Equal(CoopCredit.Helped, StoryRules.Credit(past, lost, chain));
        // a helper's pay: cash and reputation in the mission's canton; a counted mission's own rewards without their cash
        var helped = StoryRules.HelpedRewards(lost);
        Assert.Contains(helped, r => r is Cash { Chf: StoryRules.HelpedChf });
        Assert.Contains(helped, r => r is Unlock { Kind: "rep", Arg: "VS:+5" });
        Assert.DoesNotContain(StoryRules.CountedRewards(lost), r => r is Cash);
        Assert.Contains(StoryRules.CountedRewards(lost), r => r is Item);
        Assert.Single(StoryRules.HelpedRewards(chain.Missions[0]));   // no canton: cash only
    }

    [Fact]
    public void Counting_a_mission_writes_the_hosts_choices_and_keeps_the_helpers_next()
    {
        var (_, chain) = TestChain();
        var lost = chain.Resolve(StoryTestChain.Lost)!;
        var helper = new QuestsProgress();
        Assert.True(QuestEngine.Count(helper, lost, new Dictionary<string, string> { [StoryTestChain.Flag] = "keep" }, Now));
        Assert.True(helper.Done.ContainsKey(StoryTestChain.Lost));
        Assert.Equal("keep", helper.Flags[StoryTestChain.Flag]);
        Assert.Equal(StoryTestChain.Arrival, chain.Next(helper)?.Id);   // still its own next
        Assert.False(QuestEngine.Count(helper, lost, null, Now));       // once
    }

    [Fact]
    public void Who_joins_and_who_stays()
    {
        Assert.True(StoryRules.Joins(true, true, false, false, 59));
        Assert.False(StoryRules.Joins(true, true, false, false, 61));
        Assert.False(StoryRules.Joins(false, true, false, false, 10));   // a stranger never joins: party only
        Assert.False(StoryRules.Joins(true, false, false, false, 10));   // not adventuring (a Battle Royale round)
        Assert.False(StoryRules.Joins(true, true, true, false, 10));     // runs its own story mission
        Assert.False(StoryRules.Joins(true, true, false, true, 10));     // helps another already
        Assert.True(StoryRules.Stays(true, true, true, 5000));           // in the area, however far from the host
        Assert.False(StoryRules.Stays(true, true, false, 1));            // out of the area
        Assert.True(StoryRules.Stays(true, true, null, 900));            // no area: near the host
        Assert.False(StoryRules.Stays(true, true, null, 1100));
        Assert.False(StoryRules.Stays(false, true, true, 1));            // left the party
    }

    [Fact]
    public void Leaving_the_area_warns_then_ends_after_the_grace()
    {
        double since = double.NaN;
        Assert.Equal(AreaVerdict.Inside, StoryRules.Watch(true, ref since, 100));
        Assert.Equal(AreaVerdict.Warned, StoryRules.Watch(false, ref since, 101));
        Assert.Equal(AreaVerdict.Warned, StoryRules.Watch(false, ref since, 101 + StoryRules.AreaGraceSeconds - 0.1));
        Assert.Equal(AreaVerdict.Inside, StoryRules.Watch(true, ref since, 112));   // back: the grace starts over
        Assert.True(double.IsNaN(since));
        Assert.Equal(AreaVerdict.Warned, StoryRules.Watch(false, ref since, 120));
        Assert.Equal(AreaVerdict.Ended, StoryRules.Watch(false, ref since, 120 + StoryRules.AreaGraceSeconds));
    }

    [Fact]
    public void A_helpers_event_counts_for_the_hosts_mission_only()
    {
        var (engine, _) = TestChain();
        var host = new QuestsProgress();
        engine.Start(host, StoryTestChain.Arrival, Now, given: true);
        // a talk the engine is fed for that mission only (the service routes a helper's events so)
        var changes = engine.OnEvent(host, new Talked(2, "helper", "edith", "hello"), Now, only: StoryTestChain.Arrival);
        Assert.Single(changes);
        Assert.Equal(1, host.Active[StoryTestChain.Arrival].Step);
        // a helper standing at B moves the host's reach on
        changes = engine.OnPosition(host, StoryTestChain.B(E0, N0).E, StoryTestChain.B(E0, N0).N, Now, only: StoryTestChain.Arrival);
        Assert.Equal(QuestChangeKind.StepDone, changes.Single().What);
        Assert.Empty(engine.OnEvent(host, new Talked(2, "helper", "edith", "hello"), Now, only: "other"));
    }

    [Theory]
    [InlineData("train", "train/Train", true)]
    [InlineData("Train", "train/Train", true)]
    [InlineData("cablecar", "cablecar/12", true)]
    [InlineData("car", "car/Golf", true)]
    [InlineData("Golf", "car/Golf", true)]
    [InlineData("plane", "heli/Helicopter", false)]
    [InlineData("car", null, false)]
    [InlineData("car", "", false)]
    [InlineData("A320", "plane/A320", true)]
    public void Ride_kinds_match_by_category_or_name(string wanted, string? ridden, bool matches) =>
        Assert.Equal(matches, StoryRules.RideMatches(wanted, ridden));

    [Fact]
    public void Named_rides_have_categories()
    {
        Assert.Equal("train", StoryRules.Category("Train"));
        Assert.Equal("heli", StoryRules.Category("Helicopter"));
        Assert.Equal("plane", StoryRules.Category("A320"));
        Assert.Equal("boat", StoryRules.Category("Steamer"));
        Assert.Null(StoryRules.Category("SomeCar"));
        var ride = new RideStep("train") { At = StoryTestChain.D(E0, N0) };
        Assert.True(ride.Matches(new Rode(1, "k", "train/Train", ride.At.Id)));
        Assert.False(ride.Matches(new Rode(1, "k", "train/Train", null)));
        Assert.Equal("Take the cable car", new RideStep("cablecar").Describe());
    }

    [Fact]
    public void The_escort_counts_on_its_npc_at_its_area()
    {
        var d = StoryTestChain.D(E0, N0);
        var escort = new EscortNpcStep("sepp", d);
        Assert.True(escort.Matches(new Escorted(1, "k", "cast:sepp", d.Id)));
        Assert.False(escort.Matches(new Escorted(1, "k", "hiker:3", d.Id)));
        Assert.Equal("Bring Sepp to story D", escort.Describe());
    }

    [Fact]
    public void Actors_show_on_their_steps_and_at_the_start()
    {
        var (_, chain) = TestChain();
        var night = chain.Resolve(StoryTestChain.Night)!;
        Assert.Equal(["sepp"], StoryRules.ActorsAt(night, StoryActor.WaitingAtStart).Select(a => a.Id));
        Assert.Equal(["sepp-walk"], StoryRules.ActorsAt(night, 1).Select(a => a.Id));
        Assert.Empty(StoryRules.ActorsAt(night, 2));
    }

    [Fact]
    public void A_chain_refuses_what_is_not_a_story_mission()
    {
        var plain = QuestCatalog.Q("plain", "Plain", "", [new TalkStep("x")], []);
        Assert.Throws<System.ArgumentException>(() => new StoryChain("c", "C", plain));
        var other = StoryChain.M("m", "M", "", "elsewhere", "here", StoryTestChain.T1(E0, N0), [new TalkStep("x")], []);
        Assert.Throws<System.ArgumentException>(() => new StoryChain("c", "C", other));
    }

    [Fact]
    public void The_test_chain_plays_whole_with_the_engine_alone()
    {
        var (engine, chain) = TestChain();
        var p = new QuestsProgress();
        PlayArrival(engine, p);
        engine.Start(p, StoryTestChain.Lost, Now, given: true);
        At(engine, p, StoryTestChain.C(E0, N0));
        p.Active[StoryTestChain.Lost].Set = new() { [StoryTestChain.Flag] = "keep" };
        Feed(engine, p, new Chose(1, "k", StoryTestChain.Flag, "keep"));
        Feed(engine, p, new Talked(1, "k", "corinne", "fundbuero"));
        Assert.Null(engine.Start(p, StoryTestChain.Night, Now, given: true));
        Feed(engine, p, new Escorted(1, "k", "cast:sepp", StoryTestChain.D(E0, N0).Id));
        Feed(engine, p, new Talked(1, "k", "sepp", "night"));
        Assert.Null(engine.Start(p, StoryTestChain.Drive, Now, given: true));
        Feed(engine, p, new Rode(1, "k", "car/Golf", null));
        Assert.True(chain.Finished(p));
        Assert.Equal(4, p.Done.Count);
        Assert.Empty(p.Active);
    }

    [Fact]
    public void The_main_chain_ships_empty_until_the_prologue()
    {
        Assert.Equal(StoryChain.MainId, StoryCatalog.Main.Id);
        Assert.Empty(StoryCatalog.Main.Missions);
        Assert.Null(StoryCatalog.Main.Next(new QuestsProgress()));
    }
}
