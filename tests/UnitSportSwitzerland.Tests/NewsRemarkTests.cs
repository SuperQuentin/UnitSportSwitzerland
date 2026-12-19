using System.Text.Json;
using System.Text.Json.Serialization;
using UnitSport.Npc.News;
using Xunit;

namespace UnitSport.Tests;

/// <summary>Remarks (#2412): the lighter check, the written fallback, the choice by seed, and packs old and new games both read.</summary>
public class NewsRemarkTests
{
    static readonly DateTime Now = new(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);

    static NewsFact Slf() => new()
    {
        Id = "slf:1", Kind = NewsKind.Avalanche, What = "the avalanche danger is considerable (level 3 of 5)", Where = "in the Haut Val de Bagnes area",
        When = "until 17:00 on 15 December", Numbers = ["3", "17:00", "15.12"], Names = [["Haut Val de Bagnes"]], Source = "the avalanche institute SLF",
        Expires = Now.AddHours(5), Cantons = ["VS"],
    };

    static NewsFact Quake() => new()
    {
        Id = "sed:1", Kind = NewsKind.Quake, What = "there was an earthquake of magnitude 3.1", Where = "near Sierre", When = "on 16 December at 14:05",
        Numbers = ["3.1", "16.12", "14:05"], Names = [["Sierre"]], Source = "the Swiss Seismological Service", Expires = Now.AddHours(5), Cantons = ["VS"],
    };

    static NewsFact Frost() => new()
    {
        Id = "mch:1", Kind = NewsKind.Weather, What = "it will be between -3 and 4 degrees and dry", Where = "in Sion", When = "on 16 December",
        Numbers = ["-3", "4", "16.12"], Names = [["Sion"]], Source = "MeteoSwiss", Expires = Now.AddHours(5), Cantons = ["VS"],
    };

    // one fact of each kind, with the shape the parsers give
    public static IEnumerable<object[]> OfEveryKind() =>
    [
        [Slf()], [Quake()], [Frost()],
        [Frost() with { Kind = NewsKind.Weather, What = "there was a gust of wind of 85 km/h", Where = "at Saentis", Numbers = ["85", "14:00", "15.12"], Names = [["Saentis"]] }],
        [Quake() with { Kind = NewsKind.Rail, What = "trains are delayed", Where = "around Sierre and Visp", Names = [["Sierre"], ["Visp"]], Numbers = [] }],
        [Quake() with { Kind = NewsKind.Road, What = "buses are cancelled", Where = "around Sierre", Numbers = [] }],
        [Quake() with { Kind = NewsKind.Fire, What = "there was a fire", Where = "in Sierre", Numbers = [] }],
        [Quake() with { Kind = NewsKind.Accident, What = "there was an accident with 2 injured", Where = "in Sierre", Numbers = ["2"] }],
        [Quake() with { Kind = NewsKind.Police, What = "the police arrested a man", Where = "in Sierre", Numbers = [] }],
        [Quake() with { Kind = NewsKind.Event, What = "there is an event called Basel Tattoo", Where = "at the Messe", Names = [["Basel Tattoo"]], Numbers = [] }],
        [Quake() with { Kind = NewsKind.Politics, What = "the council voted on the budget", Where = "in Sierre", Numbers = [] }],
        [Quake() with { Kind = NewsKind.Other, What = "the bridge was opened", Where = "in Sierre", Numbers = [] }],
    ];

    // ---- the check

    [Fact]
    public void ARemarkMayLeaveOutTheSourceTheTimeAndTheNumbers()
    {
        Assert.True(FactChecker.CheckRemark("Wow, the avalanche danger is considerable up in Bagnes, so be careful.", Slf()).Ok);
        Assert.True(FactChecker.CheckRemark("Did you hear? There was an earthquake near Sierre.", Quake()).Ok);
        Assert.True(FactChecker.CheckRemark("Apparently it is below zero in Sion, but dry.", Frost() with { What = "it will be about -3 degrees and dry" }).Ok);
        // the full check still wants all of it
        Assert.False(FactChecker.Check("Did you hear? There was an earthquake near Sierre.", Quake()).Ok);
    }

    [Theory]
    [InlineData("Did you hear? There was an earthquake near Zurich.")]            // wrong place, right subject
    [InlineData("Did you hear? There was an earthquake near Visp.")]               // sentence-initial words are not names, but the place is missing
    [InlineData("Wow, there was an earthquake.")]                                  // no place
    [InlineData("There was an earthquake of magnitude 4.1 near Sierre.")]          // changed number
    [InlineData("Two earthquakes shook the ground near Sierre.")]                  // invented count
    [InlineData("There was an earthquake near Sierre at 14:05.")]                  // no clock time in a remark, even the right one
    [InlineData("There was an earthquake near Sierre, a minor one.")]              // made smaller
    [InlineData("There was a huge earthquake near Sierre.")]                       // made bigger
    [InlineData("There was an earthquake near Sierre tomorrow.")]                  // another day
    [InlineData("A big rockfall near Sierre.")]                                    // another subject
    public void ARemarkThatChangesOrMissesTheFactIsRejected(string remark)
    {
        Assert.False(FactChecker.CheckRemark(remark, Quake()).Ok, remark);
    }

