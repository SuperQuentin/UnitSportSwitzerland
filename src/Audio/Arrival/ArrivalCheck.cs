using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Terrain.Fixture;

namespace UnitSport.Audio.Arrival;

/// <summary>
/// <c>--arrivalmusiccheck --world fixture --chunks fixture:summit --systems ui,physics,audio</c> (#3295): walks up
/// the course's hill: the music starts once on the top, not again in the cooldown, not after a jump or a car
/// ride, not while a radio is heard. Then renders each piece, times it and writes it to test_output/arrivalmusic/.
/// </summary>
public partial class ArrivalCheck : ChatProbe
{
    public static bool Requested => CmdArgs.Has("--arrivalmusiccheck");

    private readonly Func<FootPlayer?> _me;
    private readonly Func<Vector3, float?> _ground;
    private readonly Teleporter? _teleporter;
    private GlobalPos _start;

    public ArrivalCheck(ItemController items, Func<FootPlayer?> me, Func<Vector3, float?> ground, Teleporter? teleporter = null) : base(items, "arrivalmusiccheck", "", "arrivalmusic_")
    {
        _me = me;
        _ground = ground;
        _teleporter = teleporter;
    }

    public ArrivalCheck() : this(null!, () => null, _ => null) { }

    protected override FootPlayer? Me => _me();

    /// <summary>A loudspeaker the ears cannot miss, as a carried radio is.</summary>
    private sealed partial class Radio : AudioStreamPlayer3D, IMusicSpeaker
    {
        public float SourceDb => 0;
        public bool Close => true;
        public override void _EnterTree() => MusicFocus.Add(this);
        public override void _ExitTree() => MusicFocus.Remove(this);
    }

    public override async void _Ready()
    {
        await Until(() => GetViewport().GetCamera3D() != null, 60);
        if (Me == null) GetParent<ClientWorld>().ToggleMode();
        var music = ArrivalMusic.Instance;
        if (music == null || !await Until(() => Me is { } m && m.IsOnFloor(), 90))
        {
            Fail($"no music ({music != null}) or player on the ground");
            return;
        }
        // a command-line run drops the body from the free camera's height: a fall that knocks it out
        await Until(() => Me!.Down != 0, 3);
        await Until(() => Me!.Down == 0 && !Me.KnockedOut, 30);
        GameSettings.Current.ArrivalMusic = true;
        if (CmdArgs.Value("--arrivaltour") is { } tour)
        {
            await Tour(music, tour);
            return;
        }
        _start = Me!.Global;
        var course = FixtureCourse.Create("summit")!;
        double top = FixtureCourse.SummitEast, foot = 0;

        await Seconds(2);
        await WalkTo(foot + 200);
        Expect(music.Started == 0, $"a walk on the flat: nothing ({music.Started})");
        await WalkTo(top);
        Expect(await Until(() => music.Started == 1, 6), $"walked up to the top: the music starts ({music.Started})");
        Expect(await Until(() => music.Sounding, 60), $"it is heard ({music.Current?.Title})");
        Expect(music.TitleText.EndsWith(" m"), $"the title gives the height ({music.TitleText})");
        if (DisplayServer.GetName() != "headless")
        {
            await Seconds(2.5);
            GD.Print($"{Log} shot {Shot("title")}");
            // the longer title, with a place's name, to look at
            music.ShowWords("Summit cross near Tsanton de Madzorin", "2 469 m");   // the longest real one met
            await Seconds(1.5);
            GD.Print($"{Log} shot {Shot("title_named")}");
        }

        // the radio's side panel open: the longest name stays clear of it
        music.ShowWords("Summit cross near Tsanton de Madzorin", "2 469 m");
        RadioUi.Instance?.Preview(church: "preview");   // the panel as it opens, without a radio
        await Seconds(1.5);
        float free = GetViewport().GetVisibleRect().Size.X - RadioUi.Taken;
        Expect(RadioUi.Instance is { IsOpen: true } && music.NameRect.Size.X > 100 && music.NameRect.End.X <= free,
            $"the title beside the radio panel (open {RadioUi.Instance?.IsOpen}, ends at {music.NameRect.End.X:F0}, panel from {free:F0})");
        if (DisplayServer.GetName() != "headless") GD.Print($"{Log} shot {Shot("title_radio_panel")}");
        RadioUi.Instance?.Close();

        await WalkTo(foot + 200);
        await WalkTo(top);
        await Seconds(2.5);
        Expect(music.Started == 1, $"a second climb within the cooldown: nothing ({music.Started})");

        music.Trigger.ForgetCooldown();
        await Jump(foot);
        music.Teleported();   // what the Teleporter's event calls
        Expect(await Until(() => !music.Sounding, 6), "a teleport: the piece fades out");
        await Seconds(2);
        await Jump(top - 120);
        await Seconds(2);
        await WalkTo(top);
        await Seconds(2.5);
        Expect(music.Started == 1, $"a jump next to the top, then a few steps: nothing ({music.Started})");

        music.Trigger.ForgetCooldown();
        await Jump(foot);
        await Seconds(2);
        bool rode = Me!.SetRide((RideKind)CarCatalog.First);
        await WalkTo(top);
        await Seconds(2.5);
        Expect(rode && music.Started == 1, $"driven to the top: nothing ({music.Started})");
        Me.TryInteract();   // E: out of the car
        await Until(() => Me.RideKindId == 0, 3);
        await Seconds(2.5);
        Expect(Me.RideKindId == 0 && music.Started == 1, $"out of the car up there: still nothing ({music.Started})");

        await Jump(foot);
        await Seconds(2);
        var radio = new Radio { Stream = new AudioStreamWav { Data = new byte[Dsp.Rate * 2], Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = Dsp.Rate, LoopMode = AudioStreamWav.LoopModeEnum.Forward, LoopEnd = Dsp.Rate - 1 } };
        Me.AddChild(radio);
        radio.Play();
        await WalkTo(top);
        await Seconds(2.5);
        Expect(music.Trigger.Effort && music.Started == 1, $"a radio playing: silent ({music.Started}, effort {music.Trigger.Effort})");
        // a real radio with a CD, as the panel puts it on, takes over from the loudspeaker; headless has no speakers
        var real = DisplayServer.GetName() == "headless" ? null : await Radio3m();
        radio.QueueFree();
        if (DisplayServer.GetName() != "headless")
        {
            await Seconds(2.5);
            Expect(real?.Speaker is { Playing: true } speaker && MusicFocus.Focus == speaker && music.Started == 1,
                $"a real radio playing: silent (started {music.Started}, heard {MusicFocus.Focus?.GetType().Name ?? "nothing"})");
            if (real != null) RadioManager.Instance!.Stop(real);
        }
        Expect(await Until(() => music.Started == 2 && music.Sounding, 60), $"the radio gone: it starts ({music.Started})");
        GameSettings.Current.ArrivalMusic = false;
        Expect(await Until(() => !music.Sounding && music.Current == null, 8), "switched off in the settings: it fades out");
        GameSettings.Current.ArrivalMusic = true;

        // up from the east, the grove west of the top closes the view; the body turned round has it open
        music.Trigger.ForgetCooldown();
        await Jump(top + 900);
        await Seconds(2);
        await WalkTo(top);
        await Seconds(2.5);
        Expect(music.Trigger.Effort && music.Started == 2, $"trees before the eyes: silent ({music.Started}, effort {music.Trigger.Effort})");
        await WalkTo(top + 40);
        Expect(await Until(() => music.Started == 3, 6), $"looking away from the trees: it starts ({music.Started})");

        await Render();
        await Finish(0);
    }

