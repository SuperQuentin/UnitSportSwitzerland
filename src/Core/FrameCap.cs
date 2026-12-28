using Godot;

namespace UnitSport.Core;

/// <summary>
/// The one owner of the frame caps laid over the game's own limit (#3115): the loading screen's (#1381) and the one of a
/// played game without the focus (<c>--bgfps N</c>, 30, 0 = none), which this node watches. Each saving and restoring
/// <see cref="Engine.MaxFps"/> itself, the two left the game stuck at 30 or uncapped. Note: docs/notes/core/background-fps.md.
/// </summary>
public partial class FrameCap : Node
{
    private static int _own = -1, _loading, _background;
    private static double _releasedAt = double.NegativeInfinity;
    private readonly int _fps = CmdArgs.Int("--bgfps") ?? 30;

    /// <summary>The limit under the caps.</summary>
    public static int Own => _own >= 0 ? _own : Engine.MaxFps;

    /// <summary>The background cap is on, or was so lately that the measured frame rate still shows it.</summary>
    public static bool Held => _background > 0 || RealClock.Now - _releasedAt < 2;

    /// <summary>The loading screen's cap, 0 to lift it.</summary>
    public static void Loading(int fps)
    {
        _loading = fps;
        Apply();
    }

    public FrameCap() => ProcessMode = ProcessModeEnum.Always;

    // every frame, not only on the focus event: a recording or an export starts and ends while the window is behind
    public override void _Process(double delta) => Background(FrameCapPlan.Background(_fps, GetWindow().HasFocus(), Busy()));

    public override void _ExitTree() => Background(0);

    /// <summary>What needs every frame whoever has the focus.</summary>
    private static bool Busy() => GameClock.Fixed || XR.XrSession.Active || ClipRecorder.Busy || Gpx.VideoExporter.Busy
        || Concert.ConcertBroadcast.Instance is { Streaming: true };

    private static void Background(int fps)
    {
        if (fps == _background) return;
        if (fps == 0) _releasedAt = RealClock.Now;
        _background = fps;
        Apply();
    }

    private static void Apply()
    {
        if (_loading == 0 && _background == 0)
        {
            if (_own >= 0) Engine.MaxFps = _own;
            _own = -1;
            return;
        }
        if (_own < 0) _own = Engine.MaxFps;
        Engine.MaxFps = FrameCapPlan.Limit(_own, _loading, _background);
    }
}
