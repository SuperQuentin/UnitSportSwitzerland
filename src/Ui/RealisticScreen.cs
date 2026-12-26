using Godot;
using UnitSport.Core;
using UnitSport.Styles;

namespace UnitSport.Ui;

/// <summary>
/// The realistic styles' graphics options (#2791, docs/notes/styles/realistic-options.md), from Settings › Video: a preset, and
/// under it every option it sets with what it costs. Changing one makes the preset Custom. Live and saved like every setting.
/// </summary>
public partial class RealisticScreen : Screen
{
    private static readonly string[] PresetNames = ["Low", "Medium", "High", "Ultra", "Custom"];

    private readonly List<BaseButton> _plusOnly = new();
    private readonly List<(Slider Slider, Func<double> Value)> _sliders = new();
    private readonly List<(OptionButton Option, Func<int> Index)> _options = new();
    private readonly List<(CheckButton Toggle, Func<bool> On)> _toggles = new();
    private OptionButton _preset = null!;
    private Label _where = null!;

    public static RealisticScreen Create() => new() { Name = "RealisticGraphics" };

    /// <summary>"Off" by itself: the row that opens this page says what is chosen.</summary>
    public static string Chosen => PresetNames[(int)GraphicsPresets.Of(GameSettings.Current.Real)];

    public override void _Ready()
    {
        var (body, header) = Framed("Realistic graphics", "Changes apply at once and are saved; the other styles keep their own look", new Vector2(960, 590));
        var top = UiKit.VBox(4);
        body.AddChild(top);
        var suggested = GameSettings.SuggestedPreset();
        _preset = UiKit.OptionRow(top, "Preset", PresetNames, (int)GraphicsPresets.Of(GameSettings.Current.Real), i =>
        {
            if (GraphicsPresets.Options((GraphicsPreset)i) is { } options) GameSettings.Current.Real = options;
        }, $"Sets every option below. Suggested for {Card()}: {PresetNames[(int)suggested]}");
        // what the options below make it, never a choice
        _preset.SetItemDisabled((int)GraphicsPreset.Custom, true);
        _where = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim, wrap: true);
        top.AddChild(_where);
        body.AddChild(UiKit.Line());

