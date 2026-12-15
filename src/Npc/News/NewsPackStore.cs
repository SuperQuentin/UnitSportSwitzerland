using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace UnitSport.Npc.News;

// Plain C# (linked into the unit tests): the HttpClient and the folder come in.

/// <summary>
/// The packs on disk and how they are refreshed (#2347). The folder holds <c>index.json</c> and one <c>XX.json</c> per
/// region; the saved index lists only packs whose file is there with that hash, so a sync asks again for the rest.
/// </summary>
public static class NewsPackStore
{
    /// <summary>The cached book. Never throws: a missing or broken file is a pack less.</summary>
    public static NewsBook Load(string dir)
    {
        var packs = new List<NewsPack>();
        try
        {
            if (ReadIndex(dir) is not { } index) return NewsBook.Empty;
            foreach (string region in index.Packs.Keys)
                if (ReadPack(dir, region) is { } p) packs.Add(p.Pack);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return new NewsBook(packs);
    }

    /// <summary>
    /// Brings the folder up to the service's index and returns the new book. Null when the service has no index yet (404).
    /// Throws when it could not be reached or its index is no index (the caller logs it); the folder is then as it was.
    /// A pack that fails (size, hash, parse, network) keeps the cached one.
    /// </summary>
    public static async Task<NewsBook?> SyncAsync(HttpClient http, Uri baseUri, string dir, CancellationToken ct)
    {
        using var first = await http.GetAsync(new Uri(baseUri, NewsIndex.FileName), HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (first.StatusCode == HttpStatusCode.NotFound) return null;
        first.EnsureSuccessStatusCode();
        var index = NewsIndex.Parse(await ReadLimitedAsync(first, ct).ConfigureAwait(false) ?? [])
            ?? throw new InvalidDataException("index.json is no news index of this format");

        Directory.CreateDirectory(dir);
        var have = new Dictionary<string, string>();
        var packs = new List<NewsPack>();
        foreach (var (region, hash) in index.Packs)
        {
            var cached = ReadPack(dir, region);
            if (cached is { } c && c.Hash.Equals(hash, StringComparison.OrdinalIgnoreCase)) { Keep(c); continue; }
            try
            {
                using var r = await http.GetAsync(new Uri(baseUri, region + ".json"), HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (r.IsSuccessStatusCode && await ReadLimitedAsync(r, ct).ConfigureAwait(false) is { } bytes
                    && NewsIndex.Hash(bytes).Equals(hash, StringComparison.OrdinalIgnoreCase)
                    && NewsPack.Parse(bytes, region) is { } pack)
                {
                    WriteAtomic(PackPath(dir, region), bytes);
                    have[region] = NewsIndex.Hash(bytes);
                    packs.Add(pack);
                    continue;
                }
            }
            catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException
                                      || e is OperationCanceledException && !ct.IsCancellationRequested) { }
            if (cached is { } old) Keep(old);   // the service is rewriting, or it failed: ask again next time
        }

        // the index goes last: a crash before it leaves files the old index still describes
        WriteAtomic(Path.Combine(dir, NewsIndex.FileName), Encoding.UTF8.GetBytes((index with { Packs = have }).ToJson()));
        foreach (string file in Directory.EnumerateFiles(dir, "*.json"))
            if (NewsPack.IsRegion(Path.GetFileNameWithoutExtension(file)) && !index.Packs.ContainsKey(Path.GetFileNameWithoutExtension(file)))
                File.Delete(file);
        return new NewsBook(packs);

        void Keep((NewsPack Pack, string Hash) p) { have[p.Pack.Region] = p.Hash; packs.Add(p.Pack); }
    }

    private static string PackPath(string dir, string region) => Path.Combine(dir, region + ".json");

    private static NewsIndex? ReadIndex(string dir)
    {
        string path = Path.Combine(dir, NewsIndex.FileName);
        return File.Exists(path) ? NewsIndex.Parse(File.ReadAllBytes(path)) : null;
    }

    /// <summary>The cached pack of a region with the hash of its bytes; null when missing, too big or not a pack.</summary>
    private static (NewsPack Pack, string Hash)? ReadPack(string dir, string region)
    {
        try
        {
            string path = PackPath(dir, region);
            if (!NewsPack.IsRegion(region) || !File.Exists(path) || new FileInfo(path).Length > NewsPack.MaxBytes) return null;
            byte[] bytes = File.ReadAllBytes(path);
            return NewsPack.Parse(bytes, region) is { } p ? (p, NewsIndex.Hash(bytes)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The body, or null when it is over <see cref="NewsPack.MaxBytes"/>: the limit holds while reading, whatever the server claims.</summary>
    private static async Task<byte[]?> ReadLimitedAsync(HttpResponseMessage r, CancellationToken ct)
    {
        if (r.Content.Headers.ContentLength > NewsPack.MaxBytes) return null;
        await using var s = await r.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buf = new byte[16 << 10];
        int n;
        while ((n = await s.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
        {
            if (ms.Length + n > NewsPack.MaxBytes) return null;
            ms.Write(buf, 0, n);
        }
        return ms.ToArray();
    }

    /// <summary>The file is the old bytes or the new ones, never half (the same as <c>SaveQueue.WriteAtomic</c>, on bytes so the hash holds).</summary>
    private static void WriteAtomic(string path, byte[] bytes)
    {
        string tmp = $"{path}.{Guid.NewGuid():N}.part";
        try
        {
            File.WriteAllBytes(tmp, bytes);
            File.Move(tmp, path, overwrite: true);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}
