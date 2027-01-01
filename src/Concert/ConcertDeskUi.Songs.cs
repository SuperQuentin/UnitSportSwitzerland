using System.Globalization;
using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Audio.Cd.Lyrics;
using UnitSport.Ui;

namespace UnitSport.Concert;

/// <summary>
/// The desk's Songs tab (#3126): the server's library (search, Add, a new song) beside tonight's set, where a song opens in
/// place for Play now, Play next, up, down and remove. Rows are built when the library, the set, the search or the
/// permission changes; the playing row and an opened one are restyled in place.
/// </summary>
public partial class ConcertDeskUi
{
    private BoxContainer _songColumns = null!;
    private HBoxContainer _sideSwitch = null!;
    private Button _showLibrary = null!, _showSet = null!;
    /// <summary>The left column, and the library in it: a song's tracking page (<c>.Track.cs</c>) swaps the library out.</summary>
    private VBoxContainer _left = null!, _library = null!, _right = null!;
    private LineEdit _search = null!;
    private ScrollContainer _libScroll = null!, _setScroll = null!;
    private VBoxContainer _libRows = null!, _setRows = null!;
    private Label _setHead = null!, _setNote = null!;

    private sealed class SetRow
    {
        public int Cd;
        public PanelContainer Box = null!;
        public Button Row = null!, Track = null!;
        public Label Number = null!;
        public Control Detail = null!;
        /// <summary>The row's percent while its song is tracked, among the badges; what it shows (-2 nothing, -1 waiting).</summary>
        public Label Percent = null!;
        public HBoxContainer Details = null!;
        public int Shown = -2;
    }

    private readonly List<SetRow> _setList = new();
    private int _openCd, _playingRow = -2, _setKey, _libKey;

    private void BuildSongs(VBoxContainer page)
    {
        _sideSwitch = UiKit.HBox(4);
        _sideSwitch.Visible = false;
        page.AddChild(_sideSwitch);
        var group = new ButtonGroup();
        _showLibrary = Btn(_sideSwitch, "show_library", "Library", "The server's songs.", null, () => ShowSide(set: false), toggle: true);
        _showSet = Btn(_sideSwitch, "show_set", "Set", "Tonight's set.", null, () => ShowSide(set: true), toggle: true);
        _showLibrary.ButtonGroup = _showSet.ButtonGroup = group;

        _songColumns = new BoxContainer();
        _songColumns.AddThemeConstantOverride("separation", 16);
        _songColumns.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        page.AddChild(_songColumns);
        _left = UiKit.VBox(0);
        _right = UiKit.VBox(8);
        foreach (var column in new[] { _left, _right })
        {
            column.SizeFlagsHorizontal = column.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
            _songColumns.AddChild(column);
        }

        _library = UiKit.VBox(8);
        _library.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        _left.AddChild(_library);
        var head = UiKit.HBox(8);
        _library.AddChild(head);
        var label = Heading("Library");
        label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        label.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        head.AddChild(label);
        BuildNewSong(head, _library);
        _search = new LineEdit
        {
            Name = "search",
            PlaceholderText = "Search songs",
            RightIcon = Icons.Search,
            ClearButtonEnabled = true,
            MaxLength = 80,
            CustomMinimumSize = new Vector2(0, UiKit.Touch(44, 48)),
        };
        _search.TextChanged += _ => { _libScroll.ScrollVertical = 0; RefreshSongs(); ApplyGates(_rowGates); };
        _library.AddChild(_search);
        (_libScroll, _libRows) = List(_library, "lib_scroll");
        _library.AddChild(Legend());
        BuildTrack(_left);

        var setHead = UiKit.HBox(8);
        _right.AddChild(setHead);
        _setHead = Heading("Tonight's set");
        _setHead.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _setHead.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        setHead.AddChild(_setHead);
        var shuffle = Btn(setHead, "shuffle", "Shuffle", "The set in a new order; the song playing plays on.", "/concert song shuffle", () => Run("/concert song shuffle"));
        var reset = Btn(setHead, "reset", "Reset", "Forget the desk's changes: tonight's set, chosen by the show's seed, on the clock.", "/concert song auto", () => Run("/concert song auto"));
        foreach (var b in new[] { shuffle, reset }) b.SizeFlagsHorizontal = Control.SizeFlags.Fill;
        Gate(shuffle, Need.Songs, NoSongs);
        Gate(reset, Need.Songs);
        _setNote = UiKit.Text("No CDs in the set: the lights make their songs up. Add one from the library, or with New song.", UiTheme.FontSmall, UiTheme.TextDim, wrap: true);
        _right.AddChild(_setNote);
        (_setScroll, _setRows) = List(_right, "set_scroll");
    }

