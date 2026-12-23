using UnitSport.Occasions.Festivals.Furcon;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// An admin's changes to the convention's programme (#2342, the events page): laid over the schedule, never in it. The server, the wire and the page are
/// <c>--furcondashboard</c> and <c>tools/furcondashboardnetcheck.sh</c>.
/// </summary>
public class FurconOverridesTests
{
    private static int Index(Func<ProgrammeItem, bool> which) => Array.FindIndex(FurconProgramme.Items, i => which(i));
    private static readonly int Contest = Index(i => i.Activity == FurconActivity.DanceContest);
    private static readonly int Show = Index(i => i.Activity == FurconActivity.PuppetShow);
    private static readonly int Party = Index(i => i.Activity == FurconActivity.Party);
    private static readonly int Other = Index(i => StageEvents.Of(i) == null);
    private static ProgrammeItem Item(int i) => FurconProgramme.Items[i];

    [Fact]
    public void Nothing_changed_is_the_schedule_itself()
    {
        var o = new FurconOverrides();
        int[] scheduled = [Party, Other];
        Assert.Same(scheduled, o.Apply(scheduled));
        Assert.False(o.Step(scheduled, 100));
    }

    [Fact]
    public void A_started_event_leads_and_the_ballrooms_own_waits_while_the_rest_goes_on()
    {
        var o = new FurconOverrides();
        int[] scheduled = [Other, Party];
        o.Start(Item(Contest), 0);
        Assert.Equal([Contest, Other], o.Apply(scheduled));
        Assert.Equal([Other, Party], scheduled);   // the schedule is not touched
        o.End(StageEvent.Contest, scheduled);
        Assert.Equal([Other, Party], o.Apply(scheduled));
        Assert.False(o.Any);
    }

    [Fact]
    public void Ending_the_programmes_own_event_lasts_for_its_hours_only()
    {
        var o = new FurconOverrides();
        int[] scheduled = [Party, Other];
        o.End(StageEvent.Party, scheduled);
        Assert.Equal([Other], o.Apply(scheduled));
        Assert.True(o.Ended(Party));
        Assert.False(o.Step(scheduled, 1000));
        Assert.True(o.Step([Other], 2000));   // its hours are over
        Assert.False(o.Any);
        Assert.Equal([Party], o.Apply([Party]));   // the next evening has it again
    }

    [Fact]
    public void One_event_by_hand_at_a_time_and_it_ends_by_itself()
    {
        var o = new FurconOverrides();
        o.Start(Item(Contest), 0);
        o.Start(Item(Show), 10);
        Assert.Equal([Show], o.Apply([]));
        Assert.False(o.Step([], 10 + FurconOverrides.ForcedSeconds - 1));
        Assert.True(o.Step([], 10 + FurconOverrides.ForcedSeconds));
        Assert.Empty(o.Apply([]));
    }

    [Fact]
    public void The_programme_takes_its_event_over_when_its_own_hours_come()
    {
        var o = new FurconOverrides();
        o.Start(Item(Party), 0);
        Assert.True(o.Step([Party], 5));
        Assert.False(o.Any);
        Assert.Equal([Party], o.Apply([Party]));
        // ended in its hours and started again by hand: that one stays the admin's
        o.End(StageEvent.Party, [Party]);
        o.Start(Item(Party), 10);
        Assert.False(o.Step([Party], 11));
        Assert.Equal([Party], o.Apply([Party]));
    }

    [Fact]
    public void Clearing_brings_the_schedule_back()
    {
        var o = new FurconOverrides();
        o.End(StageEvent.Party, [Party]);
        o.Start(Item(Contest), 0);
        o.Clear();
        int[] scheduled = [Party, Other];
        Assert.Same(scheduled, o.Apply(scheduled));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Every_event_has_a_row_in_each_edition_and_the_next_one_goes_round(bool halloween)
    {
        for (int day = 1; day <= FurconProgramme.Days; day++)
            foreach (var e in new[] { StageEvent.Contest, StageEvent.Show, StageEvent.Party })
            {
                var row = StageEvents.RowOf(e, day, halloween)!;
                Assert.Equal(e, StageEvents.Of(row));
                Assert.True(FurconProgramme.InEdition(row, halloween));
            }
        Assert.Null(StageEvents.RowOf(StageEvent.Fireworks, 1, halloween));
        var first = StageEvents.NextOf(null, 1, 0, halloween);
        var seen = new List<ProgrammeItem> { first };
        for (var n = StageEvents.NextOf(first, 1, 0, halloween); n != first && seen.Count < 20; n = StageEvents.NextOf(n, 1, 0, halloween)) seen.Add(n);
        Assert.Equal(4, seen.Count);   // the party, the show, the contest, the end party
        Assert.Equal(first, StageEvents.NextOf(null, FurconProgramme.Days, 26, halloween));   // after the last of all
    }

    [Fact]
    public void A_row_says_how_it_stands()
    {
        var party = Item(Party);   // day 2, from 21:00
        Assert.Equal(EventPhase.Upcoming, FurconOverrides.PhaseOf(party, 2, 12, false, false));
        Assert.Equal(EventPhase.Running, FurconOverrides.PhaseOf(party, 2, 12, true, false));
        Assert.Equal(EventPhase.Ended, FurconOverrides.PhaseOf(party, 2, 22, false, true));
        Assert.Equal(EventPhase.Off, FurconOverrides.PhaseOf(party, 2, 22, false, false));
        Assert.Equal(EventPhase.Over, FurconOverrides.PhaseOf(party, 3, 12, false, false));
    }

    // ---- what is asked about first, and the contest and the music by hand ---------------------------------

    [Fact]
    public void A_round_with_entrants_or_a_crowd_is_asked_about()
    {
        var run = new ContestRun(1);
        Assert.Null(EventRules.Question(null, EventRules.Crowd - 1, "Ending it"));
        Assert.Contains("3 visitors", EventRules.Question(null, 3, "Ending it"));
        run.SignUp(1, "Ada", false, false, 0);
        Assert.Contains("1 entrant ", EventRules.Question(run, 0, "Ending it"));
    }

    [Fact]
    public void An_admin_closes_the_sign_ups_and_ends_a_turn()
    {
        var run = new ContestRun(1);
        Assert.Equal(ContestEvent.None, run.Begin(0));
        run.SignUp(1, "Ada", false, false, 0);
        run.SignUp(2, "Bo", false, false, 0);
        run.Begin(1);
        Assert.Equal(ContestPhase.Turn, run.Phase);
        var first = run.Current;
        run.EndTurn(2);
        Assert.Equal(ContestPhase.Turn, run.Phase);
        Assert.NotSame(first, run.Current);
        run.EndTurn(3);
        Assert.Equal(ContestPhase.Results, run.Phase);
        Assert.Equal(ContestEvent.None, run.EndTurn(4));
    }

    [Fact]
    public void Skipping_a_song_plays_the_queue_then_the_house()
    {
        var m = new StageMusic();
        static double Length(int id) => 60;
        Assert.False(m.Skip(0, 7, Length));
        m.Step(true, 0, double.NaN, 7, Length);
        m.Queue(9, 60);
        Assert.True(m.Skip(5, 7, Length));
        Assert.Equal(9, m.Song);
        Assert.Equal(5, m.Start);
        m.Skip(6, 7, Length);
        Assert.Equal((7, 6.0), (m.Song, m.Start));
    }
}
