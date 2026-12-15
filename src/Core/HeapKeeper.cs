using System;
using System.Runtime;
using Godot;

namespace UnitSport.Core;

/// <summary>
/// #2334: one compacting full collection when the game goes quiet after a burst of allocation (a world or a ring of
/// tiles loaded). Tile builds leave GBs of dead multi-MB arrays on the large-object heap; once loading ends the game
/// allocates too little for the GC to come back, so the garbage stays in the working set for the rest of the session.
/// Quiet = under <see cref="QuietBytesPerSecond"/> allocated in each of the last <see cref="QuietSeconds"/> wall seconds,
/// after at least <see cref="BurstBytes"/> since the last compaction. On in every game (client, server, tests and
/// exports alike, since the GC options of the game's runtimeconfig reach only exports); <c>--gcquiet off</c> turns it off.
/// London, three runs: committed heap 1.0-1.05 GB after it instead of 1.3-3.0 GB, the working set 600-760 MB lower,
/// for one pause of about 1 s (the fixture: 200-330 ms) when loading ends (docs/notes/core/alloc-profiling.md).
/// </summary>
public partial class HeapKeeper : Node
{
    public static bool Requested => CmdArgs.Value("--gcquiet", notFlag: true) != "off";

    /// <summary>
    /// <c>--gcquiet compact</c>: a forced compacting collection, which shrinks the heap but keeps its memory committed
    /// (London: 3230 -> 1040 MB of heap, still 3200 MB committed and the working set unchanged). Otherwise (aggressive)
    /// <see cref="GCCollectionMode.Aggressive"/>, which also hands the freed memory back to the system.
    /// </summary>
    private static readonly bool Aggressive = CmdArgs.Value("--gcquiet", notFlag: true) != "compact";

    private static readonly long BurstBytes = (long)(CmdArgs.Int("--gcquiet-burst") ?? 512) << 20;
    private static readonly long QuietBytesPerSecond = (long)(CmdArgs.Int("--gcquiet-rate") ?? 48) << 20;
    private const int QuietSeconds = 2;

    private ulong _next;
    private long _lastSecond, _atCompaction;
    private int _quiet;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        _next = Time.GetTicksMsec() + 1000;
        _lastSecond = _atCompaction = GC.GetTotalAllocatedBytes();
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
        if (_quiet < QuietSeconds || allocated - _atCompaction < BurstBytes) return;
        _atCompaction = allocated;
        _quiet = 0;
        Compact();
    }

    /// <summary>A blocking, compacting gen-2 collection with the large-object heap compacted too; logged with its pause.</summary>
    public static void Compact()
    {
        long before = GC.GetTotalMemory(false), committed = GC.GetGCMemoryInfo().TotalCommittedBytes;
        long ws = System.Environment.WorkingSet;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, Aggressive ? GCCollectionMode.Aggressive : GCCollectionMode.Forced, blocking: true, compacting: true);
        double ms = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        GD.Print(FormattableString.Invariant(
            $"[heap] quiet ({(Aggressive ? "aggressive" : "compact")}): heap {before >> 20} -> {GC.GetTotalMemory(false) >> 20} MB, committed {committed >> 20} -> {GC.GetGCMemoryInfo().TotalCommittedBytes >> 20} MB, ws {ws >> 20} -> {System.Environment.WorkingSet >> 20} MB in {ms:F0} ms"));
    }
}
