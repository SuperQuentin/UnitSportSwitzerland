using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Godot;

namespace UnitSport.Audio.Cd.Lyrics;

/// <summary>
/// <c>--lyricmodel emotions|compare</c> (#2552): the emotion classifier, alone or beside the embedder on the same
/// words, plus a "combined" column computed from their two score arrays. <c>check</c> uses the three held-out sets;
/// anything else is <c>;</c>-separated audio files, <c>.lyr.json</c> transcripts or folders of those. The console
/// gets counts, times and our own sentences' figures, never a song's name or words.
/// </summary>
public static partial class LyricTable
{
    private sealed record Column(string Label, float[][] Scores, LyricThreshold[] On, bool Classifier)
    {
        public bool Covers(int axis, bool positive) => !Classifier || EmotionMap.Covers(axis, positive);
    }

    private static bool Compare(string what, LyricConfig config, bool both)
    {
        if (what == "check")
        {
            var texts = Pairs.Concat(HeldOutPairs).SelectMany(p => new[] { p.Positive, p.Negative })
                .Concat(Neutral).Concat(HeldOutNeutral).Concat(BlindPoles.SelectMany(p => p.Lines)).Concat(BlindNeutral)
                .Distinct().ToArray();
            if (Columns(config, texts, both) is { } columns) Report(config, texts, columns);
            return true;
        }
        if (Songs(what, config) is not { } songs) return false;
        var windows = songs.Select(s => LyricScoring.Windows(s.Words, config.WindowWords, config.WindowSeconds)).ToArray();
        var all = windows.SelectMany(w => w.Select(x => x.Text)).ToArray();
        if (Columns(config, all, both) is { } scored) ReportSongs(config, songs, windows, scored);
        return true;
    }

