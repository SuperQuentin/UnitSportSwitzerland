using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using UnitSport.Npc.Model;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The model connection (#2344) against a small server of the test's own: streaming, the request's shape, and every way it fails.</summary>
public class NpcModelTests
{
    private static readonly NpcRequest Hello = new("You are Ruth.", [NpcMessage.User("Hello")]) { Timeout = TimeSpan.FromSeconds(10) };

    /// <summary>Answers each connection with what <paramref name="answer"/> writes, and keeps the last request's body.</summary>
    private sealed class Server : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        public string Body = "", Path = "";
        public Uri Url { get; }

        public Server(Func<StreamWriter, Task> answer)
        {
            _listener.Start();
            Url = new Uri($"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/v1/");
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    using var client = await _listener.AcceptTcpClientAsync();
                    try
                    {
                        var stream = client.GetStream();
                        await ReadRequest(stream);
                        await using var w = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\r\n" };
                        await answer(w);
                    }
                    catch (IOException) { /* the client left */ }
                }
            });
        }

        private async Task ReadRequest(Stream s)
        {
            var bytes = new List<byte>();
            var one = new byte[1];
            while (!(bytes.Count >= 4 && bytes[^4] == '\r' && bytes[^3] == '\n' && bytes[^2] == '\r' && bytes[^1] == '\n'))
            {
                if (await s.ReadAsync(one) == 0) return;
                bytes.Add(one[0]);
            }
            string head = Encoding.ASCII.GetString(bytes.ToArray());
            Path = head.Split(' ')[1];
            int length = int.Parse(head.Split("\r\n").First(l => l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)).Split(':')[1]);
            var body = new byte[length];
            await s.ReadExactlyAsync(body);
            Body = Encoding.UTF8.GetString(body);
        }

        public void Dispose() => _listener.Stop();
    }

    private static Task Head(StreamWriter w, string status = "200 OK") => w.WriteAsync($"HTTP/1.1 {status}\r\nContent-Type: text/event-stream\r\nConnection: close\r\n\r\n");

    private static Task Piece(StreamWriter w, string? text, string? finish = null) =>
        w.WriteAsync("data: " + JsonSerializer.Serialize(new { choices = new[] { new { delta = new { content = text }, finish_reason = finish } } }) + "\n\n");

    private static Server Says(params string[] pieces) => new(async w =>
    {
        await Head(w);
        foreach (string p in pieces) await Piece(w, p);
        await Piece(w, null, "stop");
        await w.WriteAsync("data: [DONE]\n\n");
    });

    private static HttpNpcModel Model(Server s) => new(s.Url, "gemma-4-e4b-it");

    [Fact]
    public async Task AReplyStreamsAndIsPutTogether()
    {
        using var server = Says("Grüezi", ", nice", " day.");
        using var model = Model(server);
        var pieces = new List<string>();
        var reply = await model.Ask(Hello, pieces.Add);
        Assert.Equal((NpcReplyState.Ok, "Grüezi, nice day."), (reply.State, reply.Text));
        Assert.Equal(["Grüezi", ", nice", " day."], pieces);
        Assert.Equal("/v1/chat/completions", server.Path);
    }

    [Fact]
    public async Task TheRequestHasThinkingOffTheCacheAndTheSchema()
    {
        using var server = Says("{\"line\":\"Hi\"}");
        using var model = Model(server);
        var reply = await model.Ask(Hello with { Schema = """{"type":"object","required":["line"]}""" });
        Assert.True(reply.Ok, reply.Error);
        using var doc = JsonDocument.Parse(server.Body);
        var root = doc.RootElement;
        Assert.True(root.GetProperty("stream").GetBoolean());
        Assert.True(root.GetProperty("cache_prompt").GetBoolean());
        Assert.False(root.GetProperty("chat_template_kwargs").GetProperty("enable_thinking").GetBoolean());
        Assert.Equal(0, root.GetProperty("thinking_budget_tokens").GetInt32());
        Assert.False(root.TryGetProperty("top_p", out _));
        Assert.Equal(0.1, root.GetProperty("temperature").GetDouble());
        Assert.Equal(1.5, root.GetProperty("presence_penalty").GetDouble());
        Assert.Equal("json_schema", root.GetProperty("response_format").GetProperty("type").GetString());
        Assert.Equal("object", root.GetProperty("response_format").GetProperty("json_schema").GetProperty("schema").GetProperty("type").GetString());
        Assert.Equal("You are Ruth.", root.GetProperty("messages")[0].GetProperty("content").GetString());
        Assert.Equal("user", root.GetProperty("messages")[1].GetProperty("role").GetString());
    }

    [Fact]
    public async Task WithASchemaAReplyThatIsNoJsonIsBad()
    {
        using var server = Says("Sure! Here you go");
        using var model = Model(server);
        Assert.Equal(NpcReplyState.BadReply, (await model.Ask(Hello with { Schema = "{}" })).State);
        Assert.Equal(NpcReplyState.Ok, (await model.Ask(Hello)).State);
    }

    [Fact]
    public async Task ControlWordsInsideValidJsonAreBad()
    {
        using var server = Says("{\"line\":\"It's a mess!] }</tool_call></thi", "nk> Oh, hey!\"}");
        using var model = Model(server);
        Assert.Equal(NpcReplyState.BadReply, (await model.Ask(Hello with { Schema = "{}" })).State);
    }

    [Fact]
    public async Task AConnectionTheServerClosedIsRetriedOnceBeforeAnyByte()
    {
        int seen = 0;
        using var server = new Server(async w =>
        {
            // the first connection is dropped after its request was read, as a stale keep-alive one is; the next one is answered
            if (Interlocked.Increment(ref seen) == 1) throw new IOException("closed");
            await Head(w);
            await Piece(w, "Hi");
            await Piece(w, null, "stop");
            await w.WriteAsync("data: [DONE]\n\n");
        });
        using var model = Model(server);
        var reply = await model.Ask(Hello);
        Assert.Equal((NpcReplyState.Ok, "Hi"), (reply.State, reply.Text));
        Assert.Equal(2, seen);
    }

    [Fact]
    public async Task AConnectionThatIsAlwaysClosedIsTriedTwiceAndIsUnavailable()
    {
        int seen = 0;
        using var server = new Server(_ => { Interlocked.Increment(ref seen); throw new IOException("closed"); });
        using var model = Model(server);
        Assert.Equal(NpcReplyState.Unavailable, (await model.Ask(Hello)).State);
        Assert.Equal(2, seen);
    }

    [Fact]
    public async Task ASlowReplyTimesOut()
    {
        using var server = new Server(async w => { await Head(w); await Piece(w, "Gr"); await Task.Delay(TimeSpan.FromSeconds(30)); });
        using var model = Model(server);
        Assert.Equal(NpcReplyState.TimedOut, (await model.Ask(Hello with { Timeout = TimeSpan.FromSeconds(0.5) })).State);
    }

    [Fact]
    public async Task APlayerWalkingAwayCancels()
    {
        using var server = new Server(async w => { await Head(w); await Piece(w, "Gr"); await Task.Delay(TimeSpan.FromSeconds(30)); });
        using var model = Model(server);
        using var leave = new CancellationTokenSource();
        // at the first word: a cancel in the middle of the stream
        Assert.Equal(NpcReplyState.Cancelled, (await model.Ask(Hello, _ => leave.Cancel(), leave.Token)).State);
    }

    [Fact]
    public async Task HalfAReplyIsBad()
    {
        using var broken = new Server(async w => { await Head(w); await Piece(w, "Grüe"); });
        using var cut = new Server(async w => { await Head(w); await Piece(w, "Grüe"); await Piece(w, null, "length"); await w.WriteAsync("data: [DONE]\n\n"); });
        using var page = new Server(async w => { await Head(w); await w.WriteAsync("data: <html>\n\n"); });
        using var error = new Server(async w => await Head(w, "500 Internal Server Error"));
        foreach (var server in new[] { broken, cut, page, error })
        {
            using var model = Model(server);
            var reply = await model.Ask(Hello);
            Assert.Equal(NpcReplyState.BadReply, reply.State);
            Assert.NotEqual("", reply.Error);
        }
    }

    [Fact]
    public async Task NobodyThereIsUnavailable()
    {
        var gone = Says("x");
        var url = gone.Url;
        gone.Dispose();
        using var model = new HttpNpcModel(url, "x");
        // refused at once, or (a firewall that drops it) the connect timeout
        Assert.Contains((await model.Ask(Hello)).State, new[] { NpcReplyState.Unavailable, NpcReplyState.TimedOut });
        Assert.Equal(NpcReplyState.Unavailable, (await new NoNpcModel("off").Ask(Hello)).State);
    }

    [Theory]
    [InlineData(null, NpcModelMode.Server, null)]
    [InlineData(" Server ", NpcModelMode.Server, null)]
    [InlineData("off", NpcModelMode.Off, null)]
    [InlineData("LOCAL", NpcModelMode.Local, null)]
    [InlineData("http://tester:8080", NpcModelMode.Url, "http://tester:8080/v1/")]
    [InlineData("https://tester/v1/", NpcModelMode.Url, "https://tester/v1/")]
    [InlineData("http://tester:11434/api/v1?x=1", NpcModelMode.Url, "http://tester:11434/api/v1/")]
    public void TheSettingIsRead(string? text, NpcModelMode mode, string? url)
    {
        Assert.True(NpcModelChoice.TryParse(text, out var choice));
        Assert.Equal((mode, url), (choice.Mode, choice.Url?.ToString()));
    }

    [Theory]
    [InlineData("tester:8080")]
    [InlineData("file:///etc/passwd")]
    [InlineData("gpu")]
    public void ASettingThatIsNoneOfThemIsTheServers(string text)
    {
        Assert.False(NpcModelChoice.TryParse(text, out var choice));
        Assert.Equal(NpcModelMode.Server, choice.Mode);
    }

    // ---- local ---------------------------------------------------------------------------------------

    [Fact]
    public void WithoutAProgramAndAModelThereIsNoLocalOne()
    {
        string here = typeof(NpcModelTests).Assembly.Location;
        Assert.False(LocalNpcModel.Create("", here).Available);
        Assert.False(LocalNpcModel.Create(here, null).Available);
        Assert.False(LocalNpcModel.Create(here + ".missing", here).Available);
        string[] args = LocalNpcModel.Arguments("C:/my models/a.gguf", 5000, "Vulkan1");
        Assert.Equal("127.0.0.1", args[Array.IndexOf(args, "--host") + 1]);
        Assert.Contains("C:/my models/a.gguf", args);
        Assert.Equal("Vulkan1", args[Array.IndexOf(args, "--device") + 1]);
        Assert.Equal("none", args[Array.IndexOf(args, "--split-mode") + 1]);
        Assert.Equal("512", args[Array.IndexOf(args, "--cache-ram") + 1]);
    }

    [Fact]
    public void TheServerListensOnThisMachineOnly()
    {
        string[] args = LocalNpcModel.Arguments("a.gguf", 5000, "Vulkan0");
        Assert.Single(args, "--host");
        Assert.Equal("127.0.0.1", args[Array.IndexOf(args, "--host") + 1]);
        Assert.DoesNotContain("0.0.0.0", args);
        Assert.DoesNotContain("::", args);
    }

    private const string TwoGpus = """
        ggml_vulkan: Found 2 Vulkan devices:
        Available devices:
          Vulkan0: NVIDIA GeForce RTX 2080 Ti (11264 MiB, 10140 MiB free)
          Vulkan1: Intel(R) UHD Graphics (630) (16000 MiB, 15000 MiB free)
        """;

    [Fact]
    public void TheDevicesAreReadFromWhatTheProgramPrints()
    {
        var devices = LlamaDevices.Parse(TwoGpus.Replace("\n", "\r\n"));
        Assert.Equal([new("Vulkan0", "NVIDIA GeForce RTX 2080 Ti", 11264, 10140), new("Vulkan1", "Intel(R) UHD Graphics (630)", 16000, 15000)], devices);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("Available devices:\n  (none)\n")]
    [InlineData("load_backend: failed to load vulkan-1.dll\nerror: invalid argument: --list-devices\n")]
    [InlineData("Available devices:\n  CPU: 13th Gen Intel(R) Core(TM) i7 (32000 MiB, 20000 MiB free)\n")]
    public void NoDevicesInWhatIsNotAList(string? output) => Assert.Empty(LlamaDevices.Parse(output));

    [Fact]
    public void TheDeviceIsTheOneWithMostFreeMemoryThatHasRoom()
    {
        var devices = LlamaDevices.Parse(TwoGpus);
        Assert.Equal("Vulkan1", LlamaDevices.Choose(devices, 3000)!.Value.Name);
        Assert.Equal("Vulkan0", LlamaDevices.Choose(devices.Take(1), 3000)!.Value.Name);
        Assert.Equal("Vulkan1", LlamaDevices.Choose(devices, 12000)!.Value.Name);
        Assert.Null(LlamaDevices.Choose(devices, 16000));
        Assert.Null(LlamaDevices.Choose([], 1));
    }

    private static readonly List<LlamaDevice> Mixed =
    [
        new("Vulkan0", "NVIDIA GeForce RTX 2080 Ti", 11000, 10000), new("Vulkan1", "NVIDIA GeForce RTX 2080 Ti", 11000, 10400),
        new("Vulkan2", "Intel(R) UHD Graphics 630", 32000, 30000),
    ];

    [Fact]
    public void TheGameAdapterDecidesWhichDevicesCount()
    {
        string[] Names(GpuAdapter a) => LlamaDevices.Allowed(Mixed, a).Select(d => d.Name).ToArray();
        Assert.Equal(["Vulkan0", "Vulkan1", "Vulkan2"], Names(new("", AdapterKind.Discrete)));   // headless
        Assert.Equal(["Vulkan0", "Vulkan1", "Vulkan2"], Names(new("NVIDIA GeForce RTX 2080 Ti", AdapterKind.Unknown)));
        Assert.Equal(["Vulkan0", "Vulkan1"], Names(new("NVIDIA GeForce RTX 2080 Ti", AdapterKind.Discrete)));
        Assert.Equal(["Vulkan0", "Vulkan1"], Names(new("nvidia geforce rtx 2080 ti/PCIe/SSE2", AdapterKind.Discrete)));
        Assert.Equal(["Vulkan2"], Names(new("Intel(R) UHD Graphics 630", AdapterKind.Discrete)));
        Assert.Equal(["Vulkan0", "Vulkan1"], Names(new("Intel(R) UHD Graphics 630", AdapterKind.Integrated)));
        Assert.Empty(Names(new("AMD Radeon RX 7600", AdapterKind.Discrete)));
        // a small discrete card with no room is never replaced by the integrated one's shared memory
        var small = new List<LlamaDevice> { new("Vulkan0", "GeForce GTX 1050", 2000, 1900), new("Vulkan1", "Intel(R) UHD Graphics 630", 32000, 30000) };
        Assert.Null(LlamaDevices.Choose(LlamaDevices.Allowed(small, new("GeForce GTX 1050", AdapterKind.Discrete)), 3000));
        Assert.Equal("Vulkan1", LlamaDevices.Choose(small, 3000)!.Value.Name);
    }

    [Fact]
    public async Task WithoutAGpuThereIsNoLocalModelAndTheLogSaysWhy()
    {
        // a real program that lists no device (where.exe, /bin/true print nothing of the kind)
        string program = OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "where.exe") : "/bin/true";
        var lines = new List<string>();
        using var model = LocalNpcModel.Create(program, typeof(NpcModelTests).Assembly.Location, (l, warning) => lines.Add((warning ? "W " : "") + l));
        var reply = await model.Ask(Hello with { Timeout = TimeSpan.FromMinutes(1) });
        Assert.Equal((NpcReplyState.Unavailable, "local: no usable GPU"), (reply.State, reply.Error));
        Assert.False(model.Available);
        Assert.Contains("W [npc] local: no usable GPU", lines);
    }

    [Fact]
    public void ALogLineSaysWhichPathIsMissing()
    {
        var lines = new List<string>();
        Assert.False(LocalNpcModel.Create("", null, (l, _) => lines.Add(l)).Available);
        Assert.Equal(["local: no llama-server (npcLlamaServer)"], lines);
    }

    [Fact]
    public async Task WindowsEndsAProgramWhenItsJobIsClosed()
    {
        if (!OperatingSystem.IsWindows()) return;
        var info = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "ping.exe"), ["-n", "100", "127.0.0.1"])
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        var job = JobProcess.Start(info);
        var child = System.Diagnostics.Process.GetProcessById(job.Process.Id);
        Assert.False(child.HasExited);
        job.Dispose();   // what the system does for us when the game dies: the handle goes
        Assert.True(await Task.Run(() => child.WaitForExit(10_000)), "the program outlived its job");
        child.Dispose();
    }

    [Fact]
    public async Task AProgramThatStopsIsUnavailableForGood()
    {
        // a real program that ends at once, whatever it is told
        string program = OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "where.exe") : "/bin/false";
        using var model = LocalNpcModel.Create(program, typeof(NpcModelTests).Assembly.Location);
        Assert.True(model.Available);
        // (it lists no GPU, so it is never started: the same unavailable for good)
        // the request starts the program and comes back the moment it has ended: the minute is only for a machine that is busy
        Assert.Equal(NpcReplyState.Unavailable, (await model.Ask(Hello with { Timeout = TimeSpan.FromMinutes(1) })).State);
        Assert.False(model.Available);
    }
}
