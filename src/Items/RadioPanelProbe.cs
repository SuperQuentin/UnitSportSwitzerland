using System.Collections.Generic;
using System.Linq;
using System;
using System.Threading.Tasks;
using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Audio.Cd.Lyrics;
using UnitSport.Audio.Cd.Motion;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Ui;
using UnitSport.Vehicles;

namespace UnitSport.Items;

/// <summary>
/// <c>--radiopanelcheck</c> (#375, #392, #3126), offline, <c>--world fixture</c>: a radio in the hand, Use
/// taps it on and off and, held, opens its panel: the list is there, the focus is on Play / Stop, the
/// screen's middle is free, a click there (where the freed cursor comes back) or Esc closes it and nothing
/// plays. Then the panel's work: a row plays, the scrubber, the four "At the end" buttons, the filters,
/// the search, Mix (off with its reason, open), the add form, badges with and without a bin, a car's
/// stations, a passenger's and a church's panel (previewed: none can be had offline). Windowed, pictures
/// of each go to <c>test_output/</c>. Read the <c>[radiopanel]</c> lines.
/// </summary>
public partial class RadioPanelProbe : Node
{
    public static bool Requested => CmdArgs.Has("--radiopanelcheck");

    private readonly Func<FootPlayer?> _local;
    private int _failed;

    public RadioPanelProbe(Func<FootPlayer?> local)
    {
        _local = local;
        Name = "RadioPanelProbe";
    }

    public override void _Ready() => _ = Run();

