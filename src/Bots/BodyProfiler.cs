using System;
using System.Diagnostics;
using Godot;

namespace UnitSport.Bots;

/// <summary>
/// <c>--botprofile</c> on a server (#842): what each block of a bot body's frame costs, in time and in
/// bytes allocated, summed over every bot and printed every 5 s as per-bot-per-frame figures
/// (<c>[botprofile]</c>). A no-op without the flag; never on a player's body.
/// </summary>
public static partial class BodyProfiler
{
    public static readonly bool On = Core.CmdArgs.Has("--botprofile");

    /// <summary><c>--tickprofile</c>: the main thread's lines alone, without the blocks' own clocks (with thirty bots those cost 1.6 ms a tick); on a server, offline or hosting.</summary>
    public static readonly bool Main = On || Core.CmdArgs.Has("--tickprofile");

    public enum Slot { Physics, Deck, Void, Separate, Health, Walk, Ride, Process, Wade, Publish, Pose, Deck2, Brains, Count }

    private static readonly long[] Ticks = new long[(int)Slot.Count];
    private static readonly long[] Bytes = new long[(int)Slot.Count];
    private static long _bodyFrames;
    private static double _reportAt;

    /// <summary>Times the block it is disposed after (<c>using var _ = BodyProfiler.Time(...)</c>): nothing when off or not a bot.</summary>
    public static Timer Time(Slot slot, bool bot) => On && bot ? new Timer(slot, true) : default;

    public readonly ref struct Timer
    {
        private readonly Slot _slot;
        private readonly bool _on;
        private readonly long _t0, _b0;

        public Timer(Slot slot, bool on)
        {
            _slot = slot;
            _on = on;
            _t0 = Stopwatch.GetTimestamp();
            _b0 = GC.GetAllocatedBytesForCurrentThread();
        }

        public void Dispose()
        {
            if (!_on) return;
            Ticks[(int)_slot] += Stopwatch.GetTimestamp() - _t0;
            Bytes[(int)_slot] += GC.GetAllocatedBytesForCurrentThread() - _b0;
        }
    }

    /// <summary>One bot body ran one physics frame (the denominator).</summary>
    public static void CountFrame() { if (On) _bodyFrames++; }

    /// <summary>Every 5 s (the director calls it): the figures, then a fresh count.</summary>
    public static void Report(double now)
    {
        if (!Main || now < _reportAt) return;
        _reportAt = now + 5;
        ReportMainThread();
        if (_bodyFrames == 0) return;
        var line = new System.Text.StringBuilder("[botprofile] per bot per frame:");
        for (int i = 0; i < (int)Slot.Count; i++)
        {
            if (Ticks[i] == 0 && Bytes[i] == 0) continue;
            double ms = Ticks[i] * 1000.0 / Stopwatch.Frequency / _bodyFrames;
            line.Append(FormattableString.Invariant($" {(Slot)i} {ms:F3}ms {Bytes[i] / (double)_bodyFrames:F0}B"));
            Ticks[i] = 0;
            Bytes[i] = 0;
        }
        line.Append(FormattableString.Invariant($" ({_bodyFrames} body frames)"));
        _bodyFrames = 0;
        GD.Print(line.ToString());
    }

    private static long _cpuAt;
    private static long _wallAt, _bytesAt;
    private static ulong _ticksAt, _framesAt;
    private static readonly int[] _gcAt = new int[2];

    /// <summary>
    /// The whole main thread since the last report, per physics tick (#2342): its processor time, which another program on the machine does not
    /// stretch as it does the wall clock, and what it allocated. Bots or none: the line to compare two runs by, best under <c>--fixed-fps 60</c> (one tick a frame).
    /// </summary>
    private static void ReportMainThread()
    {
        long cpu = Core.CpuClock.Now();
        long wall = Stopwatch.GetTimestamp(), bytes = GC.GetAllocatedBytesForCurrentThread();
        ulong ticks = Engine.GetPhysicsFrames(), frames = Engine.GetProcessFrames();
        int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1);
        if (_cpuAt != 0 && ticks > _ticksAt)
        {
            double n = ticks - _ticksAt;
            GD.Print(FormattableString.Invariant($"[botprofile] main thread per tick: cpu {Core.CpuClock.Us(cpu - _cpuAt) / 1000 / n:F2}ms wall {(wall - _wallAt) * 1000.0 / Stopwatch.Frequency / n:F2}ms ")
                + FormattableString.Invariant($"{(bytes - _bytesAt) / n / 1024:F1}KB gen0 {gen0 - _gcAt[0]} gen1 {gen1 - _gcAt[1]} ({n:F0} ticks, {frames - _framesAt} frames, {BotDirector.Instance?.Count ?? 0} bots)"));
            string[] names = ["tick scripts", "physics step", "frame scripts", "draw and rest"];
            var line = new System.Text.StringBuilder("[botprofile] main thread per tick, wall:");
            for (int i = 0; i < 4; i++)
            {
                line.Append(FormattableString.Invariant($" {names[i]} {_phase[i] * 1000.0 / Stopwatch.Frequency / n:F2}ms"));
                _phase[i] = 0;
            }
            // whether the view culls behind buildings: two runs that draw are only comparable with the same (#553)
            line.Append(FormattableString.Invariant($", occlusion culling {(BotDirector.Instance?.GetViewport().UseOcclusionCulling == true ? "on" : "off")}"));
            GD.Print(line.ToString());
        }
        (_cpuAt, _wallAt, _bytesAt, _ticksAt, _framesAt) = (cpu, wall, bytes, ticks, frames);
        (_gcAt[0], _gcAt[1]) = (gen0, gen1);
    }

    private static readonly long[] _phase = new long[4];
    private static long _phaseAt;

    /// <summary>The time since the last mark goes to the stretch that ends here.</summary>
    private static void Mark(int ended)
    {
        long now = Stopwatch.GetTimestamp();
        if (_phaseAt != 0) _phase[ended] += now - _phaseAt;
        _phaseAt = now;
    }

    /// <summary>First or last of every node in the tick and the frame: what lies between the two is our scripts', the rest the engine's (the physics step, the drawing).</summary>
    public partial class PhaseMark : Node
    {
        private readonly bool _first;
        public PhaseMark() : this(false) { }
        public PhaseMark(bool first)
        {
            _first = first;
            ProcessPriority = ProcessPhysicsPriority = first ? int.MinValue : int.MaxValue;
            ProcessMode = ProcessModeEnum.Always;
        }
        public override void _PhysicsProcess(double delta) => Mark(_first ? 3 : 0);
        public override void _Process(double delta) => Mark(_first ? 1 : 2);
    }
}
