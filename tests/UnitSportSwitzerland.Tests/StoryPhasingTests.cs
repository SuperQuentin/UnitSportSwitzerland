using System.Collections.Generic;
using System.Linq;
using UnitSport.Adventure;
using UnitSport.Adventure.Story;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Phasing and the story cast (#2483; src/Adventure/Story/StoryPhasing.cs and StoryCast.cs, linked in): whose phase a player
/// sees (host, joined member, stranger), the actors a phase shows on each step and at the next point, the cast between missions
/// by story and hour, a mission's actor hiding the home place, the escort's follower, and the table's own errors.
/// </summary>
public class StoryPhasingTests
{
    private const double E0 = 2_600_000, N0 = 1_200_000;
    private const long Lea = 10, Tom = 11, Stranger = 12;

    private static readonly StoryChain Chain = StoryTestChain.Make(E0, N0);
    private static QuestDef Mission(string id) => Chain.Missions.First(m => m.Id == id);

    private static List<PhasedActor> Attempt(string mission, int step, QuestsProgress? owner = null, double hour = 12)
    {
        var into = new List<PhasedActor>();
        StoryPhasing.Fill(into, Mission(mission), new QuestState { Step = step }, [], owner ?? new QuestsProgress(), hour, new HashSet<string>());
        return into;
    }

    private static List<PhasedActor> Waiting(QuestsProgress q, double hour = 12)
    {
        var into = new List<PhasedActor>();
        var next = Chain.Next(q) is { } n ? new[] { n } : [];
        StoryPhasing.Fill(into, null, null, next, q, hour, new HashSet<string>());
        return into;
    }

    private static IEnumerable<string> Missions(List<PhasedActor> set) => set.Where(a => !a.Home).Select(a => a.Key);

    [Fact]
    public void The_host_and_a_joined_member_share_the_hosts_phase_a_stranger_and_an_unjoined_party_member_do_not()
    {
        var attempts = new Dictionary<long, string> { [Lea] = StoryTestChain.Lost };
        var hostOf = new Dictionary<long, long>();
        Assert.Equal(Lea, StoryPhasing.PhaseHost(Lea, hostOf, attempts));
        Assert.Null(StoryPhasing.PhaseHost(Tom, hostOf, attempts));          // in Lea's party but not joined: his own
        Assert.Null(StoryPhasing.PhaseHost(Stranger, hostOf, attempts));
        hostOf[Tom] = Lea;                                                    // Tom joined Lea's attempt
        Assert.Equal(Lea, StoryPhasing.PhaseHost(Tom, hostOf, attempts));
        Assert.Null(StoryPhasing.PhaseHost(Stranger, hostOf, attempts));
        attempts.Remove(Lea);                                                 // the attempt closed: back to their own
        Assert.Null(StoryPhasing.PhaseHost(Tom, hostOf, attempts));
    }

    [Fact]
    public void A_stranger_never_gets_another_players_mission_actors()
    {
        // Lea on Lost and found's first step: Corinne and the tin at C
        var lea = Attempt(StoryTestChain.Lost, 0);
        Assert.Contains("story-test-2/corinne", Missions(lea));
        Assert.Contains("story-test-2/tin", Missions(lea));
        // a stranger whose next is Arrival: only Edith waiting at his own next point
        var stranger = Waiting(new QuestsProgress());
        Assert.Equal(["story-test-1/edith"], Missions(stranger));
        Assert.DoesNotContain(stranger, a => a.Mission == StoryTestChain.Lost);
        // a joined member sees what the host's phase shows (the service fills it from the host's attempt)
        Assert.True(StoryPhasing.Same(lea, Attempt(StoryTestChain.Lost, 0)));
    }

    [Fact]
    public void Actors_come_and_go_with_their_step_range()
    {
        Assert.Equal(["story-test-1/edith"], Missions(Attempt(StoryTestChain.Arrival, 0)));
        var step1 = Attempt(StoryTestChain.Arrival, 1);
        Assert.Equal(["story-test-1/heli"], Missions(step1));
        Assert.Equal(CastIdle.Circle, step1.Single(a => a.Key == "story-test-1/heli").Idle);
        Assert.Equal(["story-test-1/heli", "story-test-1/edith-b"], Missions(Attempt(StoryTestChain.Arrival, 2)));   // Edith again, in the cutscene (#2622)
        Assert.Contains("story-test-2/tin", Missions(Attempt(StoryTestChain.Lost, 1)));
        Assert.DoesNotContain("story-test-2/tin", Missions(Attempt(StoryTestChain.Lost, 2)));
        Assert.Equal(["story-test-2/corinne-b"], Missions(Attempt(StoryTestChain.Lost, 3)));
    }

    [Fact]
    public void A_cast_member_has_the_actor_of_the_step()
    {
        var chain = StoryTestChain.Make(0, 0);
        var arrival = chain.Missions.Single(m => m.Id == StoryTestChain.Arrival);
        Assert.Equal("story-test-1/edith", StoryPhasing.KeyOn(arrival, 0, "edith"));
        Assert.Null(StoryPhasing.KeyOn(arrival, 1, "edith"));
        Assert.Equal("story-test-1/edith-b", StoryPhasing.KeyOn(arrival, 2, "edith"));
        Assert.Null(StoryPhasing.KeyOn(arrival, 2, "corinne"));
    }

    [Fact]
    public void Waiting_actors_stand_at_the_next_point_only_before_the_start()
    {
        var q = new QuestsProgress();
        var edith = Waiting(q).Single(a => a.Cast == "edith");
        Assert.Equal("story-test-1/edith", edith.Key);
        Assert.Equal(StoryTestChain.T1(E0, N0), edith.At);
        q.Done[StoryTestChain.Arrival] = 1;
        q.Done[StoryTestChain.Lost] = 1;
        q.Flags[StoryTestChain.Flag] = "keep";
        // Night walk is next: Sepp waits at its start, and keeps his key into the attempt
        var sepp = Waiting(q).Single(a => a.Cast == "sepp" && !a.Home);
        Assert.Equal("story-test-3/sepp", sepp.Key);
        Assert.False(sepp.Follows);
        q.Flags[StoryTestChain.Flag] = "forget";
        Assert.DoesNotContain(Waiting(q), a => !a.Home);   // the branch not taken: nothing waits
    }

    [Fact]
    public void The_escorts_cast_follows_on_the_escort_step_only()
    {
        var walk = Attempt(StoryTestChain.Night, 0).Single(a => a.Cast == "sepp");
        Assert.True(walk.Follows);
        Assert.Equal("story-test-3/sepp", walk.Key);
        var talk = Attempt(StoryTestChain.Night, 1).Single(a => a.Cast == "sepp");
        Assert.False(talk.Follows);
        Assert.Equal(walk.Key, talk.Key);   // the same actor: the server keeps where it walked him
    }

    [Fact]
    public void The_cast_between_missions_goes_by_story_and_hour()
    {
        var q = new QuestsProgress();
        string? NoFlag(string _) => null;
        Assert.Equal(StoryCast.BeizTerrace, StoryCast.PlaceOf("anna", q.Done, NoFlag, 15)?.At);   // met on the terrace in the prologue
        Assert.Equal(StoryCast.ErnenHouse, StoryCast.PlaceOf("anna", q.Done, NoFlag, 10)?.At);    // at home in the morning
        Assert.Null(StoryCast.PlaceOf("anna", q.Done, NoFlag, 23));                                // indoors at night
        q.Done[StoryCast.P3] = 1;
        Assert.Equal(StoryCast.ErnenHouse, StoryCast.PlaceOf("anna", q.Done, NoFlag, 15)?.At);    // after P3 no longer on the terrace
        Assert.Null(StoryCast.PlaceOf("lina", q.Done, NoFlag, 12));                                // in Cologne: off the map
        var set = Waiting(new QuestsProgress(), 15);
        Assert.Contains(set, a => a.Key == "home/anna" && a.Idle == CastIdle.Sit && a.Home);
    }

    [Fact]
    public void A_mission_actor_hides_its_cast_members_home_place()
    {
        var set = Waiting(new QuestsProgress(), 12);
        Assert.Single(set, a => a.Cast == "edith");
        Assert.DoesNotContain(set, a => a.Key == "home/edith");
        // in Lost and found Corinne stands at C, not at her post in Brig
        var lost = Attempt(StoryTestChain.Lost, 0, hour: 10);
        Assert.Single(lost, a => a.Cast == "corinne");
        Assert.Contains(lost, a => a.Key == "home/edith");   // the others stay where the host's story has them
        foreach (var a in lost) Assert.Equal(1, lost.Count(b => b.Key == a.Key));
    }

    [Fact]
    public void Same_sees_a_change_of_actor_place_or_idle()
    {
        var a = Attempt(StoryTestChain.Lost, 0);
        var b = Attempt(StoryTestChain.Lost, 0);
        Assert.True(StoryPhasing.Same(a, b));
        b[0] = b[0] with { Idle = CastIdle.Sit };
        Assert.False(StoryPhasing.Same(a, b));
        Assert.False(StoryPhasing.Same(a, Attempt(StoryTestChain.Lost, 2)));
    }

    [Fact]
    public void The_follower_walks_near_runs_far_snaps_past_a_ride_and_stops_beside_the_host()
    {
        Assert.Equal((0.0, 0.0, 0.0), StoryPhasing.Follow(1.5, 1.5, 0.5));                 // within 2.5 m: stands
        var walk = StoryPhasing.Follow(6, 0, 0.5);
        Assert.Equal(StoryPhasing.WalkMps, walk.Speed);
        Assert.Equal(0.75, walk.East, 6);
        var run = StoryPhasing.Follow(0, 20, 0.5);
        Assert.Equal(StoryPhasing.RunMps, run.Speed);
        Assert.Equal(StoryPhasing.RunMps * 0.5, run.North, 6);
        var snap = StoryPhasing.Follow(300, 0, 0.5);
        Assert.Equal(0, snap.Speed);
        Assert.Equal(300 - StoryPhasing.KeepM, snap.East, 6);
        var close = StoryPhasing.Follow(3, 0, 0.5);                                        // never past the keep distance
        Assert.Equal(3 - StoryPhasing.KeepM, close.East, 6);
    }

    [Fact]
    public void The_cast_table_is_whole()
    {
        Assert.Empty(StoryCast.Problems());
        foreach (var id in new[] { "anna", "edith", "sepp", "corinne", "mirjam", "gisler", "remo", "lina", "filmlab", "ruppen-heli", "tin" })
            Assert.NotNull(StoryCast.Get(id));
        Assert.Equal(92, StoryCast.Get("anna")!.Age);
        Assert.Equal(64, StoryCast.Get("sepp")!.Age);
        Assert.Equal(78, StoryCast.Get("gisler")!.Age);
        Assert.Equal(35, StoryCast.Get("remo")!.Age);
        Assert.All(StoryCast.All, c => Assert.False(string.IsNullOrEmpty(c.VoiceId)));
        // every actor of the test chain names a cast entry (an unknown id shows nothing)
        foreach (var m in Chain.Missions)
            foreach (var a in m.Story!.Actors) Assert.NotNull(StoryCast.Get(a.Cast));
    }
}
