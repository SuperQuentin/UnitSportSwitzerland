using Godot;
using UnitSport.Core;
using UnitSport.Ui;

namespace UnitSport.Concert;

/// <summary>
/// The desk's Live tab (#3126): what is done during the show. The mood, the effects, the lights, the big screens' effect and
/// the lyric emoji on the left; the camera on air, Record, Full screen and the camera switcher on the right. The picture is
/// the program viewport (already rendered for the program view and NDI), asked for only while this tab is in front.
/// </summary>
public partial class ConcertDeskUi
{
    private BoxContainer _liveColumns = null!;
    private Button _followSong = null!, _blackout = null!, _allFx = null!, _record = null!, _auto = null!, _film = null!;
    private readonly Button[] _moods = new Button[4];
    private HSlider _master = null!, _emoji = null!;
    private Label _masterShown = null!, _emojiShown = null!, _airName = null!, _camHint = null!, _offAir = null!, _technique = null!;
    private Control _quickFx = null!, _allFxRows = null!, _emojiRow = null!;
    /// <summary>The screens' effect buttons, quick and all, each with the pick it cues (<see cref="ScreenFx.PickAuto"/> ...).</summary>
    private readonly List<(Button B, int Pick)> _screens = new();
    private PanelContainer _picture = null!;
    private TextureRect _thumb = null!;
    private readonly StyleBoxFlat _pictureRest = UiTheme.Flat(new Color(1, 1, 1, 0.04f), 8, 0, 0, UiTheme.Hairline, 1),
        _pictureAir = UiTheme.Flat(new Color(1, 1, 1, 0.04f), 8, 2, 2, UiTheme.Bad, 2);
    private readonly Button[] _cameras = new Button[CameraRig.Names.Length];
    private readonly (bool Has, long Operator, bool Mine)[] _crew = new (bool, long, bool)[CameraRig.Names.Length];
    private ConcertCameras? _thumbCams;
    private int _recordShown = -2, _airShown = -2;

    private static readonly (string Title, ScreenEffect From, ScreenEffect To)[] EffectGroups =
    {
        ("Shape", ScreenEffect.Kaleidoscope, ScreenEffect.Shatter), ("Colour", ScreenEffect.Duotone, ScreenEffect.GradientMap),
        ("Drawn", ScreenEffect.Halftone, ScreenEffect.Comic), ("Signal", ScreenEffect.RgbSplit, ScreenEffect.Crt),
        ("Trails", ScreenEffect.Echo, ScreenEffect.ScreenInScreen), ("Frame", ScreenEffect.Vignette, ScreenEffect.Title),
    };

    private static readonly ScreenEffect[] QuickEffects =
    {
        ScreenEffect.Mirror, ScreenEffect.Tunnel, ScreenEffect.Glitch, ScreenEffect.NeonEdge, ScreenEffect.Comic, ScreenEffect.Echo,
    };

    /// <summary>"NeonEdge" as "Neon edge".</summary>
    private static string EffectName(ScreenEffect e) => e switch
    {
        ScreenEffect.Vhs => "VHS", ScreenEffect.Crt => "CRT", ScreenEffect.Cmyk => "CMYK", ScreenEffect.Ascii => "ASCII", ScreenEffect.RgbSplit => "RGB split",
        _ => string.Concat(e.ToString().Select((c, i) => i > 0 && char.IsUpper(c) ? " " + char.ToLowerInvariant(c) : c.ToString())),
    };

