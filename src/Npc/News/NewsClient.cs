using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Net.Accounts;
using HttpClient = System.Net.Http.HttpClient;

namespace UnitSport.Npc.News;

/// <summary>
/// The day's news for NPCs (#2347): the packs cached under <c>user://news</c> are read at start, then refreshed from
/// <c>&lt;site&gt;/news/</c> every 30 minutes on a background task. <c>--news-url</c> names another service. A headless
/// run and a test world fetch nothing unless it is given, so no check touches the network.
/// </summary>
public static class NewsClient
{
    private static readonly TimeSpan Every = TimeSpan.FromMinutes(30);
    private static readonly CancellationTokenSource Stop = new();
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Brotli,
        ConnectTimeout = TimeSpan.FromSeconds(5),
        MaxAutomaticRedirections = 3,
        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
    })
    { Timeout = TimeSpan.FromSeconds(30) };

    private static volatile NewsBook _book = NewsBook.Empty;
    private static int _started;

    /// <summary>What there is to say; replaced whole by a sync, never changed.</summary>
    public static NewsBook Book => _book;

    /// <summary>Once per process; later calls do nothing.</summary>
    public static void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) != 0) return;
        string? given = CmdArgs.Value("--news-url");
        bool quiet = given == null && (DisplayServer.GetName() == "headless" || MouseCapture.TestWindow || CmdArgs.Has("--world") || WorldChoice.Active != null);
        string url = given ?? (AccountRules.SiteOf(Account.Official.Url) is { Length: > 0 } site ? site + "/news/" : "");
        if (quiet || url.Length == 0) return;
        if (!url.EndsWith('/')) url += "/";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var baseUri) || baseUri.Scheme is not ("http" or "https"))
        {
            GD.PushWarning($"[news] '{url}' is not an http(s) URL");
            return;
        }
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("GameClient/1.0");
        string dir = ProjectSettings.GlobalizePath("user://news");
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Stop.Cancel();
        _ = Task.Run(() => Loop(baseUri, dir, Stop.Token));
    }

    private static async Task Loop(Uri baseUri, string dir, CancellationToken ct)
    {
        _book = NewsPackStore.Load(dir);
        GD.Print($"[news] cache: {_book.Count} lines");
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (await NewsPackStore.SyncAsync(Http, baseUri, dir, ct).ConfigureAwait(false) is { } book)
                {
                    _book = book;
                    GD.Print($"[news] synced from {baseUri}: {book.Count} lines");
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception e)
            {
                // any failure: Android's TLS and HTTP stacks throw their own (#1032), and the loop has to outlive them
                GD.Print($"[news] sync failed, keeping the cache: {e.Message}");
            }
            try { await Task.Delay(Every, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    }
}
