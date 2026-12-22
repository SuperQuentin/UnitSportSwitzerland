using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Core;

namespace UnitSport.Concert;

/// <summary>
/// <c>--screenfxshots</c> (#2597, windowed, by hand on the real tiles: <c>tools/probe.sh -- --chunks &lt;tiles&gt; --at
/// 2498751,1114890 --origin 2498751,1114890 --concert 5 --time 22 --style cartoon|ps1 --screenfxshots</c>): the stage's screens seen
/// from the crowd with the clean picture and six effects held on them (<c>--fxoff</c> the same run with none, for <c>--perflog</c>).
/// Saves <c>test_output/2597/screens/show_*.png</c>.
/// </summary>
public partial class ScreenFxShots : Node
{
    public static bool Requested => CmdArgs.Has("--screenfxshots");

    public override void _Ready() => _ = Run();

    private async Task Wait(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);

    private async Task Run()
    {
        ConcertRig? rig = null;
        for (int i = 0; i < 1200 && rig == null; i++)
        {
            rig = ConcertRig.Live.Values.FirstOrDefault();
            await Wait(0.1);
        }
        if (rig == null) { GD.Print("[screenfxshots] RESULT: FAIL, no concert"); GetTree().Quit(1); return; }
        rig.ForceLive = true;
        rig.Desk.Master = 0.25f;   // the beams low: they hang between the crowd and the screen
        rig.Desk.HeldSection = ShowSection.Calm;   // every screen, centre or side, shows the cameras
        var feeds = rig.GetChildren().OfType<MeshInstance3D>().Where(m => m.Name.ToString().StartsWith("Feed")).ToArray();
        var eye = new Camera3D { Name = "ScreenEye", Fov = 48f, Far = 3000f };
        AddChild(eye);
        eye.Current = true;
        MeshInstance3D? screen = null;
        for (int i = 0; i < 100 && screen == null; i++)
        {
            if (feeds.Length > 0) Stand(eye, feeds[0]);
            await Wait(0.2);
            screen = feeds.FirstOrDefault(f => f.Visible);
        }
        if (screen == null) { GD.Print("[screenfxshots] RESULT: FAIL, no screen shows the cameras"); GetTree().Quit(1); return; }
        Stand(eye, screen);
        await Wait(8.0);   // the tiles and the crowd
        string style = CmdArgs.Value("--style") ?? "default";
        System.IO.Directory.CreateDirectory(ProjectSettings.GlobalizePath("res://test_output/2597/screens"));
        foreach (var (name, pick) in new[]
        {
            ("clean", ScreenFx.PickOff), ("kaleidoscope", ScreenFx.PickOf(ScreenEffect.Kaleidoscope)), ("neonedge", ScreenFx.PickOf(ScreenEffect.NeonEdge)),
            ("halftone", ScreenFx.PickOf(ScreenEffect.Halftone)), ("echo", ScreenFx.PickOf(ScreenEffect.Echo)), ("thermal", ScreenFx.PickOf(ScreenEffect.Thermal)),
            ("title", ScreenFx.PickOf(ScreenEffect.Title)),
        })
        {
            rig.ScreenPick = CmdArgs.Has("--fxoff") ? ScreenFx.PickOff : pick;   // --fxoff: the same run without effects, to compare --perflog
            await Wait(2.0);
            GetViewport().GetTexture().GetImage().SavePng($"res://test_output/2597/screens/show_{style}_{name}.png");
            GD.Print($"[screenfxshots] {name}: on the screens {rig.ScreenEffectNow.Effect}, {Performance.GetMonitor(Performance.Monitor.TimeFps):F0} fps");
        }
        GD.Print("[screenfxshots] RESULT: PASS");
        GetTree().Quit(0);
    }

    // in front of the screen, a little low, as from the crowd
    private static void Stand(Camera3D eye, MeshInstance3D screen)
    {
        var at = screen.GlobalPosition;
        var width = ((QuadMesh)screen.Mesh).Size.X;
        eye.GlobalPosition = at + screen.GlobalBasis.Z.Normalized() * (width * 1.15f) + Vector3.Down * 2f;
        eye.LookAt(at, Vector3.Up);
    }
}