    private void BuildLive(VBoxContainer page)
    {
        _liveColumns = new BoxContainer();
        _liveColumns.AddThemeConstantOverride("separation", 16);
        _liveColumns.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        page.AddChild(_liveColumns);
        var left = UiKit.VBox(8);
        left.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        left.SizeFlagsStretchRatio = 1.35f;
        _liveColumns.AddChild(left);
        var right = UiKit.VBox(8);
        right.SizeFlagsHorizontal = right.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        _liveColumns.AddChild(right);

        var moodHead = Head(left, "Mood of the show");
        var go = Btn(moodHead, "go", "Next section", "The next cue now: the following section of the show.", "/concert cue go", () => Run("/concert cue go"));
        go.SizeFlagsHorizontal = Control.SizeFlags.Fill;
        Gate(go, Need.Cue);
        var moods = UiKit.HBox(8);
        left.AddChild(moods);
        _followSong = Big(moods, "mood_follow", "Follow song", "Let the song drive the sections again.", "/concert cue release");
        string[] names = { "Calm", "Groove", "Chorus", "Peak" };
        for (int i = 0; i < names.Length; i++)
        {
            string cue = names[i].ToLowerInvariant();
            _moods[i] = Big(moods, "mood_" + cue, names[i], $"Hold the {cue} section: the lights stay in it until you follow the song again.", $"/concert cue {cue}");
        }

        left.AddChild(Heading("Fire an effect"));
        var fire = UiKit.HBox(8);
        left.AddChild(fire);
        foreach (var (label, cue, what) in new[]
        {
            ("Flames", "flames", "Flame projectors on the stage fire."),
            ("CO2", "co2", "CO2 jets: a cold white blast over the stage."),
            ("Confetti", "confetti", "Confetti cannons fire."),
            ("Sparks", "gerbs", "Spark fountains (gerbs) on the stage."),
            ("Pyro", "pyro", "Airbursts above the stage."),
        })
        {
            var b = Big(fire, "burst_" + cue, label, what, $"/concert cue {cue}");
            b.ToggleMode = false;
        }

        var lights = UiKit.HBox(8);
        left.AddChild(lights);
        var l = Heading("Lights");
        l.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        lights.AddChild(l);
        (_master, _masterShown) = LevelRow(lights, "master", "The whole rig's brightness.");
        _blackout = Btn(lights, "blackout", "Blackout", "Every light off at once; press again, or bring the master up.", "/concert cue blackout", () => Run("/concert cue blackout"), toggle: true);
        _blackout.SizeFlagsHorizontal = Control.SizeFlags.Fill;
        Gate(_blackout, Need.Cue);

        var screenHead = Head(left, "Effect on the big screens");
        _allFx = Btn(screenHead, "all_fx", "All effects", "Every effect the screens can show.", null, () => { }, toggle: true);
        _allFx.SizeFlagsHorizontal = Control.SizeFlags.Fill;
        _allFx.Toggled += ShowAllEffects;
        Gate(_allFx, Need.Cue);
        var quick = new GridContainer { Columns = 4 };
        quick.AddThemeConstantOverride("h_separation", 8);
        quick.AddThemeConstantOverride("v_separation", 8);
        _quickFx = quick;
        left.AddChild(quick);
        ScreenButton(quick, "screen_auto", "Auto", ScreenFx.PickAuto, "auto", "The music picks the effects.");
        ScreenButton(quick, "screen_off", "Off", ScreenFx.PickOff, "off", "The clean camera picture.");
        foreach (var e in QuickEffects) ScreenButton(quick, "screen_" + e.ToString().ToLowerInvariant(), EffectName(e), ScreenFx.PickOf(e), e.ToString().ToLowerInvariant());

        var all = UiKit.VBox(8);
        all.Visible = false;
        _allFxRows = all;
        left.AddChild(all);
        foreach (var (title, from, to) in EffectGroups)
        {
            var line = UiKit.HBox(8);
            all.AddChild(line);
            var group = UiKit.Text(title, UiTheme.FontSmall, UiTheme.TextDim);
            group.CustomMinimumSize = new Vector2(56, 0);
            group.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            line.AddChild(group);
            var chips = new HFlowContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            chips.AddThemeConstantOverride("h_separation", 4);
            chips.AddThemeConstantOverride("v_separation", 4);
            line.AddChild(chips);
            for (var e = from; e <= to; e++)
            {
                var b = ScreenButton(chips, "all_" + e.ToString().ToLowerInvariant(), EffectName(e), ScreenFx.PickOf(e), e.ToString().ToLowerInvariant());
                b.SizeFlagsHorizontal = Control.SizeFlags.Fill;
                b.CustomMinimumSize = new Vector2(UiKit.Touch(44, 48), UiKit.Touch(44, 48));
            }
        }

        var emoji = UiKit.HBox(8);
        _emojiRow = emoji;
        left.AddChild(emoji);
        var el = Heading("Lyric emoji");
        el.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        emoji.AddChild(el);
        (_emoji, _emojiShown) = LevelRow(emoji, "emoji", "How many emoji rise from the crowd and on the screens for what the words sung say, for everyone at the show. Only on CDs with lyrics.");

        BuildCameras(right);
    }

