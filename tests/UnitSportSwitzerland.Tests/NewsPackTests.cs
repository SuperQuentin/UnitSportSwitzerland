using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using UnitSport.Npc.News;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The news writer, the pack formats, the book and the pack store (src/Npc/News/, linked in, #2347).</summary>
public class NewsPackTests : IDisposable
{
    static readonly DateTime Now = new(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);
    readonly string _dir = Path.Combine(Path.GetTempPath(), "newspack-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    static NewsFact Fact(string id = "sed:1", DateTime? expires = null) => new()
    {
        Id = id, Kind = NewsKind.Quake, What = "there was an earthquake of magnitude 3.1", Where = "near Sierre", When = "on 16 December at 14:05",
        Numbers = ["3.1", "16.12", "14:05"], Names = [["Sierre"]], Source = "the Swiss Seismological Service",
        Expires = expires ?? Now.AddHours(6), Cantons = ["VS"], Place = new NewsPlace("Sierre", "VS", 46.29, 7.53),
    };

    const string Good = "The Swiss Seismological Service says there was an earthquake of magnitude 3.1 near Sierre on 16 December at 14:05.";

    static NewsEntry Entry(string id, DateTime? expires = null) => new(Fact(id, expires), $"Line {id}.", NewsWriter.By.Written);

    static NewsPack Pack(string region, params NewsEntry[] e) => new(NewsPack.Format, region, Now, e);

    // ---- NewsWriter

    static NewsWriter.Ask Replies(List<string> users, params string?[] replies)
    {
        int i = 0;
        return (_, user, _) => { users.Add(user); return Task.FromResult(i < replies.Length ? replies[i++] : null); };
    }

    [Fact]
    public async Task WriterKeepsTheModelLine()
    {
        var (line, by) = await NewsWriter.WriteAsync(Fact(), Replies([], "  \"" + Good + "\"  "));
        Assert.Equal(Good, line);
        Assert.Equal(NewsWriter.By.Model, by);
    }

    [Fact]
    public async Task WriterRetriesWithWhatWasLeftOut()
    {
        var users = new List<string>();
        var (line, by) = await NewsWriter.WriteAsync(Fact(), Replies(users,
            "The Swiss Seismological Service says there was an earthquake of magnitude 3.1 near Sierre on 16 December.", Good));
        Assert.Equal(Good, line);
        Assert.Equal(NewsWriter.By.Retry, by);
        Assert.Equal(2, users.Count);
        Assert.Contains("You must say: 14:05", users[1]);
    }

    [Fact]
    public async Task WriterFallsBackToTheWrittenLine()
    {
        var f = Fact();
        var (line, by) = await NewsWriter.WriteAsync(f, Replies([], "It shook a bit.", "Something shook."));
        Assert.Equal(NewsWriter.By.Written, by);
        Assert.Equal(NewsWriter.Written(f), line);
    }

    [Fact]
    public async Task WriterRefusesAnUnspeakableLine()
    {
        var f = Fact();
        var (line, by) = await NewsWriter.WriteAsync(f, Replies([], Good + " See https://example.org", Good + " <b>"));
        Assert.Equal(NewsWriter.By.Written, by);
        Assert.Equal(NewsWriter.Written(f), line);
    }

    [Fact]
    public async Task WriterWithoutAModelOrAReply()
    {
        var f = Fact();
        Assert.Equal((NewsWriter.Written(f), NewsWriter.By.Written), await NewsWriter.WriteAsync(f, null));
        Assert.Equal((NewsWriter.Written(f), NewsWriter.By.Written), await NewsWriter.WriteAsync(f, Replies([])));
    }

    [Theory]
    [InlineData("a")]
    [InlineData("b")]
    [InlineData("c")]
    public void EveryWrittenFrameKeepsTheFacts(string id)
    {
        var f = Fact(id);
        string line = NewsWriter.Written(f);
        Assert.True(FactChecker.Check(line, f).Ok, line + ": " + FactChecker.Check(line, f));
        Assert.True(NewsWriter.Speakable(line));
    }

    [Fact]
    public void WrittenFramesAreAllUsed() =>
        Assert.Equal(3, new[] { "a", "b", "c" }.Select(id => NewsWriter.Written(Fact(id))[..8]).Distinct().Count());

    // ---- NewsPack and NewsIndex

    [Fact]
    public void PackRoundTrips()
    {
        var p = Pack("VS", new NewsEntry(Fact("x"), Good, NewsWriter.By.Retry));
        var back = NewsPack.Parse(Encoding.UTF8.GetBytes(p.ToJson()), "VS");
        Assert.NotNull(back);
        Assert.Equal(p.Made, back.Made);
        var e = Assert.Single(back.Entries);
        Assert.Equal(Good, e.Line);
        Assert.Equal(NewsWriter.By.Retry, e.By);
        Assert.Equal(NewsKind.Quake, e.Fact.Kind);
        Assert.Equal(["3.1", "16.12", "14:05"], e.Fact.Numbers);
        Assert.Equal("Sierre", e.Fact.Names[0][0]);
        Assert.Equal(new NewsPlace("Sierre", "VS", 46.29, 7.53), e.Fact.Place);
    }

    [Fact]
    public void PackRejectsWhatIsNotOurs()
    {
        byte[] ok = Encoding.UTF8.GetBytes(Pack("VS", Entry("a")).ToJson());
        Assert.Null(NewsPack.Parse(ok, "BE"));
        Assert.Null(NewsPack.Parse(Encoding.UTF8.GetBytes(Pack("VS", Entry("a")).ToJson().Replace("\"version\":1", "\"version\":2")), "VS"));
        Assert.Null(NewsPack.Parse("{ not json"u8, "VS"));
        Assert.Null(NewsPack.Parse(""u8, "VS"));
        Assert.Null(NewsPack.Parse("""{"version":1,"region":"VS","made":"2026-12-16T12:00:00Z"}"""u8, "VS"));
    }

    [Fact]
    public void PackDropsAnUnspeakableEntry()
    {
        var p = Pack("VS", Entry("a"), new NewsEntry(Fact("b"), "see https://example.org", NewsWriter.By.Model));
        var back = NewsPack.Parse(Encoding.UTF8.GetBytes(p.ToJson()), "VS")!;
        Assert.Equal("a", Assert.Single(back.Entries).Fact.Id);
    }

    [Fact]
    public void IndexRoundTripsAndRejects()
    {
        var i = new NewsIndex(NewsPack.Format, Now, new() { ["VS"] = "AB", ["CH"] = "CD", ["../x"] = "EF", ["vs"] = "GH", ["VSX"] = "IJ" });
        var back = NewsIndex.Parse(Encoding.UTF8.GetBytes(i.ToJson()))!;
        Assert.Equal(["CH", "VS"], back.Packs.Keys.Order());
        Assert.Equal("AB", back.Packs["VS"]);
        Assert.Null(NewsIndex.Parse(Encoding.UTF8.GetBytes(i.ToJson().Replace("\"version\":1", "\"version\":9"))));
        Assert.Null(NewsIndex.Parse("[1,2"u8));
        Assert.Null(NewsIndex.Parse("""{"version":1}"""u8));
    }

    [Theory]
    [InlineData("VS", true)]
    [InlineData("CH", true)]
    [InlineData("../x", false)]
    [InlineData("v", false)]
    [InlineData("Vs", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void RegionCodes(string? code, bool ok) => Assert.Equal(ok, NewsPack.IsRegion(code));

    // ---- NewsBook

    [Fact]
    public void BookGivesCantonThenCountryAndHidesTheExpired()
    {
        var book = new NewsBook([
            Pack("VS", Entry("a"), Entry("old", Now.AddMinutes(-1)), Entry("dup")),
            Pack("CH", Entry("b"), Entry("dup"), Entry("old2", Now.AddDays(-1))),
            Pack("BE", Entry("be"))]);
        Assert.Equal(["a", "dup", "b"], book.For("VS", Now).Select(e => e.Fact.Id));
        Assert.Equal(["b", "dup"], book.For("ZH", Now).Select(e => e.Fact.Id));
        Assert.Equal(["b", "dup"], book.For("CH", Now).Select(e => e.Fact.Id));
        Assert.Equal(["a", "dup", "b"], book.For("VS", Now.AddHours(5)).Select(e => e.Fact.Id));
        Assert.Empty(book.For("VS", Now.AddHours(7)));
        Assert.Equal(7, book.Count);
        Assert.Equal(Now, book.Made);
    }

    [Fact]
    public void EmptyBook()
    {
        Assert.Equal(0, NewsBook.Empty.Count);
        Assert.Empty(NewsBook.Empty.For("VS", Now));
    }

    // ---- NewsPackStore

    sealed class Fake : HttpMessageHandler
    {
        public readonly Dictionary<string, byte[]> Files = [];
        public readonly List<string> Asked = [];
        public bool Down;
        public long? ClaimLength;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string name = request.RequestUri!.Segments[^1];
            Asked.Add(name);
            if (Down) throw new HttpRequestException("connection refused");
            if (!Files.TryGetValue(name, out var body)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            var r = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
            if (ClaimLength != null) r.Content.Headers.ContentLength = ClaimLength;
            return Task.FromResult(r);
        }

        public void Publish(params NewsPack[] packs)
        {
            Files.Clear();
            var hashes = new Dictionary<string, string>();
            foreach (var p in packs)
            {
                Files[p.Region + ".json"] = Encoding.UTF8.GetBytes(p.ToJson());
                hashes[p.Region] = NewsIndex.Hash(Files[p.Region + ".json"]);
            }
            Files["index.json"] = Encoding.UTF8.GetBytes(new NewsIndex(NewsPack.Format, Now, hashes).ToJson());
        }
    }

    static readonly Uri Base = new("http://news.test/news/");

    static string Ids(NewsBook b) => string.Join(",", b.For("VS", Now).Select(e => e.Fact.Id));

    [Fact]
    public async Task FirstSyncFetchesEverythingAndWritesTheFolder()
    {
        var fake = new Fake();
        fake.Publish(Pack("VS", Entry("a")), Pack("CH", Entry("b")));
        using var http = new HttpClient(fake);
        var book = await NewsPackStore.SyncAsync(http, Base, _dir, default);
        Assert.Equal("a,b", Ids(book!));
        Assert.Equal(3, fake.Asked.Count);
        Assert.Equal("index.json", fake.Asked[0]);
        Assert.Equal(["CH.json", "VS.json", "index.json"], Directory.GetFiles(_dir).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal("a,b", Ids(NewsPackStore.Load(_dir)));
    }

    [Fact]
    public async Task UnchangedSyncAsksForTheIndexOnly()
    {
        var fake = new Fake();
        fake.Publish(Pack("VS", Entry("a")), Pack("CH", Entry("b")));
        using var http = new HttpClient(fake);
        await NewsPackStore.SyncAsync(http, Base, _dir, default);
        fake.Asked.Clear();
        var book = await NewsPackStore.SyncAsync(http, Base, _dir, default);
        Assert.Equal("a,b", Ids(book!));
        Assert.Equal(["index.json"], fake.Asked);
    }

    [Fact]
    public async Task ChangedPackIsTheOnlyOneFetchedAndRemovedOnesDeleted()
    {
        var fake = new Fake();
        fake.Publish(Pack("VS", Entry("a")), Pack("CH", Entry("b")), Pack("BE", Entry("be")));
        using var http = new HttpClient(fake);
        await NewsPackStore.SyncAsync(http, Base, _dir, default);
        fake.Asked.Clear();
        fake.Publish(Pack("VS", Entry("a")), Pack("CH", Entry("b"), Entry("c")));
        var book = await NewsPackStore.SyncAsync(http, Base, _dir, default);
        Assert.Equal("a,b,c", Ids(book!));
        Assert.Equal(["index.json", "CH.json"], fake.Asked);
        Assert.False(File.Exists(Path.Combine(_dir, "BE.json")));
        Assert.Equal("a,b,c", Ids(NewsPackStore.Load(_dir)));
    }

    [Fact]
    public async Task HashMismatchKeepsTheCachedPackAndAsksAgain()
    {
        var fake = new Fake();
        fake.Publish(Pack("VS", Entry("a")), Pack("CH", Entry("b")));
        using var http = new HttpClient(fake);
        await NewsPackStore.SyncAsync(http, Base, _dir, default);

        // the service is rewriting: the index already names the new CH, the file is still the old one
        var oldCh = fake.Files["CH.json"];
        fake.Publish(Pack("VS", Entry("a")), Pack("CH", Entry("b"), Entry("c")));
        fake.Files["CH.json"] = oldCh;
        fake.Asked.Clear();
        Assert.Equal("a,b", Ids((await NewsPackStore.SyncAsync(http, Base, _dir, default))!));
        Assert.Equal("a,b", Ids(NewsPackStore.Load(_dir)));

        // the next sync asks again, and gets the new one
        fake.Publish(Pack("VS", Entry("a")), Pack("CH", Entry("b"), Entry("c")));
        fake.Asked.Clear();
        Assert.Equal("a,b,c", Ids((await NewsPackStore.SyncAsync(http, Base, _dir, default))!));
        Assert.Equal(["index.json", "CH.json"], fake.Asked);
    }

    [Fact]
    public async Task HashMismatchOnAFirstSyncLeavesThePackOut()
    {
        var fake = new Fake();
        fake.Publish(Pack("VS", Entry("a")), Pack("CH", Entry("b")));
        fake.Files["CH.json"] = Encoding.UTF8.GetBytes(Pack("CH", Entry("evil")).ToJson());
        using var http = new HttpClient(fake);
        Assert.Equal("a", Ids((await NewsPackStore.SyncAsync(http, Base, _dir, default))!));
        Assert.False(File.Exists(Path.Combine(_dir, "CH.json")));
    }

    [Fact]
    public async Task OversizedPackIsRefusedWhileReading()
    {
        var fake = new Fake();
        fake.Publish(Pack("VS", Entry("a")));
        // a pack over the limit whose hash the index states: only the size stops it
        byte[] big = Encoding.UTF8.GetBytes(Pack("CH", Entry("b")).ToJson() + new string(' ', NewsPack.MaxBytes));
        fake.Files["CH.json"] = big;
        fake.Files["index.json"] = Encoding.UTF8.GetBytes(new NewsIndex(NewsPack.Format, Now,
            new() { ["VS"] = NewsIndex.Hash(fake.Files["VS.json"]), ["CH"] = NewsIndex.Hash(big) }).ToJson());
        using var http = new HttpClient(fake);
        Assert.Equal("a", Ids((await NewsPackStore.SyncAsync(http, Base, _dir, default))!));
        Assert.False(File.Exists(Path.Combine(_dir, "CH.json")));

        // a server that claims a small body but sends a big one is stopped by the count, not the header
        fake.ClaimLength = 10;
        Assert.Equal("a", Ids((await NewsPackStore.SyncAsync(http, Base, _dir, default))!));
    }

    [Fact]
    public async Task NoIndexYetIsNullAndTheCacheStays()
    {
        var fake = new Fake();
        fake.Publish(Pack("VS", Entry("a")));
        using var http = new HttpClient(fake);
        await NewsPackStore.SyncAsync(http, Base, _dir, default);
        fake.Files.Clear();
        Assert.Null(await NewsPackStore.SyncAsync(http, Base, _dir, default));
        Assert.Equal("a", Ids(NewsPackStore.Load(_dir)));
    }

    [Fact]
    public async Task BrokenIndexThrowsAndTheCacheStays()
    {
        var fake = new Fake();
        fake.Publish(Pack("VS", Entry("a")));
        using var http = new HttpClient(fake);
        await NewsPackStore.SyncAsync(http, Base, _dir, default);
        fake.Files["index.json"] = "{ nope"u8.ToArray();
        await Assert.ThrowsAsync<InvalidDataException>(() => NewsPackStore.SyncAsync(http, Base, _dir, default));
        Assert.Equal("a", Ids(NewsPackStore.Load(_dir)));
    }

    [Fact]
    public async Task ServerGoneThenLoadGivesTheSameBook()
    {
        var fake = new Fake();
        fake.Publish(Pack("VS", Entry("a")), Pack("CH", Entry("b")));
        using var http = new HttpClient(fake);
        var online = await NewsPackStore.SyncAsync(http, Base, _dir, default);
        fake.Down = true;
        await Assert.ThrowsAsync<HttpRequestException>(() => NewsPackStore.SyncAsync(http, Base, _dir, default));
        var offline = NewsPackStore.Load(_dir);
        Assert.Equal(Ids(online!), Ids(offline));
        Assert.Equal(online!.Count, offline.Count);
    }

    [Fact]
    public void LoadNeverThrows()
    {
        Assert.Equal(0, NewsPackStore.Load(Path.Combine(_dir, "nothing")).Count);
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "index.json"), "garbage");
        Assert.Equal(0, NewsPackStore.Load(_dir).Count);

        var good = Pack("VS", Entry("a"));
        byte[] vs = Encoding.UTF8.GetBytes(good.ToJson());
        File.WriteAllBytes(Path.Combine(_dir, "VS.json"), vs);
        File.WriteAllText(Path.Combine(_dir, "CH.json"), "garbage");
        File.WriteAllText(Path.Combine(_dir, "index.json"), new NewsIndex(NewsPack.Format, Now,
            new() { ["VS"] = NewsIndex.Hash(vs), ["CH"] = "00", ["BE"] = "00" }).ToJson());
        Assert.Equal("a", Ids(NewsPackStore.Load(_dir)));
    }

    [Fact]
    public async Task FrenchCultureChangesNothing()
    {
        var saved = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("fr-CH");
        try
        {
            var fake = new Fake();
            fake.Publish(Pack("VS", Entry("a")), Pack("CH", Entry("b")));
            using var http = new HttpClient(fake);
            Assert.Equal("a,b", Ids((await NewsPackStore.SyncAsync(http, Base, _dir, default))!));
            fake.Asked.Clear();
            await NewsPackStore.SyncAsync(http, Base, _dir, default);
            Assert.Equal(["index.json"], fake.Asked);
            Assert.Equal("a,b", Ids(NewsPackStore.Load(_dir)));
        }
        finally { CultureInfo.CurrentCulture = saved; }
    }
}
