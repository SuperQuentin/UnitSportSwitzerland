using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using FaceGenome = UnitSport.Avatar.Face.FaceGenome;

namespace UnitSport.Ui;

/// <summary>
/// The Character menu's page (#1127, <see cref="CharacterScreen"/>; a Settings tab from #806, the inventory's Body row in #394): who your figure is, one
/// option per part (build, face, eyes, skin, hair, its colour) beside a small turning preview.
/// Each change packs <see cref="GameSettings.AppearanceBits"/>, tells the world
/// (<see cref="GameSettings.Changed"/>: <c>ClientWorld.PublishAppearance</c> puts it on your
/// player, which replicates it) and saves that one key, never this run's command-line overrides.
/// </summary>
public static class CharacterPage
{
    private static readonly string[] Parts = { "Build", "Face", "Eyes", "Skin", "Hair", "Colour" };

    public static void Fill(VBoxContainer rows)
    {
        var split = UiKit.HBox(18);
        rows.AddChild(split);
        var left = UiKit.VBox(0);
        left.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        split.AddChild(left);
        // told what to show before it enters the tree: on a page shown at once it builds its world right there
        var preview = new FigurePreview { Shown = () => Current(rows) };
        split.AddChild(preview);

        var a = Current(rows);
        var options = new OptionButton[Parts.Length];
        for (int i = 0; i < Parts.Length; i++)
        {
            int part = i;
            options[i] = UiKit.OptionRow(left, Parts[i], Names(part), Index(a, part), chosen =>
            {
                var next = With(Current(rows), part, chosen);
                GameSettings.Current.AppearanceBits = next.Pack();
                preview.ShowFigure(next);
            }, i == 0 ? "Everyone online sees the figure you choose" : null, Commit);
        }
        Tint(options, a);
        // the network id (and with it the figure of someone who never chose) changes on joining a server
        void ShowOptions()
        {
            var now = Current(rows);
            for (int i = 0; i < options.Length; i++) options[i].Selected = Index(now, i);
            Tint(options, now);
        }
        foreach (var o in options) o.ItemSelected += _ => Tint(options, Current(rows));

        // #2550: saved looks, below the parts; re-read from disk whenever the page opens (the refsheet tool installs into the file)
        var looks = UiKit.VBox(4);
        left.AddChild(UiKit.Spacer(10));
        left.AddChild(UiKit.Section("Saved looks"));
        left.AddChild(looks);
        var saved = SavedLooksStore.Load();
        void Apply(Appearance next)
        {
            GameSettings.Current.AppearanceBits = next.Pack();
            preview.ShowFigure(next);
            ShowOptions();
            Commit();
        }
        void Rebuild(bool focus) => FillSaved(looks, saved, rows, Apply, () => Current(rows), Rebuild, focus);
        Rebuild(false);
        rows.VisibilityChanged += () =>
        {
            if (!rows.IsVisibleInTree()) return;
            ShowOptions();
            saved = SavedLooksStore.Load();
            Rebuild(false);
        };
    }

    /// <summary>The "Saved looks" list: a row per look (Apply, Delete) and "Save current as...".</summary>
    private static void FillSaved(VBoxContainer box, SavedLooks saved, Control from, Action<Appearance> apply, Func<Appearance> current, Action<bool> rebuild, bool focus)
    {
        foreach (var c in box.GetChildren()) { box.RemoveChild(c); c.QueueFree(); }
        Control host() => Host(from);   // at press time: Fill runs before the page is in the tree
        if (saved.Items.Count == 0)
            box.AddChild(UiKit.Text("None yet. Save the look above, or install one made from a photo (tools/refsheet).", UiTheme.FontSmall, UiTheme.TextFaint, wrap: true));
        foreach (var item in saved.Items.ToArray())
        {
            var row = UiKit.HBox(6);
            var name = UiKit.Text(item.Name, UiTheme.FontBody, UiTheme.Text);
            name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            name.ClipText = true;
            row.AddChild(name);
            var applyButton = UiKit.Button("Apply", minWidth: 72);
            applyButton.Pressed += () => apply(SavedLooksStore.ToAppearance(item.Look));
            row.AddChild(applyButton);
            var delete = UiKit.Button("Delete", minWidth: 72);
            delete.Pressed += () => Modal.Confirm(host(), "Delete this look?", $"\"{item.Name}\" is removed from your saved looks. Your figure stays as it is.", "Delete",
                () => { saved.Remove(item.Name); SavedLooksStore.Save(saved); rebuild(true); }, danger: true);
            row.AddChild(delete);
            box.AddChild(row);
        }
        var save = UiKit.Button("Save current as...", primary: false);
        save.Pressed += () => Modal.Prompt(host(), "Save this look", "Names it in your saved looks. An existing name is replaced.", "", "e.g. Me at the festival",
            n => SavedLooks.Clean(n).Length == 0 ? "Give it a name" : null,
            n =>
            {
                string name = SavedLooks.Clean(n);
                void Store()
                {
                    saved.Set(name, SavedLooksStore.ToCode(current()));
                    SavedLooksStore.Save(saved);
                    rebuild(true);
                }
                if (saved.Has(name)) Modal.Confirm(host(), "Replace this look?", $"\"{name}\" already exists.", "Replace", Store);
                else Store();
            }, maxLength: SavedLooks.MaxNameLength);
        box.AddChild(UiKit.Spacer(4));
        box.AddChild(save);
        // the button a pad was on is gone after a delete or a replace: focus goes to this one
        if (focus) save.CallDeferred(Control.MethodName.GrabFocus);
    }

