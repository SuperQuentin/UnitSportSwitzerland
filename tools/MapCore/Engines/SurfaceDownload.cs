using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace UnitSport.Map.Engines;

/// <summary>
/// The swissSURFACE3D raster tiles of a region (#3565; © swisstopo, open data), and nothing else: https to <see cref="HostName"/> only, redirects not
/// followed, each file named by our own pattern, capped in size and checked against the catalogue's SHA-256. What the catalogue says is data.
/// </summary>
public sealed partial class SurfaceDownload : IDisposable
{
    public const string HostName = "data.geo.admin.ch";
    private const string Collection = "https://data.geo.admin.ch/api/stac/v1/collections/ch.swisstopo.swisssurface3d-raster/items";
    public const long MaxFile = 64L << 20;
    private const int MaxJson = 32 << 20, MaxPages = 200;

    [GeneratedRegex(@"^swisssurface3d-raster_(20[0-9]{2})_([0-9]{4})-([0-9]{4})_0\.5_2056_5728\.tif\z", RegexOptions.CultureInvariant)]
    private static partial Regex FilePattern();

    public sealed record Item(int E, int N, int Year, string File, Uri Url, string Sha256);

    private readonly HttpClient _http;

    public SurfaceDownload(HttpMessageHandler? handler = null)
    {
        _http = new HttpClient(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromMinutes(5) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("terrain-builder");
    }

    /// <summary>An address we may ask: https, the one host, its default port, no user in it.</summary>
    public static Uri Checked(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.Host == HostName && u.IsDefaultPort && u.UserInfo.Length == 0
            ? u : throw new RefusedException($"the catalogue names an address outside https://{HostName}: {SafePaths.Clean(url ?? "")}");

    /// <summary>A catalogue page's files inside the box (kilometre tiles, ends included): only names of our pattern, with a SHA-256.</summary>
    public static (List<Item> Items, string? Next) Read(string json, (int E0, int N0, int E1, int N1) km)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
        var items = new List<Item>();
        foreach (var f in doc.RootElement.GetProperty("features").EnumerateArray())
            foreach (var a in f.GetProperty("assets").EnumerateObject())
            {
                if (FilePattern().Match(a.Name) is not { Success: true } m) continue;
                int I(int g) => int.Parse(m.Groups[g].Value, CultureInfo.InvariantCulture);
                int e = I(2), n = I(3);
                if (e < km.E0 || e > km.E1 || n < km.N0 || n > km.N1) continue;
                var url = Checked(a.Value.GetProperty("href").GetString());
                string? sum = a.Value.TryGetProperty("file:checksum", out var c) || a.Value.TryGetProperty("checksum:multihash", out c) ? c.GetString()?.ToLowerInvariant() : null;
                // a multihash: 12 20, then the SHA-256
                if (sum is not { Length: 68 } || !sum.StartsWith("1220", StringComparison.Ordinal) || !sum.All(Uri.IsHexDigit)) throw new RefusedException($"{a.Name} has no SHA-256 in the catalogue");
                items.Add(new Item(e, n, I(1), a.Name, url, sum[4..]));
            }
        string? next = null;
        if (doc.RootElement.TryGetProperty("links", out var links))
            foreach (var l in links.EnumerateArray())
                if (l.TryGetProperty("rel", out var rel) && rel.GetString() == "next") next = Checked(l.GetProperty("href").GetString()).AbsoluteUri;
        return (items, next);
    }

    /// <summary>The newest flight of every tile of the box and its ring.</summary>
    public async Task<List<Item>> FindAsync((int E0, int N0, int E1, int N1) km, CancellationToken ct)
    {
        var (w, s, e, n) = SwissStacUtil.BboxLv95ToWgs84(km.E0 * 1000.0, km.N0 * 1000.0, (km.E1 + 1) * 1000.0, (km.N1 + 1) * 1000.0);
        string? url = Collection + "?limit=100&bbox=" + string.Join(',', new[] { w, s, e, n }.Select(v => v.ToString("F6", CultureInfo.InvariantCulture)));
        var best = new Dictionary<(int, int), Item>();
        for (int page = 0; url != null; page++)
        {
            if (page == MaxPages) throw new RefusedException("the catalogue does not end");
            var bytes = await GetAsync(Checked(url), MaxJson, ct);
            var (items, next) = Read(System.Text.Encoding.UTF8.GetString(bytes), km);
            foreach (var i in items)
                if (!best.TryGetValue((i.E, i.N), out var have) || i.Year > have.Year) best[(i.E, i.N)] = i;
            url = next;
        }
        return best.Values.OrderBy(i => i.File, StringComparer.Ordinal).ToList();
    }

    public async Task FetchAsync(string dir, IReadOnlyList<Item> items, Action<string> say, CancellationToken ct)
    {
        Directory.CreateDirectory(dir);
        int done = 0;
        await Parallel.ForEachAsync(items, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, async (i, ct2) =>
        {
            string to = SafePaths.Under(dir, i.File), part = SafePaths.Under(dir, i.File + ".part");
            var bytes = await GetAsync(i.Url, MaxFile, ct2);
            if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(i.Sha256, StringComparison.OrdinalIgnoreCase)) throw new RefusedException($"{i.File}: the download does not match its checksum");
            await File.WriteAllBytesAsync(part, bytes, ct2);
            File.Move(part, to, overwrite: true);
            say($"  {Interlocked.Increment(ref done)}/{items.Count} {i.File}");
        });
    }

    private async Task<byte[]> GetAsync(Uri url, long max, CancellationToken ct)
    {
        using var r = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        if (r.StatusCode != HttpStatusCode.OK) throw new RefusedException($"{url.AbsoluteUri} answered {(int)r.StatusCode}" + ((int)r.StatusCode is >= 300 and < 400 ? ": redirects are not followed" : ""));
        if (r.Content.Headers.ContentLength > max) throw new RefusedException($"{url.AbsoluteUri} is larger than {max >> 20} MB");
        await using var s = await r.Content.ReadAsStreamAsync(ct);
        using var to = new MemoryStream();
        var buffer = new byte[1 << 16];
        int n;
        while ((n = await s.ReadAsync(buffer, ct)) > 0)
        {
            if (to.Length + n > max) throw new RefusedException($"{url.AbsoluteUri} is larger than {max >> 20} MB");
            to.Write(buffer, 0, n);
        }
        return to.ToArray();
    }

    public void Dispose() => _http.Dispose();
}
