using Godot;
using UnitSport.Airports.Info;
using UnitSport.Airports.Terminal;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Ui;

namespace UnitSport.Airports.Passenger;

/// <summary>
/// The screen of a check-in desk, a kiosk or a ticket desk (#2935): the ticket and what comes next, the flights of the board to
/// choose from, check-in, seat and bag. Walking away, Esc, B or E closes it. In VR it is on the panel like every other screen.
/// </summary>
public partial class PassengerUi(AirPassengers me) : CanvasLayer
{
    private const float CloseReach = 1.2f;

    private PanelContainer _panel = null!;
    private Label _title = null!, _holds = null!, _next = null!, _word = null!, _keys = null!;
    private VBoxContainer _flights = null!;
    private HFlowContainer _presses = null!;
    private FootPlayer? _player;
    private TerminalBuilding? _building;
    private TerminalAnchor? _anchor;
    private CounterService _does;
    private bool _choosing;
    /// <summary>What was asked at an information desk; null for one's own flight.</summary>
    private DeskTopic? _asked;
    private ScrollContainer _list = null!;
    /// <summary>Flights in sight at once; a line's height.</summary>
    private const int Shown = 8, RowHigh = 38;
    private string _shape = "";
    private double _wait;

    public PassengerUi() : this(null!) { }

    public bool IsOpen => _panel.Visible;

