using System.Net;
using System.Security.Cryptography;
using UnitSport.Npc.Model;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The opt-in model download (#2377) against a small server of the test's own: full, resumed, no Range, wrong file, cancel, no space, redirects.</summary>
public class NpcModelDownloadTests : IDisposable
{
    private static readonly byte[] Data = RandomNumberGenerator.GetBytes(3_000_000);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "npcdl_" + Guid.NewGuid().ToString("N"));
    private readonly HttpListener _listener = new();
    private readonly List<string?> _ranges = [];
    private Func<HttpListenerContext, Task> _handler = _ => Task.CompletedTask;
    private readonly string _base;

    public NpcModelDownloadTests()
    {
        int port;
        using (var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0)) { probe.Start(); port = ((IPEndPoint)probe.LocalEndpoint).Port; }
        _base = $"http://127.0.0.1:{port}/";
        _listener.Prefixes.Add(_base);
        _listener.Start();
        _ = Task.Run(async () =>
        {
            while (_listener.IsListening)
            {
                HttpListenerContext c;
                try { c = await _listener.GetContextAsync(); } catch (Exception) { return; }
                _ranges.Add(c.Request.Headers["Range"]);
                _ = Task.Run(async () => { try { await _handler(c); } catch (Exception) { } finally { try { c.Response.Close(); } catch (Exception) { } } });
            }
        });
    }

    public void Dispose()
    {
        _listener.Close();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

    private NpcModelFile File(byte[]? data = null, string? sha = null, long? size = null) =>
        new("test.gguf", new Uri(_base + "m"), size ?? (data ?? Data).Length, sha ?? Sha(data ?? Data), 1, "test");

    private static async Task Serve(HttpListenerContext c, byte[] data, bool honourRange = true, int cut = -1)
    {
        long from = 0;
        string? range = c.Request.Headers["Range"];
        if (honourRange && range != null)
        {
            from = long.Parse(range.Replace("bytes=", "").TrimEnd('-'));
            c.Response.StatusCode = 206;
            c.Response.Headers["Content-Range"] = $"bytes {from}-{data.Length - 1}/{data.Length}";
        }
        int end = cut >= 0 ? cut : data.Length;
        c.Response.ContentLength64 = data.Length - from;
        await c.Response.OutputStream.WriteAsync(data.AsMemory((int)from, (int)(end - from)));
        if (cut >= 0) c.Response.Abort();
    }

    private static async Task Done(NpcModelDownload d, NpcDownloadState until)
    {
        for (int i = 0; i < 3000 && d.State is (NpcDownloadState.Downloading or NpcDownloadState.Checking); i++) await Task.Delay(10);
        Assert.Equal(until, d.State);
    }

    private NpcModelDownload Make(NpcModelFile f, Func<string, long>? free = null) => new(f, _dir, free, allowHttp: true);

    [Fact]
    public async Task AFullDownloadIsCheckedAndRenamed()
    {
        _handler = c => Serve(c, Data);
        var f = File();
        using var d = Make(f);
        Assert.Equal(NpcDownloadState.NotDownloaded, d.State);
        Assert.True(d.Start());
        await Done(d, NpcDownloadState.Ready);
        Assert.Equal(Data, await System.IO.File.ReadAllBytesAsync(f.PathIn(_dir)));
        Assert.False(System.IO.File.Exists(f.PartIn(_dir)));
        Assert.True(f.IsComplete(_dir));
        Assert.False(d.Start());   // nothing to do
    }

    [Fact]
    public async Task ABrokenDownloadResumesWithRange()
    {
        var f = File();
        _handler = c => Serve(c, Data, cut: 1_000_000);
        using var d = Make(f);
        d.Start();
        await Done(d, NpcDownloadState.Failed);
        long had = new FileInfo(f.PartIn(_dir)).Length;   // the abort may drop bytes still on their way
        Assert.InRange(had, 1, 1_000_000);
        _handler = c => Serve(c, Data);
        _ranges.Clear();
        d.Start();
        await Done(d, NpcDownloadState.Ready);
        Assert.Equal($"bytes={had}-", _ranges[0]);
        Assert.Equal(Data, await System.IO.File.ReadAllBytesAsync(f.PathIn(_dir)));
    }

    [Fact]
    public async Task AWholePartIsOnlyChecked()
    {
        var f = File();
        Directory.CreateDirectory(_dir);
        await System.IO.File.WriteAllBytesAsync(f.PartIn(_dir), Data);   // the game quit during the check
        using var d = Make(f);
        d.Start();
        await Done(d, NpcDownloadState.Ready);
        Assert.Empty(_ranges);   // nothing was asked of the server
        Assert.True(f.IsComplete(_dir));
    }

    [Fact]
    public async Task AServerThatIgnoresRangeStartsOver()
    {
        var f = File();
        Directory.CreateDirectory(_dir);
        await System.IO.File.WriteAllBytesAsync(f.PartIn(_dir), Data[..500_000]);
        _handler = c => Serve(c, Data, honourRange: false);
        using var d = Make(f);
        d.Start();
        await Done(d, NpcDownloadState.Ready);
        Assert.Equal(Data, await System.IO.File.ReadAllBytesAsync(f.PathIn(_dir)));
    }

    [Fact]
    public async Task AWrongChecksumDeletesTheFileAndSaysSo()
    {
        _handler = c => Serve(c, Data);
        var f = File(sha: new string('0', 64));
        using var d = Make(f);
        d.Start();
        await Done(d, NpcDownloadState.Failed);
        Assert.Contains("checksum", d.Error);
        Assert.False(System.IO.File.Exists(f.PathIn(_dir)));
        Assert.False(System.IO.File.Exists(f.PartIn(_dir)));
    }

    [Fact]
    public async Task AWrongSizeIsRefused()
    {
        _handler = c => Serve(c, Data);
        var f = File(size: Data.Length + 10);
        using var d = Make(f);
        d.Start();
        await Done(d, NpcDownloadState.Failed);
        Assert.Contains("wrong size", d.Error);
        Assert.False(System.IO.File.Exists(f.PartIn(_dir)));
    }

    [Fact]
    public async Task CancelRemovesThePart()
    {
        var gate = new TaskCompletionSource();
        _handler = async c =>
        {
            c.Response.ContentLength64 = Data.Length;
            await c.Response.OutputStream.WriteAsync(Data.AsMemory(0, 100_000));
            await c.Response.OutputStream.FlushAsync();
            await gate.Task.WaitAsync(TimeSpan.FromSeconds(20));
        };
        var f = File();
        using var d = Make(f);
        d.Start();
        for (int i = 0; i < 200 && d.Done == 0; i++) await Task.Delay(50);
        Assert.True(d.Done > 0);
        var finished = new TaskCompletionSource<NpcDownloadState>();
        d.Finished += s => finished.TrySetResult(s);
        d.Cancel();
        Assert.Equal(NpcDownloadState.NotDownloaded, await finished.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.False(System.IO.File.Exists(f.PartIn(_dir)));
        gate.SetResult();
    }

    [Fact]
    public async Task NoSpaceIsSaidBeforeAnythingIsAsked()
    {
        _handler = c => Serve(c, Data);
        using var d = Make(File(), _ => 1000);
        d.Start();
        await Done(d, NpcDownloadState.Failed);
        Assert.Contains("Not enough free disk space", d.Error);
        Assert.Empty(_ranges);
    }

    [Fact]
    public async Task AnHttpRedirectIsRefused()
    {
        _handler = c => { c.Response.StatusCode = 302; c.Response.Headers["Location"] = _base + "elsewhere"; return Task.CompletedTask; };
        using var d = Make(File());
        d.Start();
        await Done(d, NpcDownloadState.Failed);
        Assert.Contains("not https", d.Error);
        Assert.Single(_ranges);
    }

    [Fact]
    public async Task AnHttpAddressIsRefusedUnlessTheTestAllowsIt()
    {
        using var d = new NpcModelDownload(File(), _dir);
        d.Start();
        await Done(d, NpcDownloadState.Failed);
        Assert.Contains("not https", d.Error);
        Assert.Empty(_ranges);
    }

    [Fact]
    public void RedirectsGoOnlyToHttps()
    {
        var from = new Uri("https://huggingface.co/a/b");
        Assert.Equal("https://cdn.example/x?y=1", NpcModelFile.SafeRedirect(from, "https://cdn.example/x?y=1")!.ToString());
        Assert.Equal("https://huggingface.co/c", NpcModelFile.SafeRedirect(from, "/c")!.ToString());
        Assert.Null(NpcModelFile.SafeRedirect(from, "http://cdn.example/x"));
        Assert.Null(NpcModelFile.SafeRedirect(from, "ftp://cdn.example/x"));
        Assert.Null(NpcModelFile.SafeRedirect(from, null));
    }

    [Fact]
    public async Task TheSettingOverridesTheDownloadedFile()
    {
        var f = File();
        Assert.Equal("", f.Resolve("", _dir));
        _handler = c => Serve(c, Data);
        using var d = Make(f);
        d.Start();
        await Done(d, NpcDownloadState.Ready);
        Assert.Equal(f.PathIn(_dir), f.Resolve("  ", _dir));
        Assert.Equal("C:/mine.gguf", f.Resolve("C:/mine.gguf", _dir));
        Assert.True(d.Delete());
        Assert.Equal("", f.Resolve(null, _dir));
        Assert.Equal(NpcDownloadState.NotDownloaded, d.State);
    }

    [Fact]
    public void TheShippedRecordIsConsistent()
    {
        var f = NpcModelFile.Current;
        Assert.Equal(64, f.Sha256.Length);
        Assert.Equal(Uri.UriSchemeHttps, f.Url.Scheme);
        Assert.Equal("5.0 GB", f.SizeText);
        Assert.Equal("4.5 GB", f.MemoryText);
        // the shipped file needs its measured number, a file of the player's own its size and a headroom
        Assert.Equal(f.MemoryMiB, f.NeedMiB(f.Size));
        Assert.Equal(2000 + LocalNpcModel.HeadroomMiB, f.NeedMiB(2000L * 1024 * 1024));
    }

    // ---- Apple Silicon (docs/notes/npc/model-connection.md: untested on a Mac)

    private const string MetalLine = "Available devices:\n  MTL0: Apple M2 Pro (21845 MiB, 21844 MiB free)\n";
    private static readonly GpuAdapter Integrated = new("Apple M2 Pro", AdapterKind.Integrated);

    [Fact]
    public void AMetalDeviceLineParses()
    {
        var d = Assert.Single(LlamaDevices.Parse(MetalLine));
        Assert.Equal(("MTL0", "Apple M2 Pro", 21845L), (d.Name, d.Description, d.TotalMiB));
    }

    [Fact]
    public void AppleSiliconTakesTheMetalDeviceWhateverTheAdapterSaysAndHowLittleIsFree()
    {
        var listed = LlamaDevices.Parse("Available devices:\n  MTL0: Apple M2 (1000 MiB, 200 MiB free)\n");
        var (device, why) = LlamaDevices.Pick(listed, Integrated, 2754, new(true, true, 16L << 30));
        Assert.Equal("MTL0", device!.Value.Name);
        Assert.Equal("", why);
    }

    [Fact]
    public void AppleSiliconNeedsTheNamedMemoryAndIntelMacsHaveNoLocalModel()
    {
        var listed = LlamaDevices.Parse(MetalLine);
        Assert.Null(LlamaDevices.Pick(listed, Integrated, 2754, new(true, true, 8L << 30)).Device);
        Assert.Contains("16 GB", LlamaDevices.Pick(listed, Integrated, 2754, new(true, true, 8L << 30)).Why);
        Assert.Contains("Apple Silicon", LlamaDevices.Pick(listed, default, 2754, new(true, false, 64L << 30)).Why);
        Assert.Equal("no usable GPU", LlamaDevices.Pick([], default, 1, new(true, true, 16L << 30)).Why.Replace("local: ", ""));
    }

    [Fact]
    public void OtherSystemsKeepTheAdapterRule()
    {
        var listed = LlamaDevices.Parse(MetalLine);
        Assert.Null(LlamaDevices.Pick(listed, Integrated, 2754, new(false, true, 64L << 30)).Device);   // integrated adapter excluded off a Mac
    }
}