    [Theory]
    [InlineData("The avalanche danger is low near Bagnes, be careful anyway.")]            // softened
    [InlineData("The avalanche danger near Bagnes is moderate, so take care.")]            // softened
    [InlineData("Nothing to worry about, the avalanche danger near Bagnes is small.")]     // softened
    [InlineData("The avalanche warning near Bagnes is over, no danger any more.")]         // warning over
    [InlineData("The avalanche danger near Bagnes is high, be careful.")]                  // changed up
    [InlineData("The avalanche danger near Bagnes is level 4, be careful.")]               // wrong level
    [InlineData("The avalanche danger near Bagnes is considerable, level 3 of 5, until 17:00.")] // clock time
    [InlineData("The avalanche danger near Bagnes is just considerable, be careful.")]    // shrunk
    [InlineData("The avalanche danger near Bagnes is still considerable, be careful.")]   // says it has been so before
    [InlineData("The avalanche danger near Bagnes remains considerable, be careful.")]    // says it goes on
    [InlineData("It is nice up in Bagnes, lots of snow.")]                                 // the danger is not there
    [InlineData("The avalanche danger near Chamonix is considerable, be careful.")]        // wrong place
    public void ADangerIsNeverMadeSmallerNorAWarningOver(string remark) =>
        Assert.False(FactChecker.CheckRemark(remark, Slf()).Ok, remark);

    [Fact]
    public void ALostMinusSignIsAChangedNumber()
    {
        Assert.False(FactChecker.CheckRemark("It will be 3 degrees in Sion.", Frost() with { What = "it will be about -3 degrees and dry", Numbers = ["-3"] }).Ok);
        Assert.False(FactChecker.CheckRemark("It will be 5 degrees in Sion.", Frost()).Ok);
        Assert.True(FactChecker.CheckRemark("It will be around 4 degrees in Sion, and dry.", Frost()).Ok);
        Assert.False(FactChecker.CheckRemark("Sion will be warm and dry.", Frost()).Ok);                  // a feeling the figures do not give
        Assert.False(FactChecker.CheckRemark("Sion will be mostly dry, around 4 degrees.", Frost()).Ok);  // a hedge
    }

    // ---- the fallback

    [Theory]
    [MemberData(nameof(OfEveryKind))]
    public void EveryWrittenRemarkPassesTheRemarkCheckAndIsNotTheReport(NewsFact f)
    {
        for (int i = 0; i < NewsWriter.RemarkCount; i++)
        {
            string r = NewsWriter.Casual(f, i);
            Assert.True(FactChecker.CheckRemark(r, f).Ok, $"{f.Kind} {i}: {r} -> {FactChecker.CheckRemark(r, f)}");
            Assert.DoesNotContain(f.Source, r);
            Assert.DoesNotContain("level", r);
        }
        Assert.Equal(NewsWriter.RemarkCount, Enumerable.Range(0, NewsWriter.RemarkCount).Select(i => NewsWriter.Casual(f, i)).Distinct().Count());
    }

    [Theory]
    [InlineData("low", 1)]
    [InlineData("considerable", 3)]
    public void AWrittenRemarkAboutADangerIsTheSameForEveryLevel(string word, int level)
    {
        var f = Slf() with { What = $"the avalanche danger is {word} (level {level} of 5)", Numbers = [level.ToString()] };
        for (int i = 0; i < NewsWriter.RemarkCount; i++)
        {
            string r = NewsWriter.Casual(f, i);
            Assert.True(FactChecker.CheckRemark(r, f).Ok, r);
            // "take care" over a low danger makes it bigger than it is; "not to be taken lightly" over a moderate one too
            Assert.DoesNotMatch("(?i)care|careful|light|serious|worry|safe", r);
        }
    }

    static NewsWriter.Ask Replies(params string?[] replies)
    {
        int i = 0;
        return (_, _, _) => Task.FromResult(i < replies.Length ? replies[i++] : null);
    }

    [Fact]
    public async Task ARejectedRemarkBecomesAWrittenOneNeverTheReport()
    {
        var f = Quake();
        var set = await NewsWriter.RemarksAsync(f, (_, _, _) => Task.FromResult<string?>("A huge earthquake near Zurich."));
        Assert.NotNull(set);
        Assert.Equal(3, set!.Templates);
        Assert.Equal(6, set.Rejected);                                  // two tries each
        Assert.All(set.Lines, l => { Assert.NotEqual(NewsWriter.Written(f), l); Assert.True(FactChecker.CheckRemark(l, f).Ok); });
    }

