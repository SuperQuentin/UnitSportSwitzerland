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
/// <c>--lyrictable &lt;audio or CD ogg&gt; [--lyriclang fr] [--lyricmodel minilm|mpnet|emotions|compare]</c> (#2552): a song's words
/// scored, one row a window, into <c>test_output/lyrics/&lt;name&gt;.csv</c>; the console gets counts, times,
/// percentiles and events, never words. <c>--lyrictable text:"..."</c> scores one sentence (anchor tuning);
/// <c>--lyrictable check</c> scores fixed sentences that are not anchors. The transcript is cached in
/// test_output, never in the player's CD folder.
/// </summary>
public static partial class LyricTable
{
    public static bool Run(string? what)
    {
        if (string.IsNullOrEmpty(what)) { GD.PrintErr("[lyrictable] a file, text:\"...\" or check"); return false; }
        var config = LyricConfig.Parse(Godot.FileAccess.GetFileAsString(LyricConfig.ResourcePath));
        string model = CmdArgs.Value("--lyricmodel") ?? EmbeddingLyricScorer.Default;
        if (model == "compare" || model == EmotionLyricScorer.Model && what == "check")
            return Compare(what, config, model == "compare");
        var watch = Stopwatch.StartNew();
        using var scorer = Scorer(config, model);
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
        string dir = TableDir;
        string name = Path.GetFileNameWithoutExtension(what);
        if (Transcript(what, config, name) is not { } transcript) return false;

        watch.Restart();
        var s = LyricScoring.Run(transcript.Words, scorer, config, CancellationToken.None);
        GD.Print(FormattableString.Invariant(
            $"[lyrictable] {name}: language {transcript.Language}, {s.Windows.Length} window(s), model load {load:F1} s, scoring {watch.Elapsed.TotalSeconds:F1} s ({scorer.Name}, config {LyricGate.Hash(config, scorer.Name)})"));
        GD.Print("[lyrictable] " + On(config, s.On));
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
        Gate(what, config, s.Events);
        return true;
    }

    private static string TableDir => Path.Combine(ProjectSettings.GlobalizePath("res://"), "test_output", "lyrics");

    /// <summary>The cached transcript in test_output, else a new one; <paramref name="name"/> is what the console calls it.</summary>
    private static LyricTranscript? Transcript(string what, LyricConfig config, string name)
    {
        if (!File.Exists(what)) { GD.PrintErr($"[lyrictable] no file '{what}'"); return null; }
        if (!WhisperTranscriber.Available) { GD.PrintErr("[lyrictable] no whisper model (tools/deploy/get-lyric-models.sh)"); return null; }
        Directory.CreateDirectory(TableDir);
        string cache = LyricCache.PathFor(what, TableDir), language = CmdArgs.Value("--lyriclang") ?? "auto";
        var transcript = LyricCache.Load(cache, WhisperTranscriber.Model, config, language);
        if (transcript == null)
        {
            var watch = Stopwatch.StartNew();
            string counts = "";
            transcript = System.Threading.Tasks.Task.Run(() => WhisperTranscriber.TranscribeAsync(what, language, config,
                CancellationToken.None, (kept, dropped) => counts = $"{kept} word(s) kept, {dropped} dropped")).GetAwaiter().GetResult();
            if (transcript == null) { GD.PrintErr("[lyrictable] transcription failed"); return null; }
            LyricCache.Save(cache, transcript);
            GD.Print(FormattableString.Invariant($"[lyrictable] {name}: transcribed in {watch.Elapsed.TotalSeconds:F1} s: {counts}"));
        }
        else GD.Print($"[lyrictable] {name}: cached transcript, {transcript.Words.Length} word(s)");
        return transcript;
    }

    /// <summary>With the CD's <c>&lt;id&gt;.json</c> beside the audio (read only): what the music gate keeps.</summary>
    private static void Gate(string what, LyricConfig config, LyricEvent[] events)
    {
        string json = Path.ChangeExtension(what, ".json");
        if (!File.Exists(json) || CdInfo.FromJson(File.ReadAllText(json)) is not { } cd) return;
        var energy = LyricMoodRuntime.MusicEnergy(cd);
        var kept = LyricGate.Apply(events, energy, config.ExcitedMinEnergy, config.CalmMaxEnergy);
        int Excitement(LyricEvent[] e) => e.Count(x => x.Axis == LyricGate.Axis);
        GD.Print($"[lyrictable] music gate: {events.Length} event(s) before ({Excitement(events)} excitement_calm), {kept.Length} after ({Excitement(kept)} excitement_calm)");
        foreach (var e in events.Where(e => e.Axis == LyricGate.Axis))
            GD.Print(FormattableString.Invariant(
                $"[lyrictable]   {e.T0,6:F1}..{e.T1,6:F1} s {(e.Positive ? "excited" : "calm")}: energy {energy(e.T0, e.T1) ?? float.NaN:F2}, {(kept.Contains(e) ? "kept" : "dropped")}"));
    }

