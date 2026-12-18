using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.World;

/// <summary>
/// <c>--switchshots[,DIR]</c> (#2087): pictures of the switches drawn from #2063's <c>RNOD</c> records near <c>--at</c>: the
/// nearest left and right turnouts, a crossing or slip, and a buffer stop, each from behind its toe, a little above; then the
/// nearest two platforms' station clocks, near and wide, and the nearest three signals, far and near. PNGs in
/// DIR (default <c>test_output/switches</c>); <c>RESULT: ok</c> when at least one switch was shot. Windowed (headless draws nothing).
/// </summary>
public partial class RailSwitchShots : Node
{
    public static (bool Requested, string? Dir) Arg => CmdArgs.FlagWithShot("--switchshots");

    private readonly string _dir;

    public RailSwitchShots(string? dir)
    {
        Name = "RailSwitchShots";
        _dir = dir ?? "res://test_output/switches";
    }

    public override void _Ready() => _ = Run();

    private static void Log(string s) => GD.Print($"[switchshots] {s}");

    private async Task Wait(double seconds)
    {
        await ToSignal(GetTree().CreateTimer(seconds, processAlways: true, processInPhysics: false, ignoreTimeScale: true), SceneTreeTimer.SignalName.Timeout);
    }

    private async Task Run()
    {
        int shots = 0;
        try
        {
            LaneGraph? rails = null;
            for (int i = 0; i < 240 && (rails = Traffic.Current?.Rails) is not { Switches.Count: > 0 }; i++) await Wait(0.5);
            if (rails is null || rails.Switches.Count == 0) { Log("no switches in the rail graph near --at"); return; }
            var camera = GetViewport().GetCamera3D();
            var at = camera?.GlobalPosition ?? Vector3.Zero;
            var near = rails.Switches.Values.OrderBy(s => (s.Node - at) with { Y = 0 } is var d ? d.LengthSquared() : 0).ToList();
            Log($"{rails.Switches.Count} switches in the graph; {near.Count(s => s.Kind == SwitchKind.Turnout)} turnouts");
            var picks = new List<(string Name, LaneGraph.SwitchSite S)>();
            void Pick(string name, Func<LaneGraph.SwitchSite, bool> which)
            {
                if (near.FirstOrDefault(which) is { } s) picks.Add((name, s));
            }
            Pick("turnout_left", s => s.Kind == SwitchKind.Turnout && s.Hand == SwitchHand.Left);
            Pick("turnout_right", s => s.Kind == SwitchKind.Turnout && s.Hand == SwitchHand.Right);
            Pick("crossing", s => s.Kind is SwitchKind.Diamond or SwitchKind.SingleSlip or SwitchKind.DoubleSlip);
            Pick("buffer_stop", s => s.Kind == SwitchKind.BufferStop);
            DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(_dir));
            // the game's own camera (the fly camera): the ground streams round it, so it is moved, not a camera of the check's
            if (GetViewport().GetCamera3D() is not { } cam) { Log("no camera"); return; }
            foreach (var (name, s) in picks)
            {
                int straight = Array.FindIndex(s.Legs, l => l.Role == SwitchLegRole.Straight);
                var along = straight >= 0 ? s.Legs[straight].Out : s.Legs[0].Out;
                along = (along with { Y = 0 }).Normalized();
                var across = new Vector3(-along.Z, 0, along.X);
                var focus = s.Node + along * (s.Kind == SwitchKind.BufferStop ? 0f : 8f) + Vector3.Up * 0.5f;
                cam.GlobalPosition = focus - along * 18f + across * 3f + Vector3.Up * 5f;
                cam.LookAt(focus, Vector3.Up);
                await Wait(shots == 0 ? 25 : 10);   // the tiles round it stream in (their roads and rails a ring after the ground)
                // the fly camera may have eased while it waited: put it back for the picture
                cam.GlobalPosition = focus - along * 18f + across * 3f + Vector3.Up * 5f;
                cam.LookAt(focus, Vector3.Up);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                string path = ProjectSettings.GlobalizePath($"{_dir}/{name}.png");
                GetViewport().GetTexture().GetImage().SavePng(path);
                Log($"{name}: {s.Kind} {s.Hand}, R {s.RadiusM:F0} m, toe {s.ToeM:F1} m, frog {s.FrogM:F1} m -> {path}");
                shots++;
            }
            // the platforms' station clocks (#2087): the nearest two, face on from the platform and from along it, a little below
            var clocks = Terrain.Rail.RailClock.Live.Where(IsInstanceValid)
                .OrderBy(c => (c.GlobalPosition - at) with { Y = 0 } is var d ? d.LengthSquared() : 0).Take(2).ToList();
            Log($"{Terrain.Rail.RailClock.Live.Count} station clocks in the tree");
            for (int i = 0; i < clocks.Count; i++)
            {
                var clock = clocks[i];
                var face = (clock.GlobalTransform.Basis.X with { Y = 0 }).Normalized();
                var across = new Vector3(-face.Z, 0, face.X);
                foreach (var (tag, place) in new[] { ("near", face * 4f + across * 1.5f - Vector3.Up * 1.2f), ("wide", face * 22f + across * 6f + Vector3.Up * 1.5f) })
                {
                    cam.GlobalPosition = clock.GlobalPosition + place;
                    cam.LookAt(clock.GlobalPosition, Vector3.Up);
                    await Wait(tag == "near" ? 8 : 3);
                    cam.GlobalPosition = clock.GlobalPosition + place;
                    cam.LookAt(clock.GlobalPosition, Vector3.Up);
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    string path = ProjectSettings.GlobalizePath($"{_dir}/clock{i}_{tag}.png");
                    GetViewport().GetTexture().GetImage().SavePng(path);
                    Log($"clock {i} ({tag}) at {clock.GlobalPosition} -> {path}");
                    shots++;
                }
            }
            // the signals (#2087, RSIG): the nearest three, as a driver comes up to them, from 30 m and from 8 m
            var signals = Terrain.Rail.RailSignal.Live.Where(IsInstanceValid)
                .OrderBy(g => (g.GlobalPosition - at) with { Y = 0 } is var d ? d.LengthSquared() : 0).Take(3).ToList();
            Log($"{Terrain.Rail.RailSignal.Live.Count} signals in the tree");
            for (int i = 0; i < signals.Count; i++)
            {
                var g = signals[i];
                var face = (g.GlobalTransform.Basis.Z with { Y = 0 }).Normalized();
                var head = g.GlobalPosition + Vector3.Up * 4.5f;
                foreach (var (tag, place) in new[] { ("far", face * 30f + Vector3.Up * -1.5f), ("near", face * 8f + Vector3.Up * -2.5f) })
                {
                    cam.GlobalPosition = head + place;
                    cam.LookAt(head, Vector3.Up);
                    await Wait(tag == "far" ? 8 : 3);
                    cam.GlobalPosition = head + place;
                    cam.LookAt(head, Vector3.Up);
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    string path = ProjectSettings.GlobalizePath($"{_dir}/signal{i}_{tag}.png");
                    GetViewport().GetTexture().GetImage().SavePng(path);
                    Log($"signal {i} ({tag}): {g.Kind} showing {g.Aspect} at {g.GlobalPosition} -> {path}");
                    shots++;
                }
            }
        }
        catch (Exception e) { GD.PrintErr(e.ToString()); }
        GD.Print(shots > 0 ? "RESULT: ok" : "RESULT: FAILED (no switch shot)");
        GetTree().Quit(shots > 0 ? 0 : 1);
    }
}
