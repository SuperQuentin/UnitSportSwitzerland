using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace UnitSport.Audio.Cd.Lyrics;

/// <summary>
/// One emotion axis: its anchor phrases per pole and language, and the score that starts an event.
/// <paramref name="NegativeEvents"/> false (<c>negativeEvents</c>): the negative anchors still shape the scores, but
/// that side never makes an event.
/// </summary>
public sealed record LyricAxis(string Name, float On,
    IReadOnlyDictionary<string, string[]> Positive, IReadOnlyDictionary<string, string[]> Negative, bool NegativeEvents = true);

/// <summary><c>assets/lyrics/lyric_mood.json</c> (#2552): the axes, their anchors and every threshold. Pure.</summary>
public sealed class LyricConfig
{
    public const string ResourcePath = "res://assets/lyrics/lyric_mood.json";

    /// <summary>The axes, in the order <see cref="LyricEvent.Axis"/> and the scores count them.</summary>
    public static readonly string[] AxisNames = { "joy_sadness", "love_anger", "excitement_calm", "surprise_boredom" };

    /// <summary>The languages every anchor set is written in.</summary>
    public static readonly string[] AnchorLanguages = { "fr", "de", "it", "en" };

    public LyricAxis[] Axes { get; private init; } = Array.Empty<LyricAxis>();
    public IReadOnlyDictionary<string, string[]> Neutral { get; private init; } = new Dictionary<string, string[]>();
    public int WindowWords { get; private init; }
    public float WindowSeconds { get; private init; }
    public float SmoothingSeconds { get; private init; }
    public float OffRatio { get; private init; }
    public float MinSeconds { get; private init; }
    public float CooldownSeconds { get; private init; }
    public float MergeGapSeconds { get; private init; }
    public float VocalGate { get; private init; }
    public string[] Languages { get; private init; } = Array.Empty<string>();

    /// <summary>The music gate (<see cref="LyricGate"/>).</summary>
    public float ExcitedMinEnergy { get; private init; }
    public float CalmMaxEnergy { get; private init; }

    /// <summary>False: the words are deleted once scored, and a rescore listens again.</summary>
    public bool KeepTranscript { get; private init; }

    private string _content = "";

    /// <summary>Changes when the file or the scorer does: what a stored <see cref="LyricTimeline"/> is checked against.</summary>
    public string Hash(string scorerName) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(_content + "\n" + scorerName)))[..12].ToLowerInvariant();

    /// <summary>Throws <see cref="InvalidDataException"/> on a file that is not a complete config.</summary>
    public static LyricConfig Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
            var root = doc.RootElement;
            var axes = root.GetProperty("axes").EnumerateArray().Select(a => new LyricAxis(
                a.GetProperty("name").GetString()!, Number(a, "on"), Phrases(a.GetProperty("positive")), Phrases(a.GetProperty("negative")),
                !a.TryGetProperty("negativeEvents", out var dips) || dips.GetBoolean())).ToArray();
            if (!axes.Select(a => a.Name).SequenceEqual(AxisNames))
                throw new InvalidDataException("axes must be " + string.Join(", ", AxisNames) + ", in that order");
            var window = root.GetProperty("window");
            var music = root.GetProperty("music");
            return new LyricConfig
            {
                Axes = axes,
                Neutral = Phrases(root.GetProperty("neutral")),
                WindowWords = Math.Max(1, window.GetProperty("words").GetInt32()),
                WindowSeconds = Number(window, "seconds"),
                SmoothingSeconds = Number(root, "smoothingSeconds"),
                OffRatio = Number(root, "offRatio"),
                MinSeconds = Number(root, "minSeconds"),
                CooldownSeconds = Number(root, "cooldownSeconds"),
                MergeGapSeconds = Number(root, "mergeGapSeconds"),
                VocalGate = Number(root, "vocalGate"),
                ExcitedMinEnergy = Number(music, "excitedMinEnergy"),
                CalmMaxEnergy = Number(music, "calmMaxEnergy"),
                KeepTranscript = !root.TryGetProperty("keepTranscript", out var keep) || keep.GetBoolean(),
                Languages = root.GetProperty("languages").EnumerateArray().Select(e => e.GetString()!).ToArray(),
                // a checkout with CRLF line ends hashes like any other
                _content = json.Replace("\r\n", "\n"),
            };
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException("lyric mood config: " + e.Message, e);
        }
    }

    private static float Number(JsonElement e, string name) => e.GetProperty(name).GetSingle();

    private static Dictionary<string, string[]> Phrases(JsonElement e)
    {
        var d = AnchorLanguages.ToDictionary(l => l, l => e.GetProperty(l).EnumerateArray().Select(p => p.GetString()!).ToArray());
        if (d.Values.Any(v => v.Length == 0)) throw new InvalidDataException("a language has no phrases");
        return d;
    }
}
