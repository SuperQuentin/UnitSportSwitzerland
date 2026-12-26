using System.Globalization;
using System.Threading.Tasks;
using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Concert;

/// <summary>
/// <c>--motionshots 20,42.5</c>, windowed: a real tracked performance on a show's lead, photographed at these seconds of the song into
/// <c>test_output/concert/motion/</c>, then the desk's Tracking tab. The song is a fixture CD (<c>--cdfixture song.ogg --motionfixture
/// song.motion</c>) and every part is switched on as the desk does. <c>--concert 5</c> has a singer in front (<c>concert/tracked-performance</c>).
/// </summary>
public partial class MotionShots : Node
{
    public static bool Requested => CmdArgs.Has("--motionshots");

    /// <summary>Seconds of the song played up to each picture: the walk and the fades are over by then.</summary>
    private const double RunUp = 4;

    private readonly Func<FootPlayer?> _local;
    private ConcertRig? _rig;
    private CdInfo? _cd;
    private double _at, _from;
    private Camera3D? _cam;
    private int _frames, _drawn, _flashing, _odd;   // since the lead was placed

    public MotionShots(Func<FootPlayer?> local)
    {
        _local = local;
        Name = "MotionShots";
        ProcessPriority = -100;
    }

    public MotionShots() : this(() => null) { }

    public override void _Ready() => _ = Guarded();

    private async Task Guarded()
    {
        string? bad;
        try { bad = await Run(); }
        catch (Exception e) { bad = e.ToString(); }
        GD.Print($"[motionshots] RESULT: {(bad == null ? "ok" : "FAIL " + bad)}");
        GetTree().Quit(bad == null ? 0 : 1);
    }

    private double SongT => Math.Min(_at, _at - RunUp + RealClock.Now - _from);

    public override void _Process(double delta)
    {
        if (_cd == null || !IsInstanceValid(_rig)) return;
        _rig!.Music.Forced = (_cd, SongT);
        _rig.CrowdSong = (_cd, SongT);
        bool drawn = Artists?.PoseNow != null, flashing = _rig.StrobeHz > 0f;
        _frames++;
        if (drawn) _drawn++;
        if (flashing) _flashing++;
        if (!drawn && !flashing) _odd++;
        if (_cam != null && Lead is { } lead)
        {
            var toward = (_rig.GlobalBasis * new Vector3(_rig.Plan!.Forward.X, 0, _rig.Plan.Forward.Y)).Normalized();
            _cam.GlobalPosition = lead.GlobalPosition + toward * 4.2f + Vector3.Up * 1.3f;
            _cam.LookAt(lead.GlobalPosition + Vector3.Up * 1.05f, Vector3.Up);
        }
    }

    private ConcertPerformers? Artists => _rig?.FindChild("Performers", true, false) as ConcertPerformers;
    private SkinnedFigure? Lead => Artists?.Lead;

    private async Task Wait(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);

    private async Task<bool> Until(Func<bool> done, double s)
    {
        for (double end = RealClock.Now + s; RealClock.Now < end; await Wait(0.2)) if (done()) return true;
        return done();
    }

    private async Task<string?> Run()
    {
        FootPlayer? me = null;
        for (int i = 0; i < 1200 && (me == null || !me.IsOnFloor()); i++)
        {
            me = _local();
            if (me == null && i % 50 == 25)
            {
                Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = true });
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                Input.ParseInputEvent(new InputEventAction { Action = PlayerInput.ToggleMode, Pressed = false });
            }
            await Wait(0.1);
        }
        if (!await Until(() => ConcertRig.Live.Values.Any(), 60) || ConcertService.Instance is not { } svc) return "no concert";
        CdInfo? cd = null;
        if (!await Until(() => (cd = CdLibrary.Instance?.All.Values.FirstOrDefault(c => CdLibrary.IsFixture(c) && c.Motion != null)) != null, 120)) return "no fixture CD with a track";
        GD.Print($"[motionshots] {cd!.Title}: {cd.Motion!.Describe()}");
        int seed = ConcertRig.Live.Values.First().Event.Seed;
        GD.Print($"[motionshots] {svc.Command(1, $"host {seed}", true, null)}");
        await Wait(1.5);   // hosting builds the rig again
        ConcertMotion.Ask(0, ConcertMotion.All, true);
        if (!await Until(() => ConcertMotion.UseAt(0) == ConcertMotion.All && ConcertMotion.For(cd) != null, 20)) return $"the switches or the file never came ({ConcertMotion.UseAt(0)})";
        _rig = ConcertRig.Live.Values.First();
        if (me != null) me.GlobalPosition = _rig.ToGlobal(_rig.Plan!.Desk) + Vector3.Up;
        _cam = new Camera3D { Fov = 40f, Far = 2000f };
        _rig.AddChild(_cam);
        _cam.AddChild(new OmniLight3D { LightEnergy = 1.2f, OmniRange = 9f, Position = new Vector3(0.8f, 1.2f, 0f) });   // the show's own light may be off them
        DisplayServer.WindowSetSize(new Vector2I(1280, 720));
        double last = 0;
        foreach (string s in CmdArgs.Value("--motionshots")!.Split(','))
        {
            _at = last = double.Parse(s, CultureInfo.InvariantCulture);
            _from = RealClock.Now;
            _cd = cd;
            _cam.Current = true;
            // a jump in the song: the lead is put where they are by then, not seen walking there from the last picture
            await Wait(0.3);
            Artists!.Rejoin();
            _frames = _drawn = _flashing = _odd = 0;
            await Until(() => SongT >= _at, RunUp + 5);
            var at = Artists!.LeadState;
            GD.Print(FormattableString.Invariant($"[motionshots] {_at:F1} s: x {at.X:F2} z {at.Z:F2} yaw {Mathf.RadToDeg(at.Yaw):F0} speed {MathF.Sqrt(at.Vx * at.Vx + at.Vz * at.Vz):F2} m/s, stepping {Artists.StepNow?.Moving ?? 0:F2}, pose {Artists.PoseNow?.Weight ?? 0:F2}, strobe {_rig.StrobeHz:F0} Hz, run-up: pose drawn in {100f * _drawn / Math.Max(1, _frames):F0}% of frames, strobe in {100f * _flashing / Math.Max(1, _frames):F0}%, no pose without a strobe in {_odd} of {_frames}, on the track's place {Artists.TrackedNow is { } on && on.OnTrackAt((_at - cd.BeatOffset) * cd.Bpm / 60.0)}"));
            await Wait(0.1);
            Shot(FormattableString.Invariant($"t{_at:000.0}{(ConcertMotion.For(cd)!.GuessedAt(_at) ? "_madeup" : "")}.png"));
        }
        ConcertDeskUi.Instance!.Open(_rig, anywhere: true);
        ConcertDeskUi.Instance.SelectTab("tracking");
        _from = RealClock.Now;
        await Until(() => SongT >= last, RunUp + 5);
        await Wait(0.4);
        Shot("desk.png");
        return null;
    }

    private void Shot(string file)
    {
        string path = ProjectSettings.GlobalizePath("res://test_output/concert/motion/" + file);
        DirAccess.MakeDirRecursiveAbsolute(path.GetBaseDir());
        GetViewport().GetTexture().GetImage().SavePng(path);
        GD.Print($"[motionshots] {path}");
    }
}
