using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using HttpClient = System.Net.Http.HttpClient;

namespace UnitSport.Npc.News;

/// <summary>
/// <c>--newscheck</c> (#2347): a hand-made pack set served from a loopback listener, synced into a scratch folder:
/// canton then country, the expired line hidden, only the changed pack fetched, the same book read back offline.
/// </summary>
public static class NewsCheck
{
    public static bool Requested => CmdArgs.Has("--newscheck");

    public static int Run()
    {
        string dir = Path.Combine(Path.GetTempPath(), "newscheck-" + Guid.NewGuid().ToString("N"));
        try
        {
            string? why = Task.Run(() => Check(dir)).GetAwaiter().GetResult();
            GD.Print(why == null ? "[newscheck] RESULT: ok" : $"[newscheck] RESULT: FAILED {why}");
            return why == null ? 0 : 1;
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    private static NewsEntry Entry(string id, DateTime expires) =>
        new(new NewsFact { Id = id, What = "it rained", Source = "MeteoSwiss", Expires = expires }, $"MeteoSwiss says it rained, {id}.", NewsWriter.By.Written);

    private static byte[] Json(NewsPack p) => Encoding.UTF8.GetBytes(p.ToJson());

    private static async Task<string?> Check(string dir)
    {
        var now = DateTime.UtcNow;
        var files = new Dictionary<string, byte[]>();
        var fetched = new List<string>();
        void Publish(NewsPack vs, NewsPack ch)
        {
            lock (files)
            {
                files["VS.json"] = Json(vs);
                files["CH.json"] = Json(ch);
                files["index.json"] = Encoding.UTF8.GetBytes(new NewsIndex(NewsPack.Format, now, new()
                    { ["VS"] = NewsIndex.Hash(files["VS.json"]), ["CH"] = NewsIndex.Hash(files["CH.json"]) }).ToJson());
            }
        }
        NewsPack Pack(string region, params NewsEntry[] e) => new(NewsPack.Format, region, now, e);
        var vsPack = Pack("VS", Entry("a", now.AddHours(1)), Entry("old", now.AddHours(-1)));
        Publish(vsPack, Pack("CH", Entry("b", now.AddHours(1))));

        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        var server = new HttpListener();
        server.Prefixes.Add($"http://127.0.0.1:{port}/news/");
        server.Start();
        _ = Task.Run(async () =>
        {
            while (server.IsListening)
            {
                HttpListenerContext c;
                try { c = await server.GetContextAsync().ConfigureAwait(false); }
                catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException) { return; }
                string name = c.Request.Url!.Segments[^1];
                byte[]? body;
                lock (files) { files.TryGetValue(name, out body); fetched.Add(name); }
                c.Response.StatusCode = body == null ? 404 : 200;
                if (body != null) await c.Response.OutputStream.WriteAsync(body).ConfigureAwait(false);
                c.Response.Close();
            }
        });

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        var baseUri = new Uri($"http://127.0.0.1:{port}/news/");
        string Ids(NewsBook b) => string.Join(",", b.For("VS", now).Select(e => e.Fact.Id));

        var book = await NewsPackStore.SyncAsync(http, baseUri, dir, CancellationToken.None);
        if (book == null || Ids(book) != "a,b") return $"first sync gave '{(book == null ? "null" : Ids(book))}', wanted 'a,b' (expired line hidden)";
        if (fetched.Count != 3) return $"first sync made {fetched.Count} requests, wanted 3";

        fetched.Clear();
        Publish(vsPack, Pack("CH", Entry("b", now.AddHours(1)), Entry("c", now.AddHours(2))));
        book = await NewsPackStore.SyncAsync(http, baseUri, dir, CancellationToken.None);
        if (book == null || Ids(book) != "a,b,c") return $"second sync gave '{(book == null ? "null" : Ids(book))}', wanted 'a,b,c'";
        if (!fetched.SequenceEqual(["index.json", "CH.json"])) return $"second sync fetched [{string.Join(",", fetched)}], wanted [index.json,CH.json]";

        server.Close();
        try { await NewsPackStore.SyncAsync(http, baseUri, dir, CancellationToken.None); return "a sync with the server gone did not fail"; }
        catch (HttpRequestException) { }
        var offline = NewsPackStore.Load(dir);
        if (Ids(offline) != "a,b,c" || offline.Count != book.Count) return $"offline book '{Ids(offline)}' ({offline.Count}), wanted 'a,b,c' ({book.Count})";
        return null;
    }
}
