using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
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
/// stopped by <see cref="Dispose"/>, and on Windows by the system if the game dies first (<see cref="JobProcess"/>). The program and the
/// model are paths (the game ships the program in <c>bin/llama</c>), and without both there is no local model (<see cref="Create"/>).
/// The program runs on one GPU, chosen first (<see cref="LlamaDevices"/>); with none there is no local model. While the model loads,
/// requests run into their timeout and the written lines speak. A program that does not start or stops is not started again this session.
/// </summary>
public sealed class LocalNpcModel : INpcModel
{
    /// <summary>Requests answered side by side, and the context each has: three NPCs and one being prepared.</summary>
    public const int Slots = 4, ContextPerSlot = 4096;

    private static readonly TimeSpan LoadLimit = TimeSpan.FromMinutes(3), ListLimit = TimeSpan.FromSeconds(20);

    /// <summary>What the model needs of a device besides its file: the 4 contexts and the compute buffers. Measured 405 MiB with the 4 slots filled with 3000-token prompts (docs/notes/npc/model-connection.md), so about twice that.</summary>
    private const long HeadroomMiB = 768;

    private readonly string _program, _file;
    private readonly Action<string, bool>? _log;
    private readonly GpuAdapter _adapter;
    private readonly object _lock = new();
    private readonly CancellationTokenSource _stop = new();
    private Process? _process;
    private JobProcess? _guard;
    private HttpNpcModel? _http;
    private Task<string>? _ready;
    private volatile bool _failed;

    private LocalNpcModel(string program, string file, Action<string, bool>? log, GpuAdapter adapter) => (_program, _file, _log, _adapter) = (program, file, log, adapter);

    /// <summary>The local model of two paths, or <see cref="NoNpcModel"/> saying which one is missing. <paramref name="log"/> gets one line (and whether it is a warning) when it starts, is ready or cannot run.</summary>
    public static INpcModel Create(string? program, string? file, Action<string, bool>? log = null, GpuAdapter adapter = default)
    {
        string? why = string.IsNullOrWhiteSpace(program) || !File.Exists(program) ? "local: no llama-server (npcLlamaServer)"
            : string.IsNullOrWhiteSpace(file) || !File.Exists(file) ? "local: no model file (npcModelFile)" : null;
        if (why != null) log?.Invoke(why, true);
        return why != null ? new NoNpcModel(why) : new LocalNpcModel(Path.GetFullPath(program!), Path.GetFullPath(file!), log, adapter);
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

    private bool Exited
    {
        get
        {
            lock (_lock)
            {
                try { return _process is not { HasExited: false }; }
                catch (InvalidOperationException) { return true; }   // disposed with the game
            }
        }
    }

    /// <summary>The program's arguments, as a list (never a shell string); it listens on this machine only, and runs on <paramref name="device"/> alone.</summary>
    public static string[] Arguments(string file, int port, string device) =>
    [
        "-m", file, "--host", "127.0.0.1", "--device", device, "--split-mode", "none", "--port", port.ToString(System.Globalization.CultureInfo.InvariantCulture), "-ngl", "99",
        "--ctx-size", (Slots * ContextPerSlot).ToString(System.Globalization.CultureInfo.InvariantCulture),
        "--parallel", Slots.ToString(System.Globalization.CultureInfo.InvariantCulture), "--jinja",
    ];

    private ProcessStartInfo Info(IEnumerable<string> arguments)
    {
        var info = new ProcessStartInfo(_program)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(_program) ?? "",
        };
        foreach (string a in arguments) info.ArgumentList.Add(a);
        return info;
    }

    /// <summary>What <c>--list-devices</c> printed, from a program that is ended after <see cref="ListLimit"/>; throws if it cannot be run.</summary>
    private string ListDevices()
    {
        using var run = JobProcess.Start(Info(["--list-devices"]));
        var output = run.Process.StandardOutput.ReadToEndAsync();
        run.Process.ErrorDataReceived += static (_, _) => { };
        run.Process.BeginErrorReadLine();
        bool done = run.Process.WaitForExit(ListLimit);
        if (!done) { try { run.Process.Kill(entireProcessTree: true); } catch (Exception) { /* gone */ } }
        if (!output.Wait(TimeSpan.FromSeconds(2))) return "";
        return done ? output.Result : "";
    }

    /// <summary>The device to run on, or why there is none.</summary>
    private string? PickDevice(out string device)
    {
        device = "";
        try
        {
            long needMiB = new FileInfo(_file).Length / (1024 * 1024) + HeadroomMiB;
            var listed = LlamaDevices.Parse(ListDevices());
            var devices = LlamaDevices.Allowed(listed, _adapter);
            if (LlamaDevices.Choose(devices, needMiB) is not { } best)
                return listed.Count == 0 ? "local: no usable GPU"
                    : devices.Count == 0 ? $"local: no listed GPU is the game's {_adapter.Kind.ToString().ToLowerInvariant()} adapter {_adapter.Name}"
                    : $"local: no GPU has {needMiB} MiB free (best: {devices.Max(d => d.FreeMiB)} MiB)";
            device = best.Name;
            _log?.Invoke($"[npc] local: GPU {best.Name} ({best.Description}, {best.FreeMiB} MiB free of {best.TotalMiB})", false);
            return null;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            return "local: " + e.Message;
        }
    }

    /// <summary>Picks the GPU, starts the program and waits for its <c>/health</c>, on a worker: "" once it answers, else why it never will.</summary>
    private async Task<string> Start()
    {
        string device = "";
        string? why = _stop.IsCancellationRequested ? "local: stopped" : PickDevice(out device);
        int port = 0;
        var load = Stopwatch.StartNew();
        if (why == null)
        {
            lock (_lock)
            {
                if (_stop.IsCancellationRequested) return "local: stopped";
                try
                {
                    port = FreePort();
                    _guard = JobProcess.Start(Info(Arguments(_file, port, device)));
                    _process = _guard.Process;
                    // read and dropped: a full pipe would stop it
                    _process.OutputDataReceived += static (_, _) => { };
                    _process.ErrorDataReceived += static (_, _) => { };
                    _process.BeginOutputReadLine();
                    _process.BeginErrorReadLine();
                    _http = new HttpNpcModel(new Uri($"http://127.0.0.1:{port}/v1/"), "local");
                    _log?.Invoke($"[npc] local: llama-server pid {_process.Id} started on 127.0.0.1:{port}, loading {Path.GetFileName(_file)}", false);
                }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or IOException or SocketException)
                {
                    why = "local: " + e.Message;
                }
            }
        }
        if (why == null) why = await WaitForIt(new Uri($"http://127.0.0.1:{port}/health")).ConfigureAwait(false);
        if (why.Length == 0) _log?.Invoke($"[npc] local: ready, {load.Elapsed.TotalSeconds:F1} s to load", false);
        else
        {
            _failed = true;
            if (!_stop.IsCancellationRequested) _log?.Invoke($"[npc] {why}", true);
        }
        return why;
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
        _guard?.Dispose();
    }
}
