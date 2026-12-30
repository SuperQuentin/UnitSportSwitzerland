using System;
using System.Runtime;
using System.Threading;
using Godot;

namespace UnitSport.Core;

/// <summary>
/// #2334: one aggressive, compacting full collection at a moment where its pause (London ~1 s, the fixture 0.2-0.3 s)
/// cannot be seen. Tile builds leave GBs of dead multi-MB arrays on the large-object heap; once loading ends the game
/// allocates too little for the GC to come back, so whatever the last collection left stays for the whole session.
/// <list type="bullet">
/// <item>A client: when its world is first ready (<see cref="AtWorldReady"/>, the loading screen still up and the
/// headset in its loading space) and when a jump lands (<see cref="Teleporter.Arrived"/>, a hitch a jump has anyway).
/// Never in free play: a fast flight that slows down would freeze at a random moment, a VR headset with it.</item>
/// <item>A server: whenever loading goes quiet while no client is connected (its start, or an empty server). With
/// players on it, a pause stalls every client and they rubber-band.</item>
/// <item>A test run (<see cref="GameSettings.TestRun"/>): whenever loading goes quiet, as nobody watches it. A London
/// client's world is ready 6 s in, its leaves load 100 s more: that garbage is what kills test runs at the RAM floor.</item>
/// </list>
/// Each needs at least <see cref="BurstBytes"/> allocated since the last one. On in every build (the GC options of the
/// game's runtimeconfig reach only exports); <c>--gcquiet off</c> turns it off, <c>--gcquiet quiet</c> takes the test
/// runs' rule anywhere, <c>--gcquiet play</c> the players' rules in a test run, <c>--gcquiet compact</c> a plain
/// compacting collection.
/// docs/notes/core/alloc-profiling.md.
/// </summary>
public partial class HeapKeeper : Node
{
    private static readonly string? Mode = CmdArgs.Value("--gcquiet", notFlag: true);
    public static bool Requested => Mode != "off";

    /// <summary>Compact after any burst that goes quiet, client or server, players or not: test runs, or <c>--gcquiet quiet</c>.</summary>
    private static readonly bool AnyQuiet = Mode == "quiet" || (Mode != "play" && GameSettings.TestRun);

    /// <summary>
    /// <c>--gcquiet compact</c>: a forced compacting collection, which shrinks the heap but keeps its memory committed
    /// (London: 3230 -> 1040 MB of heap, still 3200 MB committed and the working set unchanged). Otherwise (aggressive)
    /// <see cref="GCCollectionMode.Aggressive"/>, which also hands the freed memory back to the system.
    /// </summary>
    private static readonly bool Aggressive = Mode != "compact";

    private static readonly long BurstBytes = (long)(CmdArgs.Int("--gcquiet-burst") ?? 512) << 20;
    private static readonly long QuietBytesPerSecond = (long)(CmdArgs.Int("--gcquiet-rate") ?? 48) << 20;
    private const int QuietSeconds = 2;

    /// <summary>
    /// A picture run (#2869) also collects while it loads, once the heap is this far over what the last collection left (MB,
    /// <c>--gcquiet-pile</c>, 0 never): going from place to place it may not be quiet for eight places in a row, and
    /// reached 10 GB with 2-3 GB of it in use. Not in a check: it may time what a second's pause would break.
    /// A thread of its own looks (#3520): the main one stands still for up to 6 s while a place loads, and a run gained 4 GB in 8 s.
    /// </summary>
    private static readonly long PileBytes =
        CmdArgs.Has("--shot") || CmdArgs.Has("--shot-queue") ? (long)(CmdArgs.Int("--gcquiet-pile") ?? 2048) << 20 : 0;
    private const int PileLookMs = 200;
    private static long _left;
    private static readonly object Collecting = new();
    private volatile bool _gone;

    /// <summary>Set by the server world: true while no client is connected, so a pause stalls nobody.</summary>
    public static Func<bool>? NobodyWatching { get; set; }

    private static long _atCompaction;
    private ulong _next;
    private long _lastSecond;
    private int _quiet;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        _next = Time.GetTicksMsec() + 1000;
        _lastSecond = GC.GetTotalAllocatedBytes();
        Teleporter.Arrived += OnArrived;
        if (Requested && AnyQuiet && PileBytes > 0)
            new System.Threading.Thread(WatchPile) { IsBackground = true, Name = "heap pile" }.Start();
    }

    public override void _ExitTree()
    {
        _gone = true;
        Teleporter.Arrived -= OnArrived;
    }

    private void WatchPile()
    {
        while (!_gone)
        {
            System.Threading.Thread.Sleep(PileLookMs);
            if (GC.GetTotalMemory(false) - Interlocked.Read(ref _left) > PileBytes) Compact("piled up");
        }
    }

    private static void OnArrived() => AtHiddenMoment("arrived");

    /// <summary>The client world is ready, its loading screen still up: compact what loading it left.</summary>
    public static void AtWorldReady() => AtHiddenMoment("world ready");

    private static void AtHiddenMoment(string why)
    {
        if (!Requested || AnyQuiet || GC.GetTotalAllocatedBytes() - _atCompaction < BurstBytes) return;
        Compact(why);
    }

    public override void _Process(double delta)
    {
        ulong now = Time.GetTicksMsec();
        if (now < _next) return;
        _next = now + 1000;
        long allocated = GC.GetTotalAllocatedBytes();
        long second = allocated - _lastSecond;
        _lastSecond = allocated;
        _quiet = second < QuietBytesPerSecond ? _quiet + 1 : 0;
        if (_quiet < QuietSeconds || allocated - Interlocked.Read(ref _atCompaction) < BurstBytes) return;
        if (!AnyQuiet && NobodyWatching?.Invoke() != true) return;
        _quiet = 0;
        Compact(AnyQuiet ? "quiet" : "server quiet, nobody on");
    }

    /// <summary>A blocking, compacting gen-2 collection with the large-object heap compacted too; logged with its pause.</summary>
    public static void Compact(string why)
    {
        lock (Collecting) Collect(why);
    }

    private static void Collect(string why)
    {
        Interlocked.Exchange(ref _atCompaction, GC.GetTotalAllocatedBytes());
        long before = GC.GetTotalMemory(false), committed = GC.GetGCMemoryInfo().TotalCommittedBytes;
        long ws = System.Environment.WorkingSet;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, Aggressive ? GCCollectionMode.Aggressive : GCCollectionMode.Forced, blocking: true, compacting: true);
        double ms = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        Interlocked.Exchange(ref _left, GC.GetTotalMemory(false));
        GD.Print(FormattableString.Invariant(
            $"[heap] {why} ({(Aggressive ? "aggressive" : "compact")}): heap {before >> 20} -> {GC.GetTotalMemory(false) >> 20} MB, committed {committed >> 20} -> {GC.GetGCMemoryInfo().TotalCommittedBytes >> 20} MB, ws {ws >> 20} -> {System.Environment.WorkingSet >> 20} MB in {ms:F0} ms"));
    }
}
