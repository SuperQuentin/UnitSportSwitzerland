using System.Globalization;
using System.Threading.Tasks;
using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Concert;

/// <summary>
/// <c>--concerthardcheck</c> (#2130), offline on the real tiles (<c>--chunks &lt;main&gt;/terrain_chunks --at
/// 2498751,1114890 --concert 11 --time 22</c>): the crowd dances to a synthetic hardstyle track
/// (<see cref="HardDance.Synth"/>, analysed here, never burnt: no CD library is touched) through its drive,
/// break, build and drop, and the crowd's <c>hard_state</c> uniform must say so at each; a synthetic house
/// track leaves the crowd as it was, and a rap and hardstyle hybrid dances hard only in its hardstyle drop; a chorus on the house track raises hands (#2166). Windowed, it films the crowd from over the stage's front at each phase
/// (<c>test_output/concert/hard_*.png</c>) and times the frame with the hard crowd and with today's.
/// </summary>
public partial class ConcertHardProbe : Node
{
    public static bool Requested => CmdArgs.Has("--concerthardcheck");

    private readonly Func<FootPlayer?> _local;
    private int _failed;
    private ConcertRig? _rig;
    private CdInfo? _song;
    private double _songAt, _clockAt;

    public ConcertHardProbe(Func<FootPlayer?> local)
    {
        _local = local;
        Name = "ConcertHardProbe";
        ProcessPriority = -100;   // before the rig: it reads the song's time this frame
    }

    public override void _Ready() => _ = Run();

    public override void _Process(double delta)
    {
        if (_rig != null && _song != null) _rig.CrowdSong = (_song, _songAt + (RealClock.Now - _clockAt));
    }

    private async Task Wait(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);

    private void Check(bool ok, FormattableString what)
    {
        GD.Print($"[concerthard] {(ok ? "ok" : "FAIL")}: {FormattableString.Invariant(what)}");
        if (!ok) _failed++;
    }

    private void Play(CdInfo song, double t)
    {
        _song = song;
        _songAt = t;
        _clockAt = RealClock.Now;
    }

    private static CdInfo Analysed(int id, string title, float bpm, bool distorted, bool grid, out float first, out float dropAt)
    {
        float[] x = HardDance.Synth(bpm, distorted, true, 21, out first, out dropAt);
        var (gotBpm, off, style, energy, an) = grid ? BeatAnalyzer.AnalyseFull(x, HardDance.Rate, bpm, first) : BeatAnalyzer.AnalyseFull(x, HardDance.Rate);
        if (grid) (gotBpm, off) = (bpm, first);
        return new CdInfo(id, title, x.Length / (float)HardDance.Rate, gotBpm, off, style, energy, Analysis: an);
    }

    private async Task Run()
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
        for (int i = 0; i < 600 && _rig == null; i++)
        {
            _rig = ConcertRig.Live.Values.FirstOrDefault();
            await Wait(0.1);
        }
        if (_rig?.Crowd is not { } crowd || _rig.Plan is not { } plan) { Finish("no concert with a crowd"); return; }
        Check(plan.Event.Genre != Genre.Jazz, $"a standing crowd ({plan.Event.Genre}, {crowd.People} people)");

        var hard = Analysed(2130001, "hardfixture", 150f, true, false, out float first, out float dropAt);
        var house = Analysed(2130002, "housefixture", 126f, false, true, out _, out _);
        Check(hard.Hard, $"the hardstyle fixture is hard: {HardDance.Measure(hard)}");
        Check(!house.Hard, $"the house fixture is not: {HardDance.Measure(house)}");
        float bar = 4f * 60f / hard.Bpm;
        float breakAt = first + HardDance.DriveBars * bar;

        // a camera over the stage's front, looking out over the floor
        var fwd3 = new Vector3(plan.Forward.X, 0f, plan.Forward.Y);
        var front = plan.Round ? Vector3.Zero : new Vector3(plan.Origin.X, 0f, plan.Origin.Y);
        var cam = new Camera3D { Fov = 60f, Far = 2000f };
        _rig.AddChild(cam);
        cam.Position = front + fwd3 * 4f + Vector3.Up * 9f;
        cam.LookAt(_rig.ToGlobal(front + fwd3 * 40f), Vector3.Up);
        cam.Current = true;

        // each phase: song time, what hard_state must read (x hard, y kick in, z crouch, w since the drop)
        var phases = new (string Name, double T, Func<Vector4, bool> Want, string What)[]
        {
            ("drive", first + 6 * bar, s => s.Y > 0.9f && s.Z == 0f, "kick in, no crouch"),
            ("break", breakAt + 4 * bar, s => s.Y < 0.1f && s.Z == 0f, "kick out, no crouch: sway and phones"),
            ("build", dropAt - 4 * bar, s => s.Y == 0f && s.Z is > 0.3f and < 0.7f, "crouching half way"),
            ("build_end", dropAt - 0.5 * bar, s => s.Z > 0.85f, "down, the drop near"),
            ("drop", dropAt + 0.6, s => s.Y == 1f && s.Z == 0f && s.W < 1.2f, "the drop: the jump rolls out from the front"),
            ("drop_wave", dropAt + 2.0, s => s.W is > 1.5f and < 2.6f, "the wave further back"),
            ("after_drop", dropAt + 10 * bar, s => s.Y > 0.9f && s.W > 10f, "fists and the dancing groups"),
        };
        foreach (var (name, t, want, what) in phases)
        {
            // from a bar and a half before, so the held bass has let go in a break as it would in the song
            Play(hard, t - 1.6);
            await Wait(1.6);
            var s = crowd.HardState;
            var u = crowd.Material.GetShaderParameter("hard_state").AsVector4();
            Check(s.X == 1f && want(s) && u == s, $"{name}: {what} (hard_state {s}, uniform {u})");
            Shot($"hard_{name}.png");
        }

