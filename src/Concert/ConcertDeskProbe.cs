using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Concert;

/// <summary>
/// <c>--concertdeskcheck</c> (#885), offline on the real tiles at Stade de Genève with a forced show
/// (<c>--chunks &lt;main&gt;/terrain_chunks --at 2498751,1114890 --concert 11</c>): the player is put at
/// the front-of-house console, E opens the light desk's screen (the key's own path), its buttons host
/// the set, hold the peak, fire the confetti and pull the master down, each checked on the service
/// and the rig; the MVR-xchange row pulls a rig from a loopback station (#960); Esc closes it.
/// Also: what a player who does not run the show sees, the bar's states, rows that keep their focus, where the old tab ids
/// lead and a one-column layout. Windowed, it saves <c>test_output/concert/desk_*.png</c>. <c>--concertdeskcheck tracking</c>: Setup, Singer's moves only.
/// <c>--concertdeskcheck newsong &lt;audio file&gt; [video file]</c>: a new song from the Songs tab only (#3000), the video tracked when given (minutes).
/// </summary>
public partial class ConcertDeskProbe : Node
{
    public static bool Requested => CmdArgs.Has("--concertdeskcheck");

    private readonly Func<FootPlayer?> _local;
    private int _failed;

    public ConcertDeskProbe(Func<FootPlayer?> local)
    {
        _local = local;
        Name = "ConcertDeskProbe";
    }

    public override void _Ready() => _ = Run();

    private async Task Wait(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);

    private void Check(bool ok, FormattableString what)
    {
        GD.Print($"[concertdesk] {(ok ? "ok" : "FAIL")}: {FormattableString.Invariant(what)}");
        if (!ok) _failed++;
    }

    private void Check(bool ok, string what) => Check(ok, (FormattableString)$"{what}");

