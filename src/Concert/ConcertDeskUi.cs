using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Ui;

namespace UnitSport.Concert;

/// <summary>
/// The concert management screen (#885, reworked #2060): the light desk's, the camera switcher's and the
/// show's network. Opened at the front-of-house console (E; pad Y; in VR Y, or reach out and grip it), or
/// anywhere with <c>/concert desk</c> or the quick menu's "Concert desk" wedge (no walk-away close then).
/// Seven tabs: <b>Show</b> (the set, the sections, GO), <b>Music</b> (#2127: the setlist with the song playing and its time
/// left, play a song now, next / previous, move a song, add a CD of the server's library, a new song from a link or a file (#3000), or take one out, shuffle; the PA's
/// level for everyone and my own concert volume), <b>Lights</b> (master, blackout, tap tempo, the PA's
/// mix), <b>Effects</b>, <b>Cameras</b> (a card per rig: cut to it, operate it, who has it, on air),
/// <b>Tracking</b> (the song's performance taken from a video: what there is, a switch per part, live) and
/// <b>Network</b> (Art-Net / sACN / OSC, NDI, MVR, the patch). It sizes to the window's visible rect and
/// scrolls only a page taller than that. Each button has an info marker (i): its bubble says what the
/// button does and the <c>/concert</c> command it sends; a pad's or a VR hand's focus shows the bubble too.
/// Every button is that command through the chat, so the server decides who may, online or off.
/// A CanvasLayer, so VR shows it on its panel (<c>XR/XrUi</c>); the pad moves through its buttons.
/// </summary>
public partial class ConcertDeskUi : CanvasLayer
{
    public static ConcertDeskUi? Instance { get; private set; }

    /// <summary>How near the console a player must stand to open it, and walks away from it.</summary>
    public const float Reach = 4.5f, WalkAway = 7f;

    /// <summary>The tabs: id, title.</summary>
    public static readonly (string Id, string Title)[] TabList =
    {
        ("show", "Show"), ("music", "Music"), ("lights", "Lights"), ("effects", "Effects"), ("cameras", "Cameras"), ("tracking", "Tracking"), ("network", "Network"),
    };

    private static string _lastTab = "show";
    private const int Gutter = 16, MaxWidth = 1120, MaxHeight = 800;

    private readonly Func<FootPlayer?> _player;
    private readonly Func<ChatManager?> _chat;
    private Control _root = null!;
    private PanelContainer _panel = null!;
    private ScrollContainer _scroll = null!;
    private readonly List<(string Id, Button Tab, Control Page)> _tabs = new();
    private int _current;
    private Label _title = null!, _status = null!, _input = null!, _hint = null!;
    private ConcertRig? _rig;
    private string? _stadium;
    private bool _anywhere;
    private readonly List<double> _taps = new();
    private double _statusAt;
    private bool _progHeld;

    public bool IsOpen => _root.Visible;
    /// <summary>The tab in front (checks).</summary>
    public string CurrentTab => _tabs[_current].Id;
    /// <summary>The panel's rectangle and whether its page scrolls (checks).</summary>
    public Rect2 PanelRect => _panel.GetGlobalRect();
    public Vector2 ViewSize => _root.Size;
    public bool Scrolls => _scroll.GetVScrollBar().MaxValue > _scroll.GetVScrollBar().Page + 1;

    private ConcertDeskUi(Func<FootPlayer?> player, Func<ChatManager?> chat)
    {
        _player = player;
        _chat = chat;
        Name = "ConcertDesk";
        Layer = 16;   // above the chat (15): its lines drew over the cards
    }

    public static ConcertDeskUi Create(Func<FootPlayer?> player, Func<ChatManager?> chat) => Instance = new ConcertDeskUi(player, chat);

    public override void _ExitTree()
    {
        if (IsOpen) UiFocus.Set(this, false);
        HoldProgram(false);
        Unfollow();
        if (Instance == this) Instance = null;
    }

    // ---- where the console is ------------------------------------------------------------------------

    /// <summary>The concert whose console a player stands at, if any.</summary>
    public static ConcertRig? At(FootPlayer p)
    {
        foreach (var rig in ConcertRig.Live.Values)
            if (GodotObject.IsInstanceValid(rig) && rig.IsInsideTree() && rig.Plan is { } plan
                && rig.ToGlobal(plan.Desk).DistanceTo(p.GlobalPosition) < Reach)
                return rig;
        return null;
    }

    /// <summary>E at the console: open its screen (or close it). False when not at one.</summary>
    public static bool TryOpen(FootPlayer p)
    {
        if (Instance is not { } ui || At(p) is not { } rig) return false;
        if (ui.IsOpen) ui.Close();
        else ui.Open(rig);
        return true;
    }

    /// <summary>The nearest concert that is up on this machine (to the local player), or null.</summary>
    private ConcertRig? Nearest()
    {
        var p = _player();
        ConcertRig? best = null;
        float bestD = float.MaxValue;
        foreach (var rig in ConcertRig.Live.Values)
        {
            if (!IsInstanceValid(rig) || !rig.IsInsideTree() || rig.Plan == null) continue;
            float d = p == null ? 0 : rig.GlobalPosition.DistanceTo(p.GlobalPosition);
            if (d < bestD) { best = rig; bestD = d; }
        }
        return best;
    }

    /// <summary>Whether a concert is up here to run from anywhere (the quick menu's wedge).</summary>
    public static bool CanOpenAnywhere => Instance?.Nearest() != null;

    /// <summary>
    /// <c>/concert desk</c> and the quick menu: the nearest concert's screen from wherever the player is, toggling it.
    /// Nothing closes it by walking away. Opens a moment later, once the chat has given the mouse back.
    /// </summary>
    public string OpenAnywhere()
    {
        if (IsOpen) { Close(); return "Light desk closed."; }
        if (Nearest() is not { } rig) return "No concert is up here: go to a venue with a show on.";
        GetTree().CreateTimer(0.15).Timeout += () => { if (!IsOpen && IsInstanceValid(rig) && rig.IsInsideTree()) Open(rig, anywhere: true); };
        return "Opening the light desk.";
    }

    // ---- the panel -----------------------------------------------------------------------------------

    public override void _Ready()
    {
        _root = new Control { Visible = false, Theme = UiTheme.Get(), MouseFilter = Control.MouseFilterEnum.Stop };
        _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_root);
        var dim = new ColorRect { Color = new Color(0, 0, 0, 0.3f), MouseFilter = Control.MouseFilterEnum.Ignore };
        dim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _root.AddChild(dim);
        _panel = new PanelContainer();
        _panel.AddThemeStyleboxOverride("panel", UiTheme.GlassPanel(1f, 12, 16));
        _root.AddChild(_panel);
        var col = UiKit.VBox(8);
        _panel.AddChild(col);

