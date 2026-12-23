using System.Globalization;
using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Earth;
using UnitSport.Ui;

namespace UnitSport.Core;

/// <summary>
/// The debug menu (#339): F9 or <c>/debug</c>. Overlays (tile boundaries and labels, the world
/// origin), terrain layers on and off, view modes (wireframe, clay, vertex colours, overdraw),
/// frozen streaming, a live readout of where the camera is, and the time scale.
///
/// <para>
/// Offered alone, and to an admin on a server (<see cref="Allowed"/>): hiding buildings or the
/// ground, or the wireframe view, would be a wallhack in a match. Losing the right turns every
/// tool off. Everything here is this screen's alone; nothing is sent anywhere.
/// </para>
///
/// <para>
/// The panel is a mouse tool: its controls never take keyboard focus, so the player keeps
/// walking or flying with it open and Space never flips a switch. The tools stay on when it
/// closes; leaving the world puts everything back. <c>--debugview a,b,...</c> turns tools on
/// from boot (see <see cref="ApplyArgs"/>), for screenshots.
/// </para>
/// </summary>
public partial class DebugMenu : CanvasLayer
{
    private const double ReadoutSeconds = 0.25;
    private const double FlickerDelaySeconds = 30;

    /// <summary>The menu may be offered: alone, or as a server's admin, never in a Battle Royale match (hidden ground is a wallhack).</summary>
    public static bool Allowed => Permissions.AdminTools;

    private readonly ChunkManager _chunks;
    private readonly EarthWorld? _earth;
    private readonly Func<World.Globe?> _globe;
    private readonly WorldOrigin _origin;
    private readonly Func<Node3D?> _nearTrees;
    private readonly Action<string> _say;
    private readonly Action<double> _askSpeed;
    private DebugOverlay _overlay = null!;
    private ZFightOverlay _zfight = null!;
    private LanePlanDebug _lanes = null!;
    private World.RailDebug _rails = null!;   // #2063: rail network views (World/RailDebug)
    private World.AirportDebug _airports = null!;   // #2580: the airports' networks

    private Control _panel = null!;
    private Label _readout = null!;
    private OptionButton _viewPicker = null!, _timePicker = null!, _perfPicker = null!;
    private readonly Dictionary<string, CheckBox> _toggles = new();
    private readonly Dictionary<string, bool> _defaults = new();
    private double _sinceReadout = ReadoutSeconds;
    private Input.MouseModeEnum _mouseBefore;

    private TileLayers _hiddenLayers;
    private bool _hideHorizon, _hideReal, _hideGenerated;
    private DebugViewMode _view;
    private static readonly double[] TimeScales = [0.1, 0.25, 0.5, 1, 2, 4];
    private bool _timeScaled;

    public bool IsOpen => _panel.Visible;

    // for --debugcheck (DebugMenuCheck), which clicks them like a player would
    internal CheckBox SwitchBox(string key) => _toggles[key];
    internal OptionButton ViewPicker => _viewPicker;
    internal DebugViewMode View => _view;
    internal DebugOverlay Overlay => _overlay;
    internal LanePlanDebug Lanes => _lanes;
    internal World.AirportDebug Airports => _airports;
    internal string ReadoutText => _readout.Text;

    public DebugMenu(ChunkManager chunks, WorldOrigin origin, Func<Node3D?> nearTrees, Action<string> say,
        Action<double>? askSpeed = null, EarthWorld? earth = null, Func<World.Globe?>? globe = null)
    {
        _chunks = chunks;
        _earth = earth;
        _globe = globe ?? (() => null);
        _origin = origin;
        _nearTrees = nearTrees;
        _say = say;
        _askSpeed = askSpeed ?? (scale => SimClock.Schedule(scale, Net.ClockSync.ServerNow));
        Name = "DebugMenu";
    }

    public DebugMenu() : this(null!, null!, () => null, _ => { }) { }

