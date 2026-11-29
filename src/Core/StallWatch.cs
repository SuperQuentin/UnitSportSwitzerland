using System.Globalization;
using Godot;

namespace UnitSport.Core;

/// <summary>
/// One log line per main-thread stall over <see cref="ThresholdMs"/> (#2137): the gap between two frames, split by
/// where the engine was, so a phone's freeze while joining shows in its log with its length and its phase instead of
/// as a silence. One frame of Godot's main loop runs, in order: the physics steps, the network poll (where RPCs are
/// handled), the nodes' process pass, the deferred calls, the draw, then the scripts' frame (where C# <c>await</c>
/// continuations resume) and the audio. Per frame: five clock reads and a compare. The client world adds it.
/// </summary>
public partial class StallWatch : Node
{
    /// <summary>A frame longer than this is logged, milliseconds.</summary>
    public const double ThresholdMs = 1000;

    // this frame's marks, microseconds: physics begins, the process pass begins and ends, the draw begins and ends
    private ulong _physics, _start, _end, _preDraw, _postDraw;

    public override void _Ready()
    {
        // first in the physics and process passes; its child is last in the process pass
        ProcessPriority = int.MinValue;
        ProcessPhysicsPriority = int.MinValue;
        ProcessMode = ProcessModeEnum.Always;
        AddChild(new Tail { Watch = this, ProcessPriority = int.MaxValue, ProcessMode = ProcessModeEnum.Always });
        RenderingServer.FramePreDraw += OnPreDraw;
        RenderingServer.FramePostDraw += OnPostDraw;
    }

    public override void _ExitTree()
    {
        RenderingServer.FramePreDraw -= OnPreDraw;
        RenderingServer.FramePostDraw -= OnPostDraw;
    }

    private void OnPreDraw() => _preDraw = Time.GetTicksUsec();
    private void OnPostDraw() => _postDraw = Time.GetTicksUsec();

    public override void _PhysicsProcess(double delta)
    {
        // the first physics step since the last process pass
        if (_physics < _end) _physics = Time.GetTicksUsec();
    }

    public override void _Process(double delta)
    {
        ulong now = Time.GetTicksUsec();
        if (_start != 0 && _end >= _start)
        {
            double ms = (now - _start) / 1000.0;
            if (ms > ThresholdMs) Say(ms, now);
        }
        _start = now;
    }

    private void Say(double ms, ulong now)
    {
        // a mark that did not come this frame (no draw, no physics step) counts as the one before it
        ulong pre = _preDraw >= _end ? _preDraw : _end;
        ulong post = _postDraw >= pre ? _postDraw : pre;
        ulong physics = _physics >= post ? _physics : now;
        GD.Print(string.Create(CultureInfo.InvariantCulture,
            $"[stall] the main thread stood {ms:F0} ms between two frames: process {Ms(_start, _end)}, deferred calls {Ms(_end, pre)}, "
            + $"draw {Ms(pre, post)}, script frame (awaits) and audio {Ms(post, physics)}, physics and network poll {Ms(physics, now)} ms"));
    }

    private static string Ms(ulong from, ulong to) => ((to - from) / 1000.0).ToString("F0", CultureInfo.InvariantCulture);

    private void Ended() => _end = Time.GetTicksUsec();

    /// <summary>Last in the process pass: where the nodes' work ends.</summary>
    private partial class Tail : Node
    {
        public StallWatch? Watch;
        public override void _Process(double delta) => Watch?.Ended();
    }
}
