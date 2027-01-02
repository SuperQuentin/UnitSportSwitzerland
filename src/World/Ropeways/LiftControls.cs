using System;
using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Ui;

namespace UnitSport.World.Ropeways;

/// <summary>
/// A lift station's control cabin (#3383): whoever stands inside it runs the lift. E, the pad's interact or a VR grip opens
/// the panel (<see cref="LiftPanel"/>); what it orders goes to the server (<see cref="RopewayService.Ask"/>), whose
/// <see cref="LiftRules.AdminsOnly"/> says who may. A bot's body asks the service itself: it needs no panel.
/// </summary>
public static class LiftControls
{
    /// <summary>How far outside the cabin's walls still counts, m, and how far above or below its floor.</summary>
    private const float Slack = 0.1f, Tall = 2.5f;

    /// <summary>The lift whose control cabin <paramref name="p"/> stands in, if any.</summary>
    public static RopewayLine? At(FootPlayer p)
    {
        if (p.Indoors || p.Vehicle != null || p.LiftLine != 0 || p.Origin is not { } origin || RopewayService.Instance is not { } lifts) return null;
        var (e, n) = origin.ToLv95(p.GlobalPosition);
        // by index: asked every frame, and an interface's enumerator is garbage
        var near = lifts.Near(e, n);
        for (int i = 0; i < near.Count; i++)
        {
            var line = near[i];
            foreach (bool top in (ReadOnlySpan<bool>)[false, true])
            {
                // most lines are far: their stations need no plan
                if (RopewayService.ToStation(line, top, e, n) > 40) continue;
                var plan = LiftStationPlan.Of(line, top);
                var (right, up) = plan.FromWorld(e, n);
                if (!plan.Booth.Area.Contains(right, up, Slack)) continue;
                if (p.Terrain is { } ground)
                {
                    var frame = plan.Frame(origin, ground);
                    if (Mathf.Abs(p.GlobalPosition.Y - frame.Origin.Y - plan.BoothFloor(frame.Terrain(ground))) > Tall) continue;
                }
                return line;
            }
        }
        return null;
    }

    /// <summary>The prompt in the cabin, and what is outlined: nothing, one stands in it.</summary>
    public static Interaction? InteractionFor(FootPlayer p)
    {
        if (At(p) is not { } line || RopewayService.Instance is not { } lifts) return null;
        return new(lifts.MayRun ? $"Run {RopewayService.Called(line)}" : "Only an admin runs this lift", default, InBar: true);
    }

    /// <summary>E in the cabin: the panel. True when the key was the cabin's.</summary>
    public static bool TryUse(FootPlayer p)
    {
        if (At(p) is not { } line || RopewayService.Instance is not { } lifts) return false;
        if (lifts.MayRun) LiftPanel.Of(lifts).Open(lifts, line);
        return true;
    }
}

/// <summary>
/// The control cabin's panel (#3383): how the lift runs, and a button for each order, always in the same place; the one it
/// already follows is greyed. Arrows or the D-pad and Enter / A, the mouse, or the VR pointer; Esc / B or E again leaves.
/// </summary>
public partial class LiftPanel : CanvasLayer
{
    private static readonly (LiftOrder Order, string Text)[] Buttons =
        [(LiftOrder.Open, "Open, full speed"), (LiftOrder.Slow, "Slow"), (LiftOrder.Stop, "Stop for 30 seconds"), (LiftOrder.Close, "Close")];

    private Control _root = null!;
    private Label _title = null!, _state = null!;
    private readonly Button[] _buttons = new Button[Buttons.Length];
    private RopewayService _lifts = null!;
    private RopewayLine? _line;
    private double _openedAt, _sinceShown;

    public bool IsOpen => _root.Visible;

    /// <summary>The panel of this world, made the first time it is asked for.</summary>
    public static LiftPanel Of(RopewayService lifts)
    {
        if (lifts.GetNodeOrNull<LiftPanel>("Panel") is { } panel) return panel;
        panel = new LiftPanel { Name = "Panel" };
        lifts.AddChild(panel);
        return panel;
    }