    private static HBoxContainer Head(Container into, string title)
    {
        var line = UiKit.HBox(8);
        var l = Heading(title);
        l.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        l.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        l.ClipText = true;
        line.AddChild(l);
        into.AddChild(line);
        return line;
    }

    /// <summary>One of a row's equal, tall cue buttons.</summary>
    private Button Big(Container into, string name, string text, string what, string command)
    {
        var b = Btn(into, name, text, what, command, () => Run(command), toggle: true);
        b.CustomMinimumSize = new Vector2(0, UiKit.Touch(44, 48));
        b.ClipText = true;
        Gate(b, Need.Cue);
        return b;
    }

    /// <summary>A 0..1 fader cueing <c>/concert cue &lt;name&gt; &lt;value&gt;</c>, with its value in words beside it.</summary>
    private (HSlider, Label) LevelRow(Container into, string cue, string what)
    {
        var fader = UiKit.Fader(cue, Tip(what, $"/concert cue {cue} <0..1>"), 0.05);
        fader.CustomMinimumSize = new Vector2(96, UiKit.Touch(44, 48));
        fader.Value = 1;
        OnFader(fader, () => Run(FormattableString.Invariant($"/concert cue {cue} {fader.Value:F2}")));
        Gate(fader, Need.Cue);
        into.AddChild(fader);
        var shown = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim);
        shown.CustomMinimumSize = new Vector2(40, 0);
        shown.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        into.AddChild(shown);
        return (fader, shown);
    }

    private Button ScreenButton(Container into, string name, string text, int pick, string word, string? what = null)
    {
        var b = Btn(into, name, text, what ?? $"Put {text} on the stadium screens' camera picture, for everyone.", $"/concert cue fx {word}",
            () => Run($"/concert cue fx {word}"), toggle: true);
        b.ClipText = into is GridContainer;
        Gate(b, Need.Cue);
        _screens.Add((b, pick));
        return b;
    }

    private void ShowAllEffects(bool all)
    {
        _allFxRows.Visible = all;
        _quickFx.Visible = _emojiRow.Visible = !all;
        // the page grows with every effect shown: the picture keeps its height rather than growing with it
        _picture.SizeFlagsVertical = all ? Control.SizeFlags.ShrinkBegin : Control.SizeFlags.ExpandFill;
        _picture.CustomMinimumSize = new Vector2(0, all ? 160 : 80);
        _allFx.Text = all ? "Fewer" : "All effects";
    }

    // ---- the camera switcher -------------------------------------------------------------------------

    private void BuildCameras(VBoxContainer col)
    {
        var head = Head(col, "On air");
        _airName = head.GetChild<Label>(0);
        _record = Btn(head, "record", "Record", "Record the camera on air with the concert's sound to an MP4 (1080p) on this machine; it goes on with the desk closed. Press again to stop.",
            "/concert record", () => Run("/concert record"));
        _record.SizeFlagsHorizontal = Control.SizeFlags.Fill;
        _record.Icon = UiTheme.Dot(UiTheme.Bad, 10);
        _record.CustomMinimumSize = new Vector2(132, UiKit.Touch(44, 48));   // the time counts up in it: the row stays put
        var full = Btn(head, "full_screen", "Full screen", "Show the camera on air full screen on this machine: the desk closes and the view opens.", "/concert view on", ShowProgram);
        full.SizeFlagsHorizontal = Control.SizeFlags.Fill;

        _picture = new PanelContainer { Name = "picture", CustomMinimumSize = new Vector2(0, 80), SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        _picture.AddThemeStyleboxOverride("panel", _pictureRest);
        col.AddChild(_picture);
        _thumb = new TextureRect { ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = Control.MouseFilterEnum.Ignore };
        _picture.AddChild(_thumb);
        _offAir = UiKit.Text("No concert camera", UiTheme.FontSmall, UiTheme.TextFaint, align: HorizontalAlignment.Center);
        _offAir.VerticalAlignment = VerticalAlignment.Center;
        _picture.AddChild(_offAir);
        _technique = UiKit.Text("", UiTheme.FontTiny);
        _technique.SizeFlagsVertical = Control.SizeFlags.ShrinkEnd;
        _technique.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.6f));
        _technique.AddThemeConstantOverride("outline_size", 4);
        _picture.AddChild(UiKit.Margin(_technique, 8, 4, 8, 4));
        ((Control)_technique.GetParent()).SizeFlagsVertical = Control.SizeFlags.ShrinkEnd;

        var modes = UiKit.HBox(8);
        col.AddChild(modes);
        _auto = Btn(modes, "cam_auto", "Auto director", "The director cuts between the cameras on the music's bars.", "/concert cue camera auto", () => Run("/concert cue camera auto"), toggle: true);
        Gate(_auto, Need.Cue);
        _film = Btn(modes, "film", "Film it myself", "On: the camera you press is yours to film with; the desk closes and the viewfinder opens.", "/concert camera take <n>",
            () => { _statusAt = 0; }, toggle: true);
        _film.Icon = Icons.Camera;
        _camHint = UiKit.Text("", UiTheme.FontSmall, UiTheme.TextDim);
        _camHint.ClipText = true;
        col.AddChild(_camHint);

        var grid = new GridContainer { Columns = 3 };
        grid.AddThemeConstantOverride("h_separation", 4);
        grid.AddThemeConstantOverride("v_separation", 4);
        col.AddChild(grid);
        for (int i = 0; i < CameraRig.Names.Length; i++)
        {
            int cam = i, n = i + 1;
            var b = _cameras[i] = UiKit.Chip($"cut_{n}", $"{n}  {CameraRig.Names[i]}",
                Tip($"Camera {n}, {CameraRig.Names[i]}. Puts it on air; with Film it myself on, you film with it.", $"/concert cue camera {n}\n/concert camera take {n}"), UiTheme.FontSmall);
            AlignLeft(b);
            b.ClipText = true;
            b.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            b.Pressed += () => PressCamera(cam);
            grid.AddChild(b);
            Gate(b, Need.None, () => CameraRefusal(cam));
            _crew[i].Operator = -1;   // none seen yet: the first refresh writes every card
        }
    }

    private string? CameraRefusal(int cam)
    {
        var (has, op, mine) = _crew[cam];
        if (!has) return "Not on this stage.";
        if (mine) return null;
        if (_film.ButtonPressed) return op != 0 ? $"Player {op} operates it." : null;
        return Refusal(Need.Cue) is { } why ? why + " Press Film it myself to film." : null;
    }

    /// <summary>A camera's press: leave the one held, film it (Film it myself), else cut to it.</summary>
    private void PressCamera(int cam)
    {
        _statusAt = 0;
        if (_crew[cam].Mine) { Run("/concert camera leave"); return; }
        if (!_film.ButtonPressed) { Run($"/concert cue camera {cam + 1}"); return; }
        // the viewfinder is full screen: the desk closes
        Close();
        Run($"/concert camera take {cam + 1}");
    }

    /// <summary>The program full screen: the desk is drawn over the view, so it closes. "on", never the toggle: a view left on behind the desk must not go off.</summary>
    private void ShowProgram()
    {
        Close();
        Run("/concert view on");
    }

    /// <summary>The picture needs the program viewport rendering: asked for only while the Live tab is in front.</summary>
    private void HoldProgram(bool want)
    {
        if (want == _progHeld) return;
        _progHeld = want;
        ConcertCameras.ProgramWanted += want ? 1 : -1;
        if (want) return;
        _thumb.Texture = null;
        _thumbCams = null;
    }

    private void RefreshLive()
    {
        var desk = _rig!.Desk;
        var svc = ConcertService.Instance;
        Lit(_followSong, desk.HeldSection == null);
        for (int i = 0; i < _moods.Length; i++) Lit(_moods[i], desk.HeldSection == (ShowSection)((int)ShowSection.Calm + i));
        Lit(_blackout, desk.Blackout);
        SetFader(_master, desk.Master);
        Put(_masterShown, FormattableString.Invariant($"{_master.Value * 100:F0}%"));
        SetFader(_emoji, _rig.EmojiLevel);
        Put(_emojiShown, _emoji.Value <= 0 ? "none" : _emoji.Value < 0.75 ? "some" : "lots");
        int pick = svc?.ScreenPickOf(Stadium) ?? ScreenFx.PickAuto;
        foreach (var (b, p) in _screens) Lit(b, p == pick);

        var recorder = ConcertBroadcast.Instance?.Recorder;
        int rec = recorder is { Recording: true } ? (int)recorder.Seconds : -1;
        if (rec != _recordShown)
        {
            _recordShown = rec;
            _record.Text = rec < 0 ? "Record" : $"Stop · {Clock(rec)}";
        }

        var cams = _rig.Cameras;
        int air = cams?.OnAir ?? -1;
        if (cams != null && (_thumbCams != cams || _airShown != air))
        {
            _thumbCams = cams;
            _airShown = air;
            _thumb.Texture = cams.ProgramTexture;
            _offAir.Visible = false;
        }
        _picture.AddThemeStyleboxOverride("panel", cams != null ? _pictureAir : _pictureRest);
        Put(_airName, air < 0 ? "On air" : $"On air · {air + 1} {CameraRig.Names[Math.Min(air, CameraRig.Names.Length - 1)]}");
        _airName.TooltipText = _airName.Text;
        Put(_technique, cams == null ? "" : $"{(cams.Manual ? "held" : "auto")} · {cams.OnAirTechnique}");
        Lit(_auto, cams is { Manual: false });
        Put(_camHint, _film.ButtonPressed ? "Pick the camera you want to hold" : _mayCue ? "Pick a camera to put it on air" : "Press Film it myself, then pick a camera");

        for (int i = 0; i < _cameras.Length; i++)
        {
            bool has = cams != null && i < cams.Rigs.Count;
            long op = has ? cams!.Rigs[i].Operator : 0;
            bool mine = op != 0 && svc?.IsMe(op) == true;
            var b = _cameras[i];
            Lit(b, has && i == air);
            if (_crew[i] == (has, op, mine) && b.Text.Length > 0) continue;
            _crew[i] = (has, op, mine);
            string state = !has ? "not on this stage" : mine ? "you film it" : op != 0 ? $"player {op} films" : "";
            b.Text = state.Length == 0 ? $"{i + 1}  {CameraRig.Names[i]}" : $"{i + 1}  {CameraRig.Names[i]}\n{state}";
            b.AddThemeFontSizeOverride("font_size", UiTheme.Px(state.Length == 0 ? UiTheme.FontSmall : UiTheme.FontTiny));
        }
    }
}
