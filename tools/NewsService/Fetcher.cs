using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using UnitSport.Npc.News;

namespace UnitSport.NewsService;

/// <summary>A fetch that failed; <see cref="RetryAfter"/> is what a 429 or 503 asked for.</summary>
public sealed class FetchException(string message, int status, TimeSpan? retryAfter = null) : Exception(message)
{
    public int Status { get; } = status;
    public TimeSpan? RetryAfter { get; } = retryAfter;
}

/// <summary>
/// The one HTTP client of the service: https only, 60 s, a body of at most 20 MB, conditional requests (the ETag and the body
/// are kept in the data folder, so a restart still gets its 304), and a host that said "slow down" is left alone until it says so.
/// </summary>
public sealed class Fetcher : IFetch, IDisposable
{
    public const int MaxBody = 20 << 20;
    readonly HttpClient _http;
    readonly string? _cache;
    readonly Action<string>? _log;
    readonly ConcurrentDictionary<string, DateTime> _blocked = new();

    /// <param name="handler">What answers instead of the network, in a test.</param>
    public Fetcher(string? cacheDir = null, Action<string>? log = null, HttpMessageHandler? handler = null)
    {
        _log = log;
        _http = new HttpClient(handler ?? new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All, AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
        { Timeout = TimeSpan.FromSeconds(60) };
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("NewsService", "1.0"));
        _cache = cacheDir;
        if (_cache is null) return;
        Directory.CreateDirectory(_cache);
        Sweep(_cache);
    }

    // the forecast's files have a new name every hour: without this the folder would grow for as long as the service runs
    static void Sweep(string dir)
    {
        foreach (var f in new DirectoryInfo(dir).EnumerateFiles().Where(f => f.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-2)))
            try { f.Delete(); } catch (IOException) { }
    }

    public void Dispose() => _http.Dispose();

    public async Task<byte[]> Get(string url, string? bearer = null, CancellationToken ct = default)
    {
        var uri = new Uri(url);
        string home = uri.Host;
        for (int hop = 0; hop < 4; hop++)
        {
            if (uri.Scheme != Uri.UriSchemeHttps) throw new FetchException("not https: " + uri.Host, 0);
            if (_blocked.TryGetValue(uri.Host, out var until) && until > DateTime.UtcNow)
                throw new FetchException($"{uri.Host} asked us to wait", 429, until - DateTime.UtcNow);
            string file = _cache is null ? "" : Path.Combine(_cache, NewsHash(uri.AbsoluteUri));
            string? etag = null, modified = null;
            if (_cache is not null && File.Exists(file + ".meta") && File.Exists(file + ".bin"))
            {
                var meta = File.ReadAllLines(file + ".meta");
                if (meta.Length >= 2) { etag = meta[0].Length > 0 ? meta[0] : null; modified = meta[1].Length > 0 ? meta[1] : null; }
            }
            using var req = new HttpRequestMessage(HttpMethod.Get, uri);
            if (bearer != null && uri.Host == home) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            if (etag != null) req.Headers.TryAddWithoutValidation("If-None-Match", etag);
            if (modified != null) req.Headers.TryAddWithoutValidation("If-Modified-Since", modified);
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            int code = (int)resp.StatusCode;
            if (code is 301 or 302 or 303 or 307 or 308 && resp.Headers.Location is { } loc) { uri = new Uri(uri, loc); continue; }
            if (resp.StatusCode == HttpStatusCode.NotModified && file.Length > 0) { File.SetLastWriteTimeUtc(file + ".bin", DateTime.UtcNow); _log?.Invoke($"fetch {uri.Host}{uri.AbsolutePath} 304 not modified"); return await File.ReadAllBytesAsync(file + ".bin", ct).ConfigureAwait(false); }
            if (code is 429 or 503)
            {
                var wait = RetryAfter(resp);
                _blocked[uri.Host] = DateTime.UtcNow + wait;
                throw new FetchException($"HTTP {code} from {uri.Host}", code, wait);
            }
            if (!resp.IsSuccessStatusCode) throw new FetchException($"HTTP {code} from {uri.Host}", code);
            if (resp.Content.Headers.ContentLength > MaxBody) throw new FetchException("body over 20 MB: " + uri.Host, code);
            var body = await ReadCapped(resp, ct).ConfigureAwait(false);
            string? newTag = resp.Headers.ETag?.ToString(), newMod = resp.Content.Headers.LastModified?.ToString("R", Fmt.Inv);
            if (file.Length > 0 && (newTag != null || newMod != null))
            {
                await File.WriteAllBytesAsync(file + ".bin.part", body, ct).ConfigureAwait(false);
                File.Move(file + ".bin.part", file + ".bin", true);
                File.WriteAllLines(file + ".meta", [newTag ?? "", newMod ?? ""]);
                Sweep(_cache!);
            }
            _log?.Invoke($"fetch {uri.Host}{uri.AbsolutePath} {code.ToString(Fmt.Inv)} {(body.Length / 1024).ToString(Fmt.Inv)} KB");
            return body;
        }
        throw new FetchException("too many redirects", 0);
    }

    static string NewsHash(string url) => Fmt.Hash(url);

    // 120 s when the host gave none: a fetch that is refused has to wait, and a number that is silly is not obeyed
    static TimeSpan RetryAfter(HttpResponseMessage r)
    {
        var d = r.Headers.RetryAfter?.Delta ?? (r.Headers.RetryAfter?.Date is { } at ? at - DateTimeOffset.UtcNow : TimeSpan.FromSeconds(120));
        return d < TimeSpan.FromSeconds(5) ? TimeSpan.FromSeconds(5) : d > TimeSpan.FromHours(6) ? TimeSpan.FromHours(6) : d;
    }

    static async Task<byte[]> ReadCapped(HttpResponseMessage resp, CancellationToken ct)
    {
        await using var s = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buf = new byte[81920];
        int n;
        while ((n = await s.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
        {
            if (ms.Length + n > MaxBody) throw new FetchException("body over 20 MB", (int)resp.StatusCode);
            ms.Write(buf, 0, n);
        }
        return ms.ToArray();
    }
}
