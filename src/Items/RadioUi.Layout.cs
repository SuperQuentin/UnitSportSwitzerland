using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Audio.Cd.Lyrics;
using UnitSport.Audio.Live;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Ui;

namespace UnitSport.Items;

/// <summary>
/// What the radio's panel looks like (#3126): built once, then only its texts and states follow
/// <c>Now()</c>, and the list is rebuilt when the library, the search or the filter changes.
/// </summary>
public partial class RadioUi
{
    private const float PanelWidth = 408, Gutter = 16;
    /// <summary>A row's badges (104) and duration (40), over the row's right end so they line up.</summary>
    private const float RowDetails = 152, TimeWidth = 40;
    private const int FilterAll = 0, FilterShared = 1, FilterMine = 2, FilterStations = 3;

    private PanelContainer _panel = null!;
    private ScrollContainer _outer = null!, _scroll = null!;
    private Label _title = null!, _subtitle = null!;
    private Label _nowTitle = null!, _nowFacts = null!, _time = null!, _fixedVolume = null!, _volumeLabel = null!;
    private Control _card = null!, _seekRow = null!, _mixRow = null!, _modeRow = null!, _banner = null!;
    /// <summary>Where the song is, and a scrubber (#734): drag or click it to move through the song, for everyone.</summary>
    private HSlider _bar = null!, _volume = null!, _voice = null!, _music = null!;
    private bool _scrubbing;
    private Button _pick = null!, _prev = null!, _playStop = null!, _next = null!, _mix = null!, _add = null!;
    private readonly Button[] _modes = new Button[4], _filters = new Button[4];
    private LineEdit _search = null!, _link = null!;
    private Control _addForm = null!, _statusBox = null!;
    private Button _everyone = null!, _mine = null!;
    private Label _addNote = null!, _status = null!, _mineNote = null!, _footer = null!;
    private ProgressBar _burnBar = null!;
    private VBoxContainer _rows = null!;
    private int _filter = FilterAll;

    // what is on screen, so a tick that changes nothing sets (and formats) nothing
    private (int Cd, int Station, RadioMode Mode, bool Locked, int Second, int Footer) _shown;
    /// <summary>Probe only (<see cref="Preview"/>): pictures of the passenger's, the church's and the mixing panel offline.</summary>
    private bool _previewPassenger, _previewStems, _preview;

    private static readonly StyleBoxEmpty NoBox = new();

    private static StyleBoxFlat Box(Color bg, Color? border = null, int width = 0, int h = 8) => UiTheme.Flat(bg, 8, h, 8, border, width);

    private static StyleBoxFlat SelectedBox => Box(new Color(UiTheme.Amber, 0.16f), UiTheme.Amber, 1, 4);
    private static StyleBoxFlat PlainBox => Box(new Color(1, 1, 1, 0.045f), h: 4);

    // ---- building ---------------------------------------------------------------------------

    private void Build()
    {
        _panel = new PanelContainer { Name = "panel", Visible = false, Theme = UiTheme.Get() };
        _panel.AddThemeStyleboxOverride("panel", UiTheme.GlassPanel(0.95f, 12, 16));
        AddChild(_panel);
        // on a screen too short for all of it (a phone), the whole panel scrolls; else only the list
        _outer = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        _panel.AddChild(_outer);
        var box = UiKit.VBox(8);
        box.SizeFlagsHorizontal = box.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        _outer.AddChild(box);

        box.AddChild(Header());
        box.AddChild(_card = SongCard());

        var banner = new PanelContainer { Visible = false };
        banner.AddThemeStyleboxOverride("panel", Box(new Color(UiTheme.Story, 0.16f)));
        banner.AddChild(UiKit.Text("Only the driver changes the music.", wrap: true));
        box.AddChild(_banner = banner);

        var search = UiKit.HBox(8);
        box.AddChild(search);
        _search = new LineEdit
        {
            Name = "search",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, UiKit.Touch(44, 48)),
            ClearButtonEnabled = true,
            RightIcon = Icons.Search,
            MaxLength = 80,
            TooltipText = "Search the list by title ( / )",
        };
        _search.TextChanged += _ => { _scroll.ScrollVertical = 0; Rebuild(); };
        _search.TextSubmitted += _ => PressFirstRow();
        search.AddChild(_search);
        _add = Toggle("add_song", "Song", "Add a song from a link or a file of yours", UiTheme.FontBody);
        _add.Icon = Icons.Plus;
        _add.SizeFlagsHorizontal = Control.SizeFlags.Fill;
        _add.CustomMinimumSize = new Vector2(0, UiKit.Touch(44, 48));   // as wide as its icon and word
        _add.AddThemeStyleboxOverride("normal", Box(new Color(1, 1, 1, 0.045f), h: 16));
        _add.AddThemeStyleboxOverride("hover", Box(new Color(1, 1, 1, 0.09f), h: 16));
        foreach (string state in new[] { "pressed", "hover_pressed" })
            _add.AddThemeStyleboxOverride(state, Box(new Color(UiTheme.Amber, 0.16f), UiTheme.Amber, 1, 16));
        _add.Toggled += on => _addForm.Visible = on;
        search.AddChild(_add);

