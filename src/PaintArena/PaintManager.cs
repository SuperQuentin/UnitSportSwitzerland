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
        if (_server) ServerTick();
        else ClientTick(delta);
    }

    /// <summary>A frame this long (real ms) while a match runs is told in the log: a freeze at the countdown shows up as late phases on every clock that follows the stamps (#2408).</summary>
    public const double HitchMs = 100;
    /// <summary>The longest real frame seen during a match's phases (ms), and the number of frames over <see cref="HitchMs"/>, for the probes.</summary>
    public double WorstFrameMs { get; private set; }
    public int Hitches { get; private set; }
    /// <summary>The longest real frame and the number of long ones while a match was Playing: never one.</summary>
    public double WorstPlayingMs { get; private set; }
    public int PlayingHitches { get; private set; }
    private long _frameAt;

    private void WatchFrame()
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        long was = _frameAt;
        _frameAt = now;
        var phase = _server ? (_lobbies.Games.Count > 0 ? _lobbies.Games[0].Phase : (PaintPhase?)null) : Mine?.Phase;
        if (was == 0 || phase is null or PaintPhase.Lobby) return;
        double ms = (now - was) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        if (ms > WorstFrameMs) WorstFrameMs = ms;
        if (phase == PaintPhase.Playing && ms > WorstPlayingMs) WorstPlayingMs = ms;
        if (ms <= HitchMs) return;
        Hitches++;
        if (phase == PaintPhase.Playing) PlayingHitches++;
        GD.Print($"[paint] long frame: {ms:F0} ms in {phase} ({(_server ? "server" : InMatch ? "inside" : _entering ? "entering" : "outside")})");
    }
}
