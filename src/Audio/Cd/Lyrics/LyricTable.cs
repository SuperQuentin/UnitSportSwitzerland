using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Godot;
using UnitSport.Core;

namespace UnitSport.Audio.Cd.Lyrics;

/// <summary>
/// <c>--lyrictable &lt;audio or CD ogg&gt; [--lyriclang fr] [--lyricmodel minilm|mpnet]</c> (#2552): a song's words
/// scored, one row a window, into <c>test_output/lyrics/&lt;name&gt;.csv</c>; the console gets counts, times,
/// percentiles and events, never words. <c>--lyrictable text:"..."</c> scores one sentence (anchor tuning);
/// <c>--lyrictable check</c> scores fixed sentences that are not anchors. The transcript is cached in
/// test_output, never in the player's CD folder.
/// </summary>
public static class LyricTable
{
    public static bool Run(string? what)
    {
        if (string.IsNullOrEmpty(what)) { GD.PrintErr("[lyrictable] a file, text:\"...\" or check"); return false; }
        var config = LyricConfig.Parse(Godot.FileAccess.GetFileAsString(LyricConfig.ResourcePath));
        string model = CmdArgs.Value("--lyricmodel") ?? EmbeddingLyricScorer.Default;
        var watch = Stopwatch.StartNew();
        using var scorer = EmbeddingLyricScorer.TryCreate(config, model);
        double load = watch.Elapsed.TotalSeconds;
        if (scorer == null)
        {
            GD.Print($"[lyrictable] SKIPPED: no {model} model (tools/deploy/get-lyric-models.sh)");
            return what == "check";
        }
        if (what == "check") return Check(scorer, config);
        if (what.StartsWith("text:", StringComparison.Ordinal))
        {
            GD.Print("[lyrictable] " + Axes(config, scorer.Score(new[] { what[5..] }, CancellationToken.None)[0]));
            return true;
        }
        if (!File.Exists(what)) { GD.PrintErr($"[lyrictable] no file '{what}'"); return false; }
        if (!WhisperTranscriber.Available) { GD.PrintErr("[lyrictable] no whisper model (tools/deploy/get-lyric-models.sh)"); return false; }

        string dir = Path.Combine(ProjectSettings.GlobalizePath("res://"), "test_output", "lyrics");
        Directory.CreateDirectory(dir);
        string name = Path.GetFileNameWithoutExtension(what);
        string cache = LyricCache.PathFor(what, dir), language = CmdArgs.Value("--lyriclang") ?? "auto";
        var transcript = LyricCache.Load(cache, WhisperTranscriber.Model, language);
        if (transcript == null)
        {
            watch.Restart();
            string counts = "";
            transcript = System.Threading.Tasks.Task.Run(() => WhisperTranscriber.TranscribeAsync(what, language, config,
                CancellationToken.None, (kept, dropped) => counts = $"{kept} word(s) kept, {dropped} dropped")).GetAwaiter().GetResult();
            if (transcript == null) { GD.PrintErr("[lyrictable] transcription failed"); return false; }
            LyricCache.Save(cache, transcript);
            GD.Print(FormattableString.Invariant($"[lyrictable] {name}: transcribed in {watch.Elapsed.TotalSeconds:F1} s: {counts}"));
        }
        else GD.Print($"[lyrictable] {name}: cached transcript, {transcript.Words.Length} word(s)");

        watch.Restart();
        var s = LyricScoring.Run(transcript.Words, scorer, config, CancellationToken.None);
        GD.Print(FormattableString.Invariant(
            $"[lyrictable] {name}: language {transcript.Language}, {s.Windows.Length} window(s), model load {load:F1} s, scoring {watch.Elapsed.TotalSeconds:F1} s ({scorer.Name}, config {config.Hash(scorer.Name)})"));
        WriteCsv(Path.Combine(dir, name + ".csv"), config, s);

        if (s.Windows.Length > 0)
            for (int a = 0; a < config.Axes.Length; a++)
            {
                GD.Print($"[lyrictable] {config.Axes[a].Name,-17} raw {Stats(s.Raw, a)} | smoothed {Stats(s.Smoothed, a)}");
                GD.Print($"[lyrictable] {"",-17} events +{s.Events.Count(e => e.Axis == a && e.Positive)} -{s.Events.Count(e => e.Axis == a && !e.Positive)}");
            }
        foreach (var e in s.Events)
            GD.Print(FormattableString.Invariant(
                $"[lyrictable]   {e.T0,6:F1}..{e.T1,6:F1} s {config.Axes[e.Axis].Name} {(e.Positive ? "+" : "-")} {e.Intensity}"));
        return true;
    }

