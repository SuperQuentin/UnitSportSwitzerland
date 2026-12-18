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
            return new ReliefTrip(3, 4096 * 10 + k, "R3", "Vevey", 1, names[1], "3", until, names[until], dep, arrive[until],
                GlobalPos.FromLv95(Station.E + 50, Station.N, 0));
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
    public void TheDepartureIsShownRelativeOnly()
    {
        // the timetable's clock runs at the real pace, the sky's day is compressed: never a wall-clock time
        Assert.DoesNotContain(":", Relief.Service(Relief.CardOf(Station, Day, 1000, new Lines(1400), new())!.Trip!));
        Assert.Equal("leaves in 6 min", Relief.LeavesIn(400));
        Assert.Equal("leaves now", Relief.LeavesIn(59));
        Assert.Equal("leaves now", Relief.LeavesIn(-20));
    }

    [Fact]
    public void TheServerTakesOnlyACardTheGiverOffersNow()
    {
        var lines = new Lines(1400, 1000 + 5 * 3600);
        var scratch = new List<ReliefTrip>();
        var card = Relief.CardOf(Station, Day, 1000, lines, scratch)!;
        Assert.True(Relief.Offered(card.Id, Station, 1000, lines, scratch));
        // the dialogue stood open: still taken a minute before the departure, not after
        Assert.True(Relief.Offered(card.Id, Station, 1400 - Relief.AcceptMinS, lines, scratch));
        Assert.False(Relief.Offered(card.Id, Station, 1400 - Relief.AcceptMinS + 1, lines, scratch));
        // a trip the lines hold, five hours ahead: a made-up id
        var far = Relief.Resolve($"{Postkarte.Prefix}{Day}:{Relief.Tag}3.{4096 * 10 + 1}.1.3:{Station.Id}", lines, Givers);
        Assert.NotNull(far);
        Assert.False(Relief.Offered(far!.Id, Station, 1000, lines, scratch));
        // the right trip with a far stop for more pay, a second spelling, another giver's name
        int until = card.Trip!.Until;
        Assert.False(Relief.Offered(card.Id.Replace($".1.{until}:", ".1.8:"), Station, 1000, lines, scratch));
        Assert.False(Relief.TryParse(card.Id.Replace($".{card.Trip.Trip}.", $".+{card.Trip.Trip}."), out _, out _, out _, out _, out _, out _));
        Assert.False(Relief.Offered(card.Id.Replace($".{card.Trip.Trip}.", $".0{card.Trip.Trip}."), Station, 1000, lines, scratch));
        var warden = Givers.All.First(g => g.Kind == GiverKind.HutWarden);
        Assert.False(Relief.Offered(card.Id, warden, 1000, lines, scratch));
        // a trip someone holds is on offer to nobody
        lines.Taken.Add(card.Trip.Trip);
        Assert.False(Relief.Offered(card.Id, Station, 1000, lines, scratch));
    }

    [Fact]
    public void ADrivenTripPaysOnlyItsOwnTakenHoldDrivenToTheCardsStop()
    {
        var card = Relief.CardOf(Station, Day, 1000, new Lines(1400), new())!;
        var t = card.Trip!;
        const long peer = 7;
        var hold = new ReliefHold(peer, card.Id, true);
        double there = t.ArriveAt + 20;
        Assert.Equal(Relief.Pay(card.Chf, 90, true), Relief.Settle(t, card.Chf, card.Id, peer, hold, t.Until, 90, there, out var why));
        Assert.Null(why);
        // a forged sheet: no hold, another's hold, another card's, a hold never taken, a sheet sooner than the train could be there
        Assert.Equal(0, Relief.Settle(t, card.Chf, card.Id, peer, null, t.Until, 100, there, out why));
        Assert.Equal(0, Relief.Settle(t, card.Chf, card.Id, peer, hold with { Peer = 8 }, t.Until, 100, there, out why));
        Assert.Equal(0, Relief.Settle(t, card.Chf, card.Id, peer, hold with { Card = "pk:other" }, t.Until, 100, there, out why));
        Assert.Equal(0, Relief.Settle(t, card.Chf, card.Id, peer, hold with { Taken = false }, t.Until, 100, there, out why));
        Assert.Equal(0, Relief.Settle(t, card.Chf, card.Id, peer, hold, t.Until, 100, t.DepartAt + 30, out why));
        Assert.Equal("the sheet came before the train could be there", why);
        Assert.Equal(Relief.Pay(card.Chf, 100, true), Relief.Settle(t, card.Chf, card.Id, peer, hold, t.Until, 100, t.ArriveAt - Relief.EarlyS, out _));
        // a route loaded short of the card's stop, or a service ended early: unpaid
        Assert.Equal(0, Relief.Settle(t, card.Chf, card.Id, peer, hold, t.Until - 1, 100, there, out why));
        Assert.Equal("the trip ended before the card's stop", why);
        Assert.Equal(0, Relief.Settle(t, card.Chf, card.Id, peer, hold, -1, 100, there, out _));
    }

    [Fact]
    public void AHoldThatLapsedBarsItsHolderFromTheTripNotOthers()
    {
        var lapses = new ReliefLapses();
        lapses.Lapsed(3, 40960, 7, 1490);
        // the take was on its way when the hold lapsed: refused, the substitute drives
        Assert.True(lapses.Bars(3, 40960, 7, 1491));
        Assert.False(lapses.Bars(3, 40960, 8, 1491));
        Assert.False(lapses.Bars(3, 40961, 7, 1491));
        // long after, the trip is over or anyone's again; the old entry goes at the next lapse
        Assert.False(lapses.Bars(3, 40960, 7, 1490 + ReliefLapses.KeepS + 1));
        lapses.Lapsed(4, 1, 9, 1490 + ReliefLapses.KeepS + 1);
        Assert.Equal(1, lapses.Count);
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
