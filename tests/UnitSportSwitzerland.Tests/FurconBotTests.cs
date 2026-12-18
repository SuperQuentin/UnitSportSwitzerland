using UnitSport.Occasions.Festivals;
using UnitSport.Occasions.Festivals.Furcon;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// The convention's bots (#2342, phase 6): their head count and errands follow the programme, and the rules that keep them the crowd and never the winners
/// hold: never paid, never placed or given a rosette, half a vote, never open a meet or take a table, never the last places of a contest or a meet. Pure rules;
/// the walk, the seats and the wire are <c>--furconbots</c> and <c>tools/furconbotsnetcheck.sh</c>.
/// </summary>
public class FurconBotTests
{
    private static List<ProgrammeItem> At(int day, double hour, bool halloween = false) => FurconProgramme.Now(day, hour, halloween).ToList();

    private static readonly IReadOnlySet<string> NoneDone = new HashSet<string>();

    private static BotErrand Errand(int n, int round, List<ProgrammeItem> now, float heat = 0, bool suit = true, IReadOnlyList<int>? meets = null, int entries = 0, IReadOnlySet<string>? done = null) =>
        FurconBotRules.ErrandFor(new ErrandContext(now, false, 12, n, round, suit, heat, done ?? NoneDone, meets ?? [], entries));

    // ---- the dance floor ------------------------------------------------------------------------------------

    [Theory]
    [InlineData(9f, 7f, 0)]
    [InlineData(9f, 7f, 1)]
    [InlineData(9f, 4.5f, 3)]
    [InlineData(4f, 4f, 2)]
    public void Every_dancer_stands_on_the_dance_floor_and_apart_from_the_others(float w, float d, int turns)
    {
        const float cx = 12.5f, cz = -8f;
        float hx = (turns % 2 == 0 ? w : d) / 2, hz = (turns % 2 == 0 ? d : w) / 2;   // a quarter turn swaps the sides
        var spots = Enumerable.Range(1, 200).Select(n => FurconBotRules.DanceSpot(n, cx, cz, w, d, turns)).ToList();
        float reach = FurconBotRules.DanceArrive;   // a bot stops this near its spot: still on the floor
        Assert.All(spots, s => Assert.True(Math.Abs(s.X - cx) + reach <= hx && Math.Abs(s.Z - cz) + reach <= hz, $"({s.X}, {s.Z}) is off a {w} x {d} floor turned {turns}"));
        int room = Math.Min(FurconBotRules.Peak, (1 + (int)((w - 1.4f) / 1.2f)) * (1 + (int)((d - 1.4f) / 1.2f)));
        for (int i = 0; i < room; i++)
            for (int j = i + 1; j < room; j++)
                Assert.True(MathF.Sqrt(MathF.Pow(spots[i].X - spots[j].X, 2) + MathF.Pow(spots[i].Z - spots[j].Z, 2)) > 0.8f, $"dancers {i + 1} and {j + 1} share a spot");
    }

    [Fact]
    public void A_dancer_faces_the_stage_within_a_quarter_radian_and_the_crowd_is_not_in_ranks()
    {
        var turns = Enumerable.Range(-5, 400).Select(FurconBotRules.DanceTurn).ToList();
        Assert.All(turns, t => Assert.InRange(t, -0.2501f, 0.2501f));
        Assert.True(turns.Distinct().Count() >= 9, "the dancers' turns are all alike");
        Assert.Equal(FurconBotRules.DanceTurn(int.MaxValue), FurconBotRules.DanceTurn(int.MaxValue));
        Assert.InRange(FurconBotRules.DanceTurn(int.MinValue), -0.2501f, 0.2501f);
    }

    // ---- how many ----------------------------------------------------------------------------------------

    [Fact]
    public void The_crowd_is_thirty_at_the_contest_the_show_and_the_parties_and_a_few_at_night()
    {
        Assert.Equal(30, FurconBotRules.Population(At(4, 16), 100));   // the dance contest
        Assert.Equal(30, FurconBotRules.Population(At(3, 20.5), 100));   // the puppet show
        Assert.Equal(30, FurconBotRules.Population(At(2, 22), 100));   // the dance party
        Assert.Equal(FurconBotRules.Night, FurconBotRules.Population(At(2, 4), 100));
        Assert.True(FurconBotRules.Population(At(2, 11), 100) is > FurconBotRules.Night and < 30, "a lounge and walk morning is in between");
    }

