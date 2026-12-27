using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.Concert;

/// <summary>
/// <c>--concertrecordcheck</c> (#2833), offline at a forced show as <see cref="ConcertDeskProbe"/> is
/// (<c>--chunks &lt;main&gt;/terrain_chunks --at 2498751,1114890 --concert 11</c>), windowed: the frame's cost without
/// and with a recording; a 720p recording by <c>/concert record</c> and a 1080p one by the desk's button, each with a
/// 0.7 s freeze and three flashes on the program camera clicked on the clean feed's bus, with as many clicks on the
/// Concert and Crowd buses that must not be in the file (the second with my volume muted
/// and a new set hosted under it); the files checked with ffprobe / ffmpeg; then a recording ended by the broadcast
/// going away. It quits while one more records (<c>quit.mp4</c>: look at it after). Pictures in
/// <c>test_output/concert/record_*.png</c>.
/// </summary>
public partial class ConcertRecordProbe : Node
{
    public static bool Requested => CmdArgs.Has("--concertrecordcheck");

    private readonly Func<FootPlayer?> _local;
    private int _failed;
    private MeshInstance3D? _flash;
    private AudioStreamPlayer _click = null!, _room = null!, _crowd = null!;

    public ConcertRecordProbe(Func<FootPlayer?> local)
    {
        _local = local;
        Name = "ConcertRecordProbe";
    }

    public override void _Ready() => _ = Run();

