using Godot;
using UnitSport.Core;
using UnitSport.Ui;

namespace UnitSport.Airports.Passenger;

/// <summary>Aboard: to the destination now? (#2935). Says where one will stand; the button that goes there is not the one a second press hits.</summary>
public partial class PassengerTravelUi(AirPassengers me) : CanvasLayer
{
    private PanelContainer _panel = null!;
    private Label _title = null!, _where = null!, _keys = null!;
    private Button _stay = null!;

    public PassengerTravelUi() : this(null!) { }

    public bool IsOpen => _panel.Visible;

    public override void _Ready()
    {
        Layer = 12;
        var root = new CenterContainer { Theme = UiTheme.Get(), MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(root);
        var col = UiKit.VBox(12);
        col.CustomMinimumSize = new Vector2(520, 0);
        col.AddChild(_title = UiKit.Text("", UiTheme.FontHeading, bold: true));
        _where = UiKit.Text("", UiTheme.FontBody);
        _where.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        col.AddChild(_where);
        var row = UiKit.HBox(10);
        _stay = Press("Stay aboard", false, Close);
        row.AddChild(_stay);
        row.AddChild(Press("Go there now", true, () => { Close(); me.Request(PassengerAsk.ToDestination); }));
        col.AddChild(row);
        col.AddChild(_keys = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim));
        _panel = UiKit.Card(col, 0.94f, 22);
        _panel.Visible = false;
        root.AddChild(_panel);
        me.Changed += Refresh;
    }

    private static Button Press(string text, bool primary, Action what)
    {
        var b = UiKit.Button(text, primary);
        b.FocusMode = Control.FocusModeEnum.All;
        b.Pressed += what;
        return b;
    }

    public override void _ExitTree()
    {
        me.Changed -= Refresh;
        UiFocus.Set(this, false);
    }

    public void Open()
    {
        if (IsOpen) return;
        _panel.Visible = true;
        Refresh();
        _keys.Text = InputHints.Prompt("ui_cancel", "Stay aboard");
        MouseCapture.Mode = Input.MouseModeEnum.Visible;
        UiFocus.Set(this, true);
        _stay.GrabFocus();
    }

    public void Close()
    {
        if (!IsOpen) return;
        _panel.Visible = false;
        UiFocus.Set(this, false);
        MouseCapture.Capture();
    }

    /// <summary>For the checks: the button with these words.</summary>
    public bool Choose(string text)
    {
        if (!IsOpen || _panel.FindChildren("*", "Button", true, false).OfType<Button>().FirstOrDefault(b => b.Text == text) is not { } press) return false;
        press.EmitSignal(BaseButton.SignalName.Pressed);
        return true;
    }

    private void Refresh()
    {
        if (!IsOpen) return;
        // (landed and the doors open meanwhile: nothing left to ask)
        if (me.DestinationText == null) { Close(); return; }
        _title.Text = $"To {me.DestinationCity} now?";
        _where.Text = me.DestinationQuestion;
    }

    public override void _Input(InputEvent @event)
    {
        if (!IsOpen || !@event.IsActionPressed("ui_cancel")) return;
        Close();
        GetViewport().SetInputAsHandled();
    }
}
