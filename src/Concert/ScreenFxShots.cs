using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Audio.Cd;
using UnitSport.Core;

namespace UnitSport.Concert;

/// <summary>
/// <c>--screenfxshots</c> (#2597, windowed, by hand on the real tiles: <c>tools/probe.sh -- --chunks &lt;tiles&gt; --at
/// 2498751,1114890 --origin 2498751,1114890 --concert 5 --time 22 --style cartoon|ps1 --screenfxshots</c>): the stage's screens seen
/// from the crowd with the clean picture and six effects held on them (<c>--fxoff</c> the same run with none, for <c>--perflog</c>).
/// Saves <c>test_output/2597/screens/show_*.png</c>. On a stage whose only screen is a centre wall it shows instead the wall's graphics, four
/// effects held during a chorus and one the show brings in itself (<c>wall_*.png</c>); <c>--fxsong &lt;cd folder&gt; --stagecd &lt;id&gt;</c> plays that song.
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
        if (rig.Desk.WallOnly || CmdArgs.Has("--fxsong")) { await Wall(rig); return; }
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

    private async Task Wall(ConcertRig rig)
    {
        CdInfo? cd = null;
        if (CmdArgs.Value("--fxsong") is { } folder)
        {
            cd = CdInfo.FromJson(System.IO.File.ReadAllText(System.IO.Path.Combine(folder, (CmdArgs.Value("--stagecd") ?? "39") + ".json")));
            if (cd == null) { GD.Print("[screenfxshots] RESULT: FAIL, no CD in " + folder); GetTree().Quit(1); return; }
            CdLibrary.Instance?.AddForCheck(cd);
            Play(rig, cd, 0);
        }
        var feeds = rig.GetChildren().OfType<MeshInstance3D>().Where(m => m.Name.ToString().StartsWith("Feed")).ToArray();
        // a lone wall, else one of the side screens (the narrow ones)
        var sides = rig.Desk.WallOnly ? System.Array.Empty<MeshInstance3D>() : feeds.Where(f => ((QuadMesh)f.Mesh).Size.X < 15f).ToArray();
        var screen = sides.Length > 0 ? sides[0] : feeds[0];
        var eye = new Camera3D { Name = "ScreenEye", Fov = 48f, Far = 3000f };
        AddChild(eye);
        eye.Current = true;
        Stand(eye, screen);
        await Wait(10.0);   // the tiles and the crowd
        foreach (var layer in GetTree().Root.FindChildren("*", nameof(CanvasLayer), true, false).OfType<CanvasLayer>()) layer.Visible = false;
        string style = CmdArgs.Value("--style") ?? "default";
        System.IO.Directory.CreateDirectory(ProjectSettings.GlobalizePath("res://test_output/2597/screens"));
        bool ok = true;

        // waits for the picture itself, then saves the frame it is on
        async Task Shot(string name, System.Func<bool> ready, double limit)
        {
            double until = GameClock.Now + limit;
            while (!ready() && GameClock.Now < until) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            bool got = ready();
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng($"res://test_output/2597/screens/wall_{style}_{name}.png");
            ok &= got;
            GD.Print(System.FormattableString.Invariant($"[screenfxshots] {name}: {(got ? "ok" : "NOT REACHED")}, {rig.Desk.Section}, camera {screen.Visible}, effect {rig.ScreenEffectNow.Effect} {rig.ScreenEffectNow.Strength:F2}"));
        }

        if (rig.Desk.WallOnly)
        {
            rig.Desk.HeldSection = ShowSection.Groove;
            double settled = GameClock.Now + 2;
            await Shot("graphics", () => GameClock.Now > settled && !screen.Visible, 60);
        }
        rig.Desk.HeldSection = ShowSection.Chorus;
        foreach (var e in new[] { ScreenEffect.Kaleidoscope, ScreenEffect.Thermal, ScreenEffect.Comic, ScreenEffect.Glitch })
        {
            rig.ScreenPick = ScreenFx.PickOf(e);
            double since = GameClock.Now + 1;
            // the kaleidoscope on a close shot of the singer: what a held effect looks like on a face
            bool close = e == ScreenEffect.Kaleidoscope;
            await Shot(e.ToString().ToLowerInvariant(), () => GameClock.Now > since && screen.Visible && rig.ScreenEffectNow.Effect == e && (!close || rig.Cameras.SingerLed), 90);
        }

        // the show by itself: from just before each drop and chorus of the song until the wall has an effect, strobed frames counted
        rig.ScreenPick = ScreenFx.PickAuto;
        rig.Desk.HeldSection = null;
        var starts = cd?.Analysis is { } a
            ? a.Drops.Concat(a.SectionStarts.Where((_, i) => i < a.SectionKinds.Length && (SectionKind)a.SectionKinds[i] is SectionKind.Chorus or SectionKind.Peak)).ToArray()
            : new[] { 0f };
        int filmed = 0, drawn = 0;
        bool measure = CmdArgs.Has("--fxmeasure");   // count every moment's frames, take no picture
        bool Auto()
        {
            bool on = screen.Visible && ScreenFx.InBigMoment(rig.Desk.FxInput);
            if (on) filmed++;
            if (on && rig.ScreenEffectNow.Effect != ScreenEffect.None) drawn++;
            return !measure && on && rig.ScreenEffectNow.Effect != ScreenEffect.None && rig.ScreenEffectNow.Strength > 0.4f;
        }
        bool auto = false;
        foreach (float start in starts)
        {
            if (cd != null) Play(rig, cd, System.Math.Max(0f, start - 2f));
            double until = GameClock.Now + (cd != null ? 14 : 240);
            await Wait(1.0);   // the seek and the released pick have reached the screen
            while (!(auto = Auto()) && GameClock.Now < until) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GD.Print(System.FormattableString.Invariant($"[screenfxshots] moment at {start:F1} s: wall filmed {filmed} frames so far, with an effect {drawn}{(auto ? ", taken" : "")}"));
            if (auto) break;
        }
        if (!measure) await Shot("auto", () => auto, 0);
        GD.Print($"[screenfxshots] RESULT: {(ok ? "PASS" : "FAIL")}");
        GetTree().Quit(ok ? 0 : 1);
    }

    private static void Play(ConcertRig rig, CdInfo cd, float from) =>
        rig.Music.Held = new HeldSet([cd.Id], [cd.Duration], new SongCue(0, Net.ClockSync.ServerNow - from, false));

    // in front of the screen, a little low, as from the crowd
    private static void Stand(Camera3D eye, MeshInstance3D screen)
    {
        var at = screen.GlobalPosition;
        var width = ((QuadMesh)screen.Mesh).Size.X;
        eye.GlobalPosition = at + screen.GlobalBasis.Z.Normalized() * (width * 1.15f) + Vector3.Down * 2f;
        eye.LookAt(at, Vector3.Up);
    }
}