        // the title, the status and Close at the top right
        var head = UiKit.HBox(16);
        col.AddChild(head);
        var names = UiKit.VBox(2);
        names.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        head.AddChild(names);
        _title = Text(names, "", UiTheme.FontHeading, UiTheme.Text);
        _status = Text(names, "", UiTheme.FontSmall, UiTheme.TextDim);
        _status.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _status.ClipText = true;
        var close = UiKit.Button("Close");
        close.Pressed += Close;
        head.AddChild(close);

        // the tab row, then the pages in one scroll that scrolls only when a page is taller than the window
        var tabRow = UiKit.HBox(4);
        col.AddChild(tabRow);
        var group = new ButtonGroup();
        _scroll = new ScrollContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true,
        };
        col.AddChild(_scroll);
        var stack = UiKit.VBox(0);
        stack.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _scroll.AddChild(stack);
        foreach (var (id, title) in TabList)
        {
            var b = TabButton(title, group);
            int index = _tabs.Count;
            b.Pressed += () => ShowTab(index);
            tabRow.AddChild(b);
            var page = UiKit.VBox(10);
            page.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            page.Visible = false;
            stack.AddChild(page);
            _tabs.Add((id, b, page));
        }

        BuildShow(Page("show"));
        BuildMusic(Page("music"));
        BuildLights(Page("lights"));
        BuildEffects(Page("effects"));
        BuildCameras(Page("cameras"));
        BuildTracking(Page("tracking"));
        BuildNetwork(Page("network"));

        _hint = Text(col, "", UiTheme.FontTiny, UiTheme.TextFaint);

        // the info bubble, over everything
        _bubble = new PanelContainer { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore, ZIndex = 50 };
        var bubbleBox = UiTheme.GlassPanel(0.98f, 8, 10);
        bubbleBox.ShadowSize = 12;
        _bubble.AddThemeStyleboxOverride("panel", bubbleBox);
        _bubbleText = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(280, 0), MouseFilter = Control.MouseFilterEnum.Ignore };
        _bubbleText.AddThemeFontSizeOverride("font_size", UiTheme.FontSmall);
        _bubble.AddChild(_bubbleText);
        _root.AddChild(_bubble);

        _root.Resized += Fit;
        Fit();
        SelectTab(_lastTab);
    }

    private VBoxContainer Page(string id) => (VBoxContainer)_tabs.First(t => t.Id == id).Page;

    private static Button TabButton(string name, ButtonGroup group)
    {
        var b = new Button { Text = name, ToggleMode = true, ButtonGroup = group, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(96, 36) };   // LB / RB / PgUp / PgDn and the mouse switch tabs: the pad focus ring is only ever on a control of the page
        var normal = UiTheme.Flat(new Color(0, 0, 0, 0), 6, 14, 6);
        var on = UiTheme.Flat(new Color(UiTheme.Amber, 0.12f), 6, 14, 6);
        on.BorderColor = UiTheme.Amber;
        on.BorderWidthBottom = 2;
        b.AddThemeStyleboxOverride("normal", normal);
        b.AddThemeStyleboxOverride("pressed", on);
        b.AddThemeStyleboxOverride("hover_pressed", on);
        UiKit.DimFont(b);
        b.AddThemeColorOverride("font_pressed_color", UiTheme.Amber);
        b.AddThemeColorOverride("font_hover_pressed_color", UiTheme.Amber);
        return b;
    }

    /// <summary>The panel fills the window's visible rect less a gutter, up to a comfortable size.</summary>
    private void Fit()
    {
        var vp = _root.Size;
        float w = Mathf.Max(Mathf.Min(vp.X - 2 * Gutter, MaxWidth), 200), h = Mathf.Max(Mathf.Min(vp.Y - 2 * Gutter, MaxHeight), 200);
        _panel.Size = new Vector2(w, h);
        _panel.Position = ((vp - _panel.Size) / 2).Floor();
    }

    // ---- tabs ----------------------------------------------------------------------------------------

    /// <summary>Shows a tab by id (<see cref="TabList"/>).</summary>
    public void SelectTab(string id)
    {
        int i = _tabs.FindIndex(t => t.Id == id);
        ShowTab(i >= 0 ? i : 0);
    }

    private void ShowTab(int index)
    {
        _current = Mathf.Clamp(index, 0, _tabs.Count - 1);
        for (int i = 0; i < _tabs.Count; i++)
        {
            _tabs[i].Page.Visible = i == _current;
            _tabs[i].Tab.SetPressedNoSignal(i == _current);   // no signal means no group: unpress the others by hand
        }
        _lastTab = _tabs[_current].Id;
        _scroll.ScrollVertical = 0;
        HideBubble(null, force: true);
        HoldProgram(IsOpen && CurrentTab == "cameras");
        if (IsOpen) Refresh();
    }

    /// <summary>The pad's focus on the first control of the page in front.</summary>
    private void FocusPage() => _tabs[_current].Page.FindNextValidFocus()?.GrabFocus();

    // ---- building blocks -----------------------------------------------------------------------------

    private static Label Text(Container to, string text, int size, Color color)
    {
        var l = UiKit.Text(text, size, color);
        to.AddChild(l);
        return l;
    }

    private static void Section(Container to, string title) => to.AddChild(UiKit.Section(title));

    /// <summary>A row of controls that wraps when the window is narrow.</summary>
    private static HFlowContainer Flow(Container to)
    {
        var r = new HFlowContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        r.AddThemeConstantOverride("h_separation", 12);
        r.AddThemeConstantOverride("v_separation", 8);
        to.AddChild(r);
        return r;
    }

    /// <summary>
    /// A button with its info marker beside it. <paramref name="what"/> says what it does and <paramref name="cmd"/>
    /// is the <c>/concert</c> line it sends; both are in the bubble. <paramref name="cmd"/> null: no command (a local action).
    /// </summary>
    private Button Btn(Container to, string text, string what, string? cmd, Action pressed, bool marker = true)
    {
        var b = new Button { Text = text, FocusMode = Control.FocusModeEnum.All, CustomMinimumSize = new Vector2(0, 36) };
        b.Pressed += pressed;
        string info = Info(what, cmd);
        b.FocusEntered += () => { if (InputHints.Pad || XR.XrSession.Active) ShowBubble(b, info); };
        b.FocusExited += () => HideBubble(b, force: true);
        if (!marker) { to.AddChild(b); return b; }
        var pair = UiKit.HBox(3);
        pair.AddChild(b);
        pair.AddChild(Marker(info));
        to.AddChild(pair);
        return b;
    }

    private static string Info(string what, string? cmd) => cmd == null ? what : $"{what}\n{cmd}";

    /// <summary>The small (i) beside a control: hover or click it for the bubble (a tap on touch).</summary>
    private Button Marker(string info)
    {
        var m = new Button { Text = "i", FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(26, 26), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        var box = UiTheme.Flat(new Color(1, 1, 1, 0.06f), 13, 0, 0, UiTheme.TextFaint, 1);
        var hot = UiTheme.Flat(new Color(1, 1, 1, 0.14f), 13, 0, 0, UiTheme.TextDim, 1);
        foreach (string s in new[] { "normal", "disabled" }) m.AddThemeStyleboxOverride(s, box);
        foreach (string s in new[] { "hover", "pressed", "hover_pressed" }) m.AddThemeStyleboxOverride(s, hot);
        m.AddThemeFontSizeOverride("font_size", UiTheme.FontSmall);
        m.AddThemeColorOverride("font_color", UiTheme.TextDim);
        m.MouseEntered += () => ShowBubble(m, info);
        m.MouseExited += () => HideBubble(m, force: false);
        m.Pressed += () =>
        {
            if (_bubbleFor == m && _sticky) HideBubble(null, force: true);
            else ShowBubble(m, info, sticky: true);
        };
        return m;
    }

    // ---- the info bubble -----------------------------------------------------------------------------

    private PanelContainer _bubble = null!;
    private Label _bubbleText = null!;
    private Control? _bubbleFor;
    private bool _sticky;
    private int _bubbleSeq;

    /// <summary>The bubble's text while it shows (checks).</summary>
    public string? BubbleText => _bubble.Visible ? _bubbleText.Text : null;

    private void ShowBubble(Control anchor, string text, bool sticky = false)
    {
        _bubbleFor = anchor;
        _sticky = sticky;
        _bubbleText.Text = text;
        _bubble.Modulate = new Color(1, 1, 1, 0);
        _bubble.Visible = true;
        _bubble.ResetSize();
        _ = PlaceBubble(++_bubbleSeq);
    }

    /// <summary>One frame later (the label has wrapped): below the control, above it near the bottom, kept in the window.</summary>
    private async Task PlaceBubble(int seq)
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (seq != _bubbleSeq || !_bubble.Visible || _bubbleFor == null || !IsInstanceValid(_bubbleFor)) return;
        var r = _bubbleFor.GetGlobalRect();
        var size = _bubble.GetCombinedMinimumSize();
        _bubble.Size = size;
        var vp = _root.Size;
        float x = Mathf.Clamp(r.Position.X, 8, Mathf.Max(8, vp.X - size.X - 8));
        float y = r.End.Y + 4;
        if (y + size.Y > vp.Y - 8) y = Mathf.Max(8, r.Position.Y - size.Y - 4);
        _bubble.Position = new Vector2(x, y);
        _bubble.Modulate = Colors.White;
    }

    /// <summary>Hides the bubble. A tapped one (sticky) stays through a mouse leaving unless <paramref name="force"/>.</summary>
    private void HideBubble(Control? owner, bool force)
    {
        if (owner != null && owner != _bubbleFor) return;
        if (_sticky && !force) return;
        _bubble.Visible = false;
        _bubbleFor = null;
        _sticky = false;
        _bubbleSeq++;
    }

    // ---- the tabs' pages -----------------------------------------------------------------------------

    private Label _hostNote = null!;

    private void BuildShow(VBoxContainer col)
    {
        Section(col, "The set");
        var set = Flow(col);
        Btn(set, "Host this set", "Make this show yours to run, as it is tonight (its seed).", "/concert host <seed>", () => Run($"/concert host {_rig?.Event.Seed}"));
        Btn(set, "New random set", "Host a new random show here: a new artist, layout and rig.", "/concert host", () => Run("/concert host"));
        Btn(set, "Release", "Give the show back: it plays itself again, nobody runs it.", "/concert release", () => Run("/concert release"));

        Section(col, "Cues");
        var cues = Flow(col);
        Btn(cues, "GO", "The next cue now: the following section of the show.", "/concert cue go", () => Run("/concert cue go"));
        foreach (var s in new[] { "Calm", "Groove", "Chorus", "Peak" })
        {
            string cmd = $"/concert cue {s.ToLowerInvariant()}";
            Btn(cues, s, $"Hold the {s.ToLowerInvariant()} section: the lights stay in it until you follow the song again.", cmd, () => Run(cmd));
        }
        Btn(cues, "Follow song", "Let the song drive the sections again.", "/concert cue release", () => Run("/concert cue release"));

        // the video mixer's effect on the screens' camera picture (#2597)
        Section(col, "Screen effect");
        var screens = Flow(col);
        var pick = new OptionButton { Name = "screen_fx", FocusMode = Control.FocusModeEnum.All, CustomMinimumSize = new Vector2(240, 36), FitToLongestItem = false };
        pick.AddItem("Auto (the music picks)");
        pick.AddItem("Off (clean picture)");
        for (int i = 1; i < ScreenFx.Count; i++) pick.AddItem(((ScreenEffect)i).ToString());
        screens.AddChild(pick);
        // the items' order is the pick's numbering: auto, off, then each effect
        Btn(screens, "Show on screens", "Put the picked effect on the stadium screens' camera picture for everyone; Auto gives it back to the music.", "/concert cue fx <name|auto|off>",
            () => Run($"/concert cue fx {(pick.Selected switch { 0 => "auto", 1 => "off", int i => ((ScreenEffect)(i - 1)).ToString().ToLowerInvariant() })}"));

        Section(col, "Tools");
        var tools = Flow(col);
        Btn(tools, "Beat debug", "A window with the beat, the kick and the sections, to check the show's timing.", "/concert debug", () => Run("/concert debug"));
        _hostNote = Text(col, "", UiTheme.FontSmall, UiTheme.TextDim);
        _hostNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
    }

    private void BuildLights(VBoxContainer col)
    {
        Section(col, "Look");
        var look = Flow(col);
        Fader(look, "Master", "master", "The whole rig's brightness, 0 to 1.");
        Fader(look, "Lyric emoji", "emoji", "How many emoji rise from the crowd and on the screens for what the words sung say, for everyone at the show; 0 none. Only on CDs with lyrics.");
        Btn(look, "Blackout", "Every light off at once; a cue or the master brings them back.", "/concert cue blackout", () => Run("/concert cue blackout"));
        Section(col, "Tempo");
        var tempo = Flow(col);
        Btn(tempo, "Tap tempo", "Tap in time with the music: after four taps the show's bpm follows your tapping.", "/concert cue bpm <n>", Tap);
        // the PA's mix (#1153): the singer and the band, for everyone at the show
        Section(col, "PA mix");
        var mix = Flow(col);
        Fader(mix, "Voice", "voice", "The singer's level in the PA, for everyone at the show.");
        Fader(mix, "Music", "music", "The band's level in the PA, for everyone at the show.");
    }

    private void BuildEffects(VBoxContainer col)
    {
        Section(col, "Stage effects");
        var fx = Flow(col);
        foreach (var (label, cue, what) in new[]
        {
            ("Flames", "flames", "Flame projectors on the stage fire."),
            ("CO2", "co2", "CO2 jets: a cold white blast over the stage."),
            ("Confetti", "confetti", "Confetti cannons fire."),
            ("Gerbs", "gerbs", "Spark fountains (gerbs) on the stage."),
            ("Pyro", "pyro", "Airbursts above the stage."),
        })
        {
            string cmd = $"/concert cue {cue}";
            Btn(fx, label, what, cmd, () => Run(cmd));
        }
    }

    // ---- the music (#2127) -----------------------------------------------------------------------------

    private Label _nowLine = null!, _musicNote = null!;
    private VBoxContainer _setRows = null!;
    private Button _paToggle = null!;
    private OptionButton _addPicker = null!;
    private readonly List<int> _addIds = new();
    private HSlider _paFader = null!, _myVolume = null!;
    private readonly List<Label> _rowTimes = new();
    private string? _rowsKey, _addKey;

    private void BuildMusic(VBoxContainer col)
    {
        Section(col, "Now playing");
        _nowLine = Text(col, "", UiTheme.FontBody, UiTheme.Text);
        _nowLine.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        var transport = Flow(col);
        Btn(transport, "Previous", "Back to the start of this song, or to the song before it in its first 5 seconds.", "/concert song prev", () => Run("/concert song prev"));
        Btn(transport, "Next", "The next song of the set, now.", "/concert song next", () => Run("/concert song next"));
        Btn(transport, "Restart", "This song again from its start.", "/concert song restart", () => Run("/concert song restart"));
        _paToggle = Btn(transport, "Stop PA", "Stop the PA, or start it again: stopped, the lights make their songs up.", "/concert song stop|play",
            () => Run(_rig?.Music.Held is { Cue.Off: true } ? "/concert song play" : "/concert song stop"));
        Btn(transport, "Shuffle", "The set in a new order; the song playing plays on.", "/concert song shuffle", () => Run("/concert song shuffle"));
        Btn(transport, "Tonight's set", "Forget the desk's changes: tonight's set, chosen by the show's seed, on the clock.", "/concert song auto", () => Run("/concert song auto"));

        _musicNote = Text(col, "Moving the songs is for the show's operator or an admin: every button sends its /concert song command and the server answers in the chat.",
            UiTheme.FontSmall, UiTheme.TextDim);
        _musicNote.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        Section(col, "Add from the server's library");
        var add = Flow(col);
        _addPicker = new OptionButton { Name = "add_picker", FocusMode = Control.FocusModeEnum.All, CustomMinimumSize = new Vector2(320, 36), FitToLongestItem = false };
        add.AddChild(_addPicker);
        Btn(add, "Add", "Put the picked CD of the server's library at the end of the set.", "/concert song add <cd id>", () =>
        {
            if (_addPicker.Selected >= 0 && _addPicker.Selected < _addIds.Count) Run($"/concert song add {_addIds[_addPicker.Selected]}");
        });
        BuildNewSong(col);

        Section(col, "Sound");
        var sound = Flow(col);
        _paFader = Fader(sound, "PA level", "pa", "The PA's level for everyone at the show (the operator's).", "/concert song pa");
        _myVolume = Fader(sound, "My volume", "my_volume", "Your own concert volume: only you hear the change, and it is kept in your settings.", "/concert volume",
            v => ConcertSound.SetVolume(FormattableString.Invariant($"{v:F2}")), GameSettings.Current.ConcertVolume);
        Section(col, "Setlist");
        _setRows = UiKit.VBox(4);
        _setRows.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        col.AddChild(_setRows);

    }

    /// <summary>A fader's value from the state, without sending it back: only while nobody holds it.</summary>
    private static void SetFader(HSlider fader, double value)
    {
        if (fader.HasFocus() || Math.Abs(fader.Value - value) < 0.001) return;
        fader.SetValueNoSignal(value);
        if (fader.GetParent()?.GetChild(fader.GetIndex() + 1) is Label shown) shown.Text = FormattableString.Invariant($"{value * 100:F0}%");
    }

    /// <summary>The Music tab: the now line and the times four times a second (text on change), the rows and the picker only when the set changed.</summary>
    private void RefreshMusic()
    {
        if (_rig == null) return;
        var music = _rig.Music;
        var set = music.Setlist;
        bool off = music.Held is { Cue.Off: true };
        int playing = off || !music.ShowOn ? -1 : music.SongIndex;
        string now = set.Count == 0 ? "No CDs in the set: the lights make their songs up. Add one below, from the library or new."
            : off ? "The PA is stopped. 'Start PA' plays the set again."
            : !music.ShowOn ? $"The PA plays {Hour(_rig.Event.StartHour)}-{Hour(_rig.Event.EndHour)}, or any hour on a hosted set."
            : music.Song is { } song ? FormattableString.Invariant($"▶ {playing + 1}/{set.Count}  {song.Title}  ·  {Clock(music.SongTime)} of {Clock(song.Duration)}, {Clock(music.TimeLeft)} left")
            : playing >= 0 && music.GapTime >= 0 ? $"Between songs: \"{set[(playing + 1) % set.Count].Title}\" in {Clock(Math.Ceiling(music.GapLeft))}"
            : playing >= 0 ? $"\"{set[playing].Title}\" is on its way to this machine"
            : "";
        if (music.Held == null && set.Count > 0) now += "  ·  tonight's set";
        if (_nowLine.Text != now) _nowLine.Text = now;
        string toggle = off ? "Start PA" : "Stop PA";
        if (_paToggle.Text != toggle) _paToggle.Text = toggle;
        SetFader(_paFader, music.PaLevel);
        SetFader(_myVolume, GameSettings.Current.ConcertVolume);

        var key = new System.Text.StringBuilder().Append(playing).Append('|');
        foreach (var c in set) key.Append(c.Id).Append(c.Title.Length).Append(',');
        string k = key.ToString();
        if (k != _rowsKey)
        {
            _rowsKey = k;
            BuildRows(set, playing);
        }
        for (int i = 0; i < _rowTimes.Count && i < set.Count; i++)
        {
            string t = i == playing && music.Song != null ? $"{Clock(music.TimeLeft)} left" : Clock(set[i].Duration);
            if (_rowTimes[i].Text != t) _rowTimes[i].Text = t;
        }

        var addable = ConcertService.Addable(music.Held ?? new HeldSet(set.Select(c => c.Id).ToArray(), set.Select(c => c.Duration).ToArray(), default));
        string ak = string.Join(",", addable.Select(c => c.Id));
        if (ak == _addKey) return;
        _addKey = ak;
        _addPicker.Clear();
        _addIds.Clear();
        if (addable.Length == 0) _addPicker.AddItem("(every CD is in the set)");
        foreach (var c in addable)
        {
            _addPicker.AddItem($"{c.Title} ({Clock(c.Duration)})");
            _addIds.Add(c.Id);
        }
        _addPicker.Selected = 0;
    }

    /// <summary>One row a song: its number (the one playing marked), title, time, and Play, Up, Down, Remove. Keeps the pad's focus on the same button.</summary>
    private void BuildRows(IReadOnlyList<Audio.Cd.CdInfo> set, int playing)
    {
        string? focused = _setRows.GetViewport()?.GuiGetFocusOwner() is { } f && _setRows.IsAncestorOf(f) ? f.Name : null;
        foreach (var child in _setRows.GetChildren()) { _setRows.RemoveChild(child); child.QueueFree(); }
        _rowTimes.Clear();
        for (int i = 0; i < set.Count; i++)
        {
            int n = i + 1;
            bool on = i == playing;
            var row = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            row.AddThemeStyleboxOverride("panel", on ? UiTheme.Flat(new Color(UiTheme.Amber, 0.14f), 6, 10, 4, UiTheme.Amber, 1) : UiTheme.Flat(new Color(1, 1, 1, 0.03f), 6, 10, 4));
            var line = UiKit.HBox(8);
            row.AddChild(line);
            var num = UiKit.Text(on ? $"▶ {n}" : $"{n}", UiTheme.FontSmall, on ? UiTheme.Amber : UiTheme.TextDim);
            num.CustomMinimumSize = new Vector2(44, 0);
            num.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            line.AddChild(num);
            var title = UiKit.Text(set[i].Title, UiTheme.FontSmall, on ? UiTheme.Text : UiTheme.TextDim);
            title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            title.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            title.ClipText = true;
            line.AddChild(title);
            var time = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim);
            time.CustomMinimumSize = new Vector2(84, 0);
            time.HorizontalAlignment = HorizontalAlignment.Right;
            time.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            line.AddChild(time);
            _rowTimes.Add(time);
            Row(line, $"song_play_{n}", "Play", $"Play \"{set[i].Title}\" now, from its start.", $"/concert song {n}");
            Row(line, $"song_up_{n}", "Up", "Move it one place earlier in the set.", $"/concert song up {n}", i > 0);
            Row(line, $"song_down_{n}", "Down", "Move it one place later in the set.", $"/concert song down {n}", i < set.Count - 1);
            Row(line, $"song_remove_{n}", "Remove", "Take it out of the set (the CD stays in the server's library).", $"/concert song remove {n}", set.Count > 1);
            _setRows.AddChild(row);
        }
        if (focused != null) Callable.From(() => (_setRows.FindChild(focused, true, false) as Control ?? _setRows.FindNextValidFocus())?.GrabFocus()).CallDeferred();
    }

    /// <summary>A row's button: its bubble on a pad's or a hand's focus and the mouse's tooltip, no marker each (the rows would be all markers).</summary>
    private void Row(Container line, string name, string text, string what, string cmd, bool enabled = true)
    {
        var b = Btn(line, text, what, cmd, () => Run(cmd), marker: false);
        b.Name = name;
        b.Disabled = !enabled;
        b.TooltipText = Info(what, cmd);
        b.CustomMinimumSize = new Vector2(72, 32);
    }

    private static string Clock(double s) => s < 0 ? "0:00" : $"{(int)s / 60}:{(int)s % 60:00}";
    private static string Hour(float h) => $"{(int)h:00}:{(int)Math.Round(h % 1 * 60):00}";

    // ---- the camera switcher -------------------------------------------------------------------------

    private sealed class Card
    {
        public PanelContainer Box = null!;
        public Label Name = null!, Who = null!, Air = null!, Off = null!;
        public TextureRect Thumb = null!;
        public Button Cut = null!, Operate = null!;
        public StyleBoxFlat Rest = null!, Live = null!;
        public string WhoText = "";
        public bool OnAir;
    }

    private readonly List<Card> _cards = new();
    private Label _camStatus = null!;
    private Button _record = null!;
    private int _recordShown = -2;
    private ConcertCameras? _thumbCams;
    private int _thumbAir = -1;

    private void BuildCameras(VBoxContainer col)
    {
        var top = Flow(col);
        Btn(top, "Auto", "The director cuts between the cameras on the music's bars.", "/concert cue camera auto", () => Run("/concert cue camera auto"));
        Btn(top, "Program view", "Show the camera on air full screen on this machine: the desk closes and the view opens.", "/concert view on", ShowProgram);
        _record = Btn(top, "Record", "Record the camera on air with the concert's sound to an MP4 (1080p) on this machine; it goes on with the desk closed. Press again to stop.", "/concert record", () => Run("/concert record"));
        _record.Name = "record";
        _record.CustomMinimumSize = new Vector2(132, 36);   // the time counts up in it: the row stays put
        Btn(top, "Recordings", "Open the folder the recordings are in.", "/concert record folder", () => Run("/concert record folder")).Name = "recordings";
        _camStatus = Text(top, "", UiTheme.FontSmall, UiTheme.TextDim);
        _camStatus.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;

        var grid = Flow(col);
        grid.AddThemeConstantOverride("h_separation", 8);
        for (int i = 0; i < CameraRig.Names.Length; i++)
        {
            int n = i + 1;
            var c = new Card
            {
                Rest = UiTheme.Flat(new Color(1, 1, 1, 0.05f), 8, 8, 8),
                Live = UiTheme.Flat(new Color(UiTheme.Bad, 0.14f), 8, 8, 8, UiTheme.Bad, 2),
            };
            c.Box = new PanelContainer { CustomMinimumSize = new Vector2(168, 0) };
            c.Box.AddThemeStyleboxOverride("panel", c.Rest);
            var v = UiKit.VBox(4);
            c.Box.AddChild(v);

            var nameRow = UiKit.HBox(4);
            v.AddChild(nameRow);
            c.Name = UiKit.Text($"{n}  {CameraRig.Names[i]}", UiTheme.FontSmall, UiTheme.Text, bold: true);
            c.Name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            c.Name.ClipText = true;
            c.Name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            nameRow.AddChild(c.Name);
            nameRow.AddChild(Marker(Info($"Camera {n} ({CameraRig.Names[i]}). Cut puts it on air; Operate has you film it yourself.",
                $"/concert cue camera {n}\n/concert camera take {n}")));

            // the live thumbnail is the program viewport (already rendered for the program view and NDI),
            // on the camera on air only: no camera of its own renders for a card
            var thumbBox = new PanelContainer { CustomMinimumSize = new Vector2(0, 80), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            thumbBox.AddThemeStyleboxOverride("panel", UiTheme.Flat(new Color(1, 1, 1, 0.04f), 6, 0, 0, UiTheme.Hairline, 1));
            c.Thumb = new TextureRect { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = Control.MouseFilterEnum.Ignore };
            thumbBox.AddChild(c.Thumb);
            c.Off = UiKit.Text("OFF AIR", UiTheme.FontSmall, UiTheme.TextFaint, align: HorizontalAlignment.Center);
            c.Off.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            thumbBox.AddChild(c.Off);
            c.Air = UiKit.Text("", UiTheme.FontTiny, UiTheme.Bad, bold: true, align: HorizontalAlignment.Center);
            c.Air.SizeFlagsVertical = Control.SizeFlags.ShrinkEnd;
            thumbBox.AddChild(c.Air);
            v.AddChild(thumbBox);

            c.Who = UiKit.Text("", UiTheme.FontTiny, UiTheme.TextDim);
            c.Who.ClipText = true;
            c.Who.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            v.AddChild(c.Who);

            var btns = UiKit.HBox(4);
            v.AddChild(btns);
            c.Cut = Btn(btns, "Cut", $"Put camera {n} on air now.", $"/concert cue camera {n}", () => Run($"/concert cue camera {n}"), marker: false);
            c.Cut.Name = $"cut_{n}";
            c.Cut.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            c.Operate = Btn(btns, "Operate", $"Film camera {n} yourself: the desk closes and the viewfinder opens.", $"/concert camera take {n}", () => OperateOrLeave(n - 1), marker: false);
            c.Operate.Name = $"op_{n}";
            c.Operate.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            grid.AddChild(c.Box);
            _cards.Add(c);
        }
    }

    /// <summary>The program full screen: the desk is drawn over the view, so it closes. "on", never the toggle: a view left on behind the desk must not go off.</summary>
    private void ShowProgram()
    {
        Close();
        Run("/concert view on");
    }

    /// <summary>Operate takes the camera and closes the desk (the viewfinder is full screen); Leave frees it.</summary>
    private void OperateOrLeave(int cam)
    {
        bool mine = _rig?.Cameras.Rigs is { } rigs && cam < rigs.Count && rigs[cam].Operator != 0 && ConcertService.Instance?.IsMe(rigs[cam].Operator) == true;
        if (mine) { Run("/concert camera leave"); return; }
        Close();
        Run($"/concert camera take {cam + 1}");
    }

    /// <summary>The thumbnails need the program viewport rendering: asked for only while the Cameras tab is in front.</summary>
    private void HoldProgram(bool want)
    {
        if (want == _progHeld) return;
        _progHeld = want;
        ConcertCameras.ProgramWanted += want ? 1 : -1;
        if (want) return;
        foreach (var c in _cards) c.Thumb.Texture = null;
        _thumbCams = null;
        _thumbAir = -1;
    }

    private void RefreshCameras()
    {
        var recorder = ConcertBroadcast.Instance?.Recorder;
        int rec = recorder is { Recording: true } ? (int)recorder.Seconds : -1;
        if (rec != _recordShown)
        {
            _recordShown = rec;
            _record.Text = rec < 0 ? "Record" : $"Stop · {Clock(rec)}";
        }
        var cams = _rig?.Cameras;
        var svc = ConcertService.Instance;
        int air = cams?.OnAir ?? -1;
        if (cams != null && (_thumbCams != cams || _thumbAir != air))
        {
            _thumbCams = cams;
            _thumbAir = air;
            for (int i = 0; i < _cards.Count; i++) _cards[i].Thumb.Texture = i == air ? cams.ProgramTexture : null;
        }
        for (int i = 0; i < _cards.Count; i++)
        {
            var c = _cards[i];
            bool has = cams != null && i < cams.Rigs.Count;
            long op = has ? cams!.Rigs[i].Operator : 0;
            bool mine = op != 0 && svc?.IsMe(op) == true;
            bool onAir = has && i == air;
            string who = !has ? "Not on this stage" : op == 0 ? "Auto" : mine ? "You operate it" : $"Player {op} operates it";
            if (c.WhoText != who) { c.WhoText = who; c.Who.Text = who; }
            if (c.OnAir != onAir)
            {
                c.OnAir = onAir;
                c.Box.AddThemeStyleboxOverride("panel", onAir ? c.Live : c.Rest);
                c.Air.Text = onAir ? "ON AIR" : "";
                c.Off.Visible = !onAir;
            }
            string act = mine ? "Leave" : "Operate";
            if (c.Operate.Text != act) c.Operate.Text = act;
            bool blocked = has && op != 0 && !mine;
            c.Operate.Disabled = !has || blocked;
            c.Operate.TooltipText = blocked ? $"Player {op} operates it" : "";
            c.Cut.Disabled = !has;
        }
        string line = cams == null ? "" : $"On air: {air + 1} {CameraRig.Names[Math.Clamp(air, 0, CameraRig.Names.Length - 1)]} ({(cams.Manual ? "held" : "auto")}) · {cams.OnAirTechnique}";
        if (_camStatus.Text != line) _camStatus.Text = line;
    }

    // ---- the network tab -----------------------------------------------------------------------------

    private void BuildNetwork(VBoxContainer col)
    {
        Section(col, "Show input (this machine)");
        var input = Flow(col);
        Btn(input, "Art-Net", "Listen for Art-Net DMX from a lighting program on this network and drive the rig with it.", "/concert input artnet on|off", () => Toggle("artnet", ConcertService.Instance?.Input?.ArtNetOn == true));
        Btn(input, "sACN", "Listen for sACN (E1.31) DMX and drive the rig with it.", "/concert input sacn on|off", () => Toggle("sacn", ConcertService.Instance?.Input?.SacnOn == true));
        Btn(input, "OSC", "Listen for OSC cues (Chataigne, TouchDesigner) to run the show.", "/concert input osc on|off", () => Toggle("osc", ConcertService.Instance?.Input?.OscOn == true));
        Btn(input, "Export patch", "Write the rig's DMX patch (fixtures and channels) for your controller.", "/concert patch", () => Run("/concert patch"));
        _input = Text(col, "", UiTheme.FontSmall, UiTheme.TextDim);
        _input.AutowrapMode = TextServer.AutowrapMode.WordSmart;

        Section(col, "Video out");
        var video = Flow(col);
        Btn(video, "NDI out", "Send the program camera over NDI (OBS, vMix, Resolume see it); again to stop.", "/concert ndi", () => Run("/concert ndi"));

        // a rig from a lighting tool, or this one out to it (#941): the files in the rig folder, so a pad
        // or a VR hand picks one as easily as a mouse
        Section(col, "Rig (MVR)");
        var mvr = Flow(col);
        Btn(mvr, "Export MVR", "Write this rig, its GDTF files and the stage to the rig folder.", "/concert export", () => { Run("/concert export"); RefreshRigs(); });
        _rigFiles = new OptionButton { FocusMode = Control.FocusModeEnum.All, CustomMinimumSize = new Vector2(200, 36) };
        mvr.AddChild(_rigFiles);
        Btn(mvr, "Import", "Use the picked .mvr file as this set's rig (the server checks it).", "/concert import <file> [venue]", () =>
        {
            if (_rigFiles.Selected >= 0 && _rigFiles.GetItemText(_rigFiles.Selected) is { Length: > 0 } file && file != NoRig)
                Run($"/concert import {file}{(_withBuilding?.ButtonPressed == true ? " venue" : "")}");
        });
        _withBuilding = new CheckBox { Text = "Building", FocusMode = Control.FocusModeEnum.All, TooltipText = "Bring the file's building round the set, when it fits the venue" };
        mvr.AddChild(_withBuilding);
        Btn(mvr, "Own rig", "Go back to the venue's own rig, leaving the imported one.", "/concert import off", () => Run("/concert import off"));
        Btn(mvr, "Folder", "Open the rig folder on this machine (user://concert/mvr).", null, () =>
        {
            RefreshRigs();
            OS.ShellShowInFileManager(ConcertMvrTool.FolderPath);
        });

        // MVR-xchange (#960): the same rigs live with lighting tools on the LAN, a button each so a pad
        // or a VR hand drives it like the rest
        Section(col, "MVR-xchange");
        var xr = Flow(col);
        _xchangeOn = Btn(xr, "Xchange on", "Trade rigs live with grandMA3, Vectorworks, Capture on this network.", "/concert xchange on|off", () => Run(ConcertMvrTool.Station == null ? "/concert xchange on" : "/concert xchange off"));
        Btn(xr, "Commit rig", "Offer this set's rig to the other tools.", "/concert xchange commit", () => Run("/concert xchange commit"));
        _offers = new OptionButton { FocusMode = Control.FocusModeEnum.All, CustomMinimumSize = new Vector2(240, 36) };
        xr.AddChild(_offers);
        Btn(xr, "Pull", "Take the picked offered rig as this set's rig.", "/concert xchange pull <id>", () =>
        {
            if (_offers.Selected >= 0 && _offers.Selected < _offerIds.Count) Run($"/concert xchange pull {_offerIds[_offers.Selected]}");
        });
        _xchange = Text(col, "", UiTheme.FontSmall, UiTheme.TextDim);
        _xchange.AutowrapMode = TextServer.AutowrapMode.WordSmart;
    }

    /// <summary>
    /// A labelled 0..1 fader that cues <c>/concert cue &lt;cue&gt; &lt;value&gt;</c>: when a mouse drag ends,
    /// and at each step of a pad's or the keyboard's left/right (no drag then). Named by its cue.
    /// </summary>
    private HSlider Fader(Container row, string label, string cue, string what, string? command = null, Action<double>? local = null, double value = 1)
    {
        command ??= $"/concert cue {cue}";
        var box = UiKit.HBox(8);
        var name = UiKit.Text(label, UiTheme.FontSmall, UiTheme.TextDim);
        name.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        box.AddChild(name);
        var fader = new HSlider { Name = cue, MinValue = 0, MaxValue = 1, Step = 0.05, Value = value, CustomMinimumSize = new Vector2(180, 36), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, FocusMode = Control.FocusModeEnum.All };
        var shown = UiKit.Text(FormattableString.Invariant($"{value * 100:F0}%"), UiTheme.FontSmall, UiTheme.Text);
        shown.CustomMinimumSize = new Vector2(44, 0);
        shown.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        bool dragging = false;
        void Send() { if (local != null) local(fader.Value); else Run(FormattableString.Invariant($"{command} {fader.Value:F2}")); }
        fader.DragStarted += () => dragging = true;
        fader.DragEnded += changed => { dragging = false; if (changed) Send(); };
        fader.ValueChanged += v => { shown.Text = FormattableString.Invariant($"{v * 100:F0}%"); if (!dragging) Send(); };
        string info = Info(what, $"{command} <0..1>");
        fader.FocusEntered += () => { if (InputHints.Pad || XR.XrSession.Active) ShowBubble(fader, info); };
        fader.FocusExited += () => HideBubble(fader, force: true);
        box.AddChild(fader);
        box.AddChild(shown);
        box.AddChild(Marker(info));
        row.AddChild(box);
        return fader;
    }

    private Button _xchangeOn = null!;
    private Label _xchange = null!;
    private OptionButton _offers = null!;
    private readonly List<string> _offerIds = new();
    private string? _offersSeen;

    /// <summary>The station's offers in the picker, rebuilt only when they changed.</summary>
    private void RefreshXchange()
    {
        var x = ConcertMvrTool.Station;
        string toggle = x == null ? "Xchange on" : "Xchange off";
        if (_xchangeOn.Text != toggle) _xchangeOn.Text = toggle;
        string status = x == null ? "MVR-xchange off: on, it trades rigs with grandMA3, Vectorworks, Capture on this LAN (group Default; /concert xchange on <group>)."
            : ConcertMvrTool.XchangeStatus(0);
        if (_xchange.Text != status) _xchange.Text = status;
        var offers = x?.Offers() ?? Array.Empty<Mvr.MvrXchangeStation.Offer>();
        string seen = offers.Length == 0 ? "" : $"{offers.Length}|{offers[^1].Commit.FileUuid}";
        if (seen == _offersSeen) return;
        _offersSeen = seen;
        _offers.Clear();
        _offerIds.Clear();
        if (offers.Length == 0) _offers.AddItem("(nothing offered)");
        foreach (var o in offers)
        {
            _offers.AddItem(ConcertMvrTool.OfferLabel(o));
            _offerIds.Add(o.Commit.FileUuid);
        }
        _offers.Selected = offers.Length > 0 ? offers.Length - 1 : 0;
    }

    private OptionButton? _rigFiles;
    /// <summary>Import the file's building too, when it fits the venue (#980).</summary>
    private CheckBox? _withBuilding;
    private const string NoRig = "(no .mvr in the folder)";

    /// <summary>The rig folder's files in the picker, newest first.</summary>
    private void RefreshRigs()
    {
        if (_rigFiles == null) return;
        _rigFiles.Clear();
        var files = ConcertMvrTool.Files();
        if (files.Length == 0) _rigFiles.AddItem(NoRig);
        foreach (var f in files) _rigFiles.AddItem(System.IO.Path.GetFileName(f));
        _rigFiles.Selected = 0;
    }

    private void Run(string command) => _chat()?.Send(command);

    private void Toggle(string what, bool on) => Run($"/concert input {what} {(on ? "off" : "on")}");

    /// <summary>Tap tempo: the mean of the last taps' intervals, sent once there are four.</summary>
    private void Tap()
    {
        double now = RealClock.Now;
        if (_taps.Count > 0 && now - _taps[^1] > 2.0) _taps.Clear();
        _taps.Add(now);
        if (_taps.Count > 8) _taps.RemoveAt(0);
        if (_taps.Count < 4) return;
        double mean = (_taps[^1] - _taps[0]) / (_taps.Count - 1);
        Run(FormattableString.Invariant($"/concert cue bpm {60.0 / mean:F0}"));
    }

    // ---- open, close, refresh ------------------------------------------------------------------------

    /// <summary>Opens the screen on <paramref name="rig"/>; <paramref name="anywhere"/> (not at the console): no walk-away close.</summary>
    public void Open(ConcertRig rig, bool anywhere = false)
    {
        _rig = rig;
        _anywhere = anywhere;
        _stadium = rig.Event.Stadium.Name;
        _root.Visible = true;
        Fit();
        RefreshRigs();
        FollowLibrary();
        MouseCapture.Mode = Input.MouseModeEnum.Visible;
        UiFocus.Set(this, true);
        HoldProgram(CurrentTab == "cameras");
        Refresh();
        Callable.From(FocusPage).CallDeferred();
    }

    public void Close()
    {
        if (!IsOpen) return;
        HideBubble(null, force: true);
        HoldProgram(false);
        _root.Visible = false;
        UiFocus.Set(this, false);
        MouseCapture.Capture();
    }

    public override void _Process(double delta)
    {
        if (!IsOpen) return;
        // hosting a set builds the stadium's rig again: the screen follows the new one
        if (_rig != null && (!IsInstanceValid(_rig) || !_rig.IsInsideTree()) && _stadium != null
            && ConcertRig.Live.TryGetValue(_stadium, out var again) && IsInstanceValid(again) && again.IsInsideTree())
            _rig = again;
        if (_rig == null || !IsInstanceValid(_rig) || !_rig.IsInsideTree()
            || (!_anywhere && (_player() is not { } p || _rig.ToGlobal(_rig.Plan!.Desk).DistanceTo(p.GlobalPosition) > WalkAway)))
        {
            Close();
            return;
        }
        // the status four times a second: text only on change, not per frame
        if (RealClock.Now - _statusAt > 0.25) Refresh();
    }

    private void Refresh()
    {
        _statusAt = RealClock.Now;
        if (_rig == null) return;
        var e = _rig.Event;
        var svc = ConcertService.Instance;
        int stadium = Array.IndexOf(Terrain.Stadiums.StadiumCatalog.All, e.Stadium);
        long op = svc?.OperatorOf(stadium) ?? 0;
        string who = op == 0 ? "tonight's show (nobody hosts it)" : svc!.IsOperator(stadium) ? "you run it" : $"run by player {op}";
        var song = _rig.Music.Song;
        string title = $"{e.Artist} — {e.Tour}";
        if (_title.Text != title) _title.Text = title;
        string music = song != null ? FormattableString.Invariant($"♪ {song.Title} · {song.Bpm:F0} bpm") : "no music: made-up songs";
        string status = FormattableString.Invariant($"{e.Genre}, {e.Layout}, set {e.Seed} · {who} · {music} · {_rig.Desk.Section} · beat {_rig.Desk.Beat:F0}{(_rig.ExternalLive ? " · EXTERNAL DMX LIVE" : "")}");
        if (_status.Text != status) _status.Text = status;
        string note = (_anywhere ? $"Opened from anywhere, on {e.Stadium.Name}'s show. " : "At the console. ")
            + "Every button sends the /concert command shown in its (i) bubble, so the server decides who may.";
        if (_hostNote.Text != note) _hostNote.Text = note;
        var input = svc?.Input;
        string inp = input == null ? "Off. Turn a protocol on, then point Chataigne or TouchDesigner at this machine."
            : $"Art-Net {(input.ArtNetOn ? $"on ({input.ArtNetPackets})" : "off")} · sACN {(input.SacnOn ? $"on ({input.SacnPackets})" : "off")} · OSC {(input.OscOn ? $"on ({input.OscPackets})" : "off")}";
        if (_input.Text != inp) _input.Text = inp;
        if (CurrentTab == "network") RefreshXchange();
        if (CurrentTab == "cameras") RefreshCameras();
        if (CurrentTab == "music") RefreshMusic();
        if (CurrentTab == "tracking") RefreshTracking();
        string hint = InputHints.Format("{ui_accept} press · {ui_cancel} close") + (InputHints.Pad ? " · LB / RB tabs" : " · PgUp / PgDn tabs");
        if (_hint.Text != hint) _hint.Text = hint;
    }

    /// <summary>Esc / pad B closes; LB / RB and PgUp / PgDn step the tabs (not Q / E: E is the console's key).</summary>
    public override void _UnhandledInput(InputEvent ev)
    {
        if (!IsOpen) return;
        if (ev.IsActionPressed("ui_cancel") || ev.IsActionPressed(PlayerInput.Menu))
        {
            Close();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (!ev.IsPressed() || ev.IsEcho()) return;
        int step = ev switch
        {
            InputEventJoypadButton { ButtonIndex: JoyButton.LeftShoulder } => -1,
            InputEventJoypadButton { ButtonIndex: JoyButton.RightShoulder } => 1,
            InputEventKey { PhysicalKeycode: Key.Pageup } => -1,
            InputEventKey { PhysicalKeycode: Key.Pagedown } => 1,
            _ => 0,
        };
        if (step == 0) return;
        int next = (_current + step + _tabs.Count) % _tabs.Count;
        ShowTab(next);
        FocusPage();
        GetViewport().SetInputAsHandled();
    }
}