    private static (ScrollContainer, VBoxContainer) List(Container into, string name)
    {
        var scroll = new ScrollContainer
        {
            Name = name,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 96),
            FollowFocus = true,
        };
        var rows = UiKit.VBox(4);
        rows.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scroll.AddChild(rows);
        into.AddChild(scroll);
        return (scroll, rows);
    }

    /// <summary>What the rows' icons mean.</summary>
    private static Control Legend()
    {
        var line = new HFlowContainer();
        line.AddThemeConstantOverride("h_separation", 16);
        foreach (var (icon, text, color) in new (Texture2D?, string, Color)[]
        {
            (Icons.Lyrics, "lyrics and version", UiTheme.TextDim), (null, "v1↑ newer exists", UiTheme.Warn),
            (Icons.Dance, "dance", UiTheme.TextDim), (Icons.Lips, "lips", UiTheme.TextDim), (Icons.DanceOff, "none", UiTheme.TextDim),
        })
        {
            var pair = UiKit.HBox(4);
            if (icon != null) pair.AddChild(new TextureRect { Texture = icon, Modulate = color, StretchMode = TextureRect.StretchModeEnum.KeepCentered, MouseFilter = Control.MouseFilterEnum.Ignore });
            pair.AddChild(UiKit.Text(text, UiTheme.FontTiny, color));
            line.AddChild(pair);
        }
        return line;
    }

    private void ShowSide(bool set)
    {
        Lit(_showLibrary, !set);
        Lit(_showSet, set);
        _left.Visible = !_narrow || !set;
        _right.Visible = !_narrow || set;
    }

    private void NarrowSongs()
    {
        _sideSwitch.Visible = _narrow;
        NarrowTrack();
        ShowSide(set: _narrow && _showSet.ButtonPressed);
    }

    private bool BackSongs()
    {
        if (_trackCd != 0)
        {
            CloseTrack(focus: true);
            return true;
        }
        if (_newToggle.ButtonPressed)
        {
            _newToggle.ButtonPressed = false;
            _newToggle.GrabFocus();
            return true;
        }
        if (_openCd == 0) return false;
        var row = _setList.FirstOrDefault(r => r.Cd == _openCd);
        OpenSong(0);
        row?.Row.GrabFocus();
        return true;
    }

    private void RefreshSongs()
    {
        var music = _rig!.Music;
        var set = music.Setlist;
        int playing = music.Held is { Cue.Off: true } || !music.ShowOn ? -1 : music.SongIndex;
        var lib = CdLibrary.Instance;

        var key = new HashCode();
        foreach (var cd in set) Add(ref key, cd);
        int setKey = key.ToHashCode();
        key.Add(_search.Text);
        key.Add(lib == null);
        if (lib != null)
            foreach (var cd in lib.All.Values) Add(ref key, cd);
        int libKey = key.ToHashCode();

        if (setKey != _setKey || _setList.Count != set.Count)
        {
            _setKey = setKey;
            BuildSet(set);
            _playingRow = -2;
        }
        if (libKey != _libKey || _libRows.GetChildCount() == 0)
        {
            _libKey = libKey;
            BuildLibrary(set, lib);
        }
        if (playing != _playingRow)
        {
            _playingRow = playing;
            for (int i = 0; i < _setList.Count; i++) Paint(i, i == playing);
        }
        RefreshRowTracks();
        RefreshTrack();

        static void Add(ref HashCode h, CdInfo cd)
        {
            h.Add(cd.Id);
            h.Add(cd.Title);
            h.Add(cd.Duration);
            h.Add(cd.Lyrics?.Version);
            h.Add(cd.Motion?.Dance);
            h.Add(cd.Motion?.Lips);
        }
    }

    private void BuildLibrary(IReadOnlyList<CdInfo> set, CdLibrary? lib)
    {
        var focus = _libRows.GetViewport()?.GuiGetFocusOwner() is { } f && _libRows.IsAncestorOf(f) ? f.Name.ToString() : null;
        int scroll = _libScroll.ScrollVertical;
        foreach (var child in _libRows.GetChildren()) { _libRows.RemoveChild(child); child.QueueFree(); }
        _rowGates.RemoveAll(g => !g.Control.IsInsideTree() || _libRows.IsAncestorOf(g.Control));

        string q = _search.Text.Trim();
        var inSet = set.Select(c => c.Id).ToHashSet();
        // what a set can take, then what is in it already
        var add = ConcertService.Addable(new HeldSet(inSet.ToArray(), Array.Empty<float>(), default));
        foreach (var cd in add.Concat(set.Where(c => c.Id > 0 && lib?.Find(c.Id) != null)).Where(c => UiKit.Matches(q, c.Title)))
        {
            int id = cd.Id;
            var line = UiKit.HBox(8);
            line.CustomMinimumSize = new Vector2(0, UiKit.Touch(44, 48));
            var title = Clipped(UiKit.Text(cd.Title));
            title.TooltipText = cd.Title;
            title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            title.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            line.AddChild(UiKit.Spacer(w: 0));
            line.AddChild(title);
            line.AddChild(SongBadges.Make(cd));
            var time = UiKit.Text(Clock(cd.Duration), UiTheme.FontSmall, UiTheme.TextDim, align: HorizontalAlignment.Right);
            time.CustomMinimumSize = new Vector2(40, 0);
            time.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            line.AddChild(time);
            if (inSet.Contains(id))
            {
                var there = UiKit.Text("in the set", UiTheme.FontSmall, UiTheme.TextDim, align: HorizontalAlignment.Center);
                there.CustomMinimumSize = new Vector2(72, 0);
                there.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
                line.AddChild(there);
            }
            else
            {
                var b = Btn(line, $"lib_add_{id}", "Add", $"Put \"{cd.Title}\" at the end of the set.", $"/concert song add {id}", () => Run($"/concert song add {id}"));
                b.SizeFlagsHorizontal = Control.SizeFlags.Fill;
                b.CustomMinimumSize = new Vector2(72, UiKit.Touch(44, 48));
                Gate(b, Need.Songs, () => _songs >= ConcertService.MaxSetSongs ? $"The set is full ({ConcertService.MaxSetSongs} songs)." : null, _rowGates);
            }
            _libRows.AddChild(line);
        }
        if (_libRows.GetChildCount() == 0)
            _libRows.AddChild(UiKit.Text(q.Length > 0 ? $"Nothing matches \"{q}\"." : "No songs in the server's library yet: press New song.", UiTheme.FontSmall, UiTheme.TextDim, wrap: true));

        Callable.From(() =>
        {
            if (!IsInstanceValid(this)) return;
            _libScroll.ScrollVertical = scroll;
            if (focus != null) (_libRows.FindChild(focus, true, false) as Control ?? _libRows.FindNextValidFocus())?.GrabFocus();
        }).CallDeferred();
    }

    private void BuildSet(IReadOnlyList<CdInfo> set)
    {
        // the focus follows its song (up, down), else stays at its place in the set
        var held = _setRows.GetViewport()?.GuiGetFocusOwner();
        var focus = held != null && _setRows.IsAncestorOf(held) ? ((int)held.GetMeta("cd"), (string)held.GetMeta("act"), (int)held.GetMeta("n")) : default((int Cd, string Act, int At)?);
        int scroll = _setScroll.ScrollVertical;
        foreach (var child in _setRows.GetChildren()) { _setRows.RemoveChild(child); child.QueueFree(); }
        _rowGates.RemoveAll(g => !g.Control.IsInsideTree());
        _setList.Clear();
        _setNote.Visible = set.Count == 0;
        Put(_setHead, set.Count == 1 ? "Tonight's set · 1 song" : $"Tonight's set · {set.Count} songs");

        for (int i = 0; i < set.Count; i++) _setList.Add(Row(set[i], i, set.Count));
        if (_setList.All(r => r.Cd != _openCd)) _openCd = 0;
        OpenSong(_openCd);

        Callable.From(() =>
        {
            if (!IsInstanceValid(this)) return;
            _setScroll.ScrollVertical = scroll;
            if (focus is not { } was || _setList.Count == 0) return;
            var row = _setList.FirstOrDefault(r => r.Cd == was.Cd) ?? _setList[Math.Min(was.At, _setList.Count - 1)];
            var control = was.Act == "row" ? row.Row : row.Detail.FindChild($"song_{was.Act}_*", true, false) as Control;
            (control is BaseButton { Disabled: false } ? control : row.Row).GrabFocus();
        }).CallDeferred();
    }

    private SetRow Row(CdInfo cd, int index, int count)
    {
        int n = index + 1, id = cd.Id;
        var r = new SetRow { Cd = id, Box = new PanelContainer() };
        var col = UiKit.VBox(4);
        r.Box.AddChild(col);

        r.Row = new Button
        {
            Name = $"song_row_{n}",
            Text = cd.Title,
            Alignment = HorizontalAlignment.Left,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            FocusMode = Control.FocusModeEnum.All,
            CustomMinimumSize = new Vector2(0, UiKit.Touch(44, 48)),
        };
        var badges = SongBadges.Make(cd);
        string words = badges.TooltipText;
        r.Row.TooltipText = $"{cd.Title}\n{words}";
        r.Details = SongBadges.Details(r.Row, badges, Clock(cd.Duration));
        r.Percent = UiKit.Text("", UiTheme.FontSmall, UiTheme.Amber, align: HorizontalAlignment.Right);
        r.Percent.CustomMinimumSize = new Vector2(PercentWidth, 0);
        r.Percent.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        r.Percent.Visible = false;
        r.Details.AddChild(r.Percent);
        r.Details.MoveChild(r.Percent, r.Details.GetChildCount() - 2);   // before the length
        r.Number = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim, align: HorizontalAlignment.Center);
        r.Number.VerticalAlignment = VerticalAlignment.Center;
        r.Number.SetAnchorsPreset(Control.LayoutPreset.LeftWide);
        r.Number.OffsetRight = 40;
        r.Row.AddChild(r.Number);
        r.Row.Pressed += () => OpenSong(_openCd == id ? 0 : id);
        Meta(r.Row, "row");
        col.AddChild(r.Row);

        var detail = UiKit.VBox(8);
        r.Detail = UiKit.Margin(detail, 8, 0, 8, 8);
        col.AddChild(r.Detail);
        detail.AddChild(UiKit.Text(words, UiTheme.FontSmall, UiTheme.TextDim, wrap: true));
        // wraps in a narrow set column: the order keys then take a line of their own
        var keys = new HFlowContainer();
        keys.AddThemeConstantOverride("h_separation", 8);
        keys.AddThemeConstantOverride("v_separation", 8);
        detail.AddChild(keys);
        var play = Key("play", "Play now", $"Play \"{cd.Title}\" now, from its start.", $"/concert song {n}");
        play.ThemeTypeVariation = UnitSport.Ui.Skins.SkinTheme.Primary;
        foreach (string state in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled", "focus" }) play.RemoveThemeStyleboxOverride(state);
        var next = Key("next", "Play next", $"Play \"{cd.Title}\" after the song playing.", $"/concert song after {n}");
        r.Track = Btn(keys, $"song_track_{n}", "Tracking", $"The singer's dance, lips and place in \"{cd.Title}\", from real videos.", null, () => ToggleTrack(id), toggle: true);
        r.Track.SizeFlagsHorizontal = Control.SizeFlags.Fill;
        r.Track.CustomMinimumSize = new Vector2(88, UiKit.Touch(44, 48));
        r.Track.SetPressedNoSignal(id == _trackCd);
        Meta(r.Track, "track");
        var order = UiKit.HBox(8);
        order.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        order.Alignment = BoxContainer.AlignmentMode.End;
        var up = Key("up", "", "Move it one place earlier in the set.", $"/concert song up {n}", Icons.Up);
        var down = Key("down", "", "Move it one place later in the set.", $"/concert song down {n}", Icons.Down);
        var remove = Key("remove", "", "Take it out of the set (the CD stays in the server's library).", $"/concert song remove {n}", Icons.Close);
        keys.AddChild(order);
        foreach (var key in new[] { up, down, remove }) key.Reparent(order, false);
        Gate(play, Need.Songs, into: _rowGates);
        Gate(next, Need.Songs, () => _playingRow == index ? "It is playing now." : null, _rowGates);
        Gate(up, Need.Songs, () => index == 0 ? "It is already first." : null, _rowGates);
        Gate(down, Need.Songs, () => index == count - 1 ? "It is already last." : null, _rowGates);
        Gate(remove, Need.Songs, () => count == 1 ? "It is the only song of the set." : null, _rowGates);
        _setRows.AddChild(r.Box);
        return r;

        void Meta(Control c, string act)
        {
            c.SetMeta("cd", id);
            c.SetMeta("act", act);
            c.SetMeta("n", index);
        }

        Button Key(string act, string text, string what, string command, Texture2D? icon = null)
        {
            var b = Btn(keys, $"song_{act}_{n}", text, what, command, () => Run(command));
            b.SizeFlagsHorizontal = Control.SizeFlags.Fill;
            b.CustomMinimumSize = new Vector2(icon == null ? 88 : UiKit.Touch(44, 48), UiKit.Touch(44, 48));
            if (icon != null)
            {
                b.Icon = icon;
                b.IconAlignment = HorizontalAlignment.Center;
            }
            Meta(b, act);
            return b;
        }
    }

    /// <summary>Opens a song's facts and keys in place (0: none open).</summary>
    private void OpenSong(int cd)
    {
        _openCd = cd;
        for (int i = 0; i < _setList.Count; i++)
        {
            var r = _setList[i];
            r.Detail.Visible = r.Cd == cd;
            Paint(i, i == _playingRow);
        }
        if (_setList.FirstOrDefault(r => r.Cd == cd) is { } open)
            Callable.From(() => { if (IsInstanceValid(open.Box) && open.Box.IsInsideTree()) _setScroll.EnsureControlVisible(open.Box); }).CallDeferred();
    }

    private void Paint(int index, bool on)
    {
        var r = _setList[index];
        SongBadges.Paint(r.Row, on, 40, r.Shown == -2 ? 0 : PercentWidth + 8);
        r.Box.AddThemeStyleboxOverride("panel", UiTheme.Flat(r.Cd == _openCd ? new Color(1, 1, 1, 0.045f) : Colors.Transparent, 8, 0, 0));
        r.Number.Text = on ? "▶" : (index + 1).ToString(CultureInfo.InvariantCulture);
        r.Number.AddThemeColorOverride("font_color", on ? UiTheme.Amber : UiTheme.TextDim);
    }
}
