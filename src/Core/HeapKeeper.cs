using System;
using System.Runtime;
using Godot;

namespace UnitSport.Core;

/// <summary>
/// #2334: one compacting full collection when the game goes quiet after a burst of allocation (a world or a ring of
/// tiles loaded). Tile builds leave GBs of dead multi-MB arrays on the large-object heap; once loading ends the game
/// allocates too little for the GC to come back, so the garbage stays in the working set for the rest of the session.
/// Quiet = under <see cref="QuietBytesPerSecond"/> allocated in each of the last <see cref="QuietSeconds"/> wall seconds,
/// after at least <see cref="BurstBytes"/> since the last compaction. Measured under <c>--gcquiet</c> for now.
/// </summary>
public partial class HeapKeeper : Node
{
    public static bool Requested => CmdArgs.Has("--gcquiet");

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
        long before = GC.GetTotalMemory(false);
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        double ms = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        GD.Print(FormattableString.Invariant($"[heap] quiet: compacted {before >> 20} -> {GC.GetTotalMemory(false) >> 20} MB in {ms:F0} ms"));
    }
}
