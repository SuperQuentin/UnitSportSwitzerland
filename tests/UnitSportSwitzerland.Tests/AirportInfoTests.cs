using UnitSport.Airports.Flights;
using UnitSport.Airports.Info;
using UnitSport.Airports.Terminal;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>Airport information (#2608): signs that lead, boards and announcements that are the same for everybody.</summary>
public class AirportInfoTests
{
    private static WayPlan Ways(TerminalInput input) => new(TerminalPlanner.Plan(input, out _)!);

    public static IEnumerable<object[]> RealOnes() => TerminalPlanTests.RealOnes();

    private static (int Trips, List<string> Lost) WalkAll(WayPlan ways)
    {
        int trips = 0;
        var lost = new List<string>();
        foreach (var (level, at, from) in ways.Starts())
            foreach (var t in ways.Targets.Where(t => WayPlan.Wanted(from, t, ways.LandAt(level, at))))
            {
                trips++;
                var trip = WayReader.Find(ways, level, at, t.Id);
                if (!trip.Found) lost.Add($"{from} {at} to {t.Kind} {t.Ref}: {trip.Why}");
            }
        return (trips, lost);
    }

    [Theory]
    [MemberData(nameof(RealOnes))]
    public void WhoOnlyReadsTheSignsFindsEveryGateAndTheStreet(string name)
    {
        var ways = new WayPlan(PlannedTerminals.Sample(name));
        var (trips, lost) = WalkAll(ways);
        Assert.True(lost.Count == 0, $"{name}: {lost.Count} of {trips} lost: {string.Join("; ", lost.Take(5))}");
        // every gate from every way in, and the street from every gate
        int streets = ways.Starts().Count(s => s.From == WayKind.Exit), doors = ways.Plan.Gates.Count(g => g.Door >= 0);
        Assert.True(streets > 0 && doors > 0);
        Assert.Equal(ways.Plan.Gates.Where(g => g.Door >= 0).Select(g => g.Ref).Distinct().Count(), ways.Targets.Count(t => t.Kind == WayKind.Gate));
        Assert.Single(ways.Targets, t => t.Kind == WayKind.Exit);
        Assert.True(trips >= streets * ways.Targets.Count(t => t.Kind == WayKind.Gate) + doors);
        // and a car rental from customs, where there is one (#3231)
        if (ways.Plan.Zones.Exists(z => z.Kind == ZoneKind.CarRental)) Assert.Contains(ways.Targets, t => t.Kind == WayKind.Rental);
        if (ways.Targets.Exists(t => t.Kind == WayKind.Rental)) Assert.Contains(ways.Starts(), s => s.From == WayKind.Reclaim);
        foreach (var s in ways.Signs)
        {
            Assert.InRange(s.Rows.Count, 1, WayPlan.MaxRows);
            Assert.True(s.Y + s.Rows.Count * WayPlan.RowHeight <= s.Clear + 0.01f, $"{name}: sign {s.Id} is in the ceiling");
            Assert.DoesNotContain(s.Rows, r => r.Arrow is WayArrow.Back or WayArrow.BackLeft or WayArrow.BackRight);
        }
    }

    [Theory]
    [MemberData(nameof(RealOnes))]
    public void EveryBoardHangsUnderItsCeiling(string name)
    {
        var plan = PlannedTerminals.Sample(name);
        var high = new List<string>();
        foreach (var a in plan.Of(AnchorKind.Board))
            foreach (float x in new[] { -0.5f, 0, 0.5f })
            {
                int zone = plan.ZoneAt(a.Level, a.At + a.Frame.AxisX * (x * a.W), patches: false);
                float top = a.Y + TerminalFootprint.BoardHeight(a.W);
                if (zone >= 0 && top > plan.Zones[zone].Clear + 0.01f) high.Add(FormattableString.Invariant($"{a.Ref} at {a.At}: top {top:F2}, {plan.Zones[a.Zone].Kind} {plan.Zones[a.Zone].Clear:F2}, there {plan.Zones[zone].Kind} {plan.Zones[zone].Clear:F2}"));
            }
        // and nothing as low hides a hall's table from who stands before it
        foreach (var a in plan.Of(AnchorKind.Board).Where(a => a.Ref is "departures" or "arrivals"))
            for (int k = 1; k <= 4; k++)
                if (plan.ZoneAt(a.Level, a.At + a.Frame.AxisZ * k, patches: false) is >= 0 and var before && a.Y + TerminalFootprint.BoardHeight(a.W) > plan.Zones[before].Clear + 0.01f)
                    high.Add(FormattableString.Invariant($"{a.Ref} at {a.At}: hidden {k} m before it by {plan.Zones[before].Kind}"));
        Assert.True(high.Count == 0, $"{name}: {string.Join("; ", high)}");
    }

    /// <summary>
    /// A table of flights and the board over a cabin's doors are read past every sign, those with arrows and those with a name, straight on
    /// and from a slant, from 3 to 25 m, in every building (#3007).
    /// </summary>
    [Theory]
    [InlineData("LSZH")]
    [InlineData("LSGG")]
    [InlineData("CYXU")]
    public void NoSignHidesABoard(string code)
    {
        var hidden = new List<string>();
        int signs = 0;
        foreach (var (place, plan) in PlannedTerminals.Airport(code).Terminals)
        {
            var ways = new WayPlan(plan!);
            signs += ways.Signs.Count;
            Assert.All(ways.Signs, s => Assert.NotEmpty(s.Rows));
            foreach (var s in ways.Signs)
                if (ways.Sight.Worst(s.Level, s.At, s.Faces, s.Room, s.Y, s.Y + s.Rows.Count * WayPlan.RowHeight) is { Part: > BoardSight.Least } w)
                    hidden.Add(FormattableString.Invariant($"{place.Terminal.Id}: sign {s.Id} at {s.At} hides {w.Part:P0} of {w.Board} from {w.From}"));
            var names = NameSigns.Of(ways);
            foreach (var n in names)
                if (NameSigns.Hides(ways, n)) hidden.Add($"{place.Terminal.Id}: the name {n.Ref ?? "exit"} at {n.At}");
            // a cabin's board says where it goes: no name before its doors says it again
            foreach (var s in plan!.Stations)
                Assert.DoesNotContain(names, n => n.Ref == null && n.Level == plan.Doors[s.Door].Level && n.At.DistanceTo(plan.Doors[s.Door].At) < 3);
            Assert.All(plan.Gates.Where(g => g.Door >= 0 && plan.Of(AnchorKind.Sign).Any(a => a.Ref == g.Ref)), g => Assert.Contains(names, n => n.Ref == g.Ref));
            var (trips, lost) = WalkAll(ways);
            Assert.True(lost.Count == 0, $"{place.Terminal.Id}: {lost.Count} of {trips} lost: {string.Join("; ", lost.Take(3))}");
        }
        Assert.True(signs > 30 && hidden.Count == 0, string.Join("\n", hidden));
    }

    [Fact]
    public void AMadeUpTerminalIsSignedToo()
    {
        int trips = 0, lost = 0;
        Parallel.For(0, 12, new ParallelOptions { MaxDegreeOfParallelism = 3 }, i =>
        {
            var (t, l) = WalkAll(Ways(TerminalSamples.Random(i)));
            Interlocked.Add(ref trips, t);
            Interlocked.Add(ref lost, l.Count);
        });
        Assert.True(lost <= trips / 100, $"{lost} of {trips} lost");
    }

    [Fact]
    public void TheReaderNeedsTheSigns()
    {
        var ways = new WayPlan(PlannedTerminals.Sample("yxu"));
        ways.Signs.Clear();
        Assert.True(WalkAll(ways).Lost.Count > 15);
    }

    [Theory]
    [InlineData("A1,A2,A3,A4,B1", "0,1,2,3", "A1–A4")]
    [InlineData("1,2,3,4,5", "0,1,4", "1, 2, 5")]
    [InlineData("1,2,3,4,5", "0,1,2,4", "1–3, 5")]
    public void GatesAreNamedInFewWords(string order, string picked, string said) =>
        Assert.Equal(said, WayPlan.Runs([.. order.Split(',')], [.. picked.Split(',').Select(int.Parse)]));

    [Fact]
    public void GatesAreCountedAsPeopleDo() =>
        Assert.Equal(["2", "10", "A2", "A2B", "A10", "B1"], new[] { "B1", "A10", "10", "A2B", "2", "A2" }.OrderBy(s => s, WayPlan.GateOrder));

    // ── boards and speakers ──

    private static readonly InfoPlace Site = new(20, 5, new Dictionary<string, string>());
    private static readonly DateTime Noon = new(2027, 7, 15, 10, 0, 0, DateTimeKind.Utc);

    private static FlightPlanBook Book(string code)
    {
        var library = new FlightLibrary(FlightLibrary.Recorded(typeof(AirportInfoTests).Assembly));
        return library.Book(library.FindAirport(code)!.Icao, new FlightClock(FlightClockMode.Real, Noon, new DateOnly(2027, 7, 15), []))!;
    }

    [Theory]
    [InlineData("GVA", StreetLanguage.French)]
    [InlineData("ZRH", StreetLanguage.German)]
    [InlineData("YXU", StreetLanguage.English)]
    public void TwoPeersHaveTheSameBoards(string code, StreetLanguage language)
    {
        var lang = InfoWords.Languages(language);
        var (a, b) = (Book(code), Book(code));
        // (one of them has looked before, at other times)
        InfoBoards.Table(b, Site, FlightDirection.Arrival, Noon.AddHours(-5), FlightClockMode.Real, lang);
        foreach (var way in new[] { FlightDirection.Departure, FlightDirection.Arrival })
        {
            var sheet = InfoBoards.Table(a, Site, way, Noon, FlightClockMode.Real, lang);
            Assert.Equal(sheet.Key(), InfoBoards.Table(b, Site, way, Noon, FlightClockMode.Real, lang).Key());
            Assert.InRange(sheet.Rows.Count, 3, sheet.Lines);
            Assert.All(sheet.Rows.Skip(1), r => Assert.True(r.Length <= sheet.Columns.Length));
        }
    }

    [Fact]
    public void ADayAtTheBoardsShowsEveryState()
    {
        var book = Book("GVA");
        var lang = InfoWords.Languages(StreetLanguage.French);
        var said = new HashSet<string>();
        bool gate = false, belt = false, desk = false;
        var g = book.Between(Noon, Noon.AddHours(4)).First(f => !f.Arrives && f.Gate != null).Gate!;
        for (var t = Noon; t < Noon.AddHours(6); t = t.AddMinutes(1.7))
        {
            foreach (var way in new[] { FlightDirection.Departure, FlightDirection.Arrival })
                foreach (var r in InfoBoards.Table(book, Site, way, t, FlightClockMode.Real, lang).Rows.Skip(2)) said.Add(r[^1].Text.Split(" · ")[0]);
            gate |= InfoBoards.Gate(book, Site, g, t, FlightClockMode.Real, lang).Rows.Count == 4;
            for (int k = 1; k <= Site.Belts; k++) belt |= InfoBoards.Belt(book, Site, k, t, lang).Rows.Count > 1;
            desk |= InfoBoards.Desks(book, Site, 1, 5, t, lang).Rows[1].Length > 1;
            // closed only when no flight can be had at any desk
            bool open = book.Between(t.AddHours(-3), t.AddHours(5)).Any(f => !f.Arrives && !f.Cancelled && f.At(FlightEventKind.CheckInOpens) <= t && t < f.At(FlightEventKind.GateClosed));
            Assert.Equal(!open, InfoBoards.Desks(book, Site, 1, 5, t, lang).Rows[1][0].Tone == InfoTone.Dim);
        }
        foreach (string s in new[] { "Embarquement", "Dernier appel", "Porte fermée", "Retardé", "Atterri", "Parti", "Allez en porte" }) Assert.Contains(s, said);
        Assert.True(gate && belt && desk, $"gate {gate}, belt {belt}, desk {desk}");
    }

    [Fact]
    public void UnderTheGamesClockABoardSaysTheMinutesLeft()
    {
        var f = Book("GVA").Board(FlightDirection.Departure, Noon, 9).First(f => f.Blocks > Noon.AddMinutes(20));
        Assert.EndsWith(" min", InfoBoards.Remark(f, Noon, FlightClockMode.Game, InfoWords.Languages(StreetLanguage.French)).Text);
    }

    [Theory]
    [InlineData("GVA", StreetLanguage.French)]
    [InlineData("ZRH", StreetLanguage.German)]
    public void SpeakersSayOneThingAtATimeAndTheSameToAll(string code, StreetLanguage language)
    {
        var lang = InfoWords.Languages(language);
        var (a, b) = (new Announcer(lang, Site), new Announcer(lang, Site));
        var (x, y) = (Book(code), Book(code));
        var heard = new HashSet<string>();
        var kinds = new HashSet<InfoCall>();
        for (var t = Noon.AddHours(-1); t < Noon.AddHours(3); t = t.AddSeconds(20))
        {
            foreach (var area in a.Round(x, t, FlightClockMode.Real).GroupBy(q => q.Area))
            {
                Announcement? last = null;
                foreach (var q in area) { Assert.True(last == null || q.Start >= last.Start.AddSeconds(last.Seconds)); last = q; }
            }
            // the other peer joins after an hour
            if (t < Noon) continue;
            foreach (var area in Enum.GetValues<InfoArea>())
            {
                var (p, q) = (a.Saying(x, area, t, FlightClockMode.Real), b.Saying(y, area, t, FlightClockMode.Real));
                Assert.Equal(p?.Id, q?.Id);
                if (p == null) continue;
                Assert.Equal(p.Start, q!.Start);
                heard.Add(p.Id);
                kinds.Add(p.Call);
                Assert.Equal(lang.Length, p.Lines.Length);
                Assert.All(p.Lines, l => Assert.DoesNotContain("{", l.Text));
            }
        }
        Assert.True(heard.Count > 20, $"{heard.Count} heard");
        Assert.Superset(new HashSet<InfoCall> { InfoCall.Boarding, InfoCall.FinalCall, InfoCall.Belt }, kinds);
    }

    [Fact]
    public void EveryWordIsThereInEveryLanguage()
    {
        foreach (var l in Enum.GetValues<StreetLanguage>())
        {
            Assert.All(Enum.GetValues<InfoWord>(), w => Assert.NotEmpty(InfoWords.Of(w, l)));
            foreach (var c in Enum.GetValues<InfoCall>())
            {
                string s = InfoWords.Call(c, l, "Airline", "LX 1", "City", "A9", "12:34");
                Assert.Contains("LX 1", s);
                Assert.Contains("City", s);
            }
        }
        Assert.Equal([StreetLanguage.English], InfoWords.Languages(StreetLanguage.English));
        Assert.Equal("Check-in", InfoWords.Of(InfoWord.CheckIn, InfoWords.Languages(StreetLanguage.German)));
    }

    [Theory]
    [InlineData("departures", "departures", 0, 0, "", FlightDirection.Departure)]
    [InlineData("arrivals", "arrivals", 0, 0, "", FlightDirection.Arrival)]
    [InlineData("desks 6-10", "desks", 6, 10, "", null)]
    [InlineData("belt 3", "belt", 3, 3, "", null)]
    [InlineData("gate A 12-B", "gate", 0, 0, "A 12-B", null)]
    public void A_board_is_what_its_anchor_is_named(string name, string kind, int first, int last, string gate, FlightDirection? table)
    {
        var b = InfoBoard.Of(name);
        Assert.Equal(new InfoBoard(kind, first, last, gate), b);
        Assert.Equal(table, b.Table);
    }
}