    /// <summary>The screen to put a popup on (a page's rows sit in a scroll container: a popup there would be laid out as a row).</summary>
    private static Control Host(Control from)
    {
        for (Node? n = from; n != null; n = n.GetParent()) if (n is Screen s) return s;
        return from.GetTree().Root.GetChildOrNull<Control>(0) ?? from;
    }

    private static void Commit()
    {
        GameSettings.NotifyChanged();
        GameSettings.SaveOnly(nameof(GameSettings.AppearanceBits), GameSettings.Current.AppearanceBits);
    }

    /// <summary>What the player looks like now: their choice, or the figure their network id gives them.</summary>
    /// <summary>The player's figure: their choice, or the one their network id gives them (also the profile picture, #1209).</summary>
    public static Appearance Mine(Node any) => Current(any);

    private static Appearance Current(Node any) =>
        Appearance.Unpack(GameSettings.Current.AppearanceBits)
        ?? Appearance.For(any.IsInsideTree() && any.Multiplayer.HasMultiplayerPeer() ? any.Multiplayer.GetUniqueId() : 1);

    private static string[] Names(int part) => part switch
    {
        0 => Enum.GetNames<BodyBuild>(),
        1 => Enumerable.Range(0, FaceGenome.PresetCount).Select(i => Capital(FaceGenome.PresetName(i))).ToArray(),
        2 => Appearance.EyeNames,
        3 => Appearance.SkinNames,
        4 => Enum.GetNames<HairStyle>(),
        _ => Appearance.HairColourNames,
    };

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    private static int Index(Appearance a, int part) => part switch
    {
        0 => (int)a.Build,
        1 => Mathf.PosMod(a.Face, FaceGenome.PresetCount),
        2 => Mathf.PosMod(a.Eyes, Appearance.EyeColours.Length),
        3 => Mathf.PosMod(a.Skin, Appearance.SkinTones.Length),
        4 => (int)a.Hair,
        _ => Mathf.PosMod(a.HairColour, Appearance.HairColours.Length),
    };

    private static Appearance With(Appearance a, int part, int i) => part switch
    {
        0 => a with { Build = (BodyBuild)i },
        1 => a with { Face = i },
        2 => a with { Eyes = i },
        3 => a with { Skin = i },
        4 => a with { Hair = (HairStyle)i },
        _ => a with { HairColour = i },
    };

    /// <summary>The colour rows show their colour.</summary>
    private static void Tint(OptionButton[] options, Appearance a)
    {
        options[2].AddThemeColorOverride("font_color", a.EyeColour.Lerp(Colors.White, 0.35f));   // black eyes stay readable
        options[3].AddThemeColorOverride("font_color", a.SkinColour.Lerp(Colors.White, 0.2f));
        options[5].AddThemeColorOverride("font_color", a.HairTint.Lerp(Colors.White, 0.25f));
    }
}

/// <summary>
/// The figure on a turntable in its own small world: a SubViewport built while the Character menu
/// is on screen and freed as soon as it is not, so the menu costs nothing elsewhere. It draws with
/// the shared figure material as it is (no face_idle change, unlike <see cref="AvatarPreview"/>).
/// </summary>
public partial class FigurePreview : SubViewportContainer
{
    private const float TurnSpeed = 0.6f;   // rad/s
    private static readonly Vector2I Pixels = new(250, 340);

    /// <summary>The figure to show when the preview (re)appears.</summary>
    public Func<Appearance>? Shown;

