using System.Globalization;
using System.Text;
using UnitSport.Audio.Cd;
using UnitSport.Audio.Cd.Lyrics;
using Xunit;

namespace UnitSport.Tests;

/// <summary>Lyric mood (#2552): the pure maths from whisper's JSON to events. No model needed.</summary>
public class LyricMoodTests
{
    private static string ConfigText()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "project.godot"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine(dir!.FullName, "assets", "lyrics", "lyric_mood.json"));
    }

    private static readonly LyricConfig Config = LyricConfig.Parse(ConfigText());

    private static LyricWord W(float t0, float t1, string text = "la") => new(t0, t1, text);

    private static float[][] V(params float[] xs) => xs.Select(x => new[] { x, 0f }).ToArray();

    [Fact]
    public void ProjectionPutsNeutralAtZeroAndOneDeviationPastAPolesMeanAtOne()
    {
        // positive anchors 1 and 3 (mean 2, deviation 1), negative -1 and -1 (no spread); neutral is not the midpoint
        var p = new AxisProjection(V(1f, 3f), V(-1f, -1f), new[] { 0.5f, 3f });
        Assert.Equal(0f, p.Score(new[] { 0.5f, 7f }), 5);
        Assert.Equal(1f, p.Score(new[] { 3f, 0f }), 5);
        Assert.Equal(0.6f, p.Score(new[] { 2f, 0f }), 5);       // the centroid no longer saturates
        Assert.Equal(-1f, p.Score(new[] { -1f, 0f }), 5);
        Assert.Equal(-0.5f, p.Score(new[] { -0.25f, 0f }), 5);
        Assert.Equal(1f, p.Score(new[] { 9f, 0f }));
        Assert.Equal(-1f, p.Score(new[] { -9f, 0f }));
    }

    [Fact]
    public void ProjectionGuardsDegeneratePolesAndAFarNeutral()
    {
        var same = new AxisProjection(V(1f), V(1f), new[] { 0f, 0f });
        Assert.Equal(0f, same.Score(new[] { 5f, -3f }));
        // neutral beyond the positive pole: zero is kept inside, the poles still read +-1
        var outside = new AxisProjection(V(1f), V(-1f), new[] { 4f, 0f });
        Assert.Equal(1f, outside.Score(new[] { 1f, 0f }), 5);
        Assert.Equal(-1f, outside.Score(new[] { -1f, 0f }), 5);
        Assert.Equal(0f, outside.Score(new[] { 0.8f, 0f }), 5);
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void ThresholdsRiseToTheNeutralAnchorsNinetyFifthPercentilePerSide()
    {
        // 40 neutral lines; on axis 0 three score +0.9 (over 5 %), one -0.9 (under), the rest 0.2
        var neutral = Enumerable.Range(0, 40).Select(i => new[] { i < 3 ? 0.9f : i == 3 ? -0.9f : 0.2f, -0.7f, 0f, 0f }).ToArray();
        var on = LyricScoring.Thresholds(Config, neutral);
        Assert.Equal(new LyricThreshold(0.9f, 0.5f), on[0]);
        Assert.Equal(new LyricThreshold(0.5f, 0.7f), on[1]);
        Assert.Equal(new LyricThreshold(0.5f, 0.5f), on[2]);
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void EachSideHasItsOwnThresholdAndOff()
    {
        var on = new LyricThreshold(0.8f, 0.4f);
        var times = new[] { 0f, 1f, 2f, 12f, 13f, 14f };
        var scores = new[] { 0.7f, 0.7f, 0.7f, -0.5f, -0.3f, -0.45f };   // under the positive on; -0.3 is over the negative off 0.28
        var e = Assert.Single(LyricScoring.AxisEvents(times, scores, 0, on, Config));
        Assert.Equal((12f, 14f, false), (e.T0, e.T1, e.Positive));
    }

    [Fact]
    public void WindowsStopAtTheWordAndTimeLimits()
    {
        var words = Enumerable.Range(0, 10).Select(i => W(i * 0.2f, i * 0.2f + 0.1f, "W" + i)).ToArray();
        var windows = LyricScoring.Windows(words, 6, 3f);
        Assert.Equal(10, windows.Length);
        Assert.Equal("W0 W1 W2 W3 W4 W5", windows[0].Text);
        Assert.Equal("W1 W2 W3 W4 W5 W6", windows[1].Text);
        Assert.Equal("W9", windows[9].Text);
        Assert.Equal(0.55f, windows[0].Time, 3);

        var slow = Enumerable.Range(0, 5).Select(i => W(i, i + 0.5f, "s" + i)).ToArray();
        Assert.Equal("s0 s1 s2", LyricScoring.Windows(slow, 6, 3f)[0].Text);
    }

    [Fact]
    public void WindowsNeverCrossALongSilence()
    {
        var words = new[] { W(0f, 0.2f, "a"), W(0.3f, 0.5f, "b"), W(4f, 4.2f, "c") };
        var windows = LyricScoring.Windows(words, 6, 3f);
        Assert.Equal(new[] { "a b", "b", "c" }, windows.Select(w => w.Text));
    }

    [Fact]
    public void SmoothingHasNoLag()
    {
        var times = new[] { 0f, 0.3f, 1f, 2f, 3f, 3.7f, 4f, 9f };
        var values = times.Select(t => t == 2f ? 1f : 0f).ToArray();
        var s = LyricScoring.Smooth(times, values, 4f);
        Assert.Equal(3, Array.IndexOf(s, s.Max()));
        Assert.Equal(s[2], s[4], 5);      // the same distance before and after
        Assert.Equal(0f, s[7]);
        Assert.All(LyricScoring.Smooth(times, times.Select(_ => 0.4f).ToArray(), 4f), v => Assert.Equal(0.4f, v, 5));
    }

    private static List<LyricEvent> Events(params (float T, float S)[] points) =>
        LyricScoring.AxisEvents(points.Select(p => p.T).ToArray(), points.Select(p => p.S).ToArray(), 1, new LyricThreshold(0.5f, 0.5f), Config);

    private static (float, float)[] Run(float from, float to, float score) =>
        Enumerable.Range(0, (int)((to - from) * 2) + 1).Select(i => (from + i * 0.5f, score)).ToArray();

    [Trait("Reads", "Repo")]
    [Fact]
    public void HysteresisHoldsUntilTheOffThreshold()
    {
        // on at 0.5, off below 0.35: the dip to 0.4 stays in, 0.45 alone never starts
        var e = Assert.Single(Events((0f, 0.45f), (1f, 0.6f), (2f, 0.4f), (3f, 0.8f), (4f, 0.3f), (5f, 0.45f)));
        Assert.Equal((1f, 3f, true, (byte)1), (e.T0, e.T1, e.Positive, e.Axis));
        Assert.Equal((byte)204, e.Intensity);
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void ShortEventsAreDroppedAndCloseOnesMerged()
    {
        Assert.Empty(Events((0f, 0.9f), (1f, 0.9f), (2f, 0f)));
        var merged = Assert.Single(Events([.. Run(0, 1, 0.6f), (1.5f, 0f), .. Run(3, 4, 0.9f)]));
        Assert.Equal((0f, 4f, (byte)230), (merged.T0, merged.T1, merged.Intensity));
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void CooldownDropsWhatComesTooSoon()
    {
        var e = Events([.. Run(0, 2, 0.6f), .. Run(3, 5, -0.6f), (5.5f, 0f), .. Run(9, 11, -0.7f)]);
        Assert.Equal(2, e.Count);
        Assert.True(e[0].Positive);
        Assert.Equal((9f, false), (e[1].T0, e[1].Positive));
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void AnEventDoesNotSpanASilence()
    {
        var e = Events([.. Run(0, 2, 0.6f), .. Run(20, 22, 0.6f)]);
        Assert.Equal(new[] { 2f, 22f }, e.Select(x => x.T1));
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void TheShippedConfigMakesNoBoredEventsAndKeepsSurprise()
    {
        Assert.Equal(new[] { true, true, true, false }, Config.Axes.Select(a => a.NegativeEvents));
        List<LyricEvent> Of(byte axis, params (float T, float S)[] points) => LyricScoring.AxisEvents(
            points.Select(p => p.T).ToArray(), points.Select(p => p.S).ToArray(), axis, new LyricThreshold(0.5f, 0.5f), Config);

        Assert.Empty(Of(3, Run(0, 5, -1f)));
        Assert.True(Assert.Single(Of(3, Run(0, 5, 1f))).Positive);
        for (byte a = 0; a < 3; a++)
        {
            Assert.True(Assert.Single(Of(a, Run(0, 5, 1f))).Positive);
            Assert.False(Assert.Single(Of(a, Run(0, 5, -1f))).Positive);
        }
        // a muted dip neither cools the next surprise down nor keeps two close ones apart
        Assert.Equal(3f, Assert.Single(Of(3, [.. Run(0, 2, -1f), .. Run(3, 5, 0.6f)])).T0);
        var merged = Assert.Single(Of(3, [.. Run(0, 2, 0.6f), .. Run(2.5f, 4, -1f), .. Run(4.5f, 6, 0.6f)]));
        Assert.Equal((0f, 6f), (merged.T0, merged.T1));
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void TurningASideOffMakesStoredTimelinesStale()
    {
        const string flag = "\"negativeEvents\": false";
        string text = ConfigText();
        Assert.Contains(flag, text);
        var on = LyricConfig.Parse(text.Replace(flag, "\"negativeEvents\": true"));
        Assert.True(on.Axes[3].NegativeEvents);
        Assert.True(LyricGate.IsStale(new LyricTimeline { ConfigHash = LyricGate.Hash(on, "a") }, LyricGate.Hash(Config, "a")));
    }

    private static byte[] Json(string language, params (string Text, int From, int To)[] segments)
    {
        var sb = new StringBuilder("{\"result\":{\"language\":\"" + language + "\"},\"transcription\":[");
        sb.AppendJoin(',', segments.Select(s => $"{{\"offsets\":{{\"from\":{s.From},\"to\":{s.To}}},\"text\":\"{s.Text}\"}}"));
        sb.Append("]}");
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    [Fact]
    public void WhisperJsonJoinsPiecesAndKeepsAccentsSplitBetweenThem()
    {
        byte[] json = Json("fr", ("", 0, 0), (" J'ai", 0, 200), (" pleur", 200, 400), ("?", 400, 500), (" caf?", 600, 900), ("?,", 900, 1000));
        // cut the two bytes of "é" apart, one on each side of a segment boundary, as whisper.cpp does
        int first = Array.IndexOf(json, (byte)'?'), second = Array.IndexOf(json, (byte)'?', first + 1);
        int third = Array.IndexOf(json, (byte)'?', second + 1);
        json[first] = (byte)'e';
        json[second] = 0xC3;
        json[third] = 0xA9;
        var (language, words) = WhisperJson.Parse(json);
        Assert.Equal("fr", language);
        Assert.Equal(new[] { "J'ai", "pleure", "café," }, words.Select(w => w.Text));
        Assert.Equal((0.2f, 0.5f), (words[1].T0, words[1].T1));
    }

    [Fact]
    public void WhisperJsonDropsNonSpeech()
    {
        var (_, words) = WhisperJson.Parse(Json("fr", (" [_BEG_]", 0, 0), (" [Music]", 0, 100), (" (applaudissements", 100, 200), (" nourris)", 200, 300),
            (" ♪", 300, 400), (" *Musique*", 400, 500), (" oui", 500, 600), (" ♪♪", 600, 700), (" été", 700, 800), (" (", 800, 900)));
        Assert.Equal(new[] { "oui", "été" }, words.Select(w => w.Text));
    }

    /// <summary>A second of tone, then quiet leak.</summary>
    private static float[] Audio(int seconds, Func<float, float> level) =>
        Enumerable.Range(0, seconds * 1000).Select(i => level(i / 1000f) * (i % 2 == 0 ? 1f : -1f)).ToArray();

    [Trait("Reads", "Repo")]
    [Fact]
    public void AnotherLanguageGivesNothingAndQuietWordsAreDropped()
    {
        var words = new[] { W(1f, 1.5f, "loud"), W(3f, 3.5f, "quiet") };
        var audio = Audio(5, t => t < 2f ? 0.5f : 0.001f);
        Assert.Empty(WhisperJson.Filter("nn", words, audio, 1000, 0.015f, Config.Languages));
        Assert.Equal("loud", Assert.Single(WhisperJson.Filter("en", words, audio, 1000, 0.015f, Config.Languages)).Text);
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void ALoopOverQuietIsDroppedAndASungChorusStays()
    {
        var chorus = Enumerable.Range(0, 10).Select(i => W(i * 0.5f, i * 0.5f + 0.4f, i % 2 == 0 ? "oh" : "yeah")).ToArray();
        // voiced all through
        Assert.Equal(10, WhisperJson.Filter("en", chorus, Audio(6, _ => 0.3f), 1000, 0.015f, Config.Languages).Length);
        // only short leaks above the gate where the words are claimed; a loud part elsewhere sets the level
        var leak = Audio(20, t => t > 10f ? 0.5f : t % 0.5f < 0.1f ? 0.1f : 0.001f);
        Assert.Empty(WhisperJson.Filter("en", chorus, leak, 1000, 0.015f, Config.Languages));
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void TranscriptRoundTripsAndChecksItsVersion()
    {
        var t = new LyricTranscript { Model = "ggml-small", Language = "de", Words = new[] { W(1f, 2f, "Glück") } };
        var back = LyricTranscript.FromJson(t.ToJson())!;
        Assert.Equal(t.Words, back.Words);
        Assert.Equal(("ggml-small", "de"), (back.Model, back.Language));
        Assert.Null(LyricTranscript.FromJson(t.ToJson().Replace("\"Version\":1", "\"Version\":99")));
        Assert.Null(LyricTranscript.FromJson("{not json"));

        var line = new LyricTimeline { ConfigHash = "abc", Scorer = "s", Events = new[] { new LyricEvent(1f, 2f, 3, true, 200) } };
        Assert.Equal(line.Events, LyricTimeline.FromJson(line.ToJson())!.Events);
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void CacheIsReusedOnlyForTheSameModelLanguageGateAndAllowedLanguages()
    {
        string dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string path = LyricCache.PathFor(Path.Combine(dir, "7.ogg"));
            Assert.EndsWith("7.lyr.json", path);
            LyricCache.Save(path, new LyricTranscript { Model = "m", Language = "fr", Gate = 0.015f, Languages = new[] { "en", "it", "de", "fr" } });
            Assert.NotNull(LyricCache.Load(path, "m", Config));
            Assert.NotNull(LyricCache.Load(path, "m", Config, "fr"));
            Assert.Null(LyricCache.Load(path, "m", Config, "de"));
            Assert.Null(LyricCache.Load(path, "other", Config));
            string text = ConfigText();
            Assert.Null(LyricCache.Load(path, "m", LyricConfig.Parse(text.Replace("\"vocalGate\": 0.015", "\"vocalGate\": 0.02"))));
            Assert.Null(LyricCache.Load(path, "m", LyricConfig.Parse(text.Replace("[\"fr\", \"de\", \"it\", \"en\"]", "[\"fr\", \"de\"]"))));
            // written before the two were stored
            LyricCache.Save(path, new LyricTranscript { Model = "m", Language = "fr" });
            Assert.Null(LyricCache.Load(path, "m", Config));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void ConfigHasEveryAxisAndLanguageUnderAFrenchCulture()
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("fr-CH") { NumberFormat = { NumberDecimalSeparator = "," } };
        try
        {
            var c = LyricConfig.Parse(ConfigText());
            Assert.Equal(LyricConfig.AxisNames, c.Axes.Select(a => a.Name));
            foreach (var set in c.Axes.SelectMany(a => new[] { a.Positive, a.Negative }))
                Assert.All(LyricConfig.AnchorLanguages, l => Assert.True(set[l].Length >= 4));
            Assert.All(LyricConfig.AnchorLanguages, l => Assert.True(c.Neutral[l].Length >= 8));
            Assert.Equal((6, 3f, 0.7f, 0.015f), (c.WindowWords, c.WindowSeconds, c.OffRatio, c.VocalGate));
            Assert.Equal(new[] { "fr", "de", "it", "en" }, c.Languages);
        }
        finally { CultureInfo.CurrentCulture = before; }
        Assert.Throws<InvalidDataException>(() => LyricConfig.Parse("{\"axes\":[]}"));
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void HashFollowsTheContentAndTheScorerButNotTheLineEnds()
    {
        string text = ConfigText().Replace("\r\n", "\n");
        string hash = LyricConfig.Parse(text).Hash("a");
        Assert.Equal(12, hash.Length);
        Assert.Equal(hash, LyricConfig.Parse(text.Replace("\n", "\r\n")).Hash("a"));
        Assert.NotEqual(hash, LyricConfig.Parse(text).Hash("b"));
        Assert.NotEqual(hash, LyricConfig.Parse(text.Replace("\"offRatio\": 0.7", "\"offRatio\": 0.6")).Hash("a"));
    }

    // ---- phase C: gate, wire, runtime, staleness, /cd lyrics ----------------------------------------

    private static LyricEvent E(float t0, float t1, byte axis, bool positive, byte level = 255) => new(t0, t1, axis, positive, level);

    [Trait("Reads", "Repo")]
    [Fact]
    public void TheMusicGateJudgesExcitementOnly()
    {
        var events = new[] { E(0, 2, 2, true), E(10, 12, 2, false), E(20, 22, 2, true), E(30, 32, 2, false), E(40, 42, 0, true) };
        float? Energy(float t0, float t1) => t0 is 0 or 10 ? 0.55f : 0.45f;   // loud, then quiet
        var kept = LyricGate.Apply(events, Energy, 0.55f, 0.45f);
        Assert.Equal(new[] { 0f, 30f, 40f }, kept.Select(e => e.T0));
        Assert.Equal(new[] { 40f }, LyricGate.Apply(events, (_, _) => null, 0.55f, 0.45f).Select(e => e.T0));
        Assert.Equal((0.55f, 0.45f, true), (Config.ExcitedMinEnergy, Config.CalmMaxEnergy, Config.KeepTranscript));
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void StaleIsAnotherStampAndNeverWithoutModels()
    {
        string hash = LyricGate.Hash(Config, "a");
        Assert.NotEqual(Config.Hash("a"), hash);   // the gate's version is in it
        Assert.NotEqual(hash, LyricGate.Hash(Config, "b"));
        Assert.True(LyricGate.IsStale(null, hash));
        Assert.True(LyricGate.IsStale(new LyricTimeline { ConfigHash = "" }, hash));
        Assert.False(LyricGate.IsStale(new LyricTimeline { ConfigHash = hash }, hash));   // no events is a result
        Assert.False(LyricGate.IsStale(null, null));
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void WireAndJsonRoundTripTheEvents()
    {
        var events = new[] { E(1.25f, 3f, 0, true, 7), E(4f, 9.5f, 3, false, 200) };
        var (t0, t1, kind, level) = LyricWire.Pack(events);
        Assert.Equal(events, LyricWire.Unpack(t0, t1, kind, level)!.Events);
        var back = LyricTimeline.FromJson(new LyricTimeline { ConfigHash = "h", Scorer = "s", Events = events }.ToJson())!;
        Assert.Equal(("h", "s"), (back.ConfigHash, back.Scorer));
        Assert.Equal(events, back.Events);
    }

    [Theory]
    [InlineData(1f, 0f, 0)]                       // ends before it starts
    [InlineData(-1f, 2f, 0)]
    [InlineData(float.NaN, 2f, 0)]
    [InlineData(0f, float.PositiveInfinity, 0)]
    [InlineData(0f, 1f, 8)]                       // axis 4
    public void WireRejectsABadEvent(float from, float to, byte kind) =>
        Assert.Null(LyricWire.Unpack(new[] { from }, new[] { to }, new[] { kind }, new byte[] { 1 }));

    [Fact]
    public void WireRejectsUnequalOrTooManyArrays()
    {
        Assert.Null(LyricWire.Unpack(new float[2], new float[2], new byte[2], new byte[1]));
        Assert.Null(LyricWire.Unpack(new float[513], new float[513], new byte[513], new byte[513]));
        Assert.Equal(512, LyricWire.Unpack(new float[512], new float[512], new byte[512], new byte[512])!.Events.Length);
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void RuntimeEasesInsideEachEventAndKeepsAxesApart()
    {
        // a long event under a short one of another axis: found past it
        var t = new LyricTimeline { Events = new[] { E(1f, 20f, 0, true), E(5f, 7f, 1, false, 51) } };
        float[] At(double s) { var a = new float[4]; LyricMoodRuntime.Sample(t, s, a); return a; }
        Assert.Equal(new float[4], At(0.9));
        Assert.Equal(0f, At(1.0)[0]);
        Assert.Equal(0.5f, At(1.2)[0], 3);
        Assert.Equal(1f, At(1.5)[0]);
        Assert.Equal(new[] { 1f, -0.2f, 0f, 0f }, At(6.0));
        Assert.Equal(-0.1f, At(5.2)[1], 3);
        Assert.Equal(-0.1f, At(6.8)[1], 3);
        Assert.Equal(0f, At(7.5)[1]);
        Assert.Equal(1f, At(19.0)[0]);
        Assert.Equal(0f, At(20.0)[0]);
        Assert.Equal(new float[4], At(double.NaN));
        var dirty = new[] { 1f, 1f, 1f, 1f };
        LyricMoodRuntime.Sample((LyricTimeline?)null, 3, dirty);
        Assert.Equal(new float[4], dirty);
    }

    [Theory]
    [InlineData("lyrics", CdCommand.Op.LyricsStale, 0)]
    [InlineData("lyrics stale", CdCommand.Op.LyricsStale, 0)]
    [InlineData("Lyrics ALL", CdCommand.Op.LyricsAll, 0)]
    [InlineData("lyrics -7", CdCommand.Op.LyricsOne, -7)]
    public void CdLyricsParses(string text, CdCommand.Op op, int id)
    {
        Assert.True(CdCommand.TryParse(text, out var got, out int gotId, out _));
        Assert.Equal((op, id), (got, gotId));
    }

    [Fact]
    public void CdLyricsRefusesNonsenseAndReports()
    {
        Assert.False(CdCommand.TryParse("lyrics everything", out _, out _, out string error));
        Assert.Contains("lyrics [stale | all | <id>]", error);
        Assert.False(CdCommand.TryParse("lyrics all now", out _, out _, out _));
        Assert.Equal("Lyrics: 3 of 5, 2 waiting, 1 running.", CdCommand.DescribeLyrics(3, 5, 2, true));
    }
}
