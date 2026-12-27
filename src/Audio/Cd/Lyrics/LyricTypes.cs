using System;
using System.Text.Json;

namespace UnitSport.Audio.Cd.Lyrics;

/// <summary>One transcribed word and when it is sung, in seconds (+-150 ms on sung lines, #2552). Pure.</summary>
public readonly record struct LyricWord(float T0, float T1, string Text);

/// <summary>
/// The words of a CD's song with their times, cached beside it (<see cref="LyricCache"/>) so a rescore
/// never transcribes again. Holds lyrics: never sent, never logged. Pure.
/// </summary>
public sealed class LyricTranscript
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;
    public string Model { get; set; } = "";
    public string Language { get; set; } = "";

    /// <summary>The vocal gate and allowed languages that filtered <see cref="Words"/>: other ones need the audio again.</summary>
    public float Gate { get; set; }
    public string[] Languages { get; set; } = Array.Empty<string>();
    public LyricWord[] Words { get; set; } = Array.Empty<LyricWord>();

    public string ToJson() => JsonSerializer.Serialize(this);

    /// <summary>Null on bad JSON or another version.</summary>
    public static LyricTranscript? FromJson(string json)
    {
        try
        {
            var t = JsonSerializer.Deserialize<LyricTranscript>(json);
            return t is { Version: CurrentVersion, Words: not null, Model: not null, Language: not null, Languages: not null } ? t : null;
        }
        catch (JsonException) { return null; }
    }
}

/// <summary>One stretch of a song leaning one way on one axis (<see cref="LyricConfig.AxisNames"/>); intensity is the peak |score| x 255. Pure.</summary>
public readonly record struct LyricEvent(float T0, float T1, byte Axis, bool Positive, byte Intensity);

/// <summary>A song's events and what made them. Never holds lyric text. Pure.</summary>
public sealed class LyricTimeline
{
    public string ConfigHash { get; set; } = "";
    public string Scorer { get; set; } = "";
    public LyricEvent[] Events { get; set; } = Array.Empty<LyricEvent>();

    private int _version = 1;

    /// <summary>The <see cref="LyricGate.Current"/> it was read with (#3126); one stored or sent without a number reads as 1.</summary>
    public int Version { get => _version; set => _version = value < 1 ? 1 : value; }

    private float _longest = -1f;

    /// <summary>
    /// <see cref="SongMoodMath.SectionFeels"/>' cache and the analysis it was built from. Fields: never serialised, sent
    /// or compared.
    /// </summary>
    internal object? FeelsOf;
    internal SongFeel[]? Feels;

    /// <summary>The longest event's seconds, measured once: how far back a sample has to look. Events are not changed after.</summary>
    internal float Longest
    {
        get
        {
            if (_longest < 0f)
            {
                float longest = 0f;
                foreach (var e in Events) longest = Math.Max(longest, e.T1 - e.T0);
                _longest = longest;
            }
            return _longest;
        }
    }

    public string ToJson() => JsonSerializer.Serialize(this);

    public static LyricTimeline? FromJson(string json)
    {
        try
        {
            var t = JsonSerializer.Deserialize<LyricTimeline>(json);
            return t is { Events: not null, ConfigHash: not null, Scorer: not null } ? t : null;
        }
        catch (JsonException) { return null; }
    }
}
