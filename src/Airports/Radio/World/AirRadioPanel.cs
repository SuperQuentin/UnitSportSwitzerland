using Godot;
using UnitSport.Airports.Traffic;
using UnitSport.Core;
using UnitSport.Ui;

namespace UnitSport.Airports.Radio;

/// <summary>
/// The radio's panel (#2642): the airport's frequencies, the tuned one marked, and for a pilot what they may ask. The arrows or the
/// D-pad and A, the mouse, or the VR pointer; Esc / B leaves. A pick shuts it, as a pick in the elevator's does.
/// </summary>
public partial class AirRadioPanel(AirRadio radio) : CanvasLayer
{
    private const int Wide = 340;
    private Control _root = null!;
    private PanelContainer _box = null!;
    private Label _title = null!;
    private VBoxContainer _list = null!;
    private ScrollContainer _scroll = null!;

    public AirRadioPanel() : this(null!) { }

    private bool _open;
    public bool IsOpen => _open;

    public override void _Ready()
    {
        Name = "AirRadioPanel";
        Layer = 12;
        _root = new Control { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore, Theme = UiTheme.Get() };
        _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_root);
        var centre = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        centre.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _root.AddChild(centre);
        _box = new PanelContainer { CustomMinimumSize = new Vector2(Wide + 40, 0) };
        _box.AddThemeStyleboxOverride("panel", UiTheme.GlassPanel(0.94f, 14, 22));
        centre.AddChild(_box);
        var body = UiKit.VBox(8);
        _box.AddChild(body);
        body.AddChild(_title = UiKit.Text("Radio", UiTheme.FontHeading, UiTheme.Text, bold: true));
        body.AddChild(_scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true });
        _scroll.AddChild(_list = UiKit.VBox(6));
        _list.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _root.Resized += Fit;
    }

    /// <summary>As tall as its rows, and no taller than the screen: then they scroll (large writing, a small window).</summary>
    private void Fit()
    {
        float rows = _list.GetCombinedMinimumSize().Y, others = _box.GetCombinedMinimumSize().Y - _scroll.GetCombinedMinimumSize().Y;
        _scroll.CustomMinimumSize = new Vector2(0, Math.Max(80, Math.Min(rows, _root.Size.Y - others - 24)));
    }

    /// <summary>Whether it reaches past the screen (a check's).</summary>
    public bool Cut => _open && !GetViewport().GetVisibleRect().Encloses(_box.GetGlobalRect());

    public void Open()
    {
        if (IsOpen || radio.Tunable is not { } at) return;
        foreach (var c in _list.GetChildren()) { _list.RemoveChild(c); c.QueueFree(); }
        _title.Text = $"Radio: {at.City}";
        Button? first = null;
        void Row(string text, bool on, Action pick, string? refusal = null)
        {
            var b = UiKit.Button(on ? text + "  (tuned)" : text, primary: on, minWidth: Wide);
            b.Disabled = refusal != null;
            b.TooltipText = refusal ?? "";
            b.Pressed += () => { Close(); pick(); };
            _list.AddChild(b);
            if (on) first = b;
        }
        Row(radio.AutoText, radio.Chosen == null, () => radio.Tune(null));
        foreach (var c in at.Channels)
        {
            var to = c;
            Row($"{c}  {at.Frequency(c)}", radio.Chosen == c, () => radio.Tune(to));
        }
        // a pilot's: only what makes sense now can be pressed, and the line below says why the rest cannot
        if (radio.AskText != null)
        {
            _list.AddChild(UiKit.Section("Ask for"));
            foreach (var a in Enum.GetValues<VisitorAsk>())
            {
                var what = a;
                string name = AirRadio.AskName(a);
                string? why = radio.Refusal(a);
                Row(why == null ? char.ToUpperInvariant(name[0]) + name[1..] : $"{char.ToUpperInvariant(name[0])}{name[1..]}  ({why.ToLowerInvariant()})", false, () => radio.AskNow(what), why);
            }
        }
        var close = UiKit.Button("Close", minWidth: Wide);
        close.Pressed += Close;
        _list.AddChild(close);
        _open = _root.Visible = true;
        Fit();
        UiMotion.Open(_box);
        UiFocus.Set(this, true);
        MouseCapture.Mode = Input.MouseModeEnum.Visible;
        (first ?? close).CallDeferred(Control.MethodName.GrabFocus);
    }

    public void Close()
    {
        if (!IsOpen) return;
        // no more input from here on: the closing is only to look at
        _open = false;
        foreach (var c in _list.GetChildren()) if (c is Button b) { b.Disabled = true; b.ReleaseFocus(); }
        UiMotion.Close(_box, () => { if (!_open) _root.Visible = false; });
        UiFocus.Set(this, false);
        MouseCapture.Capture();
    }

    public override void _ExitTree()
    {
        if (IsOpen) UiFocus.Set(this, false);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!IsOpen || !e.IsActionPressed("ui_cancel") && !e.IsActionPressed(PlayerInput.Menu) && !e.IsActionPressed(PlayerInput.AirRadioPanel, exactMatch: true)) return;
        Close();
        GetViewport().SetInputAsHandled();
    }
}