        box.AddChild(_addForm = AddForm());
        box.AddChild(_statusBox = StatusCard());

        var filters = UiKit.HBox(4);
        box.AddChild(filters);
        var group = new ButtonGroup();
        string[] names = { "All", "Shared", "Mine", "Stations" };
        string[] tips = { "Every song", "The server's songs: everyone near hears them", "The songs on this computer: only you hear them", "Live radio stations" };
        for (int i = 0; i < names.Length; i++)
        {
            int filter = i;
            var b = Toggle("filter_" + names[i].ToLowerInvariant(), names[i], tips[i]);
            b.ButtonGroup = group;
            b.Pressed += () => { if (_filter == filter) return; _filter = filter; _scroll.ScrollVertical = 0; Rebuild(); };   // before: Rebuild puts the scroll back
            filters.AddChild(_filters[i] = b);
        }
        _mineNote = UiKit.Text("On this computer: only you hear these.", UiTheme.FontSmall, UiTheme.TextDim, wrap: true);
        box.AddChild(_mineNote);

        _scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 96),
            FollowFocus = true,
        };
        _rows = UiKit.VBox(4);
        _rows.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _scroll.AddChild(_rows);
        box.AddChild(_scroll);

        _footer = UiKit.Text("", UiTheme.FontTiny, UiTheme.TextFaint, align: HorizontalAlignment.Center);
        _footer.ClipText = true;
        box.AddChild(_footer);
    }

    private Control Header()
    {
        var header = UiKit.HBox(8);
        var titles = UiKit.VBox(0);
        titles.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        header.AddChild(titles);
        _title = UiKit.Text("Radio", UiTheme.FontHeading, bold: true);
        titles.AddChild(_title);
        _subtitle = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim, wrap: true);
        titles.AddChild(_subtitle);
        _pick = UiKit.Button("Pick up");
        _pick.Name = "pick_up";
        _pick.TooltipText = "Pick the radio up: it carries on playing in your hand";
        _pick.CustomMinimumSize = new Vector2(0, UiKit.Touch(44, 48));
        _pick.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        _pick.Pressed += PickUp;
        header.AddChild(_pick);
        var close = UiKit.IconButton(Icons.Close, InputHints.Format("Close ({menu})", InputDevice.KeyboardMouse), 44);
        close.Name = "close";
        close.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        close.Pressed += Close;
        header.AddChild(close);
        return header;
    }

    private Control SongCard()
    {
        var card = UiKit.VBox(8);
        _nowTitle = UiKit.Text("", UiTheme.FontBody + 3, bold: true);
        _nowTitle.ClipText = true;
        _nowTitle.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _nowTitle.MouseFilter = Control.MouseFilterEnum.Pass;   // the whole title of a long one, in its tooltip
        card.AddChild(_nowTitle);
        _nowFacts = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim, wrap: true);
        card.AddChild(_nowFacts);

        var seek = UiKit.HBox(8);
        card.AddChild(_seekRow = seek);
        _bar = Fader("seek", "Drag to move through the song", 0.001);
        _bar.DragStarted += () => _scrubbing = true;
        _bar.DragEnded += changed => { _scrubbing = false; if (changed) Scrub((float)_bar.Value); };
        _bar.ValueChanged += v => { if (!_scrubbing) Scrub((float)v); };
        seek.AddChild(_bar);
        _time = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim, align: HorizontalAlignment.Right);
        _time.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        seek.AddChild(_time);

        var keys = UiKit.HBox(8);
        card.AddChild(keys);
        _prev = IconKey("prev", Icons.SkipBack, "Previous song or station");
        _prev.Pressed += () => Skip(-1);
        keys.AddChild(_prev);
        _playStop = IconKey("play_stop", Icons.Play, "Play");
        foreach (var (state, bg) in new[] { ("normal", UiTheme.Amber), ("hover", UiTheme.Amber.Lightened(0.12f)), ("pressed", UiTheme.Amber.Darkened(0.1f)), ("disabled", new Color(UiTheme.Amber, 0.35f)) })
            _playStop.AddThemeStyleboxOverride(state, Box(bg));
        _playStop.AddThemeStyleboxOverride("focus", Box(Colors.Transparent, Colors.White, 2));
        foreach (string c in new[] { "icon_normal_color", "icon_hover_color", "icon_pressed_color", "icon_hover_pressed_color", "icon_focus_color" })
            _playStop.AddThemeColorOverride(c, new Color(UiTheme.Glass, 1));
        _playStop.Pressed += PlayStop;
        keys.AddChild(_playStop);
        _next = IconKey("next", Icons.SkipForward, "Next song or station");
        _next.Pressed += () => Skip(1);
        keys.AddChild(_next);

        // the radio's own volume (#734), for everyone
        _volumeLabel = UiKit.Text("Volume", UiTheme.FontSmall, UiTheme.TextDim);
        _volumeLabel.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        keys.AddChild(_volumeLabel);
        _volume = Fader("volume", "", 0.05);
        _volume.ValueChanged += v => { SetRadioVolume((float)v); VolumeTip((float)v); };
        keys.AddChild(_volume);
        _fixedVolume = UiKit.Text("Fixed volume in the church", UiTheme.FontSmall, UiTheme.TextDim);
        _fixedVolume.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _fixedVolume.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        keys.AddChild(_fixedVolume);
        _mix = Toggle("mix", "Mix", "", UiTheme.FontBody);
        _mix.SizeFlagsHorizontal = Control.SizeFlags.Fill;
        _mix.CustomMinimumSize = new Vector2(UiKit.Touch(44, 48), UiKit.Touch(44, 48));
        _mix.Toggled += _ => UpdateMix();
        keys.AddChild(_mix);

        // the mix (#1153): the voice and the band of a CD whose stems were burnt with it
        var mix = UiKit.HBox(8);
        card.AddChild(_mixRow = mix);
        mix.AddChild(Centred("Voice"));
        mix.AddChild(_voice = Fader("voice", "", 0.05));
        mix.AddChild(Centred("Band"));
        mix.AddChild(_music = Fader("band", "", 0.05));
        _voice.ValueChanged += _ => SetMix();
        _music.ValueChanged += _ => SetMix();

        var modes = UiKit.HBox(4);
        card.AddChild(_modeRow = modes);
        var label = Centred("At the end");
        label.CustomMinimumSize = new Vector2(72, 0);
        modes.AddChild(label);
        string[] words = { "Stop", "Repeat", "Next", "Shuffle" };
        for (int i = 0; i < words.Length; i++)
        {
            var mode = (RadioMode)i;
            var b = Toggle(ModeButton(mode), words[i], "At the end of a song: " + RadioQueue.Label(mode));
            b.Pressed += () => { SetMode(mode); UpdateNow(); };
            modes.AddChild(_modes[i] = b);
        }
        return UiKit.Card(card, 0.6f, 8);
    }

    private Control AddForm()
    {
        var form = UiKit.VBox(8);

        var from = UiKit.HBox(8);
        form.AddChild(from);
        _link = new LineEdit
        {
            Name = "link",
            PlaceholderText = "YouTube link",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, UiKit.Touch(44, 48)),
            MaxLength = 300,
        };
        _link.TextSubmitted += _ => Burn();
        from.AddChild(_link);
        var paste = UiKit.Button("Paste");
        paste.Name = "paste";
        paste.TooltipText = "Put the link you copied in the field";
        paste.CustomMinimumSize = new Vector2(0, UiKit.Touch(44, 48));
        paste.Pressed += () => _link.Text = Concert.ConcertDeskUi.FirstLine(DisplayServer.ClipboardGet());
        from.AddChild(paste);
        // a file of the player's own (#736): burnt here for "only me" or offline, else uploaded and virus-scanned
        var file = UiKit.Button("File…");
        file.Name = "file";
        file.TooltipText = "A song from your computer (" + string.Join(" ", CdUpload.Extensions)
            + $", up to {CdUpload.MaxBytes / (1024 * 1024)} MB). Online, the server checks it for viruses first.";
        file.CustomMinimumSize = paste.CustomMinimumSize;
        file.Pressed += PickFile;
        from.AddChild(file);

        var who = UiKit.HBox(8);
        form.AddChild(who);
        var group = new ButtonGroup();
        _everyone = Toggle("everyone", "Everyone", "Add it to the server's songs", UiTheme.FontBody);
        _mine = Toggle("only_me", "Only me", "Keep it on this computer, in your own list", UiTheme.FontBody);
        foreach (var b in new[] { _everyone, _mine })
        {
            b.ButtonGroup = group;
            b.SizeFlagsHorizontal = Control.SizeFlags.Fill;
            b.CustomMinimumSize = new Vector2(88, UiKit.Touch(44, 48));
            who.AddChild(b);
        }
        _everyone.ButtonPressed = true;
        _mine.Visible = Platform.CanSpawnProcesses; // a personal burn runs yt-dlp + ffmpeg here (#63)
        who.AddChild(UiKit.Spacer(expand: true));
        var add = UiKit.Button("Add", primary: true);
        add.Name = "add";
        add.TooltipText = "Add the song of the link";
        add.CustomMinimumSize = new Vector2(64, UiKit.Touch(44, 48));
        add.Pressed += Burn;
        who.AddChild(add);

        _addNote = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim, wrap: true);
        form.AddChild(_addNote);
        _mine.Toggled += mine => _addNote.Text = mine ? "Stays on this computer. Nobody else hears it." : "Goes to the server for everyone, also for concerts.";
        _addNote.Text = "Goes to the server for everyone, also for concerts.";

        var card = UiKit.Card(form, 0.6f, 8);
        card.Visible = false;
        return card;
    }

    private Control StatusCard()
    {
        var box = UiKit.VBox(4);
        _status = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim, wrap: true);
        box.AddChild(_status);
        _burnBar = new ProgressBar { MaxValue = 1, Step = 0, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 8) };
        box.AddChild(_burnBar);
        var card = UiKit.Card(box, 0.6f, 8);
        card.Visible = false;
        return card;
    }

    /// <summary>A button that stays pressed while it is the choice: amber, as the theme marks a selection.</summary>
    private static Button Toggle(string name, string text, string tip, int size = UiTheme.FontSmall)
    {
        var b = UiKit.Button(text);
        b.Name = name;
        b.ToggleMode = true;
        b.TooltipText = tip;
        b.CustomMinimumSize = new Vector2(0, UiKit.Touch(44, 48));
        b.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        b.AddThemeFontSizeOverride("font_size", UiTheme.Px(size));
        b.AddThemeStyleboxOverride("normal", PlainBox);
        b.AddThemeStyleboxOverride("hover", Box(new Color(1, 1, 1, 0.09f), h: 4));
        b.AddThemeStyleboxOverride("pressed", SelectedBox);
        b.AddThemeStyleboxOverride("hover_pressed", SelectedBox);
        b.AddThemeStyleboxOverride("disabled", Box(new Color(1, 1, 1, 0.02f), h: 4));
        b.AddThemeStyleboxOverride("focus", Box(Colors.Transparent, Colors.White, 2, 4));
        return b;
    }

    private static Button IconKey(string name, Texture2D icon, string tip)
    {
        var b = UiKit.Button("");
        b.Name = name;
        b.Icon = icon;
        b.IconAlignment = HorizontalAlignment.Center;
        b.TooltipText = tip;
        b.CustomMinimumSize = new Vector2(UiKit.Touch(44, 48), UiKit.Touch(44, 48));
        b.AddThemeStyleboxOverride("normal", PlainBox);
        b.AddThemeStyleboxOverride("disabled", Box(new Color(1, 1, 1, 0.02f), h: 4));
        b.AddThemeStyleboxOverride("hover", Box(new Color(1, 1, 1, 0.09f), h: 4));
        b.AddThemeStyleboxOverride("pressed", Box(new Color(1, 1, 1, 0.13f), h: 4));
        b.AddThemeStyleboxOverride("focus", Box(Colors.Transparent, UiTheme.Amber, 1, 4));
        return b;
    }

    private static HSlider Fader(string name, string tip, double step) => new()
    {
        Name = name,
        MinValue = 0, MaxValue = 1, Step = step,
        SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        CustomMinimumSize = new Vector2(0, UiKit.Touch(22, 40)),
        FocusMode = Control.FocusModeEnum.All,
        TooltipText = tip,
    };

    private static Label Centred(string text)
    {
        var l = UiKit.Text(text, UiTheme.FontSmall, UiTheme.TextDim);
        l.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        return l;
    }

    private void VolumeTip(float v) =>
        _volume.TooltipText = $"Volume {Mathf.RoundToInt(v * 100)} %: this radio's, for everyone (how loud it plays and how far it is heard)";

    /// <summary>The right edge, full height less the gutter, inside a phone's safe area; the screen's middle stays free.</summary>
    private void Fit()
    {
        if (_panel == null) return;
        var screen = GetViewport().GetVisibleRect().Size;
        var area = new Rect2(Vector2.Zero, screen).Grow(-Gutter);
        if (Platform.IsTouch) area = area.Intersection(TouchControls.MeasureScreen(GetViewport(), screen).Safe);
        float w = Mathf.Min(PanelWidth, area.Size.X);
        _panel.Position = new Vector2(area.End.X - w, area.Position.Y);
        _panel.Size = new Vector2(w, area.Size.Y);
    }

    /// <summary>The focus on Play / Stop, or for a passenger on the list's filter; the playing row in sight.</summary>
    private void FocusStart()
    {
        if (!IsOpen) return;
        (MayChange() ? _playStop : _filters[_filter]).GrabFocus();
        var now = Now();
        if ((now.Station > 0 ? _stationRows.GetValueOrDefault(now.Station) : _cdRows.GetValueOrDefault(now.Cd)) is { } row)
            _scroll.EnsureControlVisible(row);
    }

    private void FocusSearch()
    {
        _search.GrabFocus();
        _search.SelectAll();
    }

    /// <summary>The name of an "At the end" button, for the checks.</summary>
    internal static string ModeButton(RadioMode mode) => "mode_" + mode.ToString().ToLowerInvariant();

    // ---- the list -----------------------------------------------------------------------------

    private void OnLibraryChanged()
    {
        if (!IsOpen) return;
        ForgetShown();
        Rebuild();
    }

    /// <summary>The next tick sets every text and state again.</summary>
    private void ForgetShown() => _shown = (int.MinValue, int.MinValue, default, false, int.MinValue, int.MinValue);

    private void Rebuild()
    {
        if (!IsOpen) return;
        var keep = FocusedKey();
        int scroll = _scroll.ScrollVertical;
        ClearRows();
        string q = _search.Text.Trim();
        _mineNote.Visible = _filter == FilterMine;

        var cds = new List<(CdInfo Cd, bool Mine)>();
        if (CdLibrary.Instance is { } library)
        {
            if (_filter is FilterAll or FilterShared)
                cds.AddRange(library.All.OrderBy(kv => kv.Key).Select(kv => (kv.Value, false)));
            if (_filter is FilterAll or FilterMine)
                cds.AddRange(library.Personal.Values.OrderBy(cd => cd.Title, StringComparer.OrdinalIgnoreCase).Select(cd => (cd, true)));
        }
        cds.RemoveAll(c => !Matches(q, c.Cd.Title));
        bool bins = cds.Any(c => c.Mine);
        foreach (var (cd, mine) in cds) AddCd(cd, mine, bins);
        if (_target == Target.Car && _filter is FilterAll or FilterStations)
            foreach (var s in Stations.All.Where(s => Matches(q, s.Name)))
            {
                int id = s.Id;
                _stationRows[id] = Row($"station_{id}", s.Name, "Live station", null, "LIVE", () => Tune(id), null, bins);
            }

        if (_cdRows.Count + _stationRows.Count == 0)
        {
            string empty = q.Length > 0 ? $"Nothing matches \"{q}\"."
                : _filter == FilterMine ? Platform.CanSpawnProcesses ? "No songs of your own yet: press + Song and choose Only me." : "No songs of your own on this device."
                : "No songs yet: press + Song to add one.";
            _rows.AddChild(UiKit.Margin(UiKit.Text(empty, UiTheme.FontSmall, UiTheme.TextDim, wrap: true), 8, 8, 8, 8));
        }
        _shown.Cd = _shown.Station = int.MinValue;
        Highlight();
        Callable.From(() =>
        {
            if (!IsInstanceValid(this)) return;
            _scroll.ScrollVertical = scroll;
            if (keep is { } k && (k.Station ? _stationRows : _cdRows).TryGetValue(k.Id, out var again) && again.IsInsideTree())
                again.GrabFocus();
        }).CallDeferred();
    }

    private void ClearRows()
    {
        foreach (var child in _rows.GetChildren()) { _rows.RemoveChild(child); child.QueueFree(); }
        _cdRows.Clear();
        _stationRows.Clear();
    }

    private static bool Matches(string query, string title)
    {
        if (query.Length == 0) return true;
        foreach (string word in query.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (!title.Contains(word, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    /// <summary>For --radiopanelcheck: these rows in place of the list until it is next rebuilt; the library is not touched.</summary>
    internal void ShowSamples(IEnumerable<CdInfo> cds, int lyricsVersion, int binned)
    {
        ClearRows();
        foreach (var cd in cds) AddCd(cd, cd.Id == binned, bins: true, lyricsVersion);
        Highlight();
    }

    /// <summary>For --radiopanelcheck: what cannot be had offline (a passenger's seat, a church, a CD with stems).</summary>
    internal void Preview(bool passenger = false, bool stems = false, string? church = null)
    {
        _previewPassenger = passenger;
        _previewStems = stems;
        _preview = church != null;
        if (church != null) OpenChurch(church);
        ForgetShown();
    }

    private void AddCd(CdInfo cd, bool mine, bool bins, int lyricsVersion = LyricGate.Current)
    {
        int id = cd.Id;
        string about = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{cd.Bpm:F0} bpm · {cd.Style}");
        _cdRows[id] = Row($"cd_{id}", cd.Title, about, SongBadges.Make(cd, lyricsVersion), Clock(cd.Duration),
            () => PlayCd(id), mine ? () => RemoveCd(id) : null, bins);
    }

    /// <summary>
    /// One entry: a button with the title (Enter / A plays it), its badges and length over the button's right
    /// end, and a bin after it on the player's own; in a list with a bin the others keep its place.
    /// </summary>
    private Button Row(string name, string title, string about, Control? badges, string length, Action press, Action? remove, bool bins)
    {
        var line = UiKit.HBox(4);
        var b = new Button
        {
            Name = name,
            Text = title,
            Alignment = HorizontalAlignment.Left,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            FocusMode = Control.FocusModeEnum.All,
            CustomMinimumSize = new Vector2(0, UiKit.Touch(44, 48)),
        };
        b.SetMeta("tip", $"Play\n{title}\n{about}" + (badges != null ? "\n" + badges.TooltipText : ""));
        foreach (string icon in new[] { "icon_normal_color", "icon_focus_color", "icon_hover_color", "icon_pressed_color", "icon_disabled_color" })
            b.AddThemeColorOverride(icon, UiTheme.Amber);
        b.Pressed += press;
        line.AddChild(b);

        var details = UiKit.HBox(8);
        details.MouseFilter = Control.MouseFilterEnum.Ignore;
        details.Alignment = BoxContainer.AlignmentMode.End;
        details.SetAnchorsPreset(Control.LayoutPreset.RightWide);
        details.OffsetLeft = -RowDetails - 8;
        details.OffsetRight = -8;
        if (badges != null)
        {
            badges.MouseFilter = Control.MouseFilterEnum.Ignore;   // the row's tooltip says it
            details.AddChild(badges);
        }
        var time = Centred(length);
        time.HorizontalAlignment = HorizontalAlignment.Right;
        time.CustomMinimumSize = new Vector2(TimeWidth, 0);
        details.AddChild(time);
        b.AddChild(details);

        if (remove != null)
        {
            var bin = UiKit.IconButton(Icons.Trash, "Delete this song of yours", 44);
            bin.Name = "delete_" + name[(name.IndexOf('_') + 1)..];
            bin.Pressed += remove;
            line.AddChild(bin);
        }
        else if (bins) line.AddChild(UiKit.Spacer(w: UiKit.Touch(44, 48)));
        _rows.AddChild(line);
        return b;
    }

    /// <summary>The playing row in amber with a play mark, the others plain; a passenger's rows disabled.</summary>
    private void Highlight()
    {
        var now = Now();
        bool locked = !MayChange();
        foreach (var (id, b) in _cdRows) Mark(b, id == now.Cd, locked);
        foreach (var (id, b) in _stationRows) Mark(b, id == now.Station, locked);

        static void Mark(Button b, bool on, bool locked)
        {
            b.Disabled = locked;
            b.FocusMode = locked ? Control.FocusModeEnum.None : Control.FocusModeEnum.All;
            b.TooltipText = locked ? "Only the driver changes the music\n" + b.GetMeta("tip").AsString()[5..] : b.GetMeta("tip").AsString();
            var rest = on ? Box(new Color(UiTheme.Amber, 0.16f), UiTheme.Amber, 1) : Box(Colors.Transparent);
            var hover = on ? rest : Box(new Color(1, 1, 1, 0.06f));
            // the title is clipped before the badges and the length
            foreach (var box in new[] { rest, hover }) box.ContentMarginRight = RowDetails + 16;
            b.AddThemeStyleboxOverride("normal", rest);
            b.AddThemeStyleboxOverride("disabled", rest);
            foreach (string s in new[] { "hover", "pressed", "hover_pressed" }) b.AddThemeStyleboxOverride(s, hover);
            var focus = Box(Colors.Transparent, UiTheme.Amber, 2);
            focus.ContentMarginRight = RowDetails + 16;
            b.AddThemeStyleboxOverride("focus", focus);
            foreach (string c in new[] { "font_color", "font_focus_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color" })
                b.AddThemeColorOverride(c, on ? UiTheme.Amber : c == "font_color" ? UiTheme.Text : Colors.White);
            b.AddThemeColorOverride("font_disabled_color", on ? UiTheme.Amber : UiTheme.TextFaint);
            b.GetChild<Control>(0).Modulate = locked ? new Color(1, 1, 1, 0.5f) : Colors.White;
            b.Icon = on ? Icons.Play : null;
        }
    }

    private Button? FocusedRow() => _panel.GetViewport().GuiGetFocusOwner() is Button b && (_cdRows.ContainsValue(b) || _stationRows.ContainsValue(b)) ? b : null;

    private (bool Station, int Id)? FocusedKey()
    {
        if (FocusedRow() is not { } b) return null;
        foreach (var (id, row) in _cdRows) if (row == b) return (false, id);
        foreach (var (id, row) in _stationRows) if (row == b) return (true, id);
        return null;
    }

    private Button? FirstRow() =>
        _rows.GetChildren().OfType<HBoxContainer>().Select(h => h.GetChildOrNull<Button>(0)).FirstOrDefault(b => b != null);

    private void PressFirstRow() => FirstRow()?.EmitSignal(BaseButton.SignalName.Pressed);

    // ---- what is shown ------------------------------------------------------------------------

    /// <summary>A disabled control is not a stop for the pad either.</summary>
    private static void Usable(Button b, bool usable)
    {
        b.Disabled = !usable;
        b.FocusMode = usable ? Control.FocusModeEnum.All : Control.FocusModeEnum.None;
    }

    /// <summary>The faders work on a CD burnt with its stems, for the player whose mix it is; otherwise Mix says why not.</summary>
    private void UpdateMix()
    {
        var now = Now();
        bool stems = _previewStems || now.Cd != 0 && CdLibrary.Instance?.Find(now.Cd) is { Analysis.Stems: true };
        string why = !MayChange() ? "Only the driver changes the music"
            : !MayMix() ? "Only the radio's owner mixes it"
            : now.Station > 0 ? "A live station has no voice and band to mix"
            : now.Cd == 0 ? "Nothing is playing"
            : !stems ? "This song has no voice and band stems yet (/cd reanalyse)" : "";
        Usable(_mix, why.Length == 0);
        _mix.TooltipText = why.Length > 0 ? why : "Mix the singer and the band";
        _mixRow.Visible = why.Length == 0 && _mix.ButtonPressed && _mix.Visible;
        _voice.TooltipText = "The singer's level, for everyone: down for karaoke";
        _music.TooltipText = "The band's level, for everyone: down to hear the singer alone";
        // someone else's change shows, unless this player is on a fader
        var mix = RadioMix();
        if (!_voice.HasFocus() && !_music.HasFocus())
        {
            _voice.SetValueNoSignal(mix.X);
            _music.SetValueNoSignal(mix.Y);
        }
    }

    private void UpdateNow()
    {
        var now = Now();
        bool locked = !MayChange();
        UpdateMix();
        UpdateFooter();

        double at = now.Cd != 0 ? Math.Clamp(ClockSync.ServerNow - now.StartedAt, 0, now.Length) : 0;
        if (now.Cd != 0)
        {
            if (!_scrubbing) _bar.SetValueNoSignal(now.Length > 0 ? at / now.Length : 0);
            if ((int)at != _shown.Second) { _shown.Second = (int)at; _time.Text = $"{Clock(at)} / {Clock(now.Length)}"; }
        }

        if (now.Cd == _shown.Cd && now.Station == _shown.Station && now.Mode == _shown.Mode && locked == _shown.Locked) return;
        _shown.Cd = now.Cd;
        _shown.Station = now.Station;
        _shown.Mode = now.Mode;
        _shown.Locked = locked;
        _shown.Second = int.MinValue;

        var library = CdLibrary.Instance;
        bool playing = now.Cd != 0 || now.Station != 0;
        if (now.Station > 0)
        {
            _nowTitle.Text = Stations.Name(now.Station);
            _nowFacts.Text = "Live station, the same moment for everyone";
        }
        else if (now.Cd != 0)
        {
            var cd = library?.Find(now.Cd);
            _nowTitle.Text = cd?.Title ?? "Someone's own CD";
            _nowFacts.Text = cd == null ? "only its owner has it: you hear nothing"
                : SongBadgeFacts.Of(cd.Lyrics?.Version, cd.Duration, cd.Motion, LyricGate.Current).Words.Replace(" of the song", "")
                    + (now.Cd < 0 ? " · yours, only you hear it" : "");
        }
        else
        {
            _nowTitle.Text = "Nothing playing";
            int? last = _target == Target.Church && library is { RatBeatId: > 0 } ? library.RatBeatId : LastCd();
            _nowFacts.Text = locked ? "The driver picks the music."
                : last is int id && library?.Find(id) is { } cd ? $"Press play for {cd.Title}, or pick a song"
                : "Pick a song below, or press play for the first one";
        }
        _nowTitle.TooltipText = _nowTitle.Text;

        _seekRow.Visible = now.Cd != 0;
        _bar.Editable = !locked;
        _modeRow.Visible = now.Cd != 0;
        for (int i = 0; i < _modes.Length; i++)
        {
            bool on = (int)now.Mode == i;
            var b = _modes[i];
            b.SetPressedNoSignal(on);
            Usable(b, !locked);
            // a passenger still sees which one it is
            b.AddThemeStyleboxOverride("disabled", on ? SelectedBox : Box(new Color(1, 1, 1, 0.02f), h: 4));
            b.AddThemeColorOverride("font_disabled_color", on ? UiTheme.Amber : UiTheme.TextFaint);
        }
        _playStop.Icon = playing ? Icons.Stop : Icons.Play;
        _playStop.TooltipText = playing ? "Stop" : "Play";
        Usable(_prev, !locked);
        Usable(_playStop, !locked);
        Usable(_next, !locked);
        _volume.Editable = !locked && _target != Target.Church;
        _volume.FocusMode = locked ? Control.FocusModeEnum.None : Control.FocusModeEnum.All;
        _card.Modulate = locked ? new Color(1, 1, 1, 0.55f) : Colors.White;
        _banner.Visible = locked;
        _subtitle.Text = _target switch
        {
            Target.World => "On the ground, everyone near hears it",
            Target.Held => "In your hand, it plays as you walk",
            Target.Church => "Everyone in the church hears it",
            _ => locked ? "You are riding along" : "Everyone near the car hears it",
        };
        Highlight();
    }

    /// <summary>The hint names the active device's buttons; formatted only when the device or the radio changes.</summary>
    private void UpdateFooter()
    {
        int key = (InputHints.Vr ? 2 : InputHints.Pad ? 1 : 0) + 4 * (int)_target;
        if (key == _shown.Footer) return;
        _shown.Footer = key;
        string closeKey = _target switch
        {
            Target.Car => ", " + KeyName(PlayerInput.RadioPanel),
            Target.Held => "",   // its Use is a click: the click outside
            _ => ", " + KeyName(PlayerInput.InteractMount),
        };
        // pad Y goes to the search (_UnhandledInput reads the button itself)
        string y = InputHints.Button(JoyButton.Y);
        _footer.Text = InputHints.Vr ? $"Point and pull · {y} search · " + InputHints.Format("{ui_cancel} close")
            : InputHints.Pad ? InputHints.Format("{ui_accept} press · ") + $"{y} search · " + InputHints.Format("{ui_cancel} close")
            : InputHints.Format("/ search · {menu}") + $"{closeKey} or click outside to close";
    }
}
