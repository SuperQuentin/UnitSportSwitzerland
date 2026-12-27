using System;
using System.IO;
using System.Linq;
using UnitSport.Audio.Cd.Lyrics;
using Xunit;

namespace UnitSport.Tests;

public class LyricEmotionTests
{
    /// <summary>Sentences and their ids from Hugging Face <c>tokenizers</c> 0.23.3 on the classifier's tokenizer.json.</summary>
    private static readonly (string Text, int[] Ids)[] HuggingFace =
    {
        ("je suis heureux", new[] { 2, 1957, 20154, 66982, 1 }),
        ("Je ne suis pas content !", new[] { 2, 3893, 679, 20154, 1806, 3381, 1241, 1 }),
        ("l'été s'achève, ô là là", new[] { 2, 533, 235303, 15331, 485, 235303, 967, 31048, 235269, 38225, 5536, 5536, 1 }),
        ("ça m'énerve, d'accord ?", new[] { 2, 20133, 519, 235303, 235335, 1158, 524, 235269, 499, 235303, 58784, 1654, 1 }),
        ("TU ME MANQUES TELLEMENT", new[] { 2, 42605, 9004, 12932, 50509, 584, 56681, 5176, 1 }),
        ("ich liebe dich über alles", new[] { 2, 4710, 50661, 21113, 5149, 17280, 1 }),
        ("Die Straße ist naß und müde", new[] { 2, 3804, 52721, 2641, 1584, 235494, 930, 14702, 495, 1 }),
        ("Schon WIEDER derselbe Tag\u2026", new[] { 2, 88528, 647, 19379, 849, 218600, 10634, 235417, 1 }),
        ("wir tanzen 'til morgen früh", new[] { 2, 6254, 4682, 2450, 777, 1136, 62114, 82478, 1 }),
        ("ti amo così tanto", new[] { 2, 959, 29577, 26818, 11667, 1 }),
        ("perché non c'è più nessuno", new[] { 2, 30989, 2173, 498, 235303, 235415, 8189, 105205, 1 }),
        ("È UNA FOLLIA, dai dai dai", new[] { 2, 39084, 64780, 15791, 1650, 2993, 235269, 26090, 26090, 26090, 1 }),
        ("l\u2019amore è l\u2019unica via", new[] { 2, 533, 235349, 63168, 4039, 533, 235349, 119890, 3998, 1 }),
        ("I can't believe it's over", new[] { 2, 590, 798, 235303, 235251, 4564, 665, 235303, 235256, 1163, 1 }),
        ("SHE SAID: \"WAIT!\" (again)", new[] { 2, 26407, 107622, 235292, 664, 60837, 4496, 591, 25811, 235275, 1 }),
        ("rock'n'roll all night long", new[] { 2, 7095, 235303, 235254, 235303, 1759, 832, 3354, 1497, 1 }),
        ("I love you \U0001F60D so much \U0001F525", new[] { 2, 590, 2182, 692, 46434, 712, 1683, 72373, 1 }),
        ("  leading and trailing spaces   ", new[] { 2, 235248, 8133, 578, 60732, 14130, 235248, 235248, 235248, 1 }),
        ("double  and   triple spaces inside", new[] { 2, 4199, 235248, 578, 235248, 235248, 22289, 14130, 5580, 1 }),
        ("x", new[] { 2, 1141, 1 }),
        ("naïveté, façade, crème brûlée, Zürich, Œuvre", new[] { 2, 111044, 7792, 235335, 235269, 84523, 235269, 60750, 83544, 42829, 235269, 68656, 235269, 235248, 239554, 38238, 1 }),
        ("yeah yeah yeah, na-na-na, oh-oh", new[] { 2, 12858, 12858, 12858, 235269, 1584, 235290, 556, 235290, 556, 235269, 8370, 235290, 1592, 1 }),
        ("1234 fois, 100% sûr", new[] { 2, 235248, 235274, 235284, 235304, 235310, 15845, 235269, 235248, 235274, 235276, 235276, 235358, 52477, 1 }),
        ("rare: \U0001CC00 \u2D30 \U000E0041 ok", new[] { 2, 8834, 235292, 235248, 457, 373, 393, 345, 235248, 247914, 235248, 253613, 4634, 1 }),
        ("", new[] { 2, 1 }),
    };

