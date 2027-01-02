using Godot;
using UnitSport.Core;

namespace UnitSport.Ui;

/// <summary>
/// <c>godot --headless --path . -- --menucheck</c>: boots to the title screen, then walks the
/// menus with real input events — Esc on the title (consumed, title stays), Settings, the realistic styles' graphics by pad and mouse (#2791) and back, the "Keep Realistic+?" question by pad, key, mouse and time (#2940), Character and back,
/// Play solo and back with pad B — starts Explore behind the loading screen, opens and closes the
/// pause menu with Esc and pad Start / B, the Character menu with P on foot (#1127), and leaves to the title again. Each step waits for its
/// condition (with a timeout); non-zero exit on the first that fails.
/// </summary>
public partial class MenuCheck : Node
{
    private readonly GameShell _shell;
    private int _step;
    private double _wait;
    private bool _acted;

    public MenuCheck(GameShell shell)
    {
        _shell = shell;
        Name = "MenuCheck";
    }

    public static bool Requested() => CmdArgs.Has("--menucheck");

    private bool Top<T>() where T : Screen => _shell.Top is T;

    // (what to do, the condition to reach, how long it may take, name)
    private (Action Act, Func<bool> Ok, double Timeout, string Name)[] Steps => _steps ??=
    [
        (() => { }, Top<TitleScreen>, 5, "title at boot"),
        (Esc, () => Top<TitleScreen>() && _shell.Top!.Visible, 0.5, "Esc on the title is consumed, the title stays"),
        .. UpdateEntrySteps(),
        (() => _shell.Push(SettingsScreen.Create()), Top<SettingsScreen>, 1, "settings open"),
        (() => Pad(JoyButton.RightShoulder), Top<SettingsScreen>, 0.5, "RB changes tab"),
        (OpenRealistic, () => Top<RealisticScreen>() && Focus == Row("Preset"), 1, "the realistic graphics open with the preset in focus (#2791)"),
        (() => Pad(JoyButton.DpadUp), () => Focus is Button and not OptionButton, 0.5, "D-pad up goes to the back arrow"),
        (() => _seen.Clear(), PadReachesEveryRow, 20, "from there the D-pad goes down through every row"),
        (() => { Row("Shadows").GrabFocus(); Pad(JoyButton.DpadUp); }, () => Focus == Row("Preset"), 0.5, "and up from the first one to the preset"),
        (() => Pad(JoyButton.A), () => ((OptionButton)Row("Preset")).GetPopup().Visible, 0.5, "pad A opens the presets"),
        (() => ((OptionButton)Row("Preset")).GetPopup().SetFocusedItem(1), () => true, 0.5, "Medium under the pad's cursor"),
        (() => Pad(JoyButton.DpadDown), () => ((OptionButton)Row("Preset")).GetPopup().GetFocusedItem() == 2, 0.5, "the D-pad moves in the list"),
        (() => Pad(JoyButton.DpadUp), () => ((OptionButton)Row("Preset")).GetPopup().GetFocusedItem() == 1, 0.5, "and back"),
        (() => Pad(JoyButton.A), () => Preset == GraphicsPreset.Medium && !((CheckButton)Row("Reflections")).ButtonPressed, 0.5, "pad A takes Medium, and the rows show it"),
        (() => { Row("Grass thickness").GrabFocus(); Pad(JoyButton.DpadRight); }, () => Math.Abs(GameSettings.Current.GrassDensity - 0.7) < 1e-6 && Preset == GraphicsPreset.Custom, 0.5, "D-pad right thickens the grass one step, the preset turns Custom"),
        (() => { Row("Reflections").GrabFocus(); Pad(JoyButton.A); }, () => GameSettings.Current.RealReflections, 0.5, "pad A switches the reflections on"),
        // what the headset's laser sends (XrUi): a move and a click of the mouse
        (() => Click(Row("Reflections")), () => !GameSettings.Current.RealReflections, 0.5, "a click switches them off"),
        (() => { _custom = GameSettings.Current.Real; Styles.StyleKit.Choose(Styles.VisualStyle.RealisticLow); }, () => Disabled("Reflections") && !Disabled("Tree shadows"), 0.5, "Realistic− greys out what it has no use for"),
        (() => Styles.StyleKit.Choose(Styles.VisualStyle.RealisticHigh), () => !Disabled("Reflections") && GameSettings.Current.Real == _custom, 0.5, "back in Realistic+ every option is as it was"),
        (CloseRealistic, Top<SettingsScreen>, 1, "pad B goes back to the settings"),
        (Esc, Top<TitleScreen>, 1, "Esc from settings goes back to the title"),
        (() => AskKeep(15), () => Modal.Current != null && FocusText == "Back to Cartoon", 1, "\"Keep Realistic+?\" opens on the way back (#2940)"),
        (() => { Pad(JoyButton.DpadDown); Pad(JoyButton.DpadUp); }, () => FocusText == "Back to Cartoon", 0.5, "up and down do not leave it for the title behind"),
        (() => Pad(JoyButton.DpadRight), () => FocusText == "Keep Realistic+", 0.5, "D-pad right goes to Keep"),
        (() => Pad(JoyButton.A), () => _answer == "keep" && Modal.Current == null, 0.5, "pad A keeps it"),
        (() => AskKeep(15), () => Modal.Current != null, 1, "asked again"),
        (() => Pad(JoyButton.B), () => _answer == "back" && Modal.Current == null, 0.5, "pad B goes back"),
        (() => AskKeep(15), () => Modal.Current != null, 1, "asked again"),
        (Esc, () => _answer == "back" && Modal.Current == null, 0.5, "Esc goes back"),
        (() => AskKeep(15), () => Modal.Current != null, 1, "asked again"),
        (() => Click(Modal.Current!.FindChildren("*", nameof(Button), true, false).OfType<Button>().Last()), () => _answer == "keep" && Modal.Current == null, 0.5, "a click keeps it"),
        (() => AskKeep(2), () => _answer == "timed out" && Modal.Current == null, 4, "no answer goes back by itself"),
        (() => { }, Top<TitleScreen>, 0.5, "the title is still there behind"),
        (() => _shell.Push(CharacterScreen.Create()), Top<CharacterScreen>, 1, "character opens from the title"),
        (Esc, Top<TitleScreen>, 1, "Esc from character goes back to the title"),
        (() => (_shell.Top!.FindChild("AccountButton", true, false) as Button)?.EmitSignal(BaseButton.SignalName.Pressed), Top<AccountScreen>, 1, "the account button opens the Account page (#1209)"),
        (Esc, Top<TitleScreen>, 1, "Esc from the Account page goes back to the title"),
        (() => _shell.Push(SoloScreen.Create()), Top<SoloScreen>, 1, "play solo opens"),
        (() => Pad(JoyButton.B), Top<TitleScreen>, 1, "pad B goes back"),
        (() => _shell.Launch(new WorldLaunch { Mode = GameMode.Explore }), () => _shell.InWorld, 120, "Explore loads behind the loading screen"),
        (() => { }, () => _shell.Top == null && !_shell.MenuOpen, 1, "no menu once in the world"),
        (Esc, Top<PauseScreen>, 1, "Esc opens the pause menu"),
        (Esc, () => _shell.Top == null, 1, "Esc closes it"),
        (() => { }, () => GetTree().Root.FindChild("Pause", true, false) == null && !_shell.MenuOpen, 1, "the closed pause page finishes its fade and is freed (#1831)"),
        (() => { }, () => _shell.Top == null, 1.5, "and it stays closed"),
        (() => Press(Key.P), Top<CharacterScreen>, 5, "P on foot opens the character menu"),
        (Esc, () => _shell.Top == null, 1, "Esc closes the character menu"),
        (() => Pad(JoyButton.Start), Top<PauseScreen>, 1, "pad Start opens it"),
        (() => Pad(JoyButton.B), () => _shell.Top == null, 1, "pad B closes it"),
        (Esc, Top<PauseScreen>, 1, "Esc opens it again"),
        (() => { _shell.Back(); GetTree().Root.FindChild("Pause", true, false)?.Free(); }, () => !_shell.MenuOpen && !_shell.MenuLayerUp, 1, "a pause page freed mid-fade leaves no menu layer up (#1831)"),
        (() => _shell.LeaveWorld(null), () => Top<TitleScreen>() && GetTree().Root.GetNodeOrNull("Main/World") == null, 30, "leave to the title, the world is gone"),
    ];

