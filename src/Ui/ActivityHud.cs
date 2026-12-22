using Godot;
using UnitSport.Adventure.Versteckis;
using UnitSport.BattleRoyale;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.PaintArena;

namespace UnitSport.Ui;

/// <summary>
/// The screen's side of <see cref="ActivityFlow"/> (#2562): tells the flow when the server's lobby turns into a countdown (for the
/// opener and everyone who joined, whatever is open), takes the mouse back after a takeover, and keeps one line on screen while a lobby
/// waits with the menu closed, or a countdown runs. Docs: <c>docs/notes/ui/activity-flow.md</c>.
/// </summary>
public partial class ActivityHud : CanvasLayer
{
    /// <summary>One activity's lobby or countdown as this client is in it: <see cref="Seconds"/> is −1 with no clock, <see cref="OwnClock"/> when its own HUD already counts down.</summary>
    private readonly record struct Waiting(string Key, bool Starting, int Joined, int Seconds, bool OwnClock = false);

    private PanelContainer _panel = null!;
    private Label _line = null!;
    private Waiting? _shown;
    private bool _shownPad;
    private string? _announced;
    private double _next;

    /// <summary>The line on screen now, or null (the checks read it).</summary>
    public string? Line => _panel.Visible ? _line.Text : null;

    public override void _Ready()
    {
        Name = "ActivityHud";
        Layer = 8;
        var root = new Control { Theme = UiTheme.Get(), MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(root);
        // the top right corner, clear of the compass, the speech bubbles over the players in front, the chat and the item card;
        // one short line per fact so it stays narrower than the compass's margin. It grows left and down from the corner.
        _panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false, GrowHorizontal = Control.GrowDirection.Begin };
        _panel.AddThemeStyleboxOverride("panel", UiTheme.GlassPanel(0.72f, 10, 10));
        _panel.SetAnchorsPreset(Control.LayoutPreset.TopRight);
        _panel.OffsetLeft = _panel.OffsetRight = -16;
        root.AddChild(_panel);
        _line = UiKit.Text("", UiTheme.FontBody, UiTheme.Text);
        _line.HorizontalAlignment = HorizontalAlignment.Right;
        _panel.AddChild(_line);
        ActivityFlow.Resumed += Resume;
        ActivityFlow.YieldOther = o => { if (o is Control c && IsInstanceValid(c)) c.ReleaseFocus(); };
    }

    public override void _ExitTree()
    {
        ActivityFlow.Resumed -= Resume;
        ActivityFlow.YieldOther = null;
    }

    private static void Resume()
    {
        if (GameShell.Instance is not { MenuOpen: true }) MouseCapture.Capture();
    }

    public override void _Process(double delta)
    {
        if ((_next -= delta) > 0) return;
        _next = 0.2;
        var now = Now();
        // the server's countdown, once per start: whatever is open closes
        if (now is { Starting: true } s)
        {
            if (_announced != s.Key) { _announced = s.Key; ActivityFlow.Starting(s.Key); GD.Print($"[activity] {s.Key} starting"); }
        }
        else _announced = null;

        // the Activities screen already says it: no line over an open menu, nor over an activity's own countdown
        if (now is { OwnClock: true } || now is { Starting: false } && GameShell.Instance?.MenuOpen == true) now = null;
        bool pad = InputHints.Pad;
        if (now == _shown && pad == _shownPad) return;
        _shown = now;
        _shownPad = pad;
        _panel.Visible = now != null;
        _panel.OffsetTop = _panel.OffsetBottom = TouchControls.Shown ? 80 : 16;   // under the touch layout's top keys
        if (now is not { } w) return;
        string name = ActivityFlow.Find(w.Key)!.Name;
        _line.Text = w.Starting
            ? $"{name} starts in {Math.Max(0, w.Seconds)}\n{(XR.XrSession.Active ? "wrist menu › Controls" : InputHints.Label(PlayerInput.Help) + " shows the controls")}"
            : $"{name} lobby  ·  {w.Joined} joined\n" + (w.Seconds >= 0 ? $"starts in {w.Seconds} s" : "waiting for the start")
                + $"\n{(XR.XrSession.Active ? "wrist menu › Activities" : $"hold {InputHints.Label(PlayerInput.QuickMenu)} › Activities")}";
    }

    private static int Left(double until) => (int)Math.Ceiling(Math.Max(0, until - ClockSync.SimNow));

    private static Waiting? Now()
    {
        if (PaintManager.Instance?.Mine is { Phase: PaintPhase.Lobby or PaintPhase.Countdown } p)
            return p.Phase == PaintPhase.Countdown ? new(ActivityFlow.Paint, true, p.PresentCount, Left(p.PlayingAt), OwnClock: PaintManager.InArena)
                : new(ActivityFlow.Paint, false, p.PresentCount, p.PresentCount >= p.MinPlayers ? Left(p.LobbyEnds) : -1);
        if (VersteckisManager.Instance?.Mine is { Phase: VsPhase.Lobby or VsPhase.Gather } v)
            return new(ActivityFlow.Versteckis, v.Phase == VsPhase.Gather, v.Humans, Left(v.PhaseEnds));
        if (BrManager.Instance is { } br && br.State is { Phase: BrPhase.Lobby or BrPhase.Countdown } b && br.Multiplayer.MultiplayerPeer != null
            && b.Find(br.Me) != null)
            return new(ActivityFlow.BattleRoyale, b.Phase == BrPhase.Countdown, b.Entrants.Count, b.Phase == BrPhase.Countdown ? Left(b.CountdownEnds) : -1);
        return null;
    }
}
