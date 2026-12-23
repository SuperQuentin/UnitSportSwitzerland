using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace UnitSport.Audio.Cd.Lyrics;

/// <summary>
/// whisper-cli's <c>-ojf</c> output (run with <c>--max-len 1 --split-on-word</c>: a segment per word) into
/// words, and the filters that drop what was not sung. Pure.
/// </summary>
public static class WhisperJson
{
    private const int BracketWords = 12;     // how far a bracket's closing is looked for
    private const float SamePeriod = 0.2f;   // repeats this regular are a loop
    private const int LoopRepeats = 4, LoopWords = 6;

    /// <summary>
    /// The detected language and the words. whisper.cpp writes raw bytes and a character can be split
    /// between two pieces, so the file is read one byte per char (Latin-1) and each word decoded as UTF-8
    /// once its pieces are joined. Special tokens, [bracketed] non-speech and music notes are left out.
    /// </summary>
    public static (string Language, List<LyricWord> Words) Parse(byte[] json)
    {
        using var doc = JsonDocument.Parse(Encoding.Latin1.GetString(json));
        var root = doc.RootElement;
        string language = root.TryGetProperty("result", out var result) && result.TryGetProperty("language", out var l)
            ? l.GetString() ?? "" : "";
        var pieces = new List<(float T0, float T1, string Raw)>();
        foreach (var s in root.GetProperty("transcription").EnumerateArray())
        {
            string text = s.GetProperty("text").GetString() ?? "";
            if (text.Length == 0 || text.TrimStart().StartsWith("[_", StringComparison.Ordinal)) continue;
            var o = s.GetProperty("offsets");
            float t0 = o.GetProperty("from").GetInt64() / 1000f, t1 = o.GetProperty("to").GetInt64() / 1000f;
            // no leading space: the rest of the word before
            if (pieces.Count > 0 && text[0] != ' ' && text[0] is not ('[' or '('))
                pieces[^1] = (pieces[^1].T0, t1, pieces[^1].Raw + text);
            else pieces.Add((t0, t1, text));
        }
        var words = pieces.Select(p => new LyricWord(p.T0, p.T1, Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(p.Raw)).Trim()));
        return (language, DropNonSpeech(words.ToList()));
    }

    private static List<LyricWord> DropNonSpeech(List<LyricWord> words)
    {
        var kept = new List<LyricWord>();
        for (int i = 0; i < words.Count; i++)
        {
            string t = words[i].Text;
            int open = t.IndexOfAny(new[] { '[', '(', '{', '*' });
            if (open >= 0)
            {
                char close = t[open] switch { '[' => ']', '(' => ')', '{' => '}', _ => '*' };
                for (int j = i; j < words.Count && j - i < BracketWords; j++)
                    if (words[j].Text.IndexOf(close, j == i ? open + 1 : 0) >= 0) { i = j; break; }
                continue;
            }
            if (!t.Any(char.IsLetterOrDigit)) continue;   // notes, lone punctuation
            string clean = t.Replace("♪", "").Replace("♫", "").Trim();
            kept.Add(words[i] with { Text = clean });
        }
        return kept;
    }

    /// <summary>
    /// A transcript's words after the filters: nothing when the detected language is not one of
    /// <paramref name="allowed"/> (whisper-cli detects one language a file); else without loops in quiet
    /// stretches and without words under the vocal gate, both measured on the audio transcribed.
    /// </summary>
    public static LyricWord[] Filter(string language, IReadOnlyList<LyricWord> words,
        float[] samples, int rate, float gate, IReadOnlyList<string> allowed)
    {
        if (!allowed.Contains(language)) return Array.Empty<LyricWord>();
        var level = new VocalLevel(samples, rate, gate);
        return DropQuietLoops(words, level).Where(w => level.Loud(w.T0, w.T1)).ToArray();
    }

    /// <summary>
    /// A phrase of up to <see cref="LoopWords"/> words said 4 times or more back to back at near-identical
    /// intervals, where the voice is mostly under the gate: Whisper stuck on leaked music. A sung chorus
    /// repeats too, but with a voice under it, and stays.
    /// </summary>
    private static List<LyricWord> DropQuietLoops(IReadOnlyList<LyricWord> words, VocalLevel level)
    {
        var drop = new bool[words.Count];
        for (int size = 1; size <= LoopWords; size++)
        {
            for (int i = 0; i + size * LoopRepeats <= words.Count; i++)
            {
                int repeats = 1;
                float period = words[i + size].T0 - words[i].T0;
                while (i + (repeats + 1) * size <= words.Count
                    && SamePhrase(words, i, i + repeats * size, size)
                    && Math.Abs(words[i + repeats * size].T0 - words[i + (repeats - 1) * size].T0 - period) <= SamePeriod)
                    repeats++;
                if (repeats < LoopRepeats) continue;
                int end = i + repeats * size;
                if (level.ActiveShare(words[i].T0, words[end - 1].T1) < 0.5f)
                    for (int k = i; k < end; k++) drop[k] = true;
                i = end - 1;
            }
        }
        return words.Where((_, i) => !drop[i]).ToList();
    }

    private static bool SamePhrase(IReadOnlyList<LyricWord> words, int a, int b, int size)
    {
        for (int k = 0; k < size; k++)
            if (!Bare(words[a + k].Text).Equals(Bare(words[b + k].Text), StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    private static string Bare(string s) => new(s.Where(char.IsLetterOrDigit).ToArray());

    /// <summary>The audio's 10 ms levels against the gate times its loud vocal level (99th percentile, as <c>VocalAnalyzer</c>).</summary>
    private sealed class VocalLevel
    {
        private const float Frame = 0.01f, Pad = 0.1f;   // the pad: word times are +-150 ms

        private readonly float[] _energy;
        private readonly float _floor;

        public VocalLevel(float[] samples, int rate, float gate)
        {
            int n = Math.Max(1, (int)(rate * Frame));
            _energy = new float[samples.Length / n];
            for (int f = 0; f < _energy.Length; f++)
            {
                float e = 0f;
                for (int i = f * n; i < (f + 1) * n; i++) e += samples[i] * samples[i];
                _energy[f] = e / n;
            }
            var sorted = (float[])_energy.Clone();
            Array.Sort(sorted);
            _floor = sorted.Length == 0 ? 0f : gate * MathF.Sqrt(sorted[(int)(0.99f * (sorted.Length - 1))]);
        }

        private (int From, int To) Frames(float t0, float t1) =>
            (Math.Clamp((int)(t0 / Frame), 0, _energy.Length), Math.Clamp((int)MathF.Ceiling(t1 / Frame), 0, _energy.Length));

        public bool Loud(float t0, float t1)
        {
            var (from, to) = Frames(t0 - Pad, t1 + Pad);
            if (to <= from) return false;
            float e = 0f;
            for (int f = from; f < to; f++) e += _energy[f];
            float rms = MathF.Sqrt(e / (to - from));
            return rms > 0f && rms >= _floor;
        }

        public float ActiveShare(float t0, float t1)
        {
            var (from, to) = Frames(t0, t1);
            int active = 0;
            for (int f = from; f < to; f++) if (_energy[f] > 0f && MathF.Sqrt(_energy[f]) >= _floor) active++;
            return to > from ? active / (float)(to - from) : 0f;
        }
    }
}
