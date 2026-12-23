using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace UnitSport.Audio.Cd.Lyrics;

/// <summary>
/// The Gemma-style BPE of a Hugging Face <c>tokenizer.json</c> (the emotion classifier's, #2552): spaces become ▁,
/// one word a ▁, merges by rank, a character outside the vocabulary spelled as its UTF-8 bytes. Here because
/// <c>Microsoft.ML.Tokenizers</c> 3.0.0 reads only Unigram from a tokenizer.json and its BPE has no byte fallback.
/// Added tokens typed into the text are not recognised: sung words hold none. Pure.
/// </summary>
public sealed class GemmaTokenizer
{
    private const char Space = '▁';
    private const int Eos = 1, Bos = 2;

    private readonly Dictionary<string, int> _vocab = new(StringComparer.Ordinal);
    private readonly Dictionary<(int, int), (int Rank, int Id)> _merges = new();

    public GemmaTokenizer(Stream tokenizerJson)
    {
        using var doc = JsonDocument.Parse(tokenizerJson);
        var model = doc.RootElement.GetProperty("model");
        foreach (var t in model.GetProperty("vocab").EnumerateObject()) _vocab[t.Name] = t.Value.GetInt32();
        int rank = 0;
        foreach (var m in model.GetProperty("merges").EnumerateArray())
        {
            string a = m[0].GetString()!, b = m[1].GetString()!;
            if (_vocab.TryGetValue(a, out int x) && _vocab.TryGetValue(b, out int y) && _vocab.TryGetValue(a + b, out int id))
                _merges[(x, y)] = (rank, id);
            rank++;
        }
    }

    /// <summary>The ids, between the start and end tokens, at most <paramref name="max"/> of them.</summary>
    public int[] Encode(string text, int max)
    {
        var ids = new List<int> { Bos };
        string s = text.Replace(' ', Space);
        if (s.Length > 0 && s[0] != Space) s = Space + s;
        for (int from = 0; from < s.Length;)
        {
            int next = s.IndexOf(Space, from + 1);
            if (next < 0) next = s.Length;
            Word(s.AsSpan(from, next - from), ids);
            from = next;
        }
        if (ids.Count > max - 1) ids.RemoveRange(max - 1, ids.Count - (max - 1));
        ids.Add(Eos);
        return ids.ToArray();
    }

    private void Word(ReadOnlySpan<char> word, List<int> into)
    {
        var parts = new List<int>();
        Span<byte> utf8 = stackalloc byte[4];
        foreach (var rune in word.EnumerateRunes())
        {
            if (_vocab.TryGetValue(rune.ToString(), out int id)) { parts.Add(id); continue; }
            int n = rune.EncodeToUtf8(utf8);
            for (int i = 0; i < n; i++) parts.Add(_vocab[FormattableString.Invariant($"<0x{utf8[i]:X2}>")]);
        }
        while (parts.Count > 1)
        {
            int best = -1;
            (int Rank, int Id) merge = (int.MaxValue, 0);
            for (int i = 0; i + 1 < parts.Count; i++)
                if (_merges.TryGetValue((parts[i], parts[i + 1]), out var m) && m.Rank < merge.Rank) (best, merge) = (i, m);
            if (best < 0) break;
            parts[best] = merge.Id;
            parts.RemoveAt(best + 1);
        }
        into.AddRange(parts);
    }
}