    private async Task Wait(double seconds) => await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);

    private static void Log(string what) => GD.Print($"[radiopanel] {what}");

    private void Check(bool ok, string what)
    {
        Log($"{(ok ? "ok" : "FAIL")}: {what}");
        if (!ok) _failed++;
    }

    private async Task Run()
    {
        FootPlayer? me = null;
        for (int i = 0; i < 1800; i++)
        {
            me = _local();
            if (me != null && me.IsOnFloor()) break;
            if (me == null && i % 50 == 25)
            {
                Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = true });
                Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = false });
            }
            await Wait(0.1);
        }
        if (me == null || ItemController.Instance is not { } items) { Log("RESULT: FAIL no local player"); GetTree().Quit(1); return; }
        // the list needs a CD in it: the chess type beat is burnt into the library at start
        for (int i = 0; i < 600 && CdLibrary.Instance is not { RatBeatId: >= 0 }; i++) await Wait(0.1);
        Log($"library ready: rat beat {CdLibrary.Instance?.RatBeatId}");

        var inv = items.Inventory;
        // a fresh radio in the first hotbar slot, nothing loaded
        inv.Put(0, new ItemStack(ItemId.Radio, 1));
        inv.Select(0);
        await Wait(0.5);

        // a tap of Use switches it on and off without the panel (#725); off keeps the CD for the next tap
        await Use();
        Check(RadioUi.Instance?.IsOpen != true, "a tap of Use opens no panel");
        Check(!Silent(inv), "a tap of Use switches the radio on (the first CD)");
        int first = RadioPlay.Decode(inv[0].Data)?.CdId ?? 0;
        await Use();
        Check(Silent(inv), "a second tap switches it off");
        Check(RadioPlay.DecodeAny(inv[0].Data)?.CdId == first && first != 0, $"and it keeps its CD ('{inv[0].Data}')");
        await Use();
        Check(RadioPlay.Decode(inv[0].Data)?.CdId == first, "a third tap puts the same CD back on");
        await Use();
        Check(Silent(inv), "off again");

        // twice: closed by a second Use, then by Esc
        foreach (bool esc in new[] { false, true })
        {
            await HoldUse();
            Check(RadioUi.Instance?.IsOpen == true, "holding Use opens the radio's panel");
            Check(RowsShown(), "the list is there on open");
            await Wait(0.2);
            Check(Focused() == "play_stop", $"the focus is on Play / Stop ({Focused()})");
            // where the freed cursor comes back: not the desktop's real pointer, which anyone may be moving
            var cursor = GetViewport().GetVisibleRect().Size / 2f;
            Check(PanelRect() is { } r && !r.HasPoint(cursor), $"the screen's middle is free ({cursor} vs {PanelRect()})");
            State("open");
            if (esc)
            {
                await Key(Godot.Key.Escape);
                Check(RadioUi.Instance?.IsOpen != true, "Esc closes it");
            }
            else
            {
                await Click();
                State("after a second Use");
                Check(RadioUi.Instance?.IsOpen != true, "a click off the player (where the cursor comes back) closes it");
                if (RadioUi.Instance?.IsOpen == true) await Key(Godot.Key.Escape);
            }
            State("closed");
            Check(Silent(inv), "closing without a choice plays nothing");

            await Key(Godot.Key.Space);   // a jump
            for (int i = 0; i < 3; i++) { await Wheel(MouseButton.WheelDown); State("wheel down"); }
            for (int i = 0; i < 3; i++) { await Wheel(MouseButton.WheelUp); State("wheel up"); }
            await Wait(1.0);
            Check(Silent(inv), "a jump and the wheel through the hotbar play nothing");
            inv.Select(0);
            await Wait(0.5);
        }

        await Panel(inv);
        await LastSong(inv);
        await Elsewhere(me, inv);

        Log(_failed == 0 ? "RESULT: ok" : $"RESULT: FAIL {_failed}");
        GetTree().Quit(_failed == 0 ? 0 : 1);
    }

    /// <summary>The panel on the radio in the hand (#3126): what its controls do.</summary>
    private async Task Panel(Inventory inv)
    {
        await HoldUse();
        await Wait(0.3);
        var row = Rows().FirstOrDefault();
        Check(row != null, "a song row to play");
        row?.EmitSignal(BaseButton.SignalName.Pressed);
        await Wait(0.5);
        Check(!Silent(inv), $"pressing \"{row?.Text}\" plays it");
        Check(RadioUi.Instance?.IsOpen == true && RowsShown(), "and the panel stays open with its list");
        Check(Inside(), "the panel stays inside the window");
        await Sizes();

        // #734: the scrubber moves the song, for everyone: a new start on the clock
        if (Find<HSlider>("seek") is { } scrub && RadioPlay.Decode(inv[0].Data) is { Length: > 4f } before)
        {
            scrub.Value = 0.5;
            await Wait(0.2);
            var after = RadioPlay.Decode(inv[0].Data);
            double at = after is { } a2 ? Net.ClockSync.ServerNow - a2.StartedAt : -1;
            Check(after != null && Math.Abs(at - before.Length * 0.5) < 1.0, $"the scrubber moves the song to the middle ({at:F1} s of {before.Length:F1})");
        }
        else Log("no scrubber or a CD too short: the scrub case is skipped");

        foreach (var mode in new[] { RadioMode.Repeat, RadioMode.All, RadioMode.Shuffle, RadioMode.Once })
        {
            Press(RadioUi.ModeButton(mode));
            await Wait(0.2);
            var set = RadioPlay.Decode(inv[0].Data)?.Mode;
            var pressed = Enum.GetValues<RadioMode>().Where(m => Find<Button>(RadioUi.ModeButton(m)) is { ButtonPressed: true }).ToArray();
            Check(set == mode && pressed.Length == 1 && pressed[0] == mode, $"\"At the end\": {mode} (radio {set}, pressed {string.Join(",", pressed)})");
        }

        // the D-pad's way from Play / Stop down to the list and back
        Find<Button>("play_stop")!.GrabFocus();
        var path = new List<string>();
        for (int i = 0; i < 8 && !Focused().StartsWith("cd_"); i++) { await Act("ui_down"); path.Add(Focused()); }
        Check(Focused().StartsWith("cd_"), $"down from Play / Stop reaches the list ({string.Join(" > ", path)})");

        await Filters();
        await Search();
        await Badges();

        Press("play_stop");
        await Wait(0.5);
        Check(Silent(inv), "Stop silences it");
        var mix = Find<Button>("mix")!;
        Check(mix.Disabled && mix.TooltipText == "Nothing is playing", $"Mix is off and says why: \"{mix.TooltipText}\"");

        // the add form: the link is kept over a close, and Esc closes with it open
        Press("add_song");
        await Wait(0.2);
        var link = Find<LineEdit>("link")!;
        Check(link.IsVisibleInTree(), "+ Song opens the add form in place");
        link.Text = "half a li";
        link.GrabFocus();
        await Wait(0.2);
        await Key(Godot.Key.Escape);
        Check(RadioUi.Instance?.IsOpen != true, "Esc closes it from the link box");
        await HoldUse();
        Check(Find<LineEdit>("link") is { } kept && kept.IsVisibleInTree() && kept.Text == "half a li", "the half-typed link is still there");
        if (Find<LineEdit>("link") is { } done) done.Text = "";
        Press("add_song");
        await Pad(JoyButton.Y);
        Check(Focused() == "search", $"pad Y goes to the search ({Focused()})");
        await Act("ui_cancel");
        Check(RadioUi.Instance?.IsOpen != true, "B closes it from the search box");
    }

    private async Task Filters()
    {
        foreach (var (name, shared, mine) in new[] { ("filter_shared", true, false), ("filter_mine", false, true), ("filter_all", true, true) })
        {
            Press(name);
            await Wait(0.2);
            var ids = Rows().Select(r => (string)r.Name).ToArray();
            Check(Find<Button>(name)!.ButtonPressed && ids.All(i => i.StartsWith("cd_-") ? mine : shared), $"{name}: {ids.Length} rows ({string.Join(" ", ids.Take(4))})");
        }
    }

    private async Task Search()
    {
        await Key(Godot.Key.Slash);
        Check(Focused() == "search", $"/ goes to the search ({Focused()})");
        var search = Find<LineEdit>("search")!;
        search.Text = "no such song";
        search.EmitSignal(LineEdit.SignalName.TextChanged, search.Text);
        await Wait(0.2);
        Check(!RowsShown() && RadioUi.Instance!.FindChildren("*", nameof(Label), true, false).OfType<Label>().Any(l => l.Text.StartsWith("Nothing matches")),
            "a search with no match says so");
        search.Text = "";
        search.EmitSignal(LineEdit.SignalName.TextChanged, "");
        await Wait(0.2);
        Check(RowsShown(), "cleared, the list is back");
        search.ReleaseFocus();
    }

    /// <summary>A car's driver with a station, a passenger, a church, silent and mixing; pictures of each.</summary>
    private async Task Elsewhere(FootPlayer me, Inventory inv)
    {
        var ui = RadioUi.Instance!;
        // the hand: playing, adding, silent, mixing
        inv.Put(0, new ItemStack(ItemId.Radio, 1));
        inv.Select(0);
        await Wait(0.3);
        await HoldUse();
        if (Find<LineEdit>("link") is { } link) link.Text = "";
        Shot("radiopanel_silent.png");
        Rows().FirstOrDefault()?.EmitSignal(BaseButton.SignalName.Pressed);
        await Wait(1.0);
        Shot("radiopanel_hand.png");
        Press("add_song");
        await Wait(0.4);
        Shot("radiopanel_adding.png");
        Press("add_song");
        ui.Preview(stems: true);
        await Wait(0.3);
        Press("mix");
        Find<Button>("mix")!.ButtonPressed = true;
        await Wait(0.4);
        Check(Find<HSlider>("voice") is { } v && v.IsVisibleInTree(), "Mix opens Voice and Band");
        Shot("radiopanel_mix.png");
        ui.Preview();
        Press("play_stop");
        ui.Close();

        // on the ground
        var radios = RadioManager.Instance!;
        var forward = (-me.GlobalTransform.Basis.Z with { Y = 0 }).Normalized();
        var spot = me.GlobalPosition + Vector3.Up * 1.2f + forward * 1.2f;
        radios.Throw(new RadioState("", 0, radios.Origin.ToGlobal(spot), radios.Origin.Frame.GridYawOf(spot, me.Rotation.Y), Vector3.Zero));
        await Wait(2.5);
        if (radios.Nearest(me.GlobalPosition, RadioManager.Reach + 2) is { } radio)
        {
            ui.Open(radio);
            await Wait(0.3);
            Check(Find<Button>("pick_up") is { } pick && pick.IsVisibleInTree(), "a radio in the world can be picked up");
            Rows().FirstOrDefault()?.EmitSignal(BaseButton.SignalName.Pressed);
            await Wait(1.0);
            Shot("radiopanel_ground.png");
            await Sized(new Vector2I(800, 600), "radiopanel_ground_800x600.png");
            await Sized(new Vector2I(1920, 1080), "radiopanel_ground_1920x1080.png");
            Press("play_stop");
            ui.Close();
        }
        else Check(false, "the thrown radio");

        ui.Preview(church: "preview");
        await Wait(0.5);
        Check(ui.IsOpen && Find<HSlider>("volume") is { Visible: false } && Find<Button>("mix") is { Visible: false }, "the church's volume is fixed: no fader, no Mix");
        Shot("radiopanel_church.png");
        ui.Preview();
        ui.Close();

        Check(me.SetRide(CarCatalog.All[0].Kind), "into a car");
        await Wait(1.5);
        ui.OpenCar();
        await Wait(0.3);
        Press("station_8");
        await Wait(0.8);
        Check(me.CarRadio == 8, "a station row tunes it");
        Check(Find<HSlider>("seek") is { } s && !s.IsVisibleInTree() && Find<Button>(RadioUi.ModeButton(RadioMode.Once)) is { } m && !m.IsVisibleInTree()
            && Find<Button>("mix") is { Disabled: true }, "a station: no seek, no \"At the end\", Mix off");
        Press("filter_stations");
        await Wait(0.3);
        Check(Rows().All(r => ((string)r.Name).StartsWith("station_")) && RowsShown(), "Stations shows the stations");
        Shot("radiopanel_driver.png");
        Press("filter_all");
        await Wait(0.3);
        Rows().FirstOrDefault()?.EmitSignal(BaseButton.SignalName.Pressed);
        await Wait(0.5);
        ui.Close();
        ui.Preview(passenger: true);
        ui.OpenCar();
        await Wait(0.6);
        Check(new[] { "prev", "play_stop", "next", "mix", RadioUi.ModeButton(RadioMode.All) }.All(n => Find<Button>(n) is { Disabled: true })
            && Find<HSlider>("volume") is { Editable: false } && Rows().All(r => r.Disabled), "a passenger's controls and rows are disabled");
        Check(Find<LineEdit>("search") is { Editable: true } && Find<Button>("add_song") is { Disabled: false }, "and the search and + Song work");
        Check(Focused().StartsWith("filter_"), $"the passenger's focus is on something usable ({Focused()})");
        Shot("radiopanel_passenger.png");
        ui.Preview();
        ui.Close();
        me.CarCd = "";
    }

    /// <summary>The same panel at another window size.</summary>
    private async Task Sized(Vector2I size, string shot)
    {
        if (DisplayServer.GetName() == "headless") return;
        var was = DisplayServer.WindowGetSize();
        DisplayServer.WindowSetSize(size);
        await Wait(0.6);
        Check(Inside(), $"inside the window at {size.X}x{size.Y} ({PanelRect()} in {GetViewport().GetVisibleRect().Size})");
        Shot(shot);
        DisplayServer.WindowSetSize(was);
        await Wait(0.6);
    }

    /// <summary>At the window's own size: the panel inside it, the middle left free at 1280x720 and wider.</summary>
    private async Task Sizes()
    {
        await Wait(0.1);
        var screen = GetViewport().GetVisibleRect().Size;
        if (screen.X >= 1280) Check(PanelRect() is { } p && p.Position.X > screen.X / 2, $"the middle of {screen} is free ({PanelRect()})");
    }

    private bool Inside() => PanelRect() is { } p && new Rect2(Vector2.Zero, GetViewport().GetVisibleRect().Size).Encloses(p);

    /// <summary>
    /// The badges of a row (#3126): made-up CDs shown in place of the list (the library is not touched), one with
    /// nothing, one with everything, one read before the version asked for.
    /// </summary>
    private async Task Badges()
    {
        var motion = new CdMotion(new string('0', 64), 1, 0.62f, 0.48f, 0f, 1, 200f);
        var read = new LyricTimeline { Version = 2 };
        var cd = new CdInfo(9001, "Nothing read, nothing tracked", 222f, 128f, 0f, MusicStyle.Electronic, 0.5f);
        RadioUi.Instance?.ShowSamples(new[]
        {
            cd,
            cd with { Id = 9002, Title = "Everything there", Duration = 200f, Lyrics = read, Motion = motion },
            cd with { Id = 9003, Title = "A very long title that has to end in an ellipsis instead of pushing the badges and the duration off the panel", Lyrics = new LyricTimeline(), Motion = motion with { Lips = 0f } },
        }, lyricsVersion: 2, binned: 9002);
        await Wait(0.3);
        var rows = RadioUi.Instance?.FindChildren(SongBadges.NodeName + "*", nameof(HBoxContainer), true, false)
            .OfType<HBoxContainer>().Where(b => b.IsVisibleInTree() && !b.IsQueuedForDeletion()).ToArray() ?? Array.Empty<HBoxContainer>();
        Check(rows.Length == 3, $"three CD rows with badges ({rows.Length})");
        if (rows.Length != 3) return;
        Check(Shows(rows[0], Icons.LyricsOff, "", Icons.DanceOff, Icons.LipsOff), "nothing: all three crossed out, no number");
        Check(Shows(rows[1], Icons.Lyrics, "v2", Icons.Dance, Icons.Lips), "everything: version, dance and lips");
        Check(Shows(rows[2], Icons.Lyrics, "v1↑", Icons.Dance, Icons.LipsOff), "an older reading: its number with an arrow");
        Check(rows[1].TooltipText == "Lyrics v2 · Dance in 62 % of the song · Lips in 48 % of the song", $"in words: \"{rows[1].TooltipText}\"");
        Check(rows[0].GetParent().GetParent<Button>().TooltipText.EndsWith("Lyrics not read · No dance tracking · No lips tracking"), "and in the row's tooltip");
        Check(Find<Button>("delete_9002") is { } bin && bin.IsVisibleInTree(), "one of them has a bin");
        Check(rows.All(r => Math.Abs(r.GlobalPosition.X - rows[0].GlobalPosition.X) < 1f), "the badges line up with and without a bin");
        Check(PanelRect() is { } panel && rows.All(r => panel.Encloses(r.GetGlobalRect())), "and stay inside the panel");
        Shot("radiopanel_badges.png");
    }

    private static bool Shows(HBoxContainer badges, Texture2D lyrics, string number, Texture2D dance, Texture2D lips) =>
        badges.GetChild(0).GetChild<TextureRect>(0).Texture == lyrics
        && (badges.GetChild(0).GetChildOrNull<Label>(1)?.Text ?? "") == number
        && badges.GetChild<TextureRect>(1).Texture == dance && badges.GetChild<TextureRect>(2).Texture == lips;

    /// <summary>
    /// #732: a radio switched off on a CD that is not the first of the list plays that one again from
    /// the panel's Play, rather than starting the list over.
    /// </summary>
    private async Task LastSong(Inventory inv)
    {
        var order = RadioQueue.Order(CdLibrary.Instance, withPersonal: true);
        if (order.Count < 2 || CdLibrary.Instance?.Find(order[^1]) is not { } last) { Log("only one CD: the last-song case is skipped"); return; }
        inv.Put(0, new ItemStack(ItemId.Radio, 1, RadioPlay.Off(new RadioPlay(last.Id, 0, last.Duration))));
        inv.Select(0);
        await Wait(0.3);
        await HoldUse();
        Check(Press("play_stop"), "Play in the panel");
        await Wait(0.5);
        Check(RadioPlay.Decode(inv[0].Data)?.CdId == last.Id, $"Play puts the last CD back on ({inv[0].Data}), not the first of the list");
        await Key(Godot.Key.Escape);
    }

    /// <summary>A screenshot into test_output/ when windowed (headless has no image).</summary>
    private void Shot(string file)
    {
        if (DisplayServer.GetName() == "headless") return;
        string path = ProjectSettings.GlobalizePath("res://test_output/" + file);
        DirAccess.MakeDirRecursiveAbsolute(path.GetBaseDir());
        GetViewport().GetTexture().GetImage().SavePng(path);
        Log($"screenshot {path}");
    }

    private static T? Find<T>(string name) where T : Node => RadioUi.Instance?.FindChild(name, true, false) as T;

    /// <summary>The song and station rows on screen.</summary>
    private static List<Button> Rows() => RadioUi.Instance?.FindChildren("*", nameof(Button), true, false).OfType<Button>()
        .Where(b => b.IsVisibleInTree() && b.HasMeta("tip")).ToList() ?? new List<Button>();

    private static bool Press(string name)
    {
        if (Find<Button>(name) is not { Disabled: false } b || !b.IsVisibleInTree()) { Log($"no button \"{name}\""); return false; }
        b.EmitSignal(BaseButton.SignalName.Pressed);
        // a toggle flips on a real press: the same here
        if (b.ToggleMode && name is "add_song") b.ButtonPressed = !b.ButtonPressed;
        else if (b.ToggleMode && b.ButtonGroup != null) b.ButtonPressed = true;
        return true;
    }

    private static bool RowsShown() => Rows().Count > 0;

    private string Focused() => GetViewport().GuiGetFocusOwner() is { } f ? f.Name : "none";

    private static Rect2? PanelRect() =>
        RadioUi.Instance?.GetChildren().OfType<PanelContainer>().FirstOrDefault() is { } p ? p.GetGlobalRect() : null;

    /// <summary>No radio stack holds a CD and no radio speaker sounds.</summary>
    private bool Silent(Inventory inv)
    {
        bool silent = true;
        for (int i = 0; i < inv.Capacity; i++)
            if (!inv[i].IsEmpty && inv[i].Id == ItemId.Radio && RadioPlay.Decode(inv[i].Data) != null)
            {
                Log($"slot {i} holds '{inv[i].Data}'");
                silent = false;
            }
        foreach (var speaker in GetTree().Root.FindChildren("*", nameof(RadioSpeaker), true, false).OfType<RadioSpeaker>())
            if (speaker.On && speaker.CdId != 0)
            {
                Log($"{speaker.GetPath()} plays CD {speaker.CdId} on bus {speaker.Bus}");
                silent = false;
            }
        return silent;
    }

    /// <summary>The Use key, as an action: a headless run has no captured mouse for the click to open with.</summary>
    private async Task Use()
    {
        foreach (bool down in new[] { true, false })
        {
            Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.UseItem, Pressed = down });
            await Wait(0.15);
        }
        await Wait(0.4);
    }

    /// <summary>Use held past <see cref="RadioTap.HoldTime"/>: the panel, not the switch (#725).</summary>
    private async Task HoldUse()
    {
        Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.UseItem, Pressed = true });
        await Wait(RadioTap.HoldTime + 0.25);
        Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.UseItem, Pressed = false });
        await Wait(0.4);
    }

    /// <summary>A left click where a player's cursor is: the centre while captured, else wherever it was put.</summary>
    private async Task Click()
    {
        var at = GetViewport().GetVisibleRect().Size / 2f;
        foreach (bool down in new[] { true, false })
        {
            // pushed into the viewport like a real click: the GUI sees it first, then the game
            GetViewport().PushInput(new InputEventMouseButton
            {
                ButtonIndex = MouseButton.Left, Pressed = down, Position = at, GlobalPosition = at,
                ButtonMask = down ? MouseButtonMask.Left : 0,
            });
            await Wait(0.15);
        }
        await Wait(0.4);
    }

    private void State(string when)
    {
        var focus = GetViewport().GuiGetFocusOwner();
        var inv = ItemController.Instance!.Inventory;
        Log($"{when}: selected {inv.Selected} ({inv.HeldId}), panel {(RadioUi.Instance?.IsOpen == true ? "open" : "shut")}, focus {(focus == null ? "none" : $"{focus.GetType().Name} '{(focus as Button)?.Text}' visible {focus.IsVisibleInTree()}")}");
    }

    private async Task Key(Key key)
    {
        foreach (bool down in new[] { true, false })
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = down });
        await Wait(0.4);
    }

    private async Task Act(string action)
    {
        foreach (bool down in new[] { true, false })
            Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = down });
        await Wait(0.2);
    }

    private async Task Pad(JoyButton button)
    {
        foreach (bool down in new[] { true, false })
            Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = button, Pressed = down });
        await Wait(0.4);
    }

    private async Task Wheel(MouseButton button)
    {
        var at = GetViewport().GetVisibleRect().Size / 2f;
        foreach (bool down in new[] { true, false })
            GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = button, Pressed = down, Position = at, GlobalPosition = at, Factor = 1f });
        await Wait(0.3);
    }
}
