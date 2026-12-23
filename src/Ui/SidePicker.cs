using Godot;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Ui;

/// <summary>One line of a <see cref="SidePicker"/>: its name, a short detail at the right edge, and what the line under the list says while it is picked.</summary>
public readonly record struct PickRow(string Name, string Detail = "", string Note = "");

/// <summary>
/// Takes the held item's Use from the player while a list or a small game wants it (<see cref="FootPlayer.GameBusy"/>), and gives it back once Use is let go,
/// so the last press of the game does not use the item too. The item stays in the hand. Step it every frame.
/// </summary>
public sealed class HandsTaken
{
    private FootPlayer? _body;

    public void Step(FootPlayer? me, bool wanted)
    {
        if (_body != null && (!GodotObject.IsInstanceValid(_body) || _body != me)) Give();
        if (wanted && _body == null && me != null && GodotObject.IsInstanceValid(me)) (_body = me).GameBusy = true;
        else if (!wanted && _body != null && !PlayerInput.Held(PlayerInput.UseItem) && PlayerInput.Strength(PlayerInput.TriggerRight) < 0.5f) Give();
    }

    private void Give()
    {
        if (GodotObject.IsInstanceValid(_body)) _body!.GameBusy = false;
        _body = null;
    }
}

/// <summary>
/// A short list at the right edge of the view, picked while standing in the world with the pointer captured (#2342: the bar's drinks, the DJ's songs).
/// It never covers the middle, where the player's own figure is. While it is open it takes, in <see cref="_Input"/> (before the hotbar, the camera's
/// zoom, the emote wheel, the phone and the pause menu see them):
/// <list type="bullet">
/// <item>the mouse wheel, the arrow keys, a pad's D-pad up / down, a VR right stick up / down (<see cref="XR.XrPad"/> sends the D-pad): one row up or down;</item>
/// <item>Use (click, RB, a trigger): the next row, round to the first;</item>
/// <item>a click on a row (touch, a VR laser): that row, and on the picked one <see cref="Accepted"/>;</item>
/// <item>Esc / B: <see cref="Close"/>.</item>
/// </list>
/// What the pick does is the owner's (E, <see cref="PlayerInput.InteractMount"/>). Rows are nodes made once, <see cref="Window"/> of them, the list
/// scrolling through them; text is set on a change only.
/// </summary>
public partial class SidePicker : MarginContainer
{
    /// <summary>The most rows shown at once.</summary>
    public const int Window = 7;

    private static readonly HashSet<SidePicker> Shown = [];

    /// <summary>Whether a list is open on this machine: the pad replay of the VR sticks and the phone's key ask.</summary>
    public static bool AnyOpen => Shown.Count > 0;

    private readonly PanelContainer[] _rows = new PanelContainer[Window];
    private readonly Label[] _names = new Label[Window], _details = new Label[Window];
    private StyleBoxFlat _on = null!, _off = null!;
    private Label _title = null!, _count = null!, _says = null!, _note = null!, _status = null!, _hints = null!;
    private AudioStreamPlayer _tick = null!;
    private IReadOnlyList<PickRow> _list = [];
    private string _verb = "";
    private int _top;
    private bool _useWas = true;

    public bool IsOpen { get; private set; }

    /// <summary>The picked row.</summary>
    public int Selected { get; private set; }

    /// <summary>The pick moved. An owner whose prompt names the pick refreshes it here (<c>InteriorManager.RefreshPrompt</c>), or it lags the row.</summary>
    public event Action? Moved;

    /// <summary>The picked row was clicked (touch, a VR laser).</summary>
    public event Action? Accepted;

    /// <summary>The player left the list with Esc / B.</summary>
    public event Action? Left;

    /// <summary>Everything the panel reads now (checks), "" when shut.</summary>
    public string Text => !IsOpen ? "" : string.Join("\n",
        new[] { _title.Text + " " + _count.Text, _says.Text }
            .Concat(Enumerable.Range(0, Window).Where(i => _rows[i].Visible).Select(i => $"{(_top + i == Selected ? "> " : "  ")}{_names[i].Text}  {_details[i].Text}"))
            .Concat([_note.Text, _status.Text, _hints.Text]));

