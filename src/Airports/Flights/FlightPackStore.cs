using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace UnitSport.Airports.Flights;

// Plain C# (linked into the unit tests): the HttpClient and the folder come in.

/// <summary>
/// The live packs of a flight service (<c>tools/FlightService</c>) and their cache on disk, on <c>NewsPackStore</c>'s pattern: only
/// a pack whose hash changed is fetched, and a pack that fails leaves the cached one.
/// </summary>
public static class FlightPackStore
{
    /// <summary>The cached packs. Never throws.</summary>
    public static List<FlightPack> Load(string dir)
    {
        var l = new List<FlightPack>();
        try
        {
            if (Directory.Exists(dir))
                foreach (string f in Directory.EnumerateFiles(dir, "*.json"))
                    if (Read(dir, Path.GetFileNameWithoutExtension(f)) is { } p) l.Add(p.Pack);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return l;
    }

    /// <summary>The packs that changed since the cache; null when there is no service (404). Throws when it could not be reached.</summary>
    public static async Task<List<FlightPack>?> SyncAsync(HttpClient http, Uri baseUri, string dir, CancellationToken ct)
    {
        using var first = await http.GetAsync(new Uri(baseUri, FlightIndex.FileName), HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (first.StatusCode == HttpStatusCode.NotFound) return null;
        first.EnsureSuccessStatusCode();
        var index = FlightIndex.Parse(await Limited(first, ct).ConfigureAwait(false) ?? []) ?? throw new InvalidDataException("index.json is no flight index of this format");
        Directory.CreateDirectory(dir);
        var changed = new List<FlightPack>();
        foreach (var (icao, hash) in index.Packs)
        {
            if (Read(dir, icao) is { } c && c.Hash.Equals(hash, StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                using var r = await http.GetAsync(new Uri(baseUri, icao + ".json"), HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (!r.IsSuccessStatusCode || await Limited(r, ct).ConfigureAwait(false) is not { } bytes
                    || !FlightIndex.Hash(bytes).Equals(hash, StringComparison.OrdinalIgnoreCase) || FlightPack.Parse(bytes, icao) is not { Source: FlightSource.Live } pack) continue;
                string path = Path.Combine(dir, icao + ".json"), part = $"{path}.{Guid.NewGuid():N}.part";
                File.WriteAllBytes(part, bytes);
                File.Move(part, path, overwrite: true);
                changed.Add(pack);
            }
            catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException || e is OperationCanceledException && !ct.IsCancellationRequested) { }
        }
        return changed;
    }

    private static (FlightPack Pack, string Hash)? Read(string dir, string icao)
    {
        try
        {
            string path = Path.Combine(dir, icao + ".json");
            if (!FlightPack.IsIcao(icao) || !File.Exists(path) || new FileInfo(path).Length > FlightPack.MaxBytes) return null;
            byte[] bytes = File.ReadAllBytes(path);
            return FlightPack.Parse(bytes, icao) is { Source: FlightSource.Live } p ? (p, FlightIndex.Hash(bytes)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static async Task<byte[]?> Limited(HttpResponseMessage r, CancellationToken ct)
    {
        if (r.Content.Headers.ContentLength > FlightPack.MaxBytes) return null;
        await using var s = await r.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buf = new byte[16 << 10];
        int n;
        while ((n = await s.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
        {
            if (ms.Length + n > FlightPack.MaxBytes) return null;
            ms.Write(buf, 0, n);
        }
        return ms.ToArray();
    }
}
