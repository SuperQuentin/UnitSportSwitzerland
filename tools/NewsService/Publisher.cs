using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using UnitSport.Npc.News;

namespace UnitSport.NewsService;

public static class Files
{
    /// <summary>Written beside, then moved over: a reader never sees half a file.</summary>
    public static void WriteAtomic(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllBytes(path + ".part", bytes);
        File.Move(path + ".part", path, true);
    }
}

/// <summary>The facts each source holds, kept in the data folder between runs. Nothing in it is public.</summary>
public sealed class State(string path)
{
    static readonly JsonSerializerOptions Opts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Converters = { new JsonStringEnumConverter() } };
    Dictionary<string, Dictionary<string, NewsFact>> _facts = new();

    public IEnumerable<NewsFact> All => _facts.Values.SelectMany(d => d.Values);
    public IReadOnlyList<NewsFact> Of(string source) => _facts.TryGetValue(source, out var d) ? d.Values.ToList() : [];

    public void Load(DateTime now)
    {
        try
        {
            if (!File.Exists(path)) return;
            var raw = JsonSerializer.Deserialize<Dictionary<string, NewsFact[]>>(File.ReadAllText(path), Opts) ?? new();
            _facts = raw.ToDictionary(s => s.Key, s => s.Value.Where(f => f is { Id: not null }).GroupBy(f => f.Id).ToDictionary(g => g.Key, g => g.Last()));
        }
        catch (JsonException) { _facts = new(); }
        Expire(now);
    }

    /// <summary>A snapshot replaces what the source held; anything else is merged by id (a newer fact of the same id wins).</summary>
    public void Apply(ISource s, IReadOnlyList<NewsFact> facts, DateTime now)
    {
        if (s.Snapshot || !_facts.ContainsKey(s.Name)) _facts[s.Name] = new();
        foreach (var f in facts) _facts[s.Name][f.Id] = f;
        Expire(now);
    }

    void Expire(DateTime now)
    {
        foreach (var d in _facts.Values) foreach (var id in d.Where(f => f.Value.Expires <= now).Select(f => f.Key).ToList()) d.Remove(id);
    }

    public void Save() => Files.WriteAtomic(path, JsonSerializer.SerializeToUtf8Bytes(_facts.ToDictionary(s => s.Key, s => s.Value.Values.ToArray()), Opts));
}

/// <summary>One pack per canton, <c>CH</c> for what concerns no canton, and the index naming them with their hashes.</summary>
public static partial class Packs
{
    [GeneratedRegex(@"^[A-Z]{2}\.json$")] private static partial Regex PackFile();

    static byte[] Serialize(string region, DateTime made, NewsEntry[] entries) =>
        System.Text.Encoding.UTF8.GetBytes(new NewsPack(NewsPack.Format, region, made, entries).ToJson());

    /// <summary>Writes what changed, the index last. Returns how many pack files were written or removed.</summary>
    public static int Write(string dir, IEnumerable<NewsEntry> entries, DateTime now)
    {
        Directory.CreateDirectory(dir);
        var byRegion = new SortedDictionary<string, List<NewsEntry>>(StringComparer.Ordinal);
        foreach (var e in entries)
        {
            var regions = e.Fact.Cantons.Where(NewsPack.IsRegion).Distinct().ToArray();
            foreach (var r in regions.Length > 0 ? regions : [NewsPack.Country])
            {
                if (!byRegion.TryGetValue(r, out var l)) byRegion[r] = l = [];
                l.Add(e);
            }
        }
        var hashes = new Dictionary<string, string>();
        int changed = 0;
        foreach (var (region, list) in byRegion)
        {
            string path = Path.Combine(dir, region + ".json");
            var sorted = list.OrderBy(e => e.Fact.Id, StringComparer.Ordinal).ToArray();
            byte[]? old = File.Exists(path) ? File.ReadAllBytes(path) : null;
            // the same content keeps its stamp, so a pack that did not change is not rewritten
            var same = old != null && NewsPack.Parse(old, region) is { } prev ? Serialize(region, prev.Made, sorted) : null;
            if (same != null && old!.AsSpan().SequenceEqual(same)) { hashes[region] = NewsIndex.Hash(old); continue; }
            var bytes = Serialize(region, now, sorted);
            if (bytes.Length > NewsPack.MaxBytes) continue;
            Files.WriteAtomic(path, bytes);
            hashes[region] = NewsIndex.Hash(bytes);
            changed++;
        }
        foreach (var f in Directory.GetFiles(dir).Where(f => PackFile().IsMatch(Path.GetFileName(f)) && !hashes.ContainsKey(Path.GetFileNameWithoutExtension(f)))) { File.Delete(f); changed++; }
        string indexPath = Path.Combine(dir, NewsIndex.FileName);
        var oldIndex = File.Exists(indexPath) ? NewsIndex.Parse(File.ReadAllBytes(indexPath)) : null;
        if (oldIndex is null || oldIndex.Packs.Count != hashes.Count || hashes.Any(h => !oldIndex.Packs.TryGetValue(h.Key, out var v) || v != h.Value))
            Files.WriteAtomic(indexPath, System.Text.Encoding.UTF8.GetBytes(new NewsIndex(NewsPack.Format, now, hashes).ToJson()));
        return changed;
    }
}
