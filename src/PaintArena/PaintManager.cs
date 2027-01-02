using Godot;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.PaintArena;

/// <summary>
/// The paint arena's lobby and match clock (#2408 phase 2, step 9), at <c>World/Paint</c> on the server and every client (RPCs route by
/// path), next to Versteckis. The server owns every game as a <see cref="PaintMatchState"/> inside <see cref="PaintLobbies"/> (pure,
/// unit-tested) and sends the whole list on every change; a client only reads it. Requests are the chat commands (<c>/paint …</c>),
/// the one path the Activities tab uses too, so every request is checked on the server against the sender's own state.
/// <para>
/// <b>Off by default</b>: the arena itself is not entered yet (step 10), so a server answers <c>/paint</c> only when it was started
/// with <c>--paintmatch</c>. Docs: <c>docs/notes/combat/paint-lobby.md</c>; plan <c>docs/plans/paint-arena-phase2.md</c>.
/// </para>
/// </summary>
public partial class PaintManager : Node
{
    public const string NodeName = "Paint";
    /// <summary>The invite kind: to a game's lobby, keyed by its id.</summary>
    public const string InviteId = "paint";
    /// <summary>The <see cref="Rounds"/> mode's name.</summary>
    public const string ModeName = "paint";

    /// <summary>Server flag: the match is switched on (a normal server answers <c>/paint</c> with a refusal).</summary>
    public static readonly bool EnabledByFlag = CmdArgs.Has("--paintmatch");
    /// <summary>Server: <c>--paintmin n</c> players a game starts with (default 2; a check runs with fewer than a real game would).</summary>
    private static readonly int Min = CmdArgs.Int("--paintmin") is int m && m >= 1 ? m : PaintLobbies.DefaultMin;

    /// <summary>Server: <c>--paintbots off|easy|normal|hard</c>, what new games start with (bots on, normal, without it).</summary>
    private static readonly string BotsFlag = CmdArgs.Value("--paintbots") ?? "normal";

    private bool _server;

    /// <summary>The server's node, null on a client.</summary>
    public static PaintManager? Server { get; private set; }

    /// <summary>Game time: <see cref="ClockSync.SimNow"/>, so <c>/speed</c> and <c>--checkspeed</c> pace a game.</summary>
    private static double Now => ClockSync.SimNow;

    public override void _EnterTree()
    {
        if (_server)
        {
            Server = this;
            Rounds.Register(new Rounds.Mode(ModeName, "a paint match", InRound, Playing)
            {
                NoTeleport = "No teleporting out of a paint match. /paint leave to give up.",
            });
        }
        else Instance = this;
    }

    public override void _ExitTree()
    {
        if (_server)
        {
            Rounds.Unregister(ModeName);
            CloseMatches();
            if (Server == this) Server = null;
        }
        if (Instance == this)
        {
            ClientExit();
            Instance = null;
        }
    }

    public override void _Ready() => ClientReady();

    public override void _Process(double delta)
    {
        WatchFrame();
        bool probe = CpuProbe;
        var cpu0 = probe ? Cpu() : default;
        var gc0 = System.GC.GetTotalPauseDuration();
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_server) ServerTick();
        else ClientTick(delta);
        _ownCpuMs = probe ? (Cpu() - cpu0).TotalMilliseconds : -1;
        _ownGcMs = (System.GC.GetTotalPauseDuration() - gc0).TotalMilliseconds;
        _ownMs = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
    }

    /// <summary>A frame this long (real ms) while a match runs is told in the log: a freeze at the countdown shows up as late phases on every clock that follows the stamps (#2408).</summary>
    public const double HitchMs = 100;
    /// <summary>The longest real frame seen during a match's phases (ms), and the number of frames over <see cref="HitchMs"/>, for the probes.</summary>
    public double WorstFrameMs { get; private set; }
    public int Hitches { get; private set; }
    /// <summary>
    /// A long frame is BUSY when the process spent at least half of it on a CPU (the game's own work: a build, a freeze) and STARVED otherwise (the machine ran
    /// something else: other sessions' games, a build). Only a busy one is the game's. While a match was Playing: the longest frame and the counts of both.
    /// </summary>
    public double WorstPlayingMs { get; private set; }
    public int PlayingHitches { get; private set; }
    public int BusyHitches { get; private set; }
    public int BusyPlayingHitches { get; private set; }
    private long _frameAt;
    private double _ownMs, _ownCpuMs, _ownGcMs;

    /// <summary>In a probe, and on a server with a game open: reading the process's CPU time costs a system call a frame.</summary>
    private bool CpuProbe => _cpuProbe || _server && _lobbies.Games.Count > 0;
    private System.TimeSpan Cpu()
    {
        return (_self ??= System.Diagnostics.Process.GetCurrentProcess()).TotalProcessorTime;
    }

    private System.TimeSpan _cpuAt;
    private System.Diagnostics.Process? _self;
    private static readonly bool _cpuProbe = CmdArgs.Has("--paintnet");

    private void WatchFrame()
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        long was = _frameAt;
        _frameAt = now;
        // the CPU the process used since the last frame, only in a probe (a read per frame is no cost to a check, and none to a game): what tells a frame the game froze from one the machine took away
        double cpuMs = double.MaxValue;
        bool probe = CpuProbe;
        if (probe)
        {
            var cpuNow = Cpu();
            cpuMs = (cpuNow - _cpuAt).TotalMilliseconds;
            _cpuAt = cpuNow;
        }
        var phase = _server ? (_lobbies.Games.Count > 0 ? _lobbies.Games[0].Phase : (PaintPhase?)null) : Mine?.Phase;
        if (was == 0 || phase is null or PaintPhase.Lobby) return;
        double ms = (now - was) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        if (ms > WorstFrameMs) WorstFrameMs = ms;
        if (phase == PaintPhase.Playing && ms > WorstPlayingMs) WorstPlayingMs = ms;
        if (ms <= HitchMs) return;
        bool busy = cpuMs >= ms * 0.5;
        Hitches++;
        if (busy) BusyHitches++;
        if (phase == PaintPhase.Playing) { PlayingHitches++; if (busy) BusyPlayingHitches++; }
        // the engine's own split of the long frame: scripts and nodes' process, physics, navigation, and the objects/nodes it holds
        double proc = Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000.0, phys = Performance.GetMonitor(Performance.Monitor.TimePhysicsProcess) * 1000.0;
        GD.Print($"[paint] long frame: {ms:F0} ms ({(!probe ? "" : busy ? "busy" : "starved")}, cpu {(probe ? cpuMs : -1):F0} ms) in {phase} ({(_server ? "server" : InMatch ? "inside" : _entering ? "entering" : "outside")}); engine says process {proc:F0} ms, physics {phys:F0} ms, "
            + $"our own part {_ownMs:F1} ms (cpu of all threads {_ownCpuMs:F0} ms, GC pause {_ownGcMs:F0} ms), {Performance.GetMonitor(Performance.Monitor.ObjectNodeCount):F0} nodes");
    }
}
