using Godot;
using UnitSport.Airports.Passenger;
using UnitSport.Airports.Terminal;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Ui;

namespace UnitSport.Airports.Rental;

/// <summary>The screen of a rental desk (#2935): the cars to choose from, or the one rented. Walking away, Esc, B or E closes it.</summary>
public partial class RentalUi(RentalDesks me) : CanvasLayer
{
    private const float CloseReach = 1.2f;

    private PanelContainer _panel = null!;
    private Label _holds = null!, _next = null!, _word = null!, _keys = null!;
    private VBoxContainer _cars = null!;
    private HFlowContainer _presses = null!;
    private FootPlayer? _player;
    private TerminalBuilding? _building;
    private TerminalAnchor? _anchor;

    public RentalUi() : this(null!) { }

    public bool IsOpen => _panel.Visible;

    public override void _Ready()
    {
        Layer = 12;
        var root = new CenterContainer { Theme = UiTheme.Get(), MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(root);
        var col = UiKit.VBox(10);
        col.CustomMinimumSize = new Vector2(620, 0);
        _holds = UiKit.Text("", 20, bold: true);
        _next = UiKit.Text("", UiTheme.FontBody);
        _next.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _cars = UiKit.VBox(4);
        _presses = new HFlowContainer();
        _word = UiKit.Text("", UiTheme.FontBody);
        _word.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _keys = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim);
        foreach (var c in new Control[] { UiKit.Text("Car rental", UiTheme.FontHeading, bold: true), _holds, _next, _cars, _presses, UiKit.Line(), _word, _keys }) col.AddChild(c);
        _panel = UiKit.Card(col, 0.94f, 22);
        _panel.Visible = false;
        root.AddChild(_panel);
        me.Changed += Refresh;
    }

    public override void _ExitTree()
    {
        me.Changed -= Refresh;
        UiFocus.Set(this, false);
    }

    public void Open(FootPlayer player, TerminalBuilding building, TerminalAnchor anchor)
    {
        (_player, _building, _anchor) = (player, building, anchor);
        _panel.Visible = true;
        MouseCapture.Mode = Input.MouseModeEnum.Visible;
        UiFocus.Set(this, true);
        Refresh();
    }

    public void Close()
    {
        if (!IsOpen) return;
        _panel.Visible = false;
        (_player, _building, _anchor) = (null, null, null);
        UiFocus.Set(this, false);
        MouseCapture.Capture();
    }

    private void Refresh()
    {
        if (!IsOpen || _player is not { } p || !IsInstanceValid(p)) return;
        var r = me.Record;
        _word.Text = me.Word;
        _word.Visible = me.Word.Length > 0;
        _keys.Text = InputHints.Prompt("ui_cancel", "Close");
        _holds.Text = r.Rents ? $"{r.Label}{(r.Park.Length > 0 ? $"   {r.Park}" : "")}" : "";
        _holds.Visible = r.Rents;
        var g = p.Global.Geodetic;
        _next.Text = r.Rents ? RentalRules.Where(r, g.LatDeg, g.LonDeg) + " Give it back at any airport's desk, wherever you leave it."
            : me.OfferList switch { null => "One moment.", { Count: 0 } => "No car is free here now.", _ => "Cars are free of charge. They stand in the car park." };
        foreach (var n in new Node[] { _cars, _presses }) foreach (var c in n.GetChildren()) { n.RemoveChild(c); c.QueueFree(); }
        if (r.Rents)
        {
            Press("Another key", () => { me.GiveKey(); Close(); }, true);
            Press("Give the car back", () => me.Request(RentalAsk.GiveBack), false);
        }
        else foreach (var o in me.OfferList ?? [])
        {
            string car = o.Name;
            _cars.AddChild(PassengerUi.Row(new(o.Park, "", o.Label, $"{o.Metres} m away", () => me.Rent(car))));
        }
        _presses.GetChildren().Concat(_cars.GetChildren()).OfType<Button>().FirstOrDefault()?.GrabFocus();
    }

    private void Press(string text, Action act, bool primary)
    {
        var b = UiKit.Button(text, primary);
        b.FocusMode = Control.FocusModeEnum.All;
        b.Pressed += act;
        _presses.AddChild(b);
    }

    public override void _Process(double delta)
    {
        if (!IsOpen) return;
        if (_player is not { } p || !IsInstanceValid(p) || _building is not { } b || !IsInstanceValid(b) || _anchor is not { } a || p.KnockedOut) { Close(); return; }
        var q = b.ToLocal(p.GlobalPosition);
        if (new Vector2(q.X, q.Z).DistanceTo(a.At) > Mathf.Max(a.W, a.D) / 2 + PassengerRules.FrontM + CloseReach) Close();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!IsOpen || !e.IsPressed() || e.IsEcho()) return;
        if (!e.IsActionPressed("ui_cancel") && !e.IsActionPressed(PlayerInput.Menu) && !e.IsActionPressed(PlayerInput.InteractMount) && !e.IsActionPressed(PlayerInput.Inventory)) return;
        Close();
        GetViewport().SetInputAsHandled();
    }

    /// <summary>For the checks: presses the first car's line; false when there is none.</summary>
    public bool PressFirst()
    {
        if (_cars.GetChildren().OfType<Button>().FirstOrDefault() is not { } b) return false;
        b.EmitSignal(BaseButton.SignalName.Pressed);
        return true;
    }
}
