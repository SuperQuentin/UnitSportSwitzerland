using Godot;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Ui;

namespace UnitSport.Concert;

/// <summary>
/// The concert management screen (#885, reworked #2060 and #3126). Opened at the front-of-house console (E; pad Y; in VR Y,
/// or reach out and grip it), or anywhere with <c>/concert desk</c> or the quick menu's "Concert desk" wedge (no walk-away
/// close then). A header (artist and tour, who runs the show, the tabs, Close), a banner while this player does not run it,
/// three tabs and a music bar that is always there (<c>.Bar.cs</c>):
/// <b>Songs</b> (the server's library beside tonight's set, a new song; <c>.Songs.cs</c>, <c>.NewSong.cs</c>), <b>Live</b>
/// (mood, effects, lights, the big screens, the cameras; <c>.Live.cs</c>), a song's tracking page in place of the library
/// (<c>.Track.cs</c>) and <b>Setup</b> (the show, the singer's moves, the
/// stage rig, lighting programs, video out, timing; <c>.Setup.cs</c>, <c>.Tracking.cs</c>).
/// Every button is a <c>/concert</c> command through the chat, so the server decides who may, online or off; what this
/// player may not use is greyed, with the reason and the command in its tooltip. A CanvasLayer, so VR shows it on its
/// panel (<c>XR/XrUi</c>); the pad moves through its buttons.
/// </summary>
public partial class ConcertDeskUi : CanvasLayer
{
    public static ConcertDeskUi? Instance { get; private set; }

    /// <summary>How near the console a player must stand to open it, and walks away from it.</summary>
    public const float Reach = 4.5f, WalkAway = 7f;

    /// <summary>The tabs: id, title.</summary>
    public static readonly (string Id, string Title)[] TabList = { ("songs", "Songs"), ("live", "Live"), ("setup", "Setup") };

    private static string _lastTab = "songs";
    private const int Gutter = 16, MaxWidth = 1120, MaxHeight = 800, NarrowWidth = 760;

    private readonly Func<FootPlayer?> _player;
    private readonly Func<ChatManager?> _chat;
    private Control _root = null!;
    private PanelContainer _panel = null!, _banner = null!;
    private ScrollContainer _scroll = null!;
    private readonly List<(string Id, Button Tab, Control Page)> _tabs = new();
    private int _current;
    private Label _title = null!, _who = null!, _bannerTitle = null!, _bannerText = null!, _hint = null!;
    private Button _hostButton = null!;
    private ConcertRig? _rig;
    private string? _stadium;
    private bool _anywhere, _narrow;
    private double _statusAt;
    private bool _progHeld;

    public bool IsOpen => _root.Visible;
    /// <summary>The tab in front (checks).</summary>
    public string CurrentTab => _tabs[_current].Id;
    /// <summary>The panel's rectangle and whether its page scrolls (checks).</summary>
    public Rect2 PanelRect => _panel.GetGlobalRect();
    public Vector2 ViewSize => _root.Size;
    public bool Scrolls => _scroll.GetVScrollBar().MaxValue > _scroll.GetVScrollBar().Page + 1;
    /// <summary>For <c>--concertdeskcheck</c>: the panel no wider than this, to see a phone's one-column layout.</summary>
    internal float WidthLimit
    {
        set { _widthLimit = value; Fit(); }
    }
    private float _widthLimit = MaxWidth;
    /// <summary>For <c>--concertdeskcheck</c>: the desk as a player who is neither admin nor runs the show sees it.</summary>
    internal bool Guest;
    /// <summary>The Setup section in front (checks).</summary>
    internal string CurrentSection => _lastSection;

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

        col.AddChild(Header());
        col.AddChild(_banner = Banner());