        // today's crowd for a song that is not hard
        Play(house, first + 6 * 4f * 60f / house.Bpm);
        await Wait(0.5);
        Check(crowd.HardState == ConcertCrowd.NotHard
              && crowd.Material.GetShaderParameter("hard_state").AsVector4() == ConcertCrowd.NotHard, $"house: today's crowd (hard_state {crowd.HardState})");
        Shot("hard_contrast_house.png");

        // a chorus on that song (#2166): half the crowd's hands go up, an arm swung up with its band on the wrist
        _rig.Desk.HeldSection = ShowSection.Chorus;
        await Wait(0.5);
        Check(crowd.Material.GetShaderParameter("arms_up").AsSingle() == 1f && crowd.HardState == ConcertCrowd.NotHard,
            $"house chorus: hands up (arms_up {crowd.Material.GetShaderParameter("arms_up").AsSingle()})");
        Shot("hard_chorus.png");
        var (camAt, camBasis) = (cam.Position, cam.Basis);
        cam.Position = front + fwd3 * 3f + Vector3.Up * 3.5f;
        cam.LookAt(_rig.ToGlobal(front + fwd3 * 14f + Vector3.Up * 0.8f), Vector3.Up);
        await Wait(0.2);
        Shot("hard_chorus_close.png");
        (cam.Position, cam.Basis) = (camAt, camBasis);
        _rig.Desk.HeldSection = null;

        // a rap and hardstyle hybrid on its half-time grid (80): the hard moves at the 160 kick in its hardstyle
        // drop, today's crowd in its half-time drop
        var hybrid = HardDance.HybridCd(2130003, 21, out float[] hd);
        Check(hybrid.Hard, $"the hybrid is hard: {HardDance.Measure(hybrid)}");
        float hbar = 4f * 60f / HardDance.HybridBpm;
        foreach (var (name, t, want) in new[] { ("hybrid_hard_drop", hd[0] + 6 * hbar, true), ("hybrid_halftime", hd[^1] + 6 * hbar, false) })
        {
            Play(hybrid, t - 1.6);
            await Wait(1.6);
            var s = crowd.HardState;
            float bps = crowd.Material.GetShaderParameter("hard_stage").AsVector4().W;
            Check(want ? s.X == 1f && s.Y > 0.9f && Math.Abs(bps - HardDance.HybridBpm / 60f) < 0.01f : s == ConcertCrowd.NotHard,
                $"{name}: {(want ? "fists at the 160 kick" : "today's crowd")} (hard_state {s}, beats a second {bps:F2})");
            Shot($"hard_{name}.png");
        }

        // the frame with the crowd on screen, interleaved three times so the show's own drift averages out:
        // no crowd drawn, today's crowd, the hard crowd's drive, its drop
        if (DisplayServer.GetName() != "headless")
        {
            var gpu = new double[4];
            for (int round = 0; round < 3; round++)
                for (int k = 0; k < 4; k++)
                {
                    foreach (var child in crowd.GetChildren()) if (child is Node3D n3) n3.Visible = k != 0;
                    if (k <= 1) Play(house, first + 6 * 4f * 60f / house.Bpm);
                    else Play(hard, k == 2 ? first + 2 * bar : dropAt + 0.2);
                    gpu[k] += await Measure() / 3;
                }
            foreach (var child in crowd.GetChildren()) if (child is Node3D n3) n3.Visible = true;
            GD.Print(string.Create(CultureInfo.InvariantCulture,
                $"[concerthard] perf {crowd.People} people, gpu ms: no crowd {gpu[0]:F2}; today's crowd {gpu[1]:F2}; hard drive {gpu[2]:F2}; hard drop {gpu[3]:F2}"));
        }
        Finish(null);
    }

    /// <summary>Mean GPU time of the viewport over 2 s, after 0.7 s to settle (the CPU side is a few uniforms).</summary>
    private async Task<double> Measure()
    {
        var vp = GetViewport().GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(vp, true);
        await Wait(0.7);
        double gpu = 0, start = RealClock.Now;
        int n = 0;
        while (RealClock.Now - start < 2.0)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            gpu += RenderingServer.ViewportGetMeasuredRenderTimeGpu(vp);
            n++;
        }
        return gpu / Math.Max(1, n);
    }

    private void Finish(string? error)
    {
        if (_rig != null) _rig.CrowdSong = null;
        _song = null;
        if (error != null) { GD.Print($"[concerthard] RESULT: FAIL {error}"); GetTree().Quit(1); return; }
        GD.Print(_failed == 0 ? "[concerthard] RESULT: ok" : $"[concerthard] RESULT: FAIL {_failed} checks");
        GetTree().Quit(_failed == 0 ? 0 : 1);
    }

    private void Shot(string file)
    {
        if (DisplayServer.GetName() == "headless") return;
        string path = ProjectSettings.GlobalizePath("res://test_output/concert/" + file);
        DirAccess.MakeDirRecursiveAbsolute(path.GetBaseDir());
        GetViewport().GetTexture().GetImage().SavePng(path);
        GD.Print($"[concerthard] screenshot {path}");
    }
}