    private static string On(LyricConfig config, LyricThreshold[] on) => "on: " + string.Join("  ",
        config.Axes.Select((a, i) => FormattableString.Invariant($"{a.Name} +{on[i].Positive:F2} -{on[i].Negative:F2}")));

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

    // the second held-out set: opposite pairs and lines in a lyric's register, written before the scale and
    // neutral calibration and never edited since. Not anchors, and no anchor may be a near-copy.
    private static readonly (int Axis, string Positive, string Negative)[] HeldOutPairs =
    {
        (0, "mon sourire ne me quitte plus", "j'ai envie de pleurer toute la journée"),
        (0, "heute lacht mir die ganze Welt", "ich kann nicht aufhören zu weinen"),
        (1, "resta con me, sei tutto per me", "vattene, non ti sopporto più"),
        (1, "you are the one I cherish", "get out before I lose my temper"),
        (2, "alziamo il volume, stanotte si esplode", "chiudo gli occhi, tutto tace"),
        (2, "the whole crowd is roaring and jumping", "drifting gently off to sleep"),
        (3, "attends, c'est toi, je rêve", "les heures passent et rien ne change"),
        (3, "wer hätte das je gedacht", "ich gähne, hier passiert einfach nichts"),
    };

    private static readonly string[] HeldOutNeutral =
    {
        "je marche le long du quai", "tu passes devant la boulangerie", "on prend la route vers le nord",
        "ich zieh die Jacke an und geh", "wir fahren an den Feldern vorbei", "das Licht im Flur geht an",
        "cammino fino alla fermata", "metto le chiavi nella tasca", "il treno passa oltre il ponte",
        "I pour the coffee in the morning", "we walk along the railway line", "she opens the window and looks out",
    };

    // the third held-out set (#2552, comparing scorers): three lines a language and pole, eight neutral ones a
    // language. Invented, written and committed before the classifier was run on any text, never edited since.
    private static readonly (int Axis, bool Positive, string[] Lines)[] BlindPoles =
    {
        (0, true, new[]
        {
            "j'ai des ailes depuis ce matin", "chaque jour a le goût du miel", "merci la vie, je danse dans la cuisine",
            "mir wird ganz leicht ums Herz", "heute passt einfach alles zusammen", "ich grinse wie ein Kind im Sommer",
            "oggi mi scoppia il cuore di allegria", "che bello svegliarsi così", "ballo da solo e rido di gusto",
            "I've got sunshine in my pockets", "can't wipe this grin off my face", "thank you, world, for a day like this",
        }),
        (0, false, new[]
        {
            "ta chaise reste vide et moi je sombre", "je n'ai plus la force de sourire", "il pleut dedans depuis que tu es partie",
            "ich vermisse dich, es zerreißt mich", "nichts heilt diese Wunde in mir", "die Nacht ist schwer und ich bin leer",
            "senza di te non respiro più", "ho il petto pieno di lacrime", "addio, e mi crolla il mondo",
            "I keep your sweater and I fall apart", "nobody calls and the grey won't lift", "I buried all my hopes last winter",
        }),
        (1, true, new[]
        {
            "tes yeux sont ma maison", "reste encore, ma douce, contre ma peau", "je veux vieillir à côté de toi",
            "nur bei dir will ich sein", "dein Kuss macht mich ganz warm", "du und ich, für immer zu zweit",
            "le tue labbra sono casa mia", "voglio invecchiare accanto a te", "dormi sul mio petto, dolcezza",
            "your hand fits perfectly in mine", "I'd choose you in every lifetime", "stay the night, sweetheart, stay close",
        }),
        (1, false, new[]
        {
            "j'en ai marre de tes mensonges", "dégage, je ne veux plus voir ta tête", "tu m'as trahi, sale menteur",
            "verschwinde, ich kann dein Gesicht nicht mehr sehen", "deine Lügen bringen mich zur Weißglut", "du hast mich verraten, du Schwein",
            "sparisci, non voglio più vederti", "le tue bugie mi fanno schifo", "maledetto, mi hai tradito",
            "I'm sick of every lie you tell", "get your filthy hands off my life", "you stabbed me in the back, you snake",
        }),
        (2, true, new[]
        {
            "les basses cognent, montez le son", "cette nuit on brûle la ville", "debout, debout, le sol tremble",
            "der Bass wummert, alle Hände hoch", "heute reißen wir die Hütte ab", "mein Puls rast, gib Vollgas",
            "su le mani, pompa il volume", "stanotte la città prende fuoco", "il cuore a mille, non fermarti",
            "turn it up till the windows shake", "hands in the air, we own tonight", "my pulse is racing, hit the gas",
        }),
        (2, false, new[]
        {
            "la neige tombe sans un bruit", "ferme les yeux, plus rien ne presse", "une barque glisse sur le lac endormi",
            "leise schaukelt das Boot im Mondlicht", "schließ die Augen, nichts drängt mehr", "der Schnee fällt lautlos auf die Wiese",
            "la neve cade senza rumore", "chiudi gli occhi, non c'è fretta", "una barca dondola piano sul lago",
            "snow is falling without a sound", "close your eyes, there is no hurry", "the boat drifts on a sleepy lake",
        }),
        (3, true, new[]
        {
            "toi ici ? mais comment c'est possible", "le ciel s'ouvre, je reste bouche bée", "attends, quoi ? répète un peu",
            "du hier? wie kann das sein", "mir bleibt glatt der Mund offen", "warte mal, hast du das gesehen",
            "tu qui? ma com'è possibile", "resto a bocca aperta, guarda là", "aspetta, cosa? ripeti un po'",
            "wait, you? how can that be", "my jaw just hit the floor", "hold on, did you see that",
        }),
        (3, false, new[]
        {
            "encore un lundi qui ressemble aux autres", "je regarde l'horloge, elle n'avance pas", "tout est plat, tout est gris, tant pis",
            "schon wieder Montag, alles wie gehabt", "ich starre auf die Uhr, sie steht", "alles so fad, mir ist es gleich",
            "un altro lunedì uguale agli altri", "guardo l'orologio e non si muove", "tutto piatto, tutto insipido, pazienza",
            "another Monday just like the last", "I watch the clock, it barely crawls", "it's all so bland, I couldn't care less",
        }),
    };