    [Fact]
    public void The_crowd_never_passes_the_budget_or_thirty()
    {
        Assert.Equal(12, FurconBotRules.Population(At(4, 16), 12));
        Assert.Equal(0, FurconBotRules.Population(At(4, 16), 0));
        Assert.Equal(30, FurconBotRules.Population(At(4, 16), 500));
    }

    [Fact]
    public void Most_bots_wear_a_suit_and_a_fifth_dress_plainly()
    {
        int suited = Enumerable.Range(1, 100).Count(FurconBotRules.Suited);
        Assert.Equal(80, suited);
    }

    // ---- where they go -----------------------------------------------------------------------------------

    [Fact]
    public void The_thirty_spread_over_several_activities_at_the_contest_and_some_enter_it()
    {
        var now = At(4, 16);
        var kinds = Enumerable.Range(1, 30).Select(n => Errand(n, 1, now).Kind).ToList();
        Assert.True(kinds.Distinct().Count() >= 4, string.Join(",", kinds.Distinct()));
        Assert.Contains(BotErrandKind.Audience, kinds);
        Assert.Contains(BotErrandKind.Contest, kinds);
        Assert.DoesNotContain(BotErrandKind.Walk, kinds);
    }

    [Fact]
    public void The_same_bot_in_the_same_moment_always_picks_the_same()
    {
        var now = At(2, 21.5);
        for (int n = 1; n <= 30; n++) Assert.Equal(Errand(n, 3, now), Errand(n, 3, now));
    }

    [Fact]
    public void A_party_sends_the_floor_to_the_ballroom_and_a_meal_to_the_dining_hall()
    {
        Assert.Contains(Enumerable.Range(1, 30).Select(n => Errand(n, 1, At(4, 22))), e => e.Kind == BotErrandKind.Dance && e.Place == FurconPlace.Ballroom);
        Assert.Contains(Enumerable.Range(1, 30).Select(n => Errand(n, 1, At(2, 19))), e => e.Kind == BotErrandKind.Meal && e.Place == FurconPlace.Dining);
        Assert.Contains(Enumerable.Range(1, 30).Select(n => Errand(n, 1, At(3, 22))), e => e.Kind == BotErrandKind.Drink && e.Place == FurconPlace.Bar && e.Index < DrinkRules.FreeCount);
    }

    [Fact]
    public void One_bot_in_three_eats_in_the_hostels_canteen_and_some_sit_in_the_conference_rooms()
    {
        var meals = Enumerable.Range(1, 60).Select(n => (n, Errand(n, 1, At(2, 12.5)))).Where(x => x.Item2.Kind == BotErrandKind.Meal).ToList();
        Assert.Contains(meals, m => m.Item2.Place == FurconPlace.HostelCanteen);
        Assert.Contains(meals, m => m.Item2.Place == FurconPlace.Dining);
        Assert.All(meals, m => Assert.Equal(FurconBotRules.MealAt(m.n), m.Item2.Place));
        var rests = Enumerable.Range(1, 200).Select(n => Errand(n, 1, At(2, 11)).Place).ToHashSet();
        Assert.Contains(FurconPlace.Conference, rests);
        Assert.Contains(FurconPlace.HostelConference, rests);
    }

    [Fact]
    public void A_bot_only_orders_an_alcohol_free_drink()
    {
        foreach (int n in Enumerable.Range(1, 60))
            foreach (var e in Enumerable.Range(1, 5).Select(r => Errand(n, r, At(3, 22.5))).Where(e => e.Kind == BotErrandKind.Drink))
                Assert.False(DrinkRules.Menu[e.Index].Alcoholic);
    }

    [Fact]
    public void Nobody_is_sent_to_the_pool()
    {
        foreach (var hour in new[] { 15.5, 16.5 })
            foreach (int day in new[] { 2, 3 })
                for (int n = 1; n <= 40; n++)
                    for (int round = 1; round <= 6; round++)
                    {
                        var e = Errand(n, round, At(day, hour));
                        Assert.NotEqual(FurconPlace.Pool, e.Place);
                    }
    }

    [Fact]
    public void A_hot_suit_mostly_goes_to_a_lounge_and_a_plain_guest_never_does()
    {
        var night = At(2, 3);   // nothing on
        int lounge = Enumerable.Range(1, 40).Count(n => Errand(n, 1, night, heat: 0.9f, suit: true).Kind == BotErrandKind.Lounge);
        Assert.True(lounge >= 15, $"a hot suit mostly cools down ({lounge} of 40)");
        for (int n = 1; n <= 40; n++)
            for (int round = 1; round <= 5; round++)
                Assert.NotEqual(BotErrandKind.Lounge, Errand(n, round, At(2, 12), heat: 0.9f, suit: false).Kind);
        // a cool suit is not sent to cool down at night
        Assert.True(Enumerable.Range(1, 40).Count(n => Errand(n, 1, night, heat: 0f, suit: true).Kind == BotErrandKind.Lounge) == 0);
    }

