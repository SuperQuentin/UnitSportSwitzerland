using System.Globalization;
using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using FaceGenome = UnitSport.Avatar.Face.FaceGenome;

namespace UnitSport.Ui;

/// <summary>
/// The Character menu's Fursuit page (#2178): a costume worn over the figure, built part by part beside the same turning preview.
/// Wear on/off, a preset or a random suit, the parts, the tune sliders, four base colours and up to eight paint layers (HSV sliders and
/// quick swatches, no mouse-only wheel), saved designs (<c>user://fursuits.json</c>) and a share code to copy or paste.
/// <para>
/// Every control is a plain focusable Godot control (sliders move with left/right), so keyboard, pad and the VR menu panel reach them
/// all. A change sets <see cref="GameSettings.FursuitCode"/>, fires <see cref="GameSettings.Changed"/> (<c>ClientWorld.PublishAppearance</c>
/// puts it on the player) and saves that key alone. Nothing rebuilds the preview mesh on a slider tick: colours and paint go through
/// <c>FursuitPaint.Update</c> on the preview's own material, and a part or tune change rebuilds once, when the slider is let go.
/// </para>
/// </summary>
public sealed class FursuitPage
{
    private static Fursuit? _draft;   // the suit being edited, kept while the menu is shut and while the suit is off

    private static readonly (string Name, Rgb Colour)[] Swatches =
    [
        ("Orange", Fursuits.Orange), ("Red", new(200, 60, 56)), ("Pink", Fursuits.Pink), ("Violet", Fursuits.Violet), ("Blue", Fursuits.Blue),
        ("Green", Fursuits.Green), ("Yellow", new(236, 200, 80)), ("Brown", new(150, 100, 64)), ("Cream", Fursuits.Cream),
        ("Grey", Fursuits.Grey), ("Charcoal", Fursuits.Charcoal), ("Black", new(24, 22, 26)),
    ];

    private Fursuit _suit = null!;
    private bool _wear;
    private bool _refreshing;
    private HBoxContainer _root = null!;
    private FigurePreview _preview = null!;
    private readonly List<Action> _refresh = new();
    private OptionButton _presetOption = null!;
    private LineEdit _codeEdit = null!;
    private Label _status = null!;

    // base colours
    private ColourEditor _baseEditor = null!;
    private readonly Button[] _baseChips = new Button[4];
    private int _baseSel;

    // paint layers
    private VBoxContainer _layerList = null!, _layerEditor = null!;
    private ColourEditor _layerColour = null!;
    private Button _addLayer = null!;
    private OptionButton _regionOption = null!, _patternOption = null!;
    private HSlider _sizeSlider = null!, _offsetSlider = null!;
    private CheckButton _mirrorToggle = null!;
    private int _sel;

    // saved designs
    private List<FursuitDesign> _designs = new();
    private OptionButton _designOption = null!;
    private Button _loadDesign = null!, _deleteDesign = null!;

    public static Control Create() => new FursuitPage().Build();

    private Control Build()
    {
        _wear = Fursuit.Decode(GameSettings.Current.FursuitCode) is { } worn && (_draft = worn) != null;
        _suit = _draft ?? Fursuits.Presets[0].Suit;
        _designs = FursuitDesignStore.Load();

        _root = UiKit.HBox(18);
        var (scroll, rows) = UiKit.ScrollPage(4);
        _root.AddChild(scroll);
        _preview = new FigurePreview { Shown = () => CharacterPage.Mine(_root), SuitShown = () => _suit };
        var right = UiKit.VBox(8);
        right.AddChild(_preview);
        _root.AddChild(right);

        Header(rows);
        Parts(rows);
        Tune(rows);
        Colours(rows);
        Paint(rows);
        Designs(rows);
        Share(rows);

        // the menu may have been open while something else set the suit (a console command, a probe)
        _root.VisibilityChanged += () =>
        {
            if (!_root.IsVisibleInTree()) return;
            if (Fursuit.Decode(GameSettings.Current.FursuitCode) is { } now && !now.Equals(_suit)) { _suit = now; _draft = now; _wear = true; RefreshAll(); _preview.ShowSuit(_suit); }
        };
        RefreshAll();
        // a screenshot of a lower part of the page: --fursuitscroll <px>
        if (CmdArgs.Int("--fursuitscroll") is > 0 and var px)
            _root.VisibilityChanged += () => { if (_root.IsVisibleInTree()) Callable.From(() => scroll.ScrollVertical = px).CallDeferred(); };
        return _root;
    }

