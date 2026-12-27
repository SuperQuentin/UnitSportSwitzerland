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
        // Night walk's and Drive's condition fails: their branch is not taken, the chain is at its end
        Assert.Null(chain.Next(p));
        p.Flags[StoryTestChain.Flag] = "keep";
        Assert.Equal(StoryTestChain.Night, chain.Next(p)?.Id);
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
    public void Who_joins_a_friend_instead_of_starting_a_mission_of_their_own()
    {
        Assert.True(StoryRules.JoinsInstead(true, true, false, 2));       // both on the start, the friend was looked at first
        Assert.True(StoryRules.JoinsInstead(true, true, false, StoryRules.JoinM));
        Assert.False(StoryRules.JoinsInstead(false, true, false, 2));     // nobody in the party plays one
        Assert.False(StoryRules.JoinsInstead(true, true, false, 61));     // too far to be taken in: starts its own
        Assert.False(StoryRules.JoinsInstead(true, false, false, 2));     // not adventuring
        Assert.False(StoryRules.JoinsInstead(true, true, true, 2));       // helps another already
        // helped on it and was left behind on its start (the host is up the mountain): still the friend's mission
        Assert.True(StoryRules.JoinsInstead(true, true, false, 1900, leftBehind: true));
        Assert.False(StoryRules.JoinsInstead(false, true, false, 1900, leftBehind: true));   // the friend's attempt is over: starts its own
        Assert.False(StoryRules.JoinsInstead(true, false, false, 1900, leftBehind: true));
    }

    [Fact]
    public void Two_on_the_same_mission_near_each_other_are_offered_to_go_on_together()
    {
        Assert.True(StoryRules.OffersTogether(true, true, 2));
        Assert.True(StoryRules.OffersTogether(true, true, StoryRules.JoinM));
        Assert.False(StoryRules.OffersTogether(true, true, 61));
        Assert.False(StoryRules.OffersTogether(false, true, 2));   // another mission
        Assert.False(StoryRules.OffersTogether(true, false, 2));   // one of them is in a Battle Royale
    }

    [Fact]
    public void The_one_who_is_no_further_gives_up_and_never_both()
    {
        QuestState At(int step, int count = 0, long started = 100) => new() { Step = step, Count = count, Started = started };
        void One(QuestState less, QuestState more, long lessId = 2, long moreId = 3)
        {
            Assert.True(StoryRules.GivesUp(less, more, lessId, moreId));
            Assert.False(StoryRules.GivesUp(more, less, moreId, lessId));
        }
        One(At(1), At(3));
        One(At(1, started: 50), At(3, started: 90));   // the step counts, not who began first
        One(At(2, 1), At(2, 4));
        One(At(2, started: 200), At(2, started: 100)); // as far: the later one
        One(At(2), At(2), lessId: 9, moreId: 4);       // began in the same second
    }

    /// <summary>A player on Night walk's third step, its second step's end the checkpoint.</summary>
    private static QuestsProgress OnNight(QuestEngine engine)
    {
        var p = new QuestsProgress { Done = { [StoryTestChain.Arrival] = 1, [StoryTestChain.Lost] = 1 }, Flags = { [StoryTestChain.Flag] = "keep" } };
        Assert.Null(engine.Start(p, StoryTestChain.Night, Now, given: true));
        (p.Active[StoryTestChain.Night].Step, p.Active[StoryTestChain.Night].Checkpoint) = (2, 1);
        return p;
    }

    [Fact]
    public void An_attempt_put_aside_is_saved_and_comes_back_at_its_checkpoint()
    {
        var (engine, _) = TestChain();
        var p = OnNight(engine);
        p.Active[StoryTestChain.Night].Set = new() { ["said"] = "yes" };
        Assert.True(engine.PutAside(p, StoryTestChain.Night));
        Assert.Empty(p.Active);
        // through a save: a disconnect meanwhile loses nothing
        p = (QuestsProgress)QuestsProgress.Section.Decode(QuestsProgress.Section.Encode(p), 1);
        Assert.True(engine.TakeUp(p, Now + 500));
        var back = p.Active[StoryTestChain.Night];
        Assert.Equal((1, Now, 1, "yes"), (back.Step, back.Started, back.Tries, back.Set!["said"]));
        Assert.Equal(StoryTestChain.Night, p.Tracked);
        Assert.Null(p.Aside);
        Assert.False(engine.TakeUp(p, Now));   // once
    }

    [Fact]
    public void An_attempt_put_aside_is_dropped_once_the_mission_is_done_or_begun_anew()
    {
        var (engine, _) = TestChain();
        var p = OnNight(engine);
        engine.PutAside(p, StoryTestChain.Night);
        Assert.True(QuestEngine.Count(p, engine.Resolve(StoryTestChain.Night)!, null, Now));
        Assert.Null(p.Aside);
        Assert.False(engine.TakeUp(p, Now));

        p = OnNight(engine);
        engine.PutAside(p, StoryTestChain.Night);
        Assert.Null(engine.Start(p, StoryTestChain.Night, Now + 9, given: true));
        Assert.Null(p.Aside);
        Assert.Equal(0, p.Active[StoryTestChain.Night].Step);
    }

    [Fact]
    public void An_attempt_put_aside_waits_while_its_player_is_left_behind_or_out_of_the_area()
    {
        Assert.False(StoryRules.AsideWaits(leftBehind: false, insideArea: null));
        Assert.False(StoryRules.AsideWaits(leftBehind: false, insideArea: true));
        Assert.True(StoryRules.AsideWaits(leftBehind: false, insideArea: false));   // it would end again after the grace
        Assert.True(StoryRules.AsideWaits(leftBehind: true, insideArea: true));
    }

    [Fact]
    public void Nobody_goes_on_with_a_host_who_walked_away()
    {
        var main = StoryCatalog.Main;
        var end = main.Endings.First(e => e.Resume != null);
        Assert.False(StoryRules.WalksAway(main, null));
        Assert.False(StoryRules.WalksAway(main, new Dictionary<string, string> { [end.When.Flag] = "another answer" }));
        Assert.True(StoryRules.WalksAway(main, new Dictionary<string, string> { [end.When.Flag] = end.When.Is! }));
    }

    [Fact]
    public void A_host_who_walks_away_ends_no_helpers_story()
    {
        var (engine, chain) = TestChain();
        var lost = engine.Resolve(StoryTestChain.Lost)!;
        var forget = new Dictionary<string, string> { [StoryTestChain.Flag] = "forget" };
        var keep = new Dictionary<string, string> { [StoryTestChain.Flag] = "keep" };
        var there = new QuestsProgress { Done = { [StoryTestChain.Arrival] = 1 } };   // Lost and found is their next
        Assert.Equal(CoopCredit.Full, StoryRules.Credit(there, lost, chain, keep));
        Assert.Equal(CoopCredit.Helped, StoryRules.Credit(there, lost, chain, forget));
        Assert.Equal(StoryTestChain.Lost, chain.Next(there)?.Id);
        var before = new QuestsProgress();                                            // not there yet: not asked to count it either
        Assert.Equal(CoopCredit.NotYet, StoryRules.Credit(before, lost, chain, keep));
        Assert.Equal(CoopCredit.Helped, StoryRules.Credit(before, lost, chain, forget));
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
        Assert.Equal(["sepp"], StoryRules.ActorsAt(night, 1).Select(a => a.Id));   // one actor from the start to the talk (#2483)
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
        Feed(engine, p, new Rephotographed(1, "k", "another"));
        Assert.True(p.Active.ContainsKey(StoryTestChain.Night));
        Feed(engine, p, new Rephotographed(1, "k", StoryTestChain.Photo(E0, N0).Id));
        At(engine, p, StoryTestChain.T3(E0, N0));
        Assert.Null(engine.Start(p, StoryTestChain.Drive, Now, given: true));
        Feed(engine, p, new Rode(1, "k", "car/Golf", null));
        Assert.True(chain.Finished(p));
        Assert.Equal(4, p.Done.Count);
        Assert.Empty(p.Active);
    }

    [Fact]
    public void Every_restart_is_a_new_try_so_a_step_at_the_checkpoint_plays_again()
    {
        var (engine, _) = TestChain();
        var p = new QuestsProgress();
        engine.Start(p, StoryTestChain.Arrival, Now, given: true);
        var state = p.Active[StoryTestChain.Arrival];
        Assert.Equal(0, state.Tries);
        // the talk at step 0 (the checkpoint): a restart there is the same mission, step and start, but another try
        Assert.True(engine.Restart(p, StoryTestChain.Arrival, Now + 1));
        Assert.Equal((0, 1), (state.Step, state.Tries));
        Assert.True(engine.Restart(p, StoryTestChain.Arrival, Now + 2));
        Assert.Equal(2, state.Tries);
    }

    [Fact]
    public void A_mission_whose_remaining_steps_all_fail_their_conditions_completes()
    {
        var chain = new StoryChain("c", "C",
            StoryChain.M("only-if", "Only if", "", "c", "here", StoryTestChain.T1(E0, N0),
                [new TalkStep("lea") { When = new FlagCond("x", Is: "yes") }], [new Cash(5)]),
            StoryChain.M("after", "After", "", "c", "here", StoryTestChain.T1(E0, N0), [new TalkStep("lea")], []));
        var engine = new QuestEngine(chain);
        engine.Plans.Add(StoryMission.Plan);
        var p = new QuestsProgress();
        p.Flags["x"] = "no";
        Assert.Null(engine.Start(p, "only-if", Now, given: true));
        Assert.True(p.Done.ContainsKey("only-if"));
        Assert.Empty(p.Active);
        Assert.Null(p.Tracked);
        Assert.Equal("after", chain.Next(p)?.Id);   // the chain goes on

        // a restart past every step that still holds completes too
        var q = new QuestsProgress();
        q.Flags["x"] = "yes";
        Assert.Null(engine.Start(q, "only-if", Now, given: true));
        q.Flags["x"] = "no";
        Assert.True(engine.Restart(q, "only-if", Now + 1));
        Assert.True(q.Done.ContainsKey("only-if"));
    }

    [Fact]
    public void With_the_story_off_a_saved_running_mission_waits()
    {
        var (engine, _) = TestChain();
        var p = new QuestsProgress();
        engine.Start(p, StoryTestChain.Arrival, Now, given: true);
        engine.Plans.Remove(StoryMission.Plan);
        var arrival = engine.Resolve(StoryTestChain.Arrival)!;
        Assert.True(engine.Paused(arrival));
        Assert.Empty(Feed(engine, p, new Talked(1, "k", "edith", "hello")));
        Assert.Empty(engine.OnEvent(p, new Talked(1, "k", "edith", "hello"), Now, only: StoryTestChain.Arrival));
        Assert.Empty(engine.Progress(p, StoryTestChain.Arrival, 1, Now));
        Assert.Equal(0, p.Active[StoryTestChain.Arrival].Step);
        engine.Plans.Add(StoryMission.Plan);
        Assert.False(engine.Paused(arrival));
        Assert.Single(Feed(engine, p, new Talked(1, "k", "edith", "hello")));
        Assert.False(engine.Paused(QuestCatalog.Q("plain", "Plain", "", [new TalkStep("x")], [])));   // only story missions pause
    }

    [Fact]
    public void A_mission_the_helper_can_no_longer_reach_is_only_helped()
    {
        var (engine, chain) = TestChain();
        var night = chain.Resolve(StoryTestChain.Night)!;
        // at the walk-away ending (the tin forgotten): nothing more comes, Night walk among it
        var ended = new QuestsProgress();
        PlayArrival(engine, ended);
        ended.Done[StoryTestChain.Lost] = Now;
        ended.Flags[StoryTestChain.Flag] = "forget";
        Assert.Null(chain.Next(ended));
        Assert.Equal(CoopCredit.Helped, StoryRules.Credit(ended, night, chain));
        // still before it, but the branch is closed by a flag already set
        var closed = new QuestsProgress();
        closed.Flags[StoryTestChain.Flag] = "forget";
        Assert.Equal(StoryTestChain.Arrival, chain.Next(closed)?.Id);
        Assert.Equal(CoopCredit.Helped, StoryRules.Credit(closed, night, chain));
        // still before it, undecided: it may come
        var open = new QuestsProgress();
        Assert.Equal(CoopCredit.NotYet, StoryRules.Credit(open, night, chain));
        Assert.True(StoryRules.Reachable(open, night, chain, chain.Next(open)));
        // a mission behind the player's next that it never did (a branch skipped) is never "not yet"
        var past = new QuestsProgress();
        past.Done[StoryTestChain.Arrival] = Now;
        past.Done[StoryTestChain.Lost] = Now;
        past.Done[StoryTestChain.Night] = Now;
        Assert.Equal(StoryTestChain.Drive, chain.Next(past)?.Id);
        var skipped = StoryChain.M("skipped", "Skipped", "", StoryTestChain.Id, "here", StoryTestChain.T1(E0, N0), [new TalkStep("x")], []);
        Assert.False(StoryRules.Reachable(past, chain.Resolve(StoryTestChain.Lost)!, chain, chain.Next(past)));
        Assert.False(StoryRules.Reachable(past, skipped, chain, chain.Next(past)));   // not in the chain at all
    }

    [Fact]
    public void A_call_is_over_once_the_mission_it_points_at_runs_and_not_before()
    {
        var (engine, chain) = TestChain();
        var p = new QuestsProgress();
        var call = engine.Resolve(StoryTestChain.Lost)!.Story!.Call!;
        Assert.False(engine.CallOver(p, call));
        // the mission before it, still in the player's copy when the phone rings: the call stands
        Assert.Null(engine.Start(p, StoryTestChain.Arrival, Now, given: true));
        Assert.False(engine.CallOver(p, call));
        p = new QuestsProgress();
        PlayArrival(engine, p);
        Assert.False(engine.CallOver(p, call));
        Assert.Null(engine.Start(p, StoryTestChain.Lost, Now, given: true));
        // as the server sends it, by its words
        Assert.True(engine.CallOver(p, new StoryCall(call.Cast, call.Line)));
        Assert.False(engine.CallOver(p, engine.Resolve(StoryTestChain.Night)!.Story!.Call!));
        // on a friend's attempt at that mission, the caller is there as well
        var helper = new QuestsProgress { Joined = new StoryJoin { Mission = StoryTestChain.Lost } };
        Assert.True(engine.CallOver(helper, call));
    }

    [Fact]
    public void The_main_chain_starts_with_the_prologues_first_mission()
    {
        Assert.Equal(StoryChain.MainId, StoryCatalog.Main.Id);
        Assert.Equal(StoryCast.P1, StoryCatalog.Main.Next(new QuestsProgress())?.Id);
    }
}