    [Fact]
    public void Tokenizer_gives_the_Hugging_Face_ids()
    {
        // the model is fetched, never in the repo (tools/deploy/get-lyric-models.sh --emotions)
        string file = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData),
            "Godot", "app_userdata", "UnitSportSwitzerland", "models", "lyrics", "emotions", "tokenizer.json");
        if (!File.Exists(file)) return;
        GemmaTokenizer tokenizer;
        using (var s = File.OpenRead(file)) tokenizer = new GemmaTokenizer(s);
        foreach (var (text, ids) in HuggingFace) Assert.Equal(ids, tokenizer.Encode(text, 128));
    }

    [Fact]
    public void A_label_at_its_threshold_scores_on()
    {
        Assert.Equal(0f, EmotionMap.Normalise(0f, 0.2f, 0.5f));
        Assert.Equal(0.25f, EmotionMap.Normalise(0.1f, 0.2f, 0.5f), 5);
        Assert.Equal(0.5f, EmotionMap.Normalise(0.2f, 0.2f, 0.5f), 5);
        Assert.Equal(0.75f, EmotionMap.Normalise(0.6f, 0.2f, 0.5f), 5);
        Assert.Equal(1f, EmotionMap.Normalise(1f, 0.2f, 0.5f), 5);
    }

    [Fact]
    public void Labels_land_on_their_side_and_calm_and_boredom_have_none()
    {
        var on = new[] { 0.5f, 0.5f, 0.5f, 0.5f };
        float[] Only(params string[] sure) => EmotionMap.Score(
            EmotionMap.Labels.Select(l => sure.Contains(l.Label) ? 20f : -20f).ToArray(), on);
        Assert.Equal(28, EmotionMap.Labels.Length);
        Assert.Equal(new[] { -1f, 1f, 0f, 0f }, Only("grief", "desire").Select(v => MathF.Round(v, 3)));
        Assert.Equal(new[] { 1f, -1f, 1f, 1f }, Only("gratitude", "disgust", "excitement", "surprise").Select(v => MathF.Round(v, 3)));
        Assert.Equal(new[] { 0f, 0f, 0f, 0f }, Only("neutral").Select(v => MathF.Round(v, 3)));
        Assert.True(EmotionMap.Covers(0, false));
        Assert.False(EmotionMap.Covers(2, false));
        Assert.False(EmotionMap.Covers(3, false));
    }

    [Fact]
    public void Combined_takes_calm_and_boredom_from_the_embedder()
    {
        var on = Enumerable.Repeat(new LyricThreshold(0.5f, 0.5f), 4).ToArray();
        var (scores, thresholds) = LyricMetrics.Combine(
            new[] { new[] { 0.2f, 0.1f, 0.1f, 0.9f } }, on,
            new[] { new[] { -0.9f, 0.8f, -0.8f, -0.6f } }, on.Select(_ => new LyricThreshold(0.7f, 0.6f)).ToArray());
        Assert.Equal(new[] { 0.2f, 0.1f, -0.8f, 0.9f }, scores[0]);
        Assert.Equal(new LyricThreshold(0.5f, 0.6f), thresholds[2]);
        Assert.Equal(new LyricThreshold(0.5f, 0.5f), thresholds[0]);
    }

    [Fact]
    public void Correlation_coverage_and_agreement()
    {
        Assert.Equal(-1.0, LyricMetrics.Correlation(new[] { 0f, 1f, 2f }, new[] { 2f, 1f, 0f })!.Value, 6);
        Assert.Null(LyricMetrics.Correlation(new[] { 0f, 1f }, new[] { 3f, 3f }));
        LyricEvent E(float t0, float t1, bool positive, byte axis = 0) => new(t0, t1, axis, positive, 200);
        Assert.Equal(7f, LyricMetrics.Covered(new[] { E(10, 12, true), E(0, 4, true), E(2, 5, false) }));
        Assert.Equal((1, 2), LyricMetrics.Agreement(new[] { E(0, 4, true), E(10, 12, true) },
            new[] { E(3, 6, true), E(11, 14, false), E(0, 4, false, 1) }));
        Assert.True(LyricMetrics.Fires(new[] { -0.6f }, 0, false, new[] { new LyricThreshold(0.5f, 0.5f) }));
    }
}