    // ---- editing ----

    /// <summary>The suit changed. <paramref name="rebuild"/> redraws the preview's mesh (a part or tune), otherwise only its paint texture.</summary>
    private void Set(Fursuit next, bool rebuild)
    {
        _suit = next;
        _draft = next;
        _preview.ShowSuit(next, rebuild);
    }

    /// <summary>Puts the suit (worn or not) in the settings, tells the world, saves that one key.</summary>
    private void Commit()
    {
        string code = _wear ? _suit.Encode() : "";
        GameSettings.Current.FursuitCode = code;
        GameSettings.NotifyChanged();
        GameSettings.SaveOnly(nameof(GameSettings.FursuitCode), code);
        RefreshMeta();
    }

    /// <summary>Every control reads itself back from the suit (a preset, a loaded design, a pasted code); their callbacks stay quiet meanwhile.</summary>
    private void RefreshAll()
    {
        _refreshing = true;
        foreach (var r in _refresh) r();
        for (int i = 0; i < 4; i++) _baseChips[i].Icon = UiTheme.Dot(BaseColour(i).ToColor(), 14);
        _baseEditor.Refresh();
        _sel = Math.Clamp(_sel, 0, Math.Max(0, _suit.Layers.Count - 1));
        RebuildLayerList(false);
        LoadLayer();
        RefreshMeta();
        _refreshing = false;
    }

    private void RefreshMeta()
    {
        int at = -1;
        for (int i = 0; i < Fursuits.Presets.Count; i++) if (Fursuits.Presets[i].Suit.Equals(_suit)) { at = i; break; }
        _presetOption.Selected = at >= 0 ? at : Fursuits.Presets.Count;
        if (_codeEdit != null && !_codeEdit.HasFocus()) _codeEdit.Text = _suit.Encode();
    }