    public override void _Ready()
    {
        Layer = 12;
        var root = new CenterContainer { Theme = UiTheme.Get(), MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(root);
        var col = UiKit.VBox(10);
        col.CustomMinimumSize = new Vector2(620, 0);
        _title = UiKit.Text("", UiTheme.FontHeading, bold: true);
        _holds = UiKit.Text("", 20, bold: true);
        _next = UiKit.Text("", UiTheme.FontBody);
        _next.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _flights = UiKit.VBox(4);
        _presses = new HFlowContainer();
        _word = UiKit.Text("", UiTheme.FontBody);
        _word.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _keys = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim);
        _list = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        _list.AddChild(_flights);
        _flights.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        foreach (var c in new Control[] { _title, _holds, _next, _list, _presses, UiKit.Line(), _word, _keys }) col.AddChild(c);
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

    public void Open(FootPlayer player, TerminalBuilding building, TerminalAnchor anchor, CounterService does)
    {
        (_player, _building, _anchor, _does, _choosing, _asked, _shape) = (player, building, anchor, does, false, null, "");
        _panel.Visible = true;
        _word.Text = "";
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
        if (!IsOpen || _building?.Shape.Plan is not { } plan) return;
        if (me.At.Terminal is not { } t || me.At.Plan != plan) return;
        _word.Text = me.Word;
        bool info = _does == CounterService.Info;
        _word.Visible = me.Word.Length > 0 && !info;
        _keys.Text = InputHints.Prompt("ui_cancel", "Close");
        var sheet = info ? PassengerSheet.OfDesk(me, AirPassengers.TalkOf(plan, _anchor!), AirPassengers.OutsideOf(t, plan), _asked, a => { _asked = a; Callable.From(Refresh).CallDeferred(); })
            : PassengerSheet.Of(me, t.Site.Code, t.Site.Name, _does, counter: true, _choosing, c => { _choosing = c; Callable.From(Refresh).CallDeferred(); });
        if (sheet.Shape == _shape) return;
        _shape = sheet.Shape;
        _title.Text = sheet.Title;
        _holds.Text = sheet.Holds;
        _holds.Visible = sheet.Holds.Length > 0;
        _next.Text = sheet.Next;
        string? had = GetViewport().GuiGetFocusOwner() is Button b && _panel.IsAncestorOf(b) ? b.Text : null;
        Clear(_flights);
        Clear(_presses);
        foreach (var f in sheet.Flights) _flights.AddChild(Row(f));
        // (as many lines as a small screen has room for, the rest by scrolling)
        _list.Visible = sheet.Flights.Count > 0;
        _list.CustomMinimumSize = new Vector2(640, Math.Min(sheet.Flights.Count, Shown) * (RowHigh + 4));
        foreach (var p in sheet.Presses)
        {
            var press = UiKit.Button(p.Text, p.Primary);
            press.FocusMode = Control.FocusModeEnum.All;
            press.Pressed += p.Do;
            _presses.AddChild(press);
        }
        var all = _presses.GetChildren().Concat(_flights.GetChildren()).OfType<Button>().Where(x => !x.Disabled).ToList();
        (all.Find(x => x.Text == had) ?? (info ? all.Find(x => sheet.Presses.Exists(p => p.Primary && p.Text == x.Text)) : null) ?? all.FirstOrDefault())?.GrabFocus();
    }

    /// <summary>One flight as a line of the board: columns, so the eye runs down them.</summary>
    internal static Button Row(PassengerSheet.Row f)
    {
        var row = UiKit.Button("");
        row.Disabled = f.Do == null;
        row.FocusMode = f.Do == null ? Control.FocusModeEnum.None : Control.FocusModeEnum.All;
        row.CustomMinimumSize = new Vector2(620, RowHigh);
        var cells = UiKit.HBox(12);
        cells.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        (cells.OffsetLeft, cells.OffsetRight) = (14, -14);
        cells.MouseFilter = Control.MouseFilterEnum.Ignore;
        foreach (var (text, wide) in new[] { (f.Time, 60f), (f.Number, 100f), (f.City, 230f), (f.Note, 170f) })
        {
            var cell = UiKit.Text(text, UiTheme.FontBody, f.Do == null ? UiTheme.TextDim : null);
            cell.CustomMinimumSize = new Vector2(wide, 0);
            cell.ClipText = true;
            cell.VerticalAlignment = VerticalAlignment.Center;
            cell.SizeFlagsVertical = Control.SizeFlags.Fill;
            cell.MouseFilter = Control.MouseFilterEnum.Ignore;
            cells.AddChild(cell);
        }
        row.AddChild(cells);
        if (f.Do != null) row.Pressed += f.Do;
        return row;
    }

    private static void Clear(Node n)
    {
        foreach (var c in n.GetChildren()) { n.RemoveChild(c); c.QueueFree(); }
    }

    public override void _Process(double delta)
    {
        if (!IsOpen) return;
        if (_player is not { } p || !IsInstanceValid(p) || _building is not { } b || !IsInstanceValid(b) || _anchor is not { } a || p.KnockedOut) { Close(); return; }
        var q = b.ToLocal(p.GlobalPosition);
        if (new Vector2(q.X, q.Z).DistanceTo(a.At) > Mathf.Max(a.W, a.D) / 2 + PassengerRules.FrontM + CloseReach) { Close(); return; }
        // the clock goes on while one reads
        if ((_wait -= delta) > 0) return;
        _wait = 1;
        Refresh();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!IsOpen || !e.IsPressed() || e.IsEcho()) return;
        if (!e.IsActionPressed("ui_cancel") && !e.IsActionPressed(PlayerInput.Menu) && !e.IsActionPressed(PlayerInput.InteractMount) && !e.IsActionPressed(PlayerInput.Inventory)) return;
        Close();
        GetViewport().SetInputAsHandled();
    }

    /// <summary>For the checks: what the screen says now.</summary>
    public string Says => $"{_holds.Text} | {_next.Text}";

    /// <summary>For the checks: presses the button that says so; false when there is none.</summary>
    public bool Press(string text)
    {
        foreach (var b in _presses.GetChildren().Concat(_flights.GetChildren()).OfType<Button>())
            if (!b.Disabled && (b.Text == text || b.Text.Length == 0 && b.FindChildren("*", "Label", true, false).OfType<Label>().Any(l => l.Text == text)))
            {
                b.EmitSignal(BaseButton.SignalName.Pressed);
                return true;
            }
        return false;
    }
}