        // the pages in one scroll, which scrolls only when a page is taller than the window; Songs' two lists scroll inside it
        _scroll = new ScrollContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true,
        };
        col.AddChild(_scroll);
        var stack = UiKit.VBox(0);
        stack.SizeFlagsHorizontal = stack.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        _scroll.AddChild(stack);
        foreach (var (id, _) in TabList)
        {
            var page = UiKit.VBox(8);
            page.SizeFlagsHorizontal = page.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
            page.Visible = false;
            stack.AddChild(page);
            int i = _tabs.FindIndex(t => t.Id == id);
            _tabs[i] = (id, _tabs[i].Tab, page);
        }

        col.AddChild(BuildBar());
        BuildSongs(Page("songs"));
        BuildLive(Page("live"));
        BuildSetup(Page("setup"));

        _hint = UiKit.Text("", UiTheme.FontTiny, UiTheme.TextFaint);
        col.AddChild(_hint);
        BuildMixPanel();

        _root.Resized += Fit;
        Fit();
        SelectTab(_lastTab);
    }

    private VBoxContainer Page(string id) => (VBoxContainer)_tabs.First(t => t.Id == id).Page;

    private Control Header()
    {
        var head = UiKit.HBox(16);
        var names = UiKit.VBox(0);
        names.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        head.AddChild(names);
        _title = Clipped(UiKit.Text("", UiTheme.FontHeading, bold: true));
        names.AddChild(_title);
        _who = Clipped(UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim));
        names.AddChild(_who);

        var tabs = UiKit.HBox(4);
        tabs.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        head.AddChild(tabs);
        foreach (var (id, title) in TabList)
        {
            // LB / RB / PgUp / PgDn and the mouse switch tabs: the pad focus ring is only ever on a control of the page
            var b = UiKit.Chip("tab_" + id, title, InputHints.Format("PgUp / PgDn", InputDevice.KeyboardMouse), UiTheme.FontBody);
            b.FocusMode = Control.FocusModeEnum.None;
            b.SizeFlagsHorizontal = Control.SizeFlags.Fill;
            b.AddThemeStyleboxOverride("normal", UiKit.Box(Colors.Transparent));
            int index = _tabs.Count;
            b.Pressed += () => ShowTab(index);
            tabs.AddChild(b);
            _tabs.Add((id, b, null!));
        }

        var right = UiKit.HBox(0);
        right.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        right.Alignment = BoxContainer.AlignmentMode.End;
        var close = UiKit.IconButton(Icons.Close, InputHints.Format("Close ({ui_cancel})", InputDevice.KeyboardMouse), 44);
        close.Name = "close";
        close.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        close.Pressed += Close;
        right.AddChild(close);
        head.AddChild(right);
        return head;
    }

    private PanelContainer Banner()
    {
        var banner = new PanelContainer { Name = "banner", Visible = false };
        banner.AddThemeStyleboxOverride("panel", UiKit.Box(new Color(UiTheme.Story, 0.16f)));
        var line = UiKit.HBox(16);
        banner.AddChild(line);
        var words = UiKit.VBox(0);
        words.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        words.Alignment = BoxContainer.AlignmentMode.Center;
        line.AddChild(words);
        _bannerTitle = UiKit.Text("", UiTheme.FontBody, bold: true);
        words.AddChild(_bannerTitle);
        _bannerText = UiKit.Text("", UiTheme.FontSmall, wrap: true);
        words.AddChild(_bannerText);
        _hostButton = UiKit.Button("Run this show", primary: true);
        _hostButton.Name = "host";
        _hostButton.TooltipText = Tip("Make this show yours to run, as it is tonight (its seed).", "/concert host <seed>");
        _hostButton.CustomMinimumSize = new Vector2(0, UiKit.Touch(44, 48));
        _hostButton.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        _hostButton.Pressed += () => Run($"/concert host {_rig?.Event.Seed}");
        line.AddChild(_hostButton);
        return banner;
    }

    /// <summary>The panel fills the window's visible rect less a gutter (a phone's safe area too), up to a comfortable size.</summary>
    private void Fit()
    {
        var vp = _root.Size;
        var area = new Rect2(Vector2.Zero, vp).Grow(-Gutter);
        if (Platform.IsTouch) area = area.Intersection(TouchControls.MeasureScreen(GetViewport(), vp).Safe);
        float w = Mathf.Max(Mathf.Min(area.Size.X, Mathf.Min(MaxWidth, _widthLimit)), 200), h = Mathf.Max(Mathf.Min(area.Size.Y, MaxHeight), 200);
        Narrow(w < NarrowWidth);
        _panel.Size = new Vector2(w, h);
        _panel.Position = (area.Position + (area.Size - new Vector2(w, h)) / 2).Floor();
    }

    /// <summary>A phone's or a narrow window's layout: one column where there are two.</summary>
    private void Narrow(bool narrow)
    {
        if (narrow == _narrow) return;
        _narrow = narrow;
        NarrowBar();
        NarrowSongs();
        _liveColumns.Vertical = narrow;
        NarrowSetup();
    }

    // ---- tabs ----------------------------------------------------------------------------------------

    /// <summary>Shows a tab by id (<see cref="TabList"/>), a Setup section by its id, or where a tab of the seven before #3126 went.</summary>
    public void SelectTab(string id)
    {
        var (tab, section) = id switch
        {
            "music" => ("songs", null),
            "lights" or "effects" or "cameras" => ("live", null),
            "tracking" => ("setup", "moves"),
            "network" => ("setup", "prog"),
            "show" or "moves" or "rig" or "prog" or "video" or "time" => ("setup", id),
            _ => (id, (string?)null),
        };
        if (section != null) ShowSetup(section);
        int i = _tabs.FindIndex(t => t.Id == tab);
        ShowTab(i >= 0 ? i : 0);
    }

    private void ShowTab(int index)
    {
        _current = Mathf.Clamp(index, 0, _tabs.Count - 1);
        for (int i = 0; i < _tabs.Count; i++)
        {
            _tabs[i].Page.Visible = i == _current;
            Lit(_tabs[i].Tab, i == _current);
        }
        _lastTab = _tabs[_current].Id;
        _scroll.ScrollVertical = 0;
        HoldProgram(IsOpen && CurrentTab == "live");
        if (IsOpen) Refresh();
    }

    /// <summary>The pad's focus on the first control of the page in front.</summary>
    private void FocusPage() => _tabs[_current].Page.FindNextValidFocus()?.GrabFocus();

    // ---- building blocks -----------------------------------------------------------------------------

    private static Label Clipped(Label l)
    {
        l.ClipText = true;
        l.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        l.MouseFilter = Control.MouseFilterEnum.Pass;   // the whole of a long one, in its tooltip
        return l;
    }

    private static Label Heading(string text) => UiKit.Text(text, UiTheme.FontBody, bold: true);

    /// <summary>What a control does and the <c>/concert</c> line it sends, for its tooltip; null: a local action.</summary>
    private static string Tip(string what, string? command) => command == null ? what : $"{what}\n{command}";

    /// <summary>A desk button: a chip with what it does in its tooltip. <paramref name="toggle"/> marks one that shows a state (<see cref="Lit"/>).</summary>
    private Button Btn(Container to, string name, string text, string what, string? command, Action pressed, bool toggle = false)
    {
        var b = UiKit.Chip(name, text, Tip(what, command), UiTheme.FontBody, toggle);
        b.Pressed += pressed;
        to.AddChild(b);
        return b;
    }

    private readonly HashSet<Button> _lit = new();
    private const int LeftPad = 12;

    /// <summary>A chip whose words start at the left: off its edge.</summary>
    private static void AlignLeft(Button b)
    {
        b.Alignment = HorizontalAlignment.Left;
        foreach (string state in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled", "focus" })
        {
            if (b.GetThemeStylebox(state).Duplicate() is not StyleBoxFlat box) continue;
            box.ContentMarginLeft = LeftPad;
            b.AddThemeStyleboxOverride(state, box);
        }
    }

    /// <summary>Shows a button as the choice in force, also while it is greyed.</summary>
    private void Lit(Button b, bool on)
    {
        b.SetPressedNoSignal(on);
        if (on == _lit.Contains(b)) return;
        if (on) _lit.Add(b);
        else _lit.Remove(b);
        var box = on ? UiKit.SelectedBox : UiKit.Box(new Color(1, 1, 1, 0.02f), h: 4);
        if (b.Alignment == HorizontalAlignment.Left) box.ContentMarginLeft = LeftPad;
        b.AddThemeStyleboxOverride("disabled", box);
        b.AddThemeColorOverride("font_disabled_color", on ? UiTheme.Amber : UiTheme.TextFaint);
    }

    /// <summary>For <c>--concertdeskcheck</c>: set, the desk's commands land here and nothing is sent.</summary>
    internal List<string>? Captured;

    /// <summary>A button, or Run's next refresh sees a state at once.</summary>
    private void Run(string command)
    {
        if (Captured != null) Captured.Add(command);
        else _chat()?.Send(command);
        _statusAt = 0;
    }

    private static void Put(Label l, string text) { if (l.Text != text) l.Text = text; }
    private static void Put(Button b, string text) { if (b.Text != text) b.Text = text; }

    private static string Clock(double s) => s < 0 ? "0:00" : $"{(int)s / 60}:{(int)s % 60:00}";
    private static string Hour(float h) => $"{(int)h:00}:{(int)Math.Round(h % 1 * 60):00}";

    /// <summary>A fader that sends when a mouse drag ends, and at each step of a pad's or the keyboard's left / right (no drag then).</summary>
    private static void OnFader(HSlider fader, Action send)
    {
        bool dragging = false;
        fader.DragStarted += () => dragging = true;
        fader.DragEnded += changed => { dragging = false; if (changed) send(); };
        fader.ValueChanged += _ => { if (!dragging) send(); };
    }

    /// <summary>A fader's value from the state, without sending it back: only while nobody holds it.</summary>
    private static void SetFader(HSlider fader, double value)
    {
        if (fader.HasFocus() || Math.Abs(fader.Value - value) < 0.001) return;
        fader.SetValueNoSignal(value);
    }

    // ---- who may -------------------------------------------------------------------------------------

    /// <summary>
    /// What a control needs: <c>/concert song</c>'s permission (the operator, an admin, offline), a cue's (the operator of
    /// a hosted set) or hosting's (an admin, offline). The server's rules (<see cref="ConcertService.ServeSong"/>,
    /// <c>Command</c>), read here only to grey what would be refused.
    /// </summary>
    private enum Need { None, Songs, Cue, Host }

    private bool _mayCue, _maySongs, _mayHost, _held;

    private sealed class Gated
    {
        public required Control Control;
        public Need Need;
        /// <summary>Another reason it cannot be used now, or null.</summary>
        public Func<string?>? Also;
        public required string Tip;
        public string? Why;
    }

    private readonly List<Gated> _gated = new(), _rowGates = new();

    private void Gate(Control c, Need need, Func<string?>? also = null, List<Gated>? into = null) =>
        (into ?? _gated).Add(new Gated { Control = c, Need = need, Also = also, Tip = c.TooltipText });

    private string? Refusal(Need need) => need switch
    {
        Need.Songs when !_maySongs => "Only who runs the show or an admin changes the songs.",
        Need.Cue when !_mayCue => _held ? "Only who runs the show does this." : "Run this show first.",
        Need.Host when !_mayHost => "Only an admin runs a show.",
        _ => null,
    };

    private void ApplyGates(List<Gated> gates)
    {
        foreach (var g in gates)
        {
            string? why = Refusal(g.Need) ?? g.Also?.Invoke();
            if (why == g.Why) continue;
            g.Why = why;
            bool held = g.Control.HasFocus();
            g.Control.TooltipText = why == null ? g.Tip : $"{why}\n{g.Tip}";
            if (g.Control is BaseButton b) UiKit.Usable(b, why == null);
            else if (g.Control is HSlider s)
            {
                s.Editable = why == null;
                s.FocusMode = why == null ? Control.FocusModeEnum.All : Control.FocusModeEnum.None;
                s.Modulate = why == null ? Colors.White : new Color(1, 1, 1, 0.5f);
            }
            // greyed under the pad's focus: on to the next, never to nothing
            if (held && why != null) g.Control.FindNextValidFocus()?.GrabFocus();
        }
    }

    private int Stadium => _rig == null ? -1 : Array.IndexOf(Terrain.Stadiums.StadiumCatalog.All, _rig.Event.Stadium);

    // ---- open, close, refresh ------------------------------------------------------------------------

    /// <summary>Opens the screen on <paramref name="rig"/>; <paramref name="anywhere"/> (not at the console): no walk-away close.</summary>
    public void Open(ConcertRig rig, bool anywhere = false)
    {
        _rig = rig;
        _anywhere = anywhere;
        _stadium = rig.Event.Stadium.Name;
        _root.Visible = true;
        _film.SetPressedNoSignal(false);
        _mix.SetPressedNoSignal(false);
        _mixPanel.Visible = false;
        ResetTrack();
        Fit();
        RefreshRigs();
        FollowLibrary();
        MouseCapture.Mode = Input.MouseModeEnum.Visible;
        UiFocus.Set(this, true);
        HoldProgram(CurrentTab == "live");
        Refresh();
        Callable.From(FocusPage).CallDeferred();
    }

    public void Close()
    {
        if (!IsOpen) return;
        HoldProgram(false);
        ResetTrack();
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
        // the state four times a second: text only on change, not per frame
        if (RealClock.Now - _statusAt > 0.25) Refresh();
    }

    private void Refresh()
    {
        _statusAt = RealClock.Now;
        if (_rig == null || !IsInstanceValid(_rig) || !_rig.IsInsideTree()) return;
        var e = _rig.Event;
        var svc = ConcertService.Instance;
        int stadium = Stadium;
        long op = svc?.OperatorOf(stadium) ?? 0;
        bool offline = !NetLink.Online(this) && !Guest;
        _held = svc?.SeedFor(stadium) != null && op != 0;
        _mayCue = _held && svc!.IsMe(op) && !Guest;
        _mayHost = !Guest && (offline || Permissions.IsAdmin);
        _maySongs = _mayHost || _mayCue;

        string runner = !_held ? "" : _chat()?.TagNames.GetValueOrDefault(op) is { Length: > 0 } name ? name : $"Player {op}";
        string who = !_held ? "Nobody runs this show" : _mayCue ? "You run this show" : $"{runner} runs this show";
        if (_rig.ExternalLive) who += " · external DMX live";
        Put(_title, $"{e.Artist} — {e.Tour}");
        _title.TooltipText = _title.Text;
        Put(_who, who);

        bool onBanner = _hostButton.HasFocus();
        _banner.Visible = !_mayCue;
        if (onBanner && _mayCue) Callable.From(FocusPage).CallDeferred();
        if (!_mayCue)
        {
            Put(_bannerTitle, _held ? $"{runner} runs this show" : "This show plays by itself");
            Put(_bannerText, "You can film, record and set your own volume. "
                + (!_mayHost ? "An admin can run it to change the songs, lights and cameras."
                    : _held ? "You can change the songs; the lights and cameras are theirs until they give it back."
                    : "Run it to change the lights and cameras."));
            _hostButton.Visible = _mayHost;
            UiKit.Usable(_hostButton, !_held);
        }

        RefreshBar();
        switch (CurrentTab)
        {
            case "songs": RefreshSongs(); break;
            case "live": RefreshLive(); break;
            default: RefreshSetup(); break;
        }
        ApplyGates(_gated);
        ApplyGates(_rowGates);

        // the mouse's keys are in the tooltips; a pad or a headset gets its line
        _hint.Visible = InputHints.Pad || InputHints.Vr;
        if (_hint.Visible) Put(_hint, InputHints.Format("{ui_accept} press · {ui_cancel} back") + (InputHints.Pad ? " · LB / RB tabs" : ""));
    }

    /// <summary>Back from what was opened on the page (the mix, a tracking page, New song, an open song, all effects); false when nothing is.</summary>
    private bool Back()
    {
        if (_mixPanel.Visible)
        {
            _mix.ButtonPressed = false;
            _mix.GrabFocus();
            return true;
        }
        if (CurrentTab == "songs") return BackSongs();
        if (CurrentTab == "live" && _allFx.ButtonPressed)
        {
            _allFx.ButtonPressed = false;
            _allFx.GrabFocus();
            return true;
        }
        return false;
    }

    /// <summary>Esc / pad B goes back, then closes; LB / RB and PgUp / PgDn step the tabs (not Q / E: E is the console's key).</summary>
    public override void _UnhandledInput(InputEvent ev)
    {
        if (!IsOpen) return;
        if (ev.IsActionPressed("ui_cancel") || ev.IsActionPressed(PlayerInput.Menu))
        {
            if (!Back()) Close();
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
        ShowTab((_current + step + _tabs.Count) % _tabs.Count);
        FocusPage();
        GetViewport().SetInputAsHandled();
    }
}