    private static string Stats(float[][] scores, int axis)
    {
        var sorted = scores.Select(r => r[axis]).OrderBy(v => v).ToArray();
        float At(float p) => sorted[(int)MathF.Round(p * (sorted.Length - 1))];
        return FormattableString.Invariant($"mean {sorted.Average(),5:F2} p10 {At(0.1f),5:F2} p50 {At(0.5f),5:F2} p90 {At(0.9f),5:F2}");
    }

    private static string Axes(LyricConfig config, float[] scores) =>
        string.Join("  ", config.Axes.Select((a, i) => FormattableString.Invariant($"{a.Name} {scores[i]:+0.00;-0.00;0.00}")));

    private static void WriteCsv(string path, LyricConfig config, LyricScores s)
    {
        var csv = new StringBuilder("time,text");
        foreach (var a in config.Axes) csv.Append(',').Append(a.Name);
        foreach (var a in config.Axes) csv.Append(',').Append(a.Name).Append("_smooth");
        csv.AppendLine();
        for (int i = 0; i < s.Windows.Length; i++)
        {
            csv.Append(FormattableString.Invariant($"{s.Windows[i].Time:F2},\"{s.Windows[i].Text.Replace("\"", "\"\"")}\""));
            foreach (float v in s.Raw[i].Concat(s.Smoothed[i])) csv.Append(FormattableString.Invariant($",{v:F3}"));
            csv.AppendLine();
        }
        File.WriteAllText(path, csv.ToString(), new UTF8Encoding(true));
    }

    // ---- check ------------------------------------------------------------------------------------

    /// <summary>Per axis and language a positive and a negative sentence. None is an anchor.</summary>
    private static readonly (int Axis, string Positive, string Negative)[] Pairs =
    {
        (0, "je suis tellement heureux aujourd'hui", "je suis si triste ce soir"),
        (0, "ich bin heute so glücklich", "ich bin heute Abend so traurig"),
        (0, "oggi sono davvero felice", "stasera sono tanto triste"),
        (0, "I am so happy today", "I feel so sad tonight"),
        (1, "je t'aime de tout mon coeur", "je te déteste, tu m'énerves"),
        (1, "ich liebe dich von ganzem Herzen", "ich hasse dich, du machst mich wütend"),
        (1, "ti amo con tutto il cuore", "ti odio, mi fai arrabbiare"),
        (1, "I love you with all my heart", "I hate you, you make me furious"),
        (2, "on va tout casser ce soir", "tout est paisible et tranquille"),
        (2, "heute Nacht drehen wir völlig durch", "alles ist ruhig und friedlich"),
        (2, "stanotte spacchiamo tutto", "tutto è tranquillo e sereno"),
        (2, "tonight we are going wild", "everything is quiet and peaceful"),
        (3, "oh mon dieu, je n'y crois pas", "encore la même journée monotone"),
        (3, "oh mein Gott, das glaube ich nicht", "schon wieder derselbe öde Tag"),
        (3, "oddio, non ci posso credere", "ancora la solita giornata monotona"),
        (3, "oh my god, I can't believe it", "another dull day, same as ever"),
    };

    private static readonly string[] Neutral =
    {
        "la table est en bois", "le train part à huit heures", "der Schlüssel liegt auf dem Tisch",
        "das Haus hat vier Fenster", "il negozio è in via Roma", "il libro ha cento pagine",
        "the box is made of cardboard", "the meeting is on Tuesday",
    };

    private const string Negation = "je ne suis pas content";

    private static bool Check(ILyricScorer scorer, LyricConfig config)
    {
        float[] Score(string text) => scorer.Score(new[] { text }, CancellationToken.None)[0];
        var failures = new List<string>();
        foreach (var (axis, positive, negative) in Pairs)
        {
            float p = Score(positive)[axis], n = Score(negative)[axis];
            bool ok = p > 0f && n < 0f;
            string line = FormattableString.Invariant($"{config.Axes[axis].Name}: {p,5:+0.00;-0.00;0.00} '{positive}' / {n,5:+0.00;-0.00;0.00} '{negative}'");
            GD.Print($"[lyrictable] {(ok ? "ok  " : "FAIL")} {line}");
            if (!ok) failures.Add(line);
        }
        foreach (string text in Neutral)
        {
            var scores = Score(text);
            bool ok = Enumerable.Range(0, scores.Length).All(a => Math.Abs(scores[a]) < config.Axes[a].On);
            string line = $"neutral '{text}': {Axes(config, scores)}";
            GD.Print($"[lyrictable] {(ok ? "ok  " : "FAIL")} {line}");
            if (!ok) failures.Add(line);
        }
        GD.Print($"[lyrictable] info negation '{Negation}': {Axes(config, Score(Negation))}");
        GD.Print($"[lyrictable] {Pairs.Length} pair(s), {Neutral.Length} neutral sentence(s), {failures.Count} failed");
        return failures.Count == 0;
    }
}