        var (scroll, rows) = UiKit.ScrollPage();
        scroll.SizeFlagsVertical = SizeFlags.ExpandFill;
        body.AddChild(scroll);
        Fill(rows);
        // the preset sits far right of the back arrow: by position alone, down from the arrow would pass it over
        Link(header.GetChild<Control>(0), _preset);
        Link(_preset, _options[0].Option);
        // "--settings realistic --scroll 400": the rows further down, for a screenshot
        if (CmdArgs.Int("--scroll") is { } down) Callable.From(() => scroll.ScrollVertical = down).CallDeferred();
        Sync();
        GameSettings.Changed += Sync;
        StyleKit.ChoiceChanged += Sync;
    }

    private static void Link(Control above, Control below)
    {
        above.FocusNeighborBottom = above.GetPathTo(below);
        below.FocusNeighborTop = below.GetPathTo(above);
    }

    public override void OnShown() => _preset.CallDeferred(Control.MethodName.GrabFocus);

    public override void _ExitTree()
    {
        GameSettings.Changed -= Sync;
        StyleKit.ChoiceChanged -= Sync;
    }

    private static string Card()
    {
        string name = RenderingServer.GetVideoAdapterName();
        return name.Length == 0 ? "this computer" : name;
    }

    private void Fill(VBoxContainer rows)
    {
        static GameSettings S() => GameSettings.Current;
        string[] levels = ["Off", "Low", "High"];

        rows.AddChild(UiKit.Section("Sun and shade"));
        Level(rows, "Shadows", levels, RealCost.Shadows, "How finely the sun's shadows are drawn", () => S().RealShadows, v => S().RealShadows = v);
        Pick(rows, "Shadow distance", [100, 200, 400, 700, 1000], v => $"{v} m", RealCost.ShadowRange, "Nothing beyond it casts a shadow",
            () => S().RealShadowRangeM, v => S().RealShadowRangeM = v, plus: false);
        Level(rows, "Soft shadow edges", ["Hard", "Soft", "Softer"], RealCost.SoftShadows, "", () => S().RealSoftShadows, v => S().RealSoftShadows = v);
        Level(rows, "Contact shading", levels, RealCost.Ambient, "Shade in corners and under things; High also bounces light between near surfaces",
            () => S().RealAmbient, v => S().RealAmbient = v);

        rows.AddChild(UiKit.Spacer(6));
        rows.AddChild(UiKit.Section("Air and water"));
        Level(rows, "Clouds", levels, RealCost.Clouds, "Low draws them in fewer steps", () => S().RealClouds, v => S().RealClouds = v);
        Toggle(rows, "Light in the air", RealCost.AirLight, "The near air glows in the sun and darkens in shade", () => S().RealAirLight, v => S().RealAirLight = v);
        Toggle(rows, "Reflections", RealCost.Reflections, "Water and glass mirror what is on screen, not only the sky", () => S().RealReflections, v => S().RealReflections = v);

        rows.AddChild(UiKit.Spacer(6));
        rows.AddChild(UiKit.Section("Grass and trees"));
        Slide(rows, "Grass thickness", 0, 100, 10, v => v <= 0 ? "off" : $"{v:F0} %", RealCost.Grass, "Blades, flowers and stones near you",
            () => Math.Round(S().GrassDensity * 100), v => S().GrassDensity = v / 100);
        Slide(rows, "Grass distance", RealSettings.MinGrassReachM, RealSettings.MaxGrassReachM, 5, v => $"{v:F0} m", RealCost.GrassReach, "Realistic−: 35 m at most",
            () => S().GrassReachM, v => S().GrassReachM = (int)v);
        Slide(rows, "Tree distance", RealSettings.MinTreeReachM, RealSettings.MaxTreeReachM, 5, v => $"{v:F0} m", RealCost.TreeReach, "Full trees up to here, pictures of them beyond. Realistic−: 95 m at most",
            () => S().RealTreeReachM, v => S().RealTreeReachM = (int)v);
        Level(rows, "Tree shadows", levels, RealCost.TreeShadows, "Low draws them more coarsely from 8 m on", () => S().RealTreeShadows, v => S().RealTreeShadows = v, plus: false);

        rows.AddChild(UiKit.Spacer(6));
        rows.AddChild(UiKit.Section("Picture"));
        Pick(rows, "Texture filtering", [1, 2, 4, 8, 16], v => v == 1 ? "Off" : $"{v}x", RealCost.Anisotropy, "Keeps roads and ground sharp into the distance",
            () => S().RealAnisotropy, v => S().RealAnisotropy = v, plus: false);
        Option(rows, "Upscaling", ["Off", "Quality (67 %)", "Balanced (59 %)", "Performance (50 %)"],
            "Makes everything faster: fewer pixels drawn, then enlarged. A lower 3D resolution on the Video page still counts",
            () => (int)S().RealUpscale, i => S().RealUpscale = (UpscaleLevel)i, plus: true);
        Option(rows, "Upscaler", ["FSR 1", "FSR 2"], "FSR 2 is finer on still things and can smear what moves; no preset changes this",
            () => (int)S().RealUpscaler, i => S().RealUpscaler = (UpscaleMethod)i, plus: true);
    }

    /// <summary>The cost first, in a word: what one looks for when the game is slow.</summary>
    private static string Hint(string cost, string what) => what.Length == 0 ? $"{cost} cost" : $"{cost} cost. {what}";

    private void Option(Container rows, string name, string[] items, string hint, Func<int> get, Action<int> set, bool plus)
    {
        var option = UiKit.OptionRow(rows, name, items, get(), set, hint);
        _options.Add((option, get));
        if (plus) _plusOnly.Add(option);
    }

    private void Level(Container rows, string name, string[] items, string cost, string what, Func<EffectLevel> get, Action<EffectLevel> set, bool plus = true) =>
        Option(rows, name, items, Hint(cost, what), () => (int)get(), i => set((EffectLevel)i), plus);

    /// <summary>A number out of a few; one set by hand in the file shows as the nearest.</summary>
    private void Pick(Container rows, string name, int[] values, Func<int, string> label, string cost, string what, Func<int> get, Action<int> set, bool plus) =>
        Option(rows, name, values.Select(label).ToArray(), Hint(cost, what),
            () => { int now = get(); return Array.IndexOf(values, values.MinBy(v => Math.Abs(v - now))); }, i => set(values[i]), plus);

    private void Toggle(Container rows, string name, string cost, string what, Func<bool> get, Action<bool> set)
    {
        var toggle = UiKit.ToggleRow(rows, name, get(), set, Hint(cost, what));
        _toggles.Add((toggle, get));
        _plusOnly.Add(toggle);
    }

    private void Slide(Container rows, string name, double min, double max, double step, Func<double, string> label, string cost, string what, Func<double> get, Action<double> set)
    {
        var row = UiKit.SliderRow(rows, name, min, max, step, get(), set, label, Hint(cost, what));
        if (row.FindChildren("*", "HSlider", true, false) is [HSlider slider, ..]) _sliders.Add((slider, get));
    }

    private bool _syncing;

    /// <summary>Every row as the settings are now: a preset moved them all, or a row moved the preset.</summary>
    private void Sync()
    {
        if (_syncing) return;
        _syncing = true;
        _preset.Selected = (int)GraphicsPresets.Of(GameSettings.Current.Real);
        foreach (var (option, index) in _options) option.Selected = index();
        foreach (var (toggle, on) in _toggles) toggle.SetPressedNoSignal(on());
        // read before any slider moves: a slider writes its value back, rounded to its step, and saves
        foreach (var (slider, value) in _sliders)
            if (!Mathf.IsEqualApprox(slider.Value, value())) slider.Value = value();
        bool plus = StyleKit.Style == VisualStyle.RealisticHigh, real = plus || StyleKit.Style == VisualStyle.RealisticLow;
        // the headset first: it always runs on the Mobile renderer, and no restart changes that; a headless check draws nothing
        bool headset = XR.XrSession.Active, waits = !headset && !StyleKit.OnForwardPlus && DisplayServer.GetName() != "headless";
        foreach (var row in _plusOnly)
        {
            row.Disabled = !plus || headset || waits;
            // a switch has no greyed look of its own
            if (row is CheckButton) row.Modulate = row.Disabled ? new Color(1, 1, 1, 0.35f) : Colors.White;
        }
        _where.Text = plus && headset ? "In the headset Realistic+ is drawn as Realistic−, which has no use for the grey options."
            : plus && waits ? "Until the game restarts for Realistic+, it looks like Realistic−: the grey options wait."
            : plus ? "" : real ? "Realistic− has no use for the grey options: they are Realistic+'s." : "These show once Visual style is Realistic.";
        _where.Visible = _where.Text.Length > 0;
        _syncing = false;
    }
}

/// <summary>
/// What each option costs, in a word, by the measured table in docs/notes/styles/realistic-options.md: light under 0.5 ms a
/// frame, medium to 2 ms, heavy above.
/// </summary>
internal static class RealCost
{
    public const string Shadows = "Heavy", ShadowRange = "Light", SoftShadows = "Light", Ambient = "Medium", Clouds = "Light", AirLight = "Medium",
        Reflections = "Light", Grass = "Medium", GrassReach = "Heavy", TreeReach = "Medium", TreeShadows = "Medium", Anisotropy = "Light";
}