    public override void _Ready()
    {
        Layer = 12;
        _root = new Control { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore, Theme = UiTheme.Get() };
        _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_root);
        // at the side: whoever runs a lift watches it, and who is getting on
        var side = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        side.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        side.AddThemeConstantOverride("margin_left", 48);
        _root.AddChild(side);
        var panel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(320, 0),
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        panel.AddThemeStyleboxOverride("panel", UiTheme.GlassPanel(0.94f, 14, 22));
        side.AddChild(panel);
        var body = UiKit.VBox(8);
        panel.AddChild(body);
        body.AddChild(_title = UiKit.Text("", UiTheme.FontHeading, UiTheme.Text, bold: true));
        body.AddChild(_state = UiKit.Text("", UiTheme.FontBody, UiTheme.TextDim));
        // a long name or reason takes another line, the panel keeps its width
        foreach (var words in (ReadOnlySpan<Label>)[_title, _state])
            (words.AutowrapMode, words.CustomMinimumSize) = (TextServer.AutowrapMode.WordSmart, new Vector2(280, 0));
        for (int i = 0; i < Buttons.Length; i++)
        {
            var order = Buttons[i].Order;
            var b = UiKit.Button(Buttons[i].Text, minWidth: 280);
            b.Pressed += () => Press(order);
            body.AddChild(_buttons[i] = b);
        }
        body.AddChild(UiKit.Spacer(4));
        var leave = UiKit.Button("Leave the controls", minWidth: 280);
        leave.Pressed += Close;
        body.AddChild(leave);
    }

    public void Open(RopewayService lifts, RopewayLine line)
    {
        (_lifts, _line) = (lifts, line);
        _title.Text = LiftNames.Sentence(RopewayService.Called(line)["the ".Length..]);
        Show(first: true);
        _root.Visible = true;
        _openedAt = RealClock.Now;
        UiFocus.Set(this, true);
        MouseCapture.Mode = Input.MouseModeEnum.Visible;
        foreach (var b in _buttons)
        {
            if (b.Disabled) continue;
            b.CallDeferred(Control.MethodName.GrabFocus);
            break;
        }
    }

    /// <summary>Gives an order, as a click would (probes too). The panel stays: the lift is watched doing it.</summary>
    public void Press(LiftOrder order)
    {
        if (_line != null) _lifts.Ask(_line, order);
    }

    public override void _Process(double delta)
    {
        if (!_root.Visible) return;
        _sinceShown += delta;
        if (_sinceShown < 0.25) return;
        Show(first: false);
    }

    private void Show(bool first)
    {
        _sinceShown = 0;
        if (_line is not { } line) return;
        var run = _lifts.RunOf(line);
        string state = LiftNames.Sentence(RopewayService.State(line));
        if (_state.Text != state) _state.Text = state;
        bool focusLost = false;
        for (int i = 0; i < _buttons.Length; i++)
        {
            bool done = Buttons[i].Order switch
            {
                LiftOrder.Open => run.Open && run.To >= 1,
                LiftOrder.Slow => !run.Open || run.To is > 0 and < 1,
                LiftOrder.Stop => run.To <= 0,
                _ => !run.Open && RopewayService.WhyClosed(line) == LiftWhy.Hand,
            };
            if (_buttons[i].Disabled == done) continue;
            focusLost |= done && _buttons[i].HasFocus();
            _buttons[i].Disabled = done;
        }
        if (!focusLost || first) return;
        foreach (var b in _buttons)
        {
            if (b.Disabled) continue;
            b.GrabFocus();
            return;
        }
    }

    public void Close()
    {
        if (!_root.Visible) return;
        _root.Visible = false;
        _line = null;
        UiFocus.Set(this, false);
        MouseCapture.Capture();
    }

    public override void _ExitTree()
    {
        if (_root.Visible) Close();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!_root.Visible) return;
        // the E that opened it is still being handed round: only a later one closes it
        bool fresh = RealClock.Now - _openedAt < 0.25;
        if (e.IsActionPressed("ui_cancel") || !fresh && e.IsActionPressed(PlayerInput.InteractMount) || e.IsActionPressed(PlayerInput.Menu))
        {
            Close();
            GetViewport().SetInputAsHandled();
        }
    }
}