    private async Task Press(string action)
    {
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = true });
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = false });
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private static Button? ButtonNamed(Node root, string text)
    {
        foreach (var n in root.FindChildren("*", "Button", true, false))
            if (n is Button b && b.Text == text) return b;
        return null;
    }

    private async Task Click(string text, double wait = 0.6)
    {
        var b = ConcertDeskUi.Instance is { } ui ? ButtonNamed(ui, text) : null;
        Check(b != null, $"the desk has a '{text}' button");
        b?.EmitSignal(BaseButton.SignalName.Pressed);
        await Wait(wait);
    }

    private static T? Part<T>(string name) where T : Node => ConcertDeskUi.Instance?.FindChild(name, true, false) as T;

    /// <summary>Presses a button by its node name, checking it is there and can be used.</summary>
    private async Task Tap(string name, double wait = 0.6)
    {
        var b = Part<Button>(name);
        Check(b is { Disabled: false }, $"the desk's '{name}' can be pressed ({(b == null ? "missing" : b.TooltipText)})");
        b?.EmitSignal(BaseButton.SignalName.Pressed);
        await Wait(wait);
    }

    private async Task Run()
    {
        FootPlayer? me = null;
        for (int i = 0; i < 1200 && (me == null || !me.IsOnFloor()); i++)
        {
            me = _local();
            if (me == null && i % 50 == 25) await Press(PlayerInput.ToggleMode);
            await Wait(0.1);
        }
        ConcertRig? rig = null;
        for (int i = 0; i < 600 && rig == null; i++)
        {
            rig = ConcertRig.Live.Values.FirstOrDefault();
            await Wait(0.1);
        }
        if (me == null || rig?.Plan is not { } plan) { Finish("no player or no concert"); return; }

        // the check's songs burn in the background: the set is made of what the library holds
        int fixtures = OS.GetCmdlineUserArgs().Count(a => a == "--cdfixture");
        for (int i = 0; i < 1800 && ConcertService.Addable(new HeldSet(Array.Empty<int>(), Array.Empty<float>(), default)).Count() < fixtures; i++) await Wait(0.1);

        // beside the console, on the floor in front of the riser
        var desk = rig.ToGlobal(plan.Desk);
        me.GlobalPosition = desk + rig.GlobalBasis * new Vector3(0, 0.5f, 0) + (rig.ToGlobal(new Vector3(plan.Origin.X, 0, plan.Origin.Y)) - desk).Normalized() * -2.2f;
        me.Velocity = Vector3.Zero;
        await Wait(2.0);
        Check(ConcertDeskUi.At(me) == rig, $"at the console ({me.GlobalPosition.DistanceTo(desk):F1} m from it)");

        await Press(PlayerInput.InteractMount);
        await Wait(0.5);
        Check(ConcertDeskUi.Instance?.IsOpen == true, $"E opens the light desk");
        Shot("desk_open.png");
        if (CmdArgs.Value("--concertdeskcheck") == "tracking") { await Tracking(); Finish(null); return; }

        if (CmdArgs.Value("--concertdeskcheck") == "newsong") { await NewSong(rig); Finish(null); return; }

        await NotRunning();
        await Tap("host");
        var svc = ConcertService.Instance;
        Check(svc?.SeedFor(0) == rig.Event.Seed, $"'Run this show' hosts set {rig.Event.Seed} ({svc?.SeedFor(0)})");
        // hosting builds the rig again: the screen follows the new one
        await Wait(1.0);
        rig = ConcertRig.Live.Values.First();
        Check(ConcertDeskUi.Instance?.IsOpen == true, $"the screen stays open on the set's new rig");
        Check(Part<Control>("banner") is { Visible: false }, "and its banner goes: this player runs the show");
        ConcertDeskUi.Instance!.SelectTab("live");
        await Wait(0.6);
        await Click("Peak");
        Check(svc?.CuesOf(0) is { Held: (int)ShowSection.Peak } && rig.Desk.Section == ShowSection.Peak, $"'Peak' holds the peak ({rig.Desk.Section})");
        await Click("Confetti", 0.1);
        Check(rig.Patch.Fixtures.Where(f => f.Type.Kind == FixtureKind.Confetti).Any(f => rig.Patch.Get01(f, Attr.Fire) > 0.5f), $"'Confetti' fires the cannons");
        Shot("desk_peak.png");
        var slider = ConcertDeskUi.Instance!.FindChild("master", true, false) as HSlider;
        if (slider != null)
        {
            slider.Value = 0.4;
            slider.EmitSignal(Slider.SignalName.DragEnded, true);
            await Wait(0.6);
        }
        Check(MathF.Abs(rig.Desk.Master - 0.4f) < 0.01f, $"the master fader pulls the rig down ({rig.Desk.Master:F2})");
        await Xchange(svc);
        await Cameras();
        await Music();
        await Tracking();
        await Tabs();

        ConcertDeskUi.Instance!.SelectTab("live");   // nothing opened on it: the first Esc is the desk's
        await Press("ui_cancel");
        await Wait(0.4);
        Check(ConcertDeskUi.Instance?.IsOpen == false, $"Esc closes it");
        await Anywhere(me);
        Finish(null);
    }

    /// <summary>
    /// What a player who does not run the show sees (the banner, greyed controls with the reason), then what this one sees
    /// before hosting: songs free offline, the cues waiting for a run show.
    /// </summary>
    private async Task NotRunning()
    {
        var ui = ConcertDeskUi.Instance!;
        ui.Guest = true;
        ui.SelectTab("live");
        await Wait(0.8);
        bool Off(string name) => Part<Button>(name) is { Disabled: true, FocusMode: Control.FocusModeEnum.None };
        Check(Part<Control>("banner") is { Visible: true } && Part<Button>("host") is { Visible: false }, "a player who does not run the show gets the banner, without 'Run this show'");
        Check(new[] { "go", "mood_peak", "burst_confetti", "blackout", "screen_off", "cam_auto", "prev", "play_stop", "next", "mix", "cut_3" }.All(Off), "the cues, the transport and the cameras are greyed");
        Check(Part<HSlider>("master") is { Editable: false } && Part<HSlider>("pa") is { Editable: false } && Part<HSlider>("seek") is { Editable: false }, "and the faders for everyone");
        Check(Part<Button>("mood_peak")!.TooltipText.StartsWith("Run this show first"), $"with the reason in the tooltip ({Part<Button>("mood_peak")!.TooltipText})");
        Check(new[] { "record", "full_screen", "film" }.All(n => Part<Button>(n) is { Disabled: false }) && Part<HSlider>("my_volume") is { Editable: true }, "Record, Full screen, Film it myself and Only me stay");
        Shot("desk_guest_live.png");
        ui.SelectTab("songs");
        await Wait(0.6);
        Check(Part<Button>("shuffle") is { Disabled: true } && Part<Button>("reset") is { Disabled: true }, "the set cannot be changed");
        Shot("desk_guest_songs.png");
        ui.Guest = false;
        await Wait(0.6);
        Check(Part<Button>("host") is { Visible: true, Disabled: false }, "offline, this player may run it");
        Check(Off("mood_peak") && Part<Button>("reset") is { Disabled: false }, "before that: songs free, cues waiting");
    }

    /// <summary>
    /// The camera switcher (#2060): a press puts a rig on air, with Film it myself it takes one (the desk closes), the button
    /// says who has it; the picture asks the program viewport to render only while the tab is in front.
    /// </summary>
    private async Task Cameras()
    {
        var rig = ConcertRig.Live.Values.First();   // the Pull above built the set's rig again
        var ui = ConcertDeskUi.Instance!;
        ui.SelectTab("cameras");
        await Wait(0.6);
        Check(ConcertCameras.ProgramWanted > 0, $"the Live tab asks for the program render ({ConcertCameras.ProgramWanted})");
        var cut = ui.FindChild("cut_3", true, false) as Button;
        Check(cut != null, "the camera switcher has camera 3");
        cut?.EmitSignal(BaseButton.SignalName.Pressed);
        await Wait(2.5);
        Check(rig.Cameras.OnAir == 2, $"a press on camera 3 puts it on air ({rig.Cameras.OnAir + 1})");
        Shot("desk_cameras_cut.png");
        ui.SelectTab("show");
        await Wait(0.3);
        Check(ConcertCameras.ProgramWanted == 0, $"leaving the Live tab stops the program render ({ConcertCameras.ProgramWanted})");
        ui.SelectTab("cameras");
        await Wait(0.4);
        Part<Button>("film")!.ButtonPressed = true;
        await Wait(0.4);
        Shot("desk_live_film.png");
        await Tap("cut_5", 2.0);
        Check(!ui.IsOpen, "a press with 'Film it myself' on closes the desk for the viewfinder");
        Check(rig.Cameras.Rigs[4].Operator != 0, $"and takes camera 5 ({rig.Cameras.Rigs[4].Operator})");
        ConcertService.RunLocal("/concert camera leave");
        await Wait(0.8);
        Check(rig.Cameras.Rigs[4].Operator == 0, "'/concert camera leave' frees it");
        await Press(PlayerInput.InteractMount);
        await Wait(0.5);
        Check(ui.IsOpen, "E opens the desk again");

        Check(Part<Button>("film") is { ButtonPressed: false }, "and Film it myself is off again");

        // Full screen: one press closes the desk and shows the camera on air, also when the view was already on behind it
        foreach (bool already in new[] { false, true })
        {
            if (already) ConcertService.RunLocal("/concert view on");
            ui.SelectTab("cameras");
            await Tap("full_screen", 0.5);
            Check(!ui.IsOpen && ConcertBroadcast.Instance is { Showing: true }, $"'Full screen' closes the desk and shows the view (already on: {already})");
            Check(ConcertCameras.ProgramWanted == 1, $"and only the view asks for the program render ({ConcertCameras.ProgramWanted})");
            if (!already) Shot("desk_program_view.png");
            await Press("ui_cancel");
            await Wait(0.3);
            Check(ConcertBroadcast.Instance is { Showing: false } && ConcertCameras.ProgramWanted == 0, $"Esc leaves the view ({ConcertCameras.ProgramWanted})");
            await Press(PlayerInput.InteractMount);
            await Wait(0.5);
            Check(ui.IsOpen, "E opens the desk after the view");
        }
    }

    /// <summary>
    /// The Songs tab and the music bar (#2127): the set's rows, Next, Stop and Play, a song opened and moved up (the focus
    /// goes with it), a CD taken out and added back from the library, the PA level for everyone and my own concert volume,
    /// each checked on the set the service holds.
    /// </summary>
    private async Task Music()
    {
        var ui = ConcertDeskUi.Instance!;
        var svc = ConcertService.Instance;
        var rig = ConcertRig.Live.Values.First();
        ui.SelectTab("music");
        await Wait(0.8);
        int n = rig.Music.Setlist.Count;
        Check(n == 0 || ui.FindChild("song_play_1", true, false) is Button, $"the Songs tab lists the set ({n} songs) with its Play now");
        Shot("desk_music.png");
        if (n < 3) { GD.Print($"[concertdesk] fewer than 3 CDs in the library: the setlist edits are skipped"); return; }
        int before = rig.Music.SongIndex;
        await Tap("next", 1.0);
        Check(svc?.SetOf(0) is { } held && rig.Music.SongIndex == (before + 1) % n, $"'Next' plays the next song ({before + 1} -> {rig.Music.SongIndex + 1} of {n}), the set held by the server");
        var label = Part<Label>("bar_song")!;
        Check(label.Text == rig.Music.Song?.Title || label.Text == "Between songs" || label.Text == rig.Music.Setlist[rig.Music.SongIndex].Title, $"the bar names the song ({label.Text})");
        await Tap("play_stop", 0.8);
        Check(label.Text == "The PA is stopped" && Part<HSlider>("seek") is { Editable: false }, $"Stop: the bar says the PA is stopped ({label.Text})");
        Shot("desk_bar_stopped.png");
        await Tap("play_stop", 0.8);
        Check(label.Text != "The PA is stopped", $"Play starts it again ({label.Text})");
        if (rig.Music.Song is { } playing)
        {
            Part<HSlider>("seek")!.Value = playing.Duration - 1;
            await Wait(2.0);
            if (rig.Music.GapTime >= 0) Check(label.Text == "Between songs", $"between two songs the bar says so ({label.Text}, {Part<Label>("bar_then")!.Text})");
            else GD.Print("[concertdesk] no gap seen after the song's end: 'Between songs' not checked");
        }

        int second = rig.Music.Setlist[1].Id;
        await Tap("song_row_2", 0.4);
        Check(Part<Button>("song_up_2")!.IsVisibleInTree() && !Part<Button>("song_up_1")!.IsVisibleInTree(), "a song of the set opens in place, one at a time");
        Shot("desk_songs_open.png");
        await Press("ui_cancel");
        await Wait(0.3);
        Check(ui.IsOpen && !Part<Button>("song_up_2")!.IsVisibleInTree() && GetViewport().GuiGetFocusOwner() == Part<Button>("song_row_2"), "Esc shuts the song first, the focus back on its row");
        await Tap("song_row_2", 0.4);
        Part<Button>("song_up_2")!.GrabFocus();
        await Tap("song_up_2", 0.8);
        Check(rig.Music.Setlist[0].Id == second, $"'Up' on row 2 moves it first ({rig.Music.Setlist[0].Id}, wanted {second})");
        Check(GetViewport().GuiGetFocusOwner() is { } f && f.HasMeta("cd") && (int)f.GetMeta("cd") == second && Part<Button>("song_up_1")!.IsVisibleInTree(),
            $"the focus and the open song go with it over the rebuild ({GetViewport().GuiGetFocusOwner()?.Name})");
        var list = Part<ScrollContainer>("set_scroll")!;
        list.ScrollVertical = 24;
        await Wait(0.3);
        int scrolled = list.ScrollVertical;
        Part<Button>("song_row_1")!.ReleaseFocus();
        int last = rig.Music.Setlist[^1].Id;
        await Tap($"song_remove_{n}", 0.8);
        Check(scrolled == 0 || list.ScrollVertical > 0, $"the set keeps its scroll over a rebuild ({scrolled} -> {list.ScrollVertical})");
        Check(rig.Music.Setlist.Count == n - 1 && rig.Music.Setlist.All(c => c.Id != last), $"'Remove' on the last row takes CD {last} out ({rig.Music.Setlist.Count} songs)");
        var search = Part<LineEdit>("search")!;
        string title = Audio.Cd.CdLibrary.Instance?.Find(last)?.Title ?? "?";
        search.Text = title;
        search.EmitSignal(LineEdit.SignalName.TextChanged, title);
        await Wait(0.3);
        Shot("desk_songs_search.png");
        await Tap($"lib_add_{last}", 0.8);
        Check(rig.Music.Setlist.Count == n && rig.Music.Setlist[^1].Id == last, $"'Add' puts it back at the end ({rig.Music.Setlist.Count} songs)");
        search.Text = "";
        search.EmitSignal(LineEdit.SignalName.TextChanged, "");
        var mix = Part<Button>("mix")!;
        if (mix.Disabled) GD.Print($"[concertdesk] Mix off here: {mix.TooltipText}");
        mix.ButtonPressed = true;   // shown for the picture even on a song without stems, until the next refresh shuts it
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (DisplayServer.GetName() != "headless") await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Shot("desk_mix.png");
        mix.ButtonPressed = false;
        if (ui.FindChild("pa", true, false) is HSlider pa)
        {
            pa.Value = 0.6;
            pa.EmitSignal(Slider.SignalName.DragEnded, true);
            await Wait(0.6);
        }
        Check(MathF.Abs(rig.Music.PaLevel - 0.6f) < 0.01f && rig.Music.Speakers.All(s => MathF.Abs(s.Level - 0.6f) < 0.01f), $"the PA level fader sets the hangs for everyone ({rig.Music.PaLevel:F2})");
        float mine = GameSettings.Current.ConcertVolume;
        if (ui.FindChild("my_volume", true, false) is HSlider my)
        {
            my.Value = 0.5;
            my.EmitSignal(Slider.SignalName.DragEnded, true);
            await Wait(0.3);
        }
        int bus = AudioServer.GetBusIndex(ConcertSound.BusName);
        Check(MathF.Abs(GameSettings.Current.ConcertVolume - 0.5f) < 0.01f && bus >= 0 && MathF.Abs(AudioServer.GetBusVolumeDb(bus) - Audio.SfxBus.SliderDb(0.5f)) < 0.1f,
            $"'My volume' is this machine's Concert bus ({GameSettings.Current.ConcertVolume:F2}, {(bus >= 0 ? AudioServer.GetBusVolumeDb(bus) : float.NaN):F1} dB)");
        Shot("desk_music_edited.png");
        ConcertSound.SetVolume(FormattableString.Invariant($"{mine:F2}"));
        await Tap("reset", 0.6);
        Check(svc?.SetOf(0) == null, "'Reset' gives the venue its set from the seed back");
    }

    /// <summary>
    /// The Songs tab's "New song" (#3000): what cannot be asked says why and sends nothing; a file joins the library and the set through the
    /// real burner, and with a video given its performance is tracked by the real tracker.
    /// </summary>
    private async Task NewSong(ConcertRig rig)
    {
        var ui = ConcertDeskUi.Instance!;
        var cds = Audio.Cd.CdLibrary.Instance!;
        var svc = ConcertService.Instance!;
        string song = CmdArgs.Value("--concertdeskcheck", 2) ?? "";
        string? video = CmdArgs.Value("--concertdeskcheck", 3) is { } v && File.Exists(v) ? v : null;
        if (!File.Exists(song)) { Check(false, $"a song to add: --concertdeskcheck newsong <audio file> ('{song}')"); return; }
        LineEdit link = Part<LineEdit>("new_link")!, videos = Part<LineEdit>("new_videos")!;
        Button toSet = Part<Button>("new_to_set")!, track = Part<Button>("new_track")!;
        async Task Add(string text, string other = "")
        {
            link.Text = text;
            videos.Text = other;
            await Tap("new_add", 0.3);
        }
        async Task Until(Func<bool> done, double seconds)
        {
            double end = RealClock.Now + seconds;
            while (!done() && RealClock.Now < end) await Wait(0.2);
        }
        ui.SelectTab("music");
        Part<Button>("new_song")!.ButtonPressed = true;
        await Wait(0.5);
        Check(toSet.ButtonPressed && !track.ButtonPressed && !videos.Visible, "a new song joins the set and is not tracked unless asked");
        Shot("desk_newsong.png");
        await Add("");
        Check(ui.NewSongStatus.Contains("Paste a YouTube link"), $"nothing given says what to do ({ui.NewSongStatus})");
        await Add("https://example.com/watch?v=EK2w6qA5zz8");
        Check(ui.NewSongStatus.Contains("neither a YouTube link") && link.Text.Length > 0 && svc.NewSongsWaiting == 0, $"another site's link is refused, and kept to correct ({ui.NewSongStatus})");
        track.ButtonPressed = true;
        await Add(song);
        Check(videos.Visible && ui.NewSongStatus.Contains("no picture") && svc.NewSongsWaiting == 0, $"an audio file alone cannot be tracked ({ui.NewSongStatus})");
        track.ButtonPressed = false;
        Check(!videos.Visible, "the videos field goes with the toggle");

        string title = Path.GetFileNameWithoutExtension(song);
        // a fixture CD burning at boot must not hide the queue: the song waits for it
        await Add(song);
        Check(link.Text.Length == 0 && ui.NewSongStatus.Length > 0, $"asked for, the field is free for the next ({ui.NewSongStatus})");
        Shot("desk_newsong_burning.png");
        Audio.Cd.CdInfo? Cd(string name) => cds.All.Values.FirstOrDefault(c => c.Title == name);
        await Until(() => Cd(title) != null && svc.NewSongsWaiting == 0, 120);
        await Wait(0.5);
        var cd = Cd(title);
        Check(cd != null && rig.Music.Setlist.Any(c => c.Id == cd.Id), $"the file is a CD of the library and in the set ({cd?.Describe() ?? ui.NewSongStatus}; {rig.Music.Setlist.Count} songs)");
        Check(ui.NewSongStatus.StartsWith("Burnt"), $"and the desk says so ({ui.NewSongStatus})");
        Shot("desk_newsong_added.png");
        if (video != null)
        {
            track.ButtonPressed = true;
            toSet.ButtonPressed = false;
            int set = rig.Music.Setlist.Count;
            await Add(video);
            string clip = Path.GetFileNameWithoutExtension(video);
            await Until(() => ui.NewSongStatus.StartsWith("Tracking") && ui.NewSongStatus.Contains('%') || svc.NewSongsWaiting == 0 && !cds.Tracking, 240);
            Shot("desk_newsong_tracking.png");
            await Until(() => Cd(clip)?.Motion != null || svc.NewSongsWaiting == 0 && !cds.Tracking, 900);
            await Wait(0.5);
            Check(Cd(clip)?.Motion != null, $"a video's own performance is tracked ({ui.NewSongStatus})");
            Check(svc.SetOf(0)?.Ids.Contains(Cd(clip)?.Id ?? 0) != true, $"and it stays out of the set, as asked ({set} -> {rig.Music.Setlist.Count})");
            Shot("desk_newsong_tracked.png");
        }
        if (DisplayServer.GetName() == "headless") return;
        var before = DisplayServer.WindowGetSize();
        foreach (var size in new[] { new Vector2I(1280, 720), new Vector2I(800, 600), new Vector2I(1920, 1080) })
        {
            DisplayServer.WindowSetSize(size);
            await Wait(1.0);
            ui.SelectTab("music");
            await Wait(0.4);
            var r = ui.PanelRect;
            Check(r.End.X <= ui.ViewSize.X + 0.5f && r.End.Y <= ui.ViewSize.Y + 0.5f && Part<Button>("new_file")!.GetGlobalRect().End.X <= r.End.X && Part<Button>("new_add")!.GetGlobalRect().End.X <= r.End.X,
                $"new song at {size.X}x{size.Y}: the panel and its row fit, scrolls: {ui.Scrolls}");
            Shot($"desk_newsong_{size.X}x{size.Y}.png");
        }
        DisplayServer.WindowSetSize(before);
    }

    /// <summary>
    /// Setup, Singer's moves on a made-up track (<see cref="Audio.Cd.Motion.MotionTrack.Synth"/>): a song without one, the switches, and the
    /// way to the tracking page; then that page (<see cref="TrackPage"/>).
    /// </summary>
    private async Task Tracking()
    {
        var ui = ConcertDeskUi.Instance!;
        var show = new ConcertDeskUi.TrackingPreview { Title = "Probe song", Duration = 60 };
        try
        {
            ui.SelectTab("tracking");
            await Wait(0.4);
            Check(ui.TrackingText.Contains("See the tracking"), $"the section on the show's own song says how to get a track ({ui.TrackingText})");
            ConcertDeskUi.Preview = show;
            await Wait(0.4);
            Check(ui.TrackingText.Contains("No tracked performance"), $"a song without a track says so ({ui.TrackingText})");
            Check(Enumerable.Range(0, 3).All(i => ui.Switch(i).Disabled && ui.Switch(i).Text == "Off" && ui.PartInfo(i).Contains("no track")), $"its switches are off, with the reason ({ui.PartInfo(0)})");

            show.Track = Audio.Cd.Motion.MotionTrack.Read(Audio.Cd.Motion.MotionTrack.Synth(40));
            await Wait(0.4);
            Check(Enumerable.Range(0, 3).All(i => !ui.Switch(i).Disabled && ui.Switch(i).Text == "Off"), "with a track the three switches can be used, off");
            Check(ui.PartInfo(0) == "Seen in 60% of the song", $"the share is of the song, not of the track: 36 of 60 s ({ui.PartInfo(0)})");
            for (int i = 0; i < 3; i++) ui.Switch(i).ButtonPressed = true;
            await Wait(0.4);
            Check(show.Use == (MotionUse.Dance | MotionUse.Lips | MotionUse.Stage) && ui.Switch(1).Text == "On", $"the switches ask for each part ({show.Use})");
            ui.Switch(1).ButtonPressed = false;
            await Wait(0.4);
            Check(show.Use == (MotionUse.Dance | MotionUse.Stage) && ui.Switch(1).Text == "Off", $"a switch turns its part back to the game's own ({show.Use})");
            Check(ui.Switch(3).Disabled && ui.PartInfo(3) == "This track has none.", $"a track with nothing made up says so ({ui.PartInfo(3)})");
            show.Track = Audio.Cd.Motion.MotionTrack.Read(Audio.Cd.Motion.MotionTrack.Synth(40, guess: true));
            await Wait(0.4);
            Check(!ui.Switch(3).Disabled && ui.PartInfo(3) == "Made up for 7% more of the song" && ui.PartInfo(0) == "Seen in 60% of the song", $"what is made up is told apart from what was seen ({ui.PartInfo(3)}, {ui.PartInfo(0)})");
            ui.Switch(3).ButtonPressed = true;
            await Wait(0.4);
            Check((show.Use & MotionUse.Extend) != 0 && ui.Switch(3).Text == "On", $"the switch extends the moves to the gaps ({show.Use})");
            Shot("desk_tracking_switches.png");
            await TrackingPage(show);
        }
        finally
        {
            ConcertDeskUi.Preview = null;
            ui.FakeCd = null;
            ui.FakeJob = null;
            ui.Captured = null;
        }
    }

    /// <summary>
    /// The tracking page of a song of the set, on made-up jobs and performances: every state, the draft list of videos, what Start,
    /// Stop and Remove send (nothing reaches the server), the preview and the timeline, Back and the focus, one column.
    /// </summary>
    private async Task TrackingPage(ConcertDeskUi.TrackingPreview show)
    {
        var ui = ConcertDeskUi.Instance!;
        var rig = ConcertRig.Live.Values.First();
        bool windowed = DisplayServer.GetName() != "headless";
        var before = DisplayServer.WindowGetSize();
        if (windowed) DisplayServer.WindowSetSize(new Vector2I(1280, 720));
        var sent = ui.Captured = new List<string>();
        string Text(string name) => Part<Label>(name)?.Text ?? "";
        Button Main() => Part<Button>("track_main")!;
        Control? Focused() => GetViewport().GuiGetFocusOwner();

        // the clock may have the set between two songs here: put one on
        if (rig.Music.Song == null)
        {
            ConcertService.RunLocal("/concert song 1");
            for (int i = 0; i < 100 && rig.Music.Song == null; i++) await Wait(0.2);
        }
        ui.SelectTab("tracking");
        await Wait(0.6);
        int playing = rig.Music.Song?.Id ?? 0;
        Check(playing != 0, $"a song is playing ({rig.Music.Song?.Title})");
        await Tap("see_tracking");
        Check(ui.CurrentTab == "songs" && ui.TrackOpen == playing, $"'See the tracking' opens the playing song's page ({ui.CurrentTab}, CD {ui.TrackOpen})");
        Check(!ui.Strip.CanPick && !Part<Button>("track_play")!.IsVisibleInTree(), "the playing song has no preview: the music bar moves it");
        await Press("ui_cancel");
        await Wait(0.3);

        // the PA stopped: the song looked at must not start playing under the check (the fixtures are short)
        ConcertService.RunLocal("/concert song stop");
        await Wait(0.6);
        var set = rig.Music.Setlist;
        int at = 0;
        while (at < set.Count - 1 && set[at].Id == playing) at++;
        int n = at + 1, id = set[at].Id;
        float length = 60;
        var plain = set[at] with { Motion = null, Videos = null, Duration = length };
        var cd = plain;
        TrackJob? job = null;
        ui.FakeCd = c => c.Id == id ? cd : c;
        ui.FakeJob = c => c == id ? job : null;
        async Task State(TrackState state, int percent = 0, string step = "", int ahead = 0, string why = "")
        {
            job = new TrackJob(id, state, percent, step, ahead, why, true);
            await Wait(0.5);
        }

        await Tap($"song_row_{n}", 0.3);
        await Tap($"song_track_{n}");
        Check(ui.TrackOpen == id && Part<Control>("track_page")!.IsVisibleInTree() && !Part<LineEdit>("search")!.IsVisibleInTree(), "'Tracking' shows the page in place of the library");
        Check(Part<Button>("shuffle")!.IsVisibleInTree() && Part<Button>($"song_track_{n}") is { ButtonPressed: true }, "the set stays in sight, the button lit");
        Check(Text("track_state") == "Not tracked" && Main() is { Text: "Start tracking", Disabled: true } && !Part<Button>("track_remove")!.IsVisibleInTree() && !Part<Button>("track_moves")!.IsVisibleInTree(),
            $"a song without videos: not tracked, nothing to start, on Videos ({Text("track_state")}: {Text("track_line")})");
        var link = Part<LineEdit>("track_link")!;
        async Task Add(string url)
        {
            link.Text = url;
            await Tap("track_add", 0.3);
        }
        static string Video(int i) => $"https://youtu.be/probevideo{(char)('a' + i)}";
        await Add("");
        Check(Text("track_note") == "Paste a YouTube link first.", $"an empty field says what to do ({Text("track_note")})");
        await Add("https://example.com/watch?v=probevideo1");
        Check(Text("track_note").StartsWith("That is not a YouTube link") && link.Text.Length > 0, $"another site's link is refused, and kept to correct ({Text("track_note")})");
        await Add(Video(0));
        await Add(Video(0));
        Check(Text("track_note") == "That video is already in the list.", $"the same video once ({Text("track_note")})");
        for (int i = 1; i < Audio.Cd.CdLimits.TrackInputs; i++) await Add(Video(i));
        await Add(Video(20));
        Check(Text("track_note").StartsWith("12 videos at most") && Part<Button>("video_remove_11") != null && Part<Button>("video_remove_12") == null, $"twelve videos at most ({Text("track_note")})");
        Shot("desk_track_full.png");
        for (int i = Audio.Cd.CdLimits.TrackInputs - 1; i >= 2; i--) await Tap($"video_remove_{i}", 0.1);
        await Wait(0.4);
        Check(Part<Button>("video_remove_1") != null && Part<Button>("video_remove_2") == null && !Main().Disabled, "removed down to two, ready to start");
        Shot("desk_track_start.png");
        await Tap("track_back", 0.3);
        await Tap($"song_track_{n}");
        Check(Part<Button>("video_remove_1") != null, "the list is kept while the desk is open");

        await Tap("track_main", 0.3);
        Check(sent.Count == 1 && sent[0] == $"/concert track #{id} yt:probevideoa yt:probevideob", $"Start sends the list ({string.Join(" | ", sent)})");
        var percent = () => Part<Button>($"song_row_{n}")!.FindChildren("*", "Label", true, false).OfType<Label>().Where(l => l.Visible && (l.Text == "waiting" || l.Text.EndsWith('%'))).Select(l => l.Text).FirstOrDefault() ?? "";
        await State(TrackState.Waiting, ahead: 2);
        Check(Text("track_state") == "Waiting its turn" && Text("track_line") == "2 songs before it." && Main() is { Text: "Stop", Disabled: false } && percent() == "waiting",
            $"waiting: the place in the line, Stop, the row says so ({Text("track_state")}: {Text("track_line")}, row '{percent()}')");
        Check(Part<Button>("track_add") is { Disabled: true } && !link.Editable && Part<Button>("video_remove_0") is { Disabled: true }, "and the list is locked");
        Shot("desk_track_waiting.png");
        await State(TrackState.Tracking, 37, "Finding the singer in video 1 of 2.");
        Check(Text("track_state") == "Tracking, 37%" && Part<ProgressBar>("track_bar") is { Visible: true, Value: 37 } && percent() == "37%",
            $"running: percent, step, bar, and the row's ({Text("track_state")}: {Text("track_line")}, row '{percent()}')");
        Shot("desk_track_running.png");
        sent.Clear();
        await Tap("track_main", 0.3);
        Check(sent.Count == 1 && sent[0] == $"/concert track stop #{id}", $"Stop sends stop ({string.Join(" | ", sent)})");
        await State(TrackState.Stopped);
        Check(Text("track_state") == "Stopped" && Main() is { Text: "Start tracking", Disabled: false } && Part<Button>("video_remove_1") != null && percent() == "",
            $"stopped: the list is kept and can be started again ({Text("track_line")})");
        Shot("desk_track_stopped.png");
        await State(TrackState.Failed, why: "No video could be downloaded");
        Check(Text("track_state") == "Failed" && Text("track_line").StartsWith("No video could be downloaded.") && !Main().Disabled, $"failed: the reason ({Text("track_line")})");
        Shot("desk_track_failed.png");

        // the run ends well: the CD's own list is the player's again, one video left out
        var file = Audio.Cd.Motion.MotionTrack.Synth(40);
        cd = ConcertMotion.Give(plain, file) with { Videos = new Audio.Cd.TrackVideo[] { new(Video(0), "Live at the arena", true, ""), new(Video(1), "Fan video", false, "the sound is not this song") } };
        job = null;
        await Wait(0.5);
        Check(Text("track_state") == "Tracked" && Text("track_line").StartsWith("From 1 of 2 videos.") && Main() is { Text: "Track again", Disabled: true } && Part<Button>("track_remove")!.IsVisibleInTree(),
            $"tracked: what was used, 'Track again' waits for a change ({Text("track_line")})");
        Check(Part<Button>("track_moves")!.IsVisibleInTree() && Part<Button>("video_remove_0")!.IsVisibleInTree(), "both views, still on Videos");
        Shot("desk_track_videos.png");
        await Add(Video(2));
        Check(Main() is { Disabled: false, Text: "Track again" }, "a changed list can be tracked again");
        await Tap("video_remove_2", 0.5);
        Check(Main().Disabled, "and back to the tracked one it cannot");

        ui.Guest = true;
        await Wait(0.5);
        Check(Part<Button>("track_remove") is { Disabled: true } && Main().Disabled && Main().TooltipText.StartsWith("Only who runs the show"), $"not this player's show: both greyed with the reason ({Main().TooltipText})");
        ui.Guest = false;
        await Wait(0.5);
        sent.Clear();
        await Tap("track_remove", 0.4);
        Check(Ui.Modal.Current != null && sent.Count == 0, "Remove tracking asks first");
        Shot("desk_track_remove.png");
        ButtonNamed(Ui.Modal.Current!, "Keep")?.EmitSignal(BaseButton.SignalName.Pressed);
        await Wait(0.4);
        Check(sent.Count == 0 && ui.TrackOpen == id, "Keep keeps it");
        await Tap("track_remove", 0.4);
        ButtonNamed(Ui.Modal.Current!, "Remove")?.EmitSignal(BaseButton.SignalName.Pressed);
        await Wait(0.4);
        Check(sent.Count == 1 && sent[0] == $"/concert track off #{id}", $"Remove sends off ({string.Join(" | ", sent)})");

        sent.Clear();
        await Tap("track_back", 0.3);
        await Tap($"song_track_{n}");
        Check(ui.Motion.IsVisibleInTree() && Part<Button>("track_moves") is { ButtonPressed: true }, "a tracked song opens on Moves");
        show.Use = MotionUse.Dance | MotionUse.Lips | MotionUse.Stage;
        Check(ui.Strip.CanPick && ui.Strip.Runs(0).Count == 3 && ui.Strip.Runs(0)[0] == (0f, 10f) && ui.Strip.Runs(0)[1] == (12f, 30f) && ui.Strip.ShareText(0) == "60%",
            $"the timeline has the spans seen and the share ({string.Join(" ", ui.Strip.Runs(0))}, {ui.Strip.ShareText(0)})");
        foreach (var (t, state, words) in new[] { (5.0, MotionState.Tracked, "Tracked"), (9.9, MotionState.Fading, "Fading"), (11.0, MotionState.Unseen, "Default (not seen here)") })
        {
            ui.Strip.Pick(t);
            await Wait(0.4);
            if (windowed) Check(Enumerable.Range(0, 3).All(i => ui.Motion.StateOf(i) == state && ui.Motion.StateText(i) == words), $"at {t} s every part is {state} ({ui.Motion.StateText(0)})");
            Check(MathF.Abs(ui.Strip.Playhead - (float)t / length) < 0.01f, $"at {t} s the playhead is there ({ui.Strip.Playhead:F3})");
        }
        // a click where the picture's own middle of the timeline is
        ui.Strip._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = new Vector2(52 + (ui.Strip.Size.X - 96) * 0.25f, 10) });
        await Wait(0.3);
        Check(MathF.Abs(ui.Strip.Playhead - 0.25f) < 0.01f, $"a click on the timeline picks the moment ({ui.Strip.Playhead:F3})");
        Shot("desk_track_moves.png");
        await Tap("track_play", 1.0);
        float played = ui.Strip.Playhead;
        Check(played > 0.255f, $"Play previews it: the playhead runs ({played:F3})");
        await Tap("track_play", 0.4);
        float held = ui.Strip.Playhead;
        await Wait(0.5);
        Check(MathF.Abs(ui.Strip.Playhead - held) < 0.001f && sent.Count == 0, $"Pause holds it, and nothing was sent ({sent.Count})");
        cd = ConcertMotion.Give(plain, Audio.Cd.Motion.MotionTrack.Synth(40, guess: true));
        show.Use |= MotionUse.Extend;
        await Wait(0.5);
        ui.Strip.Pick(11);
        await Wait(0.4);
        if (windowed) Check(ui.Motion.StateText(0) == "Extended (made up)", $"made up moves say so ({ui.Motion.StateText(0)})");
        cd = ConcertMotion.Give(plain, Audio.Cd.Motion.MotionTrack.Synth(40, still: true));
        await Wait(0.5);
        if (windowed) Check(ui.Motion.StateText(2) == "Held (they hardly move)", $"one who stays put is held there ({ui.Motion.StateText(2)})");

        await Press("ui_cancel");
        await Wait(0.3);
        Check(ui.IsOpen && ui.TrackOpen == 0 && Part<LineEdit>("search")!.IsVisibleInTree() && Focused() == Part<Button>($"song_track_{n}"), $"Esc goes back to the library, the focus on Tracking ({Focused()?.Name})");

        ui.WidthLimit = 600;
        await Wait(0.3);
        Part<Button>("show_set")!.EmitSignal(BaseButton.SignalName.Pressed);
        await Wait(0.3);
        await Tap($"song_track_{n}");
        Check(Part<Control>("track_page")!.IsVisibleInTree() && !Part<Button>("shuffle")!.IsVisibleInTree(), "one column: the page takes it");
        Fits("tracking", "one column");
        Shot("desk_track_narrow.png");
        await Press("ui_cancel");
        await Wait(0.3);
        Check(ui.TrackOpen == 0 && Part<Button>("shuffle")!.IsVisibleInTree() && Focused() == Part<Button>($"song_track_{n}"), $"and back to the set, the focus on Tracking ({Focused()?.Name})");
        ui.WidthLimit = 1120;
        await Wait(0.3);

        foreach (var size in windowed ? new[] { new Vector2I(800, 600), new Vector2I(1920, 1080) } : Array.Empty<Vector2I>())
        {
            DisplayServer.WindowSetSize(size);
            await Wait(1.0);
            await Tap($"song_track_{n}");
            Fits("tracking", $"{size.X}x{size.Y}");
            Shot($"desk_track_{size.X}x{size.Y}.png");
            await Press("ui_cancel");
            await Wait(0.3);
        }
        if (windowed) DisplayServer.WindowSetSize(before);

        await Tap($"song_track_{n}");
        ui.Captured = null;   // this one is real
        await Tap($"song_remove_{n}", 0.8);
        Check(ui.TrackOpen == 0 && Part<LineEdit>("search")!.IsVisibleInTree(), "a song taken out of the set closes its page");
        ConcertService.RunLocal("/concert song auto");
    }

    /// <summary>
    /// Where the old tab ids lead; every tab and Setup section at the window sizes asked, inside the window with nothing past
    /// the panel's sides, a shot of each; the commands in the tooltips; a narrow panel's one column.
    /// </summary>
    private async Task Tabs()
    {
        var ui = ConcertDeskUi.Instance!;
        foreach (var (old, tab, section) in new[] { ("show", "setup", "show"), ("music", "songs", ""), ("lights", "live", ""), ("effects", "live", ""),
                     ("cameras", "live", ""), ("tracking", "setup", "moves"), ("network", "setup", "prog"), ("rig", "setup", "rig") })
        {
            ui.SelectTab(old);
            Check(ui.CurrentTab == tab && (section.Length == 0 || ui.CurrentSection == section), $"the old tab '{old}' leads to {tab} {section} ({ui.CurrentTab} {ui.CurrentSection})");
        }
        foreach (var (name, command) in new[] { ("next", "/concert song next"), ("shuffle", "/concert song shuffle"), ("mood_peak", "/concert cue peak"), ("ndi", "/concert ndi"), ("tap", "/concert cue bpm") })
            Check(Part<Button>(name)!.TooltipText.Contains(command), $"'{name}' names its command in its tooltip ({Part<Button>(name)!.TooltipText})");

        bool windowed = DisplayServer.GetName() != "headless";
        var before = DisplayServer.WindowGetSize();
        var pages = new[] { "songs", "live", "show", "moves", "rig", "prog", "video", "time" };
        foreach (var size in windowed ? new[] { new Vector2I(1280, 720), new Vector2I(800, 600), new Vector2I(1920, 1080) } : new[] { new Vector2I(0, 0) })
        {
            if (windowed)
            {
                DisplayServer.WindowSetSize(size);
                await Wait(1.0);
            }
            foreach (var id in pages)
            {
                ui.SelectTab(id);
                await Wait(0.5);
                Fits(id, $"{size.X}x{size.Y}");
                if (id == "live" && size.X == 1280) Check(!ui.Scrolls, "the Live tab needs no scroll bar at 1280x720");
                Shot($"desk_{id}_{size.X}.png");
            }
            ui.SelectTab("live");
            Part<Button>("all_fx")!.ButtonPressed = true;
            await Wait(0.5);
            Fits("all effects", $"{size.X}x{size.Y}");
            Shot($"desk_all_effects_{size.X}.png");
            await Press("ui_cancel");
            Check(ui.IsOpen && Part<Button>("all_fx") is { ButtonPressed: false }, "Esc goes back from all effects first");
        }
        if (windowed) DisplayServer.WindowSetSize(before);

        ui.WidthLimit = 600;   // a phone's width: one column
        await Wait(0.5);
        foreach (var id in pages)
        {
            ui.SelectTab(id);
            await Wait(0.5);
            Fits(id, "one column");
            Shot($"desk_narrow_{id}.png");
        }
        ui.SelectTab("songs");
        await Wait(0.3);
        Check(Part<Button>("show_set") is { } set && set.IsVisibleInTree() && !Part<Button>("shuffle")!.IsVisibleInTree(), "one column: a Library / Set switch");
        Part<Button>("show_set")!.EmitSignal(BaseButton.SignalName.Pressed);
        await Wait(0.3);
        Check(Part<Button>("shuffle")!.IsVisibleInTree() && !Part<LineEdit>("search")!.IsVisibleInTree(), "Set shows the set alone");
        Shot("desk_narrow_set.png");
        ui.WidthLimit = 1120;
        await Wait(0.3);
    }

    /// <summary>The panel inside the window and no shown control past its sides.</summary>
    private void Fits(string page, string size)
    {
        var ui = ConcertDeskUi.Instance!;
        var r = ui.PanelRect;
        var v = ui.ViewSize;
        var past = ui.FindChildren("*", "Control", true, false).OfType<Control>()
            .FirstOrDefault(c => c.IsVisibleInTree() && c is BaseButton or Label or HSlider or LineEdit && r.Grow(0.5f) is var g
                && (c.GetGlobalRect().Position.X < g.Position.X || c.GetGlobalRect().End.X > g.End.X));
        Check(r.Position.X >= 0 && r.Position.Y >= 0 && r.End.X <= v.X + 0.5f && r.End.Y <= v.Y + 0.5f && past == null,
            $"{page} at {size}: the panel fits ({r.Size} in {v}){(past == null ? "" : $", {past.Name} {past.GetGlobalRect()} sticks out")}, scrolls: {ui.Scrolls}");
    }

    /// <summary>Open from anywhere (#2060): <c>/concert desk</c> far from the console opens it and walking away does not close it.</summary>
    private async Task Anywhere(FootPlayer me)
    {
        var rig = ConcertRig.Live.Values.First();
        var ui = ConcertDeskUi.Instance!;
        if (ui.IsOpen) { await Press("ui_cancel"); await Wait(0.4); }
        var desk = rig.ToGlobal(rig.Plan!.Desk);
        me.GlobalPosition += new Vector3(40, 0, 0);
        me.Velocity = Vector3.Zero;
        await Wait(1.0);
        Check(ConcertDeskUi.At(me) == null && me.GlobalPosition.DistanceTo(desk) > ConcertDeskUi.WalkAway, "the player stands far from the console");
        Check(ConcertDeskUi.CanOpenAnywhere, "a concert is up to open from anywhere (the quick menu's wedge)");
        string reply = ConcertService.RunLocal("/concert desk") ?? "(null)";
        await Wait(1.5);
        Check(ui.IsOpen, $"'/concert desk' opens it far from the console ({reply})");
        Shot("desk_anywhere.png");
        await Wait(1.0);
        Check(ui.IsOpen, "and it stays open: no walk-away close");
        await Press("ui_cancel");
        await Wait(0.4);
        Check(!ui.IsOpen, "Esc closes it");
    }

    /// <summary>
    /// The MVR-xchange row (#960), on loopback: a station of the probe's offers set 21's rig, the
    /// screen lists it, Pull imports it on the hosted set, Xchange off leaves.
    /// </summary>
    private async Task Xchange(ConcertService? svc)
    {
        ConcertDeskUi.Instance!.SelectTab("rig");
        ConcertMvrTool.Xchange(new[] { "on", "DeskCheck", "local" }, null);   // the button's "on" would open the LAN
        var desk = new Mvr.MvrXchangeStation("DeskCheck", "Probe console", Mvr.MvrXchange.NewUuid()) { SaveFolder = OS.GetUserDataDir() + "/concert/xchange_probe" };
        desk.Start(System.Net.IPAddress.Loopback, 0, discovery: false);
        try
        {
            var mvr = Mvr.MvrFile.Write(Mvr.RigData.FromPatch(new StagePlan(ConcertPlanner.Plan(Terrain.Stadiums.StadiumCatalog.Geneva, 21)).Patch, "desk"), "desk");
            int n = Mvr.MvrFile.Read(mvr, "d.mvr", out _)?.Rig.Fixtures.Count ?? -1;
            desk.CommitFile(mvr, "Console rig.mvr", "set 21 from the console");
            ConcertMvrTool.Xchange(new[] { "join", $"127.0.0.1:{desk.Port}" }, null);
            for (int i = 0; i < 50 && ConcertMvrTool.Station?.Offers().Length != 1; i++) await Wait(0.1);
            await Wait(0.8);   // the screen's twice-a-second refresh
            var picker = ConcertDeskUi.Instance!.FindChildren("*", "OptionButton", true, false).OfType<OptionButton>()
                .FirstOrDefault(o => o.ItemCount > 0 && o.GetItemText(0).StartsWith("Console rig.mvr", StringComparison.Ordinal));
            Check(picker != null, $"the Xchange row lists the console's file ({ConcertMvrTool.Station?.Offers().Length} offered)");
            Check(Part<Button>("xchange") is { Text: "On", ButtonPressed: true }, $"and the switch says it is on");
            Shot("desk_xchange.png");
            await Click("Pull", 0.6);
            for (int i = 0; i < 100 && svc?.RigFor(0) == null; i++) await Wait(0.2);   // the file is read and checked off the frame
            Check(svc?.RigFor(0)?.Fixtures.Count == n, $"'Pull' imports it on the hosted set ({svc?.RigFor(0)?.Fixtures.Count} of {n} fixtures)");
            await Tap("xchange");
            Check(ConcertMvrTool.Station == null, $"the switch turns the station off");
        }
        finally
        {
            desk.Stop();
            ConcertMvrTool.Xchange(new[] { "off" }, null);
        }
    }

    private void Finish(string? error)
    {
        if (error != null) { GD.Print($"[concertdesk] RESULT: FAIL {error}"); GetTree().Quit(1); return; }
        GD.Print(_failed == 0 ? "[concertdesk] RESULT: ok" : $"[concertdesk] RESULT: FAIL {_failed} checks");
        GetTree().Quit(_failed == 0 ? 0 : 1);
    }

    private void Shot(string file)
    {
        if (DisplayServer.GetName() == "headless") return;
        string path = ProjectSettings.GlobalizePath("res://test_output/concert/" + file);
        DirAccess.MakeDirRecursiveAbsolute(path.GetBaseDir());
        GetViewport().GetTexture().GetImage().SavePng(path);
        GD.Print($"[concertdesk] screenshot {path}");
    }
}
