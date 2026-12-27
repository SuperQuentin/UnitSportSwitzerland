using System.IO;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Info;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>Spoken announcements without a voice (#3026): the clips, the queue, the stitching and the hall, with tones for clips.</summary>
public class AirportVoiceTests
{
    private static readonly InfoPlace Site = new(20, 5, new Dictionary<string, string>());
    private static readonly DateTime Noon = new(2027, 7, 15, 10, 0, 0, DateTimeKind.Utc);
    private static readonly Lazy<List<SpokenClip>> Wanted = new(() => VoiceList.OfRecordedWeeks(typeof(AirportVoiceTests).Assembly));

    private static string List() => File.ReadAllText(Path.Combine(Root(), "tools", "AirportVoice", "clips-to-record.tsv"));

    private static string Root()
    {
        string? d = AppContext.BaseDirectory;
        while (d != null && !File.Exists(Path.Combine(d, "UnitSportSwitzerland.sln"))) d = Path.GetDirectoryName(d);
        return d!;
    }

    private static FlightPlanBook Book(string code, FlightClockMode mode = FlightClockMode.Real)
    {
        var library = new FlightLibrary(FlightLibrary.Recorded(typeof(AirportVoiceTests).Assembly));
        return library.Book(library.FindAirport(code)!.Icao, new FlightClock(mode, Noon, new DateOnly(2027, 7, 15), mode == FlightClockMode.Game ? [new SkyAnchor(0, 600, 24)] : []))!;
    }

    private static string Cut(InfoCall call, StreetLanguage l, string number, string city, string place, string time) =>
        string.Join(" / ", SpokenCut.Line(call, l, "Swiss", number, city, place, time)!.Select(p => p.Clip.Say + (p.Clip.End ? "." : "")));

    [Fact]
    public void ALineIsCutAsAirportsStitchIt()
    {
        Assert.Equal("dernier appel pour le vol / Swiss / elle / ixe / un / zéro / un / trois / à destination / de Londres / porte / ah / cinq / deux.",
            Cut(InfoCall.FinalCall, StreetLanguage.French, "LX 1013", "Londres", "A52", ""));
        Assert.Equal("Swiss / Flug / Ell / Ix / sieben / nach / Rom / ist verspätet. / Neue Abflugzeit / vierzehn Uhr / fünfunddreissig.",
            Cut(InfoCall.Delay, StreetLanguage.German, "LX 7", "Rom", "", "14:35"));
        Assert.Equal("Swiss / flight / ell / ex / seven / to / Rome / is delayed. / the new departure time is / nine / oh five.",
            Cut(InfoCall.Delay, StreetLanguage.English, "LX 7", "Rome", "", "09:05"));
        Assert.EndsWith("a / vingt et une / minutes de retard.", Cut(InfoCall.DelayMinutes, StreetLanguage.French, "LX 7", "Rome", "", "21"));
        // no clips: another language, a sign nobody can read out, a longer delay
        Assert.Null(SpokenCut.Line(InfoCall.Belt, StreetLanguage.Italian, "Swiss", "LX 7", "Roma", "1", ""));
        Assert.Null(SpokenCut.Line(InfoCall.Belt, StreetLanguage.English, "Swiss", "LX 7", "Rome", "1/2", ""));
        Assert.Null(SpokenCut.Line(InfoCall.DelayMinutes, StreetLanguage.English, "Swiss", "LX 7", "Rome", "", "120"));
    }

    [Theory]
    [InlineData("Londres", "de Londres")]
    [InlineData("Athènes", "d’Athènes")]
    [InlineData("Édimbourg", "d’Édimbourg")]
    [InlineData("İzmir", "d’İzmir")]
    [InlineData("Helsinki", "d’Helsinki")]
    [InlineData("Hambourg", "de Hambourg")]
    [InlineData("Hanovre", "de Hanovre")]
    [InlineData("Hong Kong", "de Hong Kong")]
    [InlineData("Le Caire", "du Caire")]
    [InlineData("Les Sables", "des Sables")]
    [InlineData("La Havane", "de La Havane")]
    [InlineData("Leeds", "de Leeds")]
    public void FrenchPutsItsDeBeforeATown(string city, string said)
    {
        Assert.Equal(said, SpokenWords.Placed(city, StreetLanguage.French));
        Assert.All([StreetLanguage.German, StreetLanguage.Italian, StreetLanguage.English], l => Assert.Equal(city, SpokenWords.Placed(city, l)));
    }

    /// <summary>Every town of every recorded week, though French is spoken at one airport only: caption and clips say the same.</summary>
    [Fact]
    public void NoFrenchSentenceHasABareDeBeforeAVowelOrAnArticle()
    {
        var library = new FlightLibrary(FlightLibrary.Recorded(typeof(AirportVoiceTests).Assembly));
        string[] towns = [.. library.Airports.SelectMany(a => VoiceList.Names(library, a).Cities).Distinct()];
        Assert.True(towns.Length > 100);
        foreach (string town in towns)
            foreach (var call in Enum.GetValues<InfoCall>())
            {
                string time = call == InfoCall.DelayMinutes ? "20" : "14:35";
                string text = Announcer.Line(ClipTable.None, call, StreetLanguage.French, "Swiss", "LX 7", town, "A5", time).Text;
                Assert.DoesNotMatch(@"(?i)\b(de|du|des) (le |les |[aeiouàâäéèêëîïıİôöùûü])", text);
                string city = SpokenWords.City(town, StreetLanguage.French), placed = SpokenWords.Placed(city, StreetLanguage.French);
                Assert.Contains($" {placed}", text);
                Assert.Single(SpokenCut.Line(call, StreetLanguage.French, "Swiss", "LX 7", city, "A5", time)!, p => p.Clip.Kind == ClipKind.City && p.Clip.Say == placed);
            }
    }

    [Theory]
    [InlineData(StreetLanguage.French, "00:00", "zéro heure")]
    [InlineData(StreetLanguage.French, "01:01", "une heure une")]
    [InlineData(StreetLanguage.French, "21:21", "vingt et une heures vingt et une")]
    [InlineData(StreetLanguage.German, "01:01", "ein Uhr eins")]
    [InlineData(StreetLanguage.German, "21:30", "einundzwanzig Uhr dreissig")]
    [InlineData(StreetLanguage.English, "14:00", "fourteen hundred")]
    [InlineData(StreetLanguage.English, "20:42", "twenty forty-two")]
    public void TimesAreReadAsPeopleReadThem(StreetLanguage l, string time, string said)
    {
        var t = TimeOnly.ParseExact(time, "HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        var (hour, minutes) = SpokenWords.Time(l, t.Hour, t.Minute);
        Assert.Equal(said, minutes == null ? hour : $"{hour} {minutes}");
    }

    [Fact]
    public void EveryClipHasAFileOfItsOwn()
    {
        Assert.InRange(Wanted.Value.Count, 500, 3000);
        // on a disk that takes "A" for "a" too, and what sounds alike is one
        Assert.Equal(Wanted.Value.Count, Wanted.Value.Select(c => (c.Language, c.Say, c.End)).Distinct().Count());
        Assert.Equal(Wanted.Value.Count, Wanted.Value.Select(c => c.File).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(Wanted.Value, c => Assert.Matches("^(de|fr|en)/[a-z0-9-]+$", c.File));
    }

    /// <summary>After new flights: <c>dotnet run --project tools/AirportVoice -- list tools/AirportVoice/clips-to-record.tsv</c>.</summary>
    [Trait("Reads", "Repo")]
    [Fact]
    public void TheListToRecordIsUpToDate()
    {
        string text = List();
        Assert.Null(ClipTable.Parse(text));   // guessed seconds must never time a queue
        var listed = text.Split('\n').Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split('\t')[0]).ToHashSet();
        Assert.Empty(Wanted.Value.Where(c => !listed.Contains(c.File)).Select(c => c.File));
    }

    [Theory]
    [InlineData("GVA", FlightClockMode.Real)]
    [InlineData("ZRH", FlightClockMode.Real)]
    [InlineData("YXU", FlightClockMode.Real)]
    [InlineData("GVA", FlightClockMode.Game)]
    [InlineData("ZRH", FlightClockMode.Game)]
    public void EverythingSaidInADayHasItsClips(string code, FlightClockMode mode)
    {
        var book = Book(code, mode);
        var from = mode == FlightClockMode.Real ? Noon : GameTimeline.Instant(300);
        var lang = VoiceList.Languages(book.Airport);
        var table = SpokenBeeps.Table(Wanted.Value);
        var spoken = new Announcer(lang, Site, table);
        int said = 0;
        for (var t = from; t < from.AddHours(mode == FlightClockMode.Real ? 24 : 6); t = t.AddMinutes(5))
        {
            Announcement? last = null;
            foreach (var a in spoken.Round(book, t, mode))
            {
                Assert.All(a.Lines, l => Assert.True(l.Spoken != null, $"no clips for: {l.Text}"));
                Assert.All(a.Lines, l => Assert.True(l.Spoken!.Seconds <= l.Seconds));
                Assert.Equal(Announcer.Length(a.Lines), a.Seconds, 6);
                said++;
            }
            foreach (var area in spoken.Round(book, t, mode).GroupBy(a => a.Area))
            {
                last = null;
                foreach (var a in area) { Assert.True(last == null || a.Start >= last.Start.AddSeconds(last.Seconds)); last = a; }
            }
        }
        Assert.True(said > 10, $"{said} said");
    }

    private static AnnouncedLine[] Lines(ClipTable table, InfoCall call = InfoCall.FinalCall, string city = "London") =>
        [.. InfoWords.Languages(StreetLanguage.French).Select(l => Announcer.Line(table, call, l, "Swiss", "LX 1013", city, "A5", "14:35"))];

    [Fact]
    public void AClipStartsWhereItIsPlannedAndNothingLiesOnAnother()
    {
        var lines = Lines(SpokenBeeps.Table(Wanted.Value));
        double end = 0;
        foreach (var (clip, at, seconds) in lines[0].Spoken!.Clips)
        {
            Assert.True(at >= end, clip.Say);
            Assert.True(at - end <= SpokenCut.Stop + 1e-6, clip.Say);
            end = at + seconds;
        }
        // one clip alone is heard at its moment, and only its echo after it
        var only = lines[1].Spoken!.Clips[4];
        var s = SpeakerMix.Render(lines, c => c == only.Clip ? SpokenBeeps.Make(c) : new float[10], out bool spoken);
        Assert.True(spoken);
        Assert.Equal((int)((Announcer.Length(lines) + SpeakerMix.Tail) * SpeakerMix.Rate), s.Length);
        double from = Announcer.Chime + lines[0].Seconds + Announcer.Breath + only.At;
        Assert.True(Loud(s, from - 0.05, from) < 0.01, "sounds before its time");
        Assert.True(Loud(s, from + 0.03, from + only.Seconds - 0.03) > 0.1, "is not heard");
        Assert.True(Loud(s, from + only.Seconds + SpeakerMix.EchoTwo + 0.02, from + only.Seconds + SpeakerMix.EchoTwo + 0.1) < 0.01, "goes on");
        var (line, since) = Announcer.At(Of(lines), from);
        Assert.Equal(1, line);
        Assert.Equal(only.At, since, 6);
    }

    private static Announcement Of(AnnouncedLine[] lines) => new("x", InfoCall.FinalCall, InfoArea.Airside, Noon, Noon, Announcer.Length(lines), lines);

    private static double Loud(float[] s, double from, double to)
    {
        double sum = 0;
        int a = (int)(from * SpeakerMix.Rate), b = (int)(to * SpeakerMix.Rate);
        for (int i = a; i < b; i++) sum += s[i] * s[i];
        return Math.Sqrt(sum / (b - a));
    }

    [Fact]
    public void TheHallAnswersTwice()
    {
        // a short burst comes back after each wall's time, as loud as that wall is
        var s = new float[SpeakerMix.Rate / 2];
        for (int i = 0; i < 200; i++) s[1000 + i] = MathF.Sin(i * 0.3f) * 0.3f;
        SpeakerMix.Hall(s);
        double At(double after) => Loud(s, 1000.0 / SpeakerMix.Rate + after, 1220.0 / SpeakerMix.Rate + after);
        double first = At(0);
        Assert.InRange(At(SpeakerMix.EchoOne) / first, SpeakerMix.LoudOne * 0.9, SpeakerMix.LoudOne * 1.1);
        Assert.InRange(At(SpeakerMix.EchoTwo) / first, SpeakerMix.LoudTwo * 0.9, SpeakerMix.LoudTwo * 1.1);
        Assert.True(At(0.115) < first * 0.02);
    }

    [Fact]
    public void AMissingClipLeavesTheWholeAnnouncementBabble()
    {
        var table = SpokenBeeps.Table(Wanted.Value);
        var babble = SpeakerMix.Render(Lines(table), null, out bool spoken);
        Assert.False(spoken);
        // its sound is gone
        var last = Lines(table)[1].Spoken!.Clips[^1].Clip;
        Assert.Equal(babble, SpeakerMix.Render(Lines(table), c => c == last ? null : SpokenBeeps.Make(c), out spoken));
        Assert.False(spoken);
        // the voice never had it: the caption stands, in the babble's own time
        var strange = Lines(table, city: "Nowhere");
        Assert.All(strange, l => Assert.Null(l.Spoken));
        Assert.All(strange, l => Assert.Equal(Announcer.Babbled(l.Text), l.Seconds));
        SpeakerMix.Render(strange, SpokenBeeps.Make, out spoken);
        Assert.False(spoken);
    }

    /// <summary>Two halls of one terminal speak at the same moment: made side by side from one folder, each is what it is alone.</summary>
    [Fact]
    public void TwoAnnouncementsAtOnceDoNotMix()
    {
        string folder = Directory.CreateTempSubdirectory("airportvoice").FullName;
        try
        {
            var book = Book("GVA");
            var lang = VoiceList.Languages(book.Airport);
            var table = SpokenBeeps.Table(Wanted.Value);
            var speakers = new Announcer(lang, Site, table);
            (Announcement A, Announcement B)? both = null;
            for (var t = Noon.AddHours(-4); both == null && t < Noon.AddHours(6); t = t.AddMinutes(5))
            {
                var round = speakers.Round(book, t, FlightClockMode.Real);
                foreach (var a in round)
                    if (round.FirstOrDefault(b => b.Area != a.Area && b.Start < a.Start.AddSeconds(a.Seconds) && a.Start < b.Start.AddSeconds(b.Seconds) && b.Id != a.Id) is { } b) { both = (a, b); break; }
            }
            Assert.NotNull(both);
            var (one, two) = both.Value;
            SpokenBeeps.Write(folder, [.. one.Lines.Concat(two.Lines).SelectMany(l => l.Spoken!.Clips).Select(c => c.Clip).DistinctBy(c => c.File)]);
            var bank = SpokenBank.Open(folder, null, null, out string why);
            Assert.True(bank != null, why);
            var alone = new[] { one, two }.Select(a => { var s = SpeakerMix.Render(a.Lines, bank.Read, out bool spoken); Assert.True(spoken); return s; }).ToArray();
            Assert.NotEqual(alone[0], alone[1]);
            Parallel.For(0, 8, i => Assert.Equal(alone[i % 2], SpeakerMix.Render((i % 2 == 0 ? one : two).Lines, bank.Read, out _)));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void AFolderOfAnotherVoiceIsNotUsed()
    {
        string folder = Directory.CreateTempSubdirectory("airportvoice").FullName;
        try
        {
            Assert.Null(SpokenBank.Open(folder, null, null, out string why));
            Assert.Contains(SpokenBank.Index, why);
            SpokenClip[] clips = [.. Wanted.Value.Take(5)];
            SpokenBeeps.Write(folder, clips);
            Assert.NotNull(SpokenBank.Open(folder, SpokenBeeps.Table(clips), null, out _));
            Assert.Null(SpokenBank.Open(folder, SpokenBeeps.Table(clips.Take(4)), null, out _));
            Assert.Null(SpokenBank.Open(folder, new ClipTable("anna", clips.Select(c => (c, SpokenCut.About(c)))), null, out _));
            var bank = SpokenBank.Open(folder, null, null, out _)!;
            Assert.Empty(bank.Unreadable());
            Assert.Equal(SpokenBeeps.Make(clips[0]).Length, bank.Read(clips[0])!.Length);
            // cut short, or gone
            string file = Path.Combine(folder, clips[0].File + ".wav");
            File.WriteAllBytes(file, File.ReadAllBytes(file)[..2000]);
            Assert.Null(bank.Read(clips[0]));
            Assert.Equal([clips[0].File], bank.Unreadable());
            File.Delete(file);
            Assert.Null(bank.Read(clips[0]));
        }
        finally { Directory.Delete(folder, true); }
    }

    /// <summary>Who has the table has the same queue, with the sounds or without: the game's table alone times it.</summary>
    [Fact]
    public void TheQueueRunsAlikeWithAndWithoutTheSounds()
    {
        var table = SpokenBeeps.Table(Wanted.Value);
        var (a, b) = (new Announcer(VoiceList.Languages(Book("ZRH").Airport), Site, table), new Announcer(VoiceList.Languages(Book("ZRH").Airport), Site, ClipTable.Parse(ClipTable.Write(SpokenBeeps.Voice, Wanted.Value.Select(c => (c, SpokenCut.About(c)))))!));
        var (x, y) = (a.Round(Book("ZRH"), Noon, FlightClockMode.Real), b.Round(Book("ZRH"), Noon, FlightClockMode.Real));
        Assert.NotEmpty(x);
        Assert.Equal(x.Select(q => (q.Id, q.Start, q.Seconds)), y.Select(q => (q.Id, q.Start, q.Seconds)));
    }
}