    private async Task Wait(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    private void Check(bool ok, FormattableString what)
    {
        GD.Print($"[concertrecord] {(ok ? "ok" : "FAIL")}: {FormattableString.Invariant(what)}");
        if (!ok) _failed++;
    }

    private static void Log(FormattableString what) => GD.Print($"[concertrecord] {FormattableString.Invariant(what)}");

    private static ConcertRecorder Recorder => ConcertBroadcast.Instance!.Recorder;
    private static ConcertRig? Rig => ConcertRig.Live.Values.FirstOrDefault(r => IsInstanceValid(r) && r.IsInsideTree());

    private static int Effects(string bus) => AudioServer.GetBusEffectCount(AudioServer.GetBusIndex(bus));

    private async Task Run()
    {
        FootPlayer? me = null;
        for (int i = 0; i < 1200 && (me == null || !me.IsOnFloor()); i++)
        {
            me = _local();
            if (me == null && i % 50 == 25) await Tap(PlayerInput.ToggleMode);   // on foot: the ears at the venue
            await Wait(0.1);
        }
        for (int i = 0; i < 600 && Rig?.Cameras == null; i++) await Wait(0.1);
        if (me == null || Rig?.Plan is not { } plan || ConcertDeskUi.Instance is not { } ui) { Finish("no player, no concert or no desk"); return; }
        // beside the front-of-house console, facing the stage
        var desk = Rig.ToGlobal(plan.Desk);
        var stage = Rig.ToGlobal(new Vector3(plan.Origin.X, 0, plan.Origin.Y));
        me.GlobalPosition = desk + Rig.GlobalBasis * new Vector3(0, 0.5f, 0) + (stage - desk).Normalized() * -2.2f;
        me.Velocity = Vector3.Zero;
        await Wait(5.0);   // the world round the stadium streams in

        if (CmdArgs.Value("--concertrecordcheck") is { } mode && mode is ("music" or "close" or "closeidle")) { await Music(ui, mode); return; }

        _click = new AudioStreamPlayer { Stream = Click(), Bus = ConcertRecorder.FeedBus };
        _room = new AudioStreamPlayer { Stream = Click(), Bus = ConcertSound.BusName };
        _crowd = new AudioStreamPlayer { Stream = Click(), Bus = ConcertSound.CrowdBus };
        ConcertRecorder.EnsureFeedBus();
        AddChild(_click);
        AddChild(_room);
        AddChild(_crowd);
        await IdleBus();
        await Costs();

        ConcertService.RunLocal("/concert desk");
        await Wait(1.0);
        await Press(ui, "Host this set");
        await Wait(2.0);
        ui.SelectTab("music");
        await Wait(1.0);
        Log($"setlist: {Rig!.Music.Setlist.Count} CDs");
        await Press(ui, "Stop PA");   // the clicks must be the loudest thing
        await Wait(2.0);

        int effects = Effects(ConcertRecorder.FeedBus);

        // 720p, the command
        ui.Close();
        ConcertService.RunLocal("/concert record start probe720 720");
        Check(Recorder.Recording, $"'/concert record start probe720 720' records");
        await Segment(8.0, null);
        Check(Rig!.Cameras.ProgramSize == new Vector2I(1280, 720), $"the program renders at 720p ({Rig.Cameras.ProgramSize})");
        double wanted720 = Recorder.Seconds;
        ConcertService.RunLocal("/concert record stop");
        await Verify(wanted720, 720, effects);

        // 1080p, the desk's button, my concert volume muted
        int bus = AudioServer.GetBusIndex(ConcertSound.BusName);
        float db = AudioServer.GetBusVolumeDb(bus);
        AudioServer.SetBusMute(bus, true);
        ConcertService.RunLocal("/concert desk");
        await Wait(0.6);
        ui.SelectTab("cameras");
        await Wait(0.6);
        var button = ui.FindChild("record", true, false) as Button;
        Check(button?.Text == "Record", $"the Cameras tab has a Record button ({button?.Text})");
        float width = button?.Size.X ?? 0;
        button?.EmitSignal(BaseButton.SignalName.Pressed);
        await Wait(1.6);
        Check(Recorder.Recording, $"and it starts a recording");
        Check(button?.Text.StartsWith("Stop · 0:0", StringComparison.Ordinal) == true && MathF.Abs(button.Size.X - width) < 0.5f,
            $"it counts the time and keeps its width ({button?.Text}, {width:F0} -> {button?.Size.X:F0} px)");
        Shot("record_desk.png");
        ui.Close();
        await Segment(8.0, async () =>
        {
            Shot("record_screen.png");
            await Frame();
        });
        Check(Rig!.Cameras.ProgramSize == new Vector2I(1920, 1080), $"the program renders at 1080p ({Rig.Cameras.ProgramSize})");
        // a new set under it: the rig is built again, the recording follows
        ConcertService.RunLocal("/concert desk");
        await Wait(0.3);
        var before = Rig;
        await Press(ui, "New random set");
        await Wait(2.5);
        Check(Rig != before && Recorder.Recording && Rig?.Cameras.ProgramSize == new Vector2I(1920, 1080), $"a new set builds a new rig and the recording goes on at 1080p");
        ui.SelectTab("cameras");
        await Wait(0.6);
        double wanted1080 = Recorder.Seconds;
        (ui.FindChild("record", true, false) as Button)?.EmitSignal(BaseButton.SignalName.Pressed);
        await Wait(0.6);
        Check(!Recorder.Recording && (ui.FindChild("record", true, false) as Button)?.Text == "Record", $"the button stops it");
        ui.Close();
        AudioServer.SetBusMute(bus, false);
        AudioServer.SetBusVolumeDb(bus, db);
        await Verify(wanted1080, 1080, effects);

        // the world going away with a recording running: the broadcast leaves the tree
        ConcertService.RunLocal("/concert record start leave 720");
        await Wait(3.0);
        var broadcast = ConcertBroadcast.Instance!;
        var recorder = broadcast.Recorder;
        var parent = broadcast.GetParent();
        var t = Stopwatch.StartNew();
        parent.RemoveChild(broadcast);
        Check(recorder.LastFile is { } left && File.Exists(left), $"the broadcast leaving the tree finishes the file first ({t.Elapsed.TotalSeconds:F1} s: {recorder.LastFile})");
        Check(Effects(ConcertRecorder.FeedBus) == effects, $"and takes its capture off the bus");
        broadcast.QueueFree();
        parent.AddChild(new ConcertBroadcast());
        await Wait(1.0);

        ConcertService.RunLocal("/concert record start quit 720");
        Check(Recorder.Recording, $"recording 'quit', then quitting the game under it: {ConcertRecorder.Directory}/quit.mp4");
        await Wait(3.0);
        Finish(null);
    }

    /// <summary>
    /// <c>--concertrecordcheck music</c>, on a profile with CDs: 40 s of a real song at 1080p to listen to, with the program
    /// view and a snap on the way, then a second recording left running for the window's X (somebody closes it).
    /// <c>close</c> is that second part alone, <c>closeidle</c> the same with nothing recorded, to compare.
    /// </summary>
    private async Task Music(ConcertDeskUi ui, string mode)
    {
        ConcertService.RunLocal("/concert desk");
        await Wait(1.0);
        await Press(ui, "Host this set");
        await Wait(2.0);
        ui.Close();
        ConcertService.RunLocal("/concert song play");
        await Wait(3.0);
        var music = Rig!.Music;
        Log($"setlist: {music.Setlist.Count} CDs, playing {music.Song?.Title ?? "nothing"}");
        Check(music.Song != null, $"a CD plays");
        if (mode == "music") await Listen();
        if (mode != "closeidle") ConcertService.RunLocal("/concert record start windowx 1080");
        await Wait(4);
        GD.Print($"[concertrecord] close the window now, pid {OS.GetProcessId()} ({_failed} failed so far)");
    }

    private async Task Listen()
    {
        ConcertService.RunLocal("/concert record start music 1080");
        var on = Rig!.Music;
        Log($"at {Recorder.Seconds:F3} s of the recording the song {on.Song?.Id} is at {ClockSync.ServerNow - on.SongStartedAt:F3} s; {on.Speakers.Count} hangs, heard {on.LoudestDelay() * 1000:F0} ms late here");
        Check(Recorder.Recording, $"a recording starts");
        await Wait(10);
        ConcertService.RunLocal("/concert view on");
        await Wait(10);
        Check(ConcertBroadcast.Instance!.Showing && ConcertCameras.ProgramWanted == 2, $"the program view shows it too ({ConcertCameras.ProgramWanted})");
        ConcertService.RunLocal("/concert snap");
        await Wait(5);
        ConcertService.RunLocal("/concert view off");
        await Wait(15);
        Check(Recorder.Recording && ConcertCameras.ProgramWanted == 1, $"the view and a snap leave the recording alone ({ConcertCameras.ProgramWanted})");
        ConcertService.RunLocal("/concert record stop");
        for (int i = 0; i < 100 && Recorder.Finishing; i++) await Wait(0.2);
        Check(Recorder.LastFile != null && Recorder.Dropped == 0, $"saved: {Recorder.LastFile} ({Recorder.Taken} pictures, {Recorder.Dropped} dropped, {Recorder.Padded} samples padded)");
    }

    private async Task Tap(string action)
    {
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = true });
        await Frame();
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = false });
        await Frame();
    }

    private async Task Press(ConcertDeskUi ui, string text)
    {
        var b = ui.FindChildren("*", "Button", true, false).OfType<Button>().FirstOrDefault(x => x.Text == text);
        Check(b != null, $"the desk has a '{text}' button");
        b?.EmitSignal(BaseButton.SignalName.Pressed);
        await Wait(0.6);
    }

    /// <summary>A bus nothing plays on still feeds a capture at its end (else the sound would lean on the padding alone).</summary>
    private async Task IdleBus()
    {
        int i = AudioServer.BusCount;
        AudioServer.AddBus();
        var capture = new AudioEffectCapture { BufferLength = 4f };
        AudioServer.AddBusEffect(i, capture);
        await Wait(1.0);
        capture.ClearBuffer();
        double t = RealClock.Now;
        await Wait(1.0);
        double secs = capture.GetFramesAvailable() / (double)AudioServer.GetMixRate();   // once per speaker pair
        Log($"a silent bus gave {secs:F2} s of sound in {RealClock.Now - t:F2} s; speaker mode {AudioServer.GetSpeakerMode()}, {AudioServer.GetMixRate():F0} Hz");
        AudioServer.RemoveBus(i);
    }

    /// <summary>The frame's cost: nothing, the program view's render alone, then recording at 720p and at 1080p.</summary>
    private async Task Costs()
    {
        var vsync = DisplayServer.WindowGetVsyncMode();
        int fps = Engine.MaxFps;
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        Engine.MaxFps = 0;
        Log($"window {GetViewport().GetVisibleRect().Size}, renderer {RenderingServer.GetCurrentRenderingMethod()}, {RenderingServer.GetVideoAdapterName()}");
        await Cost("not recording");
        ConcertCameras.ProgramWanted++;
        await Cost("program rendered at 720p, not recorded");
        ConcertCameras.ProgramWanted--;
        foreach (int height in new[] { 720, 1080 })
        {
            ConcertService.RunLocal($"/concert record start cost{height} {height}");
            await Cost($"recording {height}p");
            Log($"  {Recorder.Taken} pictures taken, {Recorder.Dropped} dropped, readback {(Recorder.Async ? "asynchronous" : "GetImage")}, {Recorder.LastEncoder}, {Recorder.Seconds:F1} s");
            ConcertService.RunLocal("/concert record stop");
            while (Recorder.Finishing) await Wait(0.2);
            if (Recorder.LastFile is { } file) File.Delete(file);
        }
        DisplayServer.WindowSetVsyncMode(vsync);
        Engine.MaxFps = fps;
    }

    private async Task Cost(string what)
    {
        await Wait(2.0);
        var times = new List<double>(8000);
        int gen2 = GC.CollectionCount(2);
        var clock = Stopwatch.StartNew();
        double last = 0;
        while (clock.Elapsed.TotalSeconds < 6)
        {
            await Frame();
            double now = clock.Elapsed.TotalMilliseconds;
            times.Add(now - last);
            last = now;
        }
        times.Sort();
        Log($"frame ms, {what}: mean {times.Average():F2}, p50 {times[times.Count / 2]:F2}, p99 {times[times.Count * 99 / 100]:F2}, max {times[^1]:F1}; {times.Count / 6.0:F0} fps, {GC.CollectionCount(2) - gen2} gen2 GCs");
    }

    /// <summary>A flash on the program camera and a click on the feed at 2, 4 and 6 s, one on the Concert and Crowd buses 1 s after each; a 0.7 s freeze at 3 s.</summary>
    private async Task Segment(double seconds, Func<Task>? middle)
    {
        int flashes = 0, heard = 0;
        bool stalled = false;
        double off = 0;
        while (Recorder.Recording && Recorder.Seconds < seconds)
        {
            double t = Recorder.Seconds;
            if (flashes < 3 && t >= 2 + 2 * flashes)
            {
                flashes++;
                Flash(true);
                _click.Play();
                off = t + 0.2;
            }
            if (_flash is { Visible: true } && t >= off) Flash(false);
            if (heard < 3 && t >= 3 + 2 * heard) { heard++; _room.Play(); _crowd.Play(); }   // not for the file
            if (!stalled && t >= 3)
            {
                stalled = true;
                System.Threading.Thread.Sleep(700);   // the deliberate freeze under test
            }
            if (middle != null && t >= 5) { var m = middle; middle = null; await m(); }
            await Frame();
        }
        Flash(false);
    }

    private void Flash(bool on)
    {
        if (_flash == null || !IsInstanceValid(_flash))
        {
            if (!on) return;
            _flash = new MeshInstance3D
            {
                Mesh = new QuadMesh { Size = new Vector2(8, 5) }, Position = new Vector3(0, 0, -1),
                MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = Colors.White, NoDepthTest = true },
            };
            Rig!.Cameras.GetNode<Camera3D>("Program/Camera").AddChild(_flash);
        }
        _flash.Visible = on;
    }

    private static AudioStreamWav Click()
    {
        const int rate = 48000;
        var data = new byte[rate / 10 * 2];
        for (int i = 0; i < data.Length / 2; i++) BitConverter.TryWriteBytes(data.AsSpan(2 * i), (short)(i / 8 % 2 == 0 ? 30000 : -30000));
        return new AudioStreamWav { Data = data, Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = rate };
    }

    private async Task Verify(double wanted, int height, int effects)
    {
        while (Recorder.Finishing) await Wait(0.2);
        await Wait(0.3);
        Check(ConcertCameras.ProgramWanted == 0 && Rig?.Cameras.ProgramSize == new Vector2I(1280, 720), $"{height}p: ProgramWanted {ConcertCameras.ProgramWanted}, viewport back to {Rig?.Cameras.ProgramSize}");
        Check(Effects(ConcertRecorder.FeedBus) == effects, $"{height}p: the capture is off the bus");
        if (Recorder.LastFile is not { } file || !File.Exists(file)) { Check(false, $"{height}p: a file was written"); return; }
        string stem = file[..^4];
        Check(!File.Exists(stem + ".video.mkv") && !File.Exists(stem + ".sound.wav"), $"{height}p: the temporary files are gone");
        Log($"{file}: {new FileInfo(file).Length / 1048576.0:F1} MB, {Recorder.LastEncoder}, {Recorder.Taken} pictures, {Recorder.Dropped} dropped, {Recorder.Padded} samples padded, readback {(Recorder.Async ? "asynchronous" : "GetImage")}");

        var video = Probe(file, "v:0", "codec_name,width,height,r_frame_rate,avg_frame_rate,nb_frames,duration,pix_fmt,color_space,color_transfer,color_primaries");
        var audio = Probe(file, "a:0", "codec_name,sample_rate,channels,duration");
        Log($"video {string.Join(' ', video.Select(p => p.Key + "=" + p.Value))}");
        Log($"audio {string.Join(' ', audio.Select(p => p.Key + "=" + p.Value))}");
        double Num(Dictionary<string, string> d, string k) => d.TryGetValue(k, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double x) ? x : -1;
        Check(video.GetValueOrDefault("codec_name") == "h264" && Num(video, "width") == height * 16 / 9 && Num(video, "height") == height && video.GetValueOrDefault("r_frame_rate") == "30/1",
            $"{height}p: H.264 {video.GetValueOrDefault("width")}x{video.GetValueOrDefault("height")} at {video.GetValueOrDefault("r_frame_rate")}");
        Check(Math.Abs(Num(video, "duration") - wanted) < 0.2, $"{height}p: {Num(video, "duration"):F2} s of picture for {wanted:F2} s recorded");
        Check(Math.Abs(Num(audio, "duration") - Num(video, "duration")) < 0.1, $"{height}p: {Num(audio, "duration"):F2} s of sound");

        var luma = Decode(file, "-map", "0:v:0", "-vf", "scale=1:1,format=gray", "-f", "rawvideo");
        var pcm = Decode(file, "-map", "0:a:0", "-ac", "1", "-ar", "48000", "-f", "s16le");
        var flashes = new List<double>();
        for (int i = 0, quiet = 0; i < luma.Length; i++)
        {
            if (luma[i] > 220) { if (quiet >= 15) flashes.Add(i / 30.0); quiet = 0; }
            else quiet++;
        }
        var clicks = new List<double>();
        for (int i = 0, last = -48000; i < pcm.Length / 2; i++)
        {
            if (Math.Abs((int)BitConverter.ToInt16(pcm, 2 * i)) < 18000) continue;
            if (i - last > 24000) clicks.Add(i / 48000.0);
            last = i;
        }
        double peak = 0, sum = 0;
        for (int i = 0; i < pcm.Length / 2; i++)
        {
            double x = BitConverter.ToInt16(pcm, 2 * i) / 32768.0;
            peak = Math.Max(peak, Math.Abs(x));
            sum += x * x;
        }
        Check(peak > 0.2, $"{height}p: the sound is not silent (peak {peak:F2}, rms {Math.Sqrt(sum / Math.Max(1, pcm.Length / 2)):F3})");
        var frozen = luma.Length;
        Check(flashes.Count == 3 && clicks.Count == 3, $"{height}p: {flashes.Count} flashes and {clicks.Count} clicks found in {frozen} frames");
        if (flashes.Count != clicks.Count || flashes.Count == 0) return;
        var offsets = flashes.Select((f, i) => (clicks[i] - f) * 1000).ToArray();
        Check(offsets.All(o => Math.Abs(o) < 100),
            $"{height}p: sound after picture by {string.Join(", ", offsets.Select(o => o.ToString("F0", CultureInfo.InvariantCulture)))} ms (flashes at {string.Join(", ", flashes.Select(f => f.ToString("F2", CultureInfo.InvariantCulture)))} s)");
    }

    private static Dictionary<string, string> Probe(string file, string stream, string entries)
    {
        var text = System.Text.Encoding.UTF8.GetString(Tool("ffprobe", "-v", "error", "-select_streams", stream, "-show_entries", "stream=" + entries, "-of", "default=nw=1", file));
        return text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim().Split('=', 2)).Where(p => p.Length == 2).ToDictionary(p => p[0], p => p[1]);
    }

    private static byte[] Decode(string file, params string[] args) => Tool("ffmpeg", ["-v", "error", "-i", file, .. args, "-"]);

    private static byte[] Tool(string tool, params string[] args)
    {
        var start = new ProcessStartInfo(BundledTools.Resolve(tool)) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (string a in args) start.ArgumentList.Add(a);
        using var p = Process.Start(start)!;
        var bytes = new MemoryStream();
        p.StandardOutput.BaseStream.CopyTo(bytes);
        p.WaitForExit();
        return bytes.ToArray();
    }

    private void Finish(string? error)
    {
        if (error != null) { GD.Print($"[concertrecord] RESULT: FAILED {error}"); GetTree().Quit(1); return; }
        GD.Print(_failed == 0 ? "[concertrecord] RESULT: ok" : $"[concertrecord] RESULT: FAILED {_failed} checks");
        GetTree().Quit(_failed == 0 ? 0 : 1);
    }

    private void Shot(string file)
    {
        string path = ProjectSettings.GlobalizePath("res://test_output/concert/" + file);
        DirAccess.MakeDirRecursiveAbsolute(path.GetBaseDir());
        GetViewport().GetTexture().GetImage().SavePng(path);
        Log($"screenshot {path}");
    }
}