    private (Action, Func<bool>, double, string)[]? _steps;

    // --- the "Update to" entry arriving on an open title (#3568) ---

    /// <summary>Longer than the entries' slide-in.</summary>
    private const double SlidOver = 1.0;

    private IEnumerable<(Action, Func<bool>, double, string)> UpdateEntrySteps()
    {
        // the menus' own canvas, where the column has the least room (a headless window is square)
        var size = GetWindow().Size;
        yield return (() => { size = GetWindow().Size; GetWindow().Size = new Vector2I(1152, 648); },
            () => _wait >= SlidOver && GetViewport().GetVisibleRect().Size == new Vector2(1152, 648), SlidOver + 0.5, "the window at the default size"); // the boot's slide-in over first
        // when the update check answers, from the title being shown: at once, during the slide, after it
        foreach (var (reduce, after) in new[] { (false, 0.0), (false, 0.12), (false, 0.7), (true, 0.0), (true, 0.12), (true, 0.7) })
        {
            string when = $"{after:0.##} s after the title opens{(reduce ? ", Reduce motion" : "")}";
            yield return (() => { GameSettings.Current.ReduceMotion = reduce; Title.OfferUpdate(null); }, () => true, 1, "the title without an update");
            yield return (() =>
            {
                var title = Title;
                title.OnShown();
                if (after <= 0) title.OfferUpdate("v9.9.9");
                else GetTree().CreateTimer(after).Timeout += () => title.OfferUpdate("v9.9.9");
            }, () => _wait >= after + SlidOver && TitleLaidOut(when), after + SlidOver + 0.5, $"the update entry {when} has its own row, above Play solo");
            yield return (() => Press(Key.Up), () => FocusText == "Update to v9.9.9", 0.5, "Up from Play solo reaches it");
            yield return (() => Press(Key.Down), () => FocusText == "Play solo", 0.5, "Down goes back");
        }
        yield return (() => Pad(JoyButton.DpadUp), () => FocusText == "Update to v9.9.9", 0.5, "D-pad up reaches the update entry");
        yield return (() => Pad(JoyButton.DpadDown), () => FocusText == "Play solo", 0.5, "D-pad down goes back");
        yield return (() => Press(Key.Up), () => FocusText == "Update to v9.9.9", 0.5, "Up again");
        yield return (() => Press(Key.Up), () => Focus?.Name == "AccountButton", 0.5, "Up from the update entry reaches the account button");
        yield return (() => { GameSettings.Current.ReduceMotion = false; Title.OfferUpdate(null); Title.OnShown(); },
            () => _wait >= SlidOver && FocusText == "Play solo", SlidOver + 0.5, "the title as it was");
        yield return (() => GetWindow().Size = size, () => true, 1, "the window as it was");
    }

