using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using UnitSport.Map;
using UnitSport.Npc.News;
using UnitSport.NewsService;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The news worker (tools/NewsService, linked in, #2347): every parser on small made-up fixtures in fixtures/news/, with "now"
/// passed in. No network, no clock. The key invariant: every fact a parser publishes has a written line that passes the checker.
/// </summary>
public class NewsServiceTests
{
    static readonly PlaceFinder Places = PlaceFinder.Embedded();
    static readonly DateTime Dec15 = new(2026, 12, 15, 7, 0, 0, DateTimeKind.Utc);
    static readonly DateTime Noon = new(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);

    static string Fx(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "news", name), Encoding.UTF8);
    static string FxLatin(string name) => Encoding.Latin1.GetString(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures", "news", name)));
    static Intake Ctx(DateTime now, IReadOnlyList<NewsFact>? known = null, List<string>? log = null) => new(Places, now, null, known, log is null ? null : log.Add);
    static Dictionary<string, string> ForecastCsv() => new() { ["tre200dn"] = Fx("forecast-tre200dn.csv"), ["tre200dx"] = Fx("forecast-tre200dx.csv"), ["rka150d0"] = Fx("forecast-rka150d0.csv") };

    /// <summary>Every parser on every fixture, with the unread count of each.</summary>
    static List<(string Name, List<NewsFact> Facts, int Unread)> Everything()
    {
        var res = new List<(string, List<NewsFact>, int)>();
        void Run(string name, DateTime now, Func<Intake, List<NewsFact>> parse) { var c = Ctx(now); res.Add((name, parse(c), c.Unread)); }
        Run("slf", Dec15, c => SlfSource.Parse(Fx("slf.json"), c));
        Run("forecast today", Noon, c => ForecastSource.Parse(ForecastCsv(), FxLatin("forecast-meta.csv"), Noon, "https://example.org/item", c));
        Run("forecast tomorrow", new DateTime(2026, 12, 15, 17, 30, 0, DateTimeKind.Utc), c => ForecastSource.Parse(ForecastCsv(), FxLatin("forecast-meta.csv"), Noon, "https://example.org/item", c));
        Run("gusts", Noon, c => GustSource.Parse(Fx("gusts-now.csv"), FxLatin("gusts-meta.csv"), c));
        Run("basel", Noon, c => BaselSource.Parse(Fx("basel.json"), c));
        Run("siri", Noon, c => SiriSource.Parse(Fx("siri.xml"), c));
        Run("sed", Noon, c => SedSource.Parse(Fx("sed.txt"), c));
        Run("police fr", Noon, c => PoliceSource.Parse(Fx("police-fr.xml"), "police-vd", "VD", "the cantonal police of Vaud", c));
        Run("police fr vs", Noon, c => PoliceSource.Parse(Fx("police-fr.xml"), "police-vs", "VS", "the cantonal police of Valais", c));
        Run("police de", Noon, c => PoliceSource.Parse(Fx("police-de.xml"), "police-vs", "VS", "the cantonal police of Valais", c));
        Run("police it", Noon, c => PoliceSource.Parse(Fx("police-it.xml"), "police-ti", "TI", "the cantonal police of Ticino", c));
        return res;
    }

    // ---- the key invariant ------------------------------------------------------------------------------------------

    [Fact]
    public void EveryFactOfEveryFixtureHasAWrittenLineThatPassesTheChecker()
    {
        var all = Everything();
        Assert.True(all.Sum(e => e.Facts.Count) > 20);
        foreach (var (name, facts, _) in all)
        {
            Assert.NotEmpty(facts);
            foreach (var f in facts)
            {
                string line = NewsWriter.Written(f);
                var check = FactChecker.Check(line, f);
                Assert.True(check.Ok && NewsWriter.Speakable(line), $"{name} {f.Id}: {line} ({check})");
                Assert.False(string.IsNullOrWhiteSpace(f.What));
                Assert.True(f.Expires > f.Published || name.StartsWith("forecast"), $"{name} {f.Id} expires before it was published");
                Assert.All(f.Cantons, c => Assert.True(NewsPack.IsRegion(c), $"{name} {f.Id}: canton {c}"));
            }
            Assert.Equal(facts.Count, facts.Select(f => f.Id).Distinct().Count());
        }
    }

    [Fact]
    public void ResultsAreTheSameOnAFrenchMachine()
    {
        string Dump() => JsonSerializer.Serialize(Everything().Select(e => (e.Name, e.Facts, e.Unread)).ToList());
        string invariant = Dump();
        var (c, u) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("fr-FR");
            Assert.Equal(invariant, Dump());
        }
        finally { CultureInfo.CurrentCulture = c; CultureInfo.CurrentUICulture = u; }
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a feed at all")]
    [InlineData("<<<>>>")]
    [InlineData("{}")]
    [InlineData("[1,2,3]")]
    [InlineData("{\"features\":[{}],\"results\":[{}],\"assets\":{}}")]
    public void GarbageInputGivesNoFactsAndOnlyEverTheUnreadableError(string garbage)
    {
        var c = Ctx(Noon);
        static List<NewsFact> Read(Func<List<NewsFact>> parse) { try { return parse(); } catch (UnreadableException) { return []; } }
        Assert.Empty(Read(() => SlfSource.Parse(garbage, c)));
        Assert.Empty(Read(() => BaselSource.Parse(garbage, c)));
        Assert.Empty(Read(() => SiriSource.Parse(garbage, c)));
        Assert.Empty(Read(() => SedSource.Parse(garbage, c)));
        Assert.Empty(Read(() => PoliceSource.Parse(garbage, "police-vd", "VD", "the cantonal police of Vaud", c)));
        Assert.Empty(Read(() => GustSource.Parse(garbage, garbage, c)));
        Assert.Empty(Read(() => ForecastSource.Parse(new Dictionary<string, string>(), garbage, Noon, "", c)));
        Assert.Null(ForecastSource.PickRun(garbage));
    }

    [Fact]
    public void ASnapshotThatCannotBeReadIsAnErrorNotAnEmptyDay()
    {
        // an empty snapshot would wipe the facts the source still has; an error keeps them (Program.FetchOne)
        const string page = "<!doctype html><p>maintenance<br></html>";
        var c = Ctx(Noon);
        Assert.Throws<UnreadableException>(() => SlfSource.Parse(page, c));
        Assert.Throws<UnreadableException>(() => BaselSource.Parse(page, c));
        Assert.Throws<UnreadableException>(() => SiriSource.Parse(page, c));
        Assert.Throws<UnreadableException>(() => PoliceSource.Parse(page, "police-vd", "VD", "x", c));
        Assert.Throws<UnreadableException>(() => ForecastSource.Parse(new Dictionary<string, string>(), page, Noon, "", c));
    }

    // ---- places -------------------------------------------------------------------------------------------------------

    [Fact]
    public void PlaceFinderFindsTownsWhateverTheAccentsAndCase()
    {
        Assert.Equal("VS", Places.Find("Sion")!.Canton);
        Assert.Equal("VS", Places.Find("SION")!.Canton);
        foreach (var spelling in new[] { "Genève", "geneve", "GENÈVE" })
        {
            var g = Places.Find(spelling);
            Assert.NotNull(g);
            Assert.Equal("GE", g!.Canton);
        }
        Assert.Null(Places.Find("Nowhereville"));
        Assert.Equal("VS", Places.InHeadline("Incendie dans une grange à Sion")!.Canton);
    }

    [Fact]
    public void ADuplicateNameTakesTheCantonOfTheHint()
    {
        var dup = Places.Data.Towns.Where(t => t.Kind == PlaceKind.Town)
            .GroupBy(t => PlaceIndex.Normalize(t.Name)).FirstOrDefault(g => g.Select(t => t.Canton).Distinct().Count() >= 2);
        Assert.NotNull(dup);
        foreach (var canton in dup!.Select(t => t.Canton).Distinct())
        {
            Assert.Equal(canton, Places.Find(dup.Key, canton)!.Canton);
            Assert.Equal(canton, Places.InHeadline("Accident à " + dup.First().Name, canton)!.Canton);
        }
        // no hint: the biggest one
        Assert.Equal(dup.OrderByDescending(t => t.Rank).First().Canton, Places.Find(dup.Key)!.Canton);
    }

    [Fact]
    public void AShortNameIsOnlyAPlaceAfterAPreposition()
    {
        // a town under four letters (whatever the data has): a place after "à" or "in", never in the middle of a sentence
        var shortTown = Places.Data.Towns.First(t => t.Kind == PlaceKind.Town && PlaceIndex.Normalize(t.Name).Length is >= 2 and < 4 && char.IsUpper(t.Name[0]));
        string s = shortTown.Name;
        Assert.Equal(shortTown.Name, Places.InHeadline("Accident à " + s)!.Name);
        Assert.Equal(shortTown.Name, Places.InHeadline("Einbruch in " + s)!.Name);
        Assert.Null(Places.InHeadline(s + " centre de la ville"));
        Assert.Null(Places.InHeadline("Le " + s + " revoir"));
        Assert.Equal("Martigny", Places.InHeadline("Au feu de forêt près de Martigny")!.Name);
        Assert.Null(Places.InHeadline("Au centre de la ville"));
        Assert.Null(Places.InHeadline("Au revoir"));
        Assert.Null(Places.InHeadline("sion et genève"));   // a lower-case word is not a place name
    }

    [Fact]
    public void LatLonFindsTheCantonAndTheNearestTown()
    {
        Assert.Equal("VS", Places.CantonAt(46.2331, 7.3606));
        Assert.Equal("GE", Places.CantonAt(46.2044, 6.1432));
        Assert.Equal("TI", Places.CantonAt(46.0037, 8.9511));
        Assert.Equal("BE", Places.CantonAt(46.9481, 7.4474));
        Assert.NotNull(Places.CantonAt(46.45, 6.55));      // the middle of Lake Geneva: a tile with no canton asks its neighbours
        Assert.Null(Places.CantonAt(45.46, 9.19));         // Milan
        Assert.Null(Places.CantonAt(48.85, 2.35));         // Paris
        Assert.Equal("Sion", Places.Nearest(46.2331, 7.4030)!.Name);
    }

    // ---- time ----------------------------------------------------------------------------------------------------------

    [Fact]
    public void SwissTimeChangesWithTheSeasonAndNeverWithTheMachine()
    {
        string Local(int y, int mo, int d, int h, int mi) => Fmt.Clock(Fmt.Local(new DateTime(y, mo, d, h, mi, 0, DateTimeKind.Utc)));
        Assert.Equal("17:00", Local(2026, 12, 15, 16, 0));
        Assert.Equal("18:00", Local(2026, 7, 15, 16, 0));
        // the spring change is 29 March 2026 at 01:00 UTC, the autumn one 25 October
        Assert.Equal("01:59", Local(2026, 3, 29, 0, 59));
        Assert.Equal("03:00", Local(2026, 3, 29, 1, 0));
        Assert.Equal("02:30", Local(2026, 10, 25, 0, 30));
        Assert.Equal("02:30", Local(2026, 10, 25, 1, 30));
        // a day's end is local midnight: 23:00 UTC in winter, 22:00 in summer, and 29 March is only 23 hours long
        Assert.Equal(new DateTime(2026, 12, 15, 23, 0, 0, DateTimeKind.Utc), Fmt.EndOfDay(new DateTime(2026, 12, 15, 10, 0, 0)));
        Assert.Equal(new DateTime(2026, 7, 15, 22, 0, 0, DateTimeKind.Utc), Fmt.EndOfDay(new DateTime(2026, 7, 15, 10, 0, 0)));
        Assert.Equal(new DateTime(2026, 3, 29, 22, 0, 0, DateTimeKind.Utc), Fmt.EndOfDay(new DateTime(2026, 3, 29, 10, 0, 0)));
        Assert.Equal("15 December", Fmt.Day(new DateTime(2026, 12, 15)));
        Assert.Equal("15.12", Fmt.DayNum(new DateTime(2026, 12, 15)));
    }

    // ---- SLF ------------------------------------------------------------------------------------------------------------

    [Fact]
    public void SlfGivesOneFactPerRegionWithItsHighestRatingAndTheCantonsUnderTheShape()
    {
        var log = new List<string>();
        var c = Ctx(Dec15, null, log);
        var facts = SlfSource.Parse(Fx("slf.json"), c);
        Assert.Equal(2, facts.Count);
        var sion = facts.Single(f => f.Names[0][0] == "Test Sion Basin");
        Assert.Equal("the avalanche danger is considerable (level 3 of 5)", sion.What);
        Assert.Equal("in the Test Sion Basin area", sion.Where);
        Assert.Equal("until 17:00 on 15 December", sion.When);
        Assert.Equal(["3", "17:00", "15.12"], sion.Numbers);
        Assert.Equal("the avalanche institute SLF", sion.Source);
        Assert.Equal(new DateTime(2026, 12, 15, 16, 0, 0, DateTimeKind.Utc), sion.Expires);
        Assert.Contains("VS", sion.Cantons);
        Assert.Equal("VS", sion.Place!.Canton);
        Assert.InRange(sion.Place.Lon, 7.3, 7.5);
        Assert.Equal(NewsKind.Avalanche, sion.Kind);
        var high = facts.Single(f => f.Names[0][0] == "Test Oberland area");
        Assert.Equal("the avalanche danger is very high (level 5 of 5)", high.What);
        Assert.Equal("in the Test Oberland area", high.Where);     // a name that ends in "area" is not given a second one
        Assert.Equal(2, c.Unread);                                    // an unknown rating, a bulletin with no region
        Assert.Contains(log, l => l.Contains("CH-9004"));
        Assert.Contains(log, l => l.Contains("b-CH-9007"));
    }

    [Fact]
    public void SlfInSummerEndsAtSummerTime()
    {
        string summer = Fx("slf.json").Replace("2026-12-1", "2026-07-1");
        var f = SlfSource.Parse(summer, Ctx(new DateTime(2026, 7, 15, 7, 0, 0, DateTimeKind.Utc))).First();
        Assert.Equal("until 18:00 on 15 July", f.When);
        Assert.Equal("18:00", f.Numbers[1]);
    }

    [Fact]
    public void SlfBulletinsNoLongerValidGiveNothing() =>
        Assert.Empty(SlfSource.Parse(Fx("slf.json"), Ctx(new DateTime(2026, 12, 15, 17, 0, 0, DateTimeKind.Utc))));

    // ---- MeteoSwiss forecast ------------------------------------------------------------------------------------------------

    [Fact]
    public void TheForecastRunIsTheLatestOneWithAllThreeParameters()
    {
        var (run, hrefs) = ForecastSource.PickRun(Fx("stac.json"))!.Value;
        Assert.Equal(new DateTime(2026, 12, 15, 1, 0, 0, DateTimeKind.Utc), run);   // 02:00 has two of three
        Assert.EndsWith("vnut12.lssw.202612150100.rka150d0.csv", hrefs["rka150d0"]);
        Assert.Null(ForecastSource.PickRun("{\"assets\":{\"vnut12.lssw.202612150100.tre200dn.csv\":{\"href\":\"https://x\"}}}"));
    }

    [Fact]
    public void ForecastSaysLowHighAndRainInWholeDegrees()
    {
        var facts = Everything().Single(e => e.Name == "forecast today").Facts;
        string Say(string town) => facts.Single(f => f.Place!.Name == town).What;
        Assert.Equal("it will be between -3 and 4 degrees and dry", Say("Sion"));                       // 0.4 mm is dry, -3.4 rounds to -3
        Assert.Equal("it will be between 1 and 8 degrees with about 12 millimetres of rain or snow", Say("Genève"));
        Assert.Equal("it will be about 1 degree with about 1 millimetre of rain or snow", Say("Lausanne"));  // the nearer point had no rain value
        Assert.DoesNotContain(facts, f => f.Place!.Name == "Bern");                                      // its only point is 5 km away
        var sion = facts.Single(f => f.Place!.Name == "Sion");
        Assert.Equal(["-3", "4", "15.12"], sion.Numbers);
        Assert.Equal("in Sion", sion.Where);
        Assert.Equal("on 15 December", sion.When);
        Assert.Equal(new DateTime(2026, 12, 15, 23, 0, 0, DateTimeKind.Utc), sion.Expires);
        Assert.Equal(["VS"], sion.Cantons);
        Assert.Equal("MeteoSwiss", sion.Source);
        Assert.Contains("-3 and 4", NewsWriter.Written(sion));
    }

    [Fact]
    public void ForecastFromSixInTheEveningIsForTomorrow()
    {
        var facts = Everything().Single(e => e.Name == "forecast tomorrow").Facts;
        var sion = facts.Single(f => f.Place!.Name == "Sion");
        Assert.Equal("it will be between 1 and 3 degrees with about 8 millimetres of rain or snow", sion.What);   // 7.5 rounds away from zero
        Assert.Equal("on 16 December", sion.When);
        Assert.Equal(new DateTime(2026, 12, 16, 23, 0, 0, DateTimeKind.Utc), sion.Expires);
        Assert.Equal("it will be between 2 and 6 degrees and dry", facts.Single(f => f.Place!.Name == "Genève").What);
        // 17:59 local is still today
        var before = ForecastSource.Parse(ForecastCsv(), FxLatin("forecast-meta.csv"), Noon, "", Ctx(new DateTime(2026, 12, 15, 16, 59, 0, DateTimeKind.Utc)));
        Assert.NotEmpty(before);
        Assert.All(before, f => Assert.Equal("on 15 December", f.When));
    }

    // ---- MeteoSwiss gusts ------------------------------------------------------------------------------------------------------

    [Fact]
    public void GustsFrom75KmhUpAreFactsAndTheDayKeepsTheStrongest()
    {
        var c = Ctx(Noon);
        var facts = GustSource.Parse(Fx("gusts-now.csv"), FxLatin("gusts-meta.csv"), c);
        Assert.Equal(["gusts:SAE:20261215", "gusts:SMA:20261215"], facts.Select(f => f.Id).Order().ToArray());
        Assert.Equal(2, c.Unread);                                    // "abc" and a station that is not in the list
        var saentis = facts.Single(f => f.Id.Contains("SAE"));
        Assert.Equal("there was a gust of wind of 96 km/h", saentis.What);
        Assert.Equal("at Säntis", saentis.Where);
        Assert.Equal("around 12:50 on 15 December", saentis.When);        // 11:50 UTC
        Assert.Equal(["96", "12:50", "15.12"], saentis.Numbers);
        Assert.Equal(["AI"], saentis.Cantons);
        Assert.Equal(new DateTime(2026, 12, 15, 23, 0, 0, DateTimeKind.Utc), saentis.Expires);

        // the same strength or weaker later the same day adds nothing; a stronger one replaces it (same id)
        Assert.Empty(GustSource.Parse(Fx("gusts-now.csv"), FxLatin("gusts-meta.csv"), Ctx(Noon, facts)));
        var again = GustSource.Parse(Fx("gusts-now.csv").Replace("96.00", "101.00"), FxLatin("gusts-meta.csv"), Ctx(Noon, facts));
        Assert.Equal("there was a gust of wind of 101 km/h", Assert.Single(again).What);
        Assert.Equal(saentis.Id, again[0].Id);
        // a new day is a new fact
        var tomorrow = GustSource.Parse(Fx("gusts-now.csv").Replace("202612151150", "202612160850"), FxLatin("gusts-meta.csv"), Ctx(new DateTime(2026, 12, 16, 9, 0, 0, DateTimeKind.Utc), facts));
        Assert.Equal(2, tomorrow.Count);
    }

    [Fact]
    public void AGustAfterTheSpringChangeIsInSummerTime()
    {
        // 29 March 2026 at 01:30 UTC is 03:30 local
        string csv = "Station/Location;Date;fu3010z1\nSAE;202603290130;90.0\n";
        var f = Assert.Single(GustSource.Parse(csv, FxLatin("gusts-meta.csv"), Ctx(new DateTime(2026, 3, 29, 2, 0, 0, DateTimeKind.Utc))));
        Assert.Equal("around 03:30 on 29 March", f.When);
    }

    // ---- Basel -------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void BaselGivesTheNextThreeDaysAsClauses()
    {
        var c = Ctx(Noon);
        var facts = BaselSource.Parse(Fx("basel.json"), c);
        Assert.Equal(2, facts.Count);
        Assert.Equal(3, c.Unread);                                    // no name, a bad date, and a name no one could say ("<")
        var derby = facts.Single(f => f.What.Contains("Derby"));
        Assert.Equal("there is an event called Test Derby - Fictional FC", derby.What);
        Assert.Equal("at Test Arena", derby.Where);
        Assert.Equal("starting at 19:45 on 15 December", derby.When);
        Assert.Equal(["19:45", "15.12"], derby.Numbers);
        Assert.Equal(["BS", "BL"], derby.Cantons);
        Assert.Equal("the canton of Basel-Stadt", derby.Source);
        Assert.Equal("BS", derby.Place!.Canton);
        var concert = facts.Single(f => f.What.Contains("Concert"));
        Assert.Equal("on 17 December", concert.When);                 // no start time given
        Assert.Equal("at Fictional Hall", concert.Where);
    }

    // ---- SIRI-SX ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void SiriSaysKindPlaceAndTimeInOurOwnWords()
    {
        var c = Ctx(Noon);
        var facts = SiriSource.Parse(Fx("siri.xml"), c);
        Assert.Equal(2, facts.Count);
        Assert.Equal(2, c.Unread);                                    // a stop we cannot place, an item with no number
        var rail = facts.Single(f => f.Where.Contains(" and "));
        Assert.Equal("trains are delayed", rail.What);
        Assert.Equal("around Lausanne and Vevey", rail.Where);
        Assert.Equal("until 17:30 on 15 December", rail.When);
        Assert.Equal(NewsKind.Rail, rail.Kind);
        Assert.Equal(["VD"], rail.Cantons);
        var bus = facts.Single(f => f.Where == "around Sion");
        Assert.Equal("buses are cancelled", bus.What);
        Assert.Equal("since 09:00 on 15 December", bus.When);         // no end time given
        Assert.Equal(NewsKind.Road, bus.Kind);
        Assert.DoesNotContain("COPY", JsonSerializer.Serialize(facts));
    }

    [Fact]
    public void XmlWithADoctypeIsRefusedNotResolved()
    {
        const string xxe = "<?xml version=\"1.0\"?><!DOCTYPE s [<!ENTITY a SYSTEM \"file:///etc/passwd\">]><s>&a;</s>";
        var c = Ctx(Noon);
        Assert.Throws<UnreadableException>(() => SiriSource.Parse(xxe, c));
        Assert.Throws<UnreadableException>(() => PoliceSource.Parse(xxe, "police-vd", "VD", "x", c));
    }

    // ---- SED -----------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void SedGivesEarthquakesOfMagnitude2InsideSwitzerland()
    {
        var c = Ctx(Noon);
        var f = Assert.Single(SedSource.Parse(Fx("sed.txt"), c));
        Assert.Equal(1, c.Unread);                                    // the magnitude "n/a"
        Assert.Equal("there was an earthquake of magnitude 3.1", f.What);
        Assert.StartsWith("near ", f.Where);
        Assert.Equal("on 15 December at 10:03", f.When);              // 09:03 UTC
        Assert.Equal(["3.1", "15.12", "10:03"], f.Numbers);
        Assert.Equal("the Swiss Seismological Service", f.Source);
        Assert.Equal(f.Published.AddHours(24), f.Expires);
        Assert.Equal(NewsKind.Quake, f.Kind);
    }

    // ---- police --------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void PoliceHeadlinesBecomeKindPlaceAndCountsAndNothingElse()
    {
        var c = Ctx(Noon);
        // the same feed read as Vaud's and as Valais's: a place outside the feed's canton is a namesake, not where it happened
        var vd = PoliceSource.Parse(Fx("police-fr.xml"), "police-vd", "VD", "the cantonal police of Vaud", c);
        Assert.Equal(["Aigle", "Vevey"], vd.Select(f => f.Place!.Name).Order().ToArray());
        Assert.Equal(5, c.Unread);                                    // no known kind; a fire with no place; three places in Valais
        var fr = vd.Concat(PoliceSource.Parse(Fx("police-fr.xml"), "police-vs", "VS", "the cantonal police of Valais", Ctx(Noon))).ToList();
        string What(string place) => fr.Single(f => f.Place!.Name == place).What;
        Assert.Equal("there was a fire", What("Sion"));
        Assert.Equal("there was a road accident with 1 dead and 2 injured", What("Aigle"));
        Assert.Equal("someone was arrested", What("Monthey"));       // "Au volant..." is not the town Au
        Assert.Equal("a person is missing", What("Sierre"));
        Assert.Equal("there was an accident", What("Vevey"));         // one dead in the headline, two in the text: no count
        Assert.DoesNotContain(fr, f => f.Place!.Name == "Nyon");      // two days old
        var sion = fr.Single(f => f.Place!.Name == "Sion");
        Assert.Equal("as reported on 15 December", sion.When);
        Assert.Equal(["15.12"], sion.Numbers);
        Assert.Equal(["VS"], sion.Cantons);
        Assert.Equal(sion.Published.AddHours(24), sion.Expires);
        // nothing of the description's person is kept: no age, nationality or street
        string said = string.Join(" ", sion.What, sion.Where, sion.When, string.Join(" ", sion.Numbers), sion.Names[0][0], sion.Source, sion.Url);
        foreach (var leaked in new[] { "45", "nationalit", "fran", "Fictive", "rue", "homme" }) Assert.DoesNotContain(leaked, said, StringComparison.OrdinalIgnoreCase);

        var de = PoliceSource.Parse(Fx("police-de.xml"), "police-vs", "VS", "the cantonal police of Valais", Ctx(Noon));
        string WhatDe(string place) => de.Single(f => f.Place!.Name == place).What;
        Assert.Equal("there was a road accident with 2 injured", WhatDe("Visp"));
        Assert.Equal("there was a burglary or robbery", WhatDe("Brig-Glis"));
        Assert.Equal("there was a fire", WhatDe("Zermatt"));
        Assert.Equal("there was a mountain accident with 1 dead", de.Single(f => f.What.Contains("mountain")).What);
        Assert.Equal("there was a burglary or robbery", de.Single(f => f.Id.EndsWith(Fmt.Hash("de5"))).What);   // the burglary, not the witness appeal

        var it = PoliceSource.Parse(Fx("police-it.xml"), "police-ti", "TI", "the cantonal police of Ticino", Ctx(Noon));
        Assert.Equal(4, it.Count);
        Assert.Equal("there was a road accident with 2 injured", it.Single(f => f.Place!.Name == "Lugano").What);
        Assert.Equal("there was a burglary or robbery", it.Single(f => f.Place!.Name == "Locarno").What);
        Assert.Equal("a person is missing", it.Single(f => f.Place!.Name == "Bellinzona").What);
        Assert.Equal("there was a fire with 1 dead", it.Single(f => f.Place!.Name == "Chiasso").What);
        Assert.All(it, f => Assert.Equal(["TI"], f.Cantons));
    }

    [Theory]
    [InlineData("Incendie de forêt à Sion", NewsKind.Fire, 0, 0)]
    [InlineData("Accident de la route: deux personnes décédées", NewsKind.Accident, 2, 0)]
    [InlineData("Un blessé grave après une collision", NewsKind.Accident, 0, 1)]
    [InlineData("Unfall mit drei Verletzten und einem Toten", NewsKind.Accident, 1, 3)]
    [InlineData("Unfall: drei Verletzte und ein Toter", NewsKind.Accident, 1, 3)]
    [InlineData("Noyade au lac: une personne décédée", NewsKind.Accident, 1, 0)]
    [InlineData("Avalanche: trois blessés", NewsKind.Avalanche, 0, 3)]
    [InlineData("Appel à témoins après un vol", NewsKind.Police, 0, 0)]
    public void PoliceKeywordsAndCounts(string headline, NewsKind kind, int dead, int hurt)
    {
        var k = PoliceSource.Classify(headline, "");
        Assert.NotNull(k);
        Assert.Equal(kind, k!.Value.Kind);
        Assert.Equal(dead, k.Value.Dead);
        Assert.Equal(hurt, k.Value.Hurt);
    }

    [Theory]
    [InlineData("Personne disparue à Sion retrouvée saine et sauve")]
    [InlineData("Vermisste Frau in Visp wurde gefunden")]
    [InlineData("Exercice incendie à Sion")]
    [InlineData("Grossbrand in Visp: Übung der Feuerwehr")]
    [InlineData("Campagne de prévention des cambriolages")]
    [InlineData("Statistik 2026: weniger Unfälle")]
    public void AFoundPersonADrillOrACampaignIsNotAnIncident(string headline) => Assert.Null(PoliceSource.Classify(headline, ""));

    [Fact]
    public void PoliceHeadlinesWithoutAKnownKindAreNotClassified()
    {
        Assert.Null(PoliceSource.Classify("Rapport annuel de la police", "Plus de 1200 interventions"));
        Assert.Null(PoliceSource.Classify("", ""));
    }

    // ---- packs, state, store, fetcher -----------------------------------------------------------------------------------------------------

    static NewsFact Fact(string id, string[] cantons, string what = "there was a fire", DateTime? expires = null) => new()
    {
        Id = id, What = what, Where = "in Sion", When = "on 15 December", Numbers = ["15.12"], Names = [["Sion"]], Source = "a test",
        Published = Dec15, Expires = expires ?? Dec15.AddHours(10), Cantons = cantons,
    };

    static string TempDir() => Path.Combine(Path.GetTempPath(), "newsservice-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void PacksAreOnePerCantonAndCountryAndOnlyRewrittenWhenTheirContentChanged()
    {
        string dir = TempDir();
        try
        {
            NewsEntry E(NewsFact f) => new(f, NewsWriter.Written(f), NewsWriter.By.Written);
            var a = Fact("t:a", ["VS", "VD"]);
            var b = Fact("t:b", []);
            Assert.Equal(3, Packs.Write(dir, [E(a), E(b)], Dec15));
            string[] names = ["CH.json", "VD.json", "VS.json", "index.json"];
            Assert.All(names, n => Assert.True(File.Exists(Path.Combine(dir, n)), n));
            var index = NewsIndex.Parse(File.ReadAllBytes(Path.Combine(dir, "index.json")))!;
            Assert.Equal(["CH", "VD", "VS"], index.Packs.Keys.Order().ToArray());
            foreach (var (region, hash) in index.Packs) Assert.Equal(hash, NewsIndex.Hash(File.ReadAllBytes(Path.Combine(dir, region + ".json"))));
            Assert.Single(NewsPack.Parse(File.ReadAllBytes(Path.Combine(dir, "CH.json")), "CH")!.Entries);
            Assert.Empty(Directory.GetFiles(dir, "*.part"));

            Assert.Equal(0, Packs.Write(dir, [E(a), E(b)], Dec15.AddHours(1)));           // nothing changed: nothing written, the index kept
            Assert.Equal(Dec15, NewsIndex.Parse(File.ReadAllBytes(Path.Combine(dir, "index.json")))!.Made);
            Assert.Equal(2, Packs.Write(dir, [E(a with { What = "there was a flood" }), E(b)], Dec15.AddHours(2)));   // VS and VD changed, CH did not
            Assert.Equal(1, Packs.Write(dir, [E(a with { What = "there was a flood" })], Dec15.AddHours(3)));         // CH is gone: its file is removed
            Assert.False(File.Exists(Path.Combine(dir, "CH.json")));
            Assert.DoesNotContain("CH", NewsIndex.Parse(File.ReadAllBytes(Path.Combine(dir, "index.json")))!.Packs.Keys);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void StateKeepsSnapshotsWholeMergesTheRestAndDropsWhatExpired()
    {
        string dir = TempDir();
        try
        {
            string path = Path.Combine(dir, "state.json");
            var state = new State(path);
            var snap = new SlfSource();
            var merged = new GustSource();
            state.Apply(snap, [Fact("slf:1", ["VS"]), Fact("slf:2", ["VS"])], Dec15);
            state.Apply(snap, [Fact("slf:3", ["VS"])], Dec15);
            Assert.Equal(["slf:3"], state.Of("slf").Select(f => f.Id).ToArray());          // a snapshot replaces everything
            state.Apply(merged, [Fact("gusts:1", ["VS"]), Fact("gusts:2", ["VS"], expires: Dec15.AddHours(1))], Dec15);
            state.Apply(merged, [Fact("gusts:3", ["VS"]), Fact("gusts:1", ["VS"], "there was a flood")], Dec15);
            Assert.Equal(3, state.Of("gusts").Count);                                       // merged by id, the newer one wins
            Assert.Equal("there was a flood", state.Of("gusts").Single(f => f.Id == "gusts:1").What);
            state.Apply(merged, [], Dec15.AddHours(2));                                     // an empty merge keeps the rest, minus gusts:2 which expired
            Assert.Equal(["gusts:1", "gusts:3"], state.Of("gusts").Select(f => f.Id).Order().ToArray());
            state.Save();
            var back = new State(path);
            back.Load(Dec15.AddHours(2));
            Assert.Equal(3, back.All.Count());
            var late = new State(path);
            late.Load(Dec15.AddHours(11));                                                  // everything expires at +10 h
            Assert.Empty(late.All);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void ALineIsKeptByWhatTheFactSaysNotByWhenItWasMade()
    {
        var f = Fact("t:a", ["VS"]);
        Assert.Equal(LineStore.Key(f), LineStore.Key(f with { Published = Dec15.AddHours(5), Expires = Dec15.AddHours(30), Url = "https://x" }));
        Assert.NotEqual(LineStore.Key(f), LineStore.Key(f with { What = "there was a flood" }));
    }

    [Fact]
    public async Task OnlyNewFactsAreAskedOfTheModelWithinTheBudget()
    {
        string dir = TempDir();
        try
        {
            var store = new LineStore(Path.Combine(dir, "lines.json"));
            var facts = Enumerable.Range(0, 4).Select(i => Fact("t:" + i, ["VS"], "there was a fire" + new string('x', i))).ToList();
            store.Set(facts[0], "Kept already.", NewsWriter.By.Model);
            using var model = new ModelClient("http://127.0.0.1:1/v1", "none");
            Assert.Equal(0, await store.Ask(facts, model, model, TimeSpan.Zero, () => false, _ => { }, default));                // no budget
            Assert.Equal(0, await store.Ask(facts, model, model, TimeSpan.FromMinutes(1), () => true, _ => { }, default));       // something else is due
            // a dead server answers nothing: no line is stored as the model's last word, so the fact is asked about again next round
            Assert.Equal(0, await store.Ask(facts, model, model, TimeSpan.FromMinutes(1), () => false, _ => { }, default));
            Assert.Null(store.Get(facts[1]));
            Assert.Equal("Kept already.", store.Get(facts[0])!.Text);
            store.Set(facts[3], "Gone soon.", NewsWriter.By.Written);
            store.Save(facts.Take(3));
            var back = new LineStore(Path.Combine(dir, "lines.json"));
            back.Load();
            Assert.Equal("Kept already.", back.Get(facts[0])!.Text);
            Assert.Null(back.Get(facts[3]));                                                                               // not live any more: pruned
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task TheFetcherSpeaksOnlyHttps()
    {
        using var f = new Fetcher();
        var e = await Assert.ThrowsAsync<FetchException>(() => f.Get("http://example.org/x"));
        Assert.Contains("https", e.Message);
    }

    sealed class Answers(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public readonly List<(string Host, string? Key)> Seen = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Seen.Add((r.RequestUri!.Host, r.Headers.Authorization?.Parameter));
            return Task.FromResult(answer(r));
        }
    }

    [Fact]
    public async Task TheKeyIsNotSentToTheHostARedirectPointsAt()
    {
        var net = new Answers(r =>
        {
            if (r.RequestUri!.Host == "b.example") return new(HttpStatusCode.OK) { Content = new StringContent("ok") };
            var go = new HttpResponseMessage(HttpStatusCode.Redirect);
            go.Headers.Location = new Uri("https://b.example/file");
            return go;
        });
        using var f = new Fetcher(handler: net);
        Assert.Equal("ok", Encoding.UTF8.GetString(await f.Get("https://a.example/x", "test-key")));
        Assert.Equal([("a.example", "test-key"), ("b.example", null)], net.Seen);
    }

    [Fact]
    public async Task AHostThatSaysSlowDownIsLeftAlone()
    {
        var net = new Answers(_ => new(HttpStatusCode.TooManyRequests) { Headers = { RetryAfter = new(TimeSpan.FromMinutes(10)) } });
        using var f = new Fetcher(handler: net);
        var e = await Assert.ThrowsAsync<FetchException>(() => f.Get("https://a.example/x"));
        Assert.Equal(TimeSpan.FromMinutes(10), e.RetryAfter);
        await Assert.ThrowsAsync<FetchException>(() => f.Get("https://a.example/y"));
        Assert.Single(net.Seen);                                      // the second was refused here, not asked
    }

    [Fact]
    public void CsvReadsQuotedFieldsByHeaderAndReportsBrokenRows()
    {
        var c = Ctx(Noon);
        var rows = Csv.Table("a;b;c\r\n1;\"x; \"\"y\"\"\";3\r\n4;5\r\n6;7;8\n", c);
        Assert.Equal(2, rows.Count);
        Assert.Equal("x; \"y\"", rows[0]["b"]);
        Assert.Equal("8", rows[1]["c"]);
        Assert.Equal(1, c.Unread);
        Assert.Equal("1", Csv.Table("#A|B\n1|\"2\n", null, '|')[0]["A"]);   // the pipe text has no quoting
    }
}