    [Fact]
    public async Task GoodRemarksAreKeptAndAnotherWithTheSameOpeningIsNot()
    {
        var f = Quake();
        var set = await NewsWriter.RemarksAsync(f, Replies(
            "Did you hear? There was an earthquake near Sierre.",
            "Did you hear? Something shook near Sierre, a small earthquake.",                 // same opening and "small": rejected
            "Did you hear? There was a quake near Sierre.",                                   // same opening: rejected again, so written
            "The ground shook near Sierre, an earthquake of magnitude 3.1.",
            "Near Sierre there was a quake, my neighbour says."));
        Assert.NotNull(set);
        Assert.Equal("Did you hear? There was an earthquake near Sierre.", set!.Lines[0]);
        Assert.Equal(NewsWriter.Casual(f, 1), set.Lines[1]);
        Assert.Equal("The ground shook near Sierre, an earthquake of magnitude 3.1.", set.Lines[2]);
        Assert.Equal(1, set.Templates);
    }

    [Fact]
    public async Task NoAnswerAtAllIsNotWrittenDown_ButNoModelGivesTheWrittenOnes()
    {
        Assert.Null(await NewsWriter.RemarksAsync(Quake(), (_, _, _) => Task.FromResult<string?>(null)));
        var set = await NewsWriter.RemarksAsync(Quake(), null);
        Assert.Equal(3, set!.Templates);
        Assert.Equal(0, set.Replies);
    }

    // ---- the choice by seed

    [Fact]
    public void ASeedPicksOneRemarkAndTheReportIsTheFullLine()
    {
        var e = new NewsEntry(Quake(), "The Swiss Seismological Service says there was an earthquake of magnitude 3.1 near Sierre on 16 December at 14:05.", NewsWriter.By.Model)
        { Remarks = ["a", "b", "c"] };
        Assert.Equal(e.Remark(7), e.Remark(7));
        Assert.Equal(["a", "b", "c"], Enumerable.Range(0, 3).Select(e.Remark));
        Assert.Contains(e.Remark(int.MinValue), e.Remarks);
        Assert.Contains(e.Remark(-5), e.Remarks);
        Assert.Equal(e.Line, e.Report);
        // a pack without remarks still gives a casual one, by seed
        var bare = e with { Remarks = [] };
        Assert.Equal(NewsWriter.Casual(Quake(), 1), bare.Remark(1));
        Assert.NotEqual(bare.Remark(0), bare.Remark(1));
    }

    // ---- packs: games built before #2412 read the new ones, the new game reads the old ones

    // the shape of a pack in a game built before #2412: no Remarks anywhere
    sealed record OldEntry(NewsFact Fact, string Line, NewsWriter.By By);
    sealed record OldPack(int Version, string Region, DateTime Made, OldEntry[] Entries);
    static readonly JsonSerializerOptions Plain = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Converters = { new JsonStringEnumConverter() } };

    [Fact]
    public void AnOlderGameReadsAPackWithRemarksAndIgnoresThem()
    {
        var pack = new NewsPack(NewsPack.Format, "VS", Now, [new NewsEntry(Quake(), "Report.", NewsWriter.By.Model) { Remarks = ["One.", "Two.", "Three."] }]);
        string json = pack.ToJson();
        Assert.Contains("\"remarks\"", json);
        Assert.Equal(1, NewsPack.Format);                               // the version did not move: an older game does not refuse the file
        var old = JsonSerializer.Deserialize<OldPack>(json, Plain)!;
        Assert.Equal("Report.", old.Entries.Single().Line);
        Assert.Equal("sed:1", old.Entries.Single().Fact.Id);
        Assert.NotNull(NewsPack.Parse(System.Text.Encoding.UTF8.GetBytes(json), "VS"));
    }

    [Fact]
    public void ThisGameReadsAPackFromBeforeRemarksAndOneWithBadRemarks()
    {
        string oldJson = JsonSerializer.Serialize(new OldPack(1, "VS", Now, [new OldEntry(Quake(), "Report.", NewsWriter.By.Written)]), Plain);
        Assert.DoesNotContain("remarks", oldJson);
        var p = NewsPack.Parse(System.Text.Encoding.UTF8.GetBytes(oldJson), "VS")!;
        Assert.Empty(p.Entries.Single().Remarks);
        Assert.Equal("Report.", p.Entries.Single().Report);
        Assert.True(FactChecker.CheckRemark(p.Entries.Single().Remark(3), Quake()).Ok);

        string bad = oldJson.Replace("\"by\"", "\"remarks\":[\"fine one\",\"<script>\",null,\"see http://x.example\"],\"by\"");
        var q = NewsPack.Parse(System.Text.Encoding.UTF8.GetBytes(bad), "VS")!;
        Assert.Equal(["fine one"], q.Entries.Single().Remarks);          // only what could be said
        var nul = NewsPack.Parse(System.Text.Encoding.UTF8.GetBytes(oldJson.Replace("\"by\"", "\"remarks\":null,\"by\"")), "VS")!;
        Assert.Empty(nul.Entries.Single().Remarks);
    }
}