    private TitleScreen Title => (TitleScreen)_shell.Top!;

    /// <summary>The column's buttons one under the other, the last one clear of the footer. Logs where they are.</summary>
    private string _laidOut = "";

    private bool TitleLaidOut(string when)
    {
        var solo = Title.FindChildren("*", nameof(Button), true, false).OfType<Button>().First(b => b.Text == "Play solo");
        var buttons = solo.GetParent().GetChildren().OfType<Button>().Where(b => b.Visible).ToList();
        var footer = Title.GetNode<Control>("Footer").GetGlobalRect();
        var up = solo.FindValidFocusNeighbor(Side.Top);
        string at = ($"[menucheck] update entry {when}: window {GetViewport().GetVisibleRect().Size}, footer top {footer.Position.Y:0}, "
            + $"Up from Play solo finds {up?.Name} \"{(up as Button)?.Text}\"; "
            + string.Join(", ", buttons.Select(b => $"{b.Text} {b.GetGlobalRect().Position.Y:0}..{b.GetGlobalRect().End.Y:0}")));
        if (at != _laidOut) GD.Print(_laidOut = at);
        bool apart = buttons.Zip(buttons.Skip(1)).All(p => p.First.GetGlobalRect().End.Y <= p.Second.GetGlobalRect().Position.Y);
        return apart && buttons[^1].GetGlobalRect().End.Y <= footer.Position.Y;
    }

    // --- Realistic+ on trial (#2940) ---

    private string _answer = "";

    private string FocusText => (Focus as Button)?.Text ?? "";

    private void AskKeep(int seconds)
    {
        _answer = "";
        Styles.TrialRun.Ask(_shell.Top!, Styles.VisualStyle.Cartoon, seconds, () => _answer = "keep", late => _answer = late ? "timed out" : "back");
    }