    public SidePicker()
    {
        Name = "SidePicker";
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.CenterRight);
        GrowHorizontal = GrowDirection.Begin;
        GrowVertical = GrowDirection.Both;
        AddThemeConstantOverride("margin_right", 24);
        AddThemeConstantOverride("margin_bottom", 90);   // off the key hints and the held item in the corner
    }

    public override void _Ready()
    {
        Theme = UiTheme.Get();
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(340, 0), MouseFilter = MouseFilterEnum.Ignore };
        panel.AddThemeStyleboxOverride("panel", UiTheme.GlassPanel(0.82f, 12, 16));
        AddChild(panel);
        var box = UiKit.VBox(8);
        box.MouseFilter = MouseFilterEnum.Ignore;
        panel.AddChild(box);
        var head = UiKit.HBox();
        head.MouseFilter = MouseFilterEnum.Ignore;
        head.AddChild(_title = UiKit.Text("", UiTheme.FontHeading, bold: true));
        head.AddChild(UiKit.Spacer(expand: true));
        head.AddChild(_count = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim));
        box.AddChild(head);
        box.AddChild(_says = Wrapped(UiTheme.FontBody, null));
        var list = UiKit.VBox(2);
        list.MouseFilter = MouseFilterEnum.Ignore;
        box.AddChild(list);
        _on = UiTheme.Flat(new Color(UiTheme.Amber, 0.18f), 6, 10, 5);
        _off = UiTheme.Flat(new Color(1, 1, 1, 0f), 6, 10, 5);
        for (int i = 0; i < Window; i++)
        {
            int at = i;
            var row = _rows[i] = new PanelContainer { MouseFilter = MouseFilterEnum.Stop };
            row.GuiInput += e => { if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) Clicked(_top + at); };
            var line = UiKit.HBox(16);
            line.MouseFilter = MouseFilterEnum.Ignore;
            _names[i] = UiKit.Text("");
            _names[i].SizeFlagsHorizontal = SizeFlags.ExpandFill;
            _names[i].TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            line.AddChild(_names[i]);
            line.AddChild(_details[i] = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim));
            row.AddChild(line);
            list.AddChild(row);
        }
        box.AddChild(_note = Wrapped(UiTheme.FontSmall, UiTheme.TextDim));
        box.AddChild(UiKit.Line());
        box.AddChild(_status = Wrapped(UiTheme.FontSmall, null));
        box.AddChild(_hints = Wrapped(UiTheme.FontSmall, UiTheme.TextDim));
        AddChild(_tick = new AudioStreamPlayer { Stream = Audio.SfxSynth.Tick, PitchScale = 1.4f, VolumeDb = -6 });
        PlayerInput.DeviceChanged += Hints;
    }

    private static Label Wrapped(int size, Color? color)
    {
        var l = UiKit.Text("", size, color, wrap: true);
        l.CustomMinimumSize = new Vector2(308, 0);
        return l;
    }

    public override void _ExitTree()
    {
        Shown.Remove(this);
        PlayerInput.DeviceChanged -= Hints;
    }

    /// <summary>Opens the list on row <paramref name="selected"/>; <paramref name="verb"/> is what E does with the picked row ("order").</summary>
    public void Open(string title, string says, IReadOnlyList<PickRow> rows, int selected, string verb)
    {
        _title.Text = title;
        _verb = verb;
        _list = rows;
        Selected = Math.Clamp(selected, 0, Math.Max(0, rows.Count - 1));
        _top = 0;
        _useWas = true;   // a press that began before the list is not a step
        IsOpen = Visible = true;
        Shown.Add(this);
        Says(says);
        Draw();
        Hints();
    }

    /// <summary>The rows told anew (a song came on, one more is there), the pick on <paramref name="selected"/>: where the picked one stands now.</summary>
    public void Refresh(IReadOnlyList<PickRow> rows, int selected)
    {
        _list = rows;
        Selected = Math.Clamp(selected, 0, Math.Max(0, rows.Count - 1));
        if (IsOpen) Draw();
    }

    /// <summary>The line of whoever serves here, under the title.</summary>
    public void Says(string line) { if (_says.Text != line) _says.Text = line; _says.Visible = line.Length > 0; }

    /// <summary>The line under the list: a wait, what is free.</summary>
    public void Status(string line, Color? tone = null)
    {
        if (_status.Text == line) return;
        _status.Text = line;
        _status.AddThemeColorOverride("font_color", tone ?? UiTheme.Text);
        _status.Visible = line.Length > 0;
    }

    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = Visible = false;
        Shown.Remove(this);
    }

    /// <summary>Moves the pick by <paramref name="by"/> rows: stops at the ends, or goes round.</summary>
    public void Move(int by, bool round = false)
    {
        if (_list.Count == 0) return;
        int to = round ? ((Selected + by) % _list.Count + _list.Count) % _list.Count : Math.Clamp(Selected + by, 0, _list.Count - 1);
        if (to == Selected) return;
        Selected = to;
        _tick.Play();
        Draw();
        Moved?.Invoke();
    }

    private void Clicked(int row)
    {
        if (!IsOpen || row < 0 || row >= _list.Count) return;
        if (row == Selected) Accepted?.Invoke();
        else Move(row - Selected);
    }

    private void Draw()
    {
        _top = Math.Clamp(_top, Math.Max(0, Selected - Window + 1), Selected);
        // one row of what comes next stays in sight at either end
        if (Selected == _top && _top > 0) _top--;
        else if (Selected == _top + Window - 1 && Selected < _list.Count - 1) _top++;
        for (int i = 0; i < Window; i++)
        {
            int at = _top + i;
            _rows[i].Visible = at < _list.Count;
            if (at >= _list.Count) continue;
            _names[i].Text = _list[at].Name;
            _details[i].Text = _list[at].Detail;
            bool on = at == Selected;
            _rows[i].AddThemeStyleboxOverride("panel", on ? _on : _off);
            _names[i].AddThemeColorOverride("font_color", on ? UiTheme.Amber : UiTheme.Text);
        }
        _count.Text = _list.Count > Window ? $"{Selected + 1} / {_list.Count}" : "";
        _note.Text = _list.Count > 0 ? _list[Selected].Note : "";
    }

    private void Hints()
    {
        if (!IsOpen) return;
        string choose = InputHints.Touch ? "Tap a row"
            : InputHints.Pad ? $"[{InputHints.Button(JoyButton.DpadUp)}] [{InputHints.Button(JoyButton.DpadDown)}]"
            : $"[Wheel] or [{InputHints.Keyboard(Key.Up)}] [{InputHints.Keyboard(Key.Down)}]";
        _hints.Text = $"{choose} choose   {InputHints.Prompt(PlayerInput.InteractMount, _verb)}   {InputHints.Prompt(InputHints.Pad ? "ui_cancel" : PlayerInput.Menu, "leave")}";
    }

    /// <summary>Whether the keys are ours: nobody types and no menu has the pointer.</summary>
    private bool Mine => IsOpen && !UiFocus.TextEntryActive && MouseCapture.Mode != Input.MouseModeEnum.Visible;

    public override void _Input(InputEvent e)
    {
        if (!Mine || !e.IsPressed()) return;
        int by = e switch
        {
            InputEventMouseButton { ButtonIndex: MouseButton.WheelUp } or InputEventKey { PhysicalKeycode: Key.Up } or InputEventJoypadButton { ButtonIndex: JoyButton.DpadUp } => -1,
            InputEventMouseButton { ButtonIndex: MouseButton.WheelDown } or InputEventKey { PhysicalKeycode: Key.Down } or InputEventJoypadButton { ButtonIndex: JoyButton.DpadDown } => 1,
            _ => 0,
        };
        if (by != 0) Move(by);
        else if (!e.IsEcho() && (e.IsActionPressed("ui_cancel") || e.IsActionPressed(PlayerInput.Menu)))
        {
            Close();
            Left?.Invoke();
        }
        else return;
        GetViewport().SetInputAsHandled();
    }

    public override void _Process(double delta)
    {
        if (!IsOpen) return;
        bool use = Mine && PlayerInput.Held(PlayerInput.UseItem);
        if (use && !_useWas) Move(1, round: true);
        _useWas = use;
    }
}