    [Fact]
    public void The_dealers_den_sends_bots_to_browse_a_stall_with_goods()
    {
        var browse = Enumerable.Range(1, 40).Select(n => Errand(n, 1, At(2, 15))).Where(e => e.Kind == BotErrandKind.Browse).ToList();
        Assert.NotEmpty(browse);
        Assert.All(browse, e => Assert.InRange(e.Index, 0, 4));
    }

    [Fact]
    public void A_visitors_meet_draws_bots_and_a_full_one_does_not()
    {
        var withMeet = Enumerable.Range(1, 40).Select(n => Errand(n, 1, At(2, 12), meets: [7])).Where(e => e.Kind == BotErrandKind.Meet).ToList();
        Assert.NotEmpty(withMeet);
        Assert.All(withMeet, e => Assert.Equal(7, e.Index));
        Assert.DoesNotContain(Enumerable.Range(1, 40).Select(n => Errand(n, 1, At(2, 12), meets: [])), e => e.Kind == BotErrandKind.Meet);
    }

    [Fact]
    public void A_meal_is_had_once_a_window()
    {
        var now = At(2, 19);
        var meal = Enumerable.Range(1, 30).Select(n => (n, e: Errand(n, 1, now))).First(x => x.e.Kind == BotErrandKind.Meal);
        var done = new HashSet<string> { meal.e.Key };
        for (int round = 1; round < 30; round++) Assert.NotEqual(meal.e.Key, Errand(meal.n, round, now, done: done).Key);
    }

    // ---- never the winners, never paid -----------------------------------------------------------------------

    private static ContestRun Round(params (long Peer, bool Bot)[] entrants)
    {
        var run = new ContestRun(7);
        foreach (var (peer, bot) in entrants) Assert.Null(run.SignUp(peer, bot ? "Bot" : "Human", bot, suit: true, 0));
        return run;
    }

    /// <summary>Plays a whole round: <paramref name="voters"/> cheer every dancer but themselves, in order, one clock tick a second.</summary>
    private static ContestRun Play(ContestRun run, Func<Contestant, IEnumerable<(long Voter, bool Bot)>> voters)
    {
        double now = ContestRules.SignUpSeconds + 1;
        run.Update(now);
        int guard = 0;
        while (run.Phase == ContestPhase.Turn && guard++ < 100)
        {
            now += 1;
            foreach (var (v, bot) in voters(run.Current!)) run.Cheer(v, bot, now);
            now += ContestRules.TurnSeconds + ContestRules.BreakSeconds;
            run.Update(now);
        }
        Assert.Equal(ContestPhase.Results, run.Phase);
        return run;
    }

    [Fact]
    public void A_bot_never_wins_the_contest_even_with_more_cheers_than_a_human()
    {
        // one human, two bots; the bots are cheered by many visitors, the human by one
        var run = Round((1, false), (-1001, true), (-1002, true));
        var visitors = Enumerable.Range(10, 8).Select(i => ((long)i, false)).ToArray();
        Play(run, dancer => dancer.Bot ? visitors : [(visitors[0].Item1, false)]);
        var human = run.Contestants.Single(c => !c.Bot);
        var bots = run.Contestants.Where(c => c.Bot).ToList();
        Assert.All(bots, b => Assert.True(b.Score > human.Score, "the bots out-scored the human"));
        Assert.Equal(1, human.Place);
        Assert.All(bots, b => Assert.Equal(0, b.Place));
        Assert.Equal(ContestRules.PlaceBatzen[0], ContestRun.Prize(human, false));
        Assert.All(bots, b => Assert.Equal(0, ContestRun.Prize(b, true)));
    }

    [Fact]
    public void A_bot_takes_no_rosette_and_no_spookiest_suit()
    {
        var run = Round((1, false), (-1001, true));
        Play(run, dancer => dancer.Bot ? [(10L, false), (11L, false), (12L, false)] : [(10L, false)]);
        Assert.All(run.Contestants.Where(c => c.Bot), b => { Assert.Equal(0, b.Place); Assert.False(b.Spookiest); });
        // only the human can be the spookiest suit
        Assert.True(run.Contestants.Count(c => c.Spookiest) <= 1);
        Assert.DoesNotContain(run.Contestants, c => c.Bot && c.Spookiest);
    }

