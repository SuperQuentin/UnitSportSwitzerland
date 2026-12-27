using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Concert;

/// <summary>
/// <c>--concertdancecheck &lt;folder&gt;</c> (#2501), windowed, on the real tiles as <c>--concerthardcheck</c>: the artists and the
/// crowd dance to real CDs read from a COPY of a library (<c>cds/&lt;id&gt;.json</c>, never the player's own), at a
/// bar's four beats and their off-beats, filmed from over the stage into <c>test_output/concert/dance/</c>. Reads the
/// ids from <c>--dancecds 39,21</c> (default 39,18); each song 8 s into its last chorus.
/// </summary>
public partial class ConcertDanceProbe : Node
{
    public static bool Requested => CmdArgs.Has("--concertdancecheck");

    private readonly Func<FootPlayer?> _local;
    private ConcertRig? _rig;
    private CdInfo? _song;
    private double _songAt, _clockAt;

    public ConcertDanceProbe(Func<FootPlayer?> local)
    {
        _local = local;
        Name = "ConcertDanceProbe";
        ProcessPriority = -100;
    }

    public override void _Ready() => _ = Run();

    public override void _Process(double delta)
    {
        if (_rig != null) _rig.CrowdSong = _song == null ? null : (_song, _songAt);
    }

    private async Task Wait(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);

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
        if (_rig?.Plan is not { } plan) { GD.Print("[concertdance] RESULT: FAIL no concert"); GetTree().Quit(1); return; }
        string dir = CmdArgs.Value("--concertdancecheck");
        var fwd3 = new Vector3(plan.Forward.X, 0f, plan.Forward.Y);
        var front = plan.Round ? Vector3.Zero : new Vector3(plan.Origin.X, 0f, plan.Origin.Y);
        var cam = new Camera3D { Fov = 55f, Far = 2000f };
        _rig.AddChild(cam);
        var lead = (_rig.FindChild("Performers", true, false) as ConcertPerformers)?.Lead;
        var at = lead != null ? lead.GlobalPosition : _rig.ToGlobal(front);
        var toward = _rig.GlobalTransform.Basis * fwd3;   // out over the floor
        cam.GlobalPosition = at + toward.Normalized() * 7.5f + Vector3.Up * 1.5f;
        cam.LookAt(at + Vector3.Up * 1.1f, Vector3.Up);
        cam.Current = true;
        foreach (string idText in (CmdArgs.Value("--dancecds") ?? "39,18").Split(','))
        {
            if (!int.TryParse(idText, out int id) || CdInfo.FromJson(File.ReadAllText(Path.Combine(dir, id + ".json"))) is not { } cd) continue;
            double t0 = 0;
            if (cd.Analysis is { } an)
                for (int i = 0; i < an.SectionStarts.Length; i++)
                    if (CdAnalysisRuntime.SectionAt(cd, an.SectionStarts[i] + 3.0, out _) == SectionKind.Chorus) t0 = an.SectionStarts[i] + 8.0;
            // a bar from the grid's own beat, so beat 0 is a downbeat of the song's bar one
            double per = 60.0 / cd.Bpm, first = cd.BeatOffset + Math.Ceiling((t0 - cd.BeatOffset) / (4 * per)) * 4 * per;
            string tag = $"{id}";
            for (int k = 0; k < 8; k++)
            {
                double t = first + k * per / 2.0;
                _song = cd;
                _songAt = t - 0.7;
                _clockAt = RealClock.Now;
                // run up to it, then hold the clock still on the exact instant so the shot is the pose of that moment
                await Wait(0.7);
                _songAt = t;
                await Wait(0.35);
                string name = $"{tag}_bar_beat{k / 2 + 1}{(k % 2 == 0 ? "" : "_and")}.png";
                Shot(name);
                GD.Print(string.Create(CultureInfo.InvariantCulture, $"[concertdance] CD {id} \"{cd.Title}\" {cd.Bpm:F1} bpm hard={cd.Hard} t={t:F2} grid beat {(t - cd.BeatOffset) / per:F2} -> {name}"));
            }
        }
        _song = null;
        await Wait(0.2);
        GD.Print("[concertdance] RESULT: ok");
        GetTree().Quit(0);
    }

    private void Shot(string file)
    {
        string path = ProjectSettings.GlobalizePath("res://test_output/concert/dance/" + file);
        DirAccess.MakeDirRecursiveAbsolute(path.GetBaseDir());
        GetViewport().GetTexture().GetImage().SavePng(path);
    }
}