    // --- the realistic styles' page (#2791) ---

    private readonly HashSet<Control> _seen = new();
    private RealOptions _before = GraphicsPresets.Defaults, _custom = GraphicsPresets.Defaults;
    private Styles.VisualStyle _style;

    private Control? Focus => GetViewport().GuiGetFocusOwner();

    private static GraphicsPreset Preset => GraphicsPresets.Of(GameSettings.Current.Real);

    /// <summary>Opened in Realistic+, where no row is greyed out.</summary>
    private void OpenRealistic()
    {
        (_before, _style) = (GameSettings.Current.Real, Styles.StyleKit.Style);
        GD.Print($"[menucheck] the options at the start: {Preset}, {_before}");
        Styles.StyleKit.Choose(Styles.VisualStyle.RealisticHigh);
        _shell.Push(RealisticScreen.Create());
    }

    private void CloseRealistic()
    {
        GameSettings.Current.Real = _before;
        GameSettings.Current.Commit();
        Styles.StyleKit.Choose(_style);
        Pad(JoyButton.B);
    }

    /// <summary>The page's rows by what the player sets: each option, toggle and slider.</summary>
    private List<Control> Rows() => _shell.Top!.FindChildren("*", "", true, false).OfType<Control>()
        .Where(c => c is OptionButton or CheckButton or HSlider && c.IsVisibleInTree()).ToList();

    /// <summary>The control of the row with this name before it.</summary>
    private Control Row(string name)
    {
        var label = _shell.Top!.FindChildren("*", nameof(Label), true, false).OfType<Label>().First(l => l.Text == name);
        Node row = label;
        while (true)
        {
            row = row.GetParent();
            var control = row.FindChildren("*", "", true, false).OfType<Control>().FirstOrDefault(c => c is OptionButton or CheckButton or HSlider);
            if (control != null) return control;
        }
    }

    private bool Disabled(string row) => Row(row) is BaseButton { Disabled: true };

    /// <summary>Down once a frame, until the focus has been on every row.</summary>
    private bool PadReachesEveryRow()
    {
        if (Focus is { } f) _seen.Add(f);
        var left = Rows().Where(r => !_seen.Contains(r)).ToList();
        if (left.Count > 0) Pad(JoyButton.DpadDown);
        return left.Count == 0;
    }

    private static void Click(Control on)
    {
        // a row under the fold is brought in by its focus; the event is in the window's pixels
        var at = on.GetViewport().GetFinalTransform() * on.GetGlobalRect().GetCenter();
        Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });
        foreach (bool down in new[] { true, false })
            Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, Position = at, GlobalPosition = at });
    }

    public override void _Process(double delta)
    {
        var steps = Steps;
        if (_step >= steps.Length) return;
        var (act, ok, timeout, name) = steps[_step];
        if (!_acted) { act(); _acted = true; _wait = 0; return; }
        _wait += delta;
        // a step with no action waits the whole time for a "stays" check, else passes as soon as it holds
        bool holds = ok();
        bool settleStep = name.Contains("stays");
        if (holds && (!settleStep || _wait >= timeout))
        {
            GD.Print($"[menucheck] ok   {name} ({_wait:F1} s)");
            Next(steps.Length);
        }
        else if (!holds && settleStep || _wait > timeout)
        {
            GD.Print($"[menucheck] FAIL {name} (top={_shell.Top?.Name ?? "none"}, world={_shell.World != null})");
            GD.Print("[menucheck] RESULT: FAILED");
            GetTree().Quit(1);
            _step = steps.Length;
        }
    }

    private void Next(int count)
    {
        _acted = false;
        if (++_step == count)
        {
            GD.Print("[menucheck] RESULT: ok");
            GetTree().Quit(0);
        }
    }

    private static void Esc()
    {
        foreach (bool down in new[] { true, false })
            Input.ParseInputEvent(new InputEventKey { Keycode = Key.Escape, PhysicalKeycode = Key.Escape, Pressed = down });
    }

    private static void Press(Key key)
    {
        foreach (bool down in new[] { true, false })
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = down });
    }

    private static void Pad(JoyButton button)
    {
        foreach (bool down in new[] { true, false })
            Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = button, Pressed = down });
    }
}