    public override void _Ready()
    {
        // over the chat (15), under the place search (20) and the menus
        Layer = 16;
        _overlay = new DebugOverlay(_chunks, _origin, _earth);
        // the overlay draws in the world: it belongs under the world, not this canvas layer
        GetParent().CallDeferred(Node.MethodName.AddChild, _overlay);
        _zfight = new ZFightOverlay(_origin);
        GetParent().CallDeferred(Node.MethodName.AddChild, _zfight);
        _lanes = new LanePlanDebug(_chunks, _origin, _earth);
        GetParent().CallDeferred(Node.MethodName.AddChild, _lanes);
        GetParent().CallDeferred(Node.MethodName.AddChild, _rails = new World.RailDebug());
        GetParent().CallDeferred(Node.MethodName.AddChild, _airports = new World.AirportDebug(_earth?.Ground ?? _chunks.Ground, _origin));

        var panel = new PanelContainer { Visible = false, Theme = UiTheme.Get() };
        panel.AddThemeStyleboxOverride("panel", UiTheme.GlassPanel(0.78f, 10, 10));
        panel.AnchorTop = 0;
        panel.AnchorBottom = 1;
        panel.OffsetLeft = 16;
        panel.OffsetTop = 16;
        panel.OffsetRight = 16 + 340;
        panel.OffsetBottom = -16;
        AddChild(panel);
        _panel = panel;

        var outer = UiKit.VBox(6);
        panel.AddChild(outer);
        var header = UiKit.HBox(8);
        header.AddChild(UiTheme.Title("Debug", 18));
        header.AddChild(UiKit.Spacer(expand: true));
        var hint = UiKit.Text("", UiTheme.FontTiny, UiTheme.TextFaint);
        hint.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        hint.Text = $"{InputHints.Label(PlayerInput.DebugMenu, InputDevice.KeyboardMouse)} or Esc closes";
        header.AddChild(hint);
        outer.AddChild(header);

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        outer.AddChild(scroll);
        var rows = UiKit.VBox(2);
        rows.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scroll.AddChild(rows);

        rows.AddChild(UiKit.Section("Overlays"));
        var overlays = Grid(rows);
        // the earth world (#1743): its ground is cube leaves, not LV95 tiles; each switch says what it acts on there
        bool earth = _earth != null;
        Switch(overlays, "tiles", earth ? "Leaf edges" : "Tile boundaries", false, on => _overlay.Tiles = on, earth
            ? "Each leaf loaded or loading outlined on its ground along its own edges, a mast at a corner:\n"
              + "green furnished, yellow its ground only, grey loading. Fill leaves are dashed."
            : "Each loaded tile outlined on its ground, coloured by the stride it is drawn at: green full\n"
              + "resolution, through yellow, to red coarse; grey not built yet. Generated tiles are dashed.");
        Switch(overlays, "labels", earth ? "Leaf labels" : "Tile labels", false, on => _overlay.Labels = on, earth
            ? "Cube key, real or fill, and furnished, ground only or loading, over the leaves round the camera."
            : "Tile id, stride and real or generated over the tiles around the camera.");
        Switch(overlays, "origin", earth ? "Earth anchor" : "World origin", false, on => _overlay.WorldOrigin = on, earth
            ? "The anchor frame's mast (seen through the ground), its east (red) and north (blue) axes,\n"
              + "and the circle past which the camera re-anchors it (3 km near the ground, 20 km in Space)."
            : "The floating origin's mast (seen through the ground), its east (red) and north (blue)\n"
              + "axes, and the circle past which the camera moves it.");
        Switch(overlays, "zfight", "Z-fighting", false, on => _zfight.On = on,
            $"Faces that fight for the depth buffer within {ZFightOverlay.Radius:0} m of the camera, in magenta through\n"
            + "everything: same-facing faces under 8 mm apart that overlap and can be seen (#788).\n"
            + "Rescanned as the camera moves; the places are in the log. Flicker shot below catches the rest.");
        Switch(overlays, "lanes", "Lane plan", false, on => _lanes.On = on,
            "The junction planner's cross-sections within 650 m, seen from above (#1181): every street, transition and core\n"
            + "as its strips coloured by kind (legend top right), the arriving lanes' moves as arrows, and at each\n"
            + "approach's mouth its strips left to right as the arriving driver sees them, under its LANE record.");

        rows.AddChild(UiKit.Spacer(6));
        rows.AddChild(UiKit.Section("Terrain"));
        var terrain = Grid(rows);
        LayerSwitch(terrain, "ground", "Ground", TileLayers.Ground);
        LayerSwitch(terrain, "roads", "Roads", TileLayers.Roads);
        LayerSwitch(terrain, "buildings", "Buildings", TileLayers.Buildings);
        LayerSwitch(terrain, "trees", "Trees", TileLayers.Trees);
        LayerSwitch(terrain, "water", "Water", TileLayers.Water);
        Switch(terrain, "horizon", earth ? "Globe" : "Far horizon", true, on => { _hideHorizon = !on; ApplyHidden(); }, earth
            ? "The globe: the far view beyond the loaded leaves, at every altitude."
            : "The decimated ring of the whole country beyond the streamed tiles.");
        var curvature = Switch(terrain, "curvature", "Earth curvature", Curvature.Drawn, on => Curvature.Drawn = on,
            "The ground drops away with distance as on the real Earth (246 m at 60 km). Off: the flat world, as before #187.");
        if (earth)
        {
            // the leaves are round themselves: nothing left for the switch to flatten (disabled, with the reason, not removed)
            curvature.Disabled = true;
            curvature.TooltipText = "Not on the earth world: its leaves stand in their true Earth positions, so the ground\n"
                + "is round itself; the shaders only add refraction's lift. Nothing to turn off.";
        }
        Switch(terrain, "real", earth ? "Real leaves" : "Real tiles", true, on => { _hideReal = !on; ApplyHidden(); }, earth
            ? "Leaves built from swisstopo data (a border leaf, part real, part fill, counts as real)."
            : "Tiles built from swisstopo data.");
        Switch(terrain, "generated", earth ? "Fill leaves" : "Generated tiles", true, on => { _hideGenerated = !on; ApplyHidden(); }, earth
            ? "Leaves the fill made round the region, where there is no real data."
            : "Tiles the generator made where there is no real data.");
        Switch(terrain, "fill", "Generated fill", GameSettings.Current.GeneratedFill, on =>
        {
            GameSettings.Current.GeneratedFill = on;
            GameSettings.Current.Commit();
        }, earth
            ? "The saved setting (also in Settings): off, no fill leaf is made from now on; those loaded stay until they are let go."
            : "The saved setting (also in Settings): off unloads every generated tile and stops making them.");

        rows.AddChild(UiKit.Spacer(6));
        rows.AddChild(UiKit.Section("View"));
        _viewPicker = Picker(rows, ["Normal", "Wireframe", "Clay (no textures)", "Vertex colours", "Overdraw"],
            0, i => SetView((DebugViewMode)i));
        _viewPicker.TooltipText =
            "Wireframe draws every triangle as lines: the full-resolution ground near the camera is tens of\n"
            + "millions of them (a few fps). Hide the ground to look at the rest. Switching to it rebuilds the tiles.\n"
            + "Clay and vertex colours replace every world shader: no patterns, photos, fog, wind or PS1 snap.";
        var pickers = UiKit.HBox(6);
        rows.AddChild(pickers);
        _timePicker = Picker(pickers, Array.ConvertAll(TimeScales, t => $"Time x{t.ToString(CultureInfo.InvariantCulture)}"),
            Array.IndexOf(TimeScales, 1.0), i => SetTimeScale(TimeScales[i]));
        _perfPicker = Picker(pickers, ["Perf: off", "Perf: FPS", "Perf: detailed"],
            (int)GameSettings.Current.PerfOverlay, i =>
            {
                GameSettings.Current.PerfOverlay = (PerfOverlayMode)i;
                GameSettings.Current.Commit();
            });

        AddTrafficSection(rows);
        AddDespawnSection(rows);

        rows.AddChild(UiKit.Spacer(6));
        rows.AddChild(UiKit.Section("Streaming"));
        Switch(rows, "freeze", earth ? "Freeze leaf streaming" : "Freeze tile streaming", false, on => SetFrozen(on), earth
            ? "What is loaded stays loaded: no leaf is asked for or let go. Fly away and look at it from outside."
            : "What is loaded stays loaded at the stride it has: fly away and look at it from outside.");
        var buttons = UiKit.HBox(6);
        buttons.AddChild(ActionButton(earth ? "Rebuild leaves" : "Rebuild tiles", RebuildWorld));
        buttons.AddChild(ActionButton("Copy position", CopyPosition));
        rows.AddChild(buttons);
        var flicker = ActionButton("Flicker shot", () => _ = TakeFlickerShot());
        flicker.TooltipText = "Hold still: 16 frames while the camera creeps a few millimetres, then a PNG with every\n"
            + "pixel that flipped back and forth in magenta (z-fighting, PS1 snap, shimmering textures, #788).";
        rows.AddChild(flicker);

        rows.AddChild(UiKit.Spacer(6));
        rows.AddChild(UiKit.Section("Camera"));
        _readout = UiKit.Text("", UiTheme.FontTiny, UiTheme.TextDim);
        _readout.AddThemeFontOverride("font", new SystemFont { FontNames = ["Consolas", "Courier New", "monospace"] });
        rows.AddChild(_readout);

        Permissions.Changed += OnPermissionsChanged;
        ApplyArgs();
    }