    /// <summary>The fursuit to wear (#2178, the Fursuit page); null shows the figure bare.</summary>
    public Func<Fursuit?>? SuitShown;

    private SubViewport? _viewport;
    private MeshInstance3D? _figure;
    private Camera3D? _camera;
    private Appearance? _look;
    private Fursuit? _suit;
    private ShaderMaterial? _suitMaterial;

    public FigurePreview()
    {
        Stretch = true;
        CustomMinimumSize = Pixels;
        SizeFlagsVertical = SizeFlags.ShrinkBegin;
        MouseFilter = MouseFilterEnum.Ignore;
        FocusMode = FocusModeEnum.None;
        VisibilityChanged += Sync;
        TreeEntered += Sync;
        TreeExiting += Free3D;
    }

    private void Sync()
    {
        if (IsInsideTree() && IsVisibleInTree()) { if (_viewport == null) Build(); }
        else Free3D();
    }

    private void Build()
    {
        _viewport = new SubViewport
        {
            Size = Pixels, OwnWorld3D = true, TransparentBg = true,
            Msaa3D = Viewport.Msaa.Disabled, RenderTargetUpdateMode = SubViewport.UpdateMode.WhenVisible,
        };
        _viewport.AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.ClearColor,
                AmbientLightSource = Godot.Environment.AmbientSource.Color,
                AmbientLightColor = new Color(0.6f, 0.62f, 0.66f),
                AmbientLightEnergy = 0.9f,
            },
        });
        _viewport.AddChild(new DirectionalLight3D { Rotation = new Vector3(Mathf.DegToRad(-35), Mathf.DegToRad(-30), 0), LightEnergy = 1.1f });
        // room over the head for an alien's dome and antennae (#880)
        var camera = new Camera3D { Position = new Vector3(0, 1.12f, 3.9f), Fov = 36, Current = true };
        _camera = camera;
        _viewport.AddChild(camera);
        camera.RotationDegrees = new Vector3(-4, 0, 0);
        _figure = new MeshInstance3D { MaterialOverride = HumanMeshBuilder.FigureMaterial(), Rotation = new Vector3(0, Mathf.Pi, 0) };
        _viewport.AddChild(_figure);
        AddChild(_viewport);
        _suit = SuitShown?.Invoke();
        if (Shown?.Invoke() is { } a) ShowFigure(a);
        SetProcess(true);
    }

    private void Free3D()
    {
        SetProcess(false);
        if (_viewport == null) return;
        _viewport.QueueFree();
        _viewport = null;
        _figure = null;
        _camera = null;
        _suitMaterial = null;
    }

    /// <summary>Redraws the figure (on a change only: a mesh build is not per frame).</summary>
    public void ShowFigure(Appearance a)
    {
        _look = a;
        Redraw();
    }

    /// <summary>
    /// Wears <paramref name="suit"/> (null: bare). <paramref name="rebuild"/> false is for a slider being dragged: the suit's colours and
    /// paint layers only rewrite the live material's texture (<see cref="FursuitPaint.Update"/>), no mesh is built; a part or tune change
    /// calls it once with true.
    /// </summary>
    public void ShowSuit(Fursuit? suit, bool rebuild = true)
    {
        _suit = suit;
        if (_figure == null) return;
        if (!rebuild && suit != null && _suitMaterial != null) FursuitPaint.Update(_suitMaterial, suit);
        else if (rebuild) Redraw();
    }

    private void Redraw()
    {
        if (_figure == null) return;
        var a = _look ?? Shown?.Invoke() ?? Appearance.Default;
        // the suit is set explicitly (null too): the rider registry may hold the local player's own
        _figure.Mesh = HumanMeshBuilder.Build(HumanPalette.ForRider(1).With(a) with { Fursuit = _suit });
        // a suit's head is bigger and its ears and tail reach further: more room all round
        if (_camera != null) { _camera.Fov = _suit != null ? 46 : 36; _camera.Position = new Vector3(0, _suit != null ? 1.08f : 1.12f, 3.9f); }
        if (_suit is { } suit)
        {
            if (_suitMaterial == null) _suitMaterial = FursuitPaint.Create(suit);
            else FursuitPaint.Update(_suitMaterial, suit);
            _figure.MaterialOverride = _suitMaterial;
        }
        else
        {
            _suitMaterial = null;
            _figure.MaterialOverride = HumanMeshBuilder.FigureMaterial();
        }
    }

    public override void _Ready() => SetProcess(_viewport != null);

    public override void _Process(double delta)
    {
        if (_figure != null) _figure.RotateY((float)delta * TurnSpeed);
    }
}
