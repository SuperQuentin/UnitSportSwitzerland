using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using HttpClient = System.Net.Http.HttpClient;

namespace UnitSport.Npc.Model;

// Plain C#, no Godot: linked into the unit tests (docs/notes/npc/model-connection.md).

/// <summary>
/// <c>local</c> (#2344): a <c>llama-server</c> of the player's own, started by the first request on a free port of this machine and
/// stopped by <see cref="Dispose"/>. The game ships none: the program and the model are paths in the settings, and without both there is
/// no local model (<see cref="Create"/>). While the model loads, requests run into their timeout and the written lines speak. A program
/// that does not start or stops is not started again this session.
/// </summary>
public sealed class LocalNpcModel : INpcModel
{
    /// <summary>Requests answered side by side, and the context each has: three NPCs and one being prepared.</summary>
    public const int Slots = 4, ContextPerSlot = 4096;

    private static readonly TimeSpan LoadLimit = TimeSpan.FromMinutes(3);

    private readonly string _program, _file;
    private readonly object _lock = new();
    private readonly CancellationTokenSource _stop = new();
    private Process? _process;
    private HttpNpcModel? _http;
    private Task<string>? _ready;
    private volatile bool _failed;

    private LocalNpcModel(string program, string file) => (_program, _file) = (program, file);

    /// <summary>The local model of two paths, or <see cref="NoNpcModel"/> saying which one is missing.</summary>
    public static INpcModel Create(string? program, string? file)
    {
        if (string.IsNullOrWhiteSpace(program) || !File.Exists(program)) return new NoNpcModel("local: no llama-server (npcLlamaServer)");
        if (string.IsNullOrWhiteSpace(file) || !File.Exists(file)) return new NoNpcModel("local: no model file (npcModelFile)");
        return new LocalNpcModel(Path.GetFullPath(program), Path.GetFullPath(file));
    }

    public bool Available => !_failed;

    public async Task<NpcReply> Ask(NpcRequest request, Action<string>? onText = null, CancellationToken cancel = default)
    {
        Task<string> ready;
        lock (_lock)
        {
            if (_stop.IsCancellationRequested) return new(NpcReplyState.Unavailable, "", "local: stopped");
            ready = _ready ??= Task.Run(Start);
        }
        string why;
        try { why = await ready.WaitAsync(request.Timeout, cancel).ConfigureAwait(false); }
        catch (TimeoutException) { return new(NpcReplyState.TimedOut, "", "local: the model is still loading"); }
        catch (OperationCanceledException) { return new(NpcReplyState.Cancelled, ""); }
        if (why.Length > 0) return new(NpcReplyState.Unavailable, "", why);
        var reply = await _http!.Ask(request, onText, cancel).ConfigureAwait(false);
        if (reply.State == NpcReplyState.Unavailable && Exited) _failed = true;
        return reply;
    }

    private bool Exited { get { lock (_lock) return _process is not { HasExited: false }; } }

    /// <summary>The program's arguments, as a list (never a shell string); it listens on this machine only.</summary>
    public static string[] Arguments(string file, int port) =>
    [
        "-m", file, "--host", "127.0.0.1", "--port", port.ToString(System.Globalization.CultureInfo.InvariantCulture), "-ngl", "99",
        "--ctx-size", (Slots * ContextPerSlot).ToString(System.Globalization.CultureInfo.InvariantCulture),
        "--parallel", Slots.ToString(System.Globalization.CultureInfo.InvariantCulture), "--jinja",
    ];

    /// <summary>Starts the program and waits for its <c>/health</c>, on a worker: "" once it answers, else why it never will.</summary>
    private async Task<string> Start()
    {
        int port;
        lock (_lock)
        {
            if (_stop.IsCancellationRequested) return "local: stopped";
            try
            {
                port = FreePort();
                var info = new ProcessStartInfo(_program) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                foreach (string a in Arguments(_file, port)) info.ArgumentList.Add(a);
                _process = Process.Start(info) ?? throw new InvalidOperationException("llama-server did not start");
                // read and dropped: a full pipe would stop it
                _process.OutputDataReceived += static (_, _) => { };
                _process.ErrorDataReceived += static (_, _) => { };
                _process.BeginOutputReadLine();
                _process.BeginErrorReadLine();
            }
            catch (Exception e)
            {
                _failed = true;
                return "local: " + e.Message;
            }
            _http = new HttpNpcModel(new Uri($"http://127.0.0.1:{port}/v1/"), "local");
        }
        return await WaitForIt(new Uri($"http://127.0.0.1:{port}/health")).ConfigureAwait(false);
    }

    private async Task<string> WaitForIt(Uri health)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        var waited = Stopwatch.StartNew();
        try
        {
            while (waited.Elapsed < LoadLimit && !Exited)
            {
                try
                {
                    using var res = await http.GetAsync(health, _stop.Token).ConfigureAwait(false);
                    if (res.IsSuccessStatusCode) return "";
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !_stop.IsCancellationRequested) { }
                await Task.Delay(250, _stop.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        _failed = true;
        if (_stop.IsCancellationRequested) return "local: stopped";
        string why = Exited ? "local: llama-server stopped while loading the model" : "local: the model did not load in time";
        Kill();
        return why;
    }

    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    private void Kill()
    {
        lock (_lock)
        {
            try { if (_process is { HasExited: false } p) p.Kill(entireProcessTree: true); }
            catch (Exception) { /* it is gone already */ }
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        Kill();
        _http?.Dispose();
    }
}
