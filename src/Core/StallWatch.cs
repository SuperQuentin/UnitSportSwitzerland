using System;
using System.Globalization;
using System.Runtime.InteropServices;
using Godot;

namespace UnitSport.Core;

/// <summary>
/// One log line per main-thread stall over <see cref="ThresholdMs"/> (#2137): the gap between two frames, split by
/// where the engine was, so a phone's freeze while joining shows in its log with its length and its phase instead of
/// as a silence. One frame of Godot's main loop runs, in order: the physics steps (the <c>physics_frame</c> signal, the
/// nodes' physics pass, the physics server's step), the network poll (where RPCs are handled), the
/// <c>process_frame</c> signal (where <c>await ToSignal(.., ProcessFrame)</c> continuations resume), the nodes' process
/// pass, the deferred calls, the draw, then the scripts' frame (other C# continuations) and the audio. Per frame: a few
/// clock reads and a compare. The client world and the server's add it.
/// </summary>
public partial class StallWatch : Node
{
    /// <summary>A frame longer than this is logged, milliseconds.</summary>
    public const double ThresholdMs = 1000;

    // marks, microseconds: the physics_frame signal, the physics pass's first and last node, the process_frame
    // signal, the process pass's first and last node, the draw's start and end
    private ulong _physicsSignal, _physicsStart, _physicsEnd, _processSignal, _start, _end, _preDraw, _postDraw;
    private bool _physicsSeen;

    // the collections and their pause time at the last frame's start
    private int _collections;
    // the main thread's own CPU time at the frame's start, microseconds (Android, Linux and Windows; -1 elsewhere): far less
    // than the wall time means it waited (a lock, a garbage collection stopping it), as much means it worked
    private long _cpu, _processCpu;
    private (long Idle, long Total) _machine;
    private TimeSpan _paused;

    // the longest waits this frame between two nodes entering the tree (or the frame's start and the first, or the last and the
    // process pass), longest first: where the time went, when it went into building nodes or before one, and how much of it
    // was the main thread's own work (#3399: a world's whole start is one frame's awaits)
    private readonly (ulong Us, long Cpu, Node? After, Node? Before)[] _gaps = new (ulong, long, Node?, Node?)[8];
    private ulong _lastAdded;
    private long _lastCpu;
    private Node? _lastNode;
    private long _contended;
    private uint _faults;

    public override void _Ready()
    {
        // first in the physics and process passes; its child is last in both
        ProcessPriority = int.MinValue;
        ProcessPhysicsPriority = int.MinValue;
        ProcessMode = ProcessModeEnum.Always;
        AddChild(new Tail { Watch = this, ProcessPriority = int.MaxValue, ProcessPhysicsPriority = int.MaxValue, ProcessMode = ProcessModeEnum.Always });
        var tree = GetTree();
        tree.PhysicsFrame += OnPhysicsFrame;
        tree.ProcessFrame += OnProcessFrame;
        tree.NodeAdded += OnNodeAdded;
        RenderingServer.FramePreDraw += OnPreDraw;
        RenderingServer.FramePostDraw += OnPostDraw;
        // the frame it comes in counts from here
        _end = Time.GetTicksUsec();
        Begin(_end);
    }

    public override void _ExitTree()
    {
        var tree = GetTree();
        tree.PhysicsFrame -= OnPhysicsFrame;
        tree.ProcessFrame -= OnProcessFrame;
        tree.NodeAdded -= OnNodeAdded;
        RenderingServer.FramePreDraw -= OnPreDraw;
        RenderingServer.FramePostDraw -= OnPostDraw;
    }

    private void OnPreDraw() => _preDraw = Time.GetTicksUsec();
    private void OnPostDraw() => _postDraw = Time.GetTicksUsec();
    private void OnProcessFrame() => _processSignal = Time.GetTicksUsec();

    private void OnNodeAdded(Node node)
    {
        ulong now = Time.GetTicksUsec();
        long cpu = ThreadCpuUs();
        Waited(now, cpu, node);
        (_lastAdded, _lastCpu, _lastNode) = (now, cpu, node);
    }

    private void Waited(ulong now, long cpu, Node? before)
    {
        ulong gap = now - _lastAdded;
        if (gap <= _gaps[^1].Us) return;
        int at = _gaps.Length - 1;
        for (; at > 0 && _gaps[at - 1].Us < gap; at--) _gaps[at] = _gaps[at - 1];
        _gaps[at] = (gap, cpu - _lastCpu, _lastNode, before);
    }