    [Fact]
    public void A_bots_vote_weighs_half_a_visitors()
    {
        Assert.Equal(1.0, ContestRules.CheerWeight(false));
        Assert.Equal(0.5, ContestRules.CheerWeight(true));
        var run = Round((1, false), (2, false));
        run.Update(ContestRules.SignUpSeconds + 1);
        double now = ContestRules.SignUpSeconds + 2;
        var dancer = run.Current!;
        Assert.Null(run.Cheer(-1001, true, now));
        Assert.Equal(0.5, dancer.Cheers);
        Assert.Null(run.Cheer(-1002, true, now));
        Assert.Null(run.Cheer(99, false, now));
        Assert.Equal(2.0, dancer.Cheers);
        Assert.Equal("You have cheered for this dancer.", run.Cheer(99, false, now));
    }

    [Fact]
    public void Bots_never_fill_the_last_places_of_a_contest()
    {
        var run = new ContestRun(1);
        for (int i = 1; i <= ContestRules.MaxBotContestants; i++) Assert.Null(run.SignUp(-1000 - i, "Bot", true, true, 0));
        Assert.Equal("The last places are for visitors.", run.SignUp(-2000, "Bot", true, true, 0));
        // the places left are the visitors'
        Assert.Null(run.SignUp(1, "Mira", false, true, 0));
        Assert.Null(run.SignUp(2, "Nico", false, true, 0));
        Assert.Equal("The list is full.", run.SignUp(3, "Late", false, true, 0));
        Assert.Equal(ContestRules.MaxContestants, run.Contestants.Count);
        Assert.Equal(2, ContestRules.BotReserve);
    }

    [Fact]
    public void A_bot_never_opens_a_meet_and_leaves_the_last_places_of_one_to_visitors()
    {
        var board = new MeetBoard();
        Assert.NotNull(board.Open(-1001, "Bot", 0, 0, 0, 12, 0, out var none));
        Assert.Null(none);
        Assert.Empty(board.All);
        Assert.Null(board.Open(1, "Mira", 0, 0, 0, 12, 0, out var meet));
        // bots fill places until only the reserve is left
        int bots = 0;
        for (long b = -1001; b > -1100; b--)
            if (board.Join(b, meet!.Id, bot: true) == null) bots++;
        Assert.Equal(MeetRules.MaxJoined - MeetRules.BotReserve - 1, bots);
        Assert.Equal(MeetRules.MaxJoined - MeetRules.BotReserve, meet!.Attending);
        // a visitor still gets in, twice
        Assert.Null(board.Join(2, meet.Id));
        Assert.Null(board.Join(3, meet.Id));
        Assert.Equal("That meet is full.", board.Join(4, meet.Id));
    }

    private sealed class Hall : IDenWorld
    {
        public bool Open => true;
        public bool Active(long peer) => true;   // even a bot "adventures" here: the rule must hold on its own
        public bool Near(long peer, int table) => true;
        public FestivalInstance? Wallet(long peer) => new() { Festival = "furcon", Batzen = 100 };
        public FurconBook? Book(long peer) => new();
    }

    [Fact]
    public void A_bot_never_rents_a_table_of_the_dealers_den()
    {
        var keeper = new DenKeeper(new Hall());
        Assert.Equal("Only a visitor rents a table.", keeper.Claim(-1001, "Bot", 0));
        Assert.All(keeper.Tables, t => Assert.False(t.Claimed));
        Assert.Null(keeper.Claim(1, "Mira", 0));
    }

    [Fact]
    public void A_bot_has_no_wallet_to_pay_or_be_paid_through_the_rules()
    {
        // the den's buy and the contest's prize both start from a peer id above zero; a bot's is below
        Assert.Equal(0, ContestRun.Prize(new Contestant { Peer = -1001, Bot = true, Place = 1, Spookiest = true }, true));
    }

    // ---- the distances ------------------------------------------------------------------------------------

    [Fact]
    public void Bots_appear_far_from_a_visitor_and_go_only_out_of_sight()
    {
        Assert.False(FurconBotRules.CanAppear(30));
        Assert.True(FurconBotRules.CanAppear(FurconBotRules.SpawnDistance));
        Assert.False(FurconBotRules.CanVanish(40));
        Assert.True(FurconBotRules.CanVanish(FurconBotRules.HideDistance + 1));
        Assert.True(FurconBotRules.HideDistance > FurconBotRules.SpawnDistance);
    }

    [Fact]
    public void A_crowd_arrives_a_few_at_a_time()
    {
        Assert.InRange(FurconBotRules.PerStep, 1, 3);
    }
}