    /// <summary>Scores <paramref name="texts"/> with one loaded model after the other; null when one is not fetched.</summary>
    private static List<Column>? Columns(LyricConfig config, string[] texts, bool both)
    {
        var columns = new List<Column>();
        foreach (string model in both ? new[] { EmbeddingLyricScorer.Default, EmotionLyricScorer.Model } : new[] { EmotionLyricScorer.Model })
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            using var process = Process.GetCurrentProcess();
            long Now() { process.Refresh(); return process.WorkingSet64; }
            long before = Now(), peak = before;
            var sampling = new object();
            void Sample() { lock (sampling) peak = Math.Max(peak, Now()); }
            using var timer = new System.Threading.Timer(_ => Sample(), null, 50, 50);
            var watch = Stopwatch.StartNew();
            using var scorer = Scorer(config, model);
            if (scorer == null)
            {
                GD.Print($"[lyrictable] SKIPPED: no {model} model (tools/deploy/get-lyric-models.sh)");
                return null;
            }
            var on = LyricScoring.Thresholds(config, scorer, CancellationToken.None);
            double load = watch.Elapsed.TotalSeconds;
            watch.Restart();
            var scores = scorer.Score(texts, CancellationToken.None);
            double scoring = watch.Elapsed.TotalSeconds;
            Sample();
            GD.Print(FormattableString.Invariant(
                $"[lyrictable] {scorer.Name}: load {load:F1} s (with the neutral anchors), {texts.Length} window(s) in {scoring:F1} s ({1000 * scoring / Math.Max(1, texts.Length):F1} ms each), working set {peak >> 20} MB at most, {(peak - before) >> 20} MB over the start"));
            GD.Print("[lyrictable]   " + On(config, on));
            columns.Add(new Column(model, scores, on, model == EmotionLyricScorer.Model));
        }
        if (both)
        {
            var (scores, on) = LyricMetrics.Combine(columns[1].Scores, columns[1].On, columns[0].Scores, columns[0].On);
            columns.Add(new Column("combined", scores, on, false));
        }
        return columns;
    }

    private static ILyricScorer? Scorer(LyricConfig config, string model) => model == EmotionLyricScorer.Model
        ? EmotionLyricScorer.TryCreate(config)
        : EmbeddingLyricScorer.TryCreate(config, model);

    private static void Row(string name, IEnumerable<string> cells) =>
        GD.Print($"[lyrictable] {name,-34}{string.Concat(cells.Select(c => $"| {c,-30}"))}");

    private static void Report(LyricConfig config, string[] texts, List<Column> columns)
    {
        var index = texts.Select((t, i) => (t, i)).ToDictionary(x => x.t, x => x.i);
        float[] Of(Column c, string text) => c.Scores[index[text]];
        bool Any(Column c, string text) => Enumerable.Range(0, config.Axes.Length)
            .Any(a => LyricMetrics.Fires(Of(c, text), a, true, c.On) || LyricMetrics.Fires(Of(c, text), a, false, c.On));
        string Pole(int axis, bool positive) => config.Axes[axis].Name.Split('_')[positive ? 0 : 1];

        Row("sets 1 and 2", columns.Select(c => c.Label));
        foreach (var (set, pairs, neutral) in new[] { ("set 1", Pairs, Neutral), ("set 2", HeldOutPairs, HeldOutNeutral) })
        {
            for (int a = 0; a < config.Axes.Length; a++)
                Row($"{set} pairs {config.Axes[a].Name}", columns.Select(c => !c.Covers(a, true) || !c.Covers(a, false) ? "n/a"
                    : $"{pairs.Count(p => p.Axis == a && Of(c, p.Positive)[a] > 0f && Of(c, p.Negative)[a] < 0f)}/{pairs.Count(p => p.Axis == a)}"));
            Row($"{set} neutral lines right", columns.Select(c => $"{neutral.Count(t => !Any(c, t))}/{neutral.Length}"));
        }

        var lines = BlindPoles.SelectMany(p => p.Lines.Select((text, i) => (p.Axis, p.Positive, Language: i / 3, Text: text))).ToArray();
        var poleLines = lines.Select(l => l.Text).Concat(BlindNeutral).ToArray();
        Row("set 3: recall, precision, neutral", columns.Select(c => c.Label));
        var figures = columns.Select(_ => new List<(int Axis, bool Positive, double Recall, double Precision, int Neutral)>()).ToArray();
        foreach (var (axis, positive, _) in BlindPoles)
            Row("set 3 " + Pole(axis, positive), columns.Select((c, k) =>
            {
                if (!c.Covers(axis, positive)) return "n/a";
                bool Fires(string t) => LyricMetrics.Fires(Of(c, t), axis, positive, c.On);
                int own = lines.Count(l => l.Axis == axis && l.Positive == positive);
                int hit = lines.Count(l => l.Axis == axis && l.Positive == positive && Fires(l.Text));
                int fired = poleLines.Count(Fires), quiet = BlindNeutral.Count(Fires);
                figures[k].Add((axis, positive, hit / (double)own, fired == 0 ? 0 : hit / (double)fired, quiet));
                return FormattableString.Invariant($"r {hit,2}/{own} p {(fired == 0 ? "-" : (hit / (double)fired).ToString("F2", System.Globalization.CultureInfo.InvariantCulture)),4} n {quiet}/{BlindNeutral.Length}");
            }));
        foreach (var (name, classifierOnly) in new[] { ("set 3 mean, classifier's 6 poles", true), ("set 3 mean, all 8 poles", false) })
            Row(name, figures.Select((f, k) =>
            {
                var of = f.Where(x => !classifierOnly || EmotionMap.Covers(x.Axis, x.Positive)).ToArray();
                return of.Length < (classifierOnly ? 6 : 8) ? "n/a"
                    : FormattableString.Invariant($"r {of.Average(x => x.Recall):P0} p {of.Average(x => x.Precision):F2} n {of.Average(x => x.Neutral):F1}");
            }));
        for (int language = 0; language < LyricConfig.AnchorLanguages.Length; language++)
        {
            string code = LyricConfig.AnchorLanguages[language];
            foreach (var (name, classifierOnly) in new[] { ($"set 3 {code} recall, 6 poles", true), ($"set 3 {code} recall, all 8", false) })
                Row(name, columns.Select(c =>
                {
                    var own = lines.Where(l => l.Language == language && (!classifierOnly || EmotionMap.Covers(l.Axis, l.Positive))).ToArray();
                    if (own.Any(l => !c.Covers(l.Axis, l.Positive))) return "n/a";
                    return $"{own.Count(l => LyricMetrics.Fires(Of(c, l.Text), l.Axis, l.Positive, c.On))}/{own.Length}";
                }));
            var neutral = BlindNeutral.Skip(language * 8).Take(8).ToArray();
            Row($"set 3 {code} neutral lines that fire", columns.Select(c => $"{neutral.Count(t => Any(c, t))}/{neutral.Length}"));
        }
    }

    private static void ReportSongs(LyricConfig config, List<LyricTranscript> songs, LyricWindow[][] windows, List<Column> columns)
    {
        GD.Print("[lyrictable] events before the music gate (it drops some excited and calm ones); share is of the span up to the last word"
            + (columns.Count > 1 ? $"; r and agreement are {columns[0].Label} against {columns[1].Label}" : ""));
        var results = new LyricScores[songs.Count][];
        for (int s = 0, from = 0; s < songs.Count; from += windows[s].Length, s++)
            results[s] = columns.Select(c => LyricScoring.Events(windows[s], c.Scores.Skip(from).Take(windows[s].Length).ToArray(), c.On, config)).ToArray();

        void Print(string name, int[] which)
        {
            float span = which.Sum(s => songs[s].Words[^1].T1);
            for (int a = 0; a < config.Axes.Length; a++)
            {
                var cells = columns.Select((c, k) =>
                {
                    var events = which.SelectMany(s => results[s][k].Events.Where(e => e.Axis == a)).ToArray();
                    float covered = which.Sum(s => LyricMetrics.Covered(results[s][k].Events.Where(e => e.Axis == a)));
                    string Count(bool positive) => c.Covers(a, positive) ? $"{events.Count(e => e.Positive == positive)}" : "n/a";
                    return FormattableString.Invariant($"+{Count(true)} -{Count(false)} {covered:F0} s {covered / span:P0}");
                }).ToList();
                if (columns.Count > 1)
                {
                    var x = which.SelectMany(s => results[s][0].Smoothed.Select(r => r[a])).ToArray();
                    var y = which.SelectMany(s => results[s][1].Smoothed.Select(r => r[a])).ToArray();
                    var agree = which.Select(s => LyricMetrics.Agreement(results[s][0].Events.Where(e => e.Axis == a).ToArray(),
                        results[s][1].Events.Where(e => e.Axis == a).ToArray())).ToArray();
                    cells.Add(FormattableString.Invariant(
                        $"r {LyricMetrics.Correlation(x, y)?.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) ?? "n/a"} agree {agree.Sum(g => g.Same)}/{agree.Sum(g => g.Total)}"));
                }
                Row($"{name} {config.Axes[a].Name}", cells);
            }
        }

        Row("songs", columns.Select(c => c.Label));
        for (int s = 0; s < songs.Count; s++)
        {
            GD.Print(FormattableString.Invariant(
                $"[lyrictable] song {s + 1}: language {songs[s].Language}, {windows[s].Length} window(s), {songs[s].Words[^1].T1:F0} s"));
            Print($"song {s + 1}", new[] { s });
        }
        Print($"all {songs.Count}", Enumerable.Range(0, songs.Count).ToArray());
    }

    /// <summary>The transcripts of <c>;</c>-separated files and folders, one a file name, those with words.</summary>
    private static List<LyricTranscript>? Songs(string what, LyricConfig config)
    {
        var paths = what.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .SelectMany(p => Directory.Exists(p) ? Directory.GetFiles(p, "*.lyr.json").OrderBy(f => f, StringComparer.Ordinal).ToArray() : new[] { p })
            .DistinctBy(Path.GetFileName).ToArray();
        var songs = new List<LyricTranscript>();
        for (int i = 0; i < paths.Length; i++)
        {
            if (!File.Exists(paths[i])) { GD.PrintErr($"[lyrictable] input {i + 1}: no such file"); return null; }
            var transcript = paths[i].EndsWith(".lyr.json", StringComparison.OrdinalIgnoreCase)
                ? LyricTranscript.FromJson(File.ReadAllText(paths[i]))
                : Transcript(paths[i], config, $"input {i + 1}");
            if (transcript is { Words.Length: > 0 }) songs.Add(transcript);
            else GD.Print($"[lyrictable] input {i + 1}: no words, left out");
        }
        if (songs.Count > 0) return songs;
        GD.PrintErr("[lyrictable] no transcript with words");
        return null;
    }
}
