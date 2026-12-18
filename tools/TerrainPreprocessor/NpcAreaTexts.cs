using System.Text;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// The descriptions of <c>--npc-areas</c> (#2346): asks the model, keeps what <see cref="NpcAreaRules.Refusal"/> lets through. The seed stays
/// fixed (at temperature 0 another seed gives the same text); after a refusal the same prompt is sent again with the refused text and
/// the reason appended, so a retry is different and still deterministic. After <see cref="Attempts"/> refusals the text is empty. Every
/// answer, accepted or refused, is kept in the cache TSV (<c>hash text</c>, the hash over model name and the full prompt), so a rerun
/// asks nothing and gives the same bytes.
/// </summary>
public sealed class NpcAreaTexts
{
    public const int Seed = 7, Attempts = 3, SaveEvery = 50;
    private const string CacheHeader = "# npc_texts v3";

    private readonly NpcAreaModel _model;
    private readonly string? _cacheFile;
    private readonly SortedDictionary<string, string> _cache = new(StringComparer.Ordinal);
    private bool _dirty;

    public int Accepted, Refused, Asked;
    public readonly SortedDictionary<string, int> Reasons = new(StringComparer.Ordinal);
    /// <summary>The server stopped answering: the texts asked after that are empty and a rerun with the cache finishes them.</summary>
    public bool Down { get; private set; }

    public NpcAreaTexts(NpcAreaModel model, string? cacheFile)
    {
        _model = model;
        _cacheFile = cacheFile;
        if (cacheFile == null || !File.Exists(cacheFile)) return;
        foreach (string line in File.ReadLines(cacheFile, Encoding.UTF8))
        {
            var c = line.Split('\t');
            if (line.StartsWith('#') || c.Length < 2) continue;
            _cache[c[0]] = c[1];
        }
    }

    public static string Retry(string prompt, string reason, string text) =>
        $"{prompt}\nYour last text was refused ({reason}): {text}\nWrite it again without that.";

    public string Describe(string prompt)
    {
        string current = prompt;
        for (int attempt = 0; attempt < Attempts; attempt++)
        {
            string hash = NpcAreaModel.Key(_model.Name, current);
            if (!_cache.TryGetValue(hash, out var text))
            {
                if (Down) return "";
                Asked++;
                string? answer = _model.Describe(current, Seed);
                if (answer == null) { Down = true; return ""; }
                _cache[hash] = text = answer.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ').Trim();
                _dirty = true;
                if (Asked % SaveEvery == 0) Save();
            }
            // judged on every run, not kept: a stricter checker must see the old texts again
            if (NpcAreaRules.Refusal(text, prompt) is not { } reason) { Accepted++; return text; }
            Refused++;
            Reasons[reason] = Reasons.GetValueOrDefault(reason) + 1;
            current = Retry(prompt, reason, text);
        }
        return "";
    }

    public void Save()
    {
        if (_cacheFile == null || !_dirty) return;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_cacheFile))!);
        var sb = new StringBuilder(CacheHeader).Append('\n');
        foreach (var (hash, text) in _cache) sb.Append(hash).Append('\t').Append(text).Append('\n');
        File.WriteAllText(_cacheFile, sb.ToString(), new UTF8Encoding(false));
        _dirty = false;
    }
}