    // the first physics step since the last process pass is the one timed
    private void OnPhysicsFrame()
    {
        if (_physicsSeen) return;
        _physicsSeen = true;
        _physicsSignal = Time.GetTicksUsec();
        _physicsStart = _physicsEnd = _physicsSignal;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_physicsStart == _physicsSignal) _physicsStart = Time.GetTicksUsec();
    }

    private void PhysicsEnded()
    {
        if (_physicsEnd == _physicsSignal) _physicsEnd = Time.GetTicksUsec();
    }

    public override void _Process(double delta)
    {
        ulong now = Time.GetTicksUsec();
        if (_start != 0 && _end >= _start)
        {
            double ms = (now - _start) / 1000.0;
            if (ms > ThresholdMs) { Waited(now, ThreadCpuUs(), null); Say(ms, now); }
        }
        Begin(now);
    }

    private void Begin(ulong now)
    {
        _start = now;
        _physicsSeen = false;
        _collections = GC.CollectionCount(0);
        _cpu = ThreadCpuUs();
        _processCpu = ProcessCpuUs();
        _machine = MachineTimes();
        _paused = GC.GetTotalPauseDuration();
        _contended = System.Threading.Monitor.LockContentionCount;
        _faults = Faults();
        Array.Clear(_gaps);
        (_lastAdded, _lastCpu, _lastNode) = (now, _cpu, null);
    }

    private void Say(double ms, ulong now)
    {
        // a mark that did not come this frame (no draw, no physics step) counts as the one before it
        ulong pre = _preDraw >= _end ? _preDraw : _end;
        ulong post = _postDraw >= pre ? _postDraw : pre;
        bool physics = _physicsSeen && _physicsSignal >= post;
        ulong p0 = physics ? _physicsSignal : post, p1 = physics ? _physicsStart : post, p2 = physics && _physicsEnd >= p1 ? _physicsEnd : p1;
        ulong signal = _processSignal >= p2 ? _processSignal : now;
        string cpu = _cpu >= 0 ? string.Create(CultureInfo.InvariantCulture, $"on the CPU {(ThreadCpuUs() - _cpu) / 1000.0:F0} ms of it; ") : "";
        // the whole process and the machine over the same span (#2455): a main thread off the CPU while the process
        // or the machine is busy is a starved one, not a waiting one
        if (_processCpu >= 0)
            cpu += string.Create(CultureInfo.InvariantCulture, $"the process {(ProcessCpuUs() - _processCpu) / 1000.0:F0} ms of CPU; ");
        if (_machine.Total > 0 && MachineTimes() is { Total: > 0 } m && m.Total > _machine.Total)
            cpu += string.Create(CultureInfo.InvariantCulture,
                $"the machine {100.0 * (1 - (double)(m.Idle - _machine.Idle) / (m.Total - _machine.Total)):F0} % busy; ");
        GD.Print(string.Create(CultureInfo.InvariantCulture,
            $"[stall] the main thread stood {ms:F0} ms between two frames: process {Ms(_start, _end)}, deferred calls {Ms(_end, pre)}, "
            + $"draw {Ms(pre, post)}, script frame (awaits) and audio {Ms(post, p0)}, physics_frame awaits {Ms(p0, p1)}, "
            + $"physics nodes {Ms(p1, p2)}, physics step and network poll {Ms(p2, signal)} "
            + $"(physics {Performance.GetMonitor(Performance.Monitor.TimePhysicsProcess) * 1000:F0} in all), process_frame awaits {Ms(signal, now)} ms; "
            + $"{cpu}"
            + $"{GC.CollectionCount(0) - _collections} garbage collection(s), paused {(GC.GetTotalPauseDuration() - _paused).TotalMilliseconds:F0} ms; "
            + $"{System.Threading.Monitor.LockContentionCount - _contended} lock waits on all threads, {(Faults() - _faults) / 1000.0:F0} thousand page faults; the longest waits between nodes entering the tree:{Longest()}"));
    }

    private string Longest()
    {
        var said = new System.Text.StringBuilder();
        foreach (var (us, cpu, after, before) in _gaps)
            if (us >= 20_000 || said.Length == 0)
                said.Append(CultureInfo.InvariantCulture, $" {us / 1000} ms{(cpu >= 0 && _cpu >= 0 ? $" ({cpu / 1000} on the CPU)" : "")} after {Said(after, "the frame's start")}, before {Said(before, "the process pass")};");
        return said.ToString().TrimEnd(';');
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Timespec { public long Seconds, Nanoseconds; }

    [DllImport("libc", EntryPoint = "clock_gettime")]
    private static extern int ClockGetTime(int clock, out Timespec time);

    private const int ThreadCpuClock = 3;   // CLOCK_THREAD_CPUTIME_ID
    private static readonly bool HasThreadClock = OperatingSystem.IsAndroid() || OperatingSystem.IsLinux();

    /// <summary>This thread's CPU time, microseconds, or -1 where there is no such clock.</summary>
    internal static long ThreadCpuUs()
    {
        if (OperatingSystem.IsWindows()) return WindowsThreadCpuUs();
        if (!HasThreadClock) return -1;
        try { return ClockGetTime(ThreadCpuClock, out var t) == 0 ? t.Seconds * 1_000_000 + t.Nanoseconds / 1000 : -1; }
        catch (Exception) { return -1; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime { public uint Low, High; public readonly long Value => ((long)High << 32) | Low; }

    [DllImport("kernel32")] private static extern IntPtr GetCurrentThread();
    [DllImport("kernel32")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32")]
    private static extern bool GetThreadTimes(IntPtr thread, out FileTime created, out FileTime exited, out FileTime kernel, out FileTime user);
    [DllImport("kernel32")]
    private static extern bool GetProcessTimes(IntPtr process, out FileTime created, out FileTime exited, out FileTime kernel, out FileTime user);
    [DllImport("kernel32")]
    private static extern bool GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user);

    /// <summary>The main thread's CPU time on Windows (100 ns units to microseconds), -1 elsewhere or on failure.</summary>
    private static long WindowsThreadCpuUs()
    {
        try { return GetThreadTimes(GetCurrentThread(), out _, out _, out var k, out var u) ? (k.Value + u.Value) / 10 : -1; }
        catch (Exception) { return -1; }
    }

    /// <summary>The whole process's CPU time, microseconds; -1 off Windows.</summary>
    private static long ProcessCpuUs()
    {
        if (!OperatingSystem.IsWindows()) return -1;
        try { return GetProcessTimes(GetCurrentProcess(), out _, out _, out var k, out var u) ? (k.Value + u.Value) / 10 : -1; }
        catch (Exception) { return -1; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryCounters { public uint Size, Faults; public nuint Peak, Set, PeakPaged, Paged, PeakNonPaged, NonPaged, PageFile, PeakPageFile; }

    [DllImport("kernel32")] private static extern bool K32GetProcessMemoryInfo(IntPtr process, out MemoryCounters counters, uint size);

    /// <summary>The pages this process had to be given so far, new ones and those Windows had taken from it; 0 off Windows.</summary>
    private static uint Faults()
    {
        if (!OperatingSystem.IsWindows()) return 0;
        try { return K32GetProcessMemoryInfo(GetCurrentProcess(), out var c, (uint)Marshal.SizeOf<MemoryCounters>()) ? c.Faults : 0; }
        catch (Exception) { return 0; }
    }

    /// <summary>The machine's idle and total CPU time so far (all cores); zero off Windows. Kernel time includes idle.</summary>
    private static (long Idle, long Total) MachineTimes()
    {
        if (!OperatingSystem.IsWindows()) return default;
        try { return GetSystemTimes(out var i, out var k, out var u) ? (i.Value, k.Value + u.Value) : default; }
        catch (Exception) { return default; }
    }

    private static string Said(Node? node, string none) =>
        node == null ? none : IsInstanceValid(node) ? $"{node.Name} ({node.GetType().Name})" : "a node since freed";

    private static string Ms(ulong from, ulong to) => (to >= from ? (to - from) / 1000.0 : 0).ToString("F0", CultureInfo.InvariantCulture);

    private void Ended() => _end = Time.GetTicksUsec();

    /// <summary>Last in the process and physics passes.</summary>
    private partial class Tail : Node
    {
        public StallWatch? Watch;
        public override void _Process(double delta) => Watch?.Ended();
        public override void _PhysicsProcess(double delta) => Watch?.PhysicsEnded();
    }
}