    private static string Spaced(string name)
    {
        var sb = new System.Text.StringBuilder(name.Length + 4);
        for (int i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i])) sb.Append(' ').Append(char.ToLowerInvariant(name[i]));
            else sb.Append(name[i]);
        }
        return sb.ToString();
    }

    private static string[] Names<T>() where T : struct, Enum => Enum.GetNames<T>().Select(Spaced).ToArray();

    // ---- rows ----

    private OptionButton Pick(Container into, string name, string[] items, Func<int> get, Func<Fursuit, int, Fursuit> with, string? hint = null)
    {
        var ob = UiKit.OptionRow(into, name, items, Math.Clamp(get(), 0, items.Length - 1), i =>
        {
            if (_refreshing) return;
            Set(with(_suit, i), true);
            Commit();
        }, hint, () => { });
        _refresh.Add(() => ob.Selected = Math.Clamp(get(), 0, items.Length - 1));
        return ob;
    }

    /// <summary>A slider whose live value only updates the suit and, for a part or tune, redraws once when it is let go (<paramref name="mesh"/>).</summary>
    private HSlider Slide(Container into, string name, double min, double max, double step, Func<double> get, Func<Fursuit, double, Fursuit> with,
        Func<double, string> describe, bool mesh)
    {
        var row = UiKit.SliderRow(into, name, min, max, step, get(), v =>
        {
            if (_refreshing) return;
            Set(with(_suit, v), false);
        }, describe, null, () =>
        {
            if (_refreshing) return;
            if (mesh) _preview.ShowSuit(_suit, true);
            Commit();
        });
        _refresh.Add(() => Put(SliderOf(row), get()));
        return SliderOf(row);
    }

    /// <summary>Moves a slider and makes sure its value label hears of it (callbacks stay quiet: <c>_refreshing</c>).</summary>
    private static void Put(HSlider slider, double value)
    {
        slider.Value = value;
        slider.EmitSignal(Godot.Range.SignalName.ValueChanged, slider.Value);
    }

    private static HSlider SliderOf(HBoxContainer row) => (HSlider)row.GetChild(1).GetChild(0);

    private void Header(VBoxContainer rows)
    {
        var line = UiKit.Row("Wear suit", "Off keeps your design; everyone online sees it while it is on");
        var holder = UiKit.HBox(0);
        holder.CustomMinimumSize = new Vector2(UiKit.ControlWidth, 0);
        holder.Alignment = BoxContainer.AlignmentMode.End;
        var wear = new CheckButton { ButtonPressed = _wear, FocusMode = Control.FocusModeEnum.All };
        wear.Toggled += on =>
        {
            if (_refreshing) return;
            _wear = on;
            Commit();
        };
        holder.AddChild(wear);
        line.AddChild(holder);
        rows.AddChild(line);
        _refresh.Add(() => wear.SetPressedNoSignal(_wear));

        var names = Fursuits.Presets.Select(p => p.Name).Append("Custom").ToArray();
        _presetOption = UiKit.OptionRow(rows, "Preset", names, 0, i =>
        {
            if (_refreshing || i >= Fursuits.Presets.Count) return;
            Set(Fursuits.Presets[i].Suit, true);
            RefreshAll();
            Commit();
        }, "Ten ready-made suits; change anything after", () => { });
        UiKit.ActionRow(rows, "Surprise me", "Randomise", () =>
        {
            Set(Fursuits.Roll(System.Random.Shared), true);
            RefreshAll();
            Commit();
        });
    }

    private void Parts(VBoxContainer rows)
    {
        rows.AddChild(UiKit.Section("Parts"));
        Pick(rows, "Head", Names<FursuitHead>(), () => (int)_suit.Head, (s, i) => new(s) { Head = (FursuitHead)i });
        Pick(rows, "Ears", Names<FursuitEars>(), () => (int)_suit.Ears, (s, i) => new(s) { Ears = (FursuitEars)i });
        Pick(rows, "Muzzle", Names<FursuitMuzzle>(), () => (int)_suit.Muzzle, (s, i) => new(s) { Muzzle = (FursuitMuzzle)i });
        Pick(rows, "Tail", Names<FursuitTail>(), () => (int)_suit.Tail, (s, i) => new(s) { Tail = (FursuitTail)i });
        Pick(rows, "Tufts", Names<FursuitTufts>(), () => (int)_suit.Tufts, (s, i) => new(s) { Tufts = (FursuitTufts)i });
        Pick(rows, "Paws", Names<FursuitPaws>(), () => (int)_suit.Paws, (s, i) => new(s) { Paws = (FursuitPaws)i });
        Pick(rows, "Legs", Names<FursuitLegs>(), () => (int)_suit.Legs, (s, i) => new(s) { Legs = (FursuitLegs)i }, "Digitigrade pads the legs to a reversed knee");
        Pick(rows, "Build", Names<FursuitBuild>(), () => (int)_suit.Build, (s, i) => new(s) { Build = (FursuitBuild)i });
        // 0 the head's own eyes, 1-3 the three fursuit eyes, 4 up the human faces
        var eyes = new List<string> { "Head's own" };
        for (int i = 1; i <= 3; i++) eyes.Add(Capital(FaceGenome.PresetName(18 + i)));
        for (int i = 0; i < Math.Min(16, FaceGenome.PresetCount); i++) eyes.Add(Capital(FaceGenome.PresetName(i)));
        Pick(rows, "Eyes", eyes.ToArray(), () => _suit.EyeShape, (s, i) => new(s) { EyeShape = (byte)i });
        Pick(rows, "Eye colour", Appearance.EyeNames, () => _suit.EyeColour, (s, i) => s.WithEyeColour((byte)i));
    }

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    private void Tune(VBoxContainer rows)
    {
        rows.AddChild(UiKit.Section("Tune"));
        string[] names = ["Head size", "Muzzle length", "Muzzle width", "Ear size", "Ear tilt", "Tail length", "Tail fluff", "Eye size", "Cheek fluff", "Paw size", "Leg pad depth", "Belly"];
        for (int i = 0; i < Fursuit.TuneCount; i++)
        {
            var tune = (Fursuit.Tune)i;
            Slide(rows, names[i], 0, 255, 1, () => _suit.Get(tune), (s, v) => s.WithTune(tune, (byte)v),
                v => ((int)Math.Round((v - 128) / 128 * 100)).ToString("+0;-0;0", CultureInfo.InvariantCulture) + "%", true);
        }
        UiKit.ActionRow(rows, "Neutral", "Reset tune", () =>
        {
            var s = _suit;
            for (int i = 0; i < Fursuit.TuneCount; i++) s = s.WithTune((Fursuit.Tune)i, 128);
            Set(s, true);
            RefreshAll();
            Commit();
        });
    }

    // ---- colours ----

    private Rgb BaseColour(int slot) => slot switch { 0 => _suit.Main, 1 => _suit.Secondary, 2 => _suit.Accent, _ => _suit.Pads };

    private Fursuit WithBase(int slot, Rgb c) => slot switch
    {
        0 => new(_suit) { Main = c },
        1 => new(_suit) { Secondary = c },
        2 => new(_suit) { Accent = c },
        _ => new(_suit) { Pads = c },
    };

    private void Colours(VBoxContainer rows)
    {
        rows.AddChild(UiKit.Section("Colours"));
        var chips = UiKit.HBox(6);
        var group = new ButtonGroup();
        string[] names = ["Main", "Second", "Accent", "Pads"];
        for (int i = 0; i < 4; i++)
        {
            int slot = i;
            var chip = new Button
            {
                Text = names[i], ToggleMode = true, ButtonGroup = group, FocusMode = Control.FocusModeEnum.All, ButtonPressed = i == 0,
                CustomMinimumSize = new Vector2(96, 36), IconAlignment = HorizontalAlignment.Left, ExpandIcon = false,
            };
            chip.Toggled += on =>
            {
                if (!on) return;
                _baseSel = slot;
                _baseEditor.Refresh();
            };
            _baseChips[i] = chip;
            chips.AddChild(chip);
        }
        rows.AddChild(chips);
        _baseEditor = new ColourEditor(this, () => BaseColour(_baseSel), c =>
        {
            Set(WithBase(_baseSel, c), false);
            _baseChips[_baseSel].Icon = UiTheme.Dot(c.ToColor(), 14);
        }, Commit);
        rows.AddChild(_baseEditor.Root);
    }

    // ---- paint ----

    private void Paint(VBoxContainer rows)
    {
        rows.AddChild(UiKit.Section("Paint"));
        _layerList = UiKit.VBox(2);
        rows.AddChild(_layerList);
        _addLayer = UiKit.Button("Add layer");
        _addLayer.Pressed += () =>
        {
            if (_suit.Layers.Count >= Fursuit.MaxLayers) return;
            var list = _suit.Layers.ToList();
            list.Add(new(FursuitRegion.WholeBody, FursuitPattern.Stripes, _suit.Accent, 6, 0, true));
            _sel = list.Count - 1;
            Set(_suit.WithLayers(list), false);
            RebuildLayerList(true);
            LoadLayer();
            Commit();
        };
        rows.AddChild(_addLayer);

        _layerEditor = UiKit.VBox(4);
        rows.AddChild(_layerEditor);
        _regionOption = UiKit.OptionRow(_layerEditor, "Region", Names<FursuitRegion>(), 0, i => EditLayer(l => l with { Region = (FursuitRegion)i }, true), null, () => { });
        _patternOption = UiKit.OptionRow(_layerEditor, "Pattern", Names<FursuitPattern>(), 0, i => EditLayer(l => l with { Pattern = (FursuitPattern)i }, true), null, () => { });
        _layerColour = new ColourEditor(this, () => Layer().Colour, c => EditLayer(l => l with { Colour = c }, false), Commit);
        _layerEditor.AddChild(_layerColour.Root);
        var size = UiKit.SliderRow(_layerEditor, "Size", 0, 15, 1, 6, v => EditLayer(l => l with { Size = (byte)v }, false), D0, null, CommitLive);
        _sizeSlider = SliderOf(size);
        var off = UiKit.SliderRow(_layerEditor, "Offset", 0, 7, 1, 0, v => EditLayer(l => l with { Offset = (byte)v }, false), D0, null, CommitLive);
        _offsetSlider = SliderOf(off);
        var mirror = UiKit.Row("Both sides", "Off paints the left side only");
        var holder = UiKit.HBox(0);
        holder.CustomMinimumSize = new Vector2(UiKit.ControlWidth, 0);
        holder.Alignment = BoxContainer.AlignmentMode.End;
        _mirrorToggle = new CheckButton { FocusMode = Control.FocusModeEnum.All };
        _mirrorToggle.Toggled += on => EditLayer(l => l with { Mirror = on }, true);
        holder.AddChild(_mirrorToggle);
        mirror.AddChild(holder);
        _layerEditor.AddChild(mirror);

        var buttons = UiKit.HBox(8);
        buttons.Alignment = BoxContainer.AlignmentMode.End;
        var up = UiKit.Button("Move up");
        var down = UiKit.Button("Move down");
        var remove = UiKit.Button("Remove layer");
        up.Pressed += () => MoveLayer(-1);
        down.Pressed += () => MoveLayer(1);
        remove.Pressed += () =>
        {
            var list = _suit.Layers.ToList();
            if (_sel < 0 || _sel >= list.Count) return;
            list.RemoveAt(_sel);
            _sel = Math.Clamp(_sel, 0, Math.Max(0, list.Count - 1));
            Set(_suit.WithLayers(list), false);
            RebuildLayerList(true);
            LoadLayer();
            Commit();
        };
        buttons.AddChild(up);
        buttons.AddChild(down);
        buttons.AddChild(remove);
        _layerEditor.AddChild(buttons);
    }

    private void CommitLive() { if (!_refreshing) Commit(); }

    private static string D0(double v) => v.ToString("F0", CultureInfo.InvariantCulture);

    private PaintLayer Layer() => _sel >= 0 && _sel < _suit.Layers.Count ? _suit.Layers[_sel] : default;

    private void EditLayer(Func<PaintLayer, PaintLayer> change, bool commit)
    {
        if (_refreshing || _sel < 0 || _sel >= _suit.Layers.Count) return;
        var list = _suit.Layers.ToList();
        list[_sel] = change(list[_sel]);
        Set(_suit.WithLayers(list), false);
        if (_sel < _layerList.GetChildCount() && _layerList.GetChild(_sel) is Button b) Describe(b, _suit.Layers[_sel], _sel);
        if (commit) Commit();
    }

    private void MoveLayer(int by)
    {
        int to = _sel + by;
        if (_sel < 0 || to < 0 || to >= _suit.Layers.Count) return;
        var list = _suit.Layers.ToList();
        (list[_sel], list[to]) = (list[to], list[_sel]);
        _sel = to;
        Set(_suit.WithLayers(list), false);
        RebuildLayerList(true);
        Commit();
    }

    private static void Describe(Button b, PaintLayer l, int index)
    {
        b.Text = $"{index + 1}  {Spaced(l.Region.ToString())} · {Spaced(l.Pattern.ToString())}";
        b.Icon = UiTheme.Dot(l.Colour.ToColor(), 14);
    }

    /// <summary>The layer buttons again (the list changed length or order); focus goes to the selected one when the player used it.</summary>
    private void RebuildLayerList(bool refocus)
    {
        foreach (var c in _layerList.GetChildren()) { _layerList.RemoveChild(c); c.QueueFree(); }
        var group = new ButtonGroup();
        for (int i = 0; i < _suit.Layers.Count; i++)
        {
            int index = i;
            var b = new Button
            {
                ToggleMode = true, ButtonGroup = group, FocusMode = Control.FocusModeEnum.All, CustomMinimumSize = new Vector2(0, 34),
                Alignment = HorizontalAlignment.Left, IconAlignment = HorizontalAlignment.Left, ExpandIcon = false,
            };
            Describe(b, _suit.Layers[i], i);
            b.SetPressedNoSignal(i == _sel);
            b.Toggled += on => { if (on && !_refreshing) { _sel = index; _refreshing = true; LoadLayer(); _refreshing = false; } };
            _layerList.AddChild(b);
            if (refocus && i == _sel) b.CallDeferred(Control.MethodName.GrabFocus);
        }
        _addLayer.Disabled = _suit.Layers.Count >= Fursuit.MaxLayers;
        _addLayer.Text = _suit.Layers.Count >= Fursuit.MaxLayers ? $"Add layer (all {Fursuit.MaxLayers} used)" : "Add layer";
        _layerEditor.Visible = _suit.Layers.Count > 0;
        if (_suit.Layers.Count == 0 && refocus) _addLayer.CallDeferred(Control.MethodName.GrabFocus);
    }

    private void LoadLayer()
    {
        bool was = _refreshing;
        _refreshing = true;
        var l = Layer();
        _regionOption.Selected = (int)l.Region;
        _patternOption.Selected = (int)l.Pattern;
        Put(_sizeSlider, l.Size);
        Put(_offsetSlider, l.Offset);
        _mirrorToggle.SetPressedNoSignal(l.Mirror);
        _layerColour.Refresh();
        _refreshing = was;
    }

    // ---- saved designs and the share code ----

    private void Designs(VBoxContainer rows)
    {
        rows.AddChild(UiKit.Section("Saved designs"));
        _designOption = UiKit.OptionRow(rows, "Design", ["(none saved)"], 0, _ => { }, null, () => { });
        var line = UiKit.HBox(8);
        line.Alignment = BoxContainer.AlignmentMode.End;
        _loadDesign = UiKit.Button("Load");
        var save = UiKit.Button("Save as…");
        _deleteDesign = UiKit.Button("Delete");
        _loadDesign.Pressed += () =>
        {
            if (_designOption.Selected < 0 || _designOption.Selected >= _designs.Count) return;
            if (Fursuit.Decode(_designs[_designOption.Selected].Code) is not { } suit) { Say("That design could not be read", false); return; }
            Set(suit, true);
            RefreshAll();
            Commit();
            Say($"Loaded {_designs[_designOption.Selected].Name}", true);
        };
        save.Pressed += () => Modal.Prompt(_root, "Save design", "Name this look; an existing name is replaced", NameGuess(), "Name",
            s => FursuitDesigns.CleanName(s).Length == 0 ? "Give it a name" : null,
            name =>
            {
                if (!FursuitDesigns.Upsert(_designs, name, _suit.Encode())) { Say($"No room: at most {FursuitDesigns.MaxDesigns} designs", false); return; }
                FursuitDesignStore.Save(_designs);
                FillDesigns(FursuitDesigns.CleanName(name));
                Say($"Saved {FursuitDesigns.CleanName(name)}", true);
            }, maxLength: FursuitDesigns.MaxNameLength);
        _deleteDesign.Pressed += () =>
        {
            if (_designOption.Selected < 0 || _designOption.Selected >= _designs.Count) return;
            string name = _designs[_designOption.Selected].Name;
            Modal.Confirm(_root, "Delete design", $"Delete \"{name}\"? This cannot be undone.", "Delete", () =>
            {
                FursuitDesigns.Remove(_designs, name);
                FursuitDesignStore.Save(_designs);
                FillDesigns(null);
                Say($"Deleted {name}", true);
            }, danger: true);
        };
        line.AddChild(_loadDesign);
        line.AddChild(save);
        line.AddChild(_deleteDesign);
        rows.AddChild(line);
        FillDesigns(null);
    }

    private string NameGuess()
    {
        int at = Fursuits.Presets.ToList().FindIndex(p => p.Suit.Equals(_suit));
        return at >= 0 ? Fursuits.Presets[at].Name : "My suit";
    }

    private void FillDesigns(string? select)
    {
        _designOption.Clear();
        if (_designs.Count == 0) _designOption.AddItem("(none saved)");
        foreach (var d in _designs) _designOption.AddItem(d.Name);
        int at = select == null ? 0 : _designs.FindIndex(d => d.Name.Equals(select, StringComparison.OrdinalIgnoreCase));
        _designOption.Selected = Math.Max(0, at);
        _loadDesign.Disabled = _deleteDesign.Disabled = _designs.Count == 0;
    }

    private void Share(VBoxContainer rows)
    {
        rows.AddChild(UiKit.Section("Share"));
        _codeEdit = UiKit.TextRow(rows, "Code", _suit.Encode(), "Paste a suit code", "Anyone can paste it to wear the same suit");
        _codeEdit.TextSubmitted += Apply;
        var line = UiKit.HBox(8);
        line.Alignment = BoxContainer.AlignmentMode.End;
        var copy = UiKit.Button("Copy");
        var paste = UiKit.Button("Paste");
        var use = UiKit.Button("Use code");
        copy.Pressed += () =>
        {
            DisplayServer.ClipboardSet(_suit.Encode());
            Say("Code copied", true);
        };
        paste.Pressed += () =>
        {
            string text = DisplayServer.ClipboardGet();
            _codeEdit.Text = text;
            Apply(text);
        };
        use.Pressed += () => Apply(_codeEdit.Text);
        line.AddChild(copy);
        line.AddChild(paste);
        line.AddChild(use);
        rows.AddChild(line);
        _status = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim, wrap: true);
        rows.AddChild(_status);
    }

    private void Apply(string text)
    {
        if (Fursuit.Decode(text) is not { } suit)
        {
            Say(string.IsNullOrWhiteSpace(text) ? "Nothing to use: the clipboard or the field is empty" : "That is not a suit code", false);
            return;
        }
        Set(suit, true);
        RefreshAll();
        Commit();
        Say("Code loaded", true);
    }

    private void Say(string text, bool good)
    {
        _status.Text = (good ? "" : "! ") + text;
        _status.AddThemeColorOverride("font_color", good ? UiTheme.Good : UiTheme.Warn);
    }

    // ---- a colour: three HSV sliders, a chip with its hex, quick swatches ----

    private sealed class ColourEditor
    {
        public readonly VBoxContainer Root = UiKit.VBox(2);
        private readonly FursuitPage _page;
        private readonly Func<Rgb> _get;
        private readonly Action<Rgb> _set;
        private readonly HSlider _h, _s, _v;
        private readonly ColorRect _chip = new() { CustomMinimumSize = new Vector2(44, 26), MouseFilter = Control.MouseFilterEnum.Ignore };
        private readonly Label _hex = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim);

        public ColourEditor(FursuitPage page, Func<Rgb> get, Action<Rgb> set, Action commit)
        {
            _page = page;
            (_get, _set) = (get, set);
            void Live(double _)
            {
                if (_page._refreshing) return;
                var c = Color.FromHsv((float)(_h!.Value / 360.0), (float)(_s!.Value / 100.0), (float)(_v!.Value / 100.0));
                _set(Of(c));
                Show(Of(c));
            }
            void Done() { if (!_page._refreshing) commit(); }
            _h = SliderOf(UiKit.SliderRow(Root, "Hue", 0, 359, 1, 0, Live, D0, null, Done));
            _s = SliderOf(UiKit.SliderRow(Root, "Saturation", 0, 100, 1, 0, Live, D0, null, Done));
            _v = SliderOf(UiKit.SliderRow(Root, "Value", 0, 100, 1, 0, Live, D0, null, Done));

            var swatchRow = UiKit.HBox(4);
            swatchRow.AddChild(_chip);
            swatchRow.AddChild(_hex);
            swatchRow.AddChild(UiKit.Spacer(w: 8));
            foreach (var (name, rgb) in Swatches)
            {
                var b = new Button { TooltipText = name, FocusMode = Control.FocusModeEnum.All, CustomMinimumSize = new Vector2(26, 26) };
                var look = UiTheme.Flat(rgb.ToColor(), 5, 2, 2);
                b.AddThemeStyleboxOverride("normal", look);
                b.AddThemeStyleboxOverride("hover", look);
                b.AddThemeStyleboxOverride("pressed", look);
                var colour = rgb;
                b.Pressed += () =>
                {
                    if (_page._refreshing) return;
                    _set(colour);
                    Refresh();
                    commit();
                };
                swatchRow.AddChild(b);
            }
            Root.AddChild(swatchRow);
        }

        private static Rgb Of(Color c) => new((byte)Math.Round(c.R * 255f), (byte)Math.Round(c.G * 255f), (byte)Math.Round(c.B * 255f));

        private void Show(Rgb c)
        {
            _chip.Color = c.ToColor();
            _hex.Text = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        }

        /// <summary>Reads the colour back into the sliders (a new target, a preset, a swatch).</summary>
        public void Refresh()
        {
            bool was = _page._refreshing;
            _page._refreshing = true;
            var rgb = _get();
            var c = rgb.ToColor();
            Put(_h, Math.Min(359, c.H * 360f));
            Put(_s, c.S * 100f);
            Put(_v, c.V * 100f);
            Show(rgb);
            _page._refreshing = was;
        }
    }
}