    private static readonly string[] BlindNeutral =
    {
        "je range les assiettes dans le placard", "le facteur passe devant la mairie", "il y a deux vélos contre le mur", "on change de train à Lausanne",
        "tu signes en bas de la page", "la lampe est posée près du lit", "je traverse le parking avec un sac", "nous prenons la deuxième rue à droite",
        "ich räume die Teller in den Schrank", "der Postbote geht am Rathaus vorbei", "zwei Fahrräder lehnen an der Wand", "wir steigen in Bern um",
        "du unterschreibst unten auf der Seite", "die Lampe steht neben dem Bett", "ich gehe mit der Tasche über den Parkplatz", "wir nehmen die zweite Straße rechts",
        "metto i piatti nella credenza", "il postino passa davanti al municipio", "ci sono due bici contro il muro", "cambiamo treno a Lugano",
        "firmi in fondo alla pagina", "la lampada sta vicino al letto", "attraverso il parcheggio con una borsa", "prendiamo la seconda strada a destra",
        "I stack the plates in the cupboard", "the postman walks past the town hall", "two bicycles lean against the wall", "we change trains at the next stop",
        "you sign at the bottom of the page", "the lamp stands next to the bed", "I cross the car park with a bag", "we take the second street on the right",
    };

    private const string Negation = "je ne suis pas content";

    private static bool Check(ILyricScorer scorer, LyricConfig config)
    {
        float[] Score(string text) => scorer.Score(new[] { text }, CancellationToken.None)[0];
        var on = LyricScoring.Thresholds(config, scorer, CancellationToken.None);
        GD.Print("[lyrictable] " + On(config, on));
        int failed = CheckSet("set 1", Pairs, Neutral, Score, config, on) + CheckSet("set 2", HeldOutPairs, HeldOutNeutral, Score, config, on);
        GD.Print($"[lyrictable] info negation '{Negation}': {Axes(config, Score(Negation))}");
        return failed == 0;
    }

    /// <summary>One set's failures: a pair that does not lean both ways, a neutral line that reaches a threshold that makes events.</summary>
    private static int CheckSet(string name, (int Axis, string Positive, string Negative)[] pairs, string[] neutral,
        Func<string, float[]> score, LyricConfig config, LyricThreshold[] on)
    {
        int badPairs = 0, badNeutral = 0;
        foreach (var (axis, positive, negative) in pairs)
        {
            float p = score(positive)[axis], n = score(negative)[axis];
            bool ok = p > 0f && n < 0f;
            GD.Print(FormattableString.Invariant(
                $"[lyrictable] {(ok ? "ok  " : "FAIL")} {name} {config.Axes[axis].Name}: {p,5:+0.00;-0.00;0.00} '{positive}' / {n,5:+0.00;-0.00;0.00} '{negative}'"));
            if (!ok) badPairs++;
        }
        foreach (string text in neutral)
        {
            var scores = score(text);
            bool ok = Enumerable.Range(0, scores.Length).All(a => scores[a] < on[a].Positive && (!config.Axes[a].NegativeEvents || -scores[a] < on[a].Negative));
            GD.Print($"[lyrictable] {(ok ? "ok  " : "FAIL")} {name} neutral '{text}': {Axes(config, scores)}");
            if (!ok) badNeutral++;
        }
        GD.Print($"[lyrictable] {name}: {badPairs}/{pairs.Length} pair(s) failed, {badNeutral}/{neutral.Length} neutral failed");
        return badPairs + badNeutral;
    }
}
