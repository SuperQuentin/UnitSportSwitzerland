using System;
using System.Runtime;
using Godot;

namespace UnitSport.Core;

/// <summary>
/// <c>--memtrace</c> (#2334): the process's memory once a wall-clock second, from boot, so two runs can be laid side by
/// side. The line carries the working set and its peak, the managed heap now and at the last collection (fragmentation,
/// committed, the large-object heap), what was allocated in that second, the collections and the time paused, the
/// frames and the worst one, and Godot's own static memory. The first line says how the GC is set up (workstation or
/// server, concurrent, conserve-memory level, the memory it may use), as the runtime itself reports it.
/// </summary>
public partial class MemTrace : Node
{
    public static bool Requested => CmdArgs.Has("--memtrace");

    private const string Tag = "memtrace";
    private ulong _start, _next;
    private long _allocated;
    private readonly int[] _collections = new int[3];
    private TimeSpan _paused;
    private int _frames;
    private double _worst;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        _start = Time.GetTicksMsec();
        _next = _start + 1000;
        _allocated = GC.GetTotalAllocatedBytes();
        for (int g = 0; g < 3; g++) _collections[g] = GC.CollectionCount(g);
        _paused = GC.GetTotalPauseDuration();
        var info = GC.GetGCMemoryInfo();
        GD.Print(
            I($"[{Tag}] gc {(GCSettings.IsServerGC ? "server" : "workstation")}, latency {GCSettings.LatencyMode}, concurrent {AppContext.GetData("System.GC.Concurrent") ?? "default"}, ")
            + I($"conserve {AppContext.GetData("GCConserveMemory") ?? AppContext.GetData("System.GC.ConserveMemory") ?? "default"}, ")
            + I($"may use {info.TotalAvailableMemoryBytes >> 20} MB, high-load threshold {info.HighMemoryLoadThresholdBytes >> 20} MB, ")
            + I($"env {Env("DOTNET_gcServer")}/{Env("DOTNET_gcConcurrent")}/{Env("DOTNET_GCConserveMemory")}/{Env("DOTNET_GCHeapHardLimit")}/{Env("DOTNET_GCgen0size")}, ")
            + I($"runtime {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}, gc says {GcSays()}"));
    }

    /// <summary>
    /// The settings the GC itself runs with, whatever the host passed: Godot's editor build (every test and probe)
    /// starts .NET with its own GodotPlugins.runtimeconfig.json, not the game's, so the csproj's options reach only
    /// exported games (#2334).
    /// </summary>
    private static string GcSays()
    {
        var all = GC.GetConfigurationVariables();
        var parts = new System.Text.StringBuilder();
        foreach (var key in new[] { "ServerGC", "ConcurrentGC", "ConserveMemory", "RetainVM", "HeapHardLimit", "HeapCount" })
            if (all.TryGetValue(key, out var v)) parts.Append(key).Append('=').Append(v).Append(' ');
        return parts.ToString().TrimEnd();
    }

    private static string I(FormattableString f) => FormattableString.Invariant(f);

    private static string Env(string name) => System.Environment.GetEnvironmentVariable(name) ?? "-";

    public override void _Process(double delta)
    {
        _frames++;
        if (delta > _worst) _worst = delta;
        ulong now = Time.GetTicksMsec();
        if (now < _next) return;
        _next += 1000;
        if (_next <= now) _next = now + 1000;
        long allocated = GC.GetTotalAllocatedBytes();
        var paused = GC.GetTotalPauseDuration();
        int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
        var info = GC.GetGCMemoryInfo();
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        // the large-object heap's size after the last collection: generation index 3
        long loh = info.GenerationInfo.Length > 3 ? info.GenerationInfo[3].SizeAfterBytes : 0;
        GD.Print(
            I($"[{Tag}] t={(now - _start) / 1000.0:F0}s ws {self.WorkingSet64 >> 20} MB (peak {self.PeakWorkingSet64 >> 20}), ")
            + I($"heap {GC.GetTotalMemory(false) >> 20} MB (at last gc {info.HeapSizeBytes >> 20}, fragmented {info.FragmentedBytes >> 20}, committed {info.TotalCommittedBytes >> 20}, loh {loh >> 20}), ")
            + I($"alloc {(allocated - _allocated) >> 20} MB/s, gc {g0 - _collections[0]}/{g1 - _collections[1]}/{g2 - _collections[2]} (gen2 total {g2}, last {info.Generation} {(info.Compacted ? "compacting" : info.Concurrent ? "background" : "blocking")}), ")
            + I($"paused {(paused - _paused).TotalMilliseconds:F0} ms, frames {_frames} worst {_worst * 1000:F0} ms, godot {OS.GetStaticMemoryUsage() >> 20} MB, ")
            + I($"pc in use {info.MemoryLoadBytes >> 20} of {info.TotalAvailableMemoryBytes >> 20} MB (at last gc)"));
        _allocated = allocated;
        _collections[0] = g0; _collections[1] = g1; _collections[2] = g2;
        _paused = paused;
        _frames = 0;
        _worst = 0;
    }
}