    public override void _ExitTree()
    {
        Permissions.Changed -= OnPermissionsChanged;
        if (IsOpen) Close();
        // what outlives this world: the root viewport, the kit's materials, the clock
        if (_view != DebugViewMode.Normal) DebugView.Apply(GetViewport(), null, DebugViewMode.Normal, _view);
        if (_timeScaled) _askSpeed(SimClock.Normal);
    }

    private void OnPermissionsChanged()
    {
        if (Allowed) return;
        Close();
        ResetAll();
    }

    // ------------------------------------------------------------------------------------
    // construction
    // ------------------------------------------------------------------------------------

    /// <summary>Two columns of switches: the panel stays short enough to leave the chat its corner.</summary>
    private static GridContainer Grid(Container into)
    {
        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 4);
        grid.AddThemeConstantOverride("v_separation", 0);
        into.AddChild(grid);
        return grid;
    }

    private static readonly StyleBoxFlat Row = UiTheme.Flat(new Color(0, 0, 0, 0), 6, 4, 1);
    private static readonly StyleBoxFlat RowHover = UiTheme.Flat(new Color(1, 1, 1, 0.05f), 6, 4, 1);

    private CheckBox Switch(Container into, string key, string text, bool on, Action<bool> set, string? tip = null)
    {
        // a mouse tool: never the keyboard's focus, or Space (jump) would flip the last one clicked
        var box = new CheckBox
        {
            Text = text, ButtonPressed = on, FocusMode = Control.FocusModeEnum.None, TooltipText = tip ?? "",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        box.AddThemeFontSizeOverride("font_size", UiTheme.FontSmall);
        box.AddThemeStyleboxOverride("normal", Row);
        box.AddThemeStyleboxOverride("pressed", Row);
        box.AddThemeStyleboxOverride("hover", RowHover);
        box.AddThemeStyleboxOverride("hover_pressed", RowHover);
        box.AddThemeStyleboxOverride("disabled", Row);
        // the theme's focus outline has menu-sized margins, which a button counts in its height
        box.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        box.Toggled += pressed => set(pressed);
        into.AddChild(box);
        _toggles[key] = box;
        _defaults[key] = on;
        return box;
    }

    private void LayerSwitch(Container into, string key, string text, TileLayers layer) =>
        Switch(into, key, text, true, on =>
        {
            _hiddenLayers = on ? _hiddenLayers & ~layer : _hiddenLayers | layer;
            ApplyHidden();
        });

    private static OptionButton Picker(Container into, string[] items, int selected, Action<int> set)
    {
        var picker = new OptionButton
        {
            FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 30),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        picker.AddThemeFontSizeOverride("font_size", UiTheme.FontSmall);
        foreach (string item in items) picker.AddItem(item);
        picker.Selected = selected;
        picker.ItemSelected += i => set((int)i);
        into.AddChild(picker);
        return picker;
    }

    private static Button ActionButton(string text, Action pressed)
    {
        var b = UiKit.Button(text);
        b.FocusMode = Control.FocusModeEnum.None;
        b.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        b.AddThemeFontSizeOverride("font_size", UiTheme.FontSmall);
        b.Pressed += pressed;
        return b;
    }

    // ------------------------------------------------------------------------------------
    // tools
    // ------------------------------------------------------------------------------------

    private void ApplyHidden()
    {
        _chunks.SetDebugHidden(_hiddenLayers, _hideReal, _hideGenerated);
        if (_chunks.Horizon != null) _chunks.Horizon.Visible = !_hideHorizon;
        // the earth world (#1743): the leaves' meshes and furnished nodes, and the globe as its far view
        _earth?.SetDebugHidden(_hiddenLayers, _hideReal, _hideGenerated);
        if (_globe() is { } globe) globe.DebugHidden = _hideHorizon;
        // the high-detail styles' trees near the camera are one node of their own
        if (_nearTrees() is { } near) near.Visible = (_hiddenLayers & TileLayers.Trees) == 0;
    }

    private void SetView(DebugViewMode mode)
    {
        if (mode == _view) return;
        DebugView.Apply(GetViewport(), RebuildWorld, mode, _view);
        _view = mode;
    }

    /// <summary>The streaming held where it is: the flat tiles' rings, and the earth world's leaves.</summary>
    private void SetFrozen(bool on)
    {
        _chunks.FreezeRings = on;
        if (_earth != null) _earth.Frozen = on;
    }

    /// <summary>The streamed world's meshes built again (the wireframe view needs it): the leaves on earth, else the tiles.</summary>
    private void RebuildWorld()
    {
        if (_earth != null) _earth.RebuildVisuals();
        else _chunks.RebuildVisuals();
    }

    /// <summary>
    /// The picker asks for a simulation speed; it never sets <see cref="Engine.TimeScale"/> itself
    /// (#579). The server owns the pace and hands it to every peer at one instant, so online an
    /// admin's pick goes out as <c>/speed</c> and comes back through <c>Net.ClockSync</c> like
    /// everyone else's. Offline that path is this process anyway.
    /// </summary>
    private void SetTimeScale(double scale)
    {
        _askSpeed(scale);
        _timeScaled = scale != 1;
    }

    /// <summary>
    /// A <see cref="FlickerShot"/> of the view, the panel hidden meanwhile, saved under
    /// <c>user://flicker/</c>; the share of the screen that flickers goes to the chat.
    /// </summary>
    private async Task TakeFlickerShot()
    {
        if (GetViewport().GetCamera3D() is not { } cam) return;
        bool shown = _panel.Visible;
        _panel.Visible = false;
        try
        {
            // a mid-range creep, 4 mm a frame: enough to trade tied faces from a few metres to a few hundred
            var shot = await FlickerShot.Take(this, cam, 20f);
            DirAccess.MakeDirRecursiveAbsolute("user://flicker");
            string path = ProjectSettings.GlobalizePath($"user://flicker/{DateTime.Now:yyyyMMdd-HHmmss}.png");
            shot.Heat.SavePng(path);
            string text = string.Create(CultureInfo.InvariantCulture, $"Flicker: {shot.Percent:0.00} % of the screen, {path}");
            _say(text);
            GD.Print($"[flicker] {text}");
        }
        finally
        {
            _panel.Visible = shown;
        }
    }

    private void CopyPosition()
    {
        if (GetViewport().GetCamera3D() is not { } cam) return;
        var (e, n) = _origin.ToLv95(cam.GlobalPosition);
        string text = string.Create(CultureInfo.InvariantCulture, $"--at {e:F0},{n:F0}");
        DisplayServer.ClipboardSet(text);
        _say($"Copied {text}");
    }

    /// <summary>Every tool back as it starts, and the world drawn as the style has it (the fill is a setting: kept).</summary>
    private void ResetAll()
    {
        foreach (var (key, box) in _toggles)
            if (key != "fill") box.SetPressedNoSignal(_defaults[key]);
        _overlay.Tiles = _overlay.Labels = _overlay.WorldOrigin = false;
        _zfight.On = false;
        _lanes.On = false;
        _rails.On = _rails.Source = _rails.Points = _rails.Platforms = _rails.Blocks = false;
        _airports.On = false;
        _hiddenLayers = TileLayers.None;
        _hideHorizon = _hideReal = _hideGenerated = false;
        ApplyHidden();
        SetFrozen(false);
        SetView(DebugViewMode.Normal);
        _viewPicker.Selected = 0;
        if (_timeScaled) _askSpeed(SimClock.Normal);
        _timeScaled = false;
        _timePicker.Selected = Array.IndexOf(TimeScales, 1.0);
        if (World.Traffic.Current is { } traffic) traffic.ShowPaths = traffic.ShowEndpoints = traffic.ShowLights = traffic.ShowMovers = traffic.ShowTrails = traffic.ShowModeGraphs = false;
        if (World.Traffic.Current is { } buses) buses.ShowBusLines = buses.ShowBusTimetable = buses.ShowBusDepartures = false;
    }

    // ------------------------------------------------------------------------------------
    // traffic endpoints (#971)
    // ------------------------------------------------------------------------------------

    /// <summary>
    /// Traffic (#971): each car's way, the lit paths and the endpoints drawn, and the traffic tool, an admin's held item that places,
    /// edits and removes generators and destinations (<see cref="Items.TrafficTool"/>: the user, placing them from here was
    /// impractical); all of them removed at once. They go to the server, which shares them with everyone's traffic.
    /// </summary>
    private void AddTrafficSection(VBoxContainer rows)
    {
        rows.AddChild(UiKit.Spacer(6));
        rows.AddChild(UiKit.Section("Traffic"));
        var grid = Grid(rows);
        Switch(grid, "paths", "Vehicle paths", false, on => { if (World.Traffic.Current is { } t) t.ShowPaths = on; },
            "Each car's way ahead: a generated car's way to its destination in that destination's colour,\n"
            + "any other's next legs in grey.");
        Switch(grid, "lights", "Green paths", false, on => { if (World.Traffic.Current is { } t) t.ShowLights = on; },
            "The paths through lit junctions that may go now: green on green (dashed where they must give way),\n"
            + "yellow on amber, none on red; the riders' paths thin and the crossings wide, by their own lights (#971).");
        Switch(grid, "movers", "Timing movers", false, on => { if (World.Traffic.Current is { } t) t.ShowMovers = on; },
            "At each phase change of the lights, the movers its timing was worked out for: the ending group's last one\n"
            + "(red, past its line as its amber ends) and the starting group's first (dark green, from its line at green),\n"
            + "meeting at the ringed conflict area just as the last one has left it (#979).");
        Switch(grid, "trails", "Timing trails", false, on => { if (World.Traffic.Current is { } t) t.ShowTrails = on; },
            "The timing movers' trails alone, in their lights' colours: the starting stream green from its line to its first one,\n"
            + "the ending one yellow on amber, then red, ahead of its last one; they never overlap (#979).");
        Switch(grid, "tracks", "Rail tracks", false, on => _rails.On = on, World.RailDebug.Tooltip);   // #2063
        Switch(grid, "railsource", "Rail data source", false, on => _rails.Source = on, World.RailDebug.SourceTooltip);   // #2063
        Switch(grid, "switches", "Rail switches", false, on => _rails.Points = on, World.RailDebug.PointsTooltip);   // #2063
        Switch(grid, "platforms", "Rail platforms", false, on => _rails.Platforms = on, World.RailDebug.PlatformsTooltip);   // #2063
        Switch(grid, "blocks", "Rail blocks", false, on => _rails.Blocks = on, World.RailDebug.BlocksTooltip);   // #2063
        Switch(grid, "airport", "Airport network", false, on => _airports.On = on, World.AirportDebug.Tooltip);   // #2580
        Switch(grid, "endpoints", "Traffic endpoints", false, on => { if (World.Traffic.Current is { } t) t.ShowEndpoints = on; },
            "Generators (green), destinations (red), both (yellow): a post with an arrow along its heading,\n"
            + "a destination's ring in the colour its cars' ways are drawn in. Always shown with the traffic tool in hand.");
        Switch(grid, "modegraphs", "Mode graphs", false, on => { if (World.Traffic.Current is { } t) t.ShowModeGraphs = on; },
            "The walkers' (orange), riders' (green) and trams' (blue) lane graphs within 300 m (#1060);\n"
            + "with Vehicle paths, each walker's, rider's and tram's way ahead in the same colours.");
        AddBusSwitches(grid);
        var buttons = UiKit.HBox(6);
        var tool = ActionButton("Traffic tool", () => Items.ItemController.Instance?.RunCommand?.Invoke("/spawn TrafficTool 1"));
        tool.TooltipText = "Into your hands: Use on a road places a generator (its settings open), on a placed one opens it.\n"
            + "Held, every generator and destination shows.";
        buttons.AddChild(tool);
        buttons.AddChild(ActionButton("Remove all endpoints", () => World.TrafficGenerators.Instance?.RequestRemove(0)));
        rows.AddChild(buttons);
    }

    /// <summary>
    /// Despawn (#1200): parked vehicles and dropped items taken out of the world, round the camera or
    /// everywhere. Only sends <c>/despawn</c>, so online the server checks the admin and answers in the chat.
    /// </summary>
    private void AddDespawnSection(VBoxContainer rows)
    {
        rows.AddChild(UiKit.Spacer(6));
        rows.AddChild(UiKit.Section("Despawn"));
        var buttons = UiKit.HBox(6);
        void Button(string label, string command, string tip)
        {
            var button = ActionButton(label, () => Items.ItemController.Instance?.RunCommand?.Invoke(command));
            button.TooltipText = $"{tip}\n{command}";
            buttons.AddChild(button);
        }
        Button("Vehicles near", "/despawn vehicles", "Every parked vehicle within 30 m.");
        Button("Items near", "/despawn items", "Every dropped item within 30 m.");
        Button("Everything everywhere", "/despawn all everywhere", "Every parked vehicle and dropped item in the world.");
        rows.AddChild(buttons);
    }

    /// <summary>
    /// <c>--debugview</c>: a comma list of tools to turn on at boot. <c>open</c> shows the panel;
    /// <c>tiles</c>, <c>labels</c>, <c>origin</c>, <c>zfight</c>, <c>lanes</c>, <c>freeze</c> switch those on; <c>no&lt;layer&gt;</c>
    /// hides one (<c>noground</c>, <c>noroads</c>, <c>nobuildings</c>, <c>notrees</c>, <c>nowater</c>,
    /// <c>nohorizon</c>, <c>noreal</c>, <c>nogenerated</c>); <c>wireframe</c>, <c>clay</c>,
    /// <c>colours</c>, <c>overdraw</c> pick the view; <c>flicker</c> takes a flicker shot after
    /// <see cref="FlickerDelaySeconds"/> (hold the camera with <c>--shot-queue</c>).
    /// </summary>
    private void ApplyArgs()
    {
        if (CmdArgs.Value("--debugview") is { } list) Apply(list, "--debugview");
    }

    /// <summary>
    /// <c>/debug &lt;tools&gt;</c> in the chat (#1743): the <see cref="ApplyArgs"/> words, plus <c>off</c> (every tool back as
    /// it starts), <c>close</c> and <c>normal</c> (the view). A shot queue switches tools between its shots with it.
    /// </summary>
    public void ApplyTools(string list)
    {
        if (!Allowed) return;
        Apply(list, "/debug");
    }

    private void Apply(string list, string from)
    {
        foreach (string raw in list.Split(',', ' '))
        {
            string tool = raw.Trim().ToLowerInvariant();
            if (tool.Length == 0) continue;
            if (tool == "open") CallDeferred(MethodName.Open);
            else if (tool == "close") Close();
            else if (tool == "off") ResetAll();
            // a flicker shot once the world round the camera has streamed in (#788)
            else if (tool == "flicker") GetTree().CreateTimer(FlickerDelaySeconds).Timeout += () => _ = TakeFlickerShot();
            else if (_toggles.TryGetValue(tool, out var on)) on.ButtonPressed = true;
            else if (tool.StartsWith("no") && _toggles.TryGetValue(tool[2..], out var off)) off.ButtonPressed = false;
            else if (Array.IndexOf(ViewNames, tool) is var view and >= 0)
            {
                _viewPicker.Selected = view;
                SetView((DebugViewMode)view);
            }
            else GD.PushWarning($"[debug] {from}: unknown tool '{tool}'");
        }
    }

    private static readonly string[] ViewNames = ["normal", "wireframe", "clay", "colours", "overdraw"];

    // ------------------------------------------------------------------------------------
    // open / close / input
    // ------------------------------------------------------------------------------------

    public void Toggle()
    {
        if (IsOpen) Close();
        else Open();
    }

    public void Open()
    {
        if (IsOpen) return;
        if (!Allowed)
        {
            _say("The debug menu is for admins on a server.");
            return;
        }
        _panel.Visible = true;
        _sinceReadout = ReadoutSeconds;
        // the two settings here may have changed in the Settings screen since
        _toggles["fill"].SetPressedNoSignal(GameSettings.Current.GeneratedFill);
        _perfPicker.Selected = (int)GameSettings.Current.PerfOverlay;
        _mouseBefore = MouseCapture.Mode;
        MouseCapture.Mode = Input.MouseModeEnum.Visible;
    }

    public void Close()
    {
        if (!IsOpen) return;
        _panel.Visible = false;
        if (_mouseBefore == Input.MouseModeEnum.Captured) MouseCapture.Capture();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!e.IsPressed() || e.IsEcho()) return;
        if (e.IsActionPressed(PlayerInput.DebugMenu))
        {
            if (UiFocus.TextEntryActive) return;
            Toggle();
        }
        else if (IsOpen && (e.IsActionPressed("ui_cancel") || e.IsActionPressed(PlayerInput.Menu))) Close();
        else return;
        GetViewport().SetInputAsHandled();
    }

    public override void _Process(double delta)
    {
        if (!IsOpen) return;
        _sinceReadout += delta;
        if (_sinceReadout < ReadoutSeconds) return;
        _sinceReadout = 0;
        string text = Readout();
        // the timetabled buses' stats and departures (#2064, DebugMenu.Buses.cs)
        if (World.Traffic.Current?.BusReadout(GetViewport().GetCamera3D()?.GlobalPosition ?? Vector3.Zero) is { Length: > 0 } buses) text += "\n" + buses;
        if (_readout.Text != text) _readout.Text = text;
    }

    /// <summary>Where the camera is, what is under it, and the state of the loader and origin.</summary>
    private string Readout()
    {
        if (GetViewport().GetCamera3D() is not { } cam) return "no camera";
        var ci = CultureInfo.InvariantCulture;
        var pos = cam.GlobalPosition;
        if (_earth != null) return EarthReadout(pos, ci);
        var (e, n) = _origin.ToLv95(pos);
        var tile = _origin.TileAt(pos);
        int stride = _chunks.StrideAt(tile);
        string ground = _chunks.Ground.TryGetHeight(pos, out float h)
            ? string.Format(ci, "{0:F1} m, {1:F0} m below", h, pos.Y - h) : "not loaded";
        string cover = _chunks.Ground.TryGetCover(pos, out var c) ? c.ToString() : "-";
        var shifter = OriginShifter.Instance;
        return string.Format(ci,
            "LV95   {0:F0} / {1:F0}  alt {2:F0} m\ntile   {3}  {4}  {5}\nground {6}  {7}\n"
            + "origin {8:F0} / {9:F0}  shifts {10}\ntiles  {11} loaded{12}{13}",
            e, n, pos.Y, tile, stride < 0 ? "not built" : $"stride {stride}",
            _chunks.IsGenerated(tile) ? "generated" : "real", ground, cover,
            _origin.E, _origin.N, shifter?.ShiftCount ?? 0,
            _chunks.ActiveChunkCount, _chunks.FreezeRings ? "  FROZEN" : "",
            _zfight.Status.Length > 0 ? "\nzfight " + _zfight.Status : "");
    }

    /// <summary>
    /// The earth world's readout (#1743): where the camera is in LV95 notation and altitude, the leaf under it (real or
    /// fill, and how far it has come), the ground, the anchor and its re-anchors, and the leaves loaded and loading.
    /// </summary>
    private string EarthReadout(Vector3 pos, CultureInfo ci)
    {
        var (e, n) = _origin.ToLv95(pos);
        double alt = _origin.AltitudeOf(pos);
        var leaf = Terrain.Format.CubeKey.FromEcef(_origin.ToEcef(pos), Terrain.Leaves.LeafFrames.LeafLevel);
        string state = _earth!.StateOf(leaf) switch
        {
            EarthWorld.LeafState.Furnished => "furnished",
            EarthWorld.LeafState.Ground => "ground only",
            EarthWorld.LeafState.Loading => "loading",
            _ => "not loaded",
        };
        var ground = _earth.Ground;
        string under = ground.TryGetHeight(pos, out float h)
            ? string.Format(ci, "{0:F1} m, {1:F0} m below", h, pos.Y - h) : "not loaded";
        string cover = ground.TryGetCover(pos, out var c) ? c.ToString() : "-";
        var shifter = OriginShifter.Instance;
        // the anchor in LV95 notation: where the frame's world zero lies on the Earth (#1837)
        var (ae, an) = _origin.ToLv95(Vector3.Zero);
        return string.Format(ci,
            "LV95   {0:F0} / {1:F0}  alt {2:F0} m\nleaf   {3}  {4}  {5}\nground {6}  {7}\n"
            + "anchor {8:F0} / {9:F0}  re-anchors {10}\nleaves {11} loaded, {12} loading{13}{14}",
            e, n, alt, leaf, _earth.IsReal(leaf) ? "real" : "fill", state, under, cover,
            ae, an, shifter?.ShiftCount ?? 0,
            _earth.NearCount, _earth.LoadingCount, _earth.Frozen ? "  FROZEN" : "",
            _zfight.Status.Length > 0 ? "\nzfight " + _zfight.Status : "");
    }
}