    private async Task Render()
    {
        string dir = ProjectSettings.GlobalizePath("res://test_output/arrivalmusic");
        System.IO.Directory.CreateDirectory(dir);
        foreach (var piece in ArrivalPieces.All)
        {
            var watch = Stopwatch.StartNew();
            var task = Task.Run(() =>
            {
                var (left, right) = ArrivalPieces.Render(piece);
                return ArrivalPieces.Pcm(left, right);
            });
            while (!task.IsCompleted) await Seconds(0.05);
            double seconds = watch.Elapsed.TotalSeconds;
            string path = System.IO.Path.Combine(dir, piece.Id + ".wav");
            ArrivalPieces.WriteWav(path, task.Result);
            GD.Print(FormattableString.Invariant(
                $"{Log} {piece.Title}: {ArrivalPieces.Seconds(piece):F1} s of music, rendered in {seconds:F2} s on a worker, {task.Result.Length / 1048576.0:F1} MB, {path}"));
        }
    }

    /// <summary>Walks the body east or west along the course to <paramref name="east"/> metres from the start, 20 m each half second, on the ground.</summary>
    private async Task WalkTo(double east)
    {
        while (true)
        {
            double d = east - East;
            if (Math.Abs(d) < 0.5) break;
            Place(East + Math.Clamp(d, -20, 20));
            await Seconds(0.5);
        }
    }

    private async Task Jump(double east)
    {
        Place(east);
        await Seconds(1.2);
    }

    /// <summary>Metres east of the start.</summary>
    private double East => _start.OffsetTo(Me!.Global).East;

    private void Place(double east)
    {
        var me = Me!;
        var at = me.GlobalPosition + me.Origin!.Frame.WorldOfEnu(me.Global, new Vector3((float)(east - East), 0, 0));
        if (_ground(at) is { } ground)
            me.GlobalPosition = new Vector3(at.X, ground + 0.4f, at.Z);
        me.Velocity = Vector3.Zero;
    }
}
