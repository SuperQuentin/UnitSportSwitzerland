using UnitSport.Adventure;
using UnitSport.Adventure.Errands;
using UnitSport.Adventure.Places;
using UnitSport.Core;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The relief driver card (#2394): which trip a station master offers, its id, the hold's window, the pay from the rating.</summary>
public class ReliefDriverTests
{
    private static readonly GiverCatalogue Givers = GiverCatalogue.Fixture();
    private static readonly Giver Station = Givers.All.First(g => g.Kind == GiverKind.StationMaster);
    private const int Day = 20261216;

    /// <summary>A fixture line's trips leaving the station master's platform at the given times, 6 min between stops.</summary>
    private sealed class Lines(params double[] departures) : IReliefTimetable
    {
        public readonly HashSet<long> Taken = new();

        private ReliefTrip At(int k, int until = -1)
        {
            double dep = departures[k];
            double[] arrive = Enumerable.Range(0, 9).Select(s => dep + (s - 1) * 360.0).ToArray();
            if (until < 0) until = Relief.UntilOf(1, dep, arrive);
            string[] names = { "Renens", "Lausanne", "Pully", "Lutry", "Villette", "Cully", "Epesses", "Rivaz", "Vevey" };
            return new ReliefTrip(3, 4096 * 10 + k, "R3", "Vevey", 1, names[1], "3", until, names[until], dep, arrive[until], "14:32",
                Station.E + 50, Station.N);
        }

        public void Leaving(GlobalPos at, double reachM, double from, double to, List<ReliefTrip> into)
        {
            if (at.HorizontalDistanceTo(Station.Pos) > reachM) return;
            for (int k = 0; k < departures.Length; k++)
                if (departures[k] >= from && departures[k] <= to && !Taken.Contains(4096 * 10 + k)) into.Add(At(k));
        }

        public ReliefTrip? Trip(int line, long trip, int from, int until)
        {
            int k = (int)(trip - 4096 * 10);
            return line == 3 && from == 1 && k >= 0 && k < departures.Length ? At(k, until) : null;
        }
    }

    [Fact]
    public void AStationMasterOffersTheSoonestTripLeavingInFourToFifteenMinutes()
    {
        var lines = new Lines(1000 + 120, 1000 + 400, 1000 + 700, 1000 + 1200);
        var card = Relief.CardOf(Station, Day, 1000, lines, new())!;
        Assert.NotNull(card);
        Assert.Equal(CardTemplate.ReliefDriver, card.Template);
        Assert.Equal(1400, card.Trip!.DepartAt);   // 2 min ahead is too soon, 20 min too far: the 6:40 one
        Assert.Contains("R3 to Vevey", card.Quest.Title);
        Assert.Contains("Lausanne, track 3", card.Quest.Blurb);
        // it is a Postkarte (the same machinery takes, sweeps and settles it), given, not offered by the log
        Assert.True(Postkarte.IsCard(card.Id));
        Assert.Equal(QuestStart.Given, card.Quest.Start);
        // another giver has none; a trip someone holds is not offered: the next one is
        Assert.Null(Relief.CardOf(Givers.All.First(g => g.Kind == GiverKind.HutWarden), Day, 1000, lines, new()));
        lines.Taken.Add(card.Trip.Trip);
        Assert.Equal(1700, Relief.CardOf(Station, Day, 1000, lines, new())!.Trip!.DepartAt);
        Assert.Null(Relief.CardOf(Station, Day, 5000, lines, new()));
    }

    [Fact]
    public void TheIdRebuildsTheCard()
    {
        var lines = new Lines(1400);
        var card = Relief.CardOf(Station, Day, 1000, lines, new())!;
        Assert.True(Relief.TryParse(card.Id, out int day, out int line, out long trip, out int from, out int until, out string giver));
        Assert.Equal((Day, 3, card.Trip!.Trip, 1, card.Trip.Until, Station.Id), (day, line, trip, from, until, giver));
        Assert.Equal(Day, Postkarte.DayOf(card.Id));
        // after the departure too: a card being driven still resolves
        var again = Relief.Resolve(card.Id, lines, Givers)!;
        Assert.Equal((card.Id, card.Hash, card.Chf, card.Quest.Title), (again.Id, again.Hash, again.Chf, again.Quest.Title));
        var source = new PostkarteSource(() => Givers, () => PoiCatalogue.Fixture(), () => Adventure.Navigation.TravelRules.Default, () => Day) { Relief = lines };
        Assert.Equal(card.Id, source.Find(card.Id)?.Id);
        Assert.Equal(card.Id, source.ReliefCard(Station, Day, 1000)?.Id);
        // a daily card's id is not a relief card's, and a malformed one is neither
        Assert.False(Relief.IsRelief(Postkarte.IdOf(Day, 10, 20, 3)));
        Assert.False(Relief.IsRelief("pk:20261216:R.3.x.1.2:giver:station:1"));
        Assert.False(Relief.IsRelief("pk:20261216:R.3.5.4.2:giver:station:1"));   // handed back before it is taken
        Assert.False(Postkarte.TryParse(card.Id, out _, out _, out _, out _));
        Assert.Null(Relief.Resolve(card.Id, null, Givers));
    }

    [Fact]
    public void TheTripEndsWithinHalfAnHourAtTheNextStopAtLeast()
    {
        // stops 6 min apart from the departure at stop 1: 30 min reaches stop 6
        double[] arrive = Enumerable.Range(0, 9).Select(s => (s - 1) * 360.0).ToArray();
        Assert.Equal(6, Relief.UntilOf(1, 0, arrive));
        // a long first leg: the next stop all the same
        Assert.Equal(2, Relief.UntilOf(1, 0, new double[] { -60, 0, 4000, 5000 }));
        // the line's end within the half hour
        Assert.Equal(3, Relief.UntilOf(1, 0, new double[] { -60, 0, 600, 1200 }));
    }

    [Fact]
    public void TheHoldWaitsThroughTheGraceAndTakingClosesAMinuteBefore()
    {
        var t = new Lines(1400).Trip(3, 4096 * 10, 1, 5)!;
        Assert.Equal(1400 + Relief.GraceS, Relief.HeldUntil(t));
        Assert.True(Relief.StillTakeable(t, 1400 - 60));
        Assert.False(Relief.StillTakeable(t, 1400 - 59));
    }

    [Fact]
    public void ThePayIsTheBaseTimesTheRatingAndNothingForATripEndedEarly()
    {
        Assert.Equal(40, Relief.Base(2));     // the floor
        Assert.Equal(120, Relief.Base(30));   // 30 + 90
        Assert.Equal(180, Relief.Base(90));   // the ceiling
        Assert.Equal(120, Relief.Pay(120, 100, true));
        Assert.Equal(105, Relief.Pay(120, 86, true));   // 103.2 -> 105
        Assert.Equal(0, Relief.Pay(120, 0, true));
        Assert.Equal(0, Relief.Pay(120, 95, false));
        // the card's line says the cash follows the rating; the quest's fixed reward is the reputation alone
        var card = Relief.CardOf(Station, Day, 1000, new Lines(1400), new())!;
        Assert.StartsWith("Up to CHF ", ErrandLines.Reward(card));
        Assert.DoesNotContain(card.Quest.Rewards, r => r is Cash);
        Assert.Contains(card.Quest.Rewards, r => r is Unlock { Kind: "rep" });
    }

    [Fact]
    public void TheStepAdvancesOnlyOnItsTripDrivenToTheEnd()
    {
        var card = Relief.CardOf(Station, Day, 1000, new Lines(1400), new())!;
        var step = Assert.IsType<ReliefDriveStep>(Assert.Single(card.Quest.Steps));
        long trip = card.Trip!.Trip;
        Assert.True(step.Matches(new TrainTripDriven(1, "k", 3, trip, 80, true)));
        Assert.False(step.Matches(new TrainTripDriven(1, "k", 3, trip, 80, false)));
        Assert.False(step.Matches(new TrainTripDriven(1, "k", 3, trip + 1, 80, true)));
        Assert.False(step.Matches(new TrainTripDriven(1, "k", 4, trip, 80, true)));
        Assert.Equal("errands", step.Plan);
        Assert.Equal("Lausanne, track 3", ((AreaTarget)step.Target!).Name);
    }

    [Fact]
    public void TheClockReadsTheSkyHour()
    {
        Assert.Equal("14:32", Relief.ClockOf(14 + 32 / 60.0));
        Assert.Equal("00:05", Relief.ClockOf(24 + 5 / 60.0));
        Assert.Equal("23:59", Relief.ClockOf(-1 / 60.0));
    }
    [Fact]
    public void ARunBeforeTheTimetablesOriginKeepsItsNegativeKey()
    {
        // a clock that started recently puts today's trips at repeat -1 (#2394: the offline check's card was R.6.-4096...)
        foreach (var run in new[] { new UnitSport.World.BusRun(0, -1), new UnitSport.World.BusRun(5, -1), new UnitSport.World.BusRun(4095, -3),
                     new UnitSport.World.BusRun(0, 0), new UnitSport.World.BusRun(7, 12) })
            Assert.Equal(run, UnitSport.World.BusRun.FromKey(run.Key));
        string id = $"{Postkarte.Prefix}{Day}:{Relief.Tag}6.-4091.3.7:giver:station:abc";
        Assert.True(Relief.TryParse(id, out _, out int line, out long trip, out int from, out int until, out string giver));
        Assert.Equal((6, -4091L, 3, 7, "giver:station:abc"), (line, trip, from, until, giver));
    }
}
