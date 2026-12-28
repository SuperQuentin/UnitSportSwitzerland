using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace UnitSport.Trailer;

// Plain C#, no Godot: linked into the unit tests (SpeechTimingTests).

/// <summary>A sentence placed on its shot's film clock: from <paramref name="T"/> for <paramref name="Seconds"/>, s.</summary>
public sealed record TimedLine(string Text, double T, double Seconds, IReadOnlyList<(float From, float To)>? Speech = null)
{
    /// <summary>
    /// When <paramref name="word"/> (part of the text, as written) starts to be said, film clock. A recording with one
    /// span a phrase keeps the word inside its phrase's span; letters share the time within it.
    /// </summary>
    public double At(string word)
    {
        int at = Text.IndexOf(word, StringComparison.OrdinalIgnoreCase);
        if (at < 0) throw new ArgumentException($"\"{word}\" is not in \"{Text}\"");
        var phrases = SpeechTiming.Phrases(Text);
        if (Speech != null && Speech.Count == phrases.Count)
            for (int i = phrases.Count - 1; i >= 0; i--)
                if (at >= phrases[i].Start)
                {
                    var (from, to) = Speech[i];
                    return T + from + (to - from) * Letters(phrases[i].Start, at) / (double)Math.Max(1, Letters(phrases[i].Start, phrases[i].End));
                }
        return T + Seconds * Letters(0, at) / Math.Max(1, Letters(0, Text.Length));
    }

    private int Letters(int from, int to)
    {
        int n = 0;
        for (int i = from; i < to; i++)
            if (char.IsLetterOrDigit(Text[i])) n += char.IsDigit(Text[i]) ? 4 : 1;   // a digit is said as a word
        return n;
    }
}

/// <summary>Where an explainer's sentences sit in a shot (#3123), from their recordings' lengths or a reading pace.</summary>
public static class SpeechTiming
{
    /// <summary>The pace without a recording, characters a second.</summary>
    public const double CharsPerSecond = 14.0;
    /// <summary>Air before a shot's first sentence, between two, and at least after its last, s.</summary>
    public const double Lead = 0.3, Gap = 0.3, Tail = 0.45;
    /// <summary>A shot's length is a whole number of these, s: 3 frames at 30 fps.</summary>
    public const double Step = 0.1;

    /// <summary>The sentences one after another, and the shot's length in <see cref="Step"/>s.</summary>
    public static (IReadOnlyList<TimedLine> Lines, int Steps) Lay(IReadOnlyList<string> sentences,
        Func<string, (double Seconds, IReadOnlyList<(float From, float To)> Speech)?>? recorded = null)
    {
        var lines = new List<TimedLine>(sentences.Count);
        double t = Lead;
        foreach (string text in sentences)
        {
            var clip = recorded?.Invoke(text);
            var line = new TimedLine(text, Math.Round(t, 3), clip?.Seconds ?? text.Length / CharsPerSecond, clip?.Speech);
            lines.Add(line);
            t = line.T + line.Seconds + Gap;
        }
        return (lines, (int)Math.Ceiling((t - Gap + Tail) / Step - 1e-6));
    }

    private static readonly Regex Punctuation = new(@"[.!?…,;:—–]+");

    /// <summary>The phrases of a text as the recording tool cuts them: at punctuation, a number's own comma apart.</summary>
    internal static List<(int Start, int End)> Phrases(string text)
    {
        var found = new List<(int, int)>();
        int from = 0;
        void Add(int to)
        {
            for (int i = from; i < to; i++)
                if (char.IsLetterOrDigit(text[i])) { found.Add((from, to)); return; }
        }
        foreach (Match m in Punctuation.Matches(text))
        {
            if (m.Value == "," && m.Index > 0 && m.Index + 1 < text.Length && char.IsDigit(text[m.Index - 1]) && char.IsDigit(text[m.Index + 1])) continue;
            Add(m.Index);
            from = m.Index + m.Length;
        }
        Add(text.Length);
        return found;
    }
}
